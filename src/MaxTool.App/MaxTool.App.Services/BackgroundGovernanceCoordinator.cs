using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Services;

namespace MaxTool.App.Services;

public sealed class BackgroundGovernanceCoordinator : IDisposable
{
	private const int LogCapacity = 200;

	private const int LogReturnLimit = 100;

	private const int MaxApplicationsPerRound = 24;

	private const string PhaseDisabled = "disabled";

	private const string PhaseIdle = "idle";

	private const string PhaseScanning = "scanning";

	private const string PhasePaused = "paused";

	private static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(2.0);

	private static readonly TimeSpan PausedScanInterval = TimeSpan.FromSeconds(10.0);

	private static readonly TimeSpan ManualRestoreCooldown = TimeSpan.FromSeconds(60.0);

	private static readonly TimeSpan FailedGovernCooldown = TimeSpan.FromMinutes(5.0);

	private static readonly Lazy<BackgroundGovernanceCoordinator> LazyInstance = new Lazy<BackgroundGovernanceCoordinator>(() => new BackgroundGovernanceCoordinator(), LazyThreadSafetyMode.ExecutionAndPublication);

	private readonly object _gate = new object();

	private readonly BackgroundGovernanceService _service;

	private readonly BackgroundGovernanceCandidateService _scanner;

	private readonly List<GovernanceLogEntryView> _log = new List<GovernanceLogEntryView>();

	private readonly Dictionary<int, long> _restoreBlockedUntil = new Dictionary<int, long>();

	private readonly HashSet<int> _antiCheatLogged = new HashSet<int>();

	private GovernanceCandidateSnapshot? _snapshot;

	private GovernanceLevel _level;

	private GovernanceMode _mode = GovernanceMode.Smart;

	private bool _sessionSuspended;

	private int _suspendedGamePid;

	private DateTime? _suspendedGameStartUtc;

	private bool _cpuPriorityEnabled = true;

	private bool _ecoQosEnabled = true;

	private bool _timerSuppressionEnabled = true;

	private bool _ioPriorityEnabled = true;

	private bool _memoryPriorityEnabled = true;

	private bool _wasReleased;

	private bool _enabled;

	private bool _paused;

	private bool _disposed;

	private int _inFlight;

	private long _lastScanTicks;

	private DateTimeOffset? _lastScanAt;

	private int _affectedCount;

	private int _restoredCount;

	private int _skippedCount;

	private int _protectedCount;

	private string _phase = "disabled";

	private readonly GovernanceWriteEpoch _writes = new GovernanceWriteEpoch();

	private readonly object _transitionGate = new object();

	private CancellationTokenSource? _scanStop;

	public static BackgroundGovernanceCoordinator Instance => LazyInstance.Value;

	public bool Enabled
	{
		get
		{
			lock (_gate)
			{
				return _enabled;
			}
		}
	}

	public string LevelText
	{
		get
		{
			lock (_gate)
			{
				return LevelToText(_level);
			}
		}
	}

	private BackgroundGovernanceCoordinator()
	{
		_service = BackgroundGovernanceService.Instance;
		_scanner = new BackgroundGovernanceCandidateService();
	}

	private void InvalidateAndDrain()
	{
		_writes.Invalidate();
		_scanStop?.Cancel();
		while (_inFlight != 0)
		{
			Monitor.Wait(_gate);
		}
	}

	public void OnGameChanged()
	{
		lock (_gate)
		{
			_writes.Invalidate();
		}
		RequestImmediateScan();
	}

	public bool ShouldStartScan()
	{
		bool paused;
		lock (_gate)
		{
			if (!_enabled || _disposed)
			{
				return false;
			}
			paused = _paused;
		}
		if (Volatile.Read(ref _inFlight) != 0)
		{
			return false;
		}
		long num = Interlocked.Read(ref _lastScanTicks);
		TimeSpan timeSpan = (paused ? PausedScanInterval : ScanInterval);
		if (num != 0L)
		{
			return Stopwatch.GetElapsedTime(num) >= timeSpan;
		}
		return true;
	}

	public void StartScan(GovernanceScanRequest? request)
	{
		GovernanceScanRequest? request2 = request;
		lock (_gate)
		{
			if (_enabled && !_disposed && _inFlight == 0)
			{
				GovernanceWriteEpoch.Ticket ticket = _writes.Capture();
				CancellationTokenSource stop = new CancellationTokenSource();
				_scanStop = stop;
				_inFlight = 1;
				Interlocked.Exchange(ref _lastScanTicks, Stopwatch.GetTimestamp());
				Task.Run(() => RunScanAsync(request2, ticket, stop));
			}
		}
	}

