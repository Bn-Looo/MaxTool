using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MaxTool.Core.Saves;

public sealed class SaveAutoBackupService : IDisposable
{
	internal enum TriggerSource
	{
		Exit,
		Timed,
		Watch
	}

	private const int MaxRecentEvents = 60;

	private const int StableSeconds = 5;

	private readonly SaveGameService _saves;

	private readonly object _gate = new object();

	private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, DateTimeOffset> _watchRetry = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _watchFaults = new(StringComparer.OrdinalIgnoreCase);
	private volatile bool _disposed;
	private readonly object _queueGate = new();
	private readonly Dictionary<string, (bool SawStart, bool Last)> _queuedEdges = new(StringComparer.OrdinalIgnoreCase);
	private bool _worker, _tickPending;
	private DateTimeOffset _queuedNow;
	private readonly Func<string, FileSystemWatcher> _watcherFactory;
	private int _expectedWatchCount;
	private static readonly TimeSpan WatchRetryDelay = TimeSpan.FromSeconds(30);

	private readonly HashSet<string> _runningGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, DateTimeOffset> _pendingExit = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, DateTimeOffset> _pendingWatch = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, DateTimeOffset> _timedRetry = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _inFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly List<AutoBackupEvent> _recent = new List<AutoBackupEvent>();


	private DateTimeOffset _startedAt = DateTimeOffset.Now;

	private DateTimeOffset? _lastTickAt;

	private string? _lastError;

	public SaveAutoBackupService(SaveGameService saves, Func<string, FileSystemWatcher>? watcherFactory = null)
	{
		_saves = saves;
		_watcherFactory = watcherFactory ?? (path => new FileSystemWatcher(path));
	}

	// Poll callers never acquire the watcher/backup lock. Coalesce ticks, not exit edges.
	public void QueueTick(IEnumerable<(string Id, bool Running)> edges, DateTimeOffset now)
	{
		lock (_queueGate)
		{
			if (_disposed) return;
			foreach (var edge in edges)
			{
				_queuedEdges.TryGetValue(edge.Id, out var prev);
				_queuedEdges[edge.Id] = (prev.SawStart || edge.Running, edge.Running);
			}
			_queuedNow = now;
			_tickPending = true;
			if (_worker) return;
			_worker = true;
			_ = Task.Run(DrainTicks);
		}
	}

	private void DrainTicks()
	{
		while (true)
		{
			KeyValuePair<string,(bool SawStart, bool Last)>[] edges;
			DateTimeOffset now;
			lock (_queueGate)
			{
				if (_disposed || !_tickPending) { _worker = false; return; }
				edges = _queuedEdges.ToArray();
				_queuedEdges.Clear();
				now = _queuedNow;
				_tickPending = false;
			}
			try
			{
				foreach (var edge in edges)
				{
					if (_disposed) return;
					if (edge.Value.SawStart) OnGameRunningChanged(edge.Key, true);
					if (!edge.Value.Last) OnGameRunningChanged(edge.Key, false);
				}
				if (!_disposed) Tick(now);
			}
			catch (Exception ex) { _lastError = "自动备份后台检查失败：" + ex.Message; }
		}
	}

