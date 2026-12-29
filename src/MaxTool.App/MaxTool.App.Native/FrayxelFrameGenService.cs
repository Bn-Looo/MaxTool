using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Models;

namespace MaxTool.App.Native;

internal sealed class FrayxelFrameGenService : IDisposable
{
	private readonly object _gate = new object();

	private readonly string _hostExePath;

	private readonly string _dllPath;

	private Process? _proc;

	private FrameCaptureTarget? _target;

	private bool _ready;

	private string _runningToken = "";

	private EventWaitHandle? _stopEvent;

	private int _multiplier = 2;

	private string _mode = "balanced";

	private string _effectiveMode = "balanced";

	private bool _adaptiveEnabled;

	private int _targetFps = 120;

	private string _gpuLuid = string.Empty;

	private bool _smartGuard = true;

	private bool _hdrActive;

	private double _flowMs;

	private double _fusionMs;

	private bool _autoDowngraded;

	private string _smartNotice = string.Empty;

	private string _hotkey = "Ctrl+Alt+F";

	private string _lastError = string.Empty;

	private long _lastMetricsBroadcastTick;

	private long _lastMetricsLogTick;

	private readonly object _logGate = new object();

	private readonly string _logPath;

	private bool _gpusProbed;

	private long _lastGpuProbeTick;

	private int _gpuProbeInFlight;
    private long _gpuProbeGeneration;
    private long _inFlightGpuProbeGeneration;
    private long _gpuSelectionRevision;
    private bool _gpuRefreshRequested;


	private List<FrayxelGpuOption> _availableGpus = new List<FrayxelGpuOption>();

	private bool _disposed;

	public bool IsAvailable
	{
		get
		{
			if (File.Exists(_hostExePath))
			{
				return File.Exists(_dllPath);
			}
			return false;
		}
	}

	public bool IsRunning
	{
		get
		{
			lock (_gate)
			{
				Process? proc = _proc;
				return proc != null && !proc.HasExited;
			}
		}
	}

	public event Action? StatusChanged;

	public event Action? HostStopped;