	public void RequestImmediateScan()
	{
		Interlocked.Exchange(ref _lastScanTicks, 0L);
	}

	public GovernanceToggleResult SetEnabled(bool enabled, GovernanceLevel level)
	{
		lock (_transitionGate)
		{
			return SetEnabledSerial(enabled, level);
		}
	}

	private GovernanceToggleResult SetEnabledSerial(bool enabled, GovernanceLevel level)
	{
		int value = 0;
		if (enabled)
		{
			lock (_gate)
			{
				if (_disposed)
				{
					return new GovernanceToggleResult
					{
						Ok = false,
						Enabled = false,
						Level = LevelToText(level),
						AffectedCount = 0,
						Message = "后台治理服务已释放，请重启 MaxTool 后再试"
					};
				}
				_enabled = true;
				_level = level;
				_paused = false;
				_phase = "scanning";
				_restoreBlockedUntil.Clear();
				_sessionSuspended = false;
				_suspendedGamePid = 0;
				_suspendedGameStartUtc = null;
			}
			RequestImmediateScan();
			AppendLog(0, "-", "enable", LevelToText(level));
			_service.LogAudit("p1 governance enabled level=" + LevelToText(level));
		}
		else
		{
			lock (_gate)
			{
				_enabled = false;
				_level = level;
				_paused = false;
				_phase = "disabled";
				_affectedCount = 0;
				_sessionSuspended = false;
				InvalidateAndDrain();
			}
			value = RestoreInternal("disabled");
			AppendLog(0, "-", "disable", "restored=" + value);
			_service.LogAudit($"p1 governance disabled restored={value}");
		}
		int num = RefreshAffectedCount();
		return new GovernanceToggleResult
		{
			Ok = (enabled || num == 0),
			Enabled = enabled,
			Level = LevelToText(level),
			AffectedCount = num,
			Message = (enabled ? $"已开启后台治理（{LevelToText(level)}），当前命中 {num} 个进程" : ((num == 0) ? $"已关闭后台治理，已还原 {value} 个进程" : $"后台治理已关闭，已还原 {value} 个进程；另有 {num} 项还原未核实，记录已保留"))
		};
	}

	public void SetLevel(GovernanceLevel level)
	{
		lock (_gate)
		{
			_level = level;
		}
		RequestImmediateScan();
		AppendLog(0, "-", "level", LevelToText(level));
		_service.LogAudit("p1 governance level=" + LevelToText(level));
	}

	public void UpdateOptions(GovernanceMode mode, bool cpuPriority, bool ecoQos, bool timerSuppression, bool ioPriority, bool memoryPriority)
	{
		lock (_gate)
		{
			_mode = ((mode != GovernanceMode.Competitive) ? GovernanceMode.Smart : GovernanceMode.Competitive);
			_cpuPriorityEnabled = cpuPriority;
			_ecoQosEnabled = ecoQos;
			_timerSuppressionEnabled = timerSuppression;
			_ioPriorityEnabled = ioPriority;
			_memoryPriorityEnabled = memoryPriority;
		}
		_service.UpdateOptions(new BackgroundGovernanceOptions
		{
			Enabled = false,
			Mode = mode,
			EnableCpuPriority = cpuPriority,
			EnableEcoQos = ecoQos,
			EnableTimerResolutionSuppression = timerSuppression,
			EnableIoPriority = ioPriority,
			EnableMemoryPriority = memoryPriority
		});
		AppendLog(0, "-", "options", "mode=" + ModeText(mode));
		RequestImmediateScan();
	}

	public void SetMode(GovernanceMode mode)
	{
		lock (_gate)
		{
			_mode = ((mode != GovernanceMode.Competitive) ? GovernanceMode.Smart : GovernanceMode.Competitive);
		}
		AppendLog(0, "-", "mode", ModeText(mode));
		RequestImmediateScan();
	}