	public void Tick(DateTimeOffset now)
	{
		_lastTickAt = now;
		(bool, int, bool, int, bool, int, List<SaveGameTarget>) autoState;
		try
		{
			autoState = _saves.GetAutoState();
		}
		catch (Exception ex)
		{
			_lastError = "读取自动备份配置失败：" + ex.Message;
			return;
		}
		SyncWatchers(autoState.Item5, autoState.Item7, now);
		PruneRemovedGames(autoState.Item7);
		if (autoState.Item1)
		{
			List<string> list;
			lock (_gate)
			{
				list = _pendingExit.Where<KeyValuePair<string, DateTimeOffset>>(delegate(KeyValuePair<string, DateTimeOffset> kv)
				{
					KeyValuePair<string, DateTimeOffset> keyValuePair4 = kv;
					return keyValuePair4.Value <= now;
				}).Select(delegate(KeyValuePair<string, DateTimeOffset> kv)
				{
					KeyValuePair<string, DateTimeOffset> keyValuePair3 = kv;
					return keyValuePair3.Key;
				}).ToList();
				foreach (string item in list)
				{
					_pendingExit.Remove(item);
				}
			}
			foreach (string gameId in list)
			{
				SaveGameTarget? saveGameTarget = autoState.Item7.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, gameId, StringComparison.OrdinalIgnoreCase));
				if (saveGameTarget != null && saveGameTarget.Enabled && saveGameTarget.AutoBackupOnExit)
				{
					TryTrigger(saveGameTarget, TriggerSource.Exit, "游戏退出后", now);
				}
			}
		}
		else
		{
			lock (_gate)
			{
				_pendingExit.Clear();
			}
		}
		if (autoState.Item3)
		{
			foreach (SaveGameTarget item2 in autoState.Item7)
			{
				if (item2.Enabled && item2.AutoTimedBackup && item2.Paths.Count != 0)
				{
					DateTimeOffset dateTimeOffset = item2.LastAutoBackupAt ?? _startedAt;
					bool flag;
					lock (_gate)
					{
						flag = _timedRetry.TryGetValue(item2.GameId, out var value) && now < value;
					}
					if (!flag && now - dateTimeOffset >= TimeSpan.FromMinutes(autoState.Item4))
					{
						TryTrigger(item2, TriggerSource.Timed, "定时备份", now);
					}
				}
			}
		}
		if (autoState.Item5)
		{
			List<string> list2;
			lock (_gate)
			{
				list2 = _pendingWatch.Where<KeyValuePair<string, DateTimeOffset>>(delegate(KeyValuePair<string, DateTimeOffset> kv)
				{
					KeyValuePair<string, DateTimeOffset> keyValuePair2 = kv;
					return keyValuePair2.Value <= now;
				}).Select(delegate(KeyValuePair<string, DateTimeOffset> kv)
				{
					KeyValuePair<string, DateTimeOffset> keyValuePair = kv;
					return keyValuePair.Key;
				}).ToList();
				foreach (string item3 in list2)
				{
					_pendingWatch.Remove(item3);
				}
			}
			{
				foreach (string gameId2 in list2)
				{
					SaveGameTarget? saveGameTarget2 = autoState.Item7.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, gameId2, StringComparison.OrdinalIgnoreCase));
					if (saveGameTarget2 != null && saveGameTarget2.Enabled && saveGameTarget2.AutoWatchBackup)
					{
						TryTrigger(saveGameTarget2, TriggerSource.Watch, "存档文件变动后", now);
					}
				}
				return;
			}
		}
		lock (_gate)
		{
			_pendingWatch.Clear();
		}
	}

	public void OnGameRunningChanged(string? gameId, bool running)
	{
		if (string.IsNullOrWhiteSpace(gameId))
		{
			return;
		}
		(bool, int, bool, int, bool, int, List<SaveGameTarget>) autoState;
		try
		{
			autoState = _saves.GetAutoState();
		}
		catch
		{
			return;
		}
		string id = gameId.Trim();
		lock (_gate)
		{
			if (running)
			{
				_runningGames.Add(id);
				_pendingExit.Remove(id);
			}
			else
			{
				if (!_runningGames.Remove(id))
				{
					return;
				}
				if (!autoState.Item1)
				{
					AddEventLocked(id, "退出后", ok: true, "游戏已退出，但「退出后自动备份」总闸是关的，未备份");
					return;
				}
				SaveGameTarget? saveGameTarget = autoState.Item7.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, id, StringComparison.OrdinalIgnoreCase));
				if (saveGameTarget != null && saveGameTarget.Enabled && saveGameTarget.AutoBackupOnExit)
				{
					int num = Math.Clamp(autoState.Item2, 0, 300);
					_pendingExit[id] = DateTimeOffset.Now.AddSeconds(num);
					AddEventLocked(id, "退出后", ok: true, $"游戏已退出，{num} 秒后自动备份（等存档落盘）");
				}
			}
		}
	}

	public object GetStatus()
	{
		lock (_gate)
		{
			return new
			{
				ok = true,
				startedAt = _startedAt,
				lastTickAt = _lastTickAt,
				lastError = _lastError,
				watcherCount = _watchers.Count - _watchFaults.Count,
				watcherExpectedCount = _expectedWatchCount,
				watcherIncomplete = _watchers.Count - _watchFaults.Count < _expectedWatchCount,
				runningGames = _runningGames.ToList(),
				pendingExit = _pendingExit.Select((KeyValuePair<string, DateTimeOffset> kv) => new
				{
					gameId = kv.Key,
					dueAt = kv.Value
				}).ToList(),
				pendingWatch = _pendingWatch.Select((KeyValuePair<string, DateTimeOffset> kv) => new
				{
					gameId = kv.Key,
					dueAt = kv.Value
				}).ToList(),
				inFlight = _inFlight.ToList(),
				events = _recent.ToList()
			};
		}
	}

	private void RetryLater(string gameId, TriggerSource source, DateTimeOffset when)
	{
		switch (source)
		{
		case TriggerSource.Exit:
			if (!_pendingExit.ContainsKey(gameId))
			{
				_pendingExit[gameId] = when;
			}
			break;
		case TriggerSource.Timed:
			_timedRetry[gameId] = when;
			break;
		case TriggerSource.Watch:
			if (!_pendingWatch.ContainsKey(gameId))
			{
				_pendingWatch[gameId] = when;
			}
			break;
		}
	}

	private void TryTrigger(SaveGameTarget target, TriggerSource source, string reason, DateTimeOffset now)
	{
		SaveGameTarget target2 = target;
		string reason2 = reason;
		if (target2.Paths.Count == 0)
		{
			return;
		}
		lock (_gate)
		{
			if (_inFlight.Contains(target2.GameId))
			{
				RetryLater(target2.GameId, source, now.AddSeconds(5.0));
				return;
			}
		}
		if (!IsStable(target2.Paths, now, out var _))
		{
			lock (_gate)
			{
				RetryLater(target2.GameId, source, now.AddSeconds(60.0));
				AddEventLocked(target2.GameId, reason2, ok: true, "存档刚有写入，仍在等待，60 秒后从同一入口重试");
				return;
			}
		}
		lock (_gate)
		{
			if (!_inFlight.Add(target2.GameId))
			{
				RetryLater(target2.GameId, source, now.AddSeconds(5.0));
				return;
			}
			if (source == TriggerSource.Timed)
			{
				_timedRetry.Remove(target2.GameId);
			}
		}
		AddEvent(target2.GameId, reason2, ok: true, "开始自动备份");
		Task.Run(delegate
		{
			SaveOperationResult saveOperationResult;
			try
			{
				var latest = _saves.TryAutoBackup(target2, source, reason2);
				if (latest == null)
				{
					lock (_gate) _inFlight.Remove(target2.GameId);
					AddEvent(target2.GameId, reason2, ok: true, "规则已变化，已取消本次自动备份");
					return;
				}
				saveOperationResult = latest;
			}
			catch (Exception ex)
			{
				saveOperationResult = new SaveOperationResult
				{
					Ok = false,
					Message = ex.Message
				};
			}
			if (saveOperationResult.Ok)
			{
				try
				{
					_saves.TouchAutoBackup(target2.GameId, DateTimeOffset.Now);
				}
				catch
				{
				}
			}
			lock (_gate)
			{
				_inFlight.Remove(target2.GameId);
				if (!saveOperationResult.Ok && (source == TriggerSource.Timed || saveOperationResult.Message.Contains("存档仍在写入", StringComparison.Ordinal) || saveOperationResult.Message.Contains("存档清单有变化", StringComparison.Ordinal)))
				{
					RetryLater(target2.GameId, source, DateTimeOffset.Now.AddSeconds(60.0));
				}
			}
			AddEvent(target2.GameId, reason2, saveOperationResult.Ok, saveOperationResult.Message);
		});
	}

	private static bool IsStable(List<string> paths, DateTimeOffset now, out DateTimeOffset newest)
	{
		newest = DateTimeOffset.MinValue;
		foreach (string path in paths)
		{
			try
			{
				if (!Directory.Exists(path))
				{
					continue;
				}
				DirectoryInfo directoryInfo = new DirectoryInfo(path);
				DateTimeOffset dateTimeOffset = new DateTimeOffset(directoryInfo.LastWriteTimeUtc, TimeSpan.Zero);
				if (dateTimeOffset > newest)
				{
					newest = dateTimeOffset;
				}
				int num = 0;
				foreach (FileInfo item in directoryInfo.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
				{
					DateTimeOffset dateTimeOffset2 = new DateTimeOffset(item.LastWriteTimeUtc, TimeSpan.Zero);
					if (dateTimeOffset2 > newest)
					{
						newest = dateTimeOffset2;
					}
					if (++num >= 50)
					{
						break;
					}
				}
			}
			catch
			{
			}
		}
		if (newest == DateTimeOffset.MinValue)
		{
			return true;
		}
		return now - newest >= TimeSpan.FromSeconds(5.0);
	}

	private void MarkWatcherFault(string path, FileSystemWatcher watcher)
	{
		lock (_gate)
		{
			if (_disposed || !_watchers.TryGetValue(path, out var current) || !ReferenceEquals(current, watcher)) return;
			if (_watchFaults.Add(path))
			{
				_lastError = "文件变动监听中断，将自动重试以补上遗漏备份。";
				AddEventLocked("", "变动监听", false, _lastError);
			}
		}
	}

	private void SyncWatchers(bool enabled, List<SaveGameTarget> games, DateTimeOffset now)
	{
		var desired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (enabled)
			foreach (var game in games.Where(g => g.Enabled && g.AutoWatchBackup))
				foreach (string path in game.Paths) desired.Add(path);

		var recovered = new List<string>();
		lock (_gate)
		{
			if (_disposed) return;
			_expectedWatchCount = desired.Count;
			foreach (var path in _watchers.Keys.Where(p => !desired.Contains(p) || _watchFaults.Contains(p)).ToArray())
			{
				var watcher = _watchers[path];
				_watchers.Remove(path);
				try { watcher.Dispose(); } catch { }
				if (desired.Contains(path)) _watchRetry[path] = now + WatchRetryDelay;
				_watchFaults.Remove(path);
			}
			foreach (var path in _watchRetry.Keys.Where(p => !desired.Contains(p)).ToArray())
				_watchRetry.Remove(path);
			foreach (string path in desired)
			{
				if (_watchers.ContainsKey(path)) continue;
				bool retry = _watchRetry.TryGetValue(path, out var retryAt);
				if (retry && now < retryAt) continue;
				FileSystemWatcher? watcher = null;
				try
				{
					watcher = _watcherFactory(path);
					watcher.IncludeSubdirectories = true;
					watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite;
					watcher.InternalBufferSize = 32768;
					var current = watcher;
					watcher.Changed += (_, e) => TrackChange(e.FullPath);
					watcher.Created += (_, e) => TrackChange(e.FullPath);
					watcher.Deleted += (_, e) => TrackChange(e.FullPath);
					watcher.Renamed += (_, e) => TrackChange(!SaveGameService.IsRestoreTransactionSidecar(Path.GetFileName(e.OldFullPath)) ? e.OldFullPath : e.FullPath);
					watcher.Error += (_, _) => MarkWatcherFault(path, current);
					_watchers[path] = watcher;
					watcher.EnableRaisingEvents = true;
					_watchRetry.Remove(path);
					if (retry) recovered.Add(path);
					AddEventLocked("", "变动监听", _watchers.Count - _watchFaults.Count == desired.Count, $"已监听 {_watchers.Count - _watchFaults.Count}/{desired.Count} 个存档目录");
					void TrackChange(string file)
					{
						lock (_gate)
							if (_disposed || !_watchers.TryGetValue(path, out var active) || !ReferenceEquals(active, current)) return;
						if (!SaveGameService.IsRestoreTransactionSidecar(Path.GetFileName(file))) OnFileTouched(path);
					}
				}
				catch (Exception ex)
				{
					_watchers.Remove(path);
					_watchFaults.Remove(path);
					try { watcher?.Dispose(); } catch { }
					_watchRetry[path] = now + WatchRetryDelay;
					_lastError = "文件监听启动失败，30秒后重试：" + ex.Message;
					AddEventLocked("", "变动监听", false, _lastError);
				}
			}
			if (_watchers.Count == desired.Count && _watchFaults.Count == 0 &&
				_lastError?.StartsWith("文件变动监听", StringComparison.Ordinal) == true)
				_lastError = null;
			if (_watchers.Count == desired.Count && _watchFaults.Count == 0 &&
				_lastError?.StartsWith("文件监听启动失败", StringComparison.Ordinal) == true)
				_lastError = null;
		}
		// 恢复后将该目录作为一次合成变动，沿已有消抖/完整快照/是否自动备份入口补做，非每次Tick全盘扫描。
		foreach (string path in recovered) OnFileTouched(path);
	}

	private void OnFileTouched(string dir)
	{
		string dir2 = dir;
		(bool, int, bool, int, bool, int, List<SaveGameTarget>) autoState;
		try
		{
			autoState = _saves.GetAutoState();
		}
		catch
		{
			return;
		}
		if (!autoState.Item5)
		{
			return;
		}
		int num = Math.Clamp(autoState.Item6, 10, 3600);
		lock (_gate)
		{
			if (_disposed) return;
			foreach (SaveGameTarget item in autoState.Item7)
			{
				if (item.Enabled && item.AutoWatchBackup && item.Paths.Any((string p) => string.Equals(p.TrimEnd(Path.DirectorySeparatorChar), dir2.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)))
				{
					_pendingWatch[item.GameId] = DateTimeOffset.Now.AddSeconds(num);
				}
			}
		}
	}

	private void PruneRemovedGames(List<SaveGameTarget> games)
	{
		lock (_gate)
		{
			HashSet<string> alive = new HashSet<string>(games.Select((SaveGameTarget g) => g.GameId), StringComparer.OrdinalIgnoreCase);
			foreach (string item in _pendingExit.Keys.Where((string k) => !alive.Contains(k)).ToList())
			{
				_pendingExit.Remove(item);
			}
			foreach (string item2 in _pendingWatch.Keys.Where((string k) => !alive.Contains(k)).ToList())
			{
				_pendingWatch.Remove(item2);
			}
			foreach (string item3 in _timedRetry.Keys.Where((string k) => !alive.Contains(k)).ToList())
			{
				_timedRetry.Remove(item3);
			}
		}
	}

	private void AddEvent(string gameId, string kind, bool ok, string message)
	{
		lock (_gate)
		{
			AddEventLocked(gameId, kind, ok, message);
		}
	}

	private void AddEventLocked(string gameId, string kind, bool ok, string message)
	{
		_recent.Insert(0, new AutoBackupEvent
		{
			At = DateTimeOffset.Now,
			GameId = gameId,
			Kind = kind,
			Ok = ok,
			Message = (message ?? string.Empty)
		});
		while (_recent.Count > 60)
		{
			_recent.RemoveAt(_recent.Count - 1);
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_disposed = true;
			foreach (FileSystemWatcher watcher in _watchers.Values)
			{
				try
				{
					watcher.EnableRaisingEvents = false;
					watcher.Dispose();
				}
				catch
				{
				}
			}
			_watchers.Clear();
			_watchRetry.Clear();
			_watchFaults.Clear();
			_expectedWatchCount = 0;
		}
	}
}