	public FrayxelFrameGenService(string? hostDirectory = null)
	{
		string path = hostDirectory ?? Path.Combine(AppContext.BaseDirectory, "tools", "FrameGenHost");
		_hostExePath = Path.Combine(path, "MaxTool.FrameGenHost.exe");
		_dllPath = Path.Combine(path, "frayxel_gpu.dll");
		_logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "framegen-debug.log");
	}

	private void AppendLog(string message)
	{
		try
		{
			lock (_logGate)
			{
				string? directoryName = Path.GetDirectoryName(_logPath);
				if (!string.IsNullOrEmpty(directoryName))
				{
					Directory.CreateDirectory(directoryName);
				}
				FileInfo fileInfo = new FileInfo(_logPath);
				if (fileInfo.Exists && fileInfo.Length > 262144)
				{
					File.WriteAllText(_logPath, string.Empty);
				}
				File.AppendAllText(_logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
			}
		}
		catch
		{
		}
	}

	public static string NormalizeMode(string? mode)
	{
		string text = (mode ?? "").Trim().ToLowerInvariant();
		if (text == "performance")
		{
			return "performance";
		}
		if (text == "standard")
		{
			return "standard";
		}
		return "balanced";
	}

	public static string FormatModeLabel(string mode)
	{
		string text = NormalizeMode(mode);
		if (!(text == "standard"))
		{
			if (text == "performance")
			{
				return "性能版";
			}
			return "平衡版";
		}
		return "标准版";
	}

	public void ApplySettings(AppSettings settings)
	{
		lock (_gate)
		{
			_multiplier = Math.Clamp(settings.FrayxelMultiplier, 2, 6);
			_mode = NormalizeMode(settings.FrayxelMode);
			_effectiveMode = _mode;
			_adaptiveEnabled = settings.FrayxelAdaptiveEnabled;
			_targetFps = Math.Clamp((settings.FrayxelTargetFps <= 0) ? 120 : settings.FrayxelTargetFps, 60, 240);
			_gpuLuid = NormalizeGpuLuid(settings.FrayxelGpuLuid);
            _gpuSelectionRevision++;
			_smartGuard = settings.FrayxelSmartGuard;
			_hotkey = (string.IsNullOrWhiteSpace(settings.FrayxelHotkey) ? "Ctrl+Alt+F" : settings.FrayxelHotkey.Trim());
		}
	}

	public void SetSmartNotice(string? notice)
	{
		lock (_gate)
		{
			_smartNotice = (notice ?? string.Empty).Trim();
		}
	}

    public void InvalidateGpuCache()
    {
        lock (_gate)
        {
            _gpuProbeGeneration++;
            _gpusProbed = false;
            _lastGpuProbeTick = 0L;
            // Do not present the previous attachment's options as current.
            // Preserve the user's chosen LUID until a fresh nonempty result.
            _availableGpus = new List<FrayxelGpuOption>();
        }
    }

    internal static bool CanPublishGpuProbe(long requestGeneration, long currentGeneration, bool disposed)
        => !disposed && requestGeneration == currentGeneration;

    internal static bool CanClearGpuSelection(long requestedSelectionRevision, long currentSelectionRevision, string requestedSelection, string currentSelection)
        => requestedSelectionRevision == currentSelectionRevision && string.Equals(requestedSelection, currentSelection, StringComparison.OrdinalIgnoreCase);

    public void RefreshGpusIfNeeded(bool force = false)
    {
        long generation;
        long selectionRevision;
        string requestedSelection;
        lock (_gate)
        {
            if (_disposed || !IsAvailable) return;
            long now = Environment.TickCount64;
            if (!force && (_gpusProbed || (_lastGpuProbeTick != 0L && now - _lastGpuProbeTick < 5000L))) return;
            if (_gpuProbeInFlight != 0)
            {
                if (_inFlightGpuProbeGeneration != _gpuProbeGeneration) _gpuRefreshRequested = true;
                return;
            }
            _gpuProbeInFlight = 1;
            generation = _inFlightGpuProbeGeneration = _gpuProbeGeneration;
            selectionRevision = _gpuSelectionRevision;
            requestedSelection = _gpuLuid;
        }
        try
        {
            List<FrayxelGpuOption> list = ProbeGpusSafe();
            string? clearedSelection = null;
            lock (_gate)
            {
                if (!CanPublishGpuProbe(generation, _gpuProbeGeneration, _disposed)) return;
                _lastGpuProbeTick = Environment.TickCount64;
                _gpusProbed = list.Count > 0;
                _availableGpus = list;
                if (list.Count > 0 && !string.IsNullOrEmpty(_gpuLuid) &&
                    CanClearGpuSelection(selectionRevision, _gpuSelectionRevision, requestedSelection, _gpuLuid))
                {
                    bool matches = false;
                    foreach (FrayxelGpuOption option in list)
                    {
                        if (string.Equals(option.Luid, _gpuLuid, StringComparison.OrdinalIgnoreCase)) { matches = true; break; }
                    }
                    if (!matches)
                    {
                        clearedSelection = _gpuLuid;
                        _gpuLuid = string.Empty;
                        _gpuSelectionRevision++;
                    }
                }
            }
            if (clearedSelection != null) AppendLog("stale gpuLuid cleared after fresh topology probe: " + clearedSelection);
        }
        finally
        {
            bool rerun;
            lock (_gate)
            {
                _gpuProbeInFlight = 0;
                // One coalesced request for a newer generation; never start
                // a second concurrent host or re-run an old successful probe.
                rerun = !_disposed && _gpuRefreshRequested && _gpuProbeGeneration != generation;
                _gpuRefreshRequested = false;
            }
            if (rerun) _ = Task.Run(() => RefreshGpusIfNeeded(force: false));
        }
    }

	private List<FrayxelGpuOption> ProbeGpusSafe()
	{
		List<FrayxelGpuOption> list = new List<FrayxelGpuOption>();
		try
		{
			if (!IsAvailable)
			{
				return list;
			}
			FileInfo fileInfo = new FileInfo(_dllPath);
			if (!fileInfo.Exists || fileInfo.Length < 4096)
			{
				return list;
			}
			using Process? process = Process.Start(new ProcessStartInfo
			{
				FileName = _hostExePath,
				Arguments = "--list-gpus",
				WorkingDirectory = Path.GetDirectoryName(_hostExePath),
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true
			});
			if (process == null)
			{
				return list;
			}
            string text;
            using (var timeout = new CancellationTokenSource(3500))
            {
                try
                {
                    var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                    var error = process.StandardError.ReadToEndAsync(timeout.Token);
                    process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
                    Task.WhenAll(output, error).WaitAsync(timeout.Token).GetAwaiter().GetResult();
                    text = output.GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                    try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                    return list;
                }
            }

			if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(text))
			{
				return list;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(text.Trim());
			if (jsonDocument.RootElement.ValueKind != JsonValueKind.Array)
			{
				return list;
			}
			foreach (JsonElement item in jsonDocument.RootElement.EnumerateArray())
			{
				JsonElement value;
				string text2 = (item.TryGetProperty("luid", out value) ? (value.GetString() ?? "") : "");
				JsonElement value2;
				string text3 = (item.TryGetProperty("name", out value2) ? (value2.GetString() ?? "") : "");
				JsonElement value3;
				bool flag = item.TryGetProperty("isIntegrated", out value3) && value3.ValueKind == JsonValueKind.True;
				JsonElement value4;
				long value5;
				long vramMb = ((item.TryGetProperty("vramMb", out value4) && value4.TryGetInt64(out value5)) ? value5 : 0);
				if (!string.IsNullOrWhiteSpace(text2) && !string.IsNullOrWhiteSpace(text3))
				{
					string text4 = (flag ? "核显" : "独显");
					list.Add(new FrayxelGpuOption
					{
						Luid = text2.ToLowerInvariant(),
						Name = text3,
						RoleLabel = text4 + " · " + text3,
						IsIntegrated = flag,
						VramMb = vramMb
					});
				}
			}
		}
		catch
		{
		}
		return list;
	}

	private static string NormalizeGpuLuid(string? luid)
	{
		string text = (luid ?? string.Empty).Trim().ToLowerInvariant();
		if (string.IsNullOrEmpty(text) || text == "0" || text == "auto")
		{
			return string.Empty;
		}
		if (text.Length > 16)
		{
			return string.Empty;
		}
		string text2 = text;
		foreach (char c in text2)
		{
			if ((c < '0' || c > '9') && (c < 'a' || c > 'f'))
			{
				return string.Empty;
			}
		}
		return text;
	}

	public FrayxelStatusDto GetStatus()
	{
		RefreshGpusIfNeeded();
		lock (_gate)
		{
			Process? proc = _proc;
			bool flag = proc != null && !proc.HasExited;
			bool ready = _ready && flag;
			return new FrayxelStatusDto
			{
				RunningToken = _runningToken,
				TargetTitle = (_target?.Title ?? ""),
				Available = IsAvailable,
				Running = flag,
				Ready = ready,
				Multiplier = _multiplier,
				Mode = _mode,
				EffectiveMode = (flag ? _effectiveMode : _mode),
				AdaptiveEnabled = _adaptiveEnabled,
				TargetFps = _targetFps,
				GpuLuid = _gpuLuid,
				SmartGuard = _smartGuard,
				HdrActive = (flag && _hdrActive),
				FlowMs = (flag ? _flowMs : 0.0),
				FusionMs = (flag ? _fusionMs : 0.0),
				AutoDowngraded = (flag && _autoDowngraded),
				SmartNotice = _smartNotice,
				Hotkey = _hotkey,
				LastError = _lastError,
				AvailableGpus = new List<FrayxelGpuOption>(_availableGpus)
			};
		}
	}

	public (bool Ok, string Message) Toggle(int? overrideMultiplier = null, string? overrideMode = null, FrameCaptureTarget? target = null)
	{
		bool flag = false;
		(bool, string) result;
		lock (_gate)
		{
			if (_disposed)
			{
				return (Ok: false, Message: "服务已关闭");
			}
			Process? proc = _proc;
			if (proc != null && !proc.HasExited)
			{
				if (target == null || !target.SameWindow(_target))
				{
					return (Ok: false, Message: "当前目标已变更，未切换插帧");
				}
				StopLocked();
				_lastError = string.Empty;
				_smartNotice = string.Empty;
				flag = true;
				result = (true, "已关闭内置窗口插帧");
			}
			else
			{
				result = StartLocked(overrideMultiplier ?? _multiplier, (overrideMode != null) ? NormalizeMode(overrideMode) : _mode, _adaptiveEnabled, _targetFps, _gpuLuid, _smartGuard, target);
			}
		}
		if (flag)
		{
			this.HostStopped?.Invoke();
		}
		return result;
	}

	public (bool Ok, string Message) ApplyLiveUpdate(int? multiplier, string? mode, bool? wantRunning, FrameCaptureTarget? target = null, bool? adaptiveEnabled = null, int? targetFps = null, string? gpuLuid = null, bool? smartGuard = null)
	{
		bool flag = false;
		(bool, string) result;
		lock (_gate)
		{
			if (_disposed)
			{
				return (Ok: false, Message: "服务已关闭");
			}
			Process? proc = _proc;
			bool flag2 = proc != null && !proc.HasExited;
			if (flag2 && (target == null || !target.SameWindow(_target)) && wantRunning != false && (wantRunning.HasValue || (!smartGuard.HasValue && gpuLuid == null && !targetFps.HasValue)))
			{
				return (Ok: false, Message: "目标窗口已变更，当前插帧保持不变");
			}
			int num = (multiplier.HasValue ? Math.Clamp(multiplier.Value, 2, 6) : _multiplier);
			string text = (string.IsNullOrWhiteSpace(mode) ? _mode : NormalizeMode(mode));
			bool flag3 = adaptiveEnabled ?? _adaptiveEnabled;
			int num2 = (targetFps.HasValue ? Math.Clamp(targetFps.Value, 60, 240) : _targetFps);
			string text2 = ((gpuLuid != null) ? NormalizeGpuLuid(gpuLuid) : _gpuLuid);
			bool flag4 = smartGuard ?? _smartGuard;
			bool flag5 = num != _multiplier || !string.Equals(text, _mode, StringComparison.Ordinal) || flag3 != _adaptiveEnabled || num2 != _targetFps || !string.Equals(text2, _gpuLuid, StringComparison.Ordinal) || flag4 != _smartGuard;
			if (wantRunning == false)
			{
				if (flag2 && (target == null || !target.SameWindow(_target)))
				{
					return (Ok: false, Message: "目标窗口已变更，未关闭其他窗口的插帧");
				}
				StopLocked();
				_lastError = string.Empty;
				_smartNotice = string.Empty;
				flag = true;
				result = (true, "已关闭内置窗口插帧");
			}
			else if (flag2 && wantRunning.GetValueOrDefault() && !flag5 && target != null && target.SameWindow(_target))
			{
				string text3 = (_adaptiveEnabled ? $"自适应 {_targetFps}FPS" : $"×{_multiplier}");
				result = (true, _ready ? ("插帧 " + text3 + " · " + target.Title) : ("等待插帧 " + text3 + " · " + target.Title));
			}
			else if (wantRunning.GetValueOrDefault() || (flag2 && flag5 && target != null && target.SameWindow(_target)))
			{
				result = StartLocked(num, text, flag3, num2, text2, flag4, target);
			}
			else
			{
				_multiplier = num;
				_mode = text;
				_effectiveMode = text;
				_adaptiveEnabled = flag3;
				_targetFps = num2;
				_gpuLuid = text2;
            _gpuSelectionRevision++;
				_smartGuard = flag4;
				string value = (_adaptiveEnabled ? $"自适应 {_targetFps}FPS" : $"{_multiplier}X");
				result = (true, $"已保存内置窗口插帧参数（{value} · {FormatModeLabel(_mode)}）");
			}
		}
		if (flag)
		{
			this.HostStopped?.Invoke();
		}
		return result;
	}

	internal FrameCaptureTarget? BoundTarget(string? token)
	{
		lock (_gate)
		{
			return (_target != null && token == _runningToken) ? _target : null;
		}
	}

	internal bool OwnsWindow(int pid, long birth, nint hwnd, int hostPid)
	{
		lock (_gate)
		{
			if (_ready)
			{
				Process? proc = _proc;
				if (proc != null && !proc.HasExited && proc.Id == hostPid)
				{
					FrameCaptureTarget? target = _target;
					if (target != null && target.Pid == pid && target.Birth == birth && target.Window == hwnd)
					{
						return true;
					}
				}
			}
			return false;
		}
	}

	public bool OwnsOutput(string? gameId, long generation, int pid, long birth, nint hwnd, int hostPid)
	{
		lock (_gate)
		{
			if (_ready)
			{
				Process? proc = _proc;
				if (proc != null && !proc.HasExited && proc.Id == hostPid)
				{
					FrameCaptureTarget? target = _target;
					if (target != null && target.Pid == pid && target.Birth == birth && target.Generation == generation && target.Window == hwnd && target.GameId == gameId)
					{
						return true;
					}
				}
			}
			return false;
		}
	}

	public void Stop()
	{
		bool flag;
		lock (_gate)
		{
			flag = _proc != null && !_proc.HasExited;
			StopLocked();
			_smartNotice = string.Empty;
		}
		if (flag)
		{
			this.HostStopped?.Invoke();
		}
	}

	private (bool Ok, string Message) StartLocked(int multiplier, string mode, bool adaptiveEnabled, int targetFps, string gpuLuid, bool smartGuard, FrameCaptureTarget? target = null)
	{
		if (target == null)
		{
			return (Ok: false, Message: "没有可核验的前台目标；请切回目标窗口后重开侧栏。");
		}
		if (!IsAvailable)
		{
			_lastError = "未找到内置帧跃引擎 (tools\\FrameGenHost)";
			return (Ok: false, Message: _lastError);
		}
		StopLocked();
		_multiplier = Math.Clamp(multiplier, 2, 6);
		_mode = NormalizeMode(mode);
		_effectiveMode = _mode;
		_adaptiveEnabled = adaptiveEnabled;
		_targetFps = Math.Clamp(targetFps, 60, 240);
		_gpuLuid = NormalizeGpuLuid(gpuLuid);
        _gpuSelectionRevision++;
		_smartGuard = smartGuard;
		_hdrActive = false;
		_flowMs = 0.0;
		_fusionMs = 0.0;
		_autoDowngraded = false;
		_smartNotice = string.Empty;
		try
		{
			string text = $"Local\\MaxToolFrameGenStop_{Guid.NewGuid():N}";
			_stopEvent = new EventWaitHandle(initialState: false, EventResetMode.ManualReset, text);
			ulong value = (nuint)target.Window;
			int value2 = (_adaptiveEnabled ? _targetFps : 0);
			string value3 = (string.IsNullOrEmpty(_gpuLuid) ? "" : (" --gpu-luid " + _gpuLuid));
			int value4 = (_smartGuard ? 1 : 0);
			ProcessStartInfo startInfo = new ProcessStartInfo
			{
				FileName = _hostExePath,
				Arguments = $"--run --multiplier {_multiplier} --mode {_mode} --adaptive {value2}{value3} --auto-downgrade {value4} --hwnd {value} --target-pid {target.Pid} --birth {new DateTime(target.Birth, DateTimeKind.Utc).ToFileTimeUtc()} --parent-pid {Environment.ProcessId} --stop-event {text}",
				WorkingDirectory = Path.GetDirectoryName(_hostExePath),
				UseShellExecute = false,
				RedirectStandardOutput = true,
				CreateNoWindow = true
			};
			Process? proc = Process.Start(startInfo);
			if (proc == null)
			{
				_stopEvent.Dispose();
				_stopEvent = null;
				_lastError = "启动帧跃宿主失败";
				return (Ok: false, Message: _lastError);
			}
			_proc = proc;
			_runningToken = Guid.NewGuid().ToString("N");
			_target = target;
			_ready = false;
			_lastError = string.Empty;
			AppendLog($"start mult={_multiplier} mode={_mode} adaptive={_adaptiveEnabled} targetFps={_targetFps} gpu={((_gpuLuid.Length > 0) ? _gpuLuid : "auto")} smart={_smartGuard} pid={target.Pid} hwnd=0x{value:X} title={target.Title}");
			try
			{
				proc.OutputDataReceived += delegate(object _, DataReceivedEventArgs line)
				{
					string? data = line.Data;
					if (!string.IsNullOrEmpty(data))
					{
						bool flag2 = false;
						string? text4 = null;
						lock (_gate)
						{
							if (_proc != proc || proc.HasExited)
							{
								return;
							}
							if (data == "MAXTOOL_GENERATED_PRESENTED")
							{
								if (!_ready)
								{
									_ready = true;
									flag2 = true;
									text4 = "ready: MAXTOOL_GENERATED_PRESENTED";
								}
							}
							else if (data.StartsWith("MAXTOOL_HDR_ACTIVE ", StringComparison.Ordinal))
							{
								bool flag3 = data.EndsWith("1", StringComparison.Ordinal);
								text4 = $"hdr_active={flag3}";
								if (_hdrActive != flag3)
								{
									_hdrActive = flag3;
									flag2 = true;
								}
							}
							else if (data.StartsWith("MAXTOOL_HDR_REASON ", StringComparison.Ordinal))
							{
								string text5 = data.Substring("MAXTOOL_HDR_REASON ".Length).Trim();
								text4 = "hdr_reason=" + text5;
								_smartNotice = ((text5 == "swapchain_scrgb_unsupported") ? "当前显示链不支持 scRGB HDR，已回退 SDR 输出" : "HDR 输出校验未通过，已回退 SDR 输出");
								flag2 = true;
							}
							else if (data.StartsWith("MAXTOOL_AUTO_DOWNGRADE ", StringComparison.Ordinal))
							{
								string text6 = NormalizeMode(data.Substring("MAXTOOL_AUTO_DOWNGRADE ".Length));
								_effectiveMode = text6;
								_autoDowngraded = true;
								_smartNotice = "显卡高负载，已自动切换" + FormatModeLabel(text6) + "保流畅";
								text4 = "auto_downgrade=" + text6;
								flag2 = true;
							}
							else if (data.StartsWith("MAXTOOL_ERROR ", StringComparison.Ordinal))
							{
								string text7 = data.Substring("MAXTOOL_ERROR ".Length).Trim();
								text4 = "host_error=" + text7;
								_lastError = ((text7 == "device_lost" || text7.StartsWith("device_lost ", StringComparison.Ordinal)) ? "图形设备已重置，插帧已停止" : ("帧宿主错误：" + text7));
								flag2 = true;
							}
							else if (data.StartsWith("MAXTOOL_METRICS ", StringComparison.Ordinal))
							{
								string text8 = data.Substring("MAXTOOL_METRICS ".Length);
								TryApplyMetricsLocked(text8);
								long tickCount = Environment.TickCount64;
								if (tickCount - _lastMetricsLogTick >= 5000)
								{
									_lastMetricsLogTick = tickCount;
									text4 = "metrics " + text8;
								}
								if (tickCount - _lastMetricsBroadcastTick >= 1800)
								{
									_lastMetricsBroadcastTick = tickCount;
									flag2 = true;
								}
							}
						}
						if (text4 != null)
						{
							AppendLog(text4);
						}
						if (flag2)
						{
							this.StatusChanged?.Invoke();
						}
					}
				};
				proc.Exited += delegate
				{
					bool flag = false;
					string? text2 = null;
					lock (_gate)
					{
						if (_proc == proc)
						{
							int exitCode = proc.ExitCode;
							string text3 = exitCode switch
							{
								10 => "目标窗口已变更或未回到前台", 
								11 => "帧引擎加载失败", 
								12 => "图形设备初始化失败", 
								13 => "插帧流初始化失败", 
								14 => "输出窗口创建失败", 
								15 => "未能捕获所选窗口", 
								16 => "采集或渲染中断", 
								18 => "前台窗口已变更，插帧已停止", 
								17 => "目标已在前台 20 秒，未能呈现插帧输出", 
								0 => _ready ? "目标窗口已结束" : "宿主退出，未取得首个插帧输出", 
								_ => $"帧宿主异常退出（{exitCode}）", 
							};
							_lastError = text3;
							text2 = $"exit code={exitCode} ready={_ready} msg={text3}";
							_ready = false;
							_hdrActive = false;
							_flowMs = 0.0;
							_fusionMs = 0.0;
							_autoDowngraded = false;
							_smartNotice = string.Empty;
							_runningToken = "";
							_target = null;
							_proc = null;
							try
							{
								_stopEvent?.Dispose();
							}
							catch
							{
							}
							_stopEvent = null;
							flag = !_disposed;
						}
					}
					if (text2 != null)
					{
						AppendLog(text2);
					}
					if (flag)
					{
						proc.Dispose();
						this.HostStopped?.Invoke();
						this.StatusChanged?.Invoke();
					}
				};
				proc.EnableRaisingEvents = true;
				proc.BeginOutputReadLine();
			}
			catch
			{
				StopLocked();
				_lastError = "无法确认宿主输出，已取消启动";
				return (Ok: false, Message: _lastError);
			}
			string value5 = (_adaptiveEnabled ? $"自适应 {_targetFps}FPS" : $"×{_multiplier}");
			return (Ok: true, Message: $"请求插帧 {value5} · {FormatModeLabel(_mode)} · {target.Title}");
		}
		catch (Exception ex)
		{
			_lastError = "启动帧跃插帧失败：" + ex.Message;
			return (Ok: false, Message: _lastError);
		}
	}

	private void TryApplyMetricsLocked(string json)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			JsonElement rootElement = jsonDocument.RootElement;
			if (rootElement.TryGetProperty("hdr", out var value) && value.TryGetInt32(out var value2))
			{
				_hdrActive = value2 != 0;
			}
			if (rootElement.TryGetProperty("mode", out var value3) && value3.ValueKind == JsonValueKind.String)
			{
				_effectiveMode = NormalizeMode(value3.GetString());
			}
			if (rootElement.TryGetProperty("flowMs", out var value4) && value4.TryGetDouble(out var value5))
			{
				_flowMs = Math.Round(value5, 2);
			}
			if (rootElement.TryGetProperty("fusionMs", out var value6) && value6.TryGetDouble(out var value7))
			{
				_fusionMs = Math.Round(value7, 2);
			}
			if (rootElement.TryGetProperty("downgraded", out var value8) && value8.ValueKind == JsonValueKind.True)
			{
				_autoDowngraded = true;
			}
		}
		catch
		{
		}
	}

	private void StopLocked()
	{
		bool flag = _proc != null;
		try
		{
			_stopEvent?.Set();
		}
		catch
		{
		}
		bool confirmedExited = true;
		Process? proc = _proc;
		if (proc != null)
		{
			try
			{
				if (!proc.HasExited && !proc.WaitForExit(1200))
				{
					proc.Kill(entireProcessTree: true);
					confirmedExited = proc.WaitForExit(1500) || proc.HasExited;
				}
			}
			catch
			{
				try { confirmedExited = proc.HasExited; } catch { confirmedExited = false; }
			}
		}
		if (!confirmedExited)
		{
			_ready = false;
			_lastError = "插帧宿主仍在退出中，保留实例引用待重试";
			AppendLog("stop pending: host process still exiting");
			return;
		}
		try
		{
			_stopEvent?.Dispose();
		}
		catch
		{
		}
		try
		{
			_proc?.Dispose();
		}
		catch
		{
		}
		_stopEvent = null;
		_proc = null;
		_target = null;
		_runningToken = "";
		_ready = false;
		_hdrActive = false;
		_flowMs = 0.0;
		_fusionMs = 0.0;
		_autoDowngraded = false;
		if (flag)
		{
			AppendLog("stop requested");
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (!_disposed)
			{
				_disposed = true;
				StopLocked();
			}
		}
	}
}