	public GovernanceSessionResult SuspendSession()
	{
		lock (_gate)
		{
			if (!_enabled)
			{
				return new GovernanceSessionResult
				{
					Ok = false,
					Message = "后台治理未开启"
				};
			}
			_sessionSuspended = true;
			_suspendedGamePid = _snapshot?.ActiveGamePid ?? 0;
			_suspendedGameStartUtc = _snapshot?.ActiveGameStartTimeUtc;
			_phase = "paused";
		}
		int num = RestoreAllAutomatic("session-stop");
		return new GovernanceSessionResult
		{
			Ok = true,
			RestoredCount = num,
			Message = $"已停止本局并还原 {num} 个后台进程"
		};
	}

	public bool ExcludeProcess(int pid, string pattern)
	{
		bool num = !string.IsNullOrWhiteSpace(pattern) && _service.AddWhitelistEntry(pattern);
		int num2 = 0;
		if (pid > 0 && _service.IsProcessGoverned(pid) && _service.RestoreProcess(pid, "p1-user-excluded"))
		{
			num2 = 1;
			Interlocked.Increment(ref _restoredCount);
			AppendLog(pid, pattern, "restore", "user-excluded");
		}
		RequestImmediateScan();
		if (!num)
		{
			return num2 > 0;
		}
		return true;
	}

	public bool AddWhitelist(string pattern)
	{
		bool flag = _service.AddWhitelistEntry(pattern);
		int value = (flag ? RestoreMatchingWhitelist() : 0);
		if (flag)
		{
			RequestImmediateScan();
		}
		AppendLog(0, pattern, "whitelist-add", flag ? "ok" : "duplicate");
		_service.LogAudit($"p1 whitelist add pattern={pattern} added={flag} restored={value}");
		return flag;
	}

	public bool RemoveWhitelist(string pattern)
	{
		bool flag = _service.RemoveWhitelistEntry(pattern);
		if (flag)
		{
			RequestImmediateScan();
		}
		AppendLog(0, pattern, "whitelist-remove", flag ? "ok" : "missing");
		_service.LogAudit($"p1 whitelist remove pattern={pattern} removed={flag}");
		return flag;
	}

	public GovernanceBlacklistResult AddBlacklist(string pattern)
	{
		if (BackgroundGovernanceService.IsAntiCheatProcessName(pattern))
		{
			Interlocked.Increment(ref _skippedCount);
			AppendLog(0, pattern, "blacklist-add", "skipped:anti-cheat");
			_service.LogAudit("p1 blacklist add pattern=" + pattern + " skipped reason=anti-cheat");
			return new GovernanceBlacklistResult
			{
				Pattern = pattern,
				Added = false,
				Skipped = true,
				Reason = "anti-cheat"
			};
		}
		bool flag = _service.AddBlacklistEntry(pattern);
		if (flag)
		{
			RequestImmediateScan();
		}
		AppendLog(0, pattern, "blacklist-add", flag ? "ok" : "duplicate");
		_service.LogAudit($"p1 blacklist add pattern={pattern} added={flag}");
		return new GovernanceBlacklistResult
		{
			Pattern = pattern,
			Added = flag,
			Skipped = false,
			Reason = (flag ? null : "duplicate")
		};
	}

	public bool RemoveBlacklist(string pattern)
	{
		bool flag = _service.RemoveBlacklistEntry(pattern);
		if (flag)
		{
			RequestImmediateScan();
		}
		AppendLog(0, pattern, "blacklist-remove", flag ? "ok" : "missing");
		_service.LogAudit($"p1 blacklist remove pattern={pattern} removed={flag}");
		return flag;
	}

	public int RestoreAllNow()
	{
		int num = RestoreInternal("manual");
		AppendLog(0, "-", "restore-all", "manual count=" + num);
		_service.LogAudit($"p1 action=restore-all count={num} reason=manual");
		RefreshAffectedCount();
		return num;
	}

	private int RestoreAllAutomatic(string reason)
	{
		int num = _service.RestoreAllNow("p1-" + reason);
		if (num > 0)
		{
			Interlocked.Add(ref _restoredCount, num);
			AppendLog(0, "-", "restore-all", reason);
			_service.LogAudit($"p1 action=restore-all count={num} reason={reason}");
		}
		return num;
	}

	public GovernanceStateView GetState()
	{
		int affectedCount = RefreshAffectedCount();
		lock (_gate)
		{
			GovernanceLogEntryView[] array = new GovernanceLogEntryView[Math.Min(_log.Count, 100)];
			int num = Math.Max(0, _log.Count - array.Length);
			for (int i = 0; i < array.Length; i++)
			{
				array[i] = _log[num + i];
			}
			return new GovernanceStateView
			{
				Enabled = _enabled,
				Level = LevelToText(_level),
				Mode = ModeText(_mode),
				Phase = _phase,
				LastScanAt = _lastScanAt?.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"),
				AffectedCount = affectedCount,
				RestoredCount = _restoredCount,
				SkippedCount = _skippedCount,
				ProtectedCount = _protectedCount,
				ActionsEnabled = true,
				SessionSuspended = _sessionSuspended,
				CpuPriorityEnabled = _cpuPriorityEnabled,
				EcoQosEnabled = _ecoQosEnabled,
				TimerSuppressionEnabled = _timerSuppressionEnabled,
				IoPriorityEnabled = _ioPriorityEnabled,
				MemoryPriorityEnabled = _memoryPriorityEnabled,
				GameFamilyProtectedCount = (_snapshot?.GameFamilyProtectedCount ?? 0),
				Whitelist = _service.GetWhitelist(),
				Log = array
			};
		}
	}

	private async Task RunScanAsync(GovernanceScanRequest? request, GovernanceWriteEpoch.Ticket ticket, CancellationTokenSource stop)
	{
		try
		{
			SetPhase("scanning");
			GovernanceCandidateSnapshot governanceCandidateSnapshot = await _scanner.ScanAsync(request, stop.Token).ConfigureAwait(continueOnCapturedContext: false);
			lock (_gate)
			{
				if (!_enabled || _disposed || !ticket.IsCurrent)
				{
					return;
				}
				ApplySnapshot(governanceCandidateSnapshot);
			}
			if (governanceCandidateSnapshot.Ok)
			{
				Reconcile(governanceCandidateSnapshot, ticket);
			}
		}
		catch (OperationCanceledException) when (stop.IsCancellationRequested)
		{
		}
		catch (Exception ex2)
		{
			AppendLog(0, "-", "error", "scan-failed: " + ex2.GetType().Name + ": " + ex2.Message);
		}
		finally
		{
			try
			{
				_service.PersistLedger();
			}
			catch (Exception ex3)
			{
				AppendLog(0, "-", "error", "ledger-save: " + ex3.GetType().Name);
			}
			finally
			{
				lock (_gate)
				{
					_phase = ((!_enabled) ? "disabled" : (_paused ? "paused" : "idle"));
					_scanStop = null;
					stop.Dispose();
					Volatile.Write(ref _inFlight, 0);
					Monitor.PulseAll(_gate);
				}
			}
		}
	}

	private void ApplySnapshot(GovernanceCandidateSnapshot snapshot)
	{
		bool flag = false;
		bool flag2 = false;
		lock (_gate)
		{
			_snapshot = snapshot;
			_lastScanAt = snapshot.ScannedAt;
			_protectedCount = snapshot.ProtectedCount;
			bool flag3 = snapshot.ActiveGamePid > 0 || snapshot.IsForegroundFullscreenGame;
			bool flag4 = snapshot.IsForegroundFullscreenGame || (snapshot.ActiveGamePid > 0 && snapshot.ForegroundPid == snapshot.ActiveGamePid);
			if (_sessionSuspended)
			{
				if (!flag3)
				{
					_sessionSuspended = false;
				}
				else if (_suspendedGamePid <= 0)
				{
					_suspendedGamePid = snapshot.ActiveGamePid;
					_suspendedGameStartUtc = snapshot.ActiveGameStartTimeUtc;
				}
				else if (snapshot.ActiveGamePid > 0 && snapshot.ActiveGamePid != _suspendedGamePid)
				{
					_sessionSuspended = false;
				}
				else
				{
					DateTime? suspendedGameStartUtc = _suspendedGameStartUtc;
					if (suspendedGameStartUtc.HasValue && snapshot.ActiveGameStartTimeUtc.HasValue && _suspendedGameStartUtc != snapshot.ActiveGameStartTimeUtc)
					{
						_sessionSuspended = false;
					}
				}
			}
			bool flag5 = _sessionSuspended || !flag3 || (_mode == GovernanceMode.Smart && !flag4);
			if (flag5 && !_wasReleased)
			{
				flag = true;
			}
			else if (!flag5 && _wasReleased)
			{
				flag2 = true;
			}
			_wasReleased = flag5;
			_paused = flag5;
			if (_enabled)
			{
				_phase = ((!flag3) ? "idle" : (flag5 ? "paused" : "idle"));
			}
		}
		if (flag)
		{
			AppendLog(0, "-", "pause", _sessionSuspended ? "session-stop" : "outside-game-release");
		}
		else if (flag2)
		{
			AppendLog(0, "-", "resume", "game-foreground");
		}
	}

	private void Reconcile(GovernanceCandidateSnapshot snapshot, GovernanceWriteEpoch.Ticket ticket)
	{
		bool sessionSuspended;
		GovernanceLevel level;
		GovernanceMode mode;
		lock (_gate)
		{
			sessionSuspended = _sessionSuspended;
			level = _level;
			mode = _mode;
		}
		bool num = snapshot.ActiveGamePid > 0 || snapshot.IsForegroundFullscreenGame;
		bool flag = snapshot.IsForegroundFullscreenGame || (snapshot.ActiveGamePid > 0 && snapshot.ForegroundPid == snapshot.ActiveGamePid);
		if (!num)
		{
			RestoreAllAutomatic("no-game");
			RefreshAffectedCount();
			return;
		}
		if (sessionSuspended)
		{
			RestoreAllAutomatic("session-stop");
			RefreshAffectedCount();
			return;
		}
		if (mode == GovernanceMode.Smart && !flag)
		{
			RestoreAllAutomatic("smart-background");
			RefreshAffectedCount();
			return;
		}
		RestoreIneligibleDuringPause(snapshot);
		PruneCooldowns();
		Dictionary<int, string> desired = new Dictionary<int, string>();
		GovernCandidates(snapshot, level, snapshot.ActiveGameStartTimeUtc, desired, ticket);
		if (ticket.IsCurrent)
		{
			RestoreStale(snapshot, desired);
			RefreshAffectedCount();
		}
	}

	private void GovernCandidates(GovernanceCandidateSnapshot snapshot, GovernanceLevel level, DateTime? activeGameStartUtc, Dictionary<int, string> desired, GovernanceWriteEpoch.Ticket ticket)
	{
		int num = 0;
		foreach (GovernanceProcessEntry candidate in snapshot.Candidates)
		{
			if (!ticket.IsCurrent)
			{
				break;
			}
			if (candidate.Pid <= 4 || candidate.IsSelf || candidate.IsGame || candidate.IsForeground || candidate.IsProtected || candidate.IsAntiCheat || candidate.HasVisibleWindow || !candidate.CandidateEligible)
			{
				continue;
			}
			string? source = candidate.Source;
			bool flag = string.Equals(source, "clutter", StringComparison.OrdinalIgnoreCase);
			bool flag2 = string.Equals(source, "background", StringComparison.OrdinalIgnoreCase);
			if (!flag && !flag2)
			{
				continue;
			}
			if (_service.IsWhitelisted(candidate.Name, candidate.ExePath))
			{
				Interlocked.Increment(ref _skippedCount);
			}
			else
			{
				if (!_service.IsProcessGoverned(candidate.Pid) && (!activeGameStartUtc.HasValue || !candidate.StartTimeUtc.HasValue || candidate.StartTimeUtc.Value.UtcDateTime >= activeGameStartUtc.Value))
				{
					continue;
				}
				bool flag3 = _service.IsBlacklisted(candidate.Name, candidate.ExePath);
				if (!flag && !(level == GovernanceLevel.Balanced && flag2) && !(level == GovernanceLevel.Narrow && flag2 && flag3))
				{
					continue;
				}
				string text = (flag ? "clutter" : (flag3 ? "blacklist" : "background"));
				if (num >= 24)
				{
					if (_service.IsProcessGoverned(candidate.Pid))
					{
						desired[candidate.Pid] = text;
					}
					continue;
				}
				if (IsCoolingDown(candidate.Pid))
				{
					Interlocked.Increment(ref _skippedCount);
					continue;
				}
				switch (_service.GovernProcess(candidate.Pid, candidate.Name, candidate.ExePath, (level != 0) ? GovernanceEscalationLevel.Balanced : GovernanceEscalationLevel.Narrow, "p1-" + text, ticket))
				{
				case GovernanceApplyOutcome.Applied:
					desired[candidate.Pid] = text;
					num++;
					AppendLog(candidate.Pid, candidate.Name, "govern", text);
					_service.LogAudit($"p1 action=govern pid={candidate.Pid} name={candidate.Name} reason={text} level={LevelToText(level)}");
					break;
				case GovernanceApplyOutcome.AlreadyGoverned:
					desired[candidate.Pid] = text;
					break;
				case GovernanceApplyOutcome.AntiCheat:
					Interlocked.Increment(ref _skippedCount);
					if (_antiCheatLogged.Add(candidate.Pid))
					{
						AppendLog(candidate.Pid, candidate.Name, "skip", "anti-cheat");
						_service.LogAudit($"p1 action=skip pid={candidate.Pid} name={candidate.Name} reason=anti-cheat level={LevelToText(level)}");
					}
					break;
				case GovernanceApplyOutcome.Protected:
				case GovernanceApplyOutcome.NotEligible:
					Interlocked.Increment(ref _skippedCount);
					break;
				case GovernanceApplyOutcome.Failed:
					Interlocked.Increment(ref _skippedCount);
					lock (_gate)
					{
						_restoreBlockedUntil[candidate.Pid] = Stopwatch.GetTimestamp() + (long)(FailedGovernCooldown.TotalSeconds * (double)Stopwatch.Frequency);
					}
					break;
				}
			}
		}
	}

	private void RestoreIneligibleDuringPause(GovernanceCandidateSnapshot snapshot)
	{
		IReadOnlyList<GovernedProcessInfo> governed = _service.GetSnapshot().Governed;
		if (governed.Count == 0)
		{
			return;
		}
		Dictionary<int, GovernanceProcessEntry> dictionary = new Dictionary<int, GovernanceProcessEntry>();
		foreach (GovernanceProcessEntry candidate in snapshot.Candidates)
		{
			dictionary[candidate.Pid] = candidate;
		}
		foreach (GovernanceProcessEntry protectedEntry in snapshot.ProtectedEntries)
		{
			dictionary[protectedEntry.Pid] = protectedEntry;
		}
		foreach (GovernedProcessInfo item in governed)
		{
			string? text = null;
			GovernanceProcessEntry? value;
			if (_service.IsWhitelisted(item.ProcessName, item.ExecutablePath))
			{
				text = "whitelist";
			}
			else if (dictionary.TryGetValue(item.ProcessId, out value))
			{
				if (value.IsAntiCheat)
				{
					text = "anti-cheat";
				}
				else if (value.IsProtected)
				{
					text = "protected";
				}
				else if (value.IsForeground)
				{
					text = "foreground";
				}
				else if (value.IsGame)
				{
					text = "game";
				}
				else if (value.HasVisibleWindow)
				{
					text = "visible-window";
				}
			}
			if (text != null && _service.RestoreProcess(item.ProcessId, "p1-" + text))
			{
				Interlocked.Increment(ref _restoredCount);
				AppendLog(item.ProcessId, item.ProcessName, "restore", text);
				_service.LogAudit($"p1 action=restore pid={item.ProcessId} name={item.ProcessName} reason={text} level={item.LevelApplied}");
			}
		}
	}

	private void RestoreStale(GovernanceCandidateSnapshot snapshot, Dictionary<int, string> desired)
	{
		IReadOnlyList<GovernedProcessInfo> governed = _service.GetSnapshot().Governed;
		if (governed.Count == 0)
		{
			return;
		}
		Dictionary<int, GovernanceProcessEntry> dictionary = new Dictionary<int, GovernanceProcessEntry>();
		foreach (GovernanceProcessEntry candidate in snapshot.Candidates)
		{
			dictionary[candidate.Pid] = candidate;
		}
		foreach (GovernanceProcessEntry protectedEntry in snapshot.ProtectedEntries)
		{
			dictionary[protectedEntry.Pid] = protectedEntry;
		}
		foreach (GovernedProcessInfo item in governed)
		{
			if (!desired.ContainsKey(item.ProcessId))
			{
				string text = "no-longer-candidate";
				GovernanceProcessEntry? value;
				if (_service.IsWhitelisted(item.ProcessName, item.ExecutablePath))
				{
					text = "whitelist";
				}
				else if (dictionary.TryGetValue(item.ProcessId, out value))
				{
					text = (value.IsAntiCheat ? "anti-cheat" : (value.IsProtected ? "protected" : (value.IsForeground ? "foreground" : (value.IsGame ? "game" : ((!value.HasVisibleWindow) ? "level-change" : "visible-window")))));
				}
				if (_service.RestoreProcess(item.ProcessId, "p1-" + text))
				{
					Interlocked.Increment(ref _restoredCount);
					AppendLog(item.ProcessId, item.ProcessName, "restore", text);
					_service.LogAudit($"p1 action=restore pid={item.ProcessId} name={item.ProcessName} reason={text} level={item.LevelApplied}");
				}
			}
		}
	}

	private int RestoreInternal(string reason)
	{
		IReadOnlyList<GovernedProcessInfo> governed = _service.GetSnapshot().Governed;
		if (governed.Count == 0)
		{
			return 0;
		}
		long value = Stopwatch.GetTimestamp() + (long)(ManualRestoreCooldown.TotalSeconds * (double)Stopwatch.Frequency);
		lock (_gate)
		{
			foreach (GovernedProcessInfo item in governed)
			{
				_restoreBlockedUntil[item.ProcessId] = value;
			}
		}
		int num = _service.RestoreAllNow(reason);
		Interlocked.Add(ref _restoredCount, num);
		return num;
	}

	private int RestoreMatchingWhitelist()
	{
		int num = 0;
		foreach (GovernedProcessInfo item in _service.GetSnapshot().Governed)
		{
			if (_service.IsWhitelisted(item.ProcessName, item.ExecutablePath) && _service.RestoreProcess(item.ProcessId, "p1-whitelist"))
			{
				Interlocked.Increment(ref _restoredCount);
				num++;
				AppendLog(item.ProcessId, item.ProcessName, "restore", "whitelist");
				_service.LogAudit($"p1 action=restore pid={item.ProcessId} name={item.ProcessName} reason=whitelist level={item.LevelApplied}");
			}
		}
		return num;
	}

	private int RefreshAffectedCount()
	{
		int governedCount = _service.GetSnapshot().GovernedCount;
		lock (_gate)
		{
			_affectedCount = governedCount;
			return governedCount;
		}
	}

	private void PruneCooldowns()
	{
		long timestamp = Stopwatch.GetTimestamp();
		lock (_gate)
		{
			if (_restoreBlockedUntil.Count == 0)
			{
				return;
			}
			List<int> list = new List<int>();
			foreach (KeyValuePair<int, long> item in _restoreBlockedUntil)
			{
				if (item.Value <= timestamp)
				{
					list.Add(item.Key);
				}
			}
			foreach (int item2 in list)
			{
				_restoreBlockedUntil.Remove(item2);
			}
		}
	}

	private bool IsCoolingDown(int pid)
	{
		lock (_gate)
		{
			if (!_restoreBlockedUntil.TryGetValue(pid, out var value))
			{
				return false;
			}
			if (Stopwatch.GetTimestamp() < value)
			{
				return true;
			}
			_restoreBlockedUntil.Remove(pid);
			return false;
		}
	}

	private void SetPhase(string phase)
	{
		lock (_gate)
		{
			if (_enabled && !_disposed)
			{
				_phase = phase;
			}
		}
	}

	private void AppendLog(int pid, string name, string action, string reason)
	{
		GovernanceLogEntryView item = new GovernanceLogEntryView
		{
			Pid = pid,
			Name = name,
			Action = action,
			At = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"),
			Reason = reason
		};
		lock (_gate)
		{
			_log.Add(item);
			if (_log.Count > 200)
			{
				_log.RemoveRange(0, _log.Count - 200);
			}
		}
	}

	private static string LevelToText(GovernanceLevel level)
	{
		if (level != 0)
		{
			return "balanced";
		}
		return "narrow";
	}

	private static string ModeText(GovernanceMode mode)
	{
		if (mode != GovernanceMode.Competitive)
		{
			return "smart";
		}
		return "competitive";
	}

	public void Dispose()
	{
		lock (_transitionGate)
		{
			DisposeSerial();
		}
	}

	private void DisposeSerial()
	{
		bool enabled;
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			_disposed = true;
			enabled = _enabled;
			_enabled = false;
			_phase = "disabled";
			InvalidateAndDrain();
		}
		try
		{
			if (enabled)
			{
				int value = _service.RestoreAllNow("shutdown");
				Interlocked.Add(ref _restoredCount, value);
				_service.LogAudit($"p1 action=restore-all count={value} reason=shutdown");
			}
		}
		catch
		{
		}
		try
		{
			_service.PersistLedger();
		}
		catch
		{
		}
	}
}
