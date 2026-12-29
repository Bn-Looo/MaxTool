#define TRACE
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using MaxTool.App.Native;
using MaxTool.App.Services;
using MaxTool.Core.Components;
using MaxTool.Core.Config;
using MaxTool.Core.Diagnostics;
using MaxTool.Core.Discovery;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;
using MaxTool.Core.Process;
using MaxTool.Core.Saves;
using MaxTool.Core.Scheduling;
using MaxTool.Core.Services;
using MaxTool.Core.Trainers;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Bridge;

public sealed class WebUiBridge : IDisposable
{
	private sealed record GameDirectory(IReadOnlyList<GameEntry> Entries, string Revision);

	private readonly record struct EgpuOffsetView(int MemOffsetMhz, int CoreOffsetMhz, int VoltCapMv, bool MemOffsetFromCard, bool CoreOffsetFromCard, bool VoltCapFromCard, int? LiveMemOffsetMhz, bool MemOffsetDiffersFromCard, int? LiveCoreOffsetMhz, bool CoreOffsetDiffersFromCard, int? LiveVoltCapMv, bool VoltCapDiffersFromCard);

	private sealed class EgpuPlanRecord
	{
		public string Id { get; set; } = string.Empty;


		public string Label { get; set; } = string.Empty;


		public string Proposal { get; set; } = string.Empty;


		public int CapMv { get; set; }

		public double CapMhz { get; set; }

		public double PerfPercent { get; set; }

		public string CreatedAt { get; set; } = string.Empty;

	}

	private readonly record struct EgpuApplyValues(int CoreOffsetMhz, int MemOffsetMhz, int VoltCapMv);

	private sealed record SnapshotPaths(string SettingsFilePath, string UserDataDirectory, string LogDirectory, string ComponentsDirectory);

	private sealed record InjectRequest(string GameId, string PresetId, bool AllowAntiCheat, OptiScalerConfig Config);

	private sealed class VerifyMemoryPowerBackend : IPowerSchemeBackend
	{
		private readonly Guid _scheme = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");

		private readonly Dictionary<(Guid, Guid), (uint Ac, uint Dc)> _values = new Dictionary<(Guid, Guid), (uint, uint)>();

		private Guid _overlay = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");

		public Guid GetActiveScheme()
		{
			return _scheme;
		}

		public bool TryReadAcDcValues(Guid scheme, Guid subGroup, Guid setting, out uint acValue, out uint dcValue)
		{
			if (_values.TryGetValue((subGroup, setting), out (uint, uint) value))
			{
				(acValue, dcValue) = value;
				return true;
			}
			acValue = 50u;
			dcValue = 50u;
			return true;
		}

		public bool TryWriteAcDcValues(Guid scheme, Guid subGroup, Guid setting, uint acValue, uint dcValue)
		{
			_values[(subGroup, setting)] = (acValue, dcValue);
			return true;
		}

		public bool ActivateScheme(Guid scheme)
		{
			return true;
		}

		public bool TryGetOverlayScheme(out Guid overlayScheme)
		{
			overlayScheme = _overlay;
			return true;
		}

		public bool TrySetOverlayScheme(Guid overlayScheme)
		{
			_overlay = overlayScheme;
			return true;
		}
	}

	private readonly record struct SmartFpsTdpValues(bool Enabled, int TargetFps, int MinWatts, int MaxWatts);

	private sealed record PowerStageDraft(List<int> Presets, bool Flat, bool Unlocked, int SlowWatts, int FastWatts);

	private sealed record FanRequest(string Mode, int ManualPercent, List<FanCurveProfile> Curves, string CurveId, int RiseDelaySeconds, bool ExternalFanControl, string ExternalFanMode, int ExternalFanPercent);

	private readonly record struct GyroCapture(string? Activation, bool CancelledByEsc);

	private readonly record struct DiagnosticBundleOptions(bool IncludeDetails, bool IncludeSettings, string FrontendErrors);

	private readonly record struct BoardIdentity(string Manufacturer, string Product, string BoardProduct, string BoardRevision, string BiosVersion);

	private sealed class ActionProgress<T> : IProgress<T>
	{
		private readonly Action<T> _action;

		public ActionProgress(Action<T> action)
		{
			_action = action;
		}

		public void Report(T value)
		{
			_action(value);
		}
	}

	private sealed record DockTimelineEntry(DateTimeOffset AtUtc, string Phase, string Connection, string[]? WindowsDisplayPaths, bool? DisplayService, bool? ContainerService, string Tuning)
	{
		public DockDisplayEvidence DisplayEvidence => new DockDisplayEvidence(WindowsDisplayPaths);
	}

	private sealed record DockGameObservation(SystemControlState State, DateTime At);

	private sealed record EgpuTarget(string Identity, long Generation, long Epoch);

	private sealed record PendingLocalShortcut(string Ticket, string GameId, GameLocalAppShortcut Entry, long Expires);

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SignatureFile
	{
		public int Size;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string Path;

		public nint Handle;

		public nint Subject;
	}

	private struct SignaturePolicy
	{
		public int Size;

		public nint CallbackData;

		public nint ClientData;

		public uint UiChoice;

		public uint RevocationChecks;

		public uint UnionChoice;

		public nint File;

		public uint StateAction;

		public nint State;

		public nint Url;

		public uint ProviderFlags;

		public uint UiContext;

		public nint SignatureSettings;
	}

	private sealed class GamePerformanceRun
	{
		private readonly record struct StreamKey(string Source, string Stream, int Pid, long Birth);

		private sealed class Segment
		{
			[CompilerGenerated]
			private StreamKey _003Ckey_003EP;

			[CompilerGenerated]
			private int _003CstartSeconds_003EP;

			public readonly StreamKey Key;

			public Guid NativeId;

			public GamePresentSummary? NativeSummary;

			public readonly int StartSecond;

			public int? LastSecond;

			public int SampleCount;

			public long TotalFps;

			public bool HasEvidence
			{
				get
				{
					if (SampleCount <= 0)
					{
						return (object?)NativeSummary != null;
					}
					return true;
				}
			}

			public Segment(StreamKey key, Guid nativeId, int startSeconds)
			{
				_003Ckey_003EP = key;
				_003CstartSeconds_003EP = startSeconds;
				Key = _003Ckey_003EP;
				NativeId = nativeId;
				StartSecond = _003CstartSeconds_003EP;
			}

			public GamePerformanceSource Render()
			{
				return new GamePerformanceSource(_003Ckey_003EP.Source, _003Ckey_003EP.Pid, SampleCount, NativeSummary?.AverageFps ?? Math.Round((double)TotalFps / (double)SampleCount, 1), NativeSummary?.OnePercentLowFps, NativeSummary?.IntervalCount ?? 0, _003CstartSeconds_003EP, LastSecond, NativeSummary?.FramesAtLeast50Ms, NativeSummary?.FramesAtLeast100Ms);
			}
		}

		[CompilerGenerated]
		private GameActivitySnapshot _003Cgame_003EP;

		[CompilerGenerated]
		private DateTime _003Cstarted_003EP;

		[CompilerGenerated]
		private long _003CstartedTick_003EP;

		[CompilerGenerated]
		private long _003CoptInUtcTicks_003EP;

		private const int MaxSegments = 48;

		private readonly List<GamePerformanceSource> _finished;

		private readonly HashSet<Guid> _finishedNative;

		private Segment? _active;

		private bool _coverageLimited;

		private readonly GamePerformanceTimeline _timeline;

		private long? _lastEtwStamp;

		private long? _lastRtssStamp;

		private Guid? _firstNativeId;

		public string GameId => _003Cgame_003EP.GameId ?? string.Empty;

		public Guid ReportSession { get; }

		public bool HasEvidence
		{
			get
			{
				if (!_timeline.HasEvidence && _finished.Count <= 0)
				{
					return _active?.HasEvidence ?? false;
				}
				return true;
			}
		}

		public GamePerformanceRun(GameActivitySnapshot game, DateTime started, long startedTick, long optInUtcTicks)
		{
			_003Cgame_003EP = game;
			_003Cstarted_003EP = started;
			_003CstartedTick_003EP = startedTick;
			_003CoptInUtcTicks_003EP = optInUtcTicks;
			_finished = new List<GamePerformanceSource>();
			_finishedNative = new HashSet<Guid>();
			_timeline = new GamePerformanceTimeline();
			ReportSession = Guid.NewGuid();
		}

		private int Elapsed(long nowTick)
		{
			return (int)Math.Clamp((nowTick - _003CstartedTick_003EP) / 1000, 0L, 2147483647L);
		}

		public bool Owns(GameActivitySnapshot current)
		{
			if (current.State == GameActivityState.Verified && current.ProcessId == _003Cgame_003EP.ProcessId && current.StartTimeUtcTicks == _003Cgame_003EP.StartTimeUtcTicks)
			{
				return string.Equals(current.GameId, _003Cgame_003EP.GameId, StringComparison.OrdinalIgnoreCase);
			}
			return false;
		}

		public void BreakSegment()
		{
			Segment? active = _active;
			if (active != null && active.HasEvidence)
			{
				if (active.NativeId != Guid.Empty)
				{
					_finishedNative.Add(active.NativeId);
				}
				_finished.Add(active.Render());
			}
			_active = null;
		}

		public void Observe(HardwareDaemonStatus sample, GamePerformanceSensors sensors, long nowTick)
		{
			int num = Elapsed(nowTick);
			bool flag = !sample.DesktopMode && sample.HasFreshGameFps(nowTick) && sample.FpsTargetPid == _003Cgame_003EP.ProcessId && sample.FpsPid == _003Cgame_003EP.ProcessId;
			if (flag)
			{
				string gameFpsSource = sample.GameFpsSource;
				flag = ((gameFpsSource == "etw" || gameFpsSource == "rtss") ? true : false);
			}
			if (!flag || !GamePresentAccumulator.PrimaryReadingMatches(_003Cgame_003EP.ProcessId, sample.FpsPid, _003Cgame_003EP.StartTimeUtcTicks, DateTime.UtcNow.Ticks, (int)(nowTick - sample.GameFpsObservedAtMs)))
			{
				_timeline.Observe(num, null, null, sensors);
				BreakSegment();
				return;
			}
			bool num2 = sample.GameFpsSource == "etw";
			ref long? reference = ref num2 ? ref _lastEtwStamp : ref _lastRtssStamp;
			bool flag2 = reference != sample.GameFpsSampleStamp && IsOrdinaryGameFpsWindowVerified(_003Cgame_003EP, sample) && GamePresentAccumulator.CoversObservationStart(_003CstartedTick_003EP, sample.GameFpsObservedAtMs, FpsWindowWidth(sample));
			if (flag2)
			{
				reference = sample.GameFpsSampleStamp;
			}
			_timeline.Observe(num, sample.GameFpsSource, flag2 ? new int?(sample.CurrentFps) : null, sensors);
			StreamKey streamKey = new StreamKey(sample.GameFpsSource, sample.GameFpsStream, _003Cgame_003EP.ProcessId, _003Cgame_003EP.StartTimeUtcTicks);
			GamePresentSummary? gamePresentSummary = (num2 ? sample.NativeGamePresentSummary : null);
			Guid guid = gamePresentSummary?.SegmentId ?? Guid.Empty;
			if (guid != Guid.Empty)
			{
				Guid valueOrDefault = _firstNativeId.GetValueOrDefault();
				if (!_firstNativeId.HasValue)
				{
					valueOrDefault = guid;
					_firstNativeId = valueOrDefault;
				}
				valueOrDefault = guid;
				Guid? firstNativeId = _firstNativeId;
				if (firstNativeId.HasValue && valueOrDefault == firstNativeId.GetValueOrDefault() && !GamePresentAccumulator.CanUseOpeningSegment(_003Cgame_003EP.StartTimeUtcTicks, _003CoptInUtcTicks_003EP))
				{
					gamePresentSummary = null;
				}
			}
			Segment? active = _active;
			if (active != null && (active.Key != streamKey || (guid != Guid.Empty && active.NativeId != Guid.Empty && active.NativeId != guid)))
			{
				BreakSegment();
			}
			if (_active == null)
			{
				if (_finished.Count >= 48)
				{
					_coverageLimited = true;
					return;
				}
				_active = new Segment(streamKey, guid, num);
			}
			Segment active2 = _active;
			if (guid != Guid.Empty)
			{
				active2.NativeId = guid;
			}
			if (flag2)
			{
				active2.LastSecond = num;
				active2.SampleCount++;
				active2.TotalFps += sample.CurrentFps;
			}
			if ((object?)gamePresentSummary == null || gamePresentSummary.IntervalCount < 100)
			{
				return;
			}
			double? averageFps = gamePresentSummary.AverageFps;
			if (!averageFps.HasValue)
			{
				return;
			}
			double valueOrDefault2 = averageFps.GetValueOrDefault();
			if (!(valueOrDefault2 > 0.0))
			{
				return;
			}
			double? onePercentLowFps = gamePresentSummary.OnePercentLowFps;
			if (onePercentLowFps.HasValue)
			{
				double valueOrDefault3 = onePercentLowFps.GetValueOrDefault();
				if (valueOrDefault3 > 0.0 && guid != Guid.Empty && !_finishedNative.Contains(guid) && double.IsFinite(valueOrDefault2) && double.IsFinite(valueOrDefault3) && ((object?)active2.NativeSummary == null || gamePresentSummary.IntervalCount > active2.NativeSummary.IntervalCount))
				{
					active2.LastSecond = num;
					active2.NativeSummary = gamePresentSummary;
				}
			}
		}

		public GamePerformanceReport Render(DateTime now, long nowTick, bool running, bool endedByContextChange = false)
		{
			string gameId = GameId;
			int durationSeconds = Elapsed(nowTick);
			Segment? active = _active;
			return new GamePerformanceReport(gameId, running, durationSeconds, (active != null && active.HasEvidence) ? _finished.Append(active.Render()).ToArray() : _finished.ToArray(), running ? DateTime.MinValue : now, _coverageLimited, _timeline.BucketSeconds, _timeline.Snapshot(), (int)Math.Clamp((_003Cstarted_003EP.Ticks - _003Cgame_003EP.StartTimeUtcTicks) / 10000000, 0L, 2147483647L), endedByContextChange);
		}
	}

	private sealed class GamePowerLease
	{
		public PowerWriteTicket Ticket { get; }

		public GameActivitySnapshot Activity { get; }

		public long ManualOwner { get; }

		public TdpPowerTarget? Before { get; set; }

		public bool MayHaveWritten { get; set; }

		public bool WorkerRunning { get; set; }

		public bool AwaitingService { get; set; }

		public bool Restoring { get; set; }

		public DateTime RetryAfterUtc { get; set; }

		public GamePowerLease(PowerWriteTicket ticket, GameActivitySnapshot activity, long manualOwner)
		{
			Ticket = ticket;
			Activity = activity;
			ManualOwner = manualOwner;
			WorkerRunning = true;
		}
	}

	private sealed record GameDisplayReceipt(string DisplayModeVersion, long AppliedGeneration, int BeforeHz, bool BeforeDynamic, int AppliedHz, bool AppliedDynamic);

	private sealed record GameProfileSignature(int Watts, int RefreshHz, int CpuMax, string GyroMode, double GyroScale);

	private sealed record GameProfileLease(GameActivitySnapshot Activity, GameProfileSignature Signature, bool PowerRequested, GameDisplayReceipt? Display, string PowerNote, string DisplayNote);

	private sealed record PowerSceneTicket(string Id, bool Automatic, bool OnAc, long Device, long Game, int Manual, int Ac, int Battery, bool OriginalAutomatic, long Deadline);

	private sealed class PowerTestRun
	{
		public string TestId { get; } = Guid.NewGuid().ToString("N");


		public PowerWriteScope Scope { get; }

		public long ManualOwner { get; }

		public long SleepEpoch { get; }

		public GameActivitySnapshot Game { get; }

		public int Low { get; }

		public int High { get; }

		public int LimitWatts { get; set; }

		public bool Auto { get; init; }

		public int Goal { get; init; }

		public string Restore { get; set; }

		public CancellationTokenSource Stop { get; }

		public long OpenedTick { get; set; }

		public string Status { get; set; }

		public bool Active { get; set; }

		public int Count { get; set; }

		public PowerTestSummary? First { get; set; }

		public PowerTestSummary? Second { get; set; }

		public int? Recommended { get; set; }

		public string Source { get; set; }

		public string Stream { get; set; }

		public int SourcePid { get; set; }

		public PowerTestRun(PowerWriteScope scope, long manualOwner, long sleepEpoch, GameActivitySnapshot game, int low, int high, int limit)
		{
			Scope = scope;
			ManualOwner = manualOwner;
			SleepEpoch = sleepEpoch;
			Game = game;
			Low = low;
			High = high;
			LimitWatts = limit;
			Restore = "本次未改动功耗";
			Stop = new CancellationTokenSource();
			OpenedTick = Environment.TickCount64;
			Status = "准备读取当前档";
			Active = true;
			Source = "";
			Stream = "";
		}
	}

	private sealed record ManualPowerPlan(PowerWriteTicket Ticket, bool Flat, bool Unlocked, bool Quiet);

	private sealed record PowerWriteReport(long Sequence, TdpPowerTarget Target, bool Saved, bool Accepted, TdpChannelWrites? Writes, TdpVerification Verification, string Message);

	private sealed record CloseTicket(string Key, string GameId, string Title, int Pid, long ProcessStartUtc, DateTimeOffset ExpiresAt);

	private sealed record SteamCheck(string State, string? Version = null, string? Path = null);

	private sealed record SteamRequest(string State, string Message);

	private sealed record SteamAddEntry(string Id, string Title, string Exe, string FullPath);

	private sealed record SteamAddPlan(string Ticket, SteamAddEntry[] Entries, long Expires);

	private sealed class SteamClientLock : IDisposable
	{
		private readonly SafeFileHandle _003Cleaf_003EP;

		private readonly List<SafeFileHandle> _003Cparents_003EP;

		internal FileStream? File { get; }

		public SteamClientLock(SafeFileHandle leaf, FileStream? file, List<SafeFileHandle> parents)
		{
			_003Cleaf_003EP = leaf;
			_003Cparents_003EP = parents;
			File = file;
		}

		public void Dispose()
		{
			if (File == null)
			{
				_003Cleaf_003EP.Dispose();
			}
			else
			{
				File.Dispose();
			}
			foreach (SafeFileHandle item in _003Cparents_003EP)
			{
				item.Dispose();
			}
		}
	}

	private struct SteamFileInfo
	{
		public uint Attributes;

		public FILETIME Created;

		public FILETIME Accessed;

		public FILETIME Written;

		public uint Volume;

		public uint SizeHigh;

		public uint SizeLow;

		public uint Links;

		public uint IndexHigh;

		public uint IndexLow;
	}

	private sealed record SteamInstalledScan(string State, string? ClientPath, GameEntry[] Entries, bool LimitReached);

	private sealed record SteamReceivePlan(string Ticket, string ClientPath, Dictionary<string, GameEntry> Entries, long Expires);

	private readonly CoreParkingService _coreParkingService = new CoreParkingService();

	private AppDownloadService? _appDownloadService;

	private AppDownloadService EnsureAppDownloadService()
	{
		if (_appDownloadService == null)
		{
			_appDownloadService = new AppDownloadService(delegate(object payload)
			{
				BroadcastEvent("appStoreQueueUpdate", payload);
			});
		}
		return _appDownloadService;
	}

	private static string NormalizeUiStyle(string? raw)
	{
		string s = (raw ?? "default").Trim().ToLowerInvariant();
		return s switch
		{
			"capsule" => "capsule",
			"cyber" => "cyber",
			"glass" => "glass",
			"bevel" => "bevel",
			"minimal" => "minimal",
			_ => "default"
		};
	}

	private readonly UndervoltSafetyGuard _undervoltGuard = new UndervoltSafetyGuard();

	private int _undervoltVerifySeq;

	private volatile bool _undervoltAppliedInCurrentSession;
	private readonly object _undervoltApplyGate=new object();
    // Only config swap vs final dispatch admission. No save/UI operations inside this gate.
    private readonly object _undervoltConfigAdmission=new object();

	private string _undervoltBootNotice = string.Empty;

	private string? _cpuAffinityOwnerToken;

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		Converters = { (JsonConverter)new JsonStringEnumConverter() }
	};

	private readonly SettingsStore _settingsStore;

	private readonly ComponentManager _componentManager;

	private readonly InjectionEngine _injectionEngine;

	private readonly GameLibraryService _gameLibrary;

	private readonly GameArtworkService _artworkService;

	private readonly RunningGameTracker _runningTracker;

	private readonly CpuSchedulerService _cpuPlanService = new CpuSchedulerService();

	private readonly MemoryCleanTaskCoordinator _memoryCleanTask;

	private readonly MemoryCleanerService _memoryCleaner;

	private readonly LosslessScalingFallback _losslessFallback;

	private readonly SteamLosslessScaling _steamLossless;

	private CpuApplyState? _cpuApplied;

	private CpuApplyState? _cpuActual;

	private string _cpuAppliedSignature = "";

	private readonly BackgroundAutoInjector _backgroundAutoInjector;

	private readonly InputHubService _inputHubService;

	private readonly Dispatcher _uiThread;

	private static readonly bool IsVerifyOrCaptureCliRun = Environment.GetCommandLineArgs().Any((string a) => a.StartsWith("--verify-", StringComparison.OrdinalIgnoreCase) || string.Equals(a, "--capture-docs", StringComparison.OrdinalIgnoreCase));

	private readonly SystemControlService _systemController;

	private readonly BatteryChargeLimitService _chargeLimitService = new BatteryChargeLimitService();

	private readonly AsusHardwareControlService _asusControl = new AsusHardwareControlService(delegate(string m)
	{
		LogDiag(m);
	});

	private readonly AsusHotkeyHidService _asusHotkeys = new AsusHotkeyHidService(delegate(string m)
	{
		LogDiag(m);
		AppendHotkeyDebugLine(m);
	});

	private int _asusKbdBacklightLevel = 2;

	private readonly RecentSpikeRecorder _recentSpikes = new RecentSpikeRecorder();

	private readonly object _aiApiInitGate = new();
	private LocalAiApiService? _localAiApi;

	private volatile bool _aiApiPersistDirty;

	private volatile string _aiApiPersistError = string.Empty;

	private object GetAiApiStatusPayload(LocalAiApiService api)
	{
		return api.GetStatus(!_aiApiPersistDirty, _aiApiPersistError);
	}

	private readonly object _aiTaskMgrGate = new object();

	private MaxTool.TaskMgr.Core.Services.TaskMgrEngine? _sharedAiTaskMgr;

	private static void AppendHotkeyDebugLine(string message)
	{
		try
		{
			string dir = MaxToolPaths.ResolveAppDataRoot();
			Directory.CreateDirectory(dir);
			string path = Path.Combine(dir, "hotkey-debug.log");
			File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + " " + message + Environment.NewLine, Encoding.UTF8);
		}
		catch
		{
		}
	}

	private readonly AudioHapticsService _audioHaptics = new AudioHapticsService();

	private readonly IgpuDynamicFloatController _igpuFloatController = new IgpuDynamicFloatController();

	private int _lastAppliedIgpuClockMhz;

	private DateTime _lastIgpuClockSyncUtc = DateTime.MinValue;

	private readonly GpdControllerService _gpdController = new GpdControllerService();

	private readonly HandheldToolboxService _toolbox = new HandheldToolboxService();

	private readonly TouchscreenAndGestureService _touchGesture = new TouchscreenAndGestureService();

	private readonly WindowsOptimizeService _windowsTuning;

	private readonly LegacyAppearanceImport _legacyAppearance = new LegacyAppearanceImport();

	private WebView2? _preferenceOwner;

	private long _machineBackupOwnerGeneration;

	private string? _legacyAppearanceToken;

	private DateTime _smartFpsLastAdjustUtc = DateTime.MinValue;

	private int _smartFpsStableTicks;

	private int _smartFpsAppliedWatts;

	private bool _smartFpsActive;

	private readonly GameXInputIsolator _xinputIsolator = new GameXInputIsolator();

	private readonly OverlayReleaseEpoch _overlayRelease = new();

	private string _lastMuteLogKey = "";

	private readonly object _snapshotBroadcastGate = new object();

	private long _lastSnapshotBroadcastTick;

	private bool _snapshotBroadcastPending;

	private readonly RtssSharedMemoryClient _rtssReader = new RtssSharedMemoryClient();

	private readonly GyroMotionService _gyroService;

	private readonly HidHideAutomationService _hidHideService;

	private readonly VirtualControllerService _virtualControllerService;

	private readonly FrayxelFrameGenService _frayxelService;

	private readonly object _frayxelGuardGate = new object();

	private AppUpdateInfo? _latestUpdate;

	private readonly SemaphoreSlim _appUpdateGate = new SemaphoreSlim(1, 1);
	private readonly UpdateDownloadCancellation _appUpdateCancellation = new();

	private long _appUpdateTxId;

	private readonly System.Collections.Concurrent.ConcurrentDictionary<ComponentSlot, byte> _activeComponentSlots = new System.Collections.Concurrent.ConcurrentDictionary<ComponentSlot, byte>();

	private string? _cachedLocalBuildStamp;

	private bool _frayxelManagedRtssLimit;

	private int _frayxelSavedRtssLimit;

	private int _frayxelAppliedRtssLimit;

	private readonly ForegroundCaptureSelection _frameSelection = new ForegroundCaptureSelection();

	private readonly OptiCommunityCompatCache _communityCompatCache;

	private (string GameId, DateTime LastWriteUtc, LogFgAlert? Alert)? _activeLogAlertCache;

	private readonly NvidiaGpuService _nvidiaGpu = new NvidiaGpuService();

	private readonly NvidiaTuningService _nvidiaTuner = new NvidiaTuningService();

	private readonly HdrControlService _hdrControl = new HdrControlService();

	private readonly EgpuSearchService _egpuSearch;

	private readonly object _egpuPlanLock = new object();

	private readonly FlingTrainerService _trainerCatalog = new FlingTrainerService();

	private readonly SaveGameService _saveStore = new SaveGameService();

	private readonly SaveCloudService _cloudService;

	private readonly SaveAutoBackupService _saveAuto;

	private readonly PowerPeripheralOptimizer _powerOptimizer;

	private readonly BackgroundEcoIsolator _steadyEcoIsolator = new BackgroundEcoIsolator();

	private readonly object _steadyEcoLock = new object();

	private readonly BackgroundGovernanceCandidateService _governanceCandidates = new BackgroundGovernanceCandidateService();

	private readonly BackgroundGovernanceCoordinator _governanceCoordinator = BackgroundGovernanceCoordinator.Instance;

	private readonly List<WebView2> _registeredViews = new List<WebView2>();

	private readonly Dictionary<WebView2, string> _viewModes = new Dictionary<WebView2, string>();

	private volatile bool _consolePresented;

	private volatile bool _qamPresented;

	private readonly ConditionalWeakTable<CoreWebView2, object> _attachedCoreWebViews = new ConditionalWeakTable<CoreWebView2, object>();

	private Task<CoreWebView2Environment>? _sharedEnvTask;

	private int _browserRecoveryStarted;

	private readonly CancellationTokenSource _watchdogCts = new CancellationTokenSource();

	private int _liveBrowserProcessId;

	private AppSettings _configState;

	private volatile GameDirectory _gameDirectory = new GameDirectory(Array.Empty<GameEntry>(), Guid.NewGuid().ToString("N"));

	private long _cpuFrame;

	private GameEntry? _activeRuntimeGame;

	private long _observedGameActivityGeneration;

	private string? _selectedInspectGameId;

	private bool? _lastObservedAcOnline;

	private bool? _pendingAcOnline;

	private int _pendingAcConfirmCount;
	private readonly object _acObservationGate = new object();
	private long _pendingAcSinceTick;
	private bool _acObservationStable;
	private bool? _lastLinkedAc;
	private readonly object _coreParkingApplyGate = new object();
	private (Guid Scheme, bool OnAc, int Cores, int PCores, int ECores, string Preset)? _lastAutomaticCoreParking;
	private long _coreParkingNextCheck;

	private bool _steadyEcoActive;

	private bool _steadyEcoRestorePending;

	private long _steadyEcoRestoreRetryAfter;

	private int _steadyEcoRestoreAttempts;

	private int _steadyEcoExitTickRunning;

	private long _steadyEcoExitTickAfter;

	private SteadyEcoPowerOptions? _lastAppliedSteadyPowerOpts;

	private DateTime _lastSteadyGameSeenUtc = DateTime.MinValue;

	private DateTime _lastBackgroundIsolatePassUtc = DateTime.MinValue;

	private int _lastSteadyIsolatedGamePid;

	private DateTime _lastFanCurvePushUtc = DateTime.MinValue;

	private int _lastFanCurveTempC = -999;

	private SystemControlState? _systemSnapshotLatest;

	private readonly SemaphoreSlim _tdpFastGate = new SemaphoreSlim(1, 1);

	private readonly SemaphoreSlim _brightFastGate = new SemaphoreSlim(1, 1);

	private readonly SemaphoreSlim _volFastGate = new SemaphoreSlim(1, 1);

	private readonly TdpLockReconciler _tdpReconciler = new TdpLockReconciler();

	private bool _wasHardwareServiceReady;

	private bool _lastHardwareControlDegraded;

	private DateTime _lastPollTickUtc = DateTime.MinValue;

	private SleepInterruptClock? _lastPollInterruptClock;

	private readonly object _saveGate = new object();

	private CancellationTokenSource? _saveCts;

	private readonly object _customActionPickLock = new object();

	private string? _lastPickedCustomActionPath;

	private DateTime _lastPickedCustomActionAt;

	private int _displaySettingsChangeSeq;

	private int _egpuReapplyRunning;

	private readonly object _egpuInvalidationGate = new object();
	private int _egpuInvalidationSequence;
	private int _egpuInvalidationPending;
	private long _egpuDeviceNoticeCounter;
	private long _egpuPendingDeviceNotice;
	private int _deferredGlobalDrsRestore;

	internal long PendingEgpuDeviceNotice => Interlocked.Read(ref _egpuPendingDeviceNotice);
	internal void MarkEgpuDeviceNotice()
	{
		Interlocked.Exchange(ref _egpuPendingDeviceNotice, Interlocked.Increment(ref _egpuDeviceNoticeCounter));
	}
	internal void CompleteEgpuDeviceNotice(long token)
	{
		if (token != 0 && Interlocked.CompareExchange(ref _egpuPendingDeviceNotice, 0L, token) == token)
			QueueEgpuReadiness();
	}
	private long _autoDriverRevision;
	private readonly SemaphoreSlim _autoDriverReconcileGate = new SemaphoreSlim(1, 1);

	private readonly object _gyroRecLock = new object();

	private CancellationTokenSource? _gyroRecCts;

	private readonly object _qamLearnLock = new object();

	private CancellationTokenSource? _qamLearnCts;

	private readonly ChargingNoticeEdge _chargingNotice = new ChargingNoticeEdge();

	private string _lastNoticeText = string.Empty;

	private DateTime _lastNoticeAt = DateTime.MinValue;

	private RtssConfigSync? _rtssConfigSync;

	private bool _rtssAutoLaunchAllowed;

	private readonly SemaphoreSlim _libraryReadGate = new SemaphoreSlim(1, 1);

	private volatile string _libraryStatus = "loading";

	private volatile string _libraryStatusMessage = "正在读取游戏库，可先使用其它功能";

	private int _backgroundStartupOnce;

	private int _deferredPowerOnce;

	private static readonly ConcurrentDictionary<string, long> _throttledErrTicks = new ConcurrentDictionary<string, long>();

	private static readonly ConcurrentQueue<string> _diagLogQueue = new ConcurrentQueue<string>();

	private static int _diagLogFlushing;

	private static int _diagLogTrimChecked;

	private static readonly Regex WebUiAssetAttrRegex = new Regex("(?<prefix>(?:href|src)\\s*=\\s*['\"])(?<path>[^'\"?#]+\\.(?:css|js))(?:\\?v=[^'\"]*)?(?<suffix>['\"])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private int _browserWatchdogRunning;

	private long _lastBrowserRepairTick = -60000L;

	private readonly Dictionary<WebView2, long> _rendererRepairs = new Dictionary<WebView2, long>();

	private int _governanceGamePid;

	private long _lastOverlayCycleMs;

	private int _monitorToggleRestoreLevel = 1;

	private long _dockDue;

	private long _lastAbsentRevision = -1L;

	private int _dockBusy;

	private int _cleanRounds;

	private int _hadGame;

	private long _restoreTicket;

	private readonly object _governanceToggleGate = new object();

	private const string DirectxPrefsSubKey = "Software\\Microsoft\\DirectX\\UserGpuPreferences";

	private const string DirectxPrefsValue = "DirectXUserGlobalSettings";

	private static readonly string[] WindowedVrrTokens = new string[2] { "VRROptimizeEnable=1", "SwapEffectUpgradeEnable=1" };

	private static readonly string[] WindowedVrrPrefixes = new string[2] { "VRROptimizeEnable=", "SwapEffectUpgradeEnable=" };

	private const string WallpaperVirtualHost = "wallpaper.ansondtrl.local";

	private static readonly HashSet<string> BackendOwnedSettingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"currentTdpWatts", "batteryChargeLimitEnabled", "batteryChargeLimitPercent", "resumeFanPolicy", "resumeBatteryLimit", "resumeDockTuning", "fanCurves", "losslessScalingFallbackByGame", "gamePerformanceRecordingEnabled", "egpuVoltCapMv",
		"egpuCoreOffsetMhz", "egpuMemOffsetMhz", "egpuApplyEnabled", "egpuHasAppliedIntent", "egpuIntentVoltCapMv", "egpuIntentCoreOffsetMhz", "egpuIntentMemOffsetMhz", "egpuIntentAdapterIdentity", "egpuIntentOriginalStockFingerprint", "egpuBoundAutoRestoreAccepted", "egpuCurvePoints", "egpuAnchorVoltages", "egpuVerifiedDeltasKhz", "egpuCustomRestoreBlocked", "nvidiaAutoPauseWhenNoEgpu", "egpuAutoDriverEnabled"
	};

	private int? _probedCpuFreqCeilingMhz;

	private string _probedCpuFreqSource = string.Empty;

	private System.Threading.Timer? _cpuFreqWatchdog;

	private Guid _cpuFreqLastScheme = Guid.Empty;

	private int _cpuFreqLastTdp = -1;

	private string _cpuFreqLastBoost = string.Empty;
	private int _cpuFreqWatchdogRunning;
	private long _cpuFreqRetryAfter;
	private readonly object _cpuFrequencyApplyGate = new object();

	private readonly object _chargeLimitGate = new object();

    private long _asusPowerGeneration;
    private int _asusPowerWorker;
    private void QueueAsusPowerReconcile()
    {
        Interlocked.Increment(ref _asusPowerGeneration);
        StartAsusPowerWorker();
    }
    private void StartAsusPowerWorker()
    {
        if(Interlocked.CompareExchange(ref _asusPowerWorker,1,0)!=0) return;
        _=Task.Run(async () => {
            long observed=0;
            try
            {
                do
                {
                    observed=Interlocked.Read(ref _asusPowerGeneration);
                    var onAc=ReadReliableAc();
                    var cfg=_configState;
                    string mode=cfg.AsusGpuMode; bool usb=cfg.AsusDisableGpuOnUsbC;
                    bool Fresh()=>!_watchdogCts.IsCancellationRequested && Volatile.Read(ref _powerSuspended)==0 &&
                        observed==Interlocked.Read(ref _asusPowerGeneration) && onAc.HasValue && ReadReliableAc()==onAc &&
                        _configState.AsusGpuMode==mode && _configState.AsusDisableGpuOnUsbC==usb;
                    if(Fresh())
                    {
                        var res=_asusControl.HandlePowerLineChanged(onAc.GetValueOrDefault(),mode,usb,Fresh);
                        if(res!=null && res.Ok && Fresh() && _configState.AsusAutoStopNvidiaSvc)
                            await ReconcileAsusNvidiaSvcAsync(res.EffectiveMode,Fresh).ConfigureAwait(false);
                        if(res!=null && Fresh()) BroadcastStateSnapshot();
                    }
                } while(observed!=Interlocked.Read(ref _asusPowerGeneration) && !_watchdogCts.IsCancellationRequested);
            }
            catch(Exception ex){LogDiag("[asus-power] "+ex.Message);}
            finally
            {
                Interlocked.Exchange(ref _asusPowerWorker,0);
                if(observed!=Interlocked.Read(ref _asusPowerGeneration) && !_watchdogCts.IsCancellationRequested) StartAsusPowerWorker();
            }
        });
    }

	private long _chargeRequest;

	private static readonly string[] AllowedOverlayItems = new string[28]
	{
		"clock", "fps", "frame_ms", "apu_pwr", "cpu_pwr", "cpu_usage", "cpu_temp", "cpu_clk", "cpu_boost", "gpu_pwr",
		"gpu_usage", "gpu_temp", "gpu_clk", "gpu_mem_clk", "vram", "ram_pct", "ram_used", "fan_rpm", "bat_pct", "bat_pwr",
		"eta", "sys_pwr", "refresh_hz", "disk_temp", "fps_low", "ls_fps", "net_down", "net_up"
	};

	private readonly SemaphoreSlim _rtssLimitGate = new SemaphoreSlim(1, 1);

	private long _rtssLimitRequest;

	private const int MaxCustomQuickActions = 10;

	private const int MaxCustomActionNameLength = 18;

	private const string ElevatedStartupTaskName = "MaxTool_AutoStart";

	private const string LegacyStartupTaskName = "HandheldCtrl_AutoStart";

	private static volatile StartupProof? _lastStartupRegistration;

	private static readonly object StartupRegistrationGate = new object();

	private static readonly object StartupDebugLock = new object();

	private const long StartupDebugMaxBytes = 1048576L;

	private const int StartupDebugKeepBackups = 3;

	private static readonly string[] ConflictWatchProcesses = new string[15]
	{
		"MotionAssistant", "HandheldCompanion", "RTSS", "MSIAfterburner", "ArmouryCrate", "LegionSpace", "GHelper", "Playnite.FullscreenApp", "Playnite.DesktopApp", "steam",
		"HidHideClient", "RyzenAdj", "Universalx86TuningUtility", "AutoTDP", "PowerControlPanel"
	};

	private int _snapshotAfterSaveQueued;

	private long _trainerUiSequence;

	private readonly FanCurveVersions _fanCurveVersions = new FanCurveVersions();

	private readonly PowerTransitionGate _bridgeDevicePowerGate = new PowerTransitionGate();

	private readonly object _sleepReportLock = new object();

	private (DateTime At, double? Wh, bool OnBattery, bool Game)? _sleepBefore;

	private DeviceSleepReport? _deviceLastSleep;

	private bool _sleepFileLoaded;

	private bool _sleepBatteryPending;

	private int _resumeOptionsSent;

	private int _dockResumeHeld;

	private int _fanResumeHeld;

	private long _devicePowerWorkToken;

	private SleepGameActionReceipt? _pendingSleepGameReceipt;

	private SleepRetryReceipt? _lastSleepRetryReceipt;

	private CancellationTokenSource? _sleepRetryCts;

	private CancellationTokenSource? _darkWakeCts;

	private int _darkWakeGen;

	private int _darkWakeResleepCount;

	private bool _deferredGameResumePending;

	private long _deferredGameResumeToken;

	private readonly SleepRequestOwnership _sleepRequestOwnership = new();
	private DateTime? _displayOffSinceUtc => _sleepRequestOwnership.OffSince;

	private int _sleepRetryGen;

	private long _sleepReceiptRevision;

	private readonly object _audioEpochGate = new object();

	private ModernStandbyEpoch? _audioEpoch;

	private volatile string _audioEpochStatus = "off";

	private static readonly HashSet<string> BuiltInFanCurveIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "low_rpm", "linear_60", "max_cool" };

	private readonly object _dockEvidenceLock = new object();

	private readonly List<DockTimelineEntry> _dockTimeline = new List<DockTimelineEntry>();

	private List<DockPerformanceSample>? _dockComparisons;

	private int _dockCaptureBusy;

	private string _dockLastTimelineObservation = string.Empty;

	private DockGameObservation? _dockGameObservation;

	private readonly EgpuReadinessTracker _egpuReadiness = new EgpuReadinessTracker();

	private long _dockPanelUntil;

	private int _egpuObserveRunning;

	private int _egpuSuspended;

	private int _egpuObservedAbsent;

	private int _egpuMisses;

	private long _egpuNextObservation = -100000L;

	private long _egpuReconnectEligibleGeneration = -1L;

	private string _egpuAutoRestoreNotice = "waiting-confirmation";

	private EgpuTarget? _egpuUiObservedTarget;

	private int _deferredGameRestore;

	private int _driverWasUnavailable;

	private long _bootRestoreUntil;

	private string _restoreDetail = "尚无核验记录";

	private GameCompanion? _gameCompanion;

	private LocalTouchOverlay? _gameCompanionPads;

	private const int MaxMotionBytes = 8388608;

	private PendingLocalShortcut? _pendingLocalShortcut;

	private readonly object _performanceReportGate = new object();

	private Dictionary<string, GamePerformanceReport>? _performanceReports;

	private GamePerformanceRun? _performanceRun;

	private const int MaxReportStorageBytes = 2097152;

	private const int MaxSavedReports = 64;

	private long _performanceOptInUtcTicks = DateTime.UtcNow.Ticks;

	private GamePowerLease? _gamePowerLease;

	private string _gamePowerMessage = "";

	private GlobalWheelOverlay? _globalWheelOverlay;

	private int _consoleSuspendToken;

	private int _qamSuspendToken;

	public event Action<string>? UiMemoryModeChanged;

	public event Action? QamLayoutChanged;

	public static int NormalizeUiFontScale(int v) => Math.Clamp(v <= 0 ? 100 : v, 50, 200);

	public static int NormalizeNoticeScale(int v) => Math.Clamp(v <= 0 ? 100 : v, 50, 200);

	public static string NormalizeQamNavPosition(string? raw)
	{
		return (raw ?? string.Empty).Trim().ToLowerInvariant() switch
		{
			"bottom" => "bottom",
			"left" => "left",
			"right" => "right",
			_ => "top"
		};
	}

	public static int NormalizeQamFontScale(int v) => Math.Clamp(v <= 0 ? 100 : v, 75, 150);

	public static int NormalizeQamWidthDip(int v)
	{
		if (v <= 0) return 380;
		return Math.Clamp(v, 280, 480);
	}

	public static string NormalizeUiMemoryMode(string? raw)
	{
		return (raw ?? string.Empty).Trim().ToLowerInvariant() switch
		{
			"fast" => "fast",
			"ultra" => "ultra",
			_ => "balanced"
		};
	}

	private GlobalVirtualGamepadOverlay? _globalVirtualGamepad;

	private DualImeOverlayWindow? _touchImeOverlay;

	private DualImeOverlayWindow? _gamepadImeOverlay;

	private volatile MaxTool.App.TaskMgr.TaskMgrWindowForm? _taskMgrForm;
	private readonly Lazy<Task<Dispatcher>> _taskUi = new(() =>
	{
		var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
		var thread = new Thread(() =>
		{
			try
			{
				var dispatcher = Dispatcher.CurrentDispatcher;
				ready.SetResult(dispatcher);
				Dispatcher.Run();
			}
			catch (Exception ex) { ready.TrySetException(ex); LogDiag("[task-ui] " + ex.Message); }
		}) { IsBackground = true, Name = "MaxTool.TaskUI" };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		return ready.Task;
	});
	private Task<CoreWebView2Environment>? _taskEnvironment;
	private async Task<CoreWebView2Environment> TaskEnvironmentAsync()
	{
		try { return await (_taskEnvironment ??= MaxTool.App.TaskMgr.TaskMgrWindowForm.CreateStandaloneLowMemEnvAsync()); }
		catch { _taskEnvironment = null; throw; }
	}
	private System.Threading.Timer? _uiProbe;
	private long _pendingUi, _pendingTaskUi;
	private void ProbeUi(Dispatcher dispatcher, bool task)
	{
		if (dispatcher.HasShutdownStarted) return;
		ref long started = ref (task ? ref _pendingTaskUi : ref _pendingUi);
		long now = Environment.TickCount64;
		long then = Interlocked.CompareExchange(ref started, now, 0);
		if (then == 0)
		{
			dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
			{
				if (task) Interlocked.Exchange(ref _pendingTaskUi, 0);
				else Interlocked.Exchange(ref _pendingUi, 0);
			}));
		}
		else if (now - then > 5000 && (now - then) % 10000 < 2100)
			LogDiag($"[ui-delay] window={(task ? "task" : "main")} waitMs={now-then} asus={_asusHotkeys.ListenerState}");
	}
	private void CheckUi(object? state)
	{
		try
		{
			ProbeUi(_uiThread, false);
			if (_taskUi.IsValueCreated && _taskUi.Value.IsCompletedSuccessfully && _taskMgrForm != null)
				ProbeUi(_taskUi.Value.Result, true);
		}
		catch (Exception ex) { LogDiag("[ui-delay] " + ex.Message); }
	}

	private int _taskMgrOpening;

	private LocalTouchOverlay? _localTouchOverlay;

	private string? _localTouchOperation;

	private GameProfileLease? _gameProfileLease;

	private PowerSceneTicket? _powerSceneTicket;

	private readonly object _powerSceneGate = new object();

	private PowerTestRun? _powerTest;

	private readonly object _manualPowerSubmit = new object();

	private readonly PowerWriteEpoch _powerWriteEpoch = new PowerWriteEpoch();

	private readonly PowerWriteEpoch _backgroundPowerEpoch = new PowerWriteEpoch();

	private ManualPowerPlan? _latestManualPower;

	private PowerWriteReport? _lastPowerReport;

	private long _manualPowerOwner;

	private long _manualTakeoverGameGeneration = -1L;

	private int _powerSuspended;

	private DateTime _tdpSyncNotBefore;

	private string _powerDriftEvidence = "";

	private readonly object _closeTicketGate = new object();

	private CloseTicket? _closeTicket;

	private const string SteamBigPictureArgument = "-gamepadui";

	private SteamAddPlan? _steamAddPlan;

	private SteamRequest? _steamStartupLast;

	private readonly object _steamEntryGate = new object();

	private const string SteamConsentRegistry = "Software\\MaxTool";

	private const string SteamConsentKey = "SteamBigPictureOptIn20261221";

	private bool? _steamConsentSnapshot;

	private const int MaxSteamManifestCount = 1500;

	private const int MaxSteamManifestBytes = 1048576;

	private const string ManifestPrefix = "appmanifest_";

	private SteamReceivePlan? _steamReceivePlan;

	private readonly Lazy<WakeDeviceGuard> _wakeGuard = new Lazy<WakeDeviceGuard>(() => new WakeDeviceGuard(new WindowsWakeUnitPort(), WakeBookFile.ForMachine()));

	private JoyConMergeService _joyConService;

	private IReadOnlyList<GameEntry> _gameCacheView
	{
		get
		{
			return _gameDirectory.Entries;
		}
		set
		{
			_gameDirectory = new GameDirectory(value, Guid.NewGuid().ToString("N"));
		}
	}

	public WindowBackdropMode CurrentWindowBackdrop => UiThemeCatalog.ResolveBackdropMode(_configState.UiTheme);

	public string EffectiveLanguage => UiLanguageResolver.ResolveEffectiveLanguage(_configState.UiLanguage, CultureInfo.CurrentUICulture.Name);

	public AppSettings Settings => _configState;

	public IReadOnlyList<GameEntry> CachedGames => _gameCacheView;

	public GameEntry? RunningGame => _activeRuntimeGame;

	public RtssSharedMemoryClient RtssClient => _rtssReader;

	public bool RtssAutoLaunchAllowed
	{
		get
		{
			return _rtssAutoLaunchAllowed;
		}
		set
		{
			_rtssAutoLaunchAllowed = value;
			if (_rtssConfigSync != null)
			{
				_rtssConfigSync.AllowAutoLaunch = value;
			}
		}
	}

	public string ActiveOverlayBackend { get; set; } = "native";


	public SystemControlState LatestSystemState => _systemSnapshotLatest ?? (_systemSnapshotLatest = EnrichSystemState(_systemController.GetState()));

	public bool SuppressHardwareCleanupOnDispose { get; set; }

	public bool IsOverlayGamepadIsolationEnabled => _configState.MuteGameGamepadInOverlay;

	private static string CurrentAppVersion
	{
		get
		{
			string? text = typeof(WebUiBridge).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
			if (!string.IsNullOrWhiteSpace(text))
			{
				int num = text.IndexOf('+');
				if (num > 0)
				{
					text = text.Substring(0, num);
				}
				return text.Trim();
			}
			return typeof(WebUiBridge).Assembly.GetName().Version?.ToString(3) ?? "0.7.2";
		}
	}

	public GameEntry? ActiveGameSnapshot => ResolveInspectGame();

	private bool IsHandheldClass
	{
		get
		{
			try
			{
				string mfg = _systemController.DmiManufacturer ?? string.Empty;
				string prod = _systemController.DmiProductName ?? string.Empty;
				string text = _systemController.DmiBaseboardProduct ?? string.Empty;
				var match=HandheldBrandCatalog.Match(mfg, prod, text);
                if (match?.DeviceId.StartsWith("unverified-",StringComparison.Ordinal)==true) return false;
                if (GpdBoardHardwareCatalog.Match(mfg, prod, text) != null || match != null)
				{
					return true;
				}
				if (text.Contains("G1638", StringComparison.OrdinalIgnoreCase) || text.Contains("G1618", StringComparison.OrdinalIgnoreCase) || text.Contains("G1622", StringComparison.OrdinalIgnoreCase) || text.Contains("G1617", StringComparison.OrdinalIgnoreCase))
				{
					return true;
				}
				return IsGpdControllerConnectedLive();
			}
			catch
			{
				return false;
			}
		}
	}

	private int _gpdBootReprobeScheduled;
	private int _undervoltBootInitOnce;

	private bool IsGpdControllerConnectedLive()
	{
		try
		{
			return _gpdController.ProbeAllGpdHidInterfaces().Count > 0;
		}
		catch
		{
			return false;
		}
	}

	private bool HardwareControlActive
	{
		get
		{
			if (_configState.PowerControlEnabled)
			{
				return ExperienceModePolicy.OwnsHardware(_configState.ExperienceMode, IsHandheldClass);
			}
			return false;
		}
	}

	private string EgpuPlanLibraryPath => Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "egpu-plans.json");

	public string CpuFreqDetectedSource
	{
		get
		{
			if (!string.IsNullOrEmpty(_probedCpuFreqSource))
			{
				return _probedCpuFreqSource;
			}
			return "default";
		}
	}

	private string DeviceSleepLogPath => Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "device-last-sleep.json");

	private string DockComparisonsPath => Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "egpu-performance-history.json");

	private bool IsBoundEgpuAutoRestoreEnabled
	{
		get
		{
			if (_configState.EgpuAutoReapplyOnReconnect)
			{
				return _configState.EgpuBoundAutoRestoreAccepted;
			}
			return false;
		}
	}

	internal bool LivingRoomMode { get; private set; }

	private bool SteamStartupConsent
	{
		get
		{
			lock (_saveGate)
			{
				bool? steamConsentSnapshot = _steamConsentSnapshot;
				if (steamConsentSnapshot.HasValue)
				{
					return steamConsentSnapshot.GetValueOrDefault();
				}
				try
				{
					using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\MaxTool");
					steamConsentSnapshot = (_steamConsentSnapshot = registryKey?.GetValue("SteamBigPictureOptIn20261221") is int num && num == 1);
					return steamConsentSnapshot.Value;
				}
				catch
				{
					steamConsentSnapshot = (_steamConsentSnapshot = false);
					return steamConsentSnapshot.Value;
				}
			}
		}
	}

	public static event Action<string>? BrowserDeadUnrecoverable;

	public event Action? RequestHideQam;

	public event Func<Task>? RequestHideQamAsync;

	public event Action? RequestToggleQam;

	public event Action? RequestShowConsole;

	public event Action? RequestToggleConsole;

	public event Action? RequestToggleFullscreen;

	public event Action? RequestMinimizeToTray;

	public event Action? RequestMinimizeWindow;

	public event Action? RequestStartWindowDrag;

	public event Action<string>? RequestResizeWindow;

	public event Action? RequestRepositionQam;

	public event Action? GameEndedForQam;

	public event Action? RequestExitForRelaunch;

	public event Action? OverlayHudUpdated;

	public event Action<string>? NoticeRequested;

	public event Action<int, bool>? BatteryLowNoticeRequested;

	public event Action<string, string?>? NoticePreviewRequested;

	public event Action<string, string>? FormattedNotice;

	public event Action? NoticeAppearanceChanged;

	public event Action<string>? LanguageChanged;

	public event Action<WindowBackdropMode, bool>? WindowBackdropChanged;

	public event Func<Task<bool>>? RequestBrowserViewsRecoveryAsync;

	internal event Action<bool>? RequestLivingRoomMode;

	private static string ReadBiosVersionSafe()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			return (registryKey?.GetValue("BIOSVersion")?.ToString() ?? registryKey?.GetValue("BIOSReleaseDate")?.ToString() ?? string.Empty).Trim();
		}
		catch
		{
			return string.Empty;
		}
	}

	private string ResolveCurrentHardwareFingerprintKey()
	{
		try
		{
			HardwareDaemonStatus status = _systemController.HardwareClient.GetStatus();
			string value = ReadBiosVersionSafe();
			if (string.IsNullOrWhiteSpace(status.CpuVendor) || string.IsNullOrWhiteSpace(status.DmiBoard) || string.IsNullOrWhiteSpace(value))
			{
				return string.Empty;
			}
			return $"{status.CpuVendor}|{status.AmdCpuCodeName}|{status.DmiBoard}|{value}";
		}
		catch
		{
			return string.Empty;
		}
	}

	private void InitializeCpuPowerTuneOnStartup()
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return;
		}
		if (_configState.CoreParkingEnabled)
		{
			ReapplyCoreParkingForCurrentPowerSource();
		}
	}

	public void InitializeCpuPowerTuneAfterHardwareReady()
	{
		if (IsVerifyOrCaptureCliRun || Interlocked.Exchange(ref _undervoltBootInitOnce, 1) != 0)
		{
			return;
		}
		TryRestoreBootTune(0, Volatile.Read(ref _undervoltVerifySeq));
    }

    private void TryRestoreBootTune(int retry, int generation)
    {
        if (_watchdogCts.IsCancellationRequested || generation != Volatile.Read(ref _undervoltVerifySeq)) return;
        HardwareDaemonStatus status = new HardwareDaemonStatus();
        for (int attempt = 0; attempt < (retry == 0 ? 20 : 1); attempt++)
		{
			status = _systemController.HardwareClient.GetStatus(forceRefresh: true);
			if (status.ServiceRunning && !string.IsNullOrWhiteSpace(status.CpuVendor) && !string.IsNullOrWhiteSpace(status.DmiBoard) && (!_configState.UndervoltEnabled || (!string.IsNullOrWhiteSpace(status.UndervoltBackend) && status.UndervoltBackend != "none")))
			{
				break;
			}
			Thread.Sleep(250);
		}
		string text = ResolveCurrentHardwareFingerprintKey();
		string backend = status.UndervoltBackend;
		if (!status.ServiceRunning || string.IsNullOrWhiteSpace(status.CpuVendor) || string.IsNullOrWhiteSpace(status.DmiBoard) || string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(backend) || backend == "none")
		{
			if (retry < 12 && _configState.UndervoltEnabled && _configState.UndervoltApplyOnBoot)
            {
                var token = _watchdogCts.Token;
                _ = Task.Run(async () => {
                    try {
                        await Task.Delay(5000, token).ConfigureAwait(false);
                        if (!token.IsCancellationRequested && Volatile.Read(ref _powerSuspended)==0)
                            TryRestoreBootTune(retry+1, generation);
                    } catch (OperationCanceledException) { }
                    catch (Exception ex) { Trace.WriteLine(ex); }
                }, token);
            }
			if (_configState.CoreParkingEnabled)
			{
				ReapplyCoreParkingForCurrentPowerSource();
			}
			return;
		}
		string currentBootId = UndervoltSafetyGuard.ComputeCurrentBootId();
		lock (_undervoltApplyGate)
        {
        if (generation != Volatile.Read(ref _undervoltVerifySeq) || _watchdogCts.IsCancellationRequested) return;
        UndervoltGuardStartupDecision undervoltGuardStartupDecision = _undervoltGuard.EvaluateOnStartup(text, currentBootId, ConfiguredUndervoltKey(backend));
		if (undervoltGuardStartupDecision.TrippedRollback || undervoltGuardStartupDecision.FingerprintChanged)
		{
			_undervoltBootNotice = undervoltGuardStartupDecision.Notice;
			_configState.UndervoltEnabled = false;
			_configState.UndervoltApplyOnBoot = false;
			_configState.UndervoltBootPolicyChosen = true;
			// An interrupted restore pauses writes; keep the user's draft on the same device.
			if (undervoltGuardStartupDecision.FingerprintChanged)
			{
				_configState.UndervoltAmdAllCoreCo = 0;
				_configState.UndervoltAmdPerCoreCo = new List<int>();
				_configState.UndervoltIntelCoreMv = 0;
				_configState.UndervoltIntelCacheMv = 0;
				_configState.UndervoltIntelIgpuMv = 0;
			}
			_configState.UndervoltFingerprintKey = text;
			ScheduleSaveSettings();
			BroadcastStateSnapshot();
		}
		else if (_configState.UndervoltEnabled && _configState.UndervoltApplyOnBoot)
		{
			if (undervoltGuardStartupDecision.CanAutoApply)
			{
				// 已通过首次验证的同设备同参数：开机直接静默恢复生效，不再重跑 15 秒压力倒计时
				QueueConfiguredUndervolt(requireBootPolicy: true, markPending: false);
			}
			else
			{
				_undervoltBootNotice = "当前降压参数尚未完成首次应用确认，本次未自动写入；点一次「应用降压」后后续开机将自动恢复生效。";
				BroadcastStateSnapshot();
			}
		}
        }
        if (_configState.CoreParkingEnabled) ReapplyCoreParkingForCurrentPowerSource();
    }

    private void ReapplyCoreParkingForCurrentPowerSource()
	{
		if (IsVerifyOrCaptureCliRun || _watchdogCts.IsCancellationRequested || Volatile.Read(ref _powerSuspended) != 0)
			return;
		bool? onAc = ReadReliableAc();
		if (!IsStableAutomaticAc(onAc)) return;
		lock (_coreParkingApplyGate)
		{
			if (!_configState.CoreParkingEnabled)
			{
				_lastAutomaticCoreParking = null;
				return;
			}
			long now = Environment.TickCount64;
			if (now < _coreParkingNextCheck) return;
			_coreParkingNextCheck = now + 3000;
			Guid scheme = SystemControlService.CurrentPowerSchemeGuid();
			if (scheme == Guid.Empty || ReadReliableAc() != onAc || !IsStableAutomaticAc(onAc)) return;
			bool ac = onAc == true;
			int cores = ac ? _configState.CoreParkingAcMaxCores : _configState.CoreParkingDcMaxCores;
			int pCores = ac ? _configState.CoreParkingAcMaxPCores : _configState.CoreParkingDcMaxPCores;
			int eCores = ac ? _configState.CoreParkingAcMaxECores : _configState.CoreParkingDcMaxECores;
			string preset = ac ? _configState.CoreParkingAcPreset : _configState.CoreParkingDcPreset;
            if (string.IsNullOrEmpty(preset)) preset = "custom";
            var signature = (scheme, ac, cores, pCores, eCores, preset);
			if (_lastAutomaticCoreParking == signature || (cores <= 0 && pCores <= 0 && eCores <= 0)) return;
			// Recheck physical supply just before the selected Windows plan slot.
			if (ReadReliableAc() != onAc || !IsStableAutomaticAc(onAc)) return;
			var (ok, _, coreParking) = _coreParkingService.Apply(ac ? "ac" : "dc", cores, pCores, eCores, preset);
			if (!ok || SystemControlService.CurrentPowerSchemeGuid() != scheme || ReadReliableAc() != onAc)
				return;
			_lastAutomaticCoreParking = signature;
			var (hasConflict, _) = HybridCoreSchedulerService.CheckCoreParkingConflict(_configState.HybridCoreMode, coreParking);
			if (hasConflict)
			{
				_configState.HybridCoreMode = "auto";
				_cpuPlanService.GlobalCorePreference = "auto";
				HybridCoreSchedulerService.ApplyLiveHeteroPolicy("auto");
				SyncCpuScheduling(_activeRuntimeGame, gameChanged: true);
				ScheduleSaveSettings();
			}
		}
	}

	private void OnPowerResumeReapplyCpuPowerTune()
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return;
		}
		if (_configState.CoreParkingEnabled)
		{
			ReapplyCoreParkingForCurrentPowerSource();
		}
		UndervoltGuardRecord undervoltGuardRecord = _undervoltGuard.Load();
		if (_undervoltAppliedInCurrentSession && _configState.UndervoltEnabled && string.Equals(undervoltGuardRecord.State, "verified", StringComparison.OrdinalIgnoreCase))
		{
			QueueConfiguredUndervolt();
		}
	}

    private void QueueConfiguredUndervolt(bool requireBootPolicy=false, bool markPending=false)
    {
        int seq=Volatile.Read(ref _undervoltVerifySeq);
        _=Task.Run(()=>
        {
            lock(_undervoltApplyGate)
            {
                if (Volatile.Read(ref _undervoltVerifySeq)!=seq || !_configState.UndervoltEnabled || (requireBootPolicy && !_configState.UndervoltApplyOnBoot)) return;
                if (_watchdogCts.IsCancellationRequested || Volatile.Read(ref _powerSuspended)!=0) return;
                (bool Ok,string Message) receipt;
                try { receipt=TryApplyConfiguredUndervolt(markPending:markPending); }
                catch (Exception ex) { Trace.WriteLine(ex); receipt=(false,"降压恢复中断，请检查设备及记录"); }
                if(!receipt.Ok) _undervoltBootNotice=receipt.Message;
                if(!receipt.Ok)
                {
                    _configState.UndervoltEnabled=false;
                    _configState.UndervoltApplyOnBoot=false;
                    ScheduleSaveSettings();
                }
                BroadcastStateSnapshot();
            }
        });
    }

	private string ConfiguredUndervoltKey(string backend)
    {
        var c=_configState;
        return UndervoltSafetyGuard.ParameterKey(backend,c.UndervoltAmdAllCoreCo,c.UndervoltAmdPerCoreCo?.ToArray(),c.UndervoltIntelCoreMv,c.UndervoltIntelCacheMv,c.UndervoltIntelIgpuMv,c.UndervoltAllowExtendedRange);
    }

    private (bool Ok, string Message) TryApplyConfiguredUndervolt(bool markPending, bool automatic = true)
	{
		string undervoltBackend = _systemController.HardwareClient.GetStatus().UndervoltBackend;
		if (string.IsNullOrWhiteSpace(undervoltBackend) || undervoltBackend == "none")
		{
			_undervoltAppliedInCurrentSession=false;
			_undervoltGuard.MarkFailed(ResolveCurrentHardwareFingerprintKey(),"当前硬件未识别到可用降压通道");
			return (Ok: false, Message: "当前硬件未识别到可用降压通道");
		}
		string currentFingerprint = ResolveCurrentHardwareFingerprintKey();
		string currentBootId = UndervoltSafetyGuard.ComputeCurrentBootId();
		string summary = ((!(undervoltBackend == "amd-smu-co")) ? $"Intel Core {_configState.UndervoltIntelCoreMv}mV / Cache {_configState.UndervoltIntelCacheMv}mV" : ((_configState.UndervoltAmdPerCoreCo.Count > 0) ? "AMD 分核 CO" : $"AMD 全核 CO {_configState.UndervoltAmdAllCoreCo}"));
		var c = _configState;
        int all=c.UndervoltAmdAllCoreCo, core=c.UndervoltIntelCoreMv, cache=c.UndervoltIntelCacheMv, igpu=c.UndervoltIntelIgpuMv;
        bool extended=c.UndervoltAllowExtendedRange;
        int[]? perCoreCo=c.UndervoltAmdPerCoreCo is { Count: >0 } offsets ? offsets.ToArray() : null;
        string parameters=UndervoltSafetyGuard.ParameterKey(undervoltBackend,all,perCoreCo,core,cache,igpu,extended);
        bool flag, flag2; string text, appliedSum; int seq;
        int generation=Volatile.Read(ref _undervoltVerifySeq);
        lock(_undervoltConfigAdmission)
        {
            // The send uses exactly the frozen arguments above. A reload/swap cannot
            // interleave admission and submission; manual mutation is serialized by _undervoltApplyGate.
            if(automatic && (!ReferenceEquals(c,_configState) || !_configState.UndervoltEnabled ||
                generation!=Volatile.Read(ref _undervoltVerifySeq) ||
                !UndervoltSafetyGuard.CanSubmit(_undervoltGuard.Load(),currentFingerprint,parameters,
                    ResolveCurrentHardwareFingerprintKey(),ConfiguredUndervoltKey(_systemController.HardwareClient.GetStatus().UndervoltBackend))))
                return (false,"降压硬件身份或整组参数未通过此次验证；未写入，请手动重新验证");
            seq = markPending ? Interlocked.Increment(ref _undervoltVerifySeq) : generation;
            if (markPending) _undervoltGuard.BeginPendingWrite(currentFingerprint, currentBootId, summary, seq, parameters);
            else if (automatic)
                _undervoltGuard.BeginPendingWrite(currentFingerprint, currentBootId, summary, seq, parameters, restore:true);
            (flag,text,flag2,appliedSum,_) = _systemController.HardwareClient.SetUndervolt(undervoltBackend, all, perCoreCo, core, cache, igpu, extended);
            if (automatic && !markPending)
            {
                if (!flag) _undervoltGuard.MarkFailed(currentFingerprint, text);
                else if (!_undervoltGuard.TryMarkVerified(seq, "自动恢复已受理：" + appliedSum, restore:true))
                    return (false, "恢复记录有变化，请核对实际状态");
            }
        }
		if (!flag)
		{
			_undervoltAppliedInCurrentSession = false;
			if (markPending)
			{
				Interlocked.Increment(ref _undervoltVerifySeq);
				_undervoltGuard.MarkFailed(currentFingerprint, string.IsNullOrWhiteSpace(text) ? "降压写入失败（可能部分生效）" : text);
				_configState.UndervoltApplyOnBoot=false;
			}
			return (Ok: false, Message: string.IsNullOrWhiteSpace(text) ? "降压写入失败" : text);
		}
		_undervoltAppliedInCurrentSession = true;
		if (markPending)
		{
			Task.Delay(TimeSpan.FromSeconds(15.0)).ContinueWith(delegate
			{
				if (Volatile.Read(ref _undervoltVerifySeq) == seq && _configState.UndervoltEnabled && _undervoltGuard.TryMarkVerified(seq, "稳跑 15 秒验证通过：" + appliedSum))
				{
					BroadcastStateSnapshot();
				}
			}, TaskScheduler.Default);
		}
		string suffix = (markPending ? "（15 秒稳跑验证中）" : "（已自动静默恢复）");
		return (Ok: true, Message: flag2 ? ("已写入并校验：" + appliedSum + suffix) : ("命令已受理：" + appliedSum + suffix));
	}

	private object BuildCpuPowerTuneStatusDto(bool includeLiveParking = true)
	{
		var battery = WindowsSleepPolicyService.IsOnBattery();
        bool valueOrDefault = battery.GetValueOrDefault();
		CoreParkingStatusDto coreParkingStatusDto = _coreParkingService.ReadStatus(includeLiveParking, valueOrDefault, _configState.CoreParkingPreset, _configState.CoreParkingEnabled);
        if (!battery.HasValue) coreParkingStatusDto.ActivePowerSource = "unknown";
		HardwareDaemonStatus status = _systemController.HardwareClient.GetStatus();
		UndervoltGuardRecord undervoltGuardRecord = _undervoltGuard.Load();
		string text = status.UndervoltBackend;
		if (string.IsNullOrWhiteSpace(text) || text == "none")
		{
			text = (string.Equals(status.CpuVendor, "Intel", StringComparison.OrdinalIgnoreCase) ? "intel-msr-150" : (string.Equals(status.CpuVendor, "AMD", StringComparison.OrdinalIgnoreCase) ? "amd-smu-co" : "none"));
		}
		return new
		{
			topology = coreParkingStatusDto.Topology,
			coreParking = coreParkingStatusDto,
			undervolt = new
			{
				enabled = _configState.UndervoltEnabled,
				applyOnBoot = _configState.UndervoltApplyOnBoot,
				allowExtended = _configState.UndervoltAllowExtendedRange,
				backend = text,
				probed = status.UndervoltProbed,
				supported = status.UndervoltSupported,
				reason = status.UndervoltReason,
				appliedSummary = status.AppliedUndervoltSummary,
				readbackVerified = status.UndervoltReadbackVerified,
				amdAllCoreCo = _configState.UndervoltAmdAllCoreCo,
				amdPerCoreCo = _configState.UndervoltAmdPerCoreCo,
				intelCoreMv = _configState.UndervoltIntelCoreMv,
				intelCacheMv = _configState.UndervoltIntelCacheMv,
				intelIgpuMv = _configState.UndervoltIntelIgpuMv,
				igpuSupported = (!string.Equals(status.AmdCpuCodeName, "StrixHalo", StringComparison.OrdinalIgnoreCase) && text == "intel-msr-150")
			},
			guard = new
			{
				state = string.Equals(undervoltGuardRecord.State,"verified",StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(undervoltGuardRecord.ParameterFingerprint,ConfiguredUndervoltKey(status.UndervoltBackend),StringComparison.Ordinal) ? "parameters_changed" : undervoltGuardRecord.State,
				lastAttemptUtc = undervoltGuardRecord.LastAttemptUtc,
				lastSummary = undervoltGuardRecord.LastSummary,
				verifyDurationSeconds = undervoltGuardRecord.VerifyDurationSeconds,
				bootNotice = _undervoltBootNotice
			}
		};
	}

	private object HandleGetCpuPowerTuneStatus()
	{
		return new
		{
			ok = true,
			cpuPowerTuneStatus = BuildCpuPowerTuneStatusDto()
		};
	}

	private object HandleSetCoreParking(JsonElement payload)
	{
		lock (_coreParkingApplyGate)
		{
			JsonElement value;
			string text = ((payload.TryGetProperty("powerSource", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? "") : "");
			if (text != "ac" && text != "dc") return new { ok = false, message = "未选择明确的供电方案，软关核未写入。" };
			JsonElement value2;
			string text2 = ((payload.TryGetProperty("preset", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? "custom") : "custom");
			JsonElement value3;
			int value4;
			int num = ((payload.TryGetProperty("maxCores", out value3) && value3.TryGetInt32(out value4)) ? value4 : 0);
			JsonElement value5;
			int value6;
			int num2 = ((payload.TryGetProperty("maxPCores", out value5) && value5.TryGetInt32(out value6)) ? value6 : 0);
			JsonElement value7;
			int value8;
			var topo = _coreParkingService.BuildTopologyDto(false);
			if (!topo.TopologyValid || topo.TotalPhysicalCores < 1)
				return new { ok = false, message = "尚未确认有效的处理器核心拓扑，已拒绝写入软关核策略。" };
			string identity = $"{topo.TotalPhysicalCores}:{topo.PCoreCount}:{topo.ECoreCount}";
			if (!payload.TryGetProperty("expectedTopology", out var expected) || expected.GetString() != identity ||
				(topo.IsHybrid ?
				(num2 < 1 || num2 > topo.PCoreCount || !payload.TryGetProperty("maxECores", out value7) ||
				 !value7.TryGetInt32(out value8) || value8 < 0 || value8 > topo.ECoreCount ||
				 (num > 0 && num < topo.TotalPhysicalCores && num2 + value8 > num)) :
				(num < 1 || num > topo.TotalPhysicalCores)))
				return new { ok = false, message = "处理器信息已变化或参数超界，请重新读取。" };
			int num3 = topo.IsHybrid ? payload.GetProperty("maxECores").GetInt32() : 0;
			var (flag, message, coreParking) = _coreParkingService.Apply(text, num, num2, num3, text2);
			if (flag)
			{
				_lastAutomaticCoreParking = null;
				if (text=="dc") _configState.CoreParkingDcPreset = text2;
                else _configState.CoreParkingAcPreset = text2;
                bool otherActive = text=="dc"
                    ? _configState.CoreParkingAcPreset!="all" && (_configState.CoreParkingAcMaxCores>0 || _configState.CoreParkingAcMaxPCores>0)
                    : _configState.CoreParkingDcPreset!="all" && (_configState.CoreParkingDcMaxCores>0 || _configState.CoreParkingDcMaxPCores>0);
                _configState.CoreParkingEnabled = otherActive || !string.Equals(text2, "all", StringComparison.OrdinalIgnoreCase);
				_configState.CoreParkingPreset = text2;
				if (string.Equals(text, "dc", StringComparison.OrdinalIgnoreCase))
				{
					_configState.CoreParkingDcMaxCores = num;
					_configState.CoreParkingDcMaxPCores = num2;
					_configState.CoreParkingDcMaxECores = num3;
				}
				else
				{
					_configState.CoreParkingAcMaxCores = num;
					_configState.CoreParkingAcMaxPCores = num2;
					_configState.CoreParkingAcMaxECores = num3;
				}
				var (hasConflict, _) = HybridCoreSchedulerService.CheckCoreParkingConflict(_configState.HybridCoreMode, coreParking);
				if (hasConflict)
				{
					_configState.HybridCoreMode = "auto";
					_cpuPlanService.GlobalCorePreference = "auto";
					HybridCoreSchedulerService.ApplyLiveHeteroPolicy("auto");
					SyncCpuScheduling(_activeRuntimeGame, gameChanged: true);
					message += "；与原核心调度互斥，已自动将核心调度切回「自动」";
				}
				ScheduleSaveSettings();
				BroadcastStateSnapshot();
			}
			return new
			{
				ok = flag,
				message = message,
				cpuPowerTuneStatus = BuildCpuPowerTuneStatusDto(),
				coreParking = coreParking
			};
		}
	}

	private object HandleResetCoreParking()
	{
		lock (_coreParkingApplyGate)
		{
			var (flag, message, coreParking) = _coreParkingService.ResetAll();
			if (flag)
			{
				_lastAutomaticCoreParking = null;
				_configState.CoreParkingEnabled = false;
				_configState.CoreParkingPreset = "all";
                _configState.CoreParkingAcPreset = _configState.CoreParkingDcPreset = "all";
				_configState.CoreParkingAcMaxCores = 0;
				_configState.CoreParkingDcMaxCores = 0;
				_configState.CoreParkingAcMaxPCores = 0;
				_configState.CoreParkingAcMaxECores = 0;
				_configState.CoreParkingDcMaxPCores = 0;
				_configState.CoreParkingDcMaxECores = 0;
				ScheduleSaveSettings();
				BroadcastStateSnapshot();
			}
			return new
			{
				ok = flag,
				message = message,
				cpuPowerTuneStatus = BuildCpuPowerTuneStatusDto(),
				coreParking = coreParking
			};
		}
	}

	private object HandleProbeUndervolt()
	{
		var (ok, backend, supported, reason, currentSummary, _) = _systemController.HardwareClient.ProbeUndervolt();
		BroadcastStateSnapshot();
		return new
		{
			ok = ok,
			backend = backend,
			supported = supported,
			reason = reason,
			currentSummary = currentSummary,
			cpuPowerTuneStatus = BuildCpuPowerTuneStatusDto(includeLiveParking: false)
		};
	}

	private object HandleApplyUndervolt(JsonElement payload)
	{
		lock(_undervoltApplyGate) return HandleApplyUndervoltLocked(payload);
	}
	private object HandleApplyUndervoltLocked(JsonElement payload)
	{
		JsonElement value;
		bool flag = payload.TryGetProperty("allowExtended", out value) && value.ValueKind == JsonValueKind.True;
		int minAmd = (flag ? (-50) : (-30));
		int min = (flag ? (-150) : (-100));
		_configState.UndervoltAllowExtendedRange = flag;
		if (payload.TryGetProperty("amdAllCoreCo", out var value2) && value2.TryGetInt32(out var value3))
		{
			_configState.UndervoltAmdAllCoreCo = Math.Clamp(value3, minAmd, 0);
		}
		if (payload.TryGetProperty("amdPerCoreCo", out var value4) && value4.ValueKind == JsonValueKind.Array)
		{
			_configState.UndervoltAmdPerCoreCo = (from e in value4.EnumerateArray()
				where e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var _)
				select Math.Clamp(e.GetInt32(), minAmd, 0)).ToList();
		}
		else
		{
			_configState.UndervoltAmdPerCoreCo = new List<int>();
		}
		if (payload.TryGetProperty("intelCoreMv", out var value5) && value5.TryGetInt32(out var value6))
		{
			_configState.UndervoltIntelCoreMv = Math.Clamp(value6, min, 0);
		}
		if (payload.TryGetProperty("intelCacheMv", out var value7) && value7.TryGetInt32(out var value8))
		{
			_configState.UndervoltIntelCacheMv = Math.Clamp(value8, min, 0);
		}
		if (payload.TryGetProperty("intelIgpuMv", out var value9) && value9.TryGetInt32(out var value10))
		{
			_configState.UndervoltIntelIgpuMv = Math.Clamp(value10, min, 0);
		}
		if (!_configState.UndervoltBootPolicyChosen && !_configState.UndervoltEnabled &&
			string.IsNullOrWhiteSpace(_configState.UndervoltFingerprintKey))
			_configState.UndervoltApplyOnBoot = true;
		_configState.UndervoltBootPolicyChosen = true;
		_configState.UndervoltEnabled = true;
		_configState.UndervoltFingerprintKey = ResolveCurrentHardwareFingerprintKey();
		_undervoltBootNotice = string.Empty;
		var (flag2, message) = TryApplyConfiguredUndervolt(markPending: true, automatic: false);
		if (!flag2)
		{
			_configState.UndervoltEnabled = false;
			_configState.UndervoltApplyOnBoot=false;
		}
		ScheduleSaveSettings();
		BroadcastStateSnapshot();
		return new
		{
			ok = flag2,
			message = message,
			cpuPowerTuneStatus = BuildCpuPowerTuneStatusDto(includeLiveParking: false)
		};
	}

	private object HandleResetUndervolt()
	{
		lock(_undervoltApplyGate) return HandleResetUndervoltLocked();
	}
	private object HandleResetUndervoltLocked()
	{
		Interlocked.Increment(ref _undervoltVerifySeq);
		_undervoltAppliedInCurrentSession = false;
		var (flag, text, verified, _) = _systemController.HardwareClient.ResetUndervolt();
		_configState.UndervoltApplyOnBoot = false;
		_undervoltBootNotice = string.Empty;
        _configState.UndervoltEnabled=false;
        string message;
        if (OemHardwareSafety.ResetVerified(flag,verified))
        {
            _configState.UndervoltAmdAllCoreCo=0;
            _configState.UndervoltAmdPerCoreCo=new List<int>();
            _configState.UndervoltIntelCoreMv=0;
            _configState.UndervoltIntelCacheMv=0;
            _configState.UndervoltIntelIgpuMv=0;
            _undervoltGuard.MarkReset(ResolveCurrentHardwareFingerprintKey());
            message="已逐项回读确认 CPU 降压归零";
        }
        else if(flag)
        {
            message="归零命令已受理，但当前平台没有独立回读；已关闭自动降压并保留待确认记录，实际偏移请人工核验";
            _undervoltGuard.MarkResetUnverified(ResolveCurrentHardwareFingerprintKey(),message);
        }
        else
        {
            message=string.IsNullOrWhiteSpace(text) ? "归零降压未确认，已关闭开机自启并保留异常记录" : text;
            _undervoltGuard.MarkFailed(ResolveCurrentHardwareFingerprintKey(),message);
        }
        ScheduleSaveSettings();
        BroadcastStateSnapshot();
        return new
        {
            ok=OemHardwareSafety.ResetVerified(flag,verified),
            accepted=flag,
            verified,
            message,
            cpuPowerTuneStatus=BuildCpuPowerTuneStatusDto(includeLiveParking:false)
        };
    }

	private object HandleSetUndervoltBootPolicy(JsonElement payload)
	{
		JsonElement value;
		bool flag = payload.TryGetProperty("applyOnBoot", out value) && value.ValueKind == JsonValueKind.True;
		lock (_undervoltApplyGate)
		{
			_configState.UndervoltBootPolicyChosen = true;
			_configState.UndervoltApplyOnBoot = flag;
			if (flag && _undervoltAppliedInCurrentSession && _configState.UndervoltEnabled)
			{
				HardwareDaemonStatus st = _systemController.HardwareClient.GetStatus();
				string fp = ResolveCurrentHardwareFingerprintKey();
				if (!string.IsNullOrWhiteSpace(fp) && !string.IsNullOrWhiteSpace(st.UndervoltBackend) && st.UndervoltBackend != "none")
				{
					string pKey = ConfiguredUndervoltKey(st.UndervoltBackend);
					UndervoltGuardRecord rec = _undervoltGuard.Load();
					if (string.Equals(rec.State, "verified", StringComparison.OrdinalIgnoreCase))
					{
						_undervoltGuard.EvaluateOnStartup(fp, UndervoltSafetyGuard.ComputeCurrentBootId(), pKey);
					}
					_undervoltBootNotice = string.Empty;
				}
			}
		}
		ScheduleSaveSettings();
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			message = (flag ? "已开启开机自动恢复当前降压（无需重复压力验证）" : "已设为仅本次运行生效（重启自动恢复默认）"),
			cpuPowerTuneStatus = BuildCpuPowerTuneStatusDto(includeLiveParking: false)
		};
	}

	private CpuApplyState? CpuVisibleState(CpuScheduleView view, CpuApplyState? state)
	{
		if (state != null)
		{
			GameEntry? activeRuntimeGame = _activeRuntimeGame;
			if (activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning && activeRuntimeGame.RunningPid == state.Pid && string.Equals(activeRuntimeGame.Id, state.GameId, StringComparison.OrdinalIgnoreCase) && view.Games.TryGetValue(state.GameId, out CpuScheduleSettings? value) && value.ConfigRevision == state.ConfigRevision)
			{
				return state;
			}
		}
		return null;
	}

	private GameEntry? ResolveCpuGame(string id)
	{
		string id2 = id;
		if (_libraryStatus != "ready" || string.IsNullOrWhiteSpace(id2))
		{
			return null;
		}
		IReadOnlyList<GameEntry> gameCacheView = _gameCacheView;
		GameEntry[] array = gameCacheView.Where((GameEntry g) => string.Equals(g.Id, id2, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
		if (array.Length != 1 || array[0].Platform == GamePlatform.RunningProcess)
		{
			return null;
		}
		GameEntry target = array[0];
		try
		{
			if (string.IsNullOrWhiteSpace(target.MainExecutablePath) || !Path.IsPathFullyQualified(target.MainExecutablePath))
			{
				return null;
			}
			string full = Path.GetFullPath(target.MainExecutablePath);
			if (gameCacheView.Any((GameEntry other) => other != target && ExactImage(other.MainExecutablePath, full)))
			{
				return null;
			}
			return target;
		}
		catch (Exception ex) when (((ex is ArgumentException || ex is NotSupportedException || ex is IOException) ? 1 : 0) != 0)
		{
			return null;
		}
	}

	private static bool CpuRevision(JsonElement payload, string field, out long value)
	{
		value = -1L;
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(field, out var value2) && value2.ValueKind == JsonValueKind.Number && value2.TryGetInt64(out value))
		{
			long num = value;
			if (num >= 0)
			{
				return num <= 9007199254740991L;
			}
			return false;
		}
		return false;
	}

	private static bool TryMergeCpuSettings(JsonElement patch, CpuScheduleSettings cfg)
	{
		if (patch.ValueKind != JsonValueKind.Object)
		{
			return false;
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		try
		{
			foreach (JsonProperty item in patch.EnumerateObject())
			{
				if (!hashSet.Add(item.Name))
				{
					return false;
				}
				JsonElement value = item.Value;
				switch (item.Name)
				{
				case "coreRangeOn":
					cfg.CoreRangeOn = value.GetBoolean();
					break;
				case "corePolicy":
					cfg.CorePolicy = value.GetString() ?? "";
					break;
				case "coreCpus":
					cfg.CoreCpus = ReadIds(value);
					break;
				case "coreIsolation":
					cfg.CoreIsolation = value.GetBoolean();
					break;
				case "renderAffinityOn":
					cfg.RenderAffinityOn = value.GetBoolean();
					break;
				case "affinityMode":
					cfg.AffinityMode = value.GetString() ?? "";
					break;
				case "affinityPhysicalCpus":
					cfg.AffinityPhysicalCpus = ReadIds(value);
					break;
				case "fullCoreAvoid":
					cfg.FullCoreAvoid = value.GetBoolean();
					break;
				case "priorityClass":
					cfg.PriorityClass = value.GetString() ?? "";
					break;
				case "gameThreadBoost":
					cfg.GameThreadBoost = value.GetBoolean();
					break;
				default:
					return false;
				}
			}
			return hashSet.Count != 0;
		}
		catch (Exception ex) when (((ex is InvalidOperationException || ex is FormatException) ? 1 : 0) != 0)
		{
			return false;
		}
		static List<int> ReadIds(JsonElement ids)
		{
			if (ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() > 4096)
			{
				throw new FormatException();
			}
			return ids.EnumerateArray().Select(delegate(JsonElement id)
			{
				JsonElement jsonElement = id;
				return jsonElement.GetInt32();
			}).ToList();
		}
	}

	private object SaveCpuSchedule(JsonElement payload)
	{
		string requested = SaveStr(payload, "gameId");
		string text = SaveStr(payload, "expectedTopologyRevision");
		if (text.Length == 0 || !CpuRevision(payload, "expectedMembershipRevision", out var value) || !CpuRevision(payload, "expectedConfigRevision", out var value2) || !_libraryReadGate.Wait(0))
		{
			return Reject("stale_revision");
		}
		try
		{
			GameDirectory gameDirectory = _gameDirectory;
			if (SaveStr(payload, "expectedLibraryRevision") != gameDirectory.Revision)
			{
				return Reject("stale_revision");
			}
			GameEntry? gameEntry = ResolveCpuGame(requested);
			if (gameEntry == null)
			{
				return Reject("unknown_game");
			}
			CpuScheduleSettings cfg = _cpuPlanService.Store.Get(gameEntry.Id) ?? new CpuScheduleSettings
			{
				PriorityClass = "leave"
			};
			if (!payload.TryGetProperty("settings", out var value3) || !TryMergeCpuSettings(value3, cfg))
			{
				return Reject("invalid_rule");
			}
			JsonElement value4;
			JsonElement value5;
			bool confirmTopologyChange = payload.TryGetProperty("confirmTopologyChange", out value4) && value4.ValueKind == JsonValueKind.True && (value3.TryGetProperty("coreCpus", out value5) || value3.TryGetProperty("affinityPhysicalCpus", out value5));
			CpuScheduleChangeResult cpuScheduleChangeResult = _cpuPlanService.Save(gameEntry.Id, cfg, value, value2, text, confirmTopologyChange);
			if (!cpuScheduleChangeResult.Ok)
			{
				return Reject(cpuScheduleChangeResult.ReasonCode);
			}
			CpuScheduleView view = _cpuPlanService.Store.GetView();
			view.Games.TryGetValue(gameEntry.Id, out CpuScheduleSettings? value6);
			GameEntry? activeRuntimeGame = _activeRuntimeGame;
			if (activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning && string.Equals(activeRuntimeGame.Id, gameEntry.Id, StringComparison.OrdinalIgnoreCase))
			{
				_cpuActual = (_cpuApplied = null);
				try
				{
					_cpuApplied = _cpuPlanService.ReapplyExplicitlySaved(activeRuntimeGame);
					CpuApplyState? cpuApplied = _cpuApplied;
					if (cpuApplied != null && cpuApplied.Applied)
					{
						int? runningPid = activeRuntimeGame.RunningPid;
						if (runningPid.HasValue)
						{
							int valueOrDefault = runningPid.GetValueOrDefault();
							_cpuActual = _cpuPlanService.ReadActual(gameEntry.Id, valueOrDefault);
						}
					}
				}
				catch (Exception ex)
				{
					LogDiag("CPU readback unavailable: " + ex.Message);
				}
			}
			BroadcastStateSnapshot();
			return new
			{
				ok = true,
				gameId = gameEntry.Id,
				settings = value6,
				changed = cpuScheduleChangeResult.Changed,
				reasonCode = cpuScheduleChangeResult.ReasonCode,
				cpuScheduleMembershipRevision = view.MembershipRevision,
				cpuScheduleExcludedGameIds = view.ExcludedGameIds,
				cpuLibraryRevision = gameDirectory.Revision,
				topologyRevision = text
			};
		}
		finally
		{
			_libraryReadGate.Release();
		}
		object Reject(string code)
		{
			string gameId = requested;
			string message;
			switch (code)
			{
			case "excluded":
				message = "游戏已从 CPU 调度移出，请先恢复。";
				break;
			case "stale_revision":
			case "topology_changed":
				message = "游戏库、处理器或原方案已变化，请重新打开后核对。";
				break;
			case "unknown_game":
				message = "无法确认唯一的游戏及主程序，请重新扫描游戏库。";
				break;
			case "invalid_rule":
				message = "调度选项冲突，请核对核心范围、线程亲和与优先级。";
				break;
			case "unavailable_cpu":
				message = "所选核心已不可用，请重新选择。";
				break;
			case "insufficient_cores":
				message = "可用整核不足，请调整范围或关闭隔离、避让。";
				break;
			default:
				message = "CPU 方案未能保存，请检查原配置和写入权限。";
				break;
			}
			return new
			{
				ok = false,
				gameId = gameId,
				reasonCode = code,
				message = message
			};
		}
	}

	private object LiveCpuAffinity(JsonElement payload, bool apply)
	{
		string id = SaveStr(payload, "gameId");
		string text = SaveStr(payload, "expectedTopologyRevision");
		if (payload.ValueKind != JsonValueKind.Object || text.Length == 0 || !CpuRevision(payload, "expectedMembershipRevision", out var value) || !CpuRevision(payload, "expectedConfigRevision", out var value2) || !_libraryReadGate.Wait(0))
		{
			return Fail("stale_revision", "游戏库或方案正在更新，请刷新后重试。");
		}
		try
		{
			CpuScheduleView view = _cpuPlanService.Store.GetView();
			GameEntry? game = ResolveCpuGame(id);
			CpuScheduleSettings? value3;
			long num = ((game != null && view.Games.TryGetValue(game.Id, out value3)) ? value3.ConfigRevision : 0);
			if (game == null || SaveStr(payload, "expectedLibraryRevision") != _gameDirectory.Revision || view.MembershipRevision != value || num != value2 || CpuTopology.Current.Revision != text || view.ExcludedGameIds.Any((string g) => string.Equals(g, game.Id, StringComparison.OrdinalIgnoreCase)))
			{
				return Fail("stale_revision", "不能核对游戏、配置或处理器状态，请刷新。");
			}
			GameEntry? gameEntry = _activeRuntimeGame;
			if (gameEntry != null && gameEntry.IsCurrentlyRunning)
			{
				int? runningPid = gameEntry.RunningPid;
				if (runningPid.HasValue && runningPid.GetValueOrDefault() > 0 && string.Equals(gameEntry.Id, game.Id, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(game.MainExecutablePath) && ExactImage(gameEntry.MainExecutablePath, Path.GetFullPath(game.MainExecutablePath)))
				{
					goto IL_01a8;
				}
			}
			gameEntry = null;
			goto IL_01a8;
			IL_01a8:
			if (!apply)
			{
				_cpuAffinityOwnerToken = null;
				CpuAffinitySnapshot cpuAffinitySnapshot = _cpuPlanService.InspectAffinity(gameEntry, game.Id);
				_cpuAffinityOwnerToken = cpuAffinitySnapshot.AffinityRevision;
				return cpuAffinitySnapshot;
			}
			string text2 = SaveStr(payload, "affinityRevision");
			if (text2.Length == 0 || text2.Length > 128 || _cpuAffinityOwnerToken != text2)
			{
				return Fail("stale_affinity", "本次调度确认已过期，请重新读取。");
			}
			_cpuAffinityOwnerToken = null;
			if (gameEntry == null)
			{
				return Fail("not_running", "本局游戏已退出，未执行。");
			}
			string text3 = SaveStr(payload, "action");
			string text4 = SaveStr(payload, "threadStarted");
			string text5 = SaveStr(payload, "field");
			bool flag;
			switch (text3)
			{
			case "process-hard":
			case "process-soft":
			case "process-hard-default":
			case "process-soft-default":
			case "thread-hard":
			case "thread-hard-default":
			case "whole-core":
			case "restore-original":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag)
			{
				return Fail("invalid_rule", "不能识别该调度操作。");
			}
			int? threadId = null;
			if (payload.TryGetProperty("threadId", out var value4))
			{
				int value5 = 0;
				flag = value4.ValueKind != JsonValueKind.Number || !value4.TryGetInt32(out value5) || value5 <= 0;
				if (!flag)
				{
					int length = text4.Length;
					flag = ((length < 1 || length > 100) ? true : false);
				}
				if (flag)
				{
					return Fail("invalid_rule", "线程身份无效，请重新选择。");
				}
				threadId = value5;
			}
			if (!TryAffinityIds(payload, "cpus", out int[] ids) || !TryAffinityIds(payload, "reservedCoreIndices", out int[] ids2) || text5.Length > 30 || (!threadId.HasValue && text4.Length != 0))
			{
				return Fail("invalid_rule", "逻辑处理器或物理核心选择无效。");
			}
			bool flag2 = false;
			if (payload.TryGetProperty("persist", out var value6))
			{
				if ((int)(value6.ValueKind - 5) > 1)
				{
					return Fail("invalid_rule", "保存范围无效。");
				}
				flag2 = value6.GetBoolean();
			}
			flag = flag2;
			if (flag)
			{
				bool flag3;
				switch (text3)
				{
				case "process-soft":
				case "process-hard":
				case "whole-core":
					flag3 = true;
					break;
				default:
					flag3 = false;
					break;
				}
				flag = !flag3;
			}
			if (flag)
			{
				return Fail("invalid_rule", "线程编号、清除和恢复操作只用于本局，不写入方案。");
			}
			CpuAffinityResponse result = _cpuPlanService.ChangeAffinity(gameEntry, game.Id, new CpuAffinityRequest
			{
				AffinityRevision = text2,
				Action = text3,
				Cpus = ids,
				ThreadId = threadId,
				ThreadStarted = ((text4.Length == 0) ? null : text4),
				ReservedCoreIndices = ids2,
				Persist = flag2,
				Field = ((text5.Length == 0) ? null : text5)
			});
			_cpuActual = (_cpuApplied = null);
			return result;
		}
		finally
		{
			_libraryReadGate.Release();
		}
		static object Fail(string code, string message)
		{
			return new
			{
				ok = false,
				reasonCode = code,
				message = message
			};
		}
	}

	private static bool TryAffinityIds(JsonElement payload, string name, out int[] ids)
	{
		ids = Array.Empty<int>();
		if (!payload.TryGetProperty(name, out var value))
		{
			return true;
		}
		if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 4096)
		{
			return false;
		}
		HashSet<int> hashSet = new HashSet<int>();
		foreach (JsonElement item in value.EnumerateArray())
		{
			if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var value2) || value2 < 0 || !hashSet.Add(value2))
			{
				return false;
			}
		}
		ids = hashSet.Order().ToArray();
		return true;
	}

	private object ChangeCpuScheduleGameMembership(JsonElement payload, bool excluded)
	{
		string requested = SaveStr(payload, "gameId");
		if (string.IsNullOrWhiteSpace(requested))
		{
			return Reject("invalid_id");
		}
		if (!CpuRevision(payload, "expectedMembershipRevision", out var value) || (excluded && !CpuRevision(payload, "expectedConfigRevision", out var _)) || !_libraryReadGate.Wait(0))
		{
			return Reject("stale_revision");
		}
		try
		{
			if (SaveStr(payload, "expectedLibraryRevision") != _gameDirectory.Revision)
			{
				return Reject("stale_revision");
			}
			GameEntry? gameEntry = ResolveCpuGame(requested);
			if (gameEntry == null)
			{
				return Reject("unknown_game");
			}
			long? expectedConfigRevision = (excluded ? new long?(payload.GetProperty("expectedConfigRevision").GetInt64()) : null);
			CpuScheduleChangeResult cpuScheduleChangeResult = _cpuPlanService.ChangeGameMembership(gameEntry.Id, excluded, value, (string key) => !_watchdogCts.IsCancellationRequested && CanRetrySaveForGame(key, _libraryStatus, _gameCacheView, _activeRuntimeGame, File.Exists, HasNamedProcess), expectedConfigRevision);
			if (cpuScheduleChangeResult.Ok && cpuScheduleChangeResult.Changed)
			{
				BroadcastStateSnapshot();
			}
			return CpuMembershipReply(gameEntry.Id, excluded, cpuScheduleChangeResult);
		}
		finally
		{
			_libraryReadGate.Release();
		}
		object Reject(string code)
		{
			return CpuMembershipReply(requested, excluded, CpuScheduleChangeResult.Failure(code));
		}
	}

	private object CpuMembershipReply(string gameId, bool excluded, CpuScheduleChangeResult result)
	{
		CpuScheduleView view = _cpuPlanService.Store.GetView();
		bool ok = result.Ok;
		bool changed = result.Changed;
		string reasonCode = result.ReasonCode;
		bool ok2 = ok;
		bool changed2 = changed;
		string reasonCode2 = reasonCode;
		return new
		{
			ok = ok2,
			changed = changed2,
			gameId = gameId,
			reasonCode = reasonCode2,
			message = result.ReasonCode switch
			{
				"ok" => (!excluded) ? "已恢复到 CPU 调度列表，原方案可继续使用；本次没有改动系统调度。" : "已从 CPU 调度移除。原 CPU 方案已保留，不影响游戏库或已手动应用的系统设置。", 
				"unchanged" => (!excluded) ? "这款游戏已经在 CPU 调度列表中。" : "这款游戏已移出 CPU 调度。", 
				"invalid_id" => "缺少游戏 ID，未改动 CPU 调度。", 
				"unknown_game" => "还不能确定是哪款游戏，请重新扫描游戏库后重试。", 
				"not_idle" => "游戏仍在运行或无法确认已退出，请先退出游戏再试。", 
				"in_use" => "CPU 调度仍在接管或收尾，请退出游戏并等待片刻再试。", 
				"stale_revision" => "CPU 调度列表已变化，请重新确认。", 
				_ => "CPU 调度配置未能写入，列表和原方案均未改动。", 
			},
			cpuLibraryRevision = _gameDirectory.Revision,
			cpuScheduleExcludedGameIds = view.ExcludedGameIds,
			cpuScheduleMembershipRevision = view.MembershipRevision
		};
	}

	internal void RaiseNotice(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return;
		}
		DateTime utcNow = DateTime.UtcNow;
		if (string.Equals(text, _lastNoticeText, StringComparison.Ordinal) && (utcNow - _lastNoticeAt).TotalMilliseconds < 600.0)
		{
			return;
		}
		_lastNoticeText = text;
		_lastNoticeAt = utcNow;
		try
		{
			this.NoticeRequested?.Invoke(text);
		}
		catch
		{
		}
	}

	private void NotifyWindowBackdropChanged()
	{
		this.WindowBackdropChanged?.Invoke(CurrentWindowBackdrop, UiThemeCatalog.IsLight(_configState.UiTheme));
		this.NoticeAppearanceChanged?.Invoke();
		SyncTaskMgrHostAppearance();
	}

	public void NotifyToast(string kind, string message)
	{
		BroadcastEvent("toast", new { kind, message });
	}

	public WebUiBridge(SettingsStore settingsStore, ComponentManager componentManager, InjectionEngine injectionEngine, GameLibraryService libraryService, RunningGameTracker runningTracker, BackgroundAutoInjector backgroundAutoInjector, InputHubService inputHub, Dispatcher dispatcher)
	{
		_settingsStore = settingsStore;
		_windowsTuning = new WindowsOptimizeService(Path.GetDirectoryName(Path.GetFullPath(settingsStore.SettingsFilePath)) ?? throw new IOException("Missing path component."), IsVerifyOrCaptureCliRun);
		_componentManager = componentManager;
		_injectionEngine = injectionEngine;
		_gameLibrary = libraryService;
		_artworkService = new GameArtworkService(MaxToolPaths.ResolveAppDataRoot());
		_runningTracker = runningTracker;
		_memoryCleaner = new MemoryCleanerService(DetectMemoryCleanProtectedGame);
		_memoryCleanTask = new MemoryCleanTaskCoordinator(() => _memoryCleaner.IsElevated, () => _memoryCleaner.CooldownRemainingMs, (bool standbyOnly) => standbyOnly ? _memoryCleaner.RunStandby() : _memoryCleaner.Run(), delegate(MemoryCleanTaskCoordinator.Status status)
		{
			BroadcastEvent("memoryCleanState", status);
			string text = NoticeCopy.Clean(status, EffectiveLanguage == "en-US");
			if (text.Length > 0)
			{
				this.FormattedNotice?.Invoke(text, "\ud83e\uddf9");
			}
		});
		_steamLossless = new SteamLosslessScaling();
		_losslessFallback = new LosslessScalingFallback(LookupLosslessGame, _steamLossless.Probe, IsLosslessEnabled, SaveLosslessSetting, _steamLossless.RequestOpen, () => Environment.TickCount64, delegate(string gameId)
		{
			BroadcastEvent("losslessScalingFallbackChanged", new { gameId });
		});
		_backgroundAutoInjector = backgroundAutoInjector;
		_communityCompatCache = new OptiCommunityCompatCache(Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "cache"));
		_communityCompatCache.LoadFromDisk();
		_inputHubService = inputHub;
		_uiThread = dispatcher;
		_configState = _settingsStore.Load();
		if (!IsVerifyOrCaptureCliRun)
		{
			ConfigureAudioEpoch(_configState.SleepGuardEnabled);
		}
		_configState.GamePerformanceRecordingEnabled = !IsVerifyOrCaptureCliRun && GamePerformanceConsent.Read(_settingsStore.SettingsFilePath);
		_saveAuto = new SaveAutoBackupService(_saveStore);
		_cloudService = new SaveCloudService(_saveStore);
		_egpuSearch = new EgpuSearchService(delegate(EgpuSearchSnapshot snapshot)
		{
			BroadcastEvent("egpuSearch", snapshot);
		});
		_egpuSearch.OnCompleted = PersistEgpuSearchPlans;
		GameXInputIsolator.Trace = delegate(string msg)
		{
			LogDiag(msg);
		};
		_xinputIsolator.InputStateUnconfirmed += () =>
		{
			_uiThread.BeginInvoke((Action)(() => RaiseNotice(EffectiveLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
				? "Gamepad state unknown. Automatic switching paused for this game. Restart the game if input stops responding."
				: "游戏手柄状态待确认，已暂停对该游戏自动切换。如手柄无响应，请重启游戏。")));
		};
		CpuScheduleRuntime.GameResolver = ResolveCpuGame;
		Task.Run(() => CpuTopology.Current);
		Win32Interop.IsProcessFrozenPredicate = _toolbox.IsPidFrozen;
		_configState.UiTheme = UiThemeCatalog.Normalize(_configState.UiTheme);
		_configState.UiLayout = (string.Equals(_configState.UiLayout, "cockpit", StringComparison.OrdinalIgnoreCase) ? "cockpit" : "bento");
		_configState.UiLanguage = UiLanguageResolver.NormalizeUiLanguage(_configState.UiLanguage);
		if (IsVerifyOrCaptureCliRun)
		{
			string customBackupPath = Path.Combine(Path.GetTempPath(), $"maxtool_verify_steady_{Environment.ProcessId}.json");
			_powerOptimizer = new PowerPeripheralOptimizer(new VerifyMemoryPowerBackend(), customBackupPath);
		}
		else
		{
			_powerOptimizer = new PowerPeripheralOptimizer();
		}
		_systemController = new SystemControlService(_powerOptimizer);
		_windowsTuning.PowerPlanGate = _steadyEcoLock;
		_windowsTuning.PowerPlanInUse = () => _steadyEcoActive || _steadyEcoRestorePending || _powerOptimizer.IsApplied;
		_systemController.NvidiaGpu = _nvidiaGpu;
		_systemController.GpuSourceMode = NormalizeGpuSource(_configState.EgpuGpuSource);
		_systemController.GpuSourceChanged += delegate
		{
			BroadcastStateSnapshot();
		};
		_gyroService = new GyroMotionService(_inputHubService, !IsVerifyOrCaptureCliRun);
		_hidHideService = new HidHideAutomationService(!IsVerifyOrCaptureCliRun);
		_virtualControllerService = new VirtualControllerService(_gyroService, _hidHideService, !IsVerifyOrCaptureCliRun, delegate
		{
			BroadcastStateSnapshot();
		});
		if (IsModuleDisabled("gamepad"))
		{
			_inputHubService.SetGamepadModuleDisabled(true);
			_virtualControllerService.SetOverlayInputMuted(muted: true);
		}
		InitJoyConService();
		InitializeCpuPowerTuneOnStartup();
		_frayxelService = new FrayxelFrameGenService();
		_frayxelService.StatusChanged += delegate
		{
			BroadcastStateSnapshot();
		};
		_frayxelService.HostStopped += delegate
		{
			RestoreFrayxelSmartRtssLimit();
		};
		_frayxelService.ApplySettings(_configState);
		_asusHotkeys.AcpiInitCallback = delegate
		{
			_asusControl.TrySendAcpiInit(out string acpiInitDetail);
			return acpiInitDetail;
		};
		SyncGyroEffectiveProfile(null);
		_inputHubService.GamepadCountChanged += delegate(int count)
		{
			BroadcastEvent("gamepadStatus", new
			{
				connectedCount = count
			});
		};
		_inputHubService.UiGamepadAction += delegate(string action)
		{
			BroadcastEvent("gamepadAction", new
			{
				action = action,
				target = _inputHubService.ActiveUiTarget
			});
		};
		_inputHubService.GamepadComboRecorded += delegate(string recordingId, List<string> buttons)
		{
			BroadcastEvent("gamepadComboRecorded", new { recordingId, buttons });
		};
		_inputHubService.BackButtonGamepadRecorded += delegate(string token, List<ushort> codes)
		{
			BroadcastEvent("backButtonGamepadRecorded", new { token, codes });
		};
		_inputHubService.QamKeyCaptured += OnQamKeyCaptured;
		_inputHubService.TouchscreenRecoveryRequested += RestoreTouchscreenFromHotkey;
		_inputHubService.HotkeyWindowReady += RegisterPendingTouchRecovery;
		_inputHubService.KeyboardLockReleased += delegate
		{
			BroadcastEvent("keyboardLock", new
			{
				enabled = false
			});
		};
		InitGlobalInputTools();
		if (!IsVerifyOrCaptureCliRun)
		{
			SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
			if (_configState.MemoryCleanOnStartup && BootMemoryClean.DelayMs(Environment.TickCount64) >= 0)
			{
				Task.Run((Func<Task?>)ScheduleBootCleanAsync);
			}
			SystemEvents.DisplaySettingsChanged += OnSystemDisplaySettingsChanged;
		}
	}

	private RtssConfigSync GetRtssConfigSync()
	{
		if (_rtssConfigSync == null)
		{
			_rtssConfigSync = new RtssConfigSync(_rtssReader, StartupDebug);
		}
		_rtssConfigSync.AllowAutoLaunch = _rtssAutoLaunchAllowed;
		return _rtssConfigSync;
	}

	public void SetRtssOwnOsdEnabled(bool enabled, bool stopProcess = true)
	{
		GetRtssConfigSync().SetOwnOsdEnabled(enabled, stopProcess);
	}

	public void EnsureRtssDetectionLevel()
	{
		GetRtssConfigSync().EnsureDetectionLevel();
	}

	private void SyncRtssAppearance()
	{
		try
		{
			if (_configState.OverlayLevel <= 0)
			{
				return;
			}
			string renderer = (_configState.OverlayRenderer ?? string.Empty).Trim();
			if (string.Equals(renderer, "native", StringComparison.OrdinalIgnoreCase) || string.Equals(renderer, "builtin", StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			GetRtssConfigSync().Request(_configState.OverlayBgOpacity, _configState.OverlayTextScale, _configState.OverlayTextColor, _configState.OverlayOpacity, _configState.OverlayFontFamily, _configState.OverlayTextShadow, _configState.OverlayBgColor);
		}
		catch (Exception ex)
		{
			StartupDebug("RTSS-CONFIG request failed: " + ex.Message);
		}
	}

	public int ResumeAllFrozenGames()
	{
		return _toolbox.ResumeAllFrozenProcesses();
	}

	public void MuteActiveGameControllerInput(nint externalForegroundHwnd)
	{
		if (!_configState.MuteGameGamepadInOverlay)
		{
			ReleaseGamepadImeMuteIfIdle();
			_overlayRelease.Close(ReleaseOwnedOverlayInput);
			if (_lastMuteLogKey != "off")
			{
				_lastMuteLogKey = "off";
				LogDiag("[mute] settings off -> nothing to do");
			}
			return;
		}
		_virtualControllerService.SetOverlayInputMuted(muted: true);
		_gyroService.SetOverlayInputMuted(muted: true);
		_joyConService?.SetOverlayInputMuted(muted: true);
		_globalVirtualGamepad?.SetOverlayInputMuted(muted: true);
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		int? num = ((activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning) ? activeRuntimeGame.RunningPid : null);
		int runPid = ((num.HasValue && num.GetValueOrDefault() > 4) ? num.Value : 0);
		int fgPid = 0;
		if (externalForegroundHwnd != 0 && Win32Interop.NativeIsWindow(externalForegroundHwnd))
		{
			Win32Interop.NativeGetWindowThreadProcessId(externalForegroundHwnd, out var processIdResult);
			if (processIdResult > 4 && processIdResult != (uint)Environment.ProcessId)
			{
				fgPid = (int)processIdResult;
			}
		}
		if (runPid == 0 && fgPid == 0)
		{
			return;
		}
		GameEntry? activeRuntimeGame2 = _activeRuntimeGame;
		int num2;
		if (activeRuntimeGame2 != null)
		{
			AntiCheatInfo antiCheat = activeRuntimeGame2.AntiCheat;
			num2 = ((antiCheat != null && antiCheat.RiskLevel == AntiCheatRiskLevel.HighRisk) ? 1 : 0);
		}
		else
		{
			num2 = 0;
		}
		bool highRiskRun = (byte)num2 != 0;
		_overlayRelease.Request(current =>
		{
			try
			{
				if (!_configState.MuteGameGamepadInOverlay) return;
				bool value = current() && runPid > 0 && _xinputIsolator.TryMuteProcess(runPid, highRiskRun);
				bool value2 = current() && fgPid > 0 && _xinputIsolator.TryMuteProcess(fgPid, highRiskRun && fgPid == runPid);
				string text = $"run={runPid}:{value}/fg={fgPid}:{value2}/muted={_xinputIsolator.HasMutedProcesses}";
				if (text != _lastMuteLogKey)
				{
					_lastMuteLogKey = text;
					LogDiag($"[mute] target runPid={runPid} fgHwnd=0x{externalForegroundHwnd:X} fgPid={fgPid} runMuted={value} fgMuted={value2} hasMuted={_xinputIsolator.HasMutedProcesses}");
				}
			}
			catch
			{
			}
		});
	}

	public void RestoreMutedGameControllerInput()
	{
		if (Round2InputPolicy.CanUnmute(IsModuleDisabled("gamepad"), _gamepadImeOverlay?.IsOpen ?? false, false))
		{
			_virtualControllerService.SetOverlayInputMuted(muted: false);
			_gyroService.SetOverlayInputMuted(muted: false);
			_joyConService?.SetOverlayInputMuted(muted: false);
			_globalVirtualGamepad?.SetOverlayInputMuted(muted: false);
		}
		_overlayRelease.Close(ReleaseOwnedOverlayInput);
	}

	private void ReleaseOwnedOverlayInput()
	{
		try { if (_xinputIsolator.HasMutedProcesses) _xinputIsolator.RestoreAll(); }
		catch (Exception ex) { LogDiag("[mute] restore failed: " + ex.Message); }
	}

	public void NotifySystemPowerSuspend(string source)
	{
		_ = PrepareSystemPowerSuspend(source, manual: false);
	}

	private long PrepareSystemPowerSuspend(string source, bool manual)
	{
		if (IsVerifyOrCaptureCliRun) return 0;
		long ticket = _sleepRequestOwnership.Prepare(manual, () => _bridgeDevicePowerGate.TrySuspend());
		if (ticket == 0) return 0;
		_audioHaptics.ObserveOrdinarySuspend(suspend: true);
		CancelDarkWakeAutoResleep("suspend");
		if (string.Equals(source, "ManualSleepButton", StringComparison.Ordinal))
		{
			Interlocked.Exchange(ref _darkWakeResleepCount, 0);
		}
		InvalidatePowerWrites(suspended: true);
		_runningTracker.InvalidateActivity();
		Interlocked.Increment(ref _devicePowerWorkToken);
		NoteDeviceSuspend(DateTime.UtcNow);
		// A suspend request is not a display-state notification. Leave real display evidence
		// unchanged; an independent display transition may arrive even if sleep is refused.
		if (_configState.SleepAutoPauseGame)
		{
			GameEntry? activeRuntimeGame = _activeRuntimeGame;
			if (activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning)
			{
				int? runningPid = activeRuntimeGame.RunningPid;
				if (runningPid.HasValue && runningPid.GetValueOrDefault() > 4)
				{
					RecordPendingSleepGameAction(_toolbox.FreezeGameForSleep(runningPid.Value, activeRuntimeGame.Title ?? activeRuntimeGame.Id, activeRuntimeGame.AntiCheat?.HasAntiCheat ?? false, activeRuntimeGame.Platform != GamePlatform.RunningProcess, activeRuntimeGame.MainExecutablePath, Interlocked.Read(ref _devicePowerWorkToken)));
					goto IL_013c;
				}
			}
		}
		RecordPendingSleepGameAction(null);
		goto IL_013c;
		IL_013c:
		if (_configState.SleepTimeoutRetryEnabled)
		{
			ArmSleepTimeoutRetry(source);
		}
		InvalidateEgpuReadiness(suspended: true);
		try
		{
			PushResumeOptions();
			_systemController.HardwareClient.NotifyPowerState("suspend", source);
		}
		catch
		{
		}
		return ticket;
	}

	public void NotifySystemPowerResume(string source, DateTime? observedGapStart = null)
	{
		string source2 = source;
		if (IsVerifyOrCaptureCliRun)
		{
			return;
		}
		DateTime utcNow = DateTime.UtcNow;
		bool flag = !_configState.SleepStrictSuspendOnly && string.Equals(source2, "DisplayWake", StringComparison.Ordinal);
		if ((!SleepQualityEvidence.IsSystemResume(source2) && !flag && (!(source2 == "InterruptClockGap") || !observedGapStart.HasValue)) || !_sleepRequestOwnership.Resume(() => _bridgeDevicePowerGate.TryResume(utcNow, observedGapStart)))
		{
			return;
		}
		_audioHaptics.ObserveOrdinarySuspend(suspend: false);
		CancelSleepTimeoutRetry("entered-sleep");
		_runningTracker.InvalidateActivity();
		OnPowerResumeReapplyCpuPowerTune();
		long token = Interlocked.Increment(ref _devicePowerWorkToken);
		_asusHotkeys.Reconnect();
		NoteDeviceResume(utcNow, source2);
		bool hasValue = _displayOffSinceUtc.HasValue;
		bool valueOrDefault = WindowsSleepPolicyService.IsOnBattery().GetValueOrDefault();
		if (_toolbox.HasSleepFrozenGame)
		{
			if (hasValue)
			{
				FrozenGameRecord? sleepFrozenGame = _toolbox.GetSleepFrozenGame();
				if (sleepFrozenGame != null)
				{
					lock (_sleepReportLock)
					{
						_deferredGameResumePending = true;
						_deferredGameResumeToken = token;
					}
					RecordSleepGameAction(token, new SleepGameActionReceipt("deferred-dark-wake", sleepFrozenGame.Pid, sleepFrozenGame.GameName, "检测到黑屏唤醒，已保持暂停「" + sleepFrozenGame.GameName + "」，点亮屏幕后自动恢复。"));
					goto IL_01a6;
				}
			}
			Task.Run(async delegate
			{
				await Task.Delay(450).ConfigureAwait(continueOnCapturedContext: false);
				SleepGameActionReceipt receipt = _toolbox.ResumeGameAfterSleep();
				RecordSleepGameAction(token, receipt);
			});
		}
		goto IL_01a6;
		IL_01a6:
		if (hasValue && valueOrDefault && _configState.SleepDarkWakeAutoResleep)
		{
			ArmDarkWakeAutoResleep(token, source2);
		}
		Volatile.Write(ref _fanResumeHeld, (!_configState.ResumeFanPolicy) ? 1 : 0);
		Volatile.Write(ref _dockResumeHeld, (!_configState.ResumeDockTuning) ? 1 : 0);
		NvidiaDriverControl.RenewGuard();
		Volatile.Write(ref _egpuSuspended, 0);
		Task<string> dockAtWake = Task.Run(delegate
		{
			NvidiaDriverSnapshot nvidiaDriverSnapshot = NvidiaDriverControl.Probe();
			ObserveWakeDock(token, nvidiaDriverSnapshot.DeviceState);
			NvidiaDriverControl.LogDisplayState("wake:" + source2, nvidiaDriverSnapshot);
			CaptureDockTimeline("wake");
			return nvidiaDriverSnapshot.DeviceState;
		});
		InvalidateEgpuReadiness();
		InvalidatePowerWrites(suspended: false);
		_tdpReconciler.NotifyPowerResume(DateTime.UtcNow, source2);
		_systemController.InvalidatePowerSchemeCache();
		_systemController.InvalidateBatteryResumeCache();
		_lastFanCurvePushUtc = DateTime.MinValue;
		if (_configState.ForceLandscapeOnStartup)
		{
			Task.Run(async delegate
			{
				await Task.Delay(1200).ConfigureAwait(continueOnCapturedContext: false);
				if (_systemController.EnsureLandscapeIfPortrait(_configState.PreferredLandscapeRotation, _configState.RememberedLandscapeDmdo, out uint rot, out string msg) && msg != "当前已是横屏")
				{
					LogDiag("[display-landscape] resume " + msg);
					BroadcastStateSnapshot();
				}
			});
		}
		long resumeChargeOwner = Interlocked.Read(ref _chargeRequest);
		Task.Run(async delegate
		{
			try
			{
				if (token != Interlocked.Read(ref _devicePowerWorkToken))
				{
					return;
				}
				bool daemonAck = _systemController.HardwareClient.NotifyPowerState("resume", source2, observedGapStart);
				RecordDeviceRecovery(token, (SleepRecoveryReport last) => last.AcknowledgeDaemon(daemonAck));
			}
			catch
			{
			}
			try
			{
				lock (_chargeLimitGate)
				{
					BatteryChargeLimitStatus status = _chargeLimitService.GetStatus(_configState.BatteryChargeLimitEnabled, _configState.BatteryChargeLimitPercent);
                    bool StillOwner() => token==Interlocked.Read(ref _devicePowerWorkToken) && resumeChargeOwner==Interlocked.Read(ref _chargeRequest) &&
                        _configState.ResumeBatteryLimit && _configState.BatteryChargeLimitEnabled && Volatile.Read(ref _powerSuspended)==0;
                    if(StillOwner() && status.Enabled && status.Backend is ("asus_atkacpi" or "asus_wmi" or "lenovo_wmi"))
                    {
                        var receipt=_chargeLimitService.RecoverOnWake(status,StillOwner);
                        if(StillOwner()) RecordDeviceRecovery(token,last=>receipt.Verified ? last with {Charge=receipt.Sent?"restored-readback":"readback-matched"} : last.RecordCharge(receipt.Accepted));
                    }
				}
			}
			catch (Exception ex)
			{
				LogDiag("[charge-limit] resume reapply failed: " + ex.Message);
			}
			if (await dockAtWake.ConfigureAwait(continueOnCapturedContext: false) != "absent" && token == Interlocked.Read(ref _devicePowerWorkToken) && _configState.ResumeDockTuning)
			{
				await TryReapplyEgpuAfterReconnectAsync("power-resume", delegate(string proof)
				{
					string proof2 = proof;
					RecordDeviceRecovery(token, (SleepRecoveryReport last) => last.RecordDock(proof2));
				}).ConfigureAwait(continueOnCapturedContext: false);
			}
		});
	}

	private void OnSystemPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
	{
		if (e.Mode == PowerModes.Suspend)
		{
			NotifySystemPowerSuspend("SystemEvents.Suspend");
		}
		else if (e.Mode == PowerModes.Resume)
		{
			NotifySystemPowerResume("SystemEvents.Resume");
		}
		else if (e.Mode == PowerModes.StatusChange)
		{
			RefreshPowerWriteScope();
			bool? onBatteryNow = WindowsSleepPolicyService.IsOnBattery();
			QueueAsusPowerReconcile();
			// StatusChange includes battery percentage and other non-topology events.
			// Real device notifications/resume still invalidate NVIDIA readiness;
			// power-linkage/core parking observe independently in the poll.
			if (_displayOffSinceUtc.HasValue && onBatteryNow.GetValueOrDefault() && _configState.SleepDarkWakeAutoResleep)
			{
				ArmDarkWakeAutoResleep(Volatile.Read(ref _devicePowerWorkToken), "BatteryUnplugDuringDarkWake");
			}
		}
	}

	private void OnSystemDisplaySettingsChanged(object? sender, EventArgs e)
	{
		int seq = Interlocked.Increment(ref _displaySettingsChangeSeq);
		Task.Delay(TimeSpan.FromMilliseconds(900.0)).ContinueWith(delegate
		{
			if (Volatile.Read(ref _displaySettingsChangeSeq) != seq)
			{
				return;
			}
			try
			{
				DisplayOrientationInfo info = _systemController.GetPrimaryDisplayOrientationInfo();
				if (info.IsNativePortrait && !info.IsPortraitNow && (info.CurrentRotation == 1u || info.CurrentRotation == 3u) && _configState.RememberedLandscapeDmdo != info.CurrentRotation)
				{
					_configState.RememberedLandscapeDmdo = info.CurrentRotation;
					PersistSettingsNow();
				}
				BroadcastStateSnapshot();
			}
			catch
			{
			}
		}, TaskScheduler.Default);
	}

	public void Dispose()
	{
		Volatile.Write(ref _egpuSuspended, 1);
		try
		{
			_cpuPlanService.Release();
		}
		catch
		{
		}
		Cleanup(delegate
		{
			_watchdogCts.Cancel();
			_cpuFreqWatchdog?.Dispose();
		});
		Cleanup(delegate
		{
			_rtssConfigSync?.Dispose();
		});
		Cleanup(delegate
		{
			_uiProbe?.Dispose();
			_asusHotkeys.Dispose();
			_asusControl.Dispose();
			_localAiApi?.Dispose();
		});
		Cleanup(delegate
		{
			_joyConService?.Dispose();
		});
		Cleanup(delegate
		{
			_uiThread.Invoke(DisarmGameCompanion);
		});
		Cleanup(delegate
		{
			_uiThread.Invoke(DisposeGlobalInputTools);
		});
		Cleanup(delegate
		{
			lock (_aiTaskMgrGate)
			{
				_sharedAiTaskMgr?.Dispose();
				_sharedAiTaskMgr = null;
			}
		});
		if (!IsVerifyOrCaptureCliRun)
		{
			SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
			SystemEvents.DisplaySettingsChanged -= OnSystemDisplaySettingsChanged;
		}
		Cleanup(delegate
		{
			CancelRecordGyroTrigger();
		});
		_inputHubService.QamKeyCaptured -= OnQamKeyCaptured;
		_inputHubService.TouchscreenRecoveryRequested -= RestoreTouchscreenFromHotkey;
		_inputHubService.HotkeyWindowReady -= RegisterPendingTouchRecovery;
		Cleanup(delegate
		{
			CancelLearnQamKey();
		});
		Cleanup(delegate
		{
			_virtualControllerService.Dispose();
		});
		Cleanup(delegate
		{
			RestoreFrayxelSmartRtssLimit();
			_frayxelService.Dispose();
		});
		Cleanup(delegate
		{
			_gyroService.Dispose();
		});
		try
		{
			_audioHaptics.Dispose();
		}
		catch
		{
		}
		ConfigureAudioEpoch(requested: false);
		try
		{
			_touchGesture.Dispose();
		}
		catch
		{
		}
		Cleanup(delegate
		{
			_rtssReader.Dispose();
		});
		Cleanup(delegate
		{
			_overlayRelease.End(_xinputIsolator.Dispose);
		});
		Cleanup(delegate
		{
			_governanceCoordinator.Dispose();
		});
		Cleanup(delegate
		{
			FlushPendingSettingsSave();
		});
		if (!SuppressHardwareCleanupOnDispose || _steadyEcoActive)
		{
			Cleanup(delegate
			{
				_steadyEcoIsolator.Dispose();
			});
			Cleanup(delegate
			{
				_powerOptimizer.Dispose();
			});
		}
		Cleanup(delegate
		{
			if (!SuppressHardwareCleanupOnDispose && !(_configState.FanMode == "auto"))
			{
				HardwareDaemonStatus status = _systemController.HardwareClient.GetStatus();
				if (status.ServiceRunning && status.EcReady)
				{
					HardwareServiceClient hardwareClient = _systemController.HardwareClient;
					int manualFanPercent = _configState.ManualFanPercent;
					bool? externalFan = _configState.ExternalFanControl;
					string externalFanMode = _configState.ExternalFanMode;
					int? externalFanPercent = _configState.ExternalFanPercent;
					hardwareClient.SetFan("auto", manualFanPercent, 48, null, null, externalFan, externalFanMode, externalFanPercent);
				}
			}
		});
		Cleanup(delegate
		{
			if (!SuppressHardwareCleanupOnDispose && !string.Equals(_configState.IgpuClockMode, "auto", StringComparison.OrdinalIgnoreCase) && _systemController.HardwareClient.GetStatus().ServiceRunning)
			{
				_systemController.HardwareClient.SetIgpuClock(0);
			}
		});
		Cleanup(delegate
		{
			_toolbox.Dispose();
		});
		Cleanup(delegate
		{
			_systemController.Dispose();
		});
		static void Cleanup(Action close)
		{
			try
			{
				close();
			}
			catch (Exception value)
			{
				Trace.WriteLine(value);
			}
		}
	}

	public Task InitializeAsync()
	{
		return Task.CompletedTask;
	}

	public void StartRuntimeAfterUiReady()
	{
		if (IsVerifyOrCaptureCliRun || Interlocked.Exchange(ref _backgroundStartupOnce, 1) != 0)
		{
			return;
		}
		Task.Run(async delegate
		{
			try
			{
				await RefreshGamesCacheAsync().ConfigureAwait(continueOnCapturedContext: false);
			}
			catch
			{
			}
		});
		Task.Run(async delegate
		{
			try
			{
				MaxTool.App.BackgroundWork.Observe(Task.Run(delegate
				{
					_gyroService.InitializeProbe();
				}));
				_chargeLimitService.AttachAsusControl(_asusControl);
				_chargeLimitService.StartBackgroundProbe(delegate
				{
					lock (_chargeLimitGate)
					{
						if (Interlocked.Read(ref _chargeRequest) == 0L && Volatile.Read(ref _powerSuspended) == 0 && _configState.BatteryChargeLimitEnabled)
						{
							var (flag, batteryChargeLimitStatus) = _chargeLimitService.Apply(enabled: true, _configState.BatteryChargeLimitPercent);
							if (batteryChargeLimitStatus.Supported && !flag)
							{
								LogDiag("[charge-limit] startup apply failed: " + (batteryChargeLimitStatus.Message ?? "unknown"));
							}
						}
					}
					BroadcastStateSnapshot();
				});
				_asusHotkeys.UpdateOptions(_configState.AsusHotkeysEnabled, _configState.AsusM123RestoreEnabled, _configState.AsusM4Action, _configState.AsusHotkeysForceTakeover, _configState.AsusFnF4Action, _configState.AsusFnF12Action);
				_asusHotkeys.M4ActionRequested += HandleAsusM4Action;
				_asusHotkeys.CustomFnActionRequested += HandleAsusCustomFnAction;
				_asusHotkeys.BrightnessDeltaRequested += HandleAsusBrightnessDelta;
				_asusHotkeys.StatusNoticeRequested += msg => RaiseNotice(msg);
				_asusHotkeys.KeyboardBacklightDeltaRequested += delegate(int delta)
				{
					_asusKbdBacklightLevel = Math.Clamp(_asusKbdBacklightLevel + delta, 0, 3);
					if (_asusHotkeys.TrySetUsbKeyboardBacklightLevel(_asusKbdBacklightLevel, out string hidDetail))
					{
						LogDiag($"[asus-hid] 键盘背光(HID) -> {_asusKbdBacklightLevel} ({hidDetail})");
						RaiseNotice($"键盘背光 · {(_asusKbdBacklightLevel == 0 ? "关闭" : _asusKbdBacklightLevel + " 档")}");
					}
					else
					{
						bool acpiOk = _asusControl.StepKeyboardBacklight(delta);
						LogDiag($"[asus-hid] 键盘背光(HID失败回退ACPI) ok={acpiOk} hid={hidDetail}");
						if (acpiOk) RaiseNotice($"键盘背光 · {(_asusKbdBacklightLevel == 0 ? "关闭" : _asusKbdBacklightLevel + " 档")}");
					}
				};
				_asusHotkeys.TouchpadToggleRequested += delegate
				{
					if (_asusControl.ToggleTouchpad(out string tpDetail))
					{
						LogDiag($"[asus-hid] 触控板(ACPI) -> {tpDetail}");
						RaiseNotice($"触控板 · {tpDetail}");
					}
					else
					{
						AsusHotkeyHidService.SendTouchpadShortcut();
						LogDiag($"[asus-hid] 触控板(ACPI回退快捷键) VK_LCONTROL+VK_LWIN+VK_F24 reason={tpDetail}");
						RaiseNotice("触控板 · 已发送切换请求");
					}
				};
				_asusHotkeys.PerformanceCycleRequested += delegate { HandleAsusM4Action("cycle_power"); };
				_asusHotkeys.ListenerChanged += QueueFreshState;
				_uiProbe ??= new System.Threading.Timer(CheckUi, null, 3000, 2000);
				_ = Task.Run(_asusHotkeys.StartIfAsus);
				lock (_saveGate)
				{
					EnsureLocalAiApiInitialized();
					if (_configState.AiApiEnabled && !IsModuleDisabled("aiapi"))
					{
						if (string.IsNullOrWhiteSpace(_configState.AiApiToken))
						{
							_configState.AiApiToken = LocalAiApiService.GenerateToken();
							PersistSettingsNow();
						}
						_localAiApi?.Configure(true, _configState.AiApiPermissionLevel, _configState.AiApiPort, _configState.AiApiToken);
					}
				}
				_ = Task.Run(delegate
				{
					_asusControl.EnsureProbed();
					QueueAsusPowerReconcile();
					if (!string.IsNullOrWhiteSpace(_configState.AsusThermalProfile))
					{
						_asusControl.ApplyThermalProfile(_configState.AsusThermalProfile);
					}
					if (ReadReliableAc() == true && (_configState.AsusGpuTgpOffsetWatts >= 0 || _configState.AsusGpuDynamicBoostWatts >= AsusHardwareControlService.GpuDynamicBoostMinWatts || _configState.AsusGpuTempTargetC >= AsusHardwareControlService.GpuTempTargetMinCelsius))
					{
						int? tgpOffW = _configState.AsusGpuTgpOffsetWatts >= 0 ? _configState.AsusGpuTgpOffsetWatts : null;
						int? boostW = _configState.AsusGpuDynamicBoostWatts >= AsusHardwareControlService.GpuDynamicBoostMinWatts ? _configState.AsusGpuDynamicBoostWatts : null;
						int? tempC = _configState.AsusGpuTempTargetC >= AsusHardwareControlService.GpuTempTargetMinCelsius ? _configState.AsusGpuTempTargetC : null;
						_asusControl.ApplyGpuPower(boostW, tempC, reset: false, tgpOffsetWatts: tgpOffW);
					}
					if (_configState.AsusGpuClockCapMhz > 0 || _configState.AsusGpuCoreOffsetMhz != 0 || _configState.AsusGpuMemOffsetMhz != 0)
					{
						_nvidiaGpu.TryApplyAsusGpuTuning(_configState.AsusGpuClockCapMhz, _configState.AsusGpuCoreOffsetMhz, _configState.AsusGpuMemOffsetMhz, out _);
					}
					BroadcastStateSnapshot();
				}).ContinueWith(failed => LogDiag("[asus] startup settings: " + failed.Exception?.GetBaseException().Message),
					CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
				if (_configState.ForceLandscapeOnStartup)
				{
					MaxTool.App.BackgroundWork.Observe(Task.Run(async delegate
					{
						await Task.Delay(2500).ConfigureAwait(continueOnCapturedContext: false);
						if (_systemController.EnsureLandscapeIfPortrait(_configState.PreferredLandscapeRotation, _configState.RememberedLandscapeDmdo, out uint rot, out string msg))
						{
							if (msg != "当前已是横屏")
							{
								LogDiag("[display-landscape] startup " + msg);
								BroadcastStateSnapshot();
							}
						}
						else
						{
							LogDiag("[display-landscape] startup failed: " + msg);
						}
					}));
				}
				else
				{
					MaxTool.App.BackgroundWork.Observe(Task.Run(delegate
					{
						DisplayOrientationInfo oInfo = _systemController.GetPrimaryDisplayOrientationInfo();
						if (oInfo.IsNativePortrait && !oInfo.IsPortraitNow && (oInfo.CurrentRotation == 1u || oInfo.CurrentRotation == 3u) && _configState.RememberedLandscapeDmdo != oInfo.CurrentRotation)
						{
							_configState.RememberedLandscapeDmdo = oInfo.CurrentRotation;
							PersistSettingsNow();
						}
					}));
				}
				if (_configState.AudioHapticsEnabled)
				{
					_audioHaptics.Configure(enabled: true, _configState.AudioHapticsIntensity, _configState.AudioHapticsLowMinHz, _configState.AudioHapticsLowMaxHz, _configState.AudioHapticsHighMinHz, _configState.AudioHapticsHighMaxHz);
				}
				_cpuPlanService.GlobalCorePreference = _configState.HybridCoreMode;
				if (!string.Equals(_configState.HybridCoreMode, "auto", StringComparison.OrdinalIgnoreCase))
				{
					MaxTool.App.BackgroundWork.Observe(Task.Run(() => HybridCoreSchedulerService.ApplyLiveHeteroPolicy(_configState.HybridCoreMode)));
				}
				await Task.Delay(1800).ConfigureAwait(continueOnCapturedContext: false);
				MaxTool.App.BackgroundWork.Observe(RefreshComponentsCatalogSilentAsync());
				MaxTool.App.BackgroundWork.Observe(SyncBackButtonHardwareSilentAsync());
				MaxTool.App.BackgroundWork.Observe(CheckAppUpdateSilentOnStartupAsync());
				SyncRtssAppearance();
			}
			catch (Exception ex)
			{
				LogDiag("deferred features: " + ex.Message);
			}
		});
	}

	public void StartPowerAfterHostReady()
	{
		if (IsVerifyOrCaptureCliRun || Interlocked.Exchange(ref _deferredPowerOnce, 1) != 0)
		{
			return;
		}
		try
		{
			bool flag = File.Exists(_powerOptimizer.BackupFilePath);
			if (_powerOptimizer.ActiveSchemeGuid() == Guid.Empty || (flag && !_powerOptimizer.RecoverIfStaleBackupExists(_configState.CpuMaxFreqMhz)))
			{
				LogDiag("开机电源检查未通过，保留原设置和恢复记录");
				return;
			}
			if (!flag && _configState.CpuMaxFreqMhz > 0)
			{
				_powerOptimizer.SetCpuMaxFreqMhz(_configState.CpuMaxFreqMhz);
			}
			TryApplyCpuFrequencyOptimization();
			StartCpuFreqWatchdog();
		}
		catch (Exception ex)
		{
			LogDiag("deferred power startup: " + ex.Message);
		}
	}

	internal static string ResolveLocalBuildStampForDirectory(string? appDir, string? exePath)
	{
		try
		{
			if (!string.IsNullOrEmpty(appDir))
			{
				string stampFile = Path.Combine(appDir, "build-stamp.txt");
				if (File.Exists(stampFile))
				{
					string raw = File.ReadAllText(stampFile).Trim();
					if (System.Text.RegularExpressions.Regex.IsMatch(raw, @"^\d{4}-\d{4}$"))
					{
						return raw;
					}
				}
			}
			if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
			{
				DateTime dt = File.GetLastWriteTime(exePath).AddMinutes(10);
				return dt.ToString("MMdd-HHmm");
			}
		}
		catch
		{
		}
		return string.Empty;
	}

	private string GetLocalBuildStamp()
	{
		if (_cachedLocalBuildStamp != null)
		{
			return _cachedLocalBuildStamp;
		}
		string? exe = Environment.ProcessPath;
		string? dir = !string.IsNullOrEmpty(exe) ? Path.GetDirectoryName(exe) : AppContext.BaseDirectory;
		_cachedLocalBuildStamp = ResolveLocalBuildStampForDirectory(dir, exe);
		return _cachedLocalBuildStamp;
	}

	private async Task CheckAppUpdateSilentOnStartupAsync()
	{
		try
		{
			await Task.Delay(5000).ConfigureAwait(continueOnCapturedContext: false);
			WorkBuddyUpdateClient.CleanupOldUpdateInstallers();
			await RunSilentUpdateCheckOnceAsync().ConfigureAwait(continueOnCapturedContext: false);
			using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromHours(4));
			while (!Environment.HasShutdownStarted && await timer.WaitForNextTickAsync().ConfigureAwait(continueOnCapturedContext: false))
			{
				await RunSilentUpdateCheckOnceAsync().ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		catch (Exception ex)
		{
			LogDiag("startup/periodic update check skipped: " + ex.Message);
		}
	}

	private async Task RunSilentUpdateCheckOnceAsync()
	{
		try
		{
			AppUpdateInfo info = await WorkBuddyUpdateClient.CheckForUpdateAsync(CurrentAppVersion, GetLocalBuildStamp()).ConfigureAwait(continueOnCapturedContext: false);
			_latestUpdate = info;
			BroadcastStateSnapshot();
			if (info.HasUpdate)
			{
				BroadcastEvent("appUpdateAvailable", info);
			}
		}
		catch (Exception ex)
		{
			LogDiag("silent update check skipped: " + ex.Message);
			// 失效的检查不能沿用旧版“已是最新”的结论；保持实际版本显示，更新状态标未知。
			_latestUpdate = null;
			BroadcastStateSnapshot();
		}
	}

	private async Task SyncBackButtonHardwareSilentAsync()
	{
		try
		{
			GpdControllerConfig gpdControllerConfig = await Task.Run(() => _gpdController.ReadConfig()).ConfigureAwait(continueOnCapturedContext: false);
			if (gpdControllerConfig.Connected)
			{
				SyncInputHubWithGpdConfig(gpdControllerConfig);
			}
		}
		catch
		{
		}
	}

	private void SyncInputHubWithGpdConfig(GpdControllerConfig cfg)
	{
		List<ushort> list = CollectAssignedBackButtonFnCodes(cfg);
		_inputHubService.UpdateAssignedBackButtonFnCodes(list);
		(bool SuppressGhostF14, bool SuppressGhostF15) tuple = GpdV2PacketCodec.ComputeGhostPaddleSuppression(cfg);
		bool item = tuple.SuppressGhostF14;
		bool item2 = tuple.SuppressGhostF15;
		bool flag = _configState.EnableBackButtonHotkeys && list.Count == 0;
		_inputHubService.UpdateFirmwareGhostKeySuppression(item && !flag, item2 && !flag);
	}

	public static void LogDiag(string message)
	{
		LogWebView2Error(message);
	}

	public static void LogThrottledError(string key, Exception ex, int intervalMs = 60000)
	{
		long tickCount = Environment.TickCount64;
		long orAdd = _throttledErrTicks.GetOrAdd(key, 0L);
		if (orAdd == 0L || tickCount - orAdd >= intervalMs)
		{
			_throttledErrTicks[key] = tickCount;
			LogWebView2Error($"[err:{key}] {ex.GetType().Name}: {ex.Message}");
		}
	}

	private static void LogWebView2Error(string message)
	{
		try
		{
			_diagLogQueue.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " " + message);
			if (Interlocked.CompareExchange(ref _diagLogFlushing, 1, 0) != 0)
			{
				return;
			}
			Task.Run(delegate
			{
				try
				{
					string text = MaxToolPaths.ResolveAppDataRoot();
					Directory.CreateDirectory(text);
					string text2 = Path.Combine(text, "webview2-debug.log");
					if (Interlocked.Increment(ref _diagLogTrimChecked) % 200 == 1 && File.Exists(text2) && new FileInfo(text2).Length > 524288)
					{
						using FileStream fileStream = new FileStream(text2, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
						long num = Math.Max(0L, fileStream.Length - 131072);
						fileStream.Seek(num, SeekOrigin.Begin);
						byte[] array = new byte[fileStream.Length - num];
						int length = fileStream.Read(array, 0, array.Length);
						fileStream.Close();
						File.WriteAllBytes(text2, array.AsSpan(0, length).ToArray());
					}
					StringBuilder stringBuilder = new StringBuilder();
					string? result;
					while (_diagLogQueue.TryDequeue(out result))
					{
						stringBuilder.AppendLine(result);
					}
					if (stringBuilder.Length > 0)
					{
						File.AppendAllText(text2, stringBuilder.ToString());
					}
				}
				catch
				{
				}
				finally
				{
					Volatile.Write(ref _diagLogFlushing, 0);
					if (!_diagLogQueue.IsEmpty && Interlocked.CompareExchange(ref _diagLogFlushing, 1, 0) == 0)
					{
						Task.Run(delegate
						{
							try
							{
								string path = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "webview2-debug.log");
								StringBuilder stringBuilder2 = new StringBuilder();
								string? result2;
								while (_diagLogQueue.TryDequeue(out result2))
								{
									stringBuilder2.AppendLine(result2);
								}
								if (stringBuilder2.Length > 0)
								{
									File.AppendAllText(path, stringBuilder2.ToString());
								}
							}
							catch
							{
							}
							finally
							{
								Volatile.Write(ref _diagLogFlushing, 0);
							}
						});
					}
				}
			});
		}
		catch
		{
		}
	}

	private static Task<CoreWebView2Environment> CreateLowMemoryEnvironmentAsync(string userDataFolder)
	{
		string text = "--js-flags=--max-old-space-size=256 --disable-background-networking --disable-sync --disable-component-update --disable-domain-reliability --metrics-recording-only ";
		if (Environment.TickCount64 < 120000)
		{
			text += "--disable-gpu-shader-disk-cache ";
		}
		if (Win32Interop.IsCurrentProcessElevated())
		{
			text += "--no-sandbox --disable-gpu-sandbox ";
		}
		if (Environment.GetEnvironmentVariable("MAXTOOL_DEBUG_CDP") == "1")
		{
			text += "--remote-debugging-port=9222 ";
		}
		CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions
		{
			AdditionalBrowserArguments = text
		};
		return CoreWebView2Environment.CreateAsync(null, userDataFolder, options);
	}

	public async Task<double> GetPageDevicePixelRatioAsync(WebView2 webView)
	{
		try
		{
			CoreWebView2 coreWebView = webView.CoreWebView2;
			if (coreWebView == null)
			{
				return 0.0;
			}
			string text = await coreWebView.ExecuteScriptAsync("window.devicePixelRatio || 1");
			if (string.IsNullOrWhiteSpace(text))
			{
				return 0.0;
			}
			text = text.Trim().Trim('"');
			double result;
			return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result) ? result : 0.0;
		}
		catch (Exception ex)
		{
			LogWebView2Error("read devicePixelRatio failed: " + ex.Message);
			return 0.0;
		}
	}

	public void DetachWebView(WebView2 webView)
	{
		lock (_registeredViews)
		{
			_registeredViews.Remove(webView);
			_viewModes.Remove(webView);
		}
		if (webView == _preferenceOwner)
		{
			InvalidatePreferenceSession();
			_preferenceOwner = null;
		}
		_rendererRepairs.Remove(webView);
	}

	public async Task AttachWebViewAsync(WebView2 webView, string mode)
	{
		if (webView.CoreWebView2 == null)
		{
			await EnsureCoreWebView2Async(webView);
		}
		CoreWebView2? coreWebView = webView.CoreWebView2 ?? throw new InvalidOperationException("WebView2 initialization failed.");
		bool flag = TrackCoreAttachment(coreWebView);
		BindConsolePreference(webView, coreWebView, mode, flag);
		if (flag)
		{
			ConfigureBridgedCore(webView, coreWebView, mode);
		}
		else
		{
			RegisterViewIfMissing(webView, mode);
		}
		NavigateAppShell(coreWebView, mode);
	}

	private bool TrackCoreAttachment(CoreWebView2 core)
	{
		lock (_attachedCoreWebViews)
		{
			if (_attachedCoreWebViews.TryGetValue(core, out object? _))
			{
				return false;
			}
			_attachedCoreWebViews.Add(core, new object());
			return true;
		}
	}

	private void BindConsolePreference(WebView2 webView, CoreWebView2 core, string mode, bool firstAttachForCore)
	{
		WebView2 webView2 = webView;
		if (mode != "console")
		{
			return;
		}
		InvalidatePreferenceSession();
		_preferenceOwner = webView2;
		if (!firstAttachForCore)
		{
			return;
		}
		core.NavigationStarting += delegate
		{
			if (webView2 == _preferenceOwner)
			{
				InvalidatePreferenceSession();
			}
		};
	}

	private static void NavigateAppShell(CoreWebView2 core, string mode)
	{
		core.Navigate("https://app.maxtool.local/index.html?mode=" + mode);
	}

	internal async Task PreloadUiEnvironmentAsync()
	{
		try
		{
			string text = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "WebView2");
			Directory.CreateDirectory(text);
			await GetUiEnvironmentAsync(text);
		}
		catch (Exception ex)
		{
			LogWebView2Error("preload: " + ex.Message);
		}
	}

	private Task<CoreWebView2Environment> GetUiEnvironmentAsync(string folder)
	{
		Task<CoreWebView2Environment>? sharedEnvTask = _sharedEnvTask;
		if ((sharedEnvTask != null && (sharedEnvTask.IsFaulted || sharedEnvTask.IsCanceled)) ? true : false)
		{
			_sharedEnvTask = null;
		}
		return _sharedEnvTask ?? (_sharedEnvTask = CreateWithColdRetryAsync(folder));
	}

	private static async Task<CoreWebView2Environment> CreateWithColdRetryAsync(string folder)
	{
		try
		{
			return await CreateLowMemoryEnvironmentAsync(folder);
		}
		catch (COMException) when (Environment.TickCount64 < 180000)
		{
			await Task.Delay(350);
			return await CreateLowMemoryEnvironmentAsync(folder);
		}
	}

	private async Task EnsureCoreWebView2Async(WebView2 webView)
	{
		_ = 1;
		try
		{
			string text = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "WebView2");
			Directory.CreateDirectory(text);
			LogWebView2Error("start userDataFolder=" + text);
			CoreWebView2Environment coreWebView2Environment = await GetUiEnvironmentAsync(text);
			LogWebView2Error("env created browserVersion=" + coreWebView2Environment.BrowserVersionString);
			await webView.EnsureCoreWebView2Async(coreWebView2Environment);
			CoreWebView2 coreWebView = webView.CoreWebView2 ?? throw new InvalidOperationException("WebView2 内核初始化完成但实例为空");
			Volatile.Write(ref _liveBrowserProcessId, (int)coreWebView.BrowserProcessId);
			LogWebView2Error("ensure ok elevated=" + Win32Interop.IsCurrentProcessElevated() + " browserPid=" + coreWebView.BrowserProcessId);
			StartBrowserWatchdog();
		}
		catch (Exception ex)
		{
			Task<CoreWebView2Environment>? sharedEnvTask = _sharedEnvTask;
			if (sharedEnvTask != null && sharedEnvTask.IsFaulted)
			{
				_sharedEnvTask = null;
			}
			LogWebView2Error("FAILED " + ex.GetType().FullName + " | " + ex.Message + " | " + ex.StackTrace);
			throw;
		}
	}

	private void ConfigureBridgedCore(WebView2 webView, CoreWebView2 core, string mode)
	{
		WebView2 webView2 = webView;
		CoreWebView2 core2 = core;
		core2.ProcessFailed += delegate(object? _, CoreWebView2ProcessFailedEventArgs e)
		{
			HandleBrowserFailure(webView2, core2, e.ProcessFailedKind);
		};
		string text = Path.Combine(AppContext.BaseDirectory, "WebUI");
		core2.SetVirtualHostNameToFolderMapping("app.maxtool.local", text, CoreWebView2HostResourceAccessKind.Allow);
		EnableStampedIndexHtml(core2, text);
		MapStaticVirtualHosts(core2);
		ConfigureCoreSettings(core2, mode);
		RegisterViewIfMissing(webView2, mode);
		AttachWebMessageHandler(webView2, core2, mode);
	}

	private static void EnableStampedIndexHtml(CoreWebView2 core, string webUiDir)
	{
		string webUiDir2 = webUiDir;
		CoreWebView2 core2 = core;
		core2.AddWebResourceRequestedFilter("https://app.maxtool.local/index.html*", CoreWebView2WebResourceContext.Document);
		core2.WebResourceRequested += delegate(object? _, CoreWebView2WebResourceRequestedEventArgs args)
		{
			try
			{
				string path = Path.Combine(webUiDir2, "index.html");
				if (File.Exists(path))
				{
					string s = StampWebUiAssetVersions(File.ReadAllText(path, Encoding.UTF8), webUiDir2);
					MemoryStream content = new MemoryStream(Encoding.UTF8.GetBytes(s), writable: false);
					args.Response = core2.Environment.CreateWebResourceResponse(content, 200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
				}
			}
			catch
			{
			}
		};
	}

	private void MapStaticVirtualHosts(CoreWebView2 core)
	{
		string? text = SteamLibraryScanner.ResolveSteamLibraryCacheDir();
		if (!string.IsNullOrWhiteSpace(text) && Directory.Exists(text))
		{
			core.SetVirtualHostNameToFolderMapping("steamcache.maxtool.local", text, CoreWebView2HostResourceAccessKind.Allow);
		}
		string text2 = BackgroundWallpaperDir();
		Directory.CreateDirectory(text2);
		core.SetVirtualHostNameToFolderMapping("wallpaper.ansondtrl.local", text2, CoreWebView2HostResourceAccessKind.Allow);
		Directory.CreateDirectory(_artworkService.ArtworkDirectory);
		core.SetVirtualHostNameToFolderMapping("artwork.maxtool.local", _artworkService.ArtworkDirectory, CoreWebView2HostResourceAccessKind.Allow);
	}

	private static void ConfigureCoreSettings(CoreWebView2 core, string mode = "console")
	{
		core.Settings.AreDefaultContextMenusEnabled = false;
		try
		{
			core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
		}
		catch
		{
		}
		if (string.Equals(mode, "qam", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				core.Settings.IsZoomControlEnabled = false;
				core.Settings.IsPinchZoomEnabled = false;
			}
			catch
			{
			}
		}
		core.Settings.AreDevToolsEnabled = false;
		core.Settings.IsStatusBarEnabled = false;
	}

	private void RegisterViewIfMissing(WebView2 webView, string mode)
	{
		lock (_registeredViews)
		{
			if (!_registeredViews.Contains(webView))
			{
				_registeredViews.Add(webView);
			}
			_viewModes[webView] = (string.IsNullOrWhiteSpace(mode) ? "console" : mode);
		}
	}

	private void AttachWebMessageHandler(WebView2 webView, CoreWebView2 core, string mode)
	{
		WebView2 webView2 = webView;
		CoreWebView2 core2 = core;
		string mode2 = mode;
		core2.WebMessageReceived += async delegate(object? _, CoreWebView2WebMessageReceivedEventArgs args)
		{
			if (!IsTrustedWebMessageSource(args.Source))
			{
				LogWebView2Error("reject webMessage: untrusted source [" + (args.Source ?? "<null>") + "]");
			}
			else if (webView2.CoreWebView2 == core2)
			{
				await HandleWebMessageAsync(webView2, args.WebMessageAsJson, mode2);
			}
		};
	}

	private static string StampWebUiAssetVersions(string html, string webUiDir)
	{
		string webUiDir2 = webUiDir;
		return WebUiAssetAttrRegex.Replace(html, delegate(Match m)
		{
			string value = m.Groups["path"].Value;
			if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("//", StringComparison.Ordinal))
			{
				return m.Value;
			}
			string path = Path.Combine(webUiDir2, value.Replace('/', Path.DirectorySeparatorChar));
			if (File.Exists(path))
			{
				long ticks = File.GetLastWriteTimeUtc(path).Ticks;
				return $"{m.Groups["prefix"].Value}{value}?v={ticks}{m.Groups["suffix"].Value}";
			}
			return m.Value;
		});
	}

	private static bool IsTrustedWebMessageSource(string? source)
	{
		if (string.IsNullOrWhiteSpace(source))
		{
			return false;
		}
		if (!Uri.TryCreate(source, UriKind.Absolute, out Uri? result))
		{
			return false;
		}
		if (!string.Equals(result.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		return string.Equals(result.Host, "app.maxtool.local", StringComparison.OrdinalIgnoreCase);
	}

	private void StartBrowserWatchdog()
	{
		if (Interlocked.CompareExchange(ref _browserWatchdogRunning, 1, 0) != 0)
		{
			return;
		}
		Task.Run(async delegate
		{
			try
			{
				while (true)
				{
					await Task.Delay(8000, _watchdogCts.Token).ConfigureAwait(continueOnCapturedContext: false);
					if (Volatile.Read(ref _liveBrowserProcessId) != 0 && HasRegisteredBrowserViews() && !HasLiveBrowserProcess())
					{
						RecoverBrowserViews("browser-process-exited");
					}
				}
			}
			catch (OperationCanceledException)
			{
			}
			finally
			{
				Volatile.Write(ref _browserWatchdogRunning, 0);
			}
		});
	}

	private bool HasRegisteredBrowserViews()
	{
		lock (_registeredViews)
		{
			return _registeredViews.Count != 0;
		}
	}

	private bool HasLiveBrowserProcess()
	{
		int num = Volatile.Read(ref _liveBrowserProcessId);
		if (num <= 0)
		{
			return true;
		}
		try
		{
			using Process process = Process.GetProcessById(num);
			return !process.HasExited;
		}
		catch (ArgumentException)
		{
			return false;
		}
		catch
		{
			return true;
		}
	}

	private void HandleBrowserFailure(WebView2 view, CoreWebView2 core, CoreWebView2ProcessFailedKind kind)
	{
		LogWebView2Error("PROCESS FAILED kind=" + kind);
		lock (_registeredViews)
		{
			if (!_registeredViews.Contains(view))
			{
				return;
			}
		}
		bool flag;
		switch (kind)
		{
		case CoreWebView2ProcessFailedKind.BrowserProcessExited:
			RecoverBrowserViews("browser process ended");
			return;
		case CoreWebView2ProcessFailedKind.RenderProcessExited:
		case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
		case CoreWebView2ProcessFailedKind.FrameRenderProcessExited:
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			return;
		}
		long tickCount = Environment.TickCount64;
		if (_rendererRepairs.TryGetValue(view, out var value) && tickCount - value < 60000)
		{
			RaiseBrowserDeadUnrecoverable("界面暂未恢复，可重试。没有重启整个程序。");
			return;
		}
		_rendererRepairs[view] = tickCount;
		try
		{
			core.Reload();
		}
		catch (Exception ex)
		{
			LogWebView2Error("renderer reload failed: " + ex.GetType().Name);
			RecoverBrowserViews("renderer reload failed");
		}
	}

	private void RecoverBrowserViews(string reason)
	{
		string reason2 = reason;
		if (Interlocked.CompareExchange(ref _browserRecoveryStarted, 1, 0) != 0)
		{
			return;
		}
		Func<Task<bool>>? handler = this.RequestBrowserViewsRecoveryAsync;
		long tickCount = Environment.TickCount64;
		if (handler == null || tickCount - Interlocked.Read(ref _lastBrowserRepairTick) < 60000)
		{
			Volatile.Write(ref _liveBrowserProcessId, 0);
			Volatile.Write(ref _browserRecoveryStarted, 0);
			RaiseBrowserDeadUnrecoverable("界面暂未恢复，可以手动重试。没有重启整个程序。");
			return;
		}
		Interlocked.Exchange(ref _lastBrowserRepairTick, tickCount);
		_uiThread.InvokeAsync((Func<Task>)async delegate
		{
			try
			{
				_sharedEnvTask = null;
				Volatile.Write(ref _liveBrowserProcessId, 0);
				bool flag = await handler();
				LogWebView2Error("in-process interface repair: " + flag + "; " + reason2);
				if (!flag)
				{
					RaiseBrowserDeadUnrecoverable("界面没有自动恢复，可以手动重试。没有重启整个程序。");
				}
			}
			catch (Exception ex)
			{
				LogWebView2Error("in-process interface repair failed: " + ex.GetType().Name);
				RaiseBrowserDeadUnrecoverable("界面没有自动恢复，可以手动重试。");
			}
			finally
			{
				Volatile.Write(ref _browserRecoveryStarted, 0);
			}
		});
	}

	public bool MoveWebView2ProfileAside(string tag)
	{
		try
		{
			string text = MaxToolPaths.ResolveAppDataRoot();
			string text2 = Path.Combine(text, "WebView2");
			if (!Directory.Exists(text2))
			{
				return true;
			}
			string text3 = (string.IsNullOrWhiteSpace(tag) ? "manual" : tag) + "-" + DateTime.Now.ToString("HHmmss");
			string text4 = text2 + ".bad-" + text3;
			for (int i = 1; i <= 6; i++)
			{
				try
				{
					Directory.Move(text2, text4);
					LogWebView2Error("profile moved -> " + text4);
					PruneProfileBackups(text);
					return true;
				}
				catch (Exception ex)
				{
					LogWebView2Error("profile move attempt " + i + " failed: " + ex.GetType().Name + " " + ex.Message);
					if (i == 6)
					{
						return false;
					}
					Thread.Sleep(400);
				}
			}
		}
		catch (Exception ex2)
		{
			LogWebView2Error("profile move outer failed: " + ex2.GetType().Name + " " + ex2.Message);
		}
		return false;
	}

	private void PruneProfileBackups(string root)
	{
		try
		{
			List<string> list = Directory.GetDirectories(root, "WebView2.bad-*").Concat(Directory.GetDirectories(root, "WebView2.bak-*")).OrderByDescending(Directory.GetLastWriteTimeUtc)
				.Skip(2)
				.ToList();
			foreach (string item in list)
			{
				try
				{
					Directory.Delete(item, recursive: true);
				}
				catch
				{
				}
			}
			if (list.Count > 0)
			{
				LogWebView2Error("RECOVERY pruned " + list.Count + " old profile backups");
			}
		}
		catch (Exception ex)
		{
			LogWebView2Error("RECOVERY prune skipped: " + ex.Message);
		}
	}

	private static void RaiseBrowserDeadUnrecoverable(string detail)
	{
		try
		{
			WebUiBridge.BrowserDeadUnrecoverable?.Invoke(detail);
		}
		catch (Exception ex)
		{
			LogWebView2Error("BrowserDeadUnrecoverable handler failed: " + ex.GetType().Name + " " + ex.Message);
		}
	}

	internal static bool IsUnverifiedProcessEntry(GameEntry? game)
	{
		if (game == null || string.IsNullOrWhiteSpace(game.Id))
		{
			return true;
		}
		return game.Platform == GamePlatform.RunningProcess || game.Id.StartsWith("proc:", StringComparison.OrdinalIgnoreCase) || game.Id.StartsWith("running:", StringComparison.OrdinalIgnoreCase);
	}

	private bool IsConfirmedLibraryGame(GameEntry? game)
	{
		if (IsUnverifiedProcessEntry(game))
		{
			return false;
		}
		return _gameCacheView.Any((GameEntry g) => !IsUnverifiedProcessEntry(g) && string.Equals(g.Id, game!.Id, StringComparison.OrdinalIgnoreCase));
	}

	private GameEntry? FindConfirmedGameById(string? gameId)
	{
		if (string.IsNullOrWhiteSpace(gameId))
		{
			return null;
		}
		string trimmed = gameId.Trim();
		if (trimmed.StartsWith("proc:", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("running:", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		if (_activeRuntimeGame != null && IsConfirmedLibraryGame(_activeRuntimeGame) && string.Equals(_activeRuntimeGame.Id, trimmed, StringComparison.OrdinalIgnoreCase))
		{
			return _activeRuntimeGame;
		}
		return _gameCacheView.FirstOrDefault((GameEntry g) => !IsUnverifiedProcessEntry(g) && string.Equals(g.Id, trimmed, StringComparison.OrdinalIgnoreCase));
	}

	private GameEntry? ResolveInspectGame()
	{
		string? inspectId = _selectedInspectGameId;
		if (string.IsNullOrWhiteSpace(inspectId))
		{
			return DefaultInspectCandidate();
		}
		if (_activeRuntimeGame != null && IsConfirmedLibraryGame(_activeRuntimeGame) && IsInspectTarget(_activeRuntimeGame, inspectId))
		{
			return _activeRuntimeGame;
		}
		return _gameCacheView.FirstOrDefault((GameEntry game) => !IsUnverifiedProcessEntry(game) && IsInspectTarget(game, inspectId)) ?? DefaultInspectCandidate();
	}

	private GameEntry? DefaultInspectCandidate()
	{
		if (IsConfirmedLibraryGame(_activeRuntimeGame))
		{
			return _activeRuntimeGame;
		}
		return _gameCacheView.FirstOrDefault((GameEntry g) => !IsUnverifiedProcessEntry(g));
	}

	private static bool IsInspectTarget(GameEntry game, string inspectId)
	{
		return string.Equals(game.Id, inspectId, StringComparison.OrdinalIgnoreCase);
	}

	public void RefreshActiveGameForOverlay()
	{
		GameEntry? gameEntry = _runningTracker.Poll(_gameCacheView, allowBackgroundScan: true);
		if (gameEntry != null && gameEntry.IsCurrentlyRunning)
		{
			_selectedInspectGameId = gameEntry.Id;
		}
		bool num = !string.Equals(gameEntry?.Id, _activeRuntimeGame?.Id, StringComparison.OrdinalIgnoreCase) || gameEntry?.IsCurrentlyRunning != _activeRuntimeGame?.IsCurrentlyRunning;
		_activeRuntimeGame = gameEntry;
		_losslessFallback.Observe(gameEntry?.Id);
		GameEntry? gameEntry2 = ResolveInspectGame();
		if (gameEntry2 != null)
		{
			_gameLibrary.RefreshInjectionStatus(gameEntry2);
		}
		if (num)
		{
			BroadcastStateSnapshot();
		}
	}

	public void PollRunningAndAutoInjectTick(bool runAutoInjectPass, bool uiVisible = true, bool osdVisible = false)
	{
		DateTime utcNow = DateTime.UtcNow;
		TrackPollContinuity(utcNow);
		QueueEgpuReadiness();
		GameEntry? gameEntry = _runningTracker.Poll(_gameCacheView, uiVisible);
		GameActivitySnapshot activity = _runningTracker.Activity;
		long generation = activity.Generation;
		bool flag = RunningStateChanged(gameEntry) || generation != _observedGameActivityGeneration;
		_observedGameActivityGeneration = generation;
		TickSaveAutoBackup(activity);
		AdoptRunningGame(gameEntry, flag);
		Guid? session = PreparePerformanceRun(activity, utcNow, Environment.TickCount64);
		SystemControlState systemControlState = (_systemSnapshotLatest = EnrichSystemState(_systemController.GetState(includeHardwareRefresh: false, ResolveTargetRenderPid(), uiVisible, osdVisible, session.GetValueOrDefault() != Guid.Empty), uiVisible));
		ObservePerformanceRun(activity, systemControlState, session);
		{
			int memPct = (systemControlState.TotalRamGb > 0.0) ? Math.Clamp((int)Math.Round(systemControlState.UsedRamGb * 100.0 / systemControlState.TotalRamGb), 0, 100) : 0;
			int liveFps = (systemControlState.ScreenOutputFps > 0) ? systemControlState.ScreenOutputFps : systemControlState.CurrentFps;
			_recentSpikes.Observe(systemControlState.CpuUsagePercent, systemControlState.GpuUsagePercent, systemControlState.CpuTempC, systemControlState.GpuTempC, memPct, liveFps, systemControlState.SystemDrawWatts, _activeRuntimeGame != null);
		}
		TickDeviceSleepEvidence(systemControlState, utcNow);
		TickSmartFpsAutoTdp(systemControlState, utcNow);
		TickIgpuClockControl(systemControlState, utcNow);
		QueueSteadyEcoExitRestore(gameEntry, utcNow);
		TickFanHeartbeat(systemControlState);
		ApplyDynamicPowerAutomation(systemControlState, gameEntry);
		if (!IsVerifyOrCaptureCliRun)
		{
			ReconcileHardwareTdpLock(systemControlState, gameEntry, utcNow);
		}
		if (flag && uiVisible)
		{
			BroadcastStateSnapshot();
		}
		TickDockMaintenance(gameEntry != null && gameEntry.IsCurrentlyRunning && !IsUnverifiedProcessEntry(gameEntry));
		TickGovernanceScan();
		if (runAutoInjectPass && _configState.BackgroundAutoInjectEnabled)
		{
			MaxTool.App.BackgroundWork.Observe(RunBackgroundAutoInjectAsync());
		}
	}

	private void TrackPollContinuity(DateTime nowUtc)
	{
		if (!IsVerifyOrCaptureCliRun)
		{
			SleepInterruptClock? sleepInterruptClock = WindowsSleepObservations.ReadInterruptClock();
			if (_lastPollTickUtc != DateTime.MinValue && SleepQualityEvidence.ProvesSleepGap(_lastPollInterruptClock, sleepInterruptClock, TdpLockPolicy.DefaultSleepGapThreshold))
			{
				NotifySystemPowerResume("InterruptClockGap", _lastPollTickUtc);
			}
			_lastPollInterruptClock = sleepInterruptClock;
			_lastPollTickUtc = nowUtc;
		}
	}

	private bool RunningStateChanged(GameEntry? updatedRunning)
	{
		if (object.Equals(updatedRunning?.Id, _activeRuntimeGame?.Id) && updatedRunning?.IsCurrentlyRunning == _activeRuntimeGame?.IsCurrentlyRunning)
		{
			return updatedRunning?.Injection.IsInjected != _activeRuntimeGame?.Injection.IsInjected;
		}
		return true;
	}

	private readonly SaveRunEdgeTracker _saveRunEdges = new();

	private void TickSaveAutoBackup(GameActivitySnapshot activity)
	{
		try
		{
			bool verified = activity.State == GameActivityState.Verified;
			var edges = _saveRunEdges.Observe(verified ? activity.GameId : null, activity.ProcessId, activity.StartTimeUtcTicks, RunningGameTracker.ConfirmedInstanceEnded);
			if (edges.Any(edge => !edge.Running) && !verified)
				_uiThread.InvokeAsync(delegate { this.GameEndedForQam?.Invoke(); });
			_saveAuto.QueueTick(edges, DateTimeOffset.Now);
		}
		catch (Exception ex) { LogDiag("save-auto scheduling failed: " + ex.Message); }
	}

	private void AdoptRunningGame(GameEntry? updatedRunning, bool changed)
	{
		if (updatedRunning != null && updatedRunning.IsCurrentlyRunning && !string.Equals(updatedRunning.Id, _activeRuntimeGame?.Id, StringComparison.OrdinalIgnoreCase))
		{
			_selectedInspectGameId = updatedRunning.Id;
		}
		_activeRuntimeGame = updatedRunning;
		_losslessFallback.Observe(updatedRunning?.Id);
		SyncCpuScheduling(updatedRunning, changed);
	}

	private void TickFanHeartbeat(SystemControlState sys)
	{
		if (sys.HardwareService.ServiceRunning && sys.HardwareService.EcReady)
		{
			int cpuTemp = CleanTemp(sys.CpuTempC);
			int gpuTemp = CleanTemp(sys.GpuTempC);
			bool useAsusInternalDgpu = _asusControl.IsAsusDeviceOrProbed() && sys.DgpuIsInternal && sys.DgpuTempValid && sys.DgpuTempC > 0;
			int peakTemp = ResolveFanControlTemp(cpuTemp, gpuTemp, useAsusInternalDgpu, sys.DgpuTempC);
			bool flag;
			switch (_configState.FanMode)
			{
			case "curve":
			case "silent":
			case "balanced":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag)
			{
				TickFanCurvePush(sys, peakTemp);
			}
			else if (_configState.FanMode == "manual")
			{
				TickManualFanPush(sys, peakTemp);
			}
		}
	}

	internal static int ResolveFanControlTemp(int cpuTemp, int gpuTemp, bool useInternalDgpuPeak = false, int internalDgpuTemp = 0)
	{
		if (useInternalDgpuPeak && internalDgpuTemp > 0)
		{
			return Math.Max(cpuTemp, internalDgpuTemp);
		}
		if (cpuTemp <= 0)
		{
			return gpuTemp;
		}
		if (gpuTemp < 90)
		{
			return cpuTemp;
		}
		return Math.Max(cpuTemp, gpuTemp - 5);
	}

	private void TickFanCurvePush(SystemControlState sys, int peakTemp)
	{
		lock (_saveGate)
		{
			if (!(_configState.FanMode != "curve") && Volatile.Read(ref _fanResumeHeld) == 0)
			{
				bool num = !string.Equals(sys.HardwareService.FanMode, "curve", StringComparison.OrdinalIgnoreCase);
				bool flag = DateTime.UtcNow - _lastFanCurvePushUtc >= TimeSpan.FromSeconds(3.5);
				bool flag2 = peakTemp > 0 && Math.Abs(peakTemp - _lastFanCurveTempC) >= 2;
				if (num || flag || flag2)
				{
					int num2 = ((peakTemp > 0) ? peakTemp : 0);
					FanCurveProfile fanCurveProfile = FanCurveEvaluator.ResolveActiveCurve(_configState.FanCurves, _configState.ActiveFanCurveId);
					_systemController.HardwareClient.SetFan("curve", _configState.ManualFanPercent, num2, fanCurveProfile.Points, _configState.FanRiseDelaySeconds, _configState.ExternalFanControl, _configState.ExternalFanMode, _configState.ExternalFanPercent, null, fanHeartbeat: true);
					_lastFanCurvePushUtc = DateTime.UtcNow;
					_lastFanCurveTempC = num2;
				}
			}
		}
	}

	private void TickManualFanPush(SystemControlState sys, int peakTemp)
	{
		lock (_saveGate)
		{
			if (!(_configState.FanMode != "manual") && Volatile.Read(ref _fanResumeHeld) == 0)
			{
				bool num = !string.Equals(sys.HardwareService.FanMode, "manual", StringComparison.OrdinalIgnoreCase) || sys.HardwareService.ManualFanPercent != _configState.ManualFanPercent;
				bool flag = DateTime.UtcNow - _lastFanCurvePushUtc >= TimeSpan.FromSeconds(5.0);
				if (num || flag)
				{
					int num2 = ((peakTemp > 0) ? peakTemp : 0);
					_systemController.HardwareClient.SetFan("manual", _configState.ManualFanPercent, num2, null, _configState.FanRiseDelaySeconds, _configState.ExternalFanControl, _configState.ExternalFanMode, _configState.ExternalFanPercent, null, fanHeartbeat: true);
					_lastFanCurvePushUtc = DateTime.UtcNow;
					_lastFanCurveTempC = num2;
				}
			}
		}
	}

	internal bool BlockDriverPause()
	{
		if (Volatile.Read(ref _egpuSuspended) != 0 || IsVerifyOrCaptureCliRun || _watchdogCts.IsCancellationRequested ||
			!ReadAutoDriverPreference().Enabled || DriverGameActive() || PendingEgpuDeviceNotice != 0)
		{
			return true;
		}
		// Only a confirmed, stable absence authorizes pausing our NVIDIA services.
		// Unknown/driver recovery must never be mistaken for a disconnected dock.
		long revision = NvidiaDriverControl.Revision;
		if (NvidiaDriverControl.ObserveStablePresence() != "absent") return true;
		var observation = _nvidiaGpu.ObserveComputeWorkload(null, forceFresh: true);
		return observation.State != NvidiaComputeWorkloadState.Absent || observation.DeviceRevision != revision ||
			revision != NvidiaDriverControl.Revision || NvidiaDriverControl.Settling || PendingEgpuDeviceNotice != 0 ||
			Volatile.Read(ref _egpuSuspended) != 0 || _watchdogCts.IsCancellationRequested ||
			!ReadAutoDriverPreference().Enabled || DriverGameActive();
	}

	internal bool DriverComputeWorkloadActive(out string reason, bool forceFresh = false)
	{
		return !DriverTargetIdle(_configState.EgpuIntentAdapterIdentity, NvidiaDriverControl.Revision, forceFresh, out reason);
	}

	private bool DriverTargetIdle(string? preferredAdapterIdentity, long revision, bool forceFresh, out string reason)
	{
		if (IsVerifyOrCaptureCliRun || _watchdogCts.IsCancellationRequested ||
			Volatile.Read(ref _egpuSuspended) != 0 || PendingEgpuDeviceNotice != 0 || NvidiaDriverControl.Settling || revision != NvidiaDriverControl.Revision)
		{
			reason = "state-unconfirmed";
			return false;
		}
		var observation = _nvidiaGpu.ObserveComputeWorkload(preferredAdapterIdentity, forceFresh);
		reason = observation.Reason;
		return observation.State == NvidiaComputeWorkloadState.Idle && observation.DeviceRevision == revision &&
			revision == NvidiaDriverControl.Revision && !NvidiaDriverControl.Settling && PendingEgpuDeviceNotice == 0 &&
			Volatile.Read(ref _egpuSuspended) == 0 && !_watchdogCts.IsCancellationRequested;
	}

	internal bool DriverWorkloadActive(out string reason, bool forceFresh = false)
	{
		if (DriverGameActive())
		{
			reason = "game";
			return true;
		}
		return DriverComputeWorkloadActive(out reason, forceFresh);
	}

	internal bool DriverGameActive()
	{
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		if ((activeRuntimeGame == null || !activeRuntimeGame.IsCurrentlyRunning || IsUnverifiedProcessEntry(activeRuntimeGame))
			&& !Win32Interop.IsForegroundFullscreenGameActive(out var _))
		{
			return _gameCacheView.Any((GameEntry game) => game.IsCurrentlyRunning && !IsUnverifiedProcessEntry(game));
		}
		return true;
	}

	private void TickGovernanceScan()
	{
		try
		{
			int valueOrDefault = (_activeRuntimeGame?.RunningPid).GetValueOrDefault();
			if (Interlocked.Exchange(ref _governanceGamePid, valueOrDefault) != valueOrDefault)
			{
				_governanceCoordinator.OnGameChanged();
			}
			if (_governanceCoordinator.ShouldStartScan())
			{
				_governanceCoordinator.StartScan(BuildGovernanceScanRequest());
			}
		}
		catch (Exception ex)
		{
			LogDiag("governance tick failed: " + ex.Message);
		}
	}

	private static bool IsMemoryCleanGameCandidate(GameEntry? game)
	{
		if (game == null || !game.IsCurrentlyRunning || IsUnverifiedProcessEntry(game))
		{
			return false;
		}
		string? exePath = string.IsNullOrWhiteSpace(game.MainExecutablePath) ? game.LaunchExecutablePath : game.MainExecutablePath;
		string exeStem = string.IsNullOrWhiteSpace(exePath) ? string.Empty : Path.GetFileNameWithoutExtension(exePath);
		if (!string.IsNullOrWhiteSpace(exeStem) && MemoryCleanerService.IsExcludedNonGameProcess(exeStem))
		{
			return false;
		}
		if (!string.IsNullOrWhiteSpace(game.Title) &&
			(game.Title.Contains("Wallpaper Engine", StringComparison.OrdinalIgnoreCase) ||
			 game.Title.Contains("Lossless Scaling", StringComparison.OrdinalIgnoreCase)))
		{
			return false;
		}
		return true;
	}

	private static string FormatProtectedGameName(GameEntry game)
	{
		if (!string.IsNullOrWhiteSpace(game.Title))
		{
			return game.Title.Trim();
		}
		string? exePath = string.IsNullOrWhiteSpace(game.MainExecutablePath) ? game.LaunchExecutablePath : game.MainExecutablePath;
		return string.IsNullOrWhiteSpace(exePath) ? game.Id : Path.GetFileNameWithoutExtension(exePath);
	}

	private string? DetectMemoryCleanProtectedGame()
	{
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		if (IsMemoryCleanGameCandidate(activeRuntimeGame))
		{
			return FormatProtectedGameName(activeRuntimeGame!);
		}
		GameEntry? runningVerified = _gameCacheView.FirstOrDefault((GameEntry game) => game.RunningPid > 0 && IsMemoryCleanGameCandidate(game));
		if (runningVerified != null)
		{
			return FormatProtectedGameName(runningVerified);
		}
		if (MemoryCleanerService.IsForegroundFullscreenGame(out string? fgProc) && !string.IsNullOrWhiteSpace(fgProc))
		{
			return fgProc;
		}
		return null;
	}

	private bool IsMemoryCleanGamePresent()
	{
		return !string.IsNullOrEmpty(DetectMemoryCleanProtectedGame());
	}

	private async Task ScheduleBootCleanAsync()
	{
		try
		{
			int delay = BootMemoryClean.DelayMs(Environment.TickCount64);
			if (delay >= 0)
			{
				CancellationToken token = _watchdogCts.Token;
				string? root = Path.GetDirectoryName(Path.GetFullPath(_settingsStore.SettingsFilePath));
				await _memoryCleanTask.RequestStartupOnceAsync(enabledOnStart: true, () => BootMemoryClean.DelayMs(Environment.TickCount64) == 0 && root != null && BootMemoryClean.Claim(root, BootMemoryClean.CurrentBoot()) && _configState.MemoryCleanOnStartup && Volatile.Read(ref _egpuSuspended) == 0 && !IsMemoryCleanGamePresent(), (CancellationToken ct) => Task.Delay(delay, ct), token).ConfigureAwait(continueOnCapturedContext: false);
			}
		}
		catch (Exception ex)
		{
			LogDiag("boot memory clean skipped: " + ex.GetType().Name);
		}
	}

	private int ResolveTargetRenderPid()
	{
		ForegroundProcessSnapshot? foregroundProcessSnapshot = Win32Interop.GetForegroundProcessSnapshot();
		if (foregroundProcessSnapshot == null)
		{
			GameEntry? activeRuntimeGame = _activeRuntimeGame;
			if (activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning)
			{
				int? runningPid = activeRuntimeGame.RunningPid;
				if (runningPid.HasValue)
				{
					int valueOrDefault = runningPid.GetValueOrDefault();
					if (valueOrDefault > 4 && valueOrDefault != Environment.ProcessId)
					{
						return valueOrDefault;
					}
				}
			}
			return -1;
		}
		if (foregroundProcessSnapshot.ProcessId == Environment.ProcessId || Win32Interop.IsShellOrDesktopWindow(foregroundProcessSnapshot.WindowHandle) || Win32Interop.NativeIsIconic(foregroundProcessSnapshot.WindowHandle))
		{
			return -1;
		}
		return EtwPresentFpsTracker.Target(foregroundProcessSnapshot.ProcessId, foregroundProcessSnapshot.ProcessName);
	}

	public SystemControlState PushSystemTelemetryTick()
	{
		SystemControlState systemControlState = (_systemSnapshotLatest = EnrichSystemState(_systemController.GetState(includeHardwareRefresh: false, ResolveTargetRenderPid())));
		ChargingNoticeEdge chargingNotice = _chargingNotice;
		bool hasBattery = systemControlState.BatteryPresenceKnown && systemControlState.HasBattery;
		int batteryPercent = systemControlState.BatteryPercent;
		bool flag = chargingNotice.Observe(hasBattery, batteryPercent >= 0 && batteryPercent <= 100, systemControlState.IsAcOnline, systemControlState.IsCharging);
		if (_configState.NoticeBatteryLowEnabled && flag)
		{
			this.BatteryLowNoticeRequested?.Invoke(systemControlState.BatteryPercent, arg2: true);
		}
		if (_configState.NoticeBatteryLowEnabled && systemControlState.BatteryPresenceKnown && systemControlState.HasBattery && systemControlState.BatteryPercent >= 0 && systemControlState.BatteryPercent <= Math.Clamp(_configState.NoticeBatteryLowPercent, 5, 60) && !systemControlState.IsAcOnline)
		{
			this.BatteryLowNoticeRequested?.Invoke(systemControlState.BatteryPercent, arg2: false);
		}
		BroadcastEvent("systemTelemetry", systemControlState);
		FeedEgpuSearchTemperature();
		return systemControlState;
	}

	public void NotifyConsolePresentation(bool visible)
	{
		bool num = visible && !_consolePresented;
		_consolePresented = visible;
		UpdateViewMemoryTarget("console", visible);
		if (num)
		{
			QueueFreshState();
		}
	}

	public void NotifyQamPresentation(bool visible)
	{
		_qamPresented = visible;
		UpdateViewMemoryTarget("qam", visible);
		BroadcastEventToMode("qamPresentation", new { visible }, "qam");
		if (visible)
		{
			QueueFreshState();
		}
	}

	private void UpdateViewMemoryTarget(string targetMode, bool visible)
	{
		string targetMode2 = targetMode;
		bool isQam = string.Equals(targetMode2, "qam", StringComparison.OrdinalIgnoreCase);
		int token = isQam ? Interlocked.Increment(ref _qamSuspendToken) : Interlocked.Increment(ref _consoleSuspendToken);
		CoreWebView2MemoryUsageTargetLevel level = ((!visible) ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal);
		List<WebView2> views;
		lock (_registeredViews)
		{
			views = _registeredViews.Where((WebView2 v) => string.Equals(_viewModes.TryGetValue(v, out string? value) ? value : "console", targetMode2, StringComparison.OrdinalIgnoreCase)).ToList();
		}
		if (views.Count == 0)
		{
			return;
		}
		_uiThread.InvokeAsync(delegate
		{
			foreach (WebView2 item in views)
			{
				try
				{
					CoreWebView2 coreWebView = item.CoreWebView2;
					if (coreWebView == null)
					{
						continue;
					}
					if (visible && coreWebView.IsSuspended)
					{
						coreWebView.Resume();
					}
					if (coreWebView.MemoryUsageTargetLevel != level)
					{
						coreWebView.MemoryUsageTargetLevel = level;
					}
				}
				catch
				{
				}
			}
		});
		if (!visible && !SuppressHardwareCleanupOnDispose && !isQam)
		{
			string memMode = NormalizeUiMemoryMode(_configState.UiMemoryMode);
			if (memMode == "balanced" || memMode == "ultra")
			{
				_ = ScheduleViewSuspendAsync(targetMode2, isQam, token);
			}
		}
	}

	private async Task ScheduleViewSuspendAsync(string targetMode, bool isQam, int token)
	{
		if (isQam)
		{
			return;
		}
		try
		{
			await Task.Delay(4000).ConfigureAwait(false);
			int currentToken = Volatile.Read(ref (isQam ? ref _qamSuspendToken : ref _consoleSuspendToken));
			if (currentToken != token)
			{
				return;
			}
			bool stillHidden = isQam ? !_qamPresented : !_consolePresented;
			if (!stillHidden || NormalizeUiMemoryMode(_configState.UiMemoryMode) == "fast")
			{
				return;
			}
			List<WebView2> views;
			lock (_registeredViews)
			{
				views = _registeredViews.Where((WebView2 v) => string.Equals(_viewModes.TryGetValue(v, out string? value) ? value : "console", targetMode, StringComparison.OrdinalIgnoreCase)).ToList();
			}
			if (views.Count == 0)
			{
				return;
			}
			await _uiThread.InvokeAsync(async delegate
			{
				foreach (WebView2 item in views)
				{
					try
					{
						CoreWebView2 core = item.CoreWebView2;
						int latestTok = Volatile.Read(ref (isQam ? ref _qamSuspendToken : ref _consoleSuspendToken));
						bool shouldStayHidden = latestTok == token
							&& !(isQam ? _qamPresented : _consolePresented)
							&& NormalizeUiMemoryMode(_configState.UiMemoryMode) != "fast";
						if (core != null && !core.IsSuspended && shouldStayHidden)
						{
							await core.TrySuspendAsync();
							int postTok = Volatile.Read(ref (isQam ? ref _qamSuspendToken : ref _consoleSuspendToken));
							bool becameVisible = postTok != token
								|| (isQam ? _qamPresented : _consolePresented)
								|| NormalizeUiMemoryMode(_configState.UiMemoryMode) == "fast";
							if (becameVisible && core.IsSuspended)
							{
								core.Resume();
								if (core.MemoryUsageTargetLevel != CoreWebView2MemoryUsageTargetLevel.Normal)
								{
									core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
								}
							}
						}
					}
					catch
					{
					}
				}
			}).Task.Unwrap().ConfigureAwait(false);
		}
		catch
		{
		}
	}

	public void BroadcastLatestTelemetry()
	{
		SystemControlState? systemSnapshotLatest = _systemSnapshotLatest;
		if (systemSnapshotLatest != null)
		{
			BroadcastEvent("systemTelemetry", systemSnapshotLatest);
		}
	}

	public void LaunchConfiguredApp()
	{
		string text = _configState.LaunchAppPath ?? string.Empty;
		InputHubService.DiagLog($"launch-app: path='{text}' exists={File.Exists(text)}");
		if (string.IsNullOrWhiteSpace(text) || !File.Exists(text))
		{
			RaiseNotice("未设置要启动的程序");
			return;
		}
		try
		{
			Process.Start(new ProcessStartInfo
			{
				FileName = text,
				UseShellExecute = true,
				WorkingDirectory = (Path.GetDirectoryName(text) ?? string.Empty)
			});
			RaiseNotice("已启动 " + Path.GetFileName(text));
		}
		catch (Exception ex)
		{
			RaiseNotice("启动失败：" + ex.Message);
		}
	}

	public object BeginHotkeyLearn()
	{
		_inputHubService.UnregisterGlobalHotkeys();
		return new
		{
			ok = true,
			learning = true
		};
	}

	public object CancelHotkeyLearn()
	{
		_inputHubService.RegisterGlobalHotkeys();
		return new
		{
			ok = true,
			learning = false
		};
	}

	public object SetHotkeyBinding(JsonElement payload)
	{
		JsonElement value;
		string slot = (payload.TryGetProperty("slot", out value) ? value.GetString() : "") ?? "";
		JsonElement value2;
		uint modifiers = ((payload.TryGetProperty("modifiers", out value2) && value2.ValueKind == JsonValueKind.Number) ? ((uint)value2.GetInt32()) : 0u);
		JsonElement value3;
		uint virtualKey = ((payload.TryGetProperty("virtualKey", out value3) && value3.ValueKind == JsonValueKind.Number) ? ((uint)value3.GetInt32()) : 0u);
		JsonElement value4;
		string displayText = (payload.TryGetProperty("displayText", out value4) ? value4.GetString() : "") ?? string.Empty;
		bool enabled = true;
		JsonElement value5;
		bool flag = payload.TryGetProperty("enabled", out value5);
		if (flag)
		{
			flag = (int)(value5.ValueKind - 5) <= 1;
		}
		if (flag)
		{
			enabled = value5.GetBoolean();
		}
		HotkeyBinding hotkeyBinding = new HotkeyBinding
		{
			Modifiers = modifiers,
			VirtualKey = virtualKey,
			DisplayText = displayText,
			Enabled = enabled
		};
		bool flag2 = true;
		if (slot.StartsWith("custom:", StringComparison.Ordinal))
		{
			if (!int.TryParse(slot.AsSpan(7), out var result) || result < 0 || result >= 10)
			{
				return new
				{
					ok = false,
					message = "无效的自定义槽位：" + slot
				};
			}
			lock (_saveGate)
			{
				EnsureCustomHotkeySlot(result);
				_configState.CustomHotkeys[result].Hotkey = hotkeyBinding;
			}
		}
		else
		{
			switch (slot)
			{
			case "qam":
				_configState.QamHotkey = hotkeyBinding;
				break;
			case "insert":
				_configState.InsertHotkey = hotkeyBinding;
				break;
			case "console":
				_configState.ConsoleHotkey = hotkeyBinding;
				break;
			case "osd":
				_configState.OsdHotkey = hotkeyBinding;
				break;
			case "monitor":
				_configState.MonitorHotkey = hotkeyBinding;
				break;
			case "tdpUp":
				_configState.TdpUpHotkey = hotkeyBinding;
				break;
			case "tdpDown":
				_configState.TdpDownHotkey = hotkeyBinding;
				break;
			case "rsr":
				_configState.RsrHotkey = hotkeyBinding;
				break;
			case "screenshot":
				_configState.ScreenshotHotkey = hotkeyBinding;
				break;
			case "touchIme":
				_configState.TouchImeHotkey = hotkeyBinding;
				break;
			case "gamepadIme":
				_configState.GamepadImeHotkey = hotkeyBinding;
				break;
			case "taskMgr":
				_configState.TaskMgrHotkey = hotkeyBinding;
				break;
			case "wheel":
				_configState.WheelHotkey = hotkeyBinding;
				break;
			case "launchApp":
				_configState.LaunchAppHotkey = hotkeyBinding;
				break;
			default:
				flag2 = false;
				break;
			}
		}
		if (!flag2)
		{
			return new
			{
				ok = false,
				message = "未知热键槽位：" + slot
			};
		}
		PersistSettingsNow();
		HotkeyRegistrationResult? hotkeyRegistrationResult = _uiThread.Invoke(delegate
		{
			_inputHubService.UpdateSettings(_configState);
			_inputHubService.RegisterGlobalHotkeys();
			string action = (slot.StartsWith("custom:", StringComparison.Ordinal) ? slot.Replace(":", "") : slot);
			return _inputHubService.HotkeyRegistrationResults.LastOrDefault((HotkeyRegistrationResult r) => r.Action == action);
		});
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			saved = true,
			slot = slot,
			displayText = displayText,
			registered = (hotkeyRegistrationResult?.Ok ?? false),
			effective = (hotkeyRegistrationResult?.Effective ?? ""),
			fallback = (hotkeyRegistrationResult?.IsFallback ?? false),
			reason = (hotkeyRegistrationResult?.SkipReason ?? "unavailable")
		};
	}

	private static string OsdCycleSourceName(OsdCycleSource src)
	{
		return src switch
		{
			OsdCycleSource.GamepadCombo => "gamepad", 
			OsdCycleSource.BackButton => "backbutton", 
			_ => "keyboard", 
		};
	}

	public void CycleOverlayHud(OsdCycleSource src = OsdCycleSource.Hotkey)
	{
		if (IsModuleDisabled("overlay"))
		{
			BroadcastEvent("toast", new
			{
				kind = "warn",
				message = "监控悬浮窗已在「系统设置 → 模块管理」中停用"
			});
			return;
		}
		long tickCount = Environment.TickCount64;
		if (tickCount - _lastOverlayCycleMs >= 350)
		{
			_lastOverlayCycleMs = tickCount;
			int overlayLevel = _configState.OverlayLevel;
			_configState.OverlayLevel = (_configState.OverlayLevel + 1) % 6;
			if (_configState.OverlayLevel > 0)
			{
				_monitorToggleRestoreLevel = _configState.OverlayLevel;
			}
			OsdEventLog.Write($"osd level {overlayLevel}->{_configState.OverlayLevel} src={OsdCycleSourceName(src)}");
			PersistSettingsNow();
			this.OverlayHudUpdated?.Invoke();
			BroadcastStateSnapshot();
			BroadcastEvent("toast", new
			{
				kind = "info",
				message = ((_configState.OverlayLevel == 0) ? "已关闭游戏内性能悬浮窗 (OSD)" : $"性能悬浮窗已切换至 Lv.{_configState.OverlayLevel}")
			});
		}
	}

	public void ToggleMonitorOverlay()
	{
		if (IsModuleDisabled("overlay"))
		{
			if (_configState.OverlayLevel > 0)
			{
				_configState.OverlayLevel = 0;
				PersistSettingsNow();
				this.OverlayHudUpdated?.Invoke();
				BroadcastStateSnapshot();
			}
			BroadcastEvent("toast", new
			{
				kind = "warn",
				message = "监控悬浮窗已在「系统设置 → 模块管理」中停用"
			});
			return;
		}
		long tickCount = Environment.TickCount64;
		if (tickCount - _lastOverlayCycleMs >= 350)
		{
			_lastOverlayCycleMs = tickCount;
			int overlayLevel = _configState.OverlayLevel;
			if (overlayLevel > 0)
			{
				_monitorToggleRestoreLevel = overlayLevel;
				_configState.OverlayLevel = 0;
			}
			else
			{
				_configState.OverlayLevel = Math.Clamp((_monitorToggleRestoreLevel <= 0) ? 1 : _monitorToggleRestoreLevel, 1, 5);
			}
			OsdEventLog.Write($"osd level {overlayLevel}->{_configState.OverlayLevel} src=monitorhotkey");
			PersistSettingsNow();
			this.OverlayHudUpdated?.Invoke();
			BroadcastStateSnapshot();
			BroadcastEvent("toast", new
			{
				kind = "info",
				message = ((_configState.OverlayLevel == 0) ? "监控悬浮窗已关闭" : "监控悬浮窗已开启")
			});
		}
	}

	public void ToggleGamepadMouseMode()
	{
		_configState.GamepadMouseModeEnabled = !_configState.GamepadMouseModeEnabled;
		PersistSettingsNow();
		_inputHubService.GamepadMouseModeEnabled = _configState.GamepadMouseModeEnabled;
		BroadcastStateSnapshot();
		BroadcastEvent("toast", new
		{
			kind = "info",
			message = (_configState.GamepadMouseModeEnabled ? "已开启手柄桌面鼠标模式（左摇杆移动 · A左键 · B右键 · 右摇杆滚轮）" : "已关闭手柄桌面鼠标模式")
		});
	}

	private void ApplyDynamicPowerAutomation(SystemControlState sys, GameEntry? running)
	{
		ObservePowerSource(sys);
		TryApplyProfileTransition(running);
		if (HardwareControlActive) HandlePowerLinkage(sys);
		ReapplyCoreParkingForCurrentPowerSource();
	}

	private bool TrySetTdp(TdpPowerTarget target, PowerWriteScope expectedScope)
	{
		PowerWriteTicket? powerWriteTicket = CaptureBackgroundPower(target, expectedScope);
		return powerWriteTicket.HasValue && SendBackgroundPower(powerWriteTicket.Value).Verified;
	}

	private static bool? ReadReliableAc()
	{
		bool? onBattery = WindowsSleepPolicyService.IsOnBattery();
		return onBattery.HasValue ? !onBattery.Value : null;
	}

	private static bool? ConfirmedSampleAc(SystemControlState? sys)
	{
		bool? raw = ReadReliableAc();
		if (!raw.HasValue || (sys != null && (!sys.BatteryAcLineKnown || sys.IsAcOnline != raw.Value))) return null;
		return raw;
	}

	private void ObservePowerSource(SystemControlState sys)
	{
		bool? onAc = ConfirmedSampleAc(sys);
		long now = Environment.TickCount64;
		lock (_acObservationGate)
		{
			if (!onAc.HasValue || Volatile.Read(ref _powerSuspended) != 0)
			{
				_acObservationStable = false;
				_pendingAcOnline = null;
				_pendingAcConfirmCount = 0;
				return;
			}
			if (_acObservationStable && _lastObservedAcOnline == onAc) return;
			_acObservationStable = false;
			if (_pendingAcOnline != onAc)
			{
				_pendingAcOnline = onAc;
				_pendingAcConfirmCount = 1;
				_pendingAcSinceTick = now;
				return;
			}
			_pendingAcConfirmCount = Math.Min(2, _pendingAcConfirmCount + 1);
			// Real DC changes lower power promptly; returning AC is slower to avoid
			// oscillating high watts during a brief dock/charger reconnect.
			long minimumMs = onAc.Value ? 3000 : 1200;
			if (_pendingAcConfirmCount < 2 || now - _pendingAcSinceTick < minimumMs) return;
			_lastObservedAcOnline = onAc;
			_pendingAcOnline = null;
			_pendingAcConfirmCount = 0;
			_acObservationStable = true;
		}
	}

	private bool IsStableAutomaticAc(bool? onAc)
	{
		if (!onAc.HasValue) return false;
		lock (_acObservationGate) return _acObservationStable && _lastObservedAcOnline == onAc;
	}

	private void HandlePowerLinkage(SystemControlState sys)
	{
		PowerWriteScope decision = PowerScope(sys);
		if (!IsStableAutomaticAc(decision.OnAc)) return;
		bool onAc = decision.OnAc!.Value;
		int? watts = null;
		lock (_manualPowerSubmit)
		{
			if (_lastLinkedAc == onAc || ReadScopeLocked() != decision || !IsStableAutomaticAc(decision.OnAc) ||
				_latestManualPower is not null || Volatile.Read(ref _powerSuspended) != 0) return;
			lock (_saveGate)
			{
				if (PowerScope() != decision || !IsStableAutomaticAc(decision.OnAc)) return;
				bool? oldAc = _configState.LastAcOnlineState;
				int oldWatts = _configState.CurrentTdpWatts;
				watts = !_lastLinkedAc.HasValue
					? TdpLockPolicy.ResolveStartupPowerLinkageWatts(_configState, onAc, HasActiveGameTdpProfile())
					: (_configState.PowerLinkageEnabled && !HasActiveGameTdpProfile() ? Math.Clamp(onAc ? _configState.AcTdpWatts : _configState.BatteryTdpWatts, 3, 120) : null);
				_configState.LastAcOnlineState = onAc;
				if (watts.HasValue) _configState.CurrentTdpWatts = watts.Value;
				try
				{
					if (oldAc != onAc || oldWatts != _configState.CurrentTdpWatts) PersistSettingsNow();
				}
				catch (Exception ex)
				{
					_configState.LastAcOnlineState = oldAc;
					_configState.CurrentTdpWatts = oldWatts;
					LogDiag("power linkage save failed: " + ex.GetType().Name);
					return;
				}
				_lastLinkedAc = onAc;
			}
		}
		if (watts.HasValue)
		{
			bool verified = sys.HardwareService.ServiceRunning && ApplyLinkedTdp(watts.Value, decision);
			if (_configState.NoticePowerChangeEnabled && PowerScope() == decision && IsStableAutomaticAc(decision.OnAc))
				this.FormattedNotice?.Invoke(NoticeCopy.Power(onAc, watts.Value, verified, EffectiveLanguage == "en-US"), "⚡");
			BroadcastStateSnapshot();
		}
	}

	private bool HasActiveGameTdpProfile()
	{
		GameProfileLease? gameProfileLease = _gameProfileLease;
		GameActivitySnapshot activity = _runningTracker.Activity;
		if ((object?)gameProfileLease != null && gameProfileLease.PowerRequested && activity.State == GameActivityState.Verified)
		{
			return activity.Generation == gameProfileLease.Activity.Generation;
		}
		return false;
	}

	private bool ApplyLinkedTdp(int watts, PowerWriteScope decision)
	{
		int slow = (_configState.UnlockThreeStagePower ? Math.Clamp(Math.Min(_configState.SlowPptWatts, watts + 5), watts, Math.Max(watts, 120)) : _configState.SlowPptWatts);
		int fast = (_configState.UnlockThreeStagePower ? Math.Clamp(Math.Min(_configState.FastPptWatts, watts + 10), slow, Math.Max(slow, 120)) : _configState.FastPptWatts);
		TdpPowerTarget target = TdpLockPolicy.ComputeStageLimits(watts, _configState.FlatPowerLock, _configState.UnlockThreeStagePower, slow, fast);
		PowerWriteTicket? ticket = CaptureBackgroundPower(target, decision);
		if (!ticket.HasValue) return false;
		return SendBackgroundPower(ticket.Value, (_, effective, verified) =>
		{
			if (verified) _tdpReconciler.RecordApplied(DateTime.UtcNow, effective);
		}).Verified;
	}

	private void ReconcileHardwareTdpLock(SystemControlState sys, GameEntry? running, DateTime nowUtc)
	{
		TrackHardwareControlDegradation(sys);
		if (!ShouldSkipHardwareTdpReconcile(sys))
		{
			ApplyHardwareTdpReconcile(sys, running, nowUtc);
		}
	}

	private void TrackHardwareControlDegradation(SystemControlState sys)
	{
		bool controlDegraded = sys.HardwareService.ControlDegraded;
		if (controlDegraded && !_lastHardwareControlDegraded)
		{
			string text = (string.IsNullOrWhiteSpace(sys.HardwareService.ControlDegradedReason) ? "风扇曲线/功耗锁可能未生效" : sys.HardwareService.ControlDegradedReason);
			RaiseNotice("硬件控制连续失败：" + text);
			LogDiag($"hardware-degraded: failures={sys.HardwareService.ConsecutiveControlFailures} | {text}");
		}
		_lastHardwareControlDegraded = controlDegraded;
	}

	private bool ShouldSkipHardwareTdpReconcile(SystemControlState sys)
	{
		if (!HardwareControlActive)
		{
			_wasHardwareServiceReady = sys.HardwareService.ServiceRunning && sys.HardwareService.SmuReady;
			return true;
		}
		if (_configState.SmartFpsTdpEnabled && _smartFpsActive && _gamePowerLease == null && _manualTakeoverGameGeneration != _runningTracker.Activity.Generation)
		{
			return true;
		}
		if (!sys.HardwareService.ServiceRunning || !sys.HardwareService.SmuReady)
		{
			_wasHardwareServiceReady = false;
			return true;
		}
		if (!_wasHardwareServiceReady)
		{
			_wasHardwareServiceReady = true;
			_tdpReconciler.RequestInitialSync();
		}
		return false;
	}

	private void ApplyHardwareTdpReconcile(SystemControlState sys, GameEntry? running, DateTime nowUtc)
	{
		SystemControlState sys2 = sys;
		PowerWriteScope powerWriteScope;
		lock (_manualPowerSubmit)
		{
			powerWriteScope = PowerScope(sys2);
			if (ReadScopeLocked() != powerWriteScope || !HasTdpContext(powerWriteScope) || !IsStableAutomaticAc(powerWriteScope.OnAc) || _latestManualPower is not null || nowUtc < _tdpSyncNotBefore)
			{
				return;
			}
		}
		bool flag = _manualTakeoverGameGeneration == powerWriteScope.GameGeneration;
		GamePowerLease? gamePowerLease = _gamePowerLease;
		if ((gamePowerLease != null && (gamePowerLease.WorkerRunning || gamePowerLease.Restoring)) ? true : false)
		{
			return;
		}
		TdpPowerTarget target = TdpLockPolicy.ResolveEffectiveTarget(_configState, flag ? null : running, powerWriteScope.OnAc!.Value);
		HardwareDaemonStatus hw = sys2.HardwareService;
		if (HoldGenericPowerForOwnedProfile(powerWriteScope, hw.ServiceRunning && hw.SmuReady, nowUtc))
		{
			return;
		}
		bool flag2 = FreshTdpReadback(hw);
		int num;
		if (_runningTracker.Activity.State == GameActivityState.Verified && running != null && running.IsCurrentlyRunning)
		{
			int? runningPid = running.RunningPid;
			if (runningPid.HasValue && runningPid.GetValueOrDefault() > 4 && string.Equals(powerWriteScope.GameId, running.Id, StringComparison.OrdinalIgnoreCase))
			{
				num = ((powerWriteScope.GamePid == running.RunningPid) ? 1 : 0);
				goto IL_01a4;
			}
		}
		num = 0;
		goto IL_01a4;
		IL_01a4:
		bool allowDrift = (byte)num != 0;
		TdpReconcileDecision decision = _tdpReconciler.Evaluate(nowUtc, target, flag2 ? hw.HwStapmLimitWatts : null, flag2 ? hw.HwSlowLimitWatts : null, flag2 ? hw.HwFastLimitWatts : null, hw.DaemonVersion >= 5 && !hw.TdpLockActive, allowDrift);
		if (!decision.ShouldApply)
		{
			if (!(decision.Diagnostic == "bios_clamped_suppressed"))
			{
				return;
			}
			lock (_manualPowerSubmit)
			{
				if (ReadScopeLocked() == powerWriteScope)
				{
					_powerDriftEvidence = $"实读上限 {hw.HwStapmLimitWatts?.ToString("0.0") ?? "未知"} W，与 {target.StapmWatts} W 目标不同；已停止重复补写。";
				}
				return;
			}
		}
		PowerWriteTicket? powerWriteTicket = CaptureBackgroundPower(target, powerWriteScope);
		if (!powerWriteTicket.HasValue)
		{
			return;
		}
		PowerWriteTicket valueOrDefault = powerWriteTicket.GetValueOrDefault();
		lock (_manualPowerSubmit)
		{
			_tdpSyncNotBefore = nowUtc.AddSeconds(3.0);
		}
		SendBackgroundPower(valueOrDefault, delegate(HardwareDaemonStatus nextHw, TdpPowerTarget effective, bool verified)
		{
			if (verified)
			{
				_tdpReconciler.RecordApplied(nowUtc, effective, decision.Reason, hw.HwStapmLimitWatts, hw.HwSlowLimitWatts, hw.HwFastLimitWatts);
			}
			else if (decision.Reason == TdpReapplyReason.HardwareDrift)
			{
				_tdpReconciler.RecordDriftAttempt(nowUtc, hw.HwStapmLimitWatts, hw.HwSlowLimitWatts, hw.HwFastLimitWatts);
			}
			if (verified)
			{
				sys2.HardwareService = nextHw;
				this.OverlayHudUpdated?.Invoke();
			}
		});
	}

	public async Task SendInsertKeyToGameAsync()
	{
		ushort vk = ReadConsoleMenuKey(45);
		bool fgBlockedByUipi = IsForegroundBlockedByUipi();
		await Win32Interop.SendKeyHoldAsync(vk, _configState.InsertHoldDurationMs).ConfigureAwait(continueOnCapturedContext: false);
		BroadcastForegroundKeyResult(fgBlockedByUipi, $"前台游戏以管理员权限运行，Windows 安全隔离会拦截发送 (0x{vk:X2})；请在「手柄与设置」开启「以管理员权限运行」后重试（注意：联机反作弊游戏请勿注入 OptiScaler）", $"已向当前前台发送呼出键 (0x{vk:X2})");
	}

	private async Task<(bool Sent, string KeyName, string Message)> ReadFgSendResultAsync()
	{
		if (!TryReadFgToggleKey(35, out var vk))
		{
			return (Sent: false, KeyName: "", Message: "当前游戏的插帧热键已禁用或无效，未发送");
		}
		object obj;
		if (!Enum.IsDefined(typeof(Keys), (int)vk))
		{
			obj = $"0x{vk:X2}";
		}
		else
		{
			Keys keys = (Keys)vk;
			obj = keys.ToString();
		}
		string name = (string)obj;
		if (IsForegroundBlockedByUipi())
		{
			return (Sent: false, KeyName: name, Message: "系统权限隔离，未发送 " + name);
		}
		bool flag = await Win32Interop.SendKeyHoldAsync(vk, _configState.InsertHoldDurationMs).ConfigureAwait(continueOnCapturedContext: false);
		return (Sent: flag, KeyName: name, Message: flag ? ("已发送 " + name + "；未核验游戏内是否生效") : ("系统未完整接受 " + name + " 的按下及释放，未确认发送"));
	}

	public async Task<bool> SendFgToggleKeyToGameAsync()
	{
		(bool, string, string) tuple = await ReadFgSendResultAsync().ConfigureAwait(continueOnCapturedContext: false);
		BroadcastEvent("toast", new
		{
			kind = (tuple.Item1 ? "info" : "warn"),
			message = tuple.Item3
		});
		return tuple.Item1;
	}

	public async Task<bool> SendOpFpsToggleKeyToGameAsync()
	{
		if (!TryReadMenuShortcutKey("FpsShortcutKey", 33, "OP 帧率显示快捷键 FpsShortcutKey", out var vk))
		{
			return false;
		}
		bool fgBlockedByUipi = IsForegroundBlockedByUipi();
		await Win32Interop.SendKeyHoldAsync(vk, _configState.InsertHoldDurationMs).ConfigureAwait(continueOnCapturedContext: false);
		BroadcastForegroundKeyResult(fgBlockedByUipi, $"前台游戏以管理员权限运行，Windows 安全隔离会拦截 OP 帧率开关 (0x{vk:X2})；请在「手柄与设置」开启「以管理员权限运行」后重试", $"已切换 OP 迷你帧率显示 (0x{vk:X2})");
		return true;
	}

	public async Task<bool> SendOpFpsCycleKeyToGameAsync()
	{
		if (!TryReadMenuShortcutKey("FpsCycleShortcutKey", 34, "OP 帧率样式快捷键 FpsCycleShortcutKey", out var vk))
		{
			return false;
		}
		bool fgBlockedByUipi = IsForegroundBlockedByUipi();
		await Win32Interop.SendKeyHoldAsync(vk, _configState.InsertHoldDurationMs).ConfigureAwait(continueOnCapturedContext: false);
		BroadcastForegroundKeyResult(fgBlockedByUipi, $"前台游戏以管理员权限运行，Windows 安全隔离会拦截 OP 帧率样式键 (0x{vk:X2})；请在「手柄与设置」开启「以管理员权限运行」后重试", $"已切换 OP 迷你帧率样式 (0x{vk:X2})");
		return true;
	}

	private bool TryReadMenuShortcutKey(string iniKey, ushort fallback, string label, out ushort vk)
	{
		vk = fallback;
		string? text = LoadRunningGameShortcut(iniKey);
		if (IsBlankOrAuto(text))
		{
			return true;
		}
		if (text == "-1")
		{
			BroadcastEvent("toast", new
			{
				kind = "warn",
				message = "当前游戏 OptiScaler.ini 已将 " + label + " 设为 -1（禁用）"
			});
			return false;
		}
		ushort num;
		if (!text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
		{
			num = TryParseKeyValue(text, NumberStyles.Integer, fallback);
		}
		else
		{
			string text2 = text;
			num = TryParseKeyValue(text2.Substring(2, text2.Length - 2), NumberStyles.HexNumber, fallback);
		}
		vk = num;
		return true;
	}

	private void BroadcastForegroundKeyResult(bool fgBlockedByUipi, string blockedMessage, string sentMessage)
	{
		if (fgBlockedByUipi)
		{
			BroadcastEvent("toast", new
			{
				kind = "warn",
				message = blockedMessage
			});
		}
		else
		{
			BroadcastEvent("toast", new
			{
				kind = "info",
				message = sentMessage
			});
		}
	}

	private ushort ReadConsoleMenuKey(ushort fallback)
	{
		string? text = LoadRunningGameShortcut("ShortcutKey");
		if (IsBlankOrAuto(text))
		{
			return fallback;
		}
		string text2;
		if (!text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
		{
			text2 = text;
		}
		else
		{
			string text3 = text;
			text2 = text3.Substring(2, text3.Length - 2);
		}
		return TryParseKeyValue(text2, NumberStyles.HexNumber, fallback);
	}

	private bool TryReadFgToggleKey(ushort fallback, out ushort vk)
	{
		vk = fallback;
		string? text = LoadRunningGameShortcut("FGShortcutKey");
		if (IsBlankOrAuto(text))
		{
			return true;
		}
		string text2 = text.Trim();
		bool flag = text2.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
		string s;
		if (!flag)
		{
			s = text2;
		}
		else
		{
			string text3 = text2;
			s = text3.Substring(2, text3.Length - 2);
		}
		if (ushort.TryParse(s, flag ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out vk))
		{
			ushort num = vk;
			if (num > 0)
			{
				return num < 255;
			}
			return false;
		}
		return false;
	}

	private string? LoadRunningGameShortcut(string key)
	{
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		if (activeRuntimeGame == null || string.IsNullOrWhiteSpace(activeRuntimeGame.TargetRenderDirectory))
		{
			return null;
		}
		string path = Path.Combine(activeRuntimeGame.TargetRenderDirectory, "OptiScaler.ini");
		if (!File.Exists(path))
		{
			return null;
		}
		return IniDocument.Load(path).Get("Menu", key)?.Trim();
	}

	private static bool IsBlankOrAuto([System.Diagnostics.CodeAnalysis.NotNullWhen(false)] string? shortcut)
	{
		if (!string.IsNullOrWhiteSpace(shortcut))
		{
			return string.Equals(shortcut, "auto", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static ushort TryParseKeyValue(string text, NumberStyles style, ushort fallback)
	{
		if (!ushort.TryParse(text, style, CultureInfo.InvariantCulture, out var result) || result <= 0)
		{
			return fallback;
		}
		return result;
	}

	private static bool IsForegroundBlockedByUipi()
	{
		if (Win32Interop.IsCurrentProcessElevated())
		{
			return false;
		}
		return Win32Interop.IsWindowProcessElevated(Win32Interop.NativeGetForegroundWindow());
	}

	private readonly object _snapshotReadGate = new();
	private Task<object>? _snapshotRead;
	private Task<object> ReadSnapshotOffUiAsync(string mode)
	{
		lock (_snapshotReadGate)
		{
			if (_snapshotRead == null || _snapshotRead.IsCompleted)
				_snapshotRead = Task.Run(() => BuildSnapshotForWebView(mode));
			return _snapshotRead;
		}
	}

	private object BuildSnapshotForWebView(string mode)
	{
		return BuildSnapshot();
	}

	private async Task HandleWebMessageAsync(WebView2 sender, string json, string mode)
	{
		string? requestId = null;
		try
		{
			using JsonDocument doc = JsonDocument.Parse(json);
			if (!TryReadWebEnvelope(doc.RootElement, out requestId, out string method, out JsonElement payload))
			{
				return;
			}
			EnsureWebMethodAllowed(method, mode, sender);
			object? result = await DispatchWebMessageAsync(method, payload, mode, sender);
			if (!string.IsNullOrWhiteSpace(requestId))
			{
				ReplyToSender(sender, requestId, ok: true, result, null);
			}
		}
		catch (Exception ex)
		{
			if (!string.IsNullOrWhiteSpace(requestId))
			{
				ReplyToSender(sender, requestId, ok: false, null, ex.Message);
			}
		}
	}

	private static bool TryReadWebEnvelope(JsonElement root, out string? requestId, out string method, out JsonElement payload)
	{
		requestId = (root.TryGetProperty("id", out var value) ? value.GetString() : null);
		JsonElement value2;
		string? text = (root.TryGetProperty("method", out value2) ? value2.GetString() : null);
		payload = (root.TryGetProperty("payload", out var value3) ? value3 : default(JsonElement));
		method = text ?? string.Empty;
		return !string.IsNullOrWhiteSpace(text);
	}

	private void EnsureWebMethodAllowed(string method, string mode, WebView2 sender)
	{
		if ((mode == "console" && sender == _preferenceOwner && !IsVerifyOrCaptureCliRun && !_watchdogCts.IsCancellationRequested) || !IsMainWindowOnlyMethod(method))
		{
			return;
		}
		throw new InvalidOperationException("此操作只能在主窗口中执行。");
	}

	private static bool IsMainWindowOnlyMethod(string method)
	{
		switch (method)
		{
		case "previewSteamAdds":
		case "setCpuAutoImport":
		case "armGameCompanion":
		case "copySteamAddPath":
		case "disarmGameCompanion":
		case "previewOptimizeItem":
		case "previewSteamReceive":
		case "applyOptimizePreset":
		case "confirmSteamReceive":
		case "pickGameCoverMotion":
		case "gameCoverMotionData":
		case "openLocalTouchOverlay":
		case "changeCpuGameAffinity":
		case "removeCpuScheduleGame":
		case "previewOptimizePreset":
		case "captureOptimizePreset":
		case "applyLegacyAppearance":
		case "toggleLibraryFavorite":
		case "saveGameLocalShortcut":
		case "closeLocalTouchOverlay":
		case "inspectCpuGameAffinity":
		case "restoreCpuScheduleGame":
		case "dismissOptimizePreview":
		case "setStartupPresentation":
		case "applyPowerScene":
		case "saveCpuSchedule":
		case "revertOptimizeItem":
		case "applyOptimizeState":
		case "savePreviewRestore":
		case "requestSteamClient":
		case "openOptimizeSettings":
		case "importOptimizePreset":
		case "exportOptimizePreset":
		case "forgetGameLocalExtra":
		case "launchGameLocalShortcut":
		case "previewLegacyAppearance":
		case "dismissLegacyAppearance":
		case "exportAppearanceProfile":
		case "saveRestoreBackup":
		case "setLivingRoomMode":
		case "previewPowerScene":
		case "saveRetryInterruptedRestore":
		case "setGamePerformanceRecording":
		case "getGamePerformanceReport":
		case "previewGameLocalShortcut":
		case "beginInputTest":
		case "endInputTest":
		case "exportMachinePreferenceBackup":
			return true;
		default:
			return false;
		}
	}

	private async Task<object?> DispatchWebMessageAsync(string method, JsonElement payload, string mode, WebView2 sender)
	{
		var tuple = await TryDispatchLibraryAsync(method, payload, mode, sender);
		if (tuple.Item1)
		{
			return tuple.Item2;
		}
		tuple = await TryDispatchHardwareAsync(method, payload, mode, sender);
		if (tuple.Item1)
		{
			return tuple.Item2;
		}
		tuple = await TryDispatchInterfaceAsync(method, payload, mode, sender);
		if (tuple.Item1)
		{
			return tuple.Item2;
		}
		tuple = await TryDispatchSystemAsync(method, payload, mode, sender);
		if (tuple.Item1)
		{
			return tuple.Item2;
		}
		throw new InvalidOperationException("未知命令: " + method);
	}

	private async Task<(bool handled, object? result)> TryDispatchLibraryAsync(string method, JsonElement payload, string mode, WebView2 sender)
	{
		return method switch
		{
			"getSnapshot" => (handled: true, result: await ReadSnapshotOffUiAsync(mode)),
			"scanGames" => (handled: true, result: await ScanGamesAsync(restoreFound: true)), 
			"selectRunningFallback" => (handled: true, result: SelectRunningFallback(payload)), 
			"injectGame" => (handled: true, result: await InjectGameAsync(payload, restartRunning: false)), 
			"injectAndRestartGame" => (handled: true, result: await InjectGameAsync(payload, restartRunning: true)), 
			"trainerSearch" => (handled: true, result: await TrainerSearchAsync(payload)), 
			"trainerVersions" => (handled: true, result: await TrainerVersionsAsync(payload)), 
			"trainerInstall" => (handled: true, result: await TrainerInstallAsync(payload)), 
			"trainerOneClick" => (handled: true, result: await TrainerOneClickAsync(payload)), 
			"trainerLaunch" => (handled: true, result: TrainerLaunch(payload)), 
			"trainerOpenFolder" => (handled: true, result: TrainerOpenFolder(payload)), 
			"trainerUninstall" => (handled: true, result: TrainerUninstall(payload)), 
			"trainerOpenPage" => (handled: true, result: TrainerOpenPage(payload)), 
			"saveGetConfig" => (handled: true, result: _saveStore.GetConfigPayload()), 
			"saveSetTarget" => (handled: true, result: SaveSetTarget(payload)), 
			"saveRemoveTarget" => (handled: true, result: _saveStore.RemoveTarget(SaveStr(payload, "gameId"))), 
			"saveSetLimits" => (handled: true, result: _saveStore.SetGlobalLimits(SaveInt(payload, "maxBackupsPerGame", 20), SaveDouble(payload, "maxTotalSizeGbPerGame", 4.0))), 
			"saveListBackups" => (handled: true, result: new
			{
				ok = true,
				backups = _saveStore.ListBackups(SaveStr(payload, "gameId"))
			}), 
			"saveCreateBackup" => (handled: true, result: await SaveCreateBackupAsync(payload)), 
			"savePreviewRestore" => (handled: true, result: await SavePreviewRestoreAsync(payload)), 
			"saveRestoreBackup" => (handled: true, result: await SaveRestoreBackupAsync(payload)), 
			"saveRetryInterruptedRestore" => (handled: true, result: await SaveRetryInterruptedRestoreAsync()), 
			"saveDeleteBackup" => (handled: true, result: _saveStore.DeleteBackup(SaveStr(payload, "gameId"), SaveStr(payload, "backupId"))), 
			"saveDetectPaths" => (handled: true, result: await Task.Run(() => SaveDetectPaths(payload))), 
			"saveScanAll" => (handled: true, result: await SaveScanAllAsync().ConfigureAwait(continueOnCapturedContext: false)), 
			"saveVerify" => (handled: true, result: await SaveVerify(payload)), 
			"saveExportBundle" => (handled: true, result: await SaveExportBundleAsync(payload)), 
			"saveImportBundle" => (handled: true, result: await SaveImportBundleAsync(payload)), 
			"saveOpenFolder" => (handled: true, result: SaveOpenFolder(payload)), 
			"saveSetAuto" => (handled: true, result: SaveSetAuto(payload)), 
			"savePickBackupRoot" => (handled: true, result: await SavePickBackupRootAsync()), 
			"saveSetBackupRoot" => (handled: true, result: await Task.Run(() => _saveStore.SetBackupRoot(SaveStr(payload, "path")))), 
			"saveCloudGetConfig" => (handled: true, result: SaveCloudGetConfig()), 
			"saveCloudSet" => (handled: true, result: SaveCloudSet(payload)), 
			"saveCloudDisconnect" => (handled: true, result: await DisconnectLocalCloudAsync()), 
			"saveCloudTest" => (handled: true, result: await SaveCloudTestAsync()), 
			"saveCloudOpen" => (handled: true, result: SaveCloudOpen()), 
			"saveCloudList" => (handled: true, result: await SaveCloudListAsync()), 
			"saveCloudUpload" => (handled: true, result: await SaveCloudUploadAsync(payload)), 
			"saveCloudDownload" => (handled: true, result: await SaveCloudDownloadAsync(payload)), 
			"saveCloudProgress" => (handled: true, result: new
			{
				text = _cloudService.Progress
			}), 
			"saveCloudSyncAll" => (handled: true, result: await SaveCloudSyncAllAsync()), 
			"audioMixerList" => (handled: true, result: BuildAudioMixerPayload()), 
			"audioMixerSetVolume" => (handled: true, result: SetAudioMixerVolume(payload)), 
			"audioMixerSetMute" => (handled: true, result: SetAudioMixerMute(payload)), 
			"restoreGame" => (handled: true, result: await RestoreGameAsync(payload)), 
			"launchGame" => (handled: true, result: LaunchGame(payload)), 
			"bigGameLibraryOverview" => (handled: true, result: await Task.Run((Func<object>)BigGameLibraryOverview)), 
			"toggleLibraryFavorite" => (handled: true, result: ToggleLibraryFavorite(payload)), 
			"previewSteamAdds" => (handled: true, result: PreviewSteamAdds(payload)), 
			"copySteamAddPath" => (handled: true, result: CopySteamAddPath(payload)), 
			"previewSteamReceive" => (handled: true, result: await Task.Run((Func<object>)PreviewSteamReceive)), 
			"confirmSteamReceive" => (handled: true, result: await ConfirmSteamReceiveAsync(payload)), 
			"gameLocalExtrasStatus" => (handled: true, result: GameLocalExtrasStatus(payload)), 
			"pickGameCoverMotion" => (handled: true, result: PickGameCoverMotion(payload)), 
			"gameCoverMotionData" => (handled: true, result: await Task.Run(() => GameCoverMotionData(payload))), 
			"forgetGameLocalExtra" => (handled: true, result: ForgetGameLocalExtra(payload)), 
			"previewGameLocalShortcut" => (handled: true, result: PreviewGameLocalShortcut(payload)), 
			"saveGameLocalShortcut" => (handled: true, result: SaveGameLocalShortcut(payload)), 
			"launchGameLocalShortcut" => (handled: true, result: await Task.Run(() => LaunchGameLocalShortcut(payload))), 
			"openFolder" => (handled: true, result: OpenFolder(payload)), 
			"addCustomGameByBrowse" => (handled: true, result: await AddCustomGameByBrowseAsync(payload)), 
			"addCustomGamePath" => (handled: true, result: await AddCustomGamePathAsync(payload)), 
			"setGamePerformanceRecording" => (handled: true, result: SetGamePerformanceRecording(payload)), 
			"getGamePerformanceReport" => (handled: true, result: ReadPerformanceReport(SaveStr(payload, "gameId"))), 
			"gameLibraryGetManagement" => (handled: true, result: _gameLibrary.GetLocalManagement(_gameCacheView)), 
			"gameLibraryMutate" => (handled: true, result: await ApplyLibraryManagementAsync(payload)), 
			"artworkSearch" => (handled: true, result: await SearchArtworkAsync(payload)), 
			"artworkApply" => (handled: true, result: await ApplyArtworkAsync(payload)), 
			"artworkImport" => (handled: true, result: await ImportArtworkAsync(payload)), 
			"artworkClear" => (handled: true, result: await ClearArtworkAsync(payload)), 
			"readGameConfigAndLog" => (handled: true, result: ReadGameConfigAndLog(payload)), 
			"saveOptiIniOnly" => (handled: true, result: SaveOptiIniOnly(payload)), 
			"refreshComponents" => (handled: true, result: await _componentManager.RefreshCatalogAsync(_configState.PluginDownloadMirrorPrefix)), 
			"installComponent" => (handled: true, result: await InstallComponentAsync(payload)), 
			"updateAllComponents" => (handled: true, result: await UpdateAllComponentsAsync()), 
			"setDetectLosslessScaling" => (handled: true, result: SetDetectLosslessScaling(payload)), 
			"setFrayxelConfig" => (handled: true, result: SetFrayxelConfig(payload)), 
			"toggleFrayxel" => (handled: true, result: ToggleFrayxel(payload)), 
			"openLosslessScalingQuick" => (handled: true, result: await Task.Run(() => OpenLosslessScalingQuick())), 
			"importComponentFile" => (handled: true, result: await ImportComponentFileAsync(payload)), 
			"saveSettings" => (handled: true, result: SaveSettings(payload, mode == "console" && sender == _preferenceOwner && !IsVerifyOrCaptureCliRun && !_watchdogCts.IsCancellationRequested)), 
			"saveCustomHotkeys" => (handled: true, result: SaveCustomHotkeys(payload)), 
			"saveCpuSchedule" => (handled: true, result: SaveCpuSchedule(payload)), 
			"savePowerConfig" => (handled: true, result: SavePowerConfig(payload)), 
			"saveFanCurves" => (handled: true, result: SaveFanCurveEdit(payload)), 
			"resetFanCurve" => (handled: true, result: ResetFanCurveEdit(payload)), 
			"createFanCurve" => (handled: true, result: CreateFanCurveEdit(payload)), 
			"renameFanCurve" => (handled: true, result: RenameFanCurveEdit(payload)), 
			"deleteFanCurve" => (handled: true, result: DeleteFanCurveEdit(payload)), 
			"saveCustomQuickActions" => (handled: true, result: SaveCustomQuickActions(payload)), 
			"saveGpdController" => (handled: true, result: await SaveGpdControllerAsync(payload)), 
			"saveGamePerfProfile" => (handled: true, result: SaveGamePerfProfile(payload, mode)), 
			_ => (handled: false, result: null), 
		};
	}

	private async Task<(bool handled, object? result)> TryDispatchHardwareAsync(string method, JsonElement payload, string mode, WebView2 sender)
	{
		switch (method)
		{
		case "getEgpu":
			return (handled: true, result: BuildEgpuPayload());
		case "getEgpuSensors":
			return (handled: true, result: BuildEgpuSensorsPayload());
		case "getDockEvidence":
			return (handled: true, result: BuildDockEvidence(payload));
		case "captureDockPerformance":
			return (handled: true, result: await Task.Run(() => CaptureDockPerformanceAsync(payload)).ConfigureAwait(continueOnCapturedContext: false));
		case "egpuProbeTuning":
			return (handled: true, result: BuildEgpuTuningProbePayload());
		case "egpuApplyTuning":
			return (handled: true, result: BuildEgpuApplyPayload(payload));
		case "egpuRevertTuning":
			return (handled: true, result: BuildEgpuRevertPayload(payload));
		case "egpuSearchStart":
			return (handled: true, result: BuildEgpuSearchStartPayload(payload));
		case "egpuSearchCancel":
			return (handled: true, result: BuildEgpuSearchCancelPayload());
		case "egpuSearchStatus":
			return (handled: true, result: BuildEgpuSearchStatusPayload());
		case "egpuApplyManual":
			return (handled: true, result: BuildEgpuApplyManualPayload(payload));
		case "egpuPlanApply":
			return (handled: true, result: BuildEgpuPlanApplyPayload(payload));
		case "egpuRestoreStock":
			return (handled: true, result: BuildEgpuRestoreStockPayload(payload));
		case "egpuPlanList":
			return (handled: true, result: BuildEgpuPlanListPayload());
		case "egpuPlanAdd":
			return (handled: true, result: BuildEgpuPlanAddPayload(payload));
		case "egpuPlanDelete":
			return (handled: true, result: BuildEgpuPlanDeletePayload(payload));
		case "egpuLibraryApply":
			return (handled: true, result: BuildEgpuLibraryApplyPayload(payload));
		case "setEgpuAutoDriver":
			return (handled: true, result: BuildSetEgpuAutoDriverPayload(payload));
		case "setEgpuBoundAutoRestore":
			return (handled: true, result: SetEgpuBoundAutoRestore(payload));
		case "getNvidiaDriver":
			return (handled: true, result: BuildNvidiaDriverPayload());
		case "setNvidiaAutoPause":
			return (handled: true, result: await SetNvidiaAutoPauseAsync(payload));
		case "getCpuSchedule":
			return (handled: true, result: BuildCpuSchedulePayload());
		case "inspectCpuGameAffinity":
			return (handled: true, result: LiveCpuAffinity(payload, apply: false));
		case "changeCpuGameAffinity":
			return (handled: true, result: LiveCpuAffinity(payload, apply: true));
		case "removeCpuScheduleGame":
			return (handled: true, result: ChangeCpuScheduleGameMembership(payload, excluded: true));
		case "restoreCpuScheduleGame":
			return (handled: true, result: ChangeCpuScheduleGameMembership(payload, excluded: false));
		case "setCpuAutoImport":
			return (handled: true, result: SetCpuAutoImport(payload));
		case "setCpuBoost":
			return (handled: true, result: SetCpuBoostAndResync(payload));
		case "setCpuMaxFreq":
			return (handled: true, result: SetCpuMaxFreq(payload));
		case "setCpuFrequencyOptimization":
			return (handled: true, result: SetCpuFrequencyOptimization(payload));
		case "setAudioHaptics":
			return (handled: true, result: SetAudioHaptics(payload));
		case "toggleAmdRsr":
			return (handled: true, result: ToggleAmdRsr());
		case "setHybridCoreMode":
			return (handled: true, result: SetHybridCoreMode(payload));
		case "setSmallProcessorMask":
			return (handled: true, result: SetSmallProcessorMask(payload));
		case "setOverlayHud":
			return (handled: true, result: await SetOverlayHudAsync(payload));
		case "ensureRtssReady":
			return (handled: true, result: await EnsureRtssReadyAsync());
		case "setRtssFpsLimit":
			return (handled: true, result: await SetRtssFpsLimitAsync(payload));
		case "setGamepadMouseMode":
			return (handled: true, result: SetGamepadMouseMode(payload));
		case "saveGamepadKeymap":
			return (handled: true, result: SaveGamepadKeymap(payload));
		case "updateGyroSettings":
			return (handled: true, result: UpdateGyroSettings(payload));
		case "calibrateGyro":
			return (handled: true, result: await CalibrateGyroAsync().ConfigureAwait(continueOnCapturedContext: false));
		case "getGyroLiveReading":
			return (handled: true, result: _gyroService.GetLiveReading());
		case "beginRecordGyroTrigger":
			return (handled: true, result: BeginRecordGyroTrigger());
		case "cancelRecordGyroTrigger":
			return (handled: true, result: CancelRecordGyroTrigger());
		case "refreshViGEmStatus":
			return (handled: true, result: RefreshViGEmStatus());
		case "installViGEmBus":
			return (handled: true, result: await InstallViGEmBusAsync().ConfigureAwait(continueOnCapturedContext: false));
		case "installHidHide":
			return (handled: true, result: await InstallHidHideAsync().ConfigureAwait(continueOnCapturedContext: false));
		case "getSteamDeckComponentStatus":
			return (handled: true, result: new
			{
				ok = true,
				status = _virtualControllerService.SteamDeckManager.GetStatus()
			});
		case "installSteamDeckComponent":
			var (flag2, message2) = await _virtualControllerService.SteamDeckManager.InstallAsync().ConfigureAwait(continueOnCapturedContext: false);
			if (flag2)
			{
				_virtualControllerService.ApplySettings(_configState);
			}
			BroadcastStateSnapshot();
			return (handled: true, result: new
			{
				ok = flag2,
				message = message2,
				status = _virtualControllerService.SteamDeckManager.GetStatus()
			});
		case "uninstallSteamDeckComponent":
			var (flag, message, rebootRequired) = await _virtualControllerService.SteamDeckManager.UninstallAsync(_virtualControllerService.StopSteamDeckBridgeForUninstall).ConfigureAwait(continueOnCapturedContext: false);
			if (flag && string.Equals(_configState.VirtualControllerProfile, "steamdeck", StringComparison.OrdinalIgnoreCase))
			{
				lock (_saveGate)
				{
					_configState.VirtualControllerEnabled = false;
					_configState.VirtualControllerProfile = "ps4";
					PersistSettingsNow();
				}
				_virtualControllerService.ApplySettings(_configState);
			}
			BroadcastStateSnapshot();
			return (handled: true, result: new
			{
				ok = flag,
				message = message,
				rebootRequired = rebootRequired,
				status = _virtualControllerService.SteamDeckManager.GetStatus()
			});
		case "openHidHideClient":
			return (handled: true, result: OpenHidHideClient());
		case "installHardwareService":
			return (handled: true, result: await InstallHardwareServiceAsync());
		case "toggleGpdService":
			return (handled: true, result: await ToggleGpdServiceAsync(payload));
		case "runToolboxAction":
			return (handled: true, result: await RunToolboxActionAsync(payload));
		case "prepareCloseTrackedGame":
			return (handled: true, result: PrepareCloseTrackedGame(payload));
		case "closeTrackedGame":
			return (handled: true, result: CloseBoundGame(payload));
		case "getGpdController":
			return (handled: true, result: await ReadGpdControllerAsync(payload));
		case "setSteadyEco":
			return (handled: true, result: await SetSteadyEcoAsync(payload));
		case "setCpuEpp":
			return (handled: true, result: SetCpuEpp(payload));
		case "toggleOfflineWifi":
			return (handled: true, result: await ToggleOfflineWifiAsync(payload));
		default:
			return (handled: false, result: null);
		}
	}

	private async Task<(bool handled, object? result)> TryDispatchInterfaceAsync(string method, JsonElement payload, string mode, WebView2 sender)
	{
		switch (method)
		{
		case "beginHotkeyLearn":
			return (handled: true, result: BeginHotkeyLearn());
		case "cancelHotkeyLearn":
			return (handled: true, result: CancelHotkeyLearn());
		case "setHotkeyBinding":
			return (handled: true, result: SetHotkeyBinding(payload));
		case "pickHotkeyApp":
			return (handled: true, result: PickHotkeyApp());
		case "pickTargetFile":
			return (handled: true, result: PickTargetFile());
		case "setNoticePrefs":
			return (handled: true, result: SetNoticePrefs(payload));
		case "previewNotice":
			return (handled: true, result: PreviewNotice(payload));
		case "showNotice":
			return (handled: true, result: ShowNotice(payload));
		case "loadUiLayoutBackup":
			return (handled: true, result: LoadUiLayoutBackup());
		case "saveUiLayoutBackup":
			return (handled: true, result: SaveUiLayoutBackup(payload));
		case "debugDump":
			return (handled: true, result: WriteDebugDump(payload));
		case "beginRecordGamepadCombo":
			return (handled: true, result: BeginRecordGamepadCombo(payload));
		case "cancelRecordGamepadCombo":
			return (handled: true, result: CancelRecordGamepadCombo(payload));
		case "beginRecordBackButton":
			return (handled: true, result: InvokeBeginRecordBackButton(payload));
		case "cancelRecordBackButton":
			return (handled: true, result: InvokeCancelRecordBackButton(payload));
		case "beginLearnQamKey":
			return (handled: true, result: BeginLearnQamKey());
		case "cancelLearnQamKey":
			return (handled: true, result: CancelLearnQamKey());
		case "sendInsertKey":
			return (handled: true, result: await TriggerInsertFromUiAsync());
		case "toggleLiveFg":
			return (handled: true, result: await TriggerFgToggleFromUiAsync());
		case "sendOpFpsToggleKey":
			return (handled: true, result: await TriggerOpFpsToggleFromUiAsync());
		case "sendOpFpsCycleKey":
			return (handled: true, result: await TriggerOpFpsCycleFromUiAsync());
		case "triggerLosslessScalingHotkey":
			return (handled: true, result: await TriggerLosslessScalingHotkeyFromUiAsync());
		case "toggleFreezeActiveGame":
			return (handled: true, result: await ToggleFreezeActiveGameAsync());
		case "hideQam":
			return (handled: true, result: InvokeUiAction(delegate
			{
				this.RequestHideQam?.Invoke();
			}));
		case "beginInputTest":
		case "endInputTest":
			return (handled: true, result: HandleInputTest(method, payload, sender));
		case "armGameCompanion":
		case "disarmGameCompanion":
			return (handled: true, result: HandleGameCompanion(method, payload, sender));
		case "openLocalTouchOverlay":
		case "closeLocalTouchOverlay":
			return (handled: true, result: HandleLocalTouchOverlay(method, payload, sender));
		case "previewGlobalWheel":
			return (handled: true, result: PreviewGlobalWheel(payload));
		case "toggleDualIme":
			return (handled: true, result: await ToggleDualImeAsync(payload));
		case "openTaskManager":
		{
			bool toggleIfOpen = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("toggleIfOpen", out JsonElement tEl) && tEl.ValueKind == JsonValueKind.True;
			return (handled: true, result: await OpenOrFocusTaskManagerAsync(toggleIfForeground: false, toggleIfOpen: toggleIfOpen));
		}
		case "toggleTaskManager":
			return (handled: true, result: await OpenOrFocusTaskManagerAsync(toggleIfForeground: true));
		case "setReplaceSystemTaskMgr":
		{
			bool enable = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("enable", out JsonElement enEl) && enEl.ValueKind == JsonValueKind.True;
			var res = await ChangeTaskManagerOwnershipAsync(enable).ConfigureAwait(false);
			_taskMgrForm?.PushSettingsUpdate();
			BroadcastStateSnapshot();
			return (handled: true, result: new
			{
				ok = res.Ok,
				enabled = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.IsReplaceSystemTaskMgrEnabled(),
				message = res.Message
			});
		}
		case "getLiveGamepadState":
			return (handled: true, result: GetLiveGamepadState());
		case "toggleQam":
			return (handled: true, result: InvokeUiAction(delegate
			{
				this.RequestToggleQam?.Invoke();
			}));
		case "showConsole":
			return (handled: true, result: ShowConsoleAndNavigate(payload));
		case "toggleFullscreen":
			return (handled: true, result: InvokeUiAction(delegate
			{
				if (LivingRoomMode)
				{
					SetLivingRoomMode(active: false);
				}
				else
				{
					this.RequestToggleFullscreen?.Invoke();
				}
			}));
		case "setLivingRoomMode":
			return (handled: true, result: ChangeLivingRoomMode(payload));
		case "setStartupPresentation":
			return (handled: true, result: SetStartupPresentation(payload));
		case "getSteamLinkStatus":
			return (handled: true, result: await Task.Run((Func<object>)SteamLinkStatus));
		case "requestSteamClient":
			return (handled: true, result: RequestSteamClient(payload));
		case "resizeWindow":
			return (handled: true, result: InvokeUiAction(delegate
			{
				this.RequestResizeWindow?.Invoke((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("mode", out var value)) ? (value.GetString() ?? "default") : "default");
			}));
		case "minimizeToTray":
			return (handled: true, result: InvokeUiAction(delegate
			{
				this.RequestMinimizeToTray?.Invoke();
			}));
		case "minimizeWindow":
			return (handled: true, result: InvokeUiAction(delegate
			{
				this.RequestMinimizeWindow?.Invoke();
			}));
		case "runAutoInjectNow":
			return (handled: true, result: await RunBackgroundAutoInjectAsync());
		case "expandPagefile":
			return (handled: true, result: await ExpandPagefileAsync(payload));
		case "enableWindowedVrr":
			return (handled: true, result: EnableWindowedVrr());
		case "setPowerControl":
			return (handled: true, result: SetPowerControlEnabled(payload));
		case "setPowerLinkage":
			return (handled: true, result: SetPowerLinkage(payload));
		case "previewPowerScene":
			return (handled: true, result: PreviewPowerScene(payload));
		case "applyPowerScene":
			return (handled: true, result: ApplyPowerScene(payload));
		case "openSettingsJson":
			return (handled: true, result: OpenSettingsJson());
		case "reloadSettingsJson":
			return (handled: true, result: ReloadSettingsJson());
		case "pickCustomActionFile":
			return (handled: true, result: await PickCustomActionFileAsync());
		case "launchCustomAction":
			return (handled: true, result: await LaunchCustomActionAsync(payload));
		case "setUiTheme":
			return (handled: true, result: SetUiTheme(payload));
		case "setUiStyle":
			return (handled: true, result: SetUiStyle(payload));
		case "setUiMemoryMode":
			return (handled: true, result: SetUiMemoryMode(payload));
		case "setQamLayout":
			return (handled: true, result: SetQamLayout(payload));
		case "setDisabledModules":
			return (handled: true, result: await SetDisabledModulesAsync(payload));
		case "completeOnboarding":
			return (handled: true, result: CompleteOnboarding(payload));
		case "refreshPeripheralBatteries":
			return (handled: true, result: await Task.Run(() => RefreshPeripheralBatteries(payload.TryGetProperty("background", out var peripheralBackground) && peripheralBackground.ValueKind == JsonValueKind.True)));
		case "exportAiSkill":
			return (handled: true, result: ExportAiSkill(payload));
		case "setUiLayout":
			return (handled: true, result: SetUiLayout(payload));
		case "setUiLanguage":
			return (handled: true, result: SetUiLanguage(payload));
		case "startWindowDrag":
			return (handled: true, result: InvokeUiAction(delegate
			{
				this.RequestStartWindowDrag?.Invoke();
			}));
		case "setDownloadMirror":
			return (handled: true, result: SetDownloadMirror(payload));
		case "getDiagnosticReport":
			return (handled: true, result: BuildDiagnosticReport());
		case "exportDiagnosticBundle":
			return (handled: true, result: await Task.Run(() => ExportDiagnosticBundle(payload)));
		case "submitAppFeedback":
			return (handled: true, result: await SubmitAppFeedbackAsync(payload).ConfigureAwait(continueOnCapturedContext: false));
		case "runHardwareCompatProbe":
			return (handled: true, result: await RunHardwareCompatProbeAsync());
		case "openLogsDirectory":
			return (handled: true, result: OpenLogsDirectory());
		case "openUserDataDirectory":
			return (handled: true, result: OpenUserDataDirectory());
		case "openComponentsDirectory":
			return (handled: true, result: OpenComponentsDirectory());
		case "openExternalUrl":
			return (handled: true, result: OpenExternalUrl(payload));
		case "checkAppUpdate":
			return (handled: true, result: await CheckAppUpdateAsync(payload));
		case "downloadAndApplyAppUpdate":
			return (handled: true, result: await DownloadAndApplyAppUpdateAsync(payload));
		case "cancelAppUpdateDownload":
			return (handled: true, result: CancelAppUpdateDownload(payload));
		case "getOptimizeStates":
			return (handled: true, result: await Task.Run(() => _windowsTuning.GetAllStates()));
		case "dismissOptimizePreview":
			return (handled: true, result: DismissOptimizePreview(payload));
		case "previewOptimizeItem":
			return (handled: true, result: await Task.Run(() => _windowsTuning.PreviewItem(SaveStr(payload, "id"), SaveInt(payload, "index", -1), payload.GetProperty("restore").GetBoolean(), SaveStr(payload, "observation"), SaveBool(payload, "pair", fallback: false), SaveStr(payload, "peerObservation"))));
		case "applyOptimizeState":
			return (handled: true, result: await Task.Run(() => _windowsTuning.ApplyState(SaveStr(payload, "id"), SaveInt(payload, "index", -1), SaveStr(payload, "token"), SaveBool(payload, "pair", fallback: false))));
		case "revertOptimizeItem":
			return (handled: true, result: await Task.Run(() => _windowsTuning.RevertItem(SaveStr(payload, "id"), SaveStr(payload, "token"))));
		case "openOptimizeSettings":
			return (handled: true, result: await Task.Run(() => _windowsTuning.OpenSettings(SaveStr(payload, "id"))));
		case "getOptimizePresets":
			return (handled: true, result: await Task.Run(() => _windowsTuning.ListPresets()));
		case "captureOptimizePreset":
			return (handled: true, result: await Task.Run(() => _windowsTuning.CapturePreset(SaveStr(payload, "id"), SaveStr(payload, "name"))));
		case "previewOptimizePreset":
			return (handled: true, result: await Task.Run(() => _windowsTuning.PreviewPreset(SaveStr(payload, "id"))));
		case "applyOptimizePreset":
			return (handled: true, result: await Task.Run(() => _windowsTuning.ApplyPreset(SaveStr(payload, "id"), SaveStr(payload, "token"), delegate(int done, int total, string name)
			{
				BroadcastEvent("optimizeProgress", new
				{
					current = done,
					total = total,
					name = name
				});
			})));
		case "exportOptimizePreset":
			return (handled: true, result: await ExportOptimizePresetAsync(SaveStr(payload, "id")));
		case "exportMachinePreferenceBackup":
			return (handled: true, result: await ExportMachinePreferenceBackupAsync(SaveStr(payload, "id")));
		case "importOptimizePreset":
			return (handled: true, result: await ImportOptimizePresetAsync());
		case "exportAppearanceProfile":
			return (handled: true, result: ExportAppearanceProfile());
		case "previewLegacyAppearance":
			return (handled: true, result: PreviewLegacyAppearance(payload));
		case "applyLegacyAppearance":
			return (handled: true, result: ApplyLegacyAppearance(payload));
		case "dismissLegacyAppearance":
			return (handled: true, result: DismissLegacyAppearance(payload));
		case "getEnvironmentReport":
			return (handled: true, result: BuildEnvironmentReport());
		case "listGovernCandidates":
			return (handled: true, result: await BuildGovernanceCandidatesPayloadAsync());
		case "setGovernanceEnabled":
			return (handled: true, result: SetGovernanceEnabled(payload));
		case "getGovernanceState":
			return (handled: true, result: _governanceCoordinator.GetState());
		case "setGovernanceLevel":
			return (handled: true, result: SetGovernanceLevel(payload));
		case "setGovernanceOptions":
			return (handled: true, result: SetGovernanceOptions(payload));
		case "stopGovernanceSession":
			return (handled: true, result: StopGovernanceSession());
		case "excludeGovernanceProcess":
			return (handled: true, result: ExcludeGovernanceProcess(payload));
		case "addGovernanceWhitelist":
			return (handled: true, result: AddGovernanceWhitelist(payload));
		case "removeGovernanceWhitelist":
			return (handled: true, result: RemoveGovernanceWhitelist(payload));
		case "restoreGovernance":
			return (handled: true, result: RestoreGovernanceNow());
		default:
			return (handled: false, result: null);
		}
	}

	private Task<object> ReadVisibleSleepReportAsync(string mode, WebView2 sender, JsonElement payload, Func<bool, object> build)
	{
		WebView2 sender2 = sender;
		Func<bool, object> build2 = build;
		string mode2 = mode;
		JsonElement value;
		bool requested = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("viewingReport", out value) && value.ValueKind == JsonValueKind.True;
		bool currentOwner = sender2.Dispatcher.CheckAccess() && Window.GetWindow(sender2) is MainWindow mainWindow && mainWindow.ConsoleWebView == sender2 && mainWindow.IsVisible && mainWindow.WindowState != WindowState.Minimized;
		return Task.Run(delegate
		{
			bool registeredConsole;
			lock (_registeredViews)
			{
				registeredConsole = _registeredViews.Contains(sender2) && _viewModes.TryGetValue(sender2, out string? value2) && value2 == "console";
			}
			return build2(Standby507Evidence.MayReadFromConsole(mode2, registeredConsole, currentOwner, _consolePresented, requested));
		});
	}

	private async Task<(bool handled, object? result)> TryDispatchSystemAsync(string method, JsonElement payload, string mode, WebView2 sender)
	{
		string method2 = method;
		switch (method2)
		{
		case "optiCompatLookup":
			return (handled: true, result: BuildOptiCompatPayload(payload));
		case "syncCommunityCompat":
			return (handled: true, result: await SyncCommunityCompatAsync());
		case "applyFallbackFgIni":
			return (handled: true, result: ApplyFallbackFgIni(payload));
		case "pickBackgroundImage":
			return (handled: true, result: PickBackgroundImage());
		case "commitBackgroundImage":
			return (handled: true, result: CommitBackground(payload.GetProperty("fileName").GetString() ?? ""));
		case "clearBackgroundImage":
			return (handled: true, result: ClearBackgroundImage());
		case "getBackgroundImage":
			return (handled: true, result: GetBackgroundImage());
		case "queryCpuActual":
			return (handled: true, result: QueryCpuActual(payload));
		case "setRefreshRate":
			return (handled: true, result: ApplyRefreshRate(payload));
		case "setResolution":
			return (handled: true, result: ApplyResolution(payload));
		case "getHdrState":
			return (handled: true, result: BuildHdrStatePayload());
		case "setHdrState":
			return (handled: true, result: await SetHdrStateAsync(payload));
		case "setBrightness":
			return (handled: true, result: await SetBrightnessFastAsync(payload));
		case "setVolume":
			return (handled: true, result: await SetVolumeFastAsync(payload));
		case "setMute":
			return (handled: true, result: BroadcastSystemState(_systemController.SetMute(payload.GetProperty("muted").GetBoolean())));
		case "setPreferredOskMode":
			return (handled: true, result: SetPreferredOskMode(payload));
		case "setTdp":
			return (handled: true, result: await SetTdpAsync(payload));
		case "powerVerification":
			return (handled: true, result: ReadPowerVerification());
		case "performancePreference":
			return (handled: true, result: _systemController.InspectPerformancePreference());
		case "setPerformancePreference":
			return (handled: true, result: _systemController.SetPerformancePreference(payload.GetProperty("mode").GetString() ?? "auto"));
		case "powerConflict":
			return (handled: true, result: ReadPowerConflict());
		case "startPowerTest":
			return (handled: true, result: StartPowerTest(payload));
		case "readPowerTest":
			return (handled: true, result: ReadPowerTest(stop: false));
		case "stopPowerTest":
			return (handled: true, result: ReadPowerTest(stop: true, payload));
		case "setBatteryChargeLimit":
			return (handled: true, result: await SetBatteryChargeLimitAsync(payload));
		case "setAsusGpuMode":
			return (handled: true, result: await SetAsusGpuModeAsync(payload));
		case "setAsusGpuPower":
			return (handled: true, result: await SetAsusGpuPowerAsync(payload));
		case "saveAsusHotkeySettings":
			return (handled: true, result: await Task.Run(() => SaveAsusHotkeySettings(payload)));
		case "saveAsusExtraSettings":
			return (handled: true, result: SaveAsusExtraSettings(payload));
		case "saveLandscapeGuard":
			return (handled: true, result: SaveLandscapeGuard(payload));
		case "applyLandscapeCalibration":
			return (handled: true, result: await ApplyLandscapeCalibrationAsync(payload));
		case "listColorProfiles":
			return (handled: true, result: await Task.Run(() =>
			{
				ColorProfileListResult r = DisplayColorProfileService.ListProfiles();
				return (object)new { ok = r.Ok, displayName = r.DisplayName, activeProfile = r.ActiveProfile, targetId = r.TargetId, colorDirectory = r.ColorDirectory, profiles = r.Profiles, message = r.Message };
			}));
		case "setColorProfile":
			return (handled: true, result: await Task.Run(() =>
			{
				string? fileName = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("fileName", out JsonElement fnEl) && fnEl.ValueKind == JsonValueKind.String ? fnEl.GetString() : string.Empty;
				string? expectedTargetId = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("expectedTargetId", out JsonElement tidEl) && tidEl.ValueKind == JsonValueKind.String ? tidEl.GetString() : null;
				bool ok = DisplayColorProfileService.ApplyProfile(fileName, out string msg, expectedTargetId);
				ColorProfileListResult list = DisplayColorProfileService.ListProfiles();
				bool targetChanged = !ok && msg.Contains("主显示器已变化", StringComparison.Ordinal);
				return (object)new { ok, message = msg, targetChanged, displayName = list.DisplayName, activeProfile = list.ActiveProfile, targetId = list.TargetId, profiles = list.Profiles };
			}));
		case "importColorProfile":
		{
			string? expectedTargetId = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("expectedTargetId", out JsonElement tidEl) && tidEl.ValueKind == JsonValueKind.String ? tidEl.GetString() : null;
			string? pickedPath = _uiThread.Invoke(() =>
			{
				var dlg = new Microsoft.Win32.OpenFileDialog
				{
					Title = "选择要导入的屏幕校色文件",
					Filter = "ICC/ICM 校色文件 (*.icc;*.icm)|*.icc;*.icm|所有文件 (*.*)|*.*",
					CheckFileExists = true,
					Multiselect = false
				};
				return dlg.ShowDialog() == true ? dlg.FileName : null;
			});
			if (string.IsNullOrWhiteSpace(pickedPath))
			{
				return (handled: true, result: new { ok = false, cancelled = true });
			}
			return (handled: true, result: await Task.Run(() =>
			{
				bool ok = DisplayColorProfileService.ImportProfile(pickedPath, out string installedFile, out string msg, expectedTargetId);
				ColorProfileListResult list = DisplayColorProfileService.ListProfiles();
				bool targetChanged = !ok && msg.Contains("主显示器已变化", StringComparison.Ordinal);
				return (object)new { ok, fileName = installedFile, message = msg, targetChanged, displayName = list.DisplayName, activeProfile = list.ActiveProfile, targetId = list.TargetId, profiles = list.Profiles };
			}));
		}
		case "saveAiApiSettings":
			return (handled: true, result: await Task.Run(() => SaveAiApiSettings(payload)));
		case "getAiApiCopyPayload":
			return (handled: true, result: GetAiApiCopyPayload(payload));
		case "triggerAsusReboot":
		{
			string err;
			bool ok = AsusHardwareControlService.RequestSystemReboot(out err);
			return (handled: true, result: new { ok, message = ok ? "正在重启电脑以应用显示模式…" : ("重启失败：" + err) });
		}
		case "setExperienceMode":
			return (handled: true, result: SetExperienceMode(payload));
		case "setKeyboardLock":
			return (handled: true, result: SetKeyboardLock(payload));
		case "setTouchscreenLock":
			return (handled: true, result: SetTouchscreenLock(payload));
		case "setEdgeSwipeDisabled":
			return (handled: true, result: SetEdgeSwipeDisabled(payload));
		case "setSmartFpsTdp":
			return (handled: true, result: SetSmartFpsTdp(payload));
		case "getMemoryCleanStatus":
			return (handled: true, result: _memoryCleanTask.Read());
		case "memoryClean":
			return (handled: true, result: await _memoryCleanTask.RequestAsync());
		case "getLosslessScalingFallback":
			return (handled: true, result: await Task.Run(() => _losslessFallback.Read(LosslessField(payload, "gameId"))));
		case "setLosslessScalingFallback":
			return (handled: true, result: await SetLosslessFallbackAsync(payload));
		case "prepareLosslessScalingFallback":
			return (handled: true, result: await Task.Run(() => _losslessFallback.Prepare(LosslessField(payload, "gameId"))));
		case "launchLosslessScalingFallback":
			return (handled: true, result: await Task.Run(() => _losslessFallback.Launch(LosslessField(payload, "gameId"), LosslessField(payload, "token"))));
		case "setFanMode":
			return (handled: true, result: SetFanMode(payload));
		case "disableDeviceWake":
		case "restoreDeviceWake":
		case "listWakeDevices":
			if (mode != "console" || sender != _preferenceOwner)
			{
				return (handled: true, result: new
				{
					ok = false,
					message = "请从主窗口睡眠页操作。"
				});
			}
			return (handled: true, result: await Task.Run(() => WakeUnitCommand(method2, payload)).ConfigureAwait(continueOnCapturedContext: false));
		case "getBatteryHealthDetails":
			return (handled: true, result: await Task.Run(() => BuildBatteryHealthDetails(payload)).ConfigureAwait(continueOnCapturedContext: false));
		case "getDeviceSleepReport":
			return (handled: true, result: await ReadVisibleSleepReportAsync(mode, sender, payload, BuildDeviceSleepReport).ConfigureAwait(continueOnCapturedContext: false));
		case "saveDeviceResumeChoice":
			return (handled: true, result: SaveDeviceResumeChoices(payload));
		case "getSleepCenterState":
			return (handled: true, result: await ReadVisibleSleepReportAsync(mode, sender, payload, BuildSleepCenterState).ConfigureAwait(continueOnCapturedContext: false));
		case "saveSleepPolicy":
			return (handled: true, result: await Task.Run(() => SaveSleepPolicy(payload)).ConfigureAwait(continueOnCapturedContext: false));
		case "saveSleepPrefs":
			return (handled: true, result: SaveSleepPrefs(payload));
		case "triggerSleepNow":
			return (handled: true, result: await Task.Run(() => TriggerSleepNow()).ConfigureAwait(continueOnCapturedContext: false));
		case "setExternalFan":
			return (handled: true, result: SetExternalFan(payload));
		case "setFanRiseDelay":
			return (handled: true, result: SetFanRiseDelay(payload));
		case "calibrateFanRange":
		{
			JsonElement value;
			string action = (payload.TryGetProperty("action", out value) ? (value.GetString() ?? "") : "begin");
			JsonElement value2;
			string jobId = (payload.TryGetProperty("jobId", out value2) ? (value2.GetString() ?? "") : "");
			return (handled: true, result: await Task.Run(() => CalibrateFanRange(action, jobId)));
		}
		case "setIgpuClock":
			return (handled: true, result: SetIgpuClock(payload));
		case "openPawnIoDownload":
			return (handled: true, result: OpenPawnIoDownloadPage());
		case "relaunchAsAdmin":
			return (handled: true, result: RelaunchAsAdmin(payload));
		case "getJoyConStatus":
			return (handled: true, result: HandleGetJoyConStatus());
		case "scanJoyCons":
			return (handled: true, result: await Task.Run(() => HandleScanJoyCons()).ConfigureAwait(continueOnCapturedContext: false));
		case "pairJoyCon":
			return (handled: true, result: HandlePairJoyCon(payload));
		case "unpairJoyCon":
			return (handled: true, result: HandleUnpairJoyCon(payload));
		case "setJoyConSettings":
			return (handled: true, result: HandleSetJoyConSettings(payload));
		case "setJoyConAppRules":
			return (handled: true, result: HandleSetJoyConAppRules(payload));
		case "calibrateJoyConStick":
			return (handled: true, result: HandleCalibrateJoyConStick(payload));
		case "testJoyConRumble":
			return (handled: true, result: HandleTestJoyConRumble(payload));
		case "setJoyConBindings":
			return (handled: true, result: HandleSetJoyConBindings(payload));
		case "pickJoyConRuleExe":
			return (handled: true, result: HandlePickJoyConRuleExe());
		case "getJoyConRunningApps":
			return (handled: true, result: HandleGetJoyConRunningApps());
		case "getCpuPowerTuneStatus":
			return (handled: true, result: await Task.Run(() => HandleGetCpuPowerTuneStatus()).ConfigureAwait(continueOnCapturedContext: false));
		case "setCoreParking":
			return (handled: true, result: await Task.Run(() => HandleSetCoreParking(payload)).ConfigureAwait(continueOnCapturedContext: false));
		case "resetCoreParking":
			return (handled: true, result: await Task.Run(() => HandleResetCoreParking()).ConfigureAwait(continueOnCapturedContext: false));
		case "probeUndervolt":
			return (handled: true, result: await Task.Run(() => HandleProbeUndervolt()).ConfigureAwait(continueOnCapturedContext: false));
		case "applyUndervolt":
			return (handled: true, result: await Task.Run(() => HandleApplyUndervolt(payload)).ConfigureAwait(continueOnCapturedContext: false));
		case "resetUndervolt":
			return (handled: true, result: await Task.Run(() => HandleResetUndervolt()).ConfigureAwait(continueOnCapturedContext: false));
		case "setUndervoltBootPolicy":
			return (handled: true, result: HandleSetUndervoltBootPolicy(payload));
		case "appStoreGetStatus":
			return (handled: true, result: await Task.Run(() => EnsureAppDownloadService().GetStatus(_configState, payload.TryGetProperty("force", out var fVal) && fVal.ValueKind == JsonValueKind.True)).ConfigureAwait(continueOnCapturedContext: false));
		case "appStoreEnqueue":
			return (handled: true, result: HandleAppStoreEnqueue(payload));
		case "appStoreCancel":
			return (handled: true, result: EnsureAppDownloadService().Cancel(payload.TryGetProperty("id", out var cid) ? (cid.GetString() ?? "") : "", payload.TryGetProperty("taskId", out var ctid) && ctid.ValueKind == JsonValueKind.String ? ctid.GetString() : null));
		case "appStoreClearFinished":
			return (handled: true, result: EnsureAppDownloadService().ClearFinished());
		case "appStorePickDir":
			return (handled: true, result: await HandleAppStorePickDirAsync());
		case "appStoreOpenDir":
			return (handled: true, result: HandleAppStoreOpenDir());
		case "appStoreAddCustom":
			return (handled: true, result: HandleAppStoreAddCustom(payload));
		case "appStoreRemoveCustom":
			return (handled: true, result: HandleAppStoreRemoveCustom(payload));
		default:
			return (handled: false, result: null);
		}
	}

	private DeviceCapabilityProfile DetectCurrentDeviceProfile(SystemControlState sysState)
	{
		return DeviceProfileDetector.Detect(_systemController.DmiManufacturer, _systemController.DmiProductName, _systemController.DmiBaseboardProduct, string.IsNullOrWhiteSpace(sysState.GpuName) ? _systemController.GpuAdapterName : sysState.GpuName, IsGpdControllerConnectedLive(), sysState.HardwareService.EcReady);
	}

	private static string BuildRecommendedArch(DeviceCapabilityProfile profile)
	{
		if (profile.IsGpdWin5)
		{
			return "AMD Strix Halo · RDNA 3.5";
		}
		string text = (string.IsNullOrWhiteSpace(profile.ShortGpuName) ? "GPU" : profile.ShortGpuName);
		return profile.GpuVendor switch
		{
			"NVIDIA" => "NVIDIA · " + text, 
			"Intel" => "Intel · " + text, 
			"AMD" => "AMD · " + text, 
			_ => text, 
		};
	}

	private async Task<object> ExportMachinePreferenceBackupAsync(string id)
	{
		JsonElement jsonElement = JsonSerializer.SerializeToElement(_windowsTuning.ExportMachineReceipt(id));
		if (!jsonElement.TryGetProperty("ok", out var value) || value.ValueKind != JsonValueKind.True || !jsonElement.TryGetProperty("snapshot", out var record))
		{
			return jsonElement;
		}
		WebView2? ownerAtPreview = _preferenceOwner;
		long ownerVersion = _machineBackupOwnerGeneration;
		string? target = null;
		await _uiThread.InvokeAsync(delegate
		{
			if (ownerVersion != _machineBackupOwnerGeneration || ownerAtPreview != _preferenceOwner)
			{
				return;
			}
			Microsoft.Win32.SaveFileDialog saveFileDialog = new Microsoft.Win32.SaveFileDialog
			{
				Title = "导出此整机设置的原值备份",
				FileName = "MaxTool-整机原值-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
				Filter = "MaxTool 整机原值备份 (*.mtbackup)|*.mtbackup",
				DefaultExt = ".mtbackup",
				AddExtension = true,
				OverwritePrompt = true
			};
			using (QamDialogGuard.BeginScope())
			{
				Window? window = PickDialogOwner();
				if (((window == null) ? saveFileDialog.ShowDialog() : saveFileDialog.ShowDialog(window)).GetValueOrDefault())
				{
					target = saveFileDialog.FileName;
				}
			}
		});
		if (target == null)
		{
			return new
			{
				ok = false,
				canceled = true
			};
		}
		if (ownerVersion != _machineBackupOwnerGeneration || ownerAtPreview != _preferenceOwner || !string.Equals(Path.GetExtension(target), ".mtbackup", StringComparison.OrdinalIgnoreCase))
		{
			return new
			{
				ok = false,
				message = "保存窗口或格式无法确认，未导出。"
			};
		}
		string temp = Path.Combine(Path.GetDirectoryName(target) ?? throw new IOException("Missing path component."), $".MaxTool-{Guid.NewGuid():N}.tmp");
		bool owned = false;
		try
		{
			byte[] array = JsonSerializer.SerializeToUtf8Bytes(record, new JsonSerializerOptions
			{
				WriteIndented = true
			});
			FileStream file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
			try
			{
				owned = true;
				await file.WriteAsync(array);
				file.Flush(flushToDisk: true);
			}
			finally
			{
				if (file != null)
				{
					await file.DisposeAsync();
				}
			}
			if (ownerVersion != _machineBackupOwnerGeneration || ownerAtPreview != _preferenceOwner)
			{
				return new
				{
					ok = false,
					message = "主窗口已变化，未导出。"
				};
			}
			File.Move(temp, target, overwrite: false);
			owned = false;
			return new
			{
				ok = true,
				message = "已导出该项原值备份。此操作没有修改系统设置。"
			};
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
			return new
			{
				ok = false,
				message = "未能导出完整备份。请选择新的文件名和有写入权限的目录。"
			};
		}
		finally
		{
			if (owned)
			{
				try
				{
					File.Delete(temp);
				}
				catch (Exception ex2) when (((ex2 is IOException || ex2 is UnauthorizedAccessException) ? 1 : 0) != 0)
				{
				}
			}
		}
	}

	private async Task<object> ExportOptimizePresetAsync(string id)
	{
		string id2 = id;
		string? path = null;
		await _uiThread.InvokeAsync(delegate
		{
			Microsoft.Win32.SaveFileDialog saveFileDialog = new Microsoft.Win32.SaveFileDialog
			{
				Title = "导出优化配置",
				FileName = "MaxTool配置-" + DateTime.Now.ToString("yyyyMMdd") + ".mtcfg",
				Filter = "MaxTool 配置 (*.mtcfg)|*.mtcfg",
				DefaultExt = ".mtcfg",
				AddExtension = true,
				OverwritePrompt = true
			};
			using (QamDialogGuard.BeginScope())
			{
				Window? window = PickDialogOwner();
				if (((window != null) ? saveFileDialog.ShowDialog(window) : saveFileDialog.ShowDialog()).GetValueOrDefault())
				{
					path = saveFileDialog.FileName;
				}
			}
		});
		if (string.IsNullOrWhiteSpace(path))
		{
			return new
			{
				ok = false,
				canceled = true,
				message = "已取消导出"
			};
		}
		string target = path;
		if (!string.Equals(Path.GetExtension(target), ".mtcfg", StringComparison.OrdinalIgnoreCase))
		{
			return new
			{
				ok = false,
				message = "请选择 .mtcfg 配置文件。"
			};
		}
		return await Task.Run(() => _windowsTuning.ExportPreset(id2, target));
	}

	private async Task<object> ImportOptimizePresetAsync()
	{
		string? path = null;
		await _uiThread.InvokeAsync(delegate
		{
			Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
			{
				Title = "导入优化配置",
				Filter = "MaxTool 配置 (*.mtcfg;*.json)|*.mtcfg;*.json|所有文件 (*.*)|*.*",
				CheckFileExists = true,
				Multiselect = false
			};
			using (QamDialogGuard.BeginScope())
			{
				Window? window = PickDialogOwner();
				if (((window != null) ? openFileDialog.ShowDialog(window) : openFileDialog.ShowDialog()).GetValueOrDefault())
				{
					path = openFileDialog.FileName;
				}
			}
		});
		if (string.IsNullOrWhiteSpace(path))
		{
			return new
			{
				ok = false,
				canceled = true,
				message = "已取消导入"
			};
		}
		string source = path;
		return await Task.Run(() => _windowsTuning.ImportPreset(source));
	}

	private static Window? PickDialogOwner()
	{
		Window? window = null;
		WindowCollection? windowCollection = System.Windows.Application.Current?.Windows;
		if (windowCollection != null)
		{
			foreach (Window item in windowCollection)
			{
				if (item.IsVisible && item.IsActive)
				{
					return item;
				}
				if (window == null && item.IsVisible)
				{
					window = item;
				}
			}
		}
		return window;
	}

	private object SetExperienceMode(JsonElement payload)
	{
		JsonElement value;
		string text = ((payload.TryGetProperty("mode", out value) && value.ValueKind == JsonValueKind.String) ? ExperienceModePolicy.Normalize(value.GetString()) : "auto");
		_configState.ExperienceMode = text;
		ScheduleSaveSettings();
		string text2 = ExperienceModePolicy.Resolve(text, IsHandheldClass);
		RaiseNotice((text == "auto") ? ("自动模式 · " + ((text2 == "full") ? "完整硬件接管" : "桌面只读保护")) : ((text == "full") ? "完整硬件接管 · 允许功耗与可用温控控制" : "桌面只读模式 · 不写功耗与风扇"));
		return new
		{
			ok = true,
			experienceMode = text,
			resolvedMode = text2,
			handheld = IsHandheldClass,
			hardwareControlActive = HardwareControlActive
		};
	}

	private object BuildEnvironmentReport()
	{
		SystemControlState systemControlState = EnrichSystemState(_systemController.GetState());
		int num = 0;
		int screenHeight = 0;
		int screenDpi = 0;
		try
		{
			Screen? primaryScreen = Screen.PrimaryScreen;
			if (primaryScreen != null)
			{
				Rectangle bounds = primaryScreen.Bounds;
				num = bounds.Width;
				screenHeight = bounds.Height;
			}
		}
		catch
		{
		}
		if (num > 0)
		{
			try
			{
				using Graphics graphics = Graphics.FromHwnd(IntPtr.Zero);
				screenDpi = (int)Math.Round(graphics.DpiX);
			}
			catch
			{
				screenDpi = 96;
			}
		}
		bool gpdConnected = IsGpdControllerConnectedLive();
		string board = _systemController.DmiBaseboardProduct ?? string.Empty;
		string mfg = _systemController.DmiManufacturer ?? string.Empty;
		string prod = _systemController.DmiProductName ?? string.Empty;
		if (!gpdConnected && Environment.TickCount64 < 90000 && GpdBoardHardwareCatalog.Match(mfg, prod, board) != null
			&& Interlocked.CompareExchange(ref _gpdBootReprobeScheduled, 1, 0) == 0)
		{
			_ = Task.Run(async delegate
			{
				try
				{
					while (Environment.TickCount64 < 90000)
                    {
                        await Task.Delay((int)Math.Clamp(90000L-Environment.TickCount64, 1L, 4000L), _watchdogCts.Token).ConfigureAwait(false);
						if (IsGpdControllerConnectedLive())
						{
							object fresh = BuildEnvironmentReport();
							BroadcastEvent("environmentReportUpdated", fresh);
							BroadcastStateSnapshot();
							break;
						}
					}
				}
				catch
				{
				}
			});
		}
		return EnvironmentProbe.Build(new EnvironmentProbeInput
		{
			Elevated = Win32Interop.IsCurrentProcessElevated(),
			ServiceRunning = systemControlState.HardwareService.ServiceRunning,
			EcReady = systemControlState.HardwareService.EcReady,
			SmuReady = systemControlState.HardwareService.SmuReady,
			PawnIoInstalled = systemControlState.HardwareService.PawnIoInstalled,
			DmiBoard = (_systemController.DmiBaseboardProduct ?? string.Empty),
			PmTableVersion = systemControlState.HardwareService.PmTableVersion,
			Manufacturer = (_systemController.DmiManufacturer ?? string.Empty),
			ProductName = (_systemController.DmiProductName ?? string.Empty),
			GpuName = ((string.IsNullOrWhiteSpace(systemControlState.GpuName) ? _systemController.GpuAdapterName : systemControlState.GpuName) ?? string.Empty),
			CpuName = (systemControlState.CpuName ?? string.Empty),
			GpdDeviceConnected = gpdConnected,
			ScreenWidth = num,
			ScreenHeight = screenHeight,
			ScreenDpi = screenDpi
		});
	}

	private object BuildAudioMixerPayload()
	{
		List<AudioSessionItem> audioSessions = AudioSessionMixerService.GetAudioSessions((_activeRuntimeGame?.RunningPid).GetValueOrDefault());
		return new
		{
			ok = true,
			sessions = audioSessions.Select((AudioSessionItem x) => new
			{
				appId = x.AppId,
				selection = x.Selection,
				game = x.IsGame,
				controllable = x.Controllable,
				processName = x.ProcessName,
				displayName = x.DisplayName,
				volume = x.VolumePercent,
				muted = x.IsMuted,
				active = x.IsActive,
				system = x.IsSystemSounds
			}).ToList()
		};
	}

	private object BuildOptiCompatPayload(JsonElement payload)
	{
		string id = SaveStr(payload, "gameId");
		if (string.IsNullOrWhiteSpace(id))
		{
			return new
			{
				ok = true,
				matched = false
			};
		}
		GameDirectory gameDirectory = _gameDirectory;
		GameEntry[] array = gameDirectory.Entries.Where((GameEntry g) => string.Equals(g.Id, id, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		GameEntry? gameEntry = ((array.Length == 1) ? array[0] : ((array.Length == 0 && string.Equals(activeRuntimeGame?.Id, id, StringComparison.OrdinalIgnoreCase)) ? activeRuntimeGame : null));
		if (gameEntry == null)
		{
			return new
			{
				ok = true,
				matched = false
			};
		}
		OptiCompatAdvice optiCompatAdvice = OptiCompatCatalog.Inspect(gameEntry);
		return new
		{
			ok = true,
			matched = true,
			id = gameEntry.Id,
			scanRevision = gameDirectory.Revision,
			proxyDll = optiCompatAdvice.ProxyDll,
			status = optiCompatAdvice.Status,
			fgInput = optiCompatAdvice.FgInput,
			note = optiCompatAdvice.Note,
			checks = optiCompatAdvice.Checks,
			nextStep = optiCompatAdvice.NextStep
		};
	}

	private object DismissOptimizePreview(JsonElement payload)
	{
		_windowsTuning.DismissPreview(SaveStr(payload, "token"));
		return new
		{
			ok = true
		};
	}

	private object ExportAppearanceProfile()
	{
		lock (_saveGate)
		{
			return new
			{
				ok = true,
				text = LegacyAppearanceImport.ExportProfile(_configState)
			};
		}
	}

	private object PreviewLegacyAppearance(JsonElement payload)
	{
		lock (_saveGate)
		{
			InvalidateAppearancePreview();
			LegacyAppearancePreview legacyAppearancePreview;
			if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("profileText", out var value))
			{
				string? text = null;
				if (value.ValueKind == JsonValueKind.String)
				{
					try
					{
						text = value.GetString();
					}
					catch (Exception ex) when (((ex is InvalidOperationException || ex is FormatException) ? 1 : 0) != 0)
					{
					}
				}
				legacyAppearancePreview = _legacyAppearance.PreviewProfile(_configState, text);
			}
			else
			{
				legacyAppearancePreview = _legacyAppearance.Preview(_configState);
			}
			_legacyAppearanceToken = legacyAppearancePreview.Token;
			return new
			{
				ok = true,
				Status = legacyAppearancePreview.Status,
				SourceName = legacyAppearancePreview.SourceName,
				Changes = legacyAppearancePreview.Changes,
				Token = legacyAppearancePreview.Token
			};
		}
	}

	private void InvalidatePreferenceSession()
	{
		InvalidateAppearancePreview();
		_cpuAffinityOwnerToken = null;
		_machineBackupOwnerGeneration++;
		_windowsTuning.InvalidatePreviews();
	}

	private void InvalidateAppearancePreview()
	{
		_legacyAppearance.Dismiss(_legacyAppearanceToken);
		_legacyAppearanceToken = null;
	}

	private object DismissLegacyAppearance(JsonElement payload)
	{
		if (SaveStr(payload, "token") == _legacyAppearanceToken)
		{
			InvalidateAppearancePreview();
		}
		return new
		{
			ok = true
		};
	}

	private object ApplyLegacyAppearance(JsonElement payload)
	{
		string effectiveLanguage = EffectiveLanguage;
		LegacyAppearanceResult legacyAppearanceResult;
		lock (_saveGate)
		{
			string text = SaveStr(payload, "token");
			if (text != _legacyAppearanceToken)
			{
				return new
				{
					ok = false,
					status = "expired"
				};
			}
			_legacyAppearanceToken = null;
			legacyAppearanceResult = _legacyAppearance.Apply(_configState, text, delegate
			{
				_settingsStore.Save(_configState);
				CancelPendingSettingsSaveLocked();
			});
		}
		if (legacyAppearanceResult.Status == "applied")
		{
			NotifyWindowBackdropChanged();
			string effectiveLanguage2 = EffectiveLanguage;
			if (!string.Equals(effectiveLanguage, effectiveLanguage2, StringComparison.OrdinalIgnoreCase))
			{
				this.LanguageChanged?.Invoke(effectiveLanguage2);
			}
			BroadcastStateSnapshot();
		}
		return new
		{
			ok = (legacyAppearanceResult.Status == "applied"),
			Status = legacyAppearanceResult.Status,
			Changes = legacyAppearanceResult.Changes
		};
	}

	private static object SetAudioMixerVolume(JsonElement payload)
	{
		string text = ReadPayloadText(payload, "appId") ?? string.Empty;
		int value = 0;
		JsonElement value2;
		bool flag = !payload.TryGetProperty("volume", out value2) || !value2.TryGetInt32(out value);
		if (!flag)
		{
			flag = ((value < 0 || value > 100) ? true : false);
		}
		if (flag || !AudioSessionMixerService.SetAppVolume(text, ReadPayloadText(payload, "selection") ?? string.Empty, value))
		{
			return new
			{
				ok = false,
				error = "应用已退出、音频设备已切换，或未确认写入。请刷新列表。"
			};
		}
		return new
		{
			ok = true,
			appId = text,
			volume = value
		};
	}

	private static object SetAudioMixerMute(JsonElement payload)
	{
		string text = ReadPayloadText(payload, "appId") ?? string.Empty;
		JsonElement value;
		bool flag = !payload.TryGetProperty("muted", out value);
		if (!flag)
		{
			flag = (int)(value.ValueKind - 5) > 1;
		}
		if (flag || !AudioSessionMixerService.SetAppMuted(text, ReadPayloadText(payload, "selection") ?? string.Empty, value.GetBoolean()))
		{
			return new
			{
				ok = false,
				error = "应用已退出、音频设备已切换，或未确认写入。请刷新列表。"
			};
		}
		return new
		{
			ok = true,
			appId = text,
			muted = value.GetBoolean()
		};
	}

	private object BuildEgpuPayload()
	{
		QueueEgpuReadiness();
		EgpuReadinessTracker.Status egpuReadiness = GetEgpuReadiness();
		GpuProbeResult probe = _nvidiaGpu.Probe();
		(string Source, string Name) tuple = ReadActiveGpuIdentity();
		string item = tuple.Source;
		string item2 = tuple.Name;
		EgpuOffsetView egpuOffsetView = ReadEgpuOffsetView(egpuReadiness);
		List<object> curve = BuildEgpuCurvePoints(egpuReadiness);
		var autoDriver = ReadAutoDriverPreference();
		return new
		{
			backgroundCaption = NvidiaDriverControl.BackgroundCaption(),
			autoDriverEnabled = autoDriver.Enabled,
			autoDriverRevision = autoDriver.Revision,
			egpuReadiness = egpuReadiness,
			curve = curve,
			gpuSource = _configState.EgpuGpuSource,
			activeSource = item,
			activeName = item2,
			applyEnabled = _configState.EgpuApplyEnabled,
			voltCapMv = egpuOffsetView.VoltCapMv,
			coreOffsetMhz = egpuOffsetView.CoreOffsetMhz,
			memOffsetMhz = egpuOffsetView.MemOffsetMhz,
			memOffsetFromCard = egpuOffsetView.MemOffsetFromCard,
			coreOffsetFromCard = egpuOffsetView.CoreOffsetFromCard,
			voltCapFromCard = egpuOffsetView.VoltCapFromCard,
			liveMemOffsetMhz = egpuOffsetView.LiveMemOffsetMhz,
			memOffsetDiffersFromCard = egpuOffsetView.MemOffsetDiffersFromCard,
			liveCoreOffsetMhz = egpuOffsetView.LiveCoreOffsetMhz,
			coreOffsetDiffersFromCard = egpuOffsetView.CoreOffsetDiffersFromCard,
			liveVoltCapMv = egpuOffsetView.LiveVoltCapMv,
			voltCapDiffersFromCard = egpuOffsetView.VoltCapDiffersFromCard,
			probe = BuildEgpuProbePayload(probe)
		};
	}

	private (string Source, string Name) ReadActiveGpuIdentity()
	{
		return (Source: _systemController?.ActiveGpuSource ?? "igpu", Name: _systemController?.ActiveGpuName ?? string.Empty);
	}

	private EgpuOffsetView ReadEgpuOffsetView(EgpuReadinessTracker.Status readiness)
	{
		int egpuMemOffsetMhz = _configState.EgpuMemOffsetMhz;
		int egpuCoreOffsetMhz = _configState.EgpuCoreOffsetMhz;
		int egpuVoltCapMv = _configState.EgpuVoltCapMv;
		bool hasValue = readiness.Memory.Observed.HasValue;
		bool hasValue2 = readiness.Core.Observed.HasValue;
		bool flag = readiness.Voltage.Observed.HasValue;
		if (flag)
		{
			string state = readiness.Voltage.State;
			flag = ((state == "verified" || state == "mismatch") ? true : false);
		}
		bool flag2 = flag;
		int? observed = readiness.Memory.Observed;
		bool memOffsetDiffersFromCard = readiness.Memory.State == "mismatch";
		int? observed2 = readiness.Core.Observed;
		bool coreOffsetDiffersFromCard = readiness.Core.State == "mismatch";
		int? liveVoltCapMv = (flag2 ? readiness.Voltage.Observed : null);
		bool voltCapDiffersFromCard = readiness.Voltage.State == "mismatch";
		return new EgpuOffsetView(egpuMemOffsetMhz, egpuCoreOffsetMhz, egpuVoltCapMv, hasValue, hasValue2, flag2, observed, memOffsetDiffersFromCard, observed2, coreOffsetDiffersFromCard, liveVoltCapMv, voltCapDiffersFromCard);
	}

	private List<object> BuildEgpuCurvePoints(EgpuReadinessTracker.Status readiness)
	{
		List<object> list = new List<object>();
		if (readiness.Connection == "attached" && readiness.Target == "ready")
		{
			NvidiaTuningProbe nvidiaTuningProbe = _nvidiaTuner.Probe();
			if (nvidiaTuningProbe.CurveReadable && nvidiaTuningProbe.AdapterGeneration == _nvidiaTuner.AttachmentGeneration)
			{
				for (int i = 0; i < nvidiaTuningProbe.Curve.Count; i++)
				{
					int num = ((i < nvidiaTuningProbe.DeltasKhz.Length) ? nvidiaTuningProbe.DeltasKhz[i] : 0);
					list.Add(new
					{
						mv = nvidiaTuningProbe.Curve[i].Mv,
						stockMhz = Math.Round((double)nvidiaTuningProbe.Curve[i].Mhz - (double)num / 1000.0, 1),
						effectiveMhz = nvidiaTuningProbe.Curve[i].Mhz
					});
				}
			}
		}
		return list;
	}

	private static object BuildEgpuProbePayload(GpuProbeResult probe)
	{
		return new
		{
			detected = probe.Detected,
			driverLoaded = probe.DriverLoaded,
			driverVersion = probe.DriverVersion,
			deviceText = probe.DeviceText,
			linkText = probe.LinkText,
			driverText = probe.DriverText,
			statusText = probe.StatusText,
			badgeKind = probe.BadgeKind,
			nvmlReady = probe.NvmlReady,
			nvmlError = probe.NvmlError,
			smiPath = probe.SmiPath,
			notes = probe.Notes,
			gpus = probe.Gpus.Select((NvidiaGpuInfo gpu) => new
			{
				index = gpu.Index,
				name = gpu.Name,
				busId = gpu.BusId,
				linkText = gpu.LinkText,
				externalGuess = gpu.ExternalGuess,
				memoryTotalMb = gpu.MemoryTotalMb,
				driverVersion = gpu.DriverVersion
			})
		};
	}

	private List<EgpuPlanRecord> LoadEgpuPlans()
	{
		lock (_egpuPlanLock)
		{
			try
			{
				string egpuPlanLibraryPath = EgpuPlanLibraryPath;
				if (!File.Exists(egpuPlanLibraryPath))
				{
					return new List<EgpuPlanRecord>();
				}
				return JsonSerializer.Deserialize<List<EgpuPlanRecord>>(File.ReadAllText(egpuPlanLibraryPath)) ?? new List<EgpuPlanRecord>();
			}
			catch (Exception ex)
			{
				LogDiag("egpu plan library load failed: " + ex.Message);
				return new List<EgpuPlanRecord>();
			}
		}
	}

	private void SaveEgpuPlans(List<EgpuPlanRecord> list)
	{
		lock (_egpuPlanLock)
		{
			try
			{
				File.WriteAllText(EgpuPlanLibraryPath, JsonSerializer.Serialize(list, new JsonSerializerOptions
				{
					WriteIndented = true
				}));
			}
			catch (Exception ex)
			{
				LogDiag("egpu plan library save failed: " + ex.Message);
			}
		}
	}

	private static int ReadPayloadInt(JsonElement payload, string name, int fallback)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value))
		{
			return fallback;
		}
		switch (value.ValueKind)
		{
		case JsonValueKind.Number:
			return (int)Math.Round(value.GetDouble());
		case JsonValueKind.String:
		{
			if (int.TryParse(value.GetString(), out var result))
			{
				return result;
			}
			break;
		}
		}
		return fallback;
	}

	private static double ReadPayloadDouble(JsonElement payload, string name, double fallback)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value))
		{
			return fallback;
		}
		switch (value.ValueKind)
		{
		case JsonValueKind.Number:
			return value.GetDouble();
		case JsonValueKind.String:
		{
			if (double.TryParse(value.GetString(), out var result))
			{
				return result;
			}
			break;
		}
		}
		return fallback;
	}

	private static string ReadPayloadString(JsonElement payload, string name)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value))
		{
			return string.Empty;
		}
		if (value.ValueKind != JsonValueKind.String)
		{
			return string.Empty;
		}
		return value.GetString() ?? string.Empty;
	}

	private static List<int>? ReadPayloadIntList(JsonElement payload, string name)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
		{
			return null;
		}
		List<int> list = new List<int>();
		foreach (JsonElement item in value.EnumerateArray())
		{
			int result;
			if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var value2))
			{
				list.Add(value2);
			}
			else if (item.ValueKind == JsonValueKind.String && int.TryParse(item.GetString(), out result))
			{
				list.Add(result);
			}
		}
		if (list.Count <= 0)
		{
			return null;
		}
		return list;
	}

	private static double FrequencyAtMv(IReadOnlyList<(int Mv, int Mhz)> curve, int mv)
	{
		if (curve.Count == 0)
		{
			return 0.0;
		}
		(int, int) tuple = curve[0];
		foreach (var item in curve)
		{
			if (item.Mv <= mv)
			{
				tuple = item;
				continue;
			}
			break;
		}
		return tuple.Item2;
	}

	private object BuildEgpuSearchStartPayload(JsonElement payload)
	{
		if (!TryGetEgpuWriteTarget(payload, out EgpuTarget target, out string message))
		{
			return new
			{
				ok = false,
				message = message
			};
		}
		if (!_nvidiaGpu.Probe().Detected)
		{
			return new
			{
				started = false,
				message = "未检测到 NVIDIA 独显，请检查显卡连接后重试"
			};
		}
		string text = ReadPayloadString(payload, "preset");
		int num = ReadPayloadInt(payload, "marginMhz", 30);
		List<int>? list = ReadPayloadIntList(payload, "anchors");
		string text2 = EgpuSearchService.ResolveWorkerPath();
		if (!File.Exists(text2))
		{
			string text3 = Path.GetDirectoryName(text2) ?? MaxToolPaths.ResolveAppDataRoot();
			try
			{
				Directory.CreateDirectory(text3);
			}
			catch
			{
			}
			LogDiag("egpu-search-start: missing worker [" + text2 + "]");
			return new
			{
				started = false,
				missingComponent = "rtxaco",
				installDir = text3,
				message = "未找到独显调压搜索组件 RtxAutoCurveOptimizer.App.exe，已打开 tools\\rtxaco 目录，请放入文件后重试"
			};
		}
		if (NvidiaNvApi.EnumerateGpus().Length != 1 || !TryGetEgpuWriteTarget(payload, out EgpuTarget target2, out string _) || target2.Identity != target.Identity || target2.Generation != target.Generation)
		{
			return new
			{
				ok = false,
				message = "显卡身份或目标通道不明确，未开始搜索"
			};
		}
		var (flag, text4, snapshot) = _egpuSearch.Start(text, num, list);
		LogDiag($"egpu-search-start: preset={text} margin={num} anchors={((list == null) ? "-" : string.Join("/", list))} ok={flag} msg={text4}");
		return new
		{
			started = flag,
			message = text4,
			snapshot = snapshot
		};
	}

	private object BuildEgpuSearchCancelPayload()
	{
		var (flag, text, snapshot) = _egpuSearch.Cancel();
		LogDiag($"egpu-search-cancel: ok={flag} msg={text}");
		return new
		{
			ok = flag,
			message = text,
			snapshot = snapshot
		};
	}

	private object BuildEgpuSearchStatusPayload()
	{
		return new
		{
			snapshot = _egpuSearch.Snapshot
		};
	}

	private void FeedEgpuSearchTemperature()
	{
		if (!_egpuSearch.IsRunning)
		{
			return;
		}
		try
		{
			List<NvidiaGpuSensors> list = _nvidiaGpu.ReadSensors();
			if (list.Count != 0)
			{
				NvidiaGpuSensors nvidiaGpuSensors = list[0];
				_egpuSearch.UpdateTemperature((nvidiaGpuSensors.Ok && nvidiaGpuSensors.TempC > 0) ? new int?(nvidiaGpuSensors.TempC) : null);
			}
		}
		catch
		{
		}
	}

	private void PersistEgpuSearchPlans(EgpuSearchSnapshot snapshot)
	{
		try
		{
			if (!string.Equals(snapshot.Result, "completed", StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			List<EgpuPlanRecord> list = LoadEgpuPlans();
			string createdAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
			int num = 0;
			foreach (EgpuProposal plan in snapshot.Plans)
			{
				if (!plan.Validated)
				{
					continue;
				}
				string id = snapshot.SessionId + "-" + plan.Proposal;
				if (!list.Any((EgpuPlanRecord x) => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)))
				{
					list.Add(new EgpuPlanRecord
					{
						Id = id,
						Label = EgpuProposalLabel(plan.Proposal),
						Proposal = plan.Proposal,
						CapMv = plan.CapMv,
						CapMhz = plan.CapMhz,
						PerfPercent = plan.PerfPercent,
						CreatedAt = createdAt
					});
					num++;
				}
			}
			if (num > 0)
			{
				SaveEgpuPlans(list);
			}
			LogDiag($"egpu-search-persist: session={snapshot.SessionId} added={num} total={list.Count}");
		}
		catch (Exception ex)
		{
			LogDiag("egpu-search-persist failed: " + ex.GetType().Name + ": " + ex.Message);
		}
	}

	private static string EgpuProposalLabel(string proposal)
	{
		return proposal switch
		{
			"Efficient" => "Efficient 均衡", 
			"MaxEfficiency" => "Max efficiency 极致省电", 
			"Performance" => "Performance 性能", 
			_ => proposal, 
		};
	}

	private object BuildEgpuApplyManualPayload(JsonElement payload)
	{
		if (!TryGetEgpuWriteTarget(payload, out EgpuTarget target, out string message))
		{
			return new
			{
				ok = false,
				message = message
			};
		}
		if (_egpuSearch.IsRunning)
		{
			return new
			{
				ok = false,
				message = "搜索进行中，先停止再写入"
			};
		}
		int num = ReadPayloadInt(payload, "capMv", _configState.EgpuVoltCapMv);
		int num2 = ReadPayloadInt(payload, "coreOffsetMhz", _configState.EgpuCoreOffsetMhz);
		int num3 = ReadPayloadInt(payload, "memOffsetMhz", _configState.EgpuMemOffsetMhz);
		NvidiaTuningResult nvidiaTuningResult = _nvidiaTuner.Apply(null, num2, num3, num, target.Identity, target.Generation);
		if (nvidiaTuningResult.Ok)
		{
			_configState.EgpuVoltCapMv = num;
			_configState.EgpuCoreOffsetMhz = num2;
			_configState.EgpuMemOffsetMhz = num3;
			_configState.EgpuCurvePoints = string.Empty;
			_configState.EgpuApplyEnabled = true;
			RecordEgpuAppliedIntent(num, num2, num3, nvidiaTuningResult);
			ScheduleSaveSettings();
		}
		LogDiag($"egpu-apply-manual: cap={num} core={num2} mem={num3} ok={nvidiaTuningResult.Ok} msg={nvidiaTuningResult.Message}");
		return new
		{
			ok = nvidiaTuningResult.Ok,
			message = nvidiaTuningResult.Message,
			verified = nvidiaTuningResult.Verified,
			rolledBack = nvidiaTuningResult.RolledBack
		};
	}

	private object BuildEgpuPlanApplyPayload(JsonElement payload)
	{
		if (!TryGetEgpuWriteTarget(payload, out EgpuTarget target, out string message))
		{
			return new
			{
				ok = false,
				message = message
			};
		}
		if (_egpuSearch.IsRunning)
		{
			return new
			{
				ok = false,
				message = "搜索进行中，先停止再写入"
			};
		}
		int num = ReadPayloadInt(payload, "capMv", 0);
		double num2 = ReadPayloadDouble(payload, "capMhz", 0.0);
		int num3 = ReadPayloadInt(payload, "memOffsetMhz", _configState.EgpuMemOffsetMhz);
		if (num <= 0 || num2 <= 0.0)
		{
			return new
			{
				ok = false,
				message = "方案参数不完整"
			};
		}
		NvidiaTuningProbe nvidiaTuningProbe = _nvidiaTuner.Probe();
		if (!nvidiaTuningProbe.CurveReadable || nvidiaTuningProbe.Curve.Count == 0)
		{
			return new
			{
				ok = false,
				message = ((nvidiaTuningProbe.ErrorText.Length > 0) ? nvidiaTuningProbe.ErrorText : "曲线不可读，拒绝写入")
			};
		}
		List<(int, int)> list = new List<(int, int)>(nvidiaTuningProbe.Curve.Count);
		for (int i = 0; i < nvidiaTuningProbe.Curve.Count; i++)
		{
			double num4 = ((i < nvidiaTuningProbe.DeltasKhz.Length) ? ((double)nvidiaTuningProbe.DeltasKhz[i] / 1000.0) : 0.0);
			list.Add((nvidiaTuningProbe.Curve[i].Mv, (int)Math.Round((double)nvidiaTuningProbe.Curve[i].Mhz - num4)));
		}
		double num5 = FrequencyAtMv(list, num);
		int num6 = (int)Math.Round(num2 - num5);
		NvidiaTuningResult nvidiaTuningResult = _nvidiaTuner.Apply(null, num6, num3, num, target.Identity, target.Generation);
		if (nvidiaTuningResult.Ok)
		{
			_configState.EgpuVoltCapMv = num;
			_configState.EgpuCoreOffsetMhz = num6;
			_configState.EgpuMemOffsetMhz = num3;
			_configState.EgpuCurvePoints = string.Empty;
			_configState.EgpuApplyEnabled = true;
			RecordEgpuAppliedIntent(num, num6, num3, nvidiaTuningResult);
			ScheduleSaveSettings();
		}
		LogDiag($"egpu-plan-apply: cap={num} capMhz={num2} coreOffset={num6} ok={nvidiaTuningResult.Ok} msg={nvidiaTuningResult.Message}");
		return new
		{
			ok = nvidiaTuningResult.Ok,
			message = nvidiaTuningResult.Message,
			verified = nvidiaTuningResult.Verified,
			rolledBack = nvidiaTuningResult.RolledBack,
			coreOffsetMhz = num6
		};
	}

	private object BuildEgpuRestoreStockPayload(JsonElement payload)
	{
		if (!TryGetEgpuWriteTarget(payload, out EgpuTarget target, out string message))
		{
			return new
			{
				ok = false,
				message = message
			};
		}
		if (_egpuSearch.IsRunning)
		{
			return new
			{
				ok = false,
				message = "搜索进行中，先停止再还原"
			};
		}
		NvidiaTuningResult nvidiaTuningResult = _nvidiaTuner.Revert(target.Identity, target.Generation);
		if (nvidiaTuningResult.Ok)
		{
			_configState.EgpuVoltCapMv = 0;
			_configState.EgpuCoreOffsetMhz = 0;
			_configState.EgpuMemOffsetMhz = 0;
			_configState.EgpuCurvePoints = string.Empty;
			_configState.EgpuApplyEnabled = false;
			ClearEgpuAppliedIntent();
			ScheduleSaveSettings();
		}
		LogDiag($"egpu-restore-stock: ok={nvidiaTuningResult.Ok} msg={nvidiaTuningResult.Message}");
		return new
		{
			ok = nvidiaTuningResult.Ok,
			message = nvidiaTuningResult.Message,
			verified = nvidiaTuningResult.Verified
		};
	}

	private object BuildEgpuPlanListPayload()
	{
		List<EgpuPlanRecord> library = LoadEgpuPlans();
		return new
		{
			plans = _egpuSearch.Snapshot.Plans,
			library = library
		};
	}

	private object BuildEgpuPlanAddPayload(JsonElement payload)
	{
		EgpuPlanRecord egpuPlanRecord = new EgpuPlanRecord
		{
			Id = Guid.NewGuid().ToString("N").Substring(0, 12),
			Label = ReadPayloadString(payload, "label"),
			Proposal = ReadPayloadString(payload, "proposal"),
			CapMv = ReadPayloadInt(payload, "capMv", 0),
			CapMhz = ReadPayloadDouble(payload, "capMhz", 0.0),
			PerfPercent = ReadPayloadDouble(payload, "perfPercent", 0.0),
			CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm")
		};
		if (string.IsNullOrWhiteSpace(egpuPlanRecord.Label))
		{
			egpuPlanRecord.Label = (string.IsNullOrWhiteSpace(egpuPlanRecord.Proposal) ? "未命名方案" : egpuPlanRecord.Proposal);
		}
		List<EgpuPlanRecord> list = LoadEgpuPlans();
		list.Add(egpuPlanRecord);
		SaveEgpuPlans(list);
		return new
		{
			ok = true,
			id = egpuPlanRecord.Id,
			library = list
		};
	}

	private object BuildEgpuPlanDeletePayload(JsonElement payload)
	{
		string id = ReadPayloadString(payload, "id");
		List<EgpuPlanRecord> list = LoadEgpuPlans();
		int num = list.RemoveAll((EgpuPlanRecord x) => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
		SaveEgpuPlans(list);
		return new
		{
			ok = (num > 0),
			library = list
		};
	}

	private object BuildEgpuLibraryApplyPayload(JsonElement payload)
	{
		string id = ReadPayloadString(payload, "id");
		EgpuPlanRecord? egpuPlanRecord = LoadEgpuPlans().FirstOrDefault((EgpuPlanRecord x) => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
		if (egpuPlanRecord == null)
		{
			return new
			{
				ok = false,
				message = "方案库记录不存在"
			};
		}
		JsonElement value;
		long value2;
		JsonElement payload2 = JsonSerializer.SerializeToElement(new
		{
			capMv = egpuPlanRecord.CapMv,
			capMhz = egpuPlanRecord.CapMhz,
			memOffsetMhz = _configState.EgpuMemOffsetMhz,
			egpuEpoch = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("egpuEpoch", out value) && value.TryGetInt64(out value2)) ? new long?(value2) : null)
		});
		return BuildEgpuPlanApplyPayload(payload2);
	}

	private (bool Enabled, long Revision) ReadAutoDriverPreference()
	{
		lock (_saveGate)
		{
			return (_configState.NvidiaAutoPauseWhenNoEgpu, _autoDriverRevision);
		}
	}

	private (bool Ok, bool Enabled, long Revision, string Message) SaveAutoDriverPreference(JsonElement payload)
	{
		lock (_saveGate)
		{
			bool previous = _configState.NvidiaAutoPauseWhenNoEgpu;
			bool previousAlias = _configState.EgpuAutoDriverEnabled;
			if (IsVerifyOrCaptureCliRun || _watchdogCts.IsCancellationRequested || payload.ValueKind != JsonValueKind.Object ||
				!payload.TryGetProperty("enabled", out var value) || (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False))
				return (false, previous, _autoDriverRevision, "设置未保存，原设置保留");
			bool enabled = value.GetBoolean();
			try
			{
				_configState.NvidiaAutoPauseWhenNoEgpu = enabled;
				_configState.EgpuAutoDriverEnabled = enabled;
				PersistSettingsNow();
				if (previous != enabled || previousAlias != enabled) _autoDriverRevision++;
			}
			catch (Exception ex)
			{
				_configState.NvidiaAutoPauseWhenNoEgpu = previous;
				_configState.EgpuAutoDriverEnabled = previousAlias;
				LogDiag("egpu auto driver settings save failed: " + ex.GetType().Name);
				return (false, previous, _autoDriverRevision, "设置没有保存，原设置保留");
			}
			return (true, enabled, _autoDriverRevision, "设置已保存，后台服务状态另行确认");
		}
	}

	internal async Task<string> ReconcileAutoDriverPreferenceAsync(string reason, Func<bool>? stillWanted = null)
	{
		await _autoDriverReconcileGate.WaitAsync().ConfigureAwait(false);
		try
		{
			while (!_watchdogCts.IsCancellationRequested && (stillWanted?.Invoke() ?? true))
			{
				var current = ReadAutoDriverPreference();
				bool StillCurrent() => !_watchdogCts.IsCancellationRequested && (stillWanted?.Invoke() ?? true) && ReadAutoDriverPreference() == current;
				string action = await NvidiaDriverControl.ReconcileAsync(current.Enabled,
					current.Enabled ? reason : "setting-off", BlockDriverPause, stillCurrent: StillCurrent).ConfigureAwait(false);
				if (StillCurrent()) return action;
			}
			return string.Empty;
		}
		catch (Exception ex)
		{
			LogDiag("egpu driver reconcile: " + ex.GetType().Name);
			return string.Empty;
		}
		finally { _autoDriverReconcileGate.Release(); }
	}

	private object BuildSetEgpuAutoDriverPayload(JsonElement payload)
	{
		var saved = SaveAutoDriverPreference(payload);
		if (saved.Ok)
		{
			LogDiag($"egpu-auto-driver: enabled={saved.Enabled} revision={saved.Revision}");
			Interlocked.Exchange(ref _dockDue, 0L);
			_ = Task.Run(() => ReconcileAutoDriverPreferenceAsync("egpu-toggle"));
		}
		return new
		{
			ok = saved.Ok,
			autoDriverEnabled = saved.Enabled,
			autoDriverRevision = saved.Revision,
			message = saved.Message
		};
	}

	private object BuildEgpuSensorsPayload()
	{
		EgpuReadinessTracker.Status egpuReadiness = GetEgpuReadiness();
		EgpuTarget? egpuTarget = Volatile.Read(ref _egpuUiObservedTarget);
		if (!egpuReadiness.IdentityVerified || egpuReadiness.Target != "ready" || egpuTarget == null || egpuTarget.Epoch != egpuReadiness.Epoch)
		{
			QueueEgpuReadiness();
		}
		EgpuPanelReading? egpuPanelReading = ((egpuReadiness.IdentityVerified && egpuReadiness.Target == "ready" && egpuTarget?.Epoch == egpuReadiness.Epoch) ? EgpuPanelReading.Select(_nvidiaGpu.ReadSensors(identifyAdapters: true), egpuTarget.Identity) : null);
		if (egpuTarget != Volatile.Read(ref _egpuUiObservedTarget) || egpuReadiness.Epoch != GetEgpuReadiness().Epoch)
		{
			egpuPanelReading = null;
		}
		return new
		{
			available = (egpuPanelReading != null),
			epoch = egpuReadiness.Epoch,
			index = (egpuPanelReading?.Index ?? (-1)),
			telemetry = egpuPanelReading
		};
	}

	private object BuildEgpuTuningProbePayload()
	{
		QueueEgpuReadiness();
		EgpuReadinessTracker.Status egpuReadiness = GetEgpuReadiness();
		NvidiaTuningProbe nvidiaTuningProbe = _nvidiaTuner.Probe();
		bool flag = egpuReadiness.Connection == "attached" && egpuReadiness.Target == "ready" && nvidiaTuningProbe.AdapterGeneration == _nvidiaTuner.AttachmentGeneration;
		bool ok = flag && nvidiaTuningProbe.CurveReadable;
		bool nvApiAvailable = nvidiaTuningProbe.NvApiAvailable;
		string gpuName = nvidiaTuningProbe.GpuName;
		uint? architecture = nvidiaTuningProbe.Architecture;
		int anchorCount = nvidiaTuningProbe.AnchorCount;
		bool curveReadable = nvidiaTuningProbe.CurveReadable;
		string statusText = nvidiaTuningProbe.StatusText;
		string errorText = nvidiaTuningProbe.ErrorText;
		IList list2;
		if (!flag)
		{
			IList list = new List<(int, int)>();
			list2 = list;
		}
		else
		{
			IList list = nvidiaTuningProbe.Curve;
			list2 = list;
		}
		return new
		{
			egpuReadiness = egpuReadiness,
			ok = ok,
			nvapiAvailable = nvApiAvailable,
			gpuName = gpuName,
			architecture = architecture,
			anchors = anchorCount,
			curveReadable = curveReadable,
			statusText = statusText,
			errorText = errorText,
			curve = ((IEnumerable<(int, int)>)list2).Select(((int Mv, int Mhz) point) => new
			{
				mv = point.Mv,
				mhz = point.Mhz
			}),
			deltas = (flag ? nvidiaTuningProbe.DeltasKhz : Array.Empty<int>()),
			coreOffsetMhz = _configState.EgpuCoreOffsetMhz,
			memOffsetMhz = _configState.EgpuMemOffsetMhz,
			voltCapMv = _configState.EgpuVoltCapMv
		};
	}

	private object BuildEgpuApplyPayload(JsonElement payload)
	{
		if (!TryGetEgpuWriteTarget(payload, out EgpuTarget target, out string message))
		{
			return new
			{
				ok = false,
				message = message
			};
		}
		EgpuApplyValues values = ReadEgpuApplyValues(payload);
		List<(int, int)>? curve = ReadEgpuCurvePoints(payload);
        if (payload.TryGetProperty("curve",out var points) && (curve == null || points.GetArrayLength()!=curve.Count))
            return new {ok=false,message="曲线数据不完整，未应用"};
		NvidiaTuningResult nvidiaTuningResult = _nvidiaTuner.Apply(curve, values.CoreOffsetMhz, values.MemOffsetMhz, values.VoltCapMv, target.Identity, target.Generation);
		if (nvidiaTuningResult.Ok)
		{
			PersistEgpuApplyResult(values, nvidiaTuningResult, curve);
		}
		return new
		{
			ok = nvidiaTuningResult.Ok,
			verified = nvidiaTuningResult.Verified,
			rolledBack = nvidiaTuningResult.RolledBack,
			message = nvidiaTuningResult.Message,
			coreOffsetMhz = nvidiaTuningResult.GraphicsDeltaKhz,
			memOffsetMhz = nvidiaTuningResult.MemoryDeltaKhz,
			voltCapMv = values.VoltCapMv,
			applied = nvidiaTuningResult.AppliedDeltasKhz
		};
	}

	private EgpuApplyValues ReadEgpuApplyValues(JsonElement payload)
	{
		JsonElement value;
		int coreOffsetMhz = (payload.TryGetProperty("coreOffsetMhz", out value) ? Math.Clamp(value.GetInt32(), -1500, 1500) : _configState.EgpuCoreOffsetMhz);
		JsonElement value2;
		int memOffsetMhz = (payload.TryGetProperty("memOffsetMhz", out value2) ? Math.Clamp(value2.GetInt32(), -1000, 3000) : _configState.EgpuMemOffsetMhz);
		JsonElement value3;
		int voltCapMv = ((!payload.TryGetProperty("voltCapMv", out value3)) ? _configState.EgpuVoltCapMv : ((value3.GetInt32() > 0) ? Math.Clamp(value3.GetInt32(), 300, 1300) : 0));
		return new EgpuApplyValues(coreOffsetMhz, memOffsetMhz, voltCapMv);
	}

	private static List<(int Mv, int Mhz)>? ReadEgpuCurvePoints(JsonElement payload)
	{
		if (!payload.TryGetProperty("curve", out var value) || value.ValueKind != JsonValueKind.Array)
		{
			return null;
		}
		List<(int, int)> list = new List<(int, int)>();
		foreach (JsonElement item in value.EnumerateArray())
		{
			if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("mv", out var value2) && item.TryGetProperty("mhz", out var value3))
			{
				int @int = value2.GetInt32();
				int int2 = value3.GetInt32();
				if (@int >= 300 && @int <= 1300 && int2 >= 100 && int2 <= 4000)
				{
					list.Add((@int, int2));
				}
			}
		}
		if (list.Count <= 1)
		{
			return null;
		}
		return list.OrderBy<(int, int), int>(((int Mv, int Mhz) item) => item.Mv).ToList();
	}

	private static string SerializeEgpuCurvePoints(IReadOnlyList<(int Mv, int Mhz)>? curve)
	{
		if (curve == null || curve.Count <= 1)
		{
			return string.Empty;
		}
		return string.Join(";", curve.Select(((int Mv, int Mhz) p) => FormattableString.Invariant($"{p.Mv}:{p.Mhz}")));
	}

	private static List<(int Mv, int Mhz)>? ParseEgpuCurvePoints(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return null;
		}
		List<(int Mv, int Mhz)> list = new List<(int Mv, int Mhz)>();
		string[] parts = raw.Split(';', StringSplitOptions.RemoveEmptyEntries);
		foreach (string part in parts)
		{
			int colon = part.IndexOf(':');
			if (colon > 0 && int.TryParse(part.AsSpan(0, colon), out int mv) && int.TryParse(part.AsSpan(colon + 1), out int mhz)
				&& mv >= 300 && mv <= 1300 && mhz >= 100 && mhz <= 4000)
			{
				list.Add((mv, mhz));
			}
		}
		return list.Count > 1 ? list.OrderBy(p => p.Mv).ToList() : null;
	}

	private void PersistEgpuApplyResult(EgpuApplyValues values, NvidiaTuningResult result, IReadOnlyList<(int Mv, int Mhz)>? curve = null)
	{
		_configState.EgpuCoreOffsetMhz = values.CoreOffsetMhz;
		_configState.EgpuMemOffsetMhz = values.MemOffsetMhz;
		_configState.EgpuVoltCapMv = values.VoltCapMv;
		_configState.EgpuCurvePoints = SerializeEgpuCurvePoints(curve);
		_configState.EgpuApplyEnabled = true;
		RecordEgpuAppliedIntent(values.VoltCapMv, values.CoreOffsetMhz, values.MemOffsetMhz, result);
		ScheduleSaveSettings();
	}

	private object BuildEgpuRevertPayload(JsonElement payload)
	{
		if (!TryGetEgpuWriteTarget(payload, out EgpuTarget target, out string message))
		{
			return new
			{
				ok = false,
				message = message
			};
		}
		NvidiaTuningResult nvidiaTuningResult = _nvidiaTuner.Revert(target.Identity, target.Generation);
		if (nvidiaTuningResult.Ok)
		{
			_configState.EgpuVoltCapMv = 0;
			_configState.EgpuCoreOffsetMhz = 0;
			_configState.EgpuMemOffsetMhz = 0;
			_configState.EgpuCurvePoints = string.Empty;
			_configState.EgpuApplyEnabled = false;
			ClearEgpuAppliedIntent();
			ScheduleSaveSettings();
		}
		return new
		{
			ok = nvidiaTuningResult.Ok,
			verified = nvidiaTuningResult.Verified,
			message = nvidiaTuningResult.Message
		};
	}

	private void RecordEgpuAppliedIntent(int voltCapMv, int coreOffsetMhz, int memOffsetMhz, NvidiaTuningResult verification)
	{
		lock (_saveGate)
		{
			string text = verification.VerifiedAdapterIdentity ?? string.Empty;
			string egpuIntentOriginalStockFingerprint = EgpuReadinessTracker.PreserveOriginalStockFingerprint(_configState.EgpuIntentAdapterIdentity, _configState.EgpuIntentOriginalStockFingerprint, text, verification.OriginalStockFingerprint);
			Interlocked.Increment(ref _restoreTicket);
			_configState.EgpuAnchorVoltages = verification.AnchorVoltages.ToArray();
            _configState.EgpuVerifiedDeltasKhz = verification.AppliedDeltasKhz.ToArray();
			_configState.EgpuCustomRestoreBlocked = false;
			if (_configState.EgpuAutoReapplyOnReconnect)
			{
				_configState.EgpuBoundAutoRestoreAccepted = true;
			}
			Interlocked.Exchange(ref _deferredGameRestore, 0);
			Interlocked.Exchange(ref _deferredGlobalDrsRestore, 0);
			Volatile.Write(ref _egpuAutoRestoreNotice, "already-matches");
			_configState.EgpuHasAppliedIntent = true;
			_configState.EgpuIntentVoltCapMv = voltCapMv;
			_configState.EgpuIntentCoreOffsetMhz = coreOffsetMhz;
			_configState.EgpuIntentMemOffsetMhz = memOffsetMhz;
			_configState.EgpuIntentAdapterIdentity = text;
			_configState.EgpuIntentOriginalStockFingerprint = egpuIntentOriginalStockFingerprint;
			Interlocked.Exchange(ref _egpuNextObservation, 0L);
			QueueEgpuReadiness();
			ScheduleSaveSettings();
		}
	}

	private void ClearEgpuAppliedIntent()
	{
		lock (_saveGate)
		{
			if (_configState.EgpuHasAppliedIntent || _configState.EgpuIntentVoltCapMv != 0 || _configState.EgpuIntentCoreOffsetMhz != 0 || _configState.EgpuIntentMemOffsetMhz != 0 || !string.IsNullOrEmpty(_configState.EgpuCurvePoints) || !string.IsNullOrEmpty(_configState.EgpuIntentAdapterIdentity) || !string.IsNullOrEmpty(_configState.EgpuIntentOriginalStockFingerprint))
			{
				Interlocked.Increment(ref _restoreTicket);
				_configState.EgpuVerifiedDeltasKhz = Array.Empty<int>();
				_configState.EgpuCustomRestoreBlocked = false;
				_configState.EgpuCurvePoints = string.Empty;
				_configState.EgpuHasAppliedIntent = false;
				_configState.EgpuIntentVoltCapMv = 0;
				_configState.EgpuIntentCoreOffsetMhz = 0;
				_configState.EgpuIntentMemOffsetMhz = 0;
				_configState.EgpuIntentAdapterIdentity = string.Empty;
				_configState.EgpuIntentOriginalStockFingerprint = string.Empty;
				Interlocked.Exchange(ref _egpuNextObservation, 0L);
				QueueEgpuReadiness();
				ScheduleSaveSettings();
			}
		}
	}

	private void TickDockMaintenance(bool gaming)
	{
		bool ended = Interlocked.Exchange(ref _hadGame, gaming ? 1 : 0) != 0 && !gaming;
		if (ended)
		{
			Interlocked.Exchange(ref _dockDue, 0L);
		}
		string? deferredIdentity = Volatile.Read(ref _deferredGlobalDrsRestore) != 0 ? null : _configState.EgpuIntentAdapterIdentity;
		if (!gaming && Volatile.Read(ref _deferredGameRestore) != 0 && !DriverGameActive() &&
			DriverTargetIdle(deferredIdentity, NvidiaDriverControl.Revision, forceFresh: false, out _) &&
			Interlocked.Exchange(ref _deferredGameRestore, 0) != 0)
		{
			Interlocked.Exchange(ref _deferredGlobalDrsRestore, 0);
			_ = Task.Run(() => TryReapplyEgpuAfterReconnectAsync("game-exit"));
		}
		if (IsVerifyOrCaptureCliRun || Volatile.Read(ref _egpuSuspended) != 0 || !ReadAutoDriverPreference().Enabled || gaming || NvidiaDriverControl.Settling || Environment.TickCount64 < Interlocked.Read(ref _dockDue) || !NvidiaDriverControl.GuardComplete || Interlocked.CompareExchange(ref _dockBusy, 1, 0) != 0)
		{
			return;
		}
		long revision = NvidiaDriverControl.Revision;
		Interlocked.Exchange(ref _dockDue, Environment.TickCount64 + 15000);
		Task.Run(async delegate
		{
			_ = 1;
			try
			{
				string presence = NvidiaDriverControl.ObserveStablePresence();
				if (presence == "unknown") return;
				if (presence == "ready" || !BlockDriverPause())
				{
					NvidiaDriverSnapshot s = NvidiaDriverControl.Probe();
					bool quiet = s.DeviceState == "absent" && !s.DisplayServiceRunning && !s.ContainerServiceRunning;
					_cleanRounds = (quiet ? Math.Min(5, _cleanRounds + 1) : 0);
					if (presence == "absent" && s.DeviceState == "absent" && Interlocked.Read(ref _lastAbsentRevision) != revision)
					{
						await Task.Delay(1500).ConfigureAwait(continueOnCapturedContext: false);
						if (revision != NvidiaDriverControl.Revision || BlockDriverPause() || NvidiaDriverControl.Probe().DeviceState != "absent")
						{
							return;
						}
						Interlocked.Exchange(ref _lastAbsentRevision, revision);
						Interlocked.Exchange(ref _egpuObservedAbsent, 1);
					}
					if ((presence == "absent" && s.DeviceState == "absent" && !quiet && !BlockDriverPause()) || (presence == "ready" && s.EgpuPresent && s.PausedFlagPresent))
					{
						await ReconcileAutoDriverPreferenceAsync(ended ? "game-exit" : "idle").ConfigureAwait(false);
					}
					if (revision == NvidiaDriverControl.Revision)
					{
						long value = ((s.EgpuPresent && !File.Exists(NvidiaDriverControl.FlagPath)) ? long.MaxValue : (Environment.TickCount64 + (long)NvidiaDriverControl.IdleSeconds(_cleanRounds) * 1000L));
						Interlocked.Exchange(ref _dockDue, value);
						if (revision != NvidiaDriverControl.Revision)
						{
							Interlocked.Exchange(ref _dockDue, 0L);
						}
					}
				}
			}
			catch (Exception ex)
			{
				LogDiag("dock check " + ex.GetType().Name);
			}
			finally
			{
				Interlocked.Exchange(ref _dockBusy, 0);
			}
		});
	}

	public async Task TryReapplyEgpuAfterReconnectAsync(string reason, Action<string>? resumeProof = null)
	{
		if (IsVerifyOrCaptureCliRun || Volatile.Read(ref _egpuSuspended) != 0 || !IsBoundEgpuAutoRestoreEnabled || !_configState.EgpuHasAppliedIntent || Volatile.Read(ref _dockResumeHeld) != 0)
		{
			return;
		}
		string text = reason;
		if ((text == "startup" || text == "power-resume") ? true : false)
		{
			Interlocked.Exchange(ref _bootRestoreUntil, Environment.TickCount64 + 65000);
		}
		else
		{
			text = reason;
			if (((!(text == "game-exit") && !(text == "driver-ready")) || 1 == 0) && Environment.TickCount64 > Interlocked.Read(ref _bootRestoreUntil) && Volatile.Read(ref _egpuObservedAbsent) == 0 && Interlocked.Read(ref _egpuReconnectEligibleGeneration) != _nvidiaTuner.AttachmentGeneration)
			{
				return;
			}
		}
		long ticket = Interlocked.Increment(ref _restoreTicket);
		long revision = NvidiaDriverControl.Revision;
		SetEgpuAutoNotice("waiting-confirmation");
		string lastPaths = "";
		int[] array = new int[8] { 3000, 5000, 7000, 5000, 10000, 15000, 15000, 15000 };
		for (int i = 0; i < array.Length; i++)
		{
			await Task.Delay(array[i]).ConfigureAwait(continueOnCapturedContext: false);
			if (ticket != Interlocked.Read(ref _restoreTicket) || Volatile.Read(ref _egpuSuspended) != 0 || _watchdogCts.IsCancellationRequested || !_configState.EgpuHasAppliedIntent || !IsBoundEgpuAutoRestoreEnabled)
			{
				return;
			}
			if (revision != NvidiaDriverControl.Revision)
			{
				bool flag;
				switch (reason)
				{
				case "startup":
				case "power-resume":
				case "game-exit":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (!flag)
				{
					return;
				}
				lastPaths = "";
				revision = NvidiaDriverControl.Revision;
			}
			if (NvidiaDriverControl.Settling || _egpuSearch.IsRunning || Volatile.Read(ref _egpuReapplyRunning) != 0)
			{
				continue;
			}
			NvidiaDriverSnapshot nvidiaDriverSnapshot = NvidiaDriverControl.Probe();
			if (!nvidiaDriverSnapshot.EgpuPresent)
			{
				lastPaths = "";
			}
			if (nvidiaDriverSnapshot.DeviceState == "absent" && NvidiaDriverControl.ObserveStablePresence() == "absent")
			{
				Interlocked.Exchange(ref _dockDue, 0L);
				Interlocked.Exchange(ref _egpuObservedAbsent, 1);
			}
			else
			{
				if (!nvidiaDriverSnapshot.EgpuPresent)
				{
					continue;
				}
				if (nvidiaDriverSnapshot.PausedFlagPresent)
				{
					await ReconcileAutoDriverPreferenceAsync(reason).ConfigureAwait(false);
				}
				if (!NvidiaDriverControl.IsReadyNow() || revision != NvidiaDriverControl.Revision)
				{
					lastPaths = "";
					continue;
				}
				string text2 = SystemControlService.ActiveDisplayPaths();
				bool flag2 = text2.Length > 0 && text2 == lastPaths && NvidiaDriverControl.GuardAge >= 15000;
				lastPaths = text2;
				OsdEventLog.Write($"dock restore={reason} stable={flag2} paths={text2}");
				if (flag2)
				{
					if (ticket != Interlocked.Read(ref _restoreTicket))
					{
						return;
					}
					Interlocked.Exchange(ref _egpuObservedAbsent, 0);
					Interlocked.Exchange(ref _egpuReconnectEligibleGeneration, -1L);
					await CheckBoundEgpuAutoRestoreAsync(reason, ticket, text2, revision, resumeProof).ConfigureAwait(continueOnCapturedContext: false);
					OsdEventLog.Write("dock restore=" + reason + " result=" + Volatile.Read(ref _egpuAutoRestoreNotice));
					if (ticket != Interlocked.Read(ref _restoreTicket))
					{
						return;
					}
					if (Volatile.Read(ref _deferredGameRestore) != 0 || Volatile.Read(ref _egpuAutoRestoreNotice) != "waiting-confirmation")
					{
						Interlocked.Exchange(ref _bootRestoreUntil, 0L);
						return;
					}
				}
			}
		}
		if (ticket == Interlocked.Read(ref _restoreTicket))
		{
			SetEgpuAutoNotice("driver-timeout");
		}
	}

	private object BuildNvidiaDriverPayload()
	{
		long tickCount = Environment.TickCount64;
		if (Interlocked.Exchange(ref _dockPanelUntil, tickCount + 10000) < tickCount && Interlocked.Read(ref _egpuNextObservation) > tickCount + 8000)
		{
			Interlocked.Exchange(ref _egpuNextObservation, tickCount);
			QueueEgpuReadiness();
		}
		NvidiaDriverSnapshot nvidiaDriverSnapshot = NvidiaDriverControl.Probe();
		var autoDriver = ReadAutoDriverPreference();
		return new
		{
			ok = true,
			backgroundCaption = NvidiaDriverControl.BackgroundCaption(),
			egpuPresent = nvidiaDriverSnapshot.EgpuPresent,
			deviceId = nvidiaDriverSnapshot.DeviceId,
			displayServiceRunning = nvidiaDriverSnapshot.DisplayServiceRunning,
			containerServiceRunning = nvidiaDriverSnapshot.ContainerServiceRunning,
			pausedFlagPresent = nvidiaDriverSnapshot.PausedFlagPresent,
			autoPause = autoDriver.Enabled,
			autoDriverEnabled = autoDriver.Enabled,
			autoDriverRevision = autoDriver.Revision,
			lastAction = nvidiaDriverSnapshot.LastAction,
			debug = nvidiaDriverSnapshot.Debug
		};
	}

	private async Task<object> SetNvidiaAutoPauseAsync(JsonElement payload)
	{
		var saved = SaveAutoDriverPreference(payload);
		string action = string.Empty;
		if (saved.Ok)
		{
			Interlocked.Exchange(ref _dockDue, 0L);
			action = await ReconcileAutoDriverPreferenceAsync("setting-on").ConfigureAwait(false);
		}
		NvidiaDriverSnapshot snapshot = await Task.Run((Func<NvidiaDriverSnapshot>)NvidiaDriverControl.Probe).ConfigureAwait(false);
		var latest = ReadAutoDriverPreference();
		return new
		{
			ok = saved.Ok,
			autoPause = latest.Enabled,
			autoDriverEnabled = latest.Enabled,
			autoDriverRevision = latest.Revision,
			message = saved.Message,
			action = latest.Revision == saved.Revision ? action : string.Empty,
			egpuPresent = snapshot.EgpuPresent,
			displayServiceRunning = snapshot.DisplayServiceRunning,
			containerServiceRunning = snapshot.ContainerServiceRunning,
			pausedFlagPresent = snapshot.PausedFlagPresent
		};
	}

	private object BuildSnapshot()
	{
		GameEntry? gameEntry = ResolveInspectGame();
		long cpuFrame = Interlocked.Increment(ref _cpuFrame);
		GameDirectory gameDirectory = _gameDirectory;
		CpuScheduleView view = _cpuPlanService.Store.GetView();
		SystemControlState systemControlState = _systemSnapshotLatest ?? new SystemControlState();
		DeviceCapabilityProfile profile = DetectCurrentDeviceProfile(systemControlState);
		SnapshotPaths snapshotPaths = ResolveSnapshotPaths();
		object hardwareServiceWindows = BuildHardwareServiceWindowsDto();
		return new
		{
			runningGame = _activeRuntimeGame,
			runningGameIdentity = DescribeGameActivity(),
			gameProfileApplication = DescribeAppliedGameProfile(),
			livingRoomMode = LivingRoomMode,
			steamStartupBigPictureConfirmed = SteamStartupConsent,
			egpuReadiness = GetEgpuReadiness(),
			fanCurveVersions = BuildFanCurveVersions(),
			activeInspectGame = gameEntry,
			gamePerformanceReport = ReadPerformanceReport(gameEntry?.Id, loadHistory: false),
			games = gameDirectory.Entries,
			cpuLibraryRevision = gameDirectory.Revision,
			cpuFrame = cpuFrame,
			cpuScheduleReadable = _cpuPlanService.Store.IsReadable,
			libraryStatus = _libraryStatus,
			libraryStatusMessage = _libraryStatusMessage,
			trainerReadSequence = Interlocked.Increment(ref _trainerUiSequence),
			trainers = _trainerCatalog.GetAllInstalled(),
			presets = PresetCatalog.GetPresets(),
			components = _componentManager.GetComponents(),
			settings = _configState.ForUi(),
			startupRegistration = _lastStartupRegistration,
			powerControlEnabled = _configState.PowerControlEnabled,
			chargeLimit = _chargeLimitService.GetStatus(_configState.BatteryChargeLimitEnabled, _configState.BatteryChargeLimitPercent),
			asusControl = BuildAsusControlPayload(),
			displayOrientation = BuildDisplayOrientationPayload(),
			aiApi = GetAiApiStatusPayload(EnsureLocalAiApiInitialized()),
			experienceMode = ExperienceModePolicy.Resolve(_configState.ExperienceMode, IsHandheldClass),
			experienceModeRaw = ExperienceModePolicy.Normalize(_configState.ExperienceMode),
			handheldClass = IsHandheldClass,
			hardwareControlActive = HardwareControlActive,
			keyboardLocked = InputHubService.KeyboardLockActive,
			touchscreenLocked = _touchGesture.IsTouchscreenLocked,
			touchRecoveryShortcut = "Ctrl+Alt+F10",
			edgeSwipeDisabled = TouchscreenAndGestureService.GetEdgeSwipeDisabled(),
			touchImeOpen = (_touchImeOverlay?.IsOpen ?? false),
			gamepadImeOpen = (_gamepadImeOverlay?.IsOpen ?? false),
			taskMgrOpen = (_taskMgrForm != null && !_taskMgrForm.IsDisposed && _taskMgrForm.Visible),
			smartFpsTdp = BuildSmartFpsTdpDto(),
			powerContext = DescribePowerContext(),
			cpuSchedules = view.Games,
			cpuAutoImport = view.AutoImport,
			cpuScheduleExcludedGameIds = view.ExcludedGameIds,
			cpuScheduleMembershipRevision = view.MembershipRevision,
			cpuTopology = BuildCpuTopologyDto(),
			cpuApplied = CpuVisibleState(view, _cpuApplied),
			cpuActual = CpuVisibleState(view, _cpuActual),
			cpuFreqCeilingMhz = ResolveCpuFreqCeilingMhz(),
			cpuFreqDetectedMhz = _probedCpuFreqCeilingMhz.GetValueOrDefault(5000),
			cpuFreqDetectedSource = CpuFreqDetectedSource,
			systemLanguage = CultureInfo.CurrentUICulture.Name,
			effectiveLanguage = EffectiveLanguage,
			settingsFilePath = snapshotPaths.SettingsFilePath,
			userDataDirectory = snapshotPaths.UserDataDirectory,
			logDirectory = snapshotPaths.LogDirectory,
			componentsDirectory = snapshotPaths.ComponentsDirectory,
			dedicatedVramMb = DxgiVramDetector.TryDetectDedicatedVramMb(),
			proxyOptions = InjectionEngine.SupportedProxyNames,
			connectedControllers = _inputHubService.ConnectedControllerCount,
			isElevated = Win32Interop.IsCurrentProcessElevated(),
			replaceSystemTaskMgr = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.IsReplaceSystemTaskMgrEnabled(),
			appVersion = CurrentAppVersion,
			latestUpdate = _latestUpdate,
			memoryHealth = Win32Interop.GetSystemMemoryHealth(),
			vrrWindowedEnabled = IsWindowedVrrEnabled(),
			systemControl = systemControlState,
			frozenGames = _toolbox.GetFrozenGames(),
			activeGameFrozen = (_toolbox.GetFrozenGames().Count > 0),
			gpdController = _gpdController.CachedConfig,
			gyroStatus = _gyroService.GetStatus(),
			virtualControllerStatus = _virtualControllerService.GetStatus(),
			joyConStatus = _joyConService?.GetStatus(),
			cpuPowerTuneStatus = BuildCpuPowerTuneStatusDto(includeLiveParking: false),
			frayxelStatus = GetForegroundFrameStatus(),
			communityCompatStatus = _communityCompatCache.GetStatus(),
			gameRecommendations = BuildGameRecommendationsMap(gameDirectory.Entries, systemControlState, profile),
			activeGameLogAlert = BuildActiveGameLogAlert(gameEntry),
			audioHapticsStatus = _audioHaptics.GetStatus(),
			hybridCoreStatus = HybridCoreSchedulerService.ReadStatus(_configState.HybridCoreMode, BuildActiveCoreFallbackLabel()),
			igpuChipSpec = BuildIgpuChipSpecDto(systemControlState),
			amdRsrDriverRunning = AmdRsrService.IsAmdDriverRunning(),
			windowBackdrop = CurrentWindowBackdrop.ToString(),
			win11BackdropSupported = Win32Interop.IsWin11BackdropSupported(),
			hardwareServiceWindows = hardwareServiceWindows,
			hotkeyStatus = BuildHotkeyStatusDto(),
			hardwareProfile = BuildHardwareProfileDto(profile)
		};
	}

	private SnapshotPaths ResolveSnapshotPaths()
	{
		return new SnapshotPaths(_settingsStore.SettingsFilePath, MaxToolPaths.ResolveAppDataRoot(), MaxToolPaths.ResolveLogsDirectory(), _componentManager.ComponentsRoot);
	}

	private static object BuildHardwareServiceWindowsDto()
	{
		(bool, bool) tuple = PawnIoHardwareDaemon.ProbeWindowsServiceState("MaxToolHardwareSvc");
		return new
		{
			exists = tuple.Item1,
			running = tuple.Item2
		};
	}

	private object BuildSmartFpsTdpDto()
	{
		return new
		{
			enabled = _configState.SmartFpsTdpEnabled,
			targetFps = _configState.SmartFpsTargetFps,
			minWatts = _configState.SmartFpsMinWatts,
			maxWatts = _configState.SmartFpsMaxWatts,
			active = _smartFpsActive,
			appliedWatts = _smartFpsAppliedWatts
		};
	}

	private object[] BuildHotkeyStatusDto()
	{
		return _inputHubService.HotkeyRegistrationResults.Select((HotkeyRegistrationResult r) => new
		{
			id = r.Id,
			action = r.Action,
			requested = r.Requested,
			effective = r.Effective,
			ok = r.Ok,
			errorCode = r.ErrorCode,
			isFallback = r.IsFallback,
			skipReason = r.SkipReason
		}).ToArray();
	}

	private object BuildHardwareProfileDto(DeviceCapabilityProfile profile)
	{
		return new
		{
			deviceName = "MaxTool · " + profile.DisplayModel,
			displayModel = profile.DisplayModel,
			shortGpuName = profile.ShortGpuName,
			headerSubtitle = profile.HeaderSubtitle,
			dmiBoard = profile.DmiBoard,
			dmiManufacturer = profile.DmiManufacturer,
			dmiProductName = profile.DmiProductName,
			gpuName = profile.FullGpuName,
			gpuVendor = profile.GpuVendor,
			isGpdWin5 = profile.IsGpdWin5,
			isKnownHandheld = profile.IsKnownHandheld,
			supportsGpdBackKeys = profile.SupportsGpdBackKeys,
			supportsEcFan = profile.SupportsEcFan,
			supportsGpuTelemetry = profile.SupportsGpuTelemetry,
			limitedFeatures = profile.LimitedFeatures,
			compatModeLabel = profile.CompatModeLabel,
			recommendedArch = BuildRecommendedArch(profile),
			menuKeyHint = (profile.SupportsGpdBackKeys ? "L4/R4 可写 F13(侧栏) / F14(OSD) / Insert(插件)" : "可在「手柄与按键」一键学习本机侧栏快捷键")
		};
	}

	private string BuildActiveCoreFallbackLabel()
	{
		CpuApplyState? applied = _cpuApplied;
		if (applied == null || !applied.Applied || applied.ConfigRevision >= 0)
		{
			return string.Empty;
		}
		string ccd = ((applied.ConfigRevision == CpuSchedulerService.GlobalFallbackCcd0Revision) ? "CCD0" : "CCD1");
		string? name = _activeRuntimeGame?.Title;
		if (string.IsNullOrWhiteSpace(name))
		{
			return $"已为当前游戏优先 {ccd}";
		}
		return $"已为《{name}》优先 {ccd}";
	}

	private void SyncCpuScheduling(GameEntry? running, bool gameChanged)
	{
		try
		{
			_cpuPlanService.GlobalCorePreference = _configState.HybridCoreMode;
			string cpuAppliedSignature = _cpuAppliedSignature;
			CpuApplyState? cpuApplyState = (_cpuApplied = _cpuPlanService.Sync(VerifiedGameForWrite(running)));
			_cpuActual = ((cpuApplyState != null && cpuApplyState.Applied && cpuApplyState.Pid > 4) ? _cpuPlanService.ReadActual(cpuApplyState.GameId, cpuApplyState.Pid) : null);
			_cpuAppliedSignature = CpuSignature(cpuApplyState) + "/" + CpuSignature(_cpuActual);
			if (gameChanged || cpuAppliedSignature != _cpuAppliedSignature)
			{
				BroadcastStateSnapshot();
			}
		}
		catch (Exception)
		{
			bool num = _cpuActual != null || _cpuApplied != null;
			_cpuActual = (_cpuApplied = null);
			_cpuAppliedSignature = "";
			if (num)
			{
				BroadcastStateSnapshot();
			}
		}
	}

	private static string CpuSignature(CpuApplyState? s)
	{
		if (s == null)
		{
			return "";
		}
		return string.Join("|", s.GameId, s.Pid, s.ConfigRevision, s.CorePolicy, s.AvoidedThreads, s.Applied, s.PriorityClass, string.Join(",", s.AppliedCpus), string.Join(",", s.RenderThreadIds), string.Join(",", s.PinnedCoreIndices), s.IsolationApplied, s.Message);
	}

	private static object BuildCpuTopologyDto()
	{
		CpuTopology current = CpuTopology.Current;
		return new
		{
			revision = current.Revision,
			shape = current.Shape,
			canSetAffinity = current.CanSetAffinity,
			canSetCpuSets = current.CanSetCpuSets,
			availableCpus = current.AvailableCpus,
			logicalCount = current.LogicalCount,
			physicalCoreCount = current.PhysicalCoreCount,
			smtEnabled = current.SmtEnabled,
			cpuName = current.CpuName,
			clusters = current.Clusters.Select((CpuCluster c) => new
			{
				name = c.Name,
				cores = c.Cores.Select((CpuPhysicalCore x) => new
				{
					index = x.Index,
					cpus = x.LogicalCpus
				}).ToList()
			}).ToList()
		};
	}

	private async Task<object> BuildGovernanceCandidatesPayloadAsync()
	{
		GovernanceScanRequest request = BuildGovernanceScanRequest();
		return await Task.Run(() => _governanceCandidates.ScanAsync(request));
	}

	private GovernanceScanRequest BuildGovernanceScanRequest()
	{
		ForegroundProcessSnapshot? foregroundProcessSnapshot = Win32Interop.GetForegroundProcessSnapshot();
		nint hwnd;
		bool flag = Win32Interop.IsForegroundFullscreenGameActive(out hwnd);
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		GameEntry? gameEntry = ((activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning) ? activeRuntimeGame : null);
		int num = (gameEntry?.RunningPid).GetValueOrDefault();
		if (num <= 0 && flag && (object?)foregroundProcessSnapshot != null)
		{
			num = foregroundProcessSnapshot.ProcessId;
		}
		List<string> list = new List<string>(2);
		if (gameEntry != null)
		{
			if (!string.IsNullOrWhiteSpace(gameEntry.InstallDirectory))
			{
				list.Add(gameEntry.InstallDirectory);
			}
			if (!string.IsNullOrWhiteSpace(gameEntry.TargetRenderDirectory))
			{
				list.Add(gameEntry.TargetRenderDirectory);
			}
		}
		foreach (GameEntry item in _gameCacheView)
		{
			if (!string.IsNullOrWhiteSpace(item.InstallDirectory))
			{
				list.Add(item.InstallDirectory);
			}
			if (!string.IsNullOrWhiteSpace(item.TargetRenderDirectory))
			{
				list.Add(item.TargetRenderDirectory);
			}
		}
		DateTime? activeGameStartTimeUtc = null;
		if (num > 0)
		{
			try
			{
				using Process process = Process.GetProcessById(num);
				activeGameStartTimeUtc = process.StartTime.ToUniversalTime();
			}
			catch
			{
			}
		}
		return new GovernanceScanRequest
		{
			ForegroundPid = (foregroundProcessSnapshot?.ProcessId ?? 0),
			ForegroundProcessName = foregroundProcessSnapshot?.ProcessName,
			IsForegroundFullscreenGame = flag,
			ActiveGamePid = num,
			ActiveGameTitle = gameEntry?.Title,
			ActiveGameStartTimeUtc = activeGameStartTimeUtc,
			ActiveGameDirectories = list.Distinct<string>(StringComparer.OrdinalIgnoreCase).ToArray(),
			WindowedProcessIds = CollectWindowedProcessIds()
		};
	}

	private object SetGovernanceEnabled(JsonElement payload)
	{
		JsonElement value;
		bool flag = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("enabled", out value) && value.ValueKind == JsonValueKind.True;
		string a = _governanceCoordinator.LevelText;
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("level", out var value2) && value2.ValueKind == JsonValueKind.String)
		{
			string? @string = value2.GetString();
			if (!string.IsNullOrWhiteSpace(@string))
			{
				a = @string.Trim();
			}
		}
		GovernanceLevel level;
		if (string.Equals(a, "narrow", StringComparison.OrdinalIgnoreCase))
		{
			level = GovernanceLevel.Narrow;
		}
		else
		{
			if (!string.Equals(a, "balanced", StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidOperationException("level 必须是 narrow 或 balanced");
			}
			level = GovernanceLevel.Balanced;
		}
		lock (_governanceToggleGate)
		{
			GovernanceToggleResult governanceToggleResult = _governanceCoordinator.SetEnabled(flag, level);
			if (governanceToggleResult.Ok || (!flag && !governanceToggleResult.Enabled && governanceToggleResult.AffectedCount > 0))
			{
				lock (_saveGate)
				{
					_configState.BackgroundGovernanceEnabled = governanceToggleResult.Enabled;
					_configState.BackgroundGovernanceLevel = governanceToggleResult.Level;
					try
					{
						PersistSettingsNow();
					}
					catch (Exception ex)
					{
						LogDiag("governance-settings save failed: " + ex.Message);
						governanceToggleResult = new GovernanceToggleResult
						{
							Ok = false,
							Enabled = governanceToggleResult.Enabled,
							Level = governanceToggleResult.Level,
							AffectedCount = governanceToggleResult.AffectedCount,
							Message = governanceToggleResult.Message + "；当前运行状态已改变，但配置未保存。"
						};
					}
				}
				if (governanceToggleResult.Ok && governanceToggleResult.Enabled)
				{
					ApplyGovernanceOptionsFromSettings();
				}
				BroadcastStateSnapshot();
			}
			return governanceToggleResult;
		}
	}

	private void ApplyGovernanceOptionsFromSettings()
	{
		bool flag = string.Equals(_configState.BackgroundGovernanceMode, "competitive", StringComparison.OrdinalIgnoreCase);
		_governanceCoordinator.UpdateOptions((!flag) ? GovernanceMode.Smart : GovernanceMode.Competitive, _configState.BackgroundGovernanceCpuPriority, _configState.BackgroundGovernanceEcoQos, _configState.BackgroundGovernanceTimerSuppression, _configState.BackgroundGovernanceIoPriority, _configState.BackgroundGovernanceMemoryPriority);
	}

	private object SetGovernanceLevel(JsonElement payload)
	{
		string a = SaveStr(payload, "level").Trim();
		GovernanceLevel governanceLevel;
		if (string.Equals(a, "narrow", StringComparison.OrdinalIgnoreCase))
		{
			governanceLevel = GovernanceLevel.Narrow;
		}
		else
		{
			if (!string.Equals(a, "balanced", StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidOperationException("level 必须是 narrow 或 balanced");
			}
			governanceLevel = GovernanceLevel.Balanced;
		}
		_governanceCoordinator.SetLevel(governanceLevel);
		_configState.BackgroundGovernanceLevel = ((governanceLevel == GovernanceLevel.Narrow) ? "narrow" : "balanced");
		ScheduleSaveSettings();
		return new
		{
			ok = true,
			level = _configState.BackgroundGovernanceLevel,
			state = _governanceCoordinator.GetState()
		};
	}

	private object SetGovernanceOptions(JsonElement payload)
	{
		string text = SaveStr(payload, "mode");
		bool flag = string.Equals(text, "competitive", StringComparison.OrdinalIgnoreCase);
		if (!flag && text.Length > 0 && !string.Equals(text, "smart", StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("mode 必须是 smart 或 competitive");
		}
		bool backgroundGovernanceCpuPriority = ReadGovernanceBool(payload, "cpuPriority", _configState.BackgroundGovernanceCpuPriority);
		bool backgroundGovernanceEcoQos = ReadGovernanceBool(payload, "ecoQos", _configState.BackgroundGovernanceEcoQos);
		bool backgroundGovernanceTimerSuppression = ReadGovernanceBool(payload, "timerSuppression", _configState.BackgroundGovernanceTimerSuppression);
		bool backgroundGovernanceIoPriority = ReadGovernanceBool(payload, "ioPriority", _configState.BackgroundGovernanceIoPriority);
		bool backgroundGovernanceMemoryPriority = ReadGovernanceBool(payload, "memoryPriority", _configState.BackgroundGovernanceMemoryPriority);
		_configState.BackgroundGovernanceMode = (flag ? "competitive" : "smart");
		_configState.BackgroundGovernanceCpuPriority = backgroundGovernanceCpuPriority;
		_configState.BackgroundGovernanceEcoQos = backgroundGovernanceEcoQos;
		_configState.BackgroundGovernanceTimerSuppression = backgroundGovernanceTimerSuppression;
		_configState.BackgroundGovernanceIoPriority = backgroundGovernanceIoPriority;
		_configState.BackgroundGovernanceMemoryPriority = backgroundGovernanceMemoryPriority;
		ApplyGovernanceOptionsFromSettings();
		ScheduleSaveSettings();
		return new
		{
			ok = true,
			state = _governanceCoordinator.GetState()
		};
	}

	private object StopGovernanceSession()
	{
		GovernanceSessionResult governanceSessionResult = _governanceCoordinator.SuspendSession();
		return new
		{
			ok = governanceSessionResult.Ok,
			restoredCount = governanceSessionResult.RestoredCount,
			message = governanceSessionResult.Message,
			state = _governanceCoordinator.GetState()
		};
	}

	private object ExcludeGovernanceProcess(JsonElement payload)
	{
		int result = 0;
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("pid", out var value))
		{
			int.TryParse(value.ToString(), out result);
		}
		string text = SaveStr(payload, "pattern");
		if (string.IsNullOrWhiteSpace(text))
		{
			text = SaveStr(payload, "exePath");
		}
		if (string.IsNullOrWhiteSpace(text))
		{
			text = SaveStr(payload, "name");
		}
		if (string.IsNullOrWhiteSpace(text))
		{
			throw new InvalidOperationException("缺少要排除的进程名或路径");
		}
		return new
		{
			ok = _governanceCoordinator.ExcludeProcess(result, text),
			pid = result,
			pattern = text,
			state = _governanceCoordinator.GetState()
		};
	}

	private static bool ReadGovernanceBool(JsonElement payload, string name, bool fallback)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value))
		{
			return fallback;
		}
		if (value.ValueKind != JsonValueKind.True)
		{
			if (value.ValueKind != JsonValueKind.False)
			{
				return fallback;
			}
			return false;
		}
		return true;
	}

	private object AddGovernanceWhitelist(JsonElement payload)
	{
		string pattern = ReadGovernancePattern(payload);
		bool added = _governanceCoordinator.AddWhitelist(pattern);
		return new
		{
			ok = true,
			pattern = pattern,
			added = added
		};
	}

	private object RemoveGovernanceWhitelist(JsonElement payload)
	{
		string pattern = ReadGovernancePattern(payload);
		bool removed = _governanceCoordinator.RemoveWhitelist(pattern);
		return new
		{
			ok = true,
			pattern = pattern,
			removed = removed
		};
	}

	private object RestoreGovernanceNow()
	{
		int restoredCount = _governanceCoordinator.RestoreAllNow();
		return new
		{
			ok = true,
			restoredCount = restoredCount
		};
	}

	private static string ReadGovernancePattern(JsonElement payload)
	{
		string? text = null;
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("pattern", out var value) && value.ValueKind == JsonValueKind.String)
		{
			text = value.GetString();
		}
		if (string.IsNullOrWhiteSpace(text))
		{
			throw new InvalidOperationException("缺少 pattern");
		}
		return text.Trim();
	}

	private static HashSet<int> CollectWindowedProcessIds()
	{
		HashSet<int> windowed = new HashSet<int>();
		try
		{
			Win32Interop.NativeEnumWindows(delegate(nint hwnd, nint lParam)
			{
				try
				{
					if (Win32Interop.NativeIsWindowVisible(hwnd))
					{
						Win32Interop.NativeGetWindowThreadProcessId(hwnd, out var processIdResult);
						if (processIdResult != 0)
						{
							windowed.Add((int)processIdResult);
						}
					}
				}
				catch
				{
				}
				return true;
			}, 0);
		}
		catch
		{
		}
		return windowed;
	}

	private object SetCpuAutoImport(JsonElement payload)
	{
		JsonElement value = default(JsonElement);
		bool flag = payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("autoImport", out value);
		if (!flag)
		{
			flag = (int)(value.ValueKind - 5) > 1;
		}
		if (flag)
		{
			throw new InvalidOperationException("请选择是否自动加入 CPU 调度。");
		}
		bool boolean = value.GetBoolean();
		if (!_cpuPlanService.Store.TrySetAutoImport(boolean))
		{
			throw new IOException("CPU 调度配置未能写入，自动入库设置未更改。");
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			autoImport = _cpuPlanService.AutoImport
		};
	}

	private static bool IsWindowedVrrEnabled()
	{
		try
		{
			using RegistryKey? registryKey = OpenDirectxPreferences(writable: false);
			string? text = registryKey?.GetValue("DirectXUserGlobalSettings") as string;
			if (string.IsNullOrWhiteSpace(text))
			{
				return false;
			}
			return SplitPrefsTokens(text).Any((string token) => string.Equals(token, WindowedVrrTokens[0], StringComparison.OrdinalIgnoreCase));
		}
		catch
		{
			return false;
		}
	}

	private static RegistryKey? OpenDirectxPreferences(bool writable)
	{
		if (!writable)
		{
			return Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\DirectX\\UserGpuPreferences", writable: false);
		}
		return Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\DirectX\\UserGpuPreferences", writable: true);
	}

	private static string[] SplitPrefsTokens(string raw)
	{
		return raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	private object EnableWindowedVrr()
	{
		using RegistryKey registryKey = OpenDirectxPreferences(writable: true) ?? throw new InvalidOperationException("无法打开 DirectX 图形首选项注册表项。");
		IEnumerable<string> second = from token in SplitPrefsTokens((registryKey.GetValue("DirectXUserGlobalSettings") as string) ?? string.Empty)
			where !WindowedVrrPrefixes.Any((string prefix) => token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			select token;
		string value = string.Join(";", WindowedVrrTokens.Concat(second)) + ";";
		registryKey.SetValue("DirectXUserGlobalSettings", value, RegistryValueKind.String);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			vrrWindowedEnabled = true,
			message = "已开启 Win11 窗口化可变刷新率 (VRR) 与翻转模型优化，重开游戏生效。"
		};
	}

	private async Task<object> ExpandPagefileAsync(JsonElement payload)
	{
		using WindowsPagingStore store = new WindowsPagingStore(write: false);
		PagingPlan plan = PagingFileChange.Preview(store);
		JsonElement value;
		string? text = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("revision", out value) && value.ValueKind == JsonValueKind.String) ? value.GetString() : null);
		if (text == null)
		{
			return new
			{
				ok = true,
				plan = plan
			};
		}
		if (IsVerifyOrCaptureCliRun || !plan.CanApply || plan.Revision != text)
		{
			return new
			{
				ok = false,
				message = "不能按旧方案写入，或当前为离线检查；请重新预览。"
			};
		}
		ProcessStartInfo processStartInfo = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("无法定位 MaxTool。"))
		{
			UseShellExecute = true,
			Verb = "runas"
		};
		processStartInfo.ArgumentList.Add("--commit-pagefile-plan");
		processStartInfo.ArgumentList.Add(plan.Revision);
		try
		{
			using Process child = Process.Start(processStartInfo) ?? throw new InvalidOperationException("无法启动管理员写入程序。");
			await child.WaitForExitAsync().ConfigureAwait(continueOnCapturedContext: false);
			bool num = child.ExitCode == 0 && store.Read().SequenceEqual<string>(plan.After, StringComparer.Ordinal);
			return new
			{
				ok = num,
				verified = num,
				rebootRequired = num,
				message = (num ? "原配置已备份，系统盘新配置已读回；运行中尚未生效，请在方便时重启。" : ((child.ExitCode == 2) ? "原配置或空间已经变化，已放弃写入；请重新预览。" : "分页修改未通过核验。若已进入写入阶段，原值备份在内存管理注册表项 MaxTool.PagingFiles.Before.* 中；请先查看当前配置。"))
			};
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return new
			{
				ok = false,
				message = "已取消管理员授权，分页配置未更改。"
			};
		}
	}

	private async Task<object> ScanGamesAsync(bool restoreFound = false)
	{
		await RefreshGamesCacheAsync(restoreFound).ConfigureAwait(false);
		return _gameCacheView;
	}

	private object? SelectRunningFallback(JsonElement payload)
	{
		string? gameId = payload.GetProperty("gameId").GetString();
		GameEntry? gameEntry = _gameCacheView.FirstOrDefault((GameEntry g) => string.Equals(g.Id, gameId, StringComparison.OrdinalIgnoreCase));
		if (gameEntry != null)
		{
			_selectedInspectGameId = gameEntry.Id;
			_gameLibrary.RefreshInjectionStatus(gameEntry);
			BroadcastStateSnapshot();
			return gameEntry;
		}
		return ResolveInspectGame();
	}

	private async Task<InjectionResult> InjectGameAsync(JsonElement payload, bool restartRunning)
	{
		InjectRequest injectRequest = ReadInjectRequest(payload);
		GameEntry game = FindConfirmedGameById(injectRequest.GameId) ?? throw new InvalidOperationException("当前目标尚未确认为游戏或不在游戏库中，已拒绝注入操作。");
		InjectionResult result = await ExecuteInjectAsync(game, injectRequest, restartRunning).ConfigureAwait(continueOnCapturedContext: false);
		_gameLibrary.RefreshInjectionStatus(game);
		if (_activeRuntimeGame?.Id == game.Id)
		{
			_gameLibrary.RefreshInjectionStatus(_activeRuntimeGame);
		}
		BroadcastStateSnapshot();
		return result;
	}

	private InjectRequest ReadInjectRequest(JsonElement payload)
	{
		string? gameId = payload.GetProperty("gameId").GetString() ?? "";
		string text = _configState.DefaultPresetId;
		if (payload.TryGetProperty("presetId", out var value))
		{
			text = value.GetString() ?? text;
		}
		JsonElement value2;
		bool allowAntiCheat = payload.TryGetProperty("allowAntiCheatOverride", out value2) && value2.GetBoolean();
		return new InjectRequest(gameId, text, allowAntiCheat, ReadInjectConfig(payload, text));
	}

	private static OptiScalerConfig ReadInjectConfig(JsonElement payload, string presetId)
	{
		if (payload.TryGetProperty("config", out var value) && value.ValueKind == JsonValueKind.Object)
		{
			return JsonSerializer.Deserialize<OptiScalerConfig>(value.GetRawText(), JsonOptions) ?? PresetCatalog.GetById(presetId).Config;
		}
		return PresetCatalog.GetById(presetId).Config;
	}

	private Task<InjectionResult> ExecuteInjectAsync(GameEntry game, InjectRequest request, bool restartRunning)
	{
		if (restartRunning)
		{
			return _runningTracker.InjectAndRestartAsync(game, request.Config, _configState.ActiveOptiScalerSlot, request.PresetId, request.AllowAntiCheat);
		}
		return _injectionEngine.InjectAsync(game, request.Config, _configState.ActiveOptiScalerSlot, request.PresetId, request.AllowAntiCheat);
	}

	private async Task<InjectionResult> RestoreGameAsync(JsonElement payload)
	{
		string gameId = payload.GetProperty("gameId").GetString() ?? "";
		GameEntry game = FindConfirmedGameById(gameId) ?? throw new InvalidOperationException("当前目标尚未确认为游戏或不在游戏库中，已拒绝还原操作。");
		InjectionResult result = await _injectionEngine.RestoreCleanAsync(game).ConfigureAwait(continueOnCapturedContext: false);
		_gameLibrary.RefreshInjectionStatus(game);
		if (_activeRuntimeGame?.Id == game.Id)
		{
			_gameLibrary.RefreshInjectionStatus(_activeRuntimeGame);
		}
		BroadcastStateSnapshot();
		return result;
	}

	private object LaunchGame(JsonElement payload)
	{
		string gameId = payload.GetProperty("gameId").GetString() ?? "";
		JsonElement value;
		bool num = payload.TryGetProperty("preferDirectExe", out value) && value.ValueKind == JsonValueKind.True;
		GameEntry gameEntry = FindConfirmedGameById(gameId) ?? throw new InvalidOperationException("找不到已确认的目标游戏。");
		string? text = ((!string.IsNullOrWhiteSpace(gameEntry.LaunchExecutablePath) && File.Exists(gameEntry.LaunchExecutablePath)) ? gameEntry.LaunchExecutablePath : ((!string.IsNullOrWhiteSpace(gameEntry.MainExecutablePath) && File.Exists(gameEntry.MainExecutablePath)) ? gameEntry.MainExecutablePath : null));
		if ((num || gameEntry.Platform == GamePlatform.Custom || !string.IsNullOrWhiteSpace(gameEntry.LaunchExecutablePath)) && !string.IsNullOrWhiteSpace(text))
		{
			Process.Start(new ProcessStartInfo
			{
				FileName = text,
				WorkingDirectory = (Path.GetDirectoryName(text) ?? gameEntry.InstallDirectory),
				UseShellExecute = true
			});
			return new
			{
				ok = true,
				launched = true,
				mode = "direct",
				path = text
			};
		}
		if (!string.IsNullOrWhiteSpace(gameEntry.LaunchUri))
		{
			Process.Start(new ProcessStartInfo
			{
				FileName = gameEntry.LaunchUri,
				UseShellExecute = true
			});
			return new
			{
				ok = true,
				launched = true,
				mode = "uri",
				uri = gameEntry.LaunchUri
			};
		}
		if (!string.IsNullOrWhiteSpace(text))
		{
			Process.Start(new ProcessStartInfo
			{
				FileName = text,
				WorkingDirectory = (Path.GetDirectoryName(text) ?? gameEntry.InstallDirectory),
				UseShellExecute = true
			});
			return new
			{
				ok = true,
				launched = true,
				mode = "direct",
				path = text
			};
		}
		throw new InvalidOperationException("没有可用的启动 URI 或可执行文件路径。");
	}

	private object OpenFolder(JsonElement payload)
	{
		JsonElement value;
		string? text = (payload.TryGetProperty("path", out value) ? value.GetString() : null);
		if (string.IsNullOrWhiteSpace(text) || !Directory.Exists(text))
		{
			return new
			{
				ok = false,
				opened = false,
				message = "目录不存在：" + text
			};
		}
		Process.Start(new ProcessStartInfo
		{
			FileName = "explorer.exe",
			Arguments = "\"" + text + "\"",
			UseShellExecute = true
		});
		return new
		{
			ok = true,
			opened = true
		};
	}

	private async Task<object?> AddCustomGameByBrowseAsync(JsonElement payload)
	{
		JsonElement value;
		bool pickFolder = payload.TryGetProperty("pickFolder", out value) && value.GetBoolean();
		string? selectedPath = null;
		await _uiThread.InvokeAsync(delegate
		{
			using (QamDialogGuard.BeginScope())
			{
				Window? window = PickDialogOwner();
				if (pickFolder)
				{
					using (FolderBrowserDialog folderBrowserDialog = new FolderBrowserDialog
					{
						Description = "选择游戏安装根目录"
					})
					{
						if (folderBrowserDialog.ShowDialog() == DialogResult.OK)
						{
							selectedPath = folderBrowserDialog.SelectedPath;
						}
						return;
					}
				}
				Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
				{
					Title = "选择游戏启动程序 (.exe / .bat / .lnk)",
					Filter = "游戏启动程序 (*.exe;*.bat;*.lnk)|*.exe;*.bat;*.lnk|所有文件 (*.*)|*.*"
				};
				if (((window != null) ? openFileDialog.ShowDialog(window) : openFileDialog.ShowDialog()).GetValueOrDefault())
				{
					selectedPath = openFileDialog.FileName;
				}
			}
		});
		if (string.IsNullOrWhiteSpace(selectedPath))
		{
			return null;
		}
		GameEntry entry = _gameLibrary.AddCustomGame(selectedPath);
		await ScanGamesAsync().ConfigureAwait(continueOnCapturedContext: false);
		return entry;
	}

	private async Task<object> AddCustomGamePathAsync(JsonElement payload)
	{
		string pathInput = payload.GetProperty("path").GetString() ?? "";
		JsonElement value;
		string? customTitle = (payload.TryGetProperty("title", out value) ? value.GetString() : null);
		GameEntry result = _gameLibrary.AddCustomGame(pathInput, customTitle);
		await ScanGamesAsync().ConfigureAwait(continueOnCapturedContext: false);
		return result;
	}

	private object AddGovernanceBlacklist(JsonElement payload)
	{
		string pattern = ReadGovernancePattern(payload);
		return _governanceCoordinator.AddBlacklist(pattern);
	}

	private object RemoveGovernanceBlacklist(JsonElement payload)
	{
		string pattern = ReadGovernancePattern(payload);
		bool removed = _governanceCoordinator.RemoveBlacklist(pattern);
		return new
		{
			ok = true,
			pattern = pattern,
			removed = removed
		};
	}

	private object BuildCpuSchedulePayload()
	{
		CpuScheduleView view = _cpuPlanService.Store.GetView();
		return new
		{
			cpuLibraryRevision = _gameDirectory.Revision,
			cpuScheduleReadable = _cpuPlanService.Store.IsReadable,
			autoImport = view.AutoImport,
			topology = BuildCpuTopologyDto(),
			games = view.Games,
			cpuScheduleExcludedGameIds = view.ExcludedGameIds,
			cpuScheduleMembershipRevision = view.MembershipRevision,
			applied = CpuVisibleState(view, _cpuApplied),
			actual = CpuVisibleState(view, _cpuActual),
			runningGameId = _activeRuntimeGame?.Id
		};
	}

	private object QueryCpuActual(JsonElement payload)
	{
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		string text = SaveStr(payload, "gameId");
		if (text.Length == 0)
		{
			text = activeRuntimeGame?.Id ?? "";
		}
		int num = SaveInt(payload, "pid", (activeRuntimeGame?.RunningPid).GetValueOrDefault());
		if (activeRuntimeGame == null || !activeRuntimeGame.IsCurrentlyRunning || activeRuntimeGame.RunningPid != num || num <= 4 || !string.Equals(text, activeRuntimeGame.Id, StringComparison.OrdinalIgnoreCase) || ResolveCpuGame(text) == null)
		{
			return new
			{
				ok = false,
				reasonCode = "target_unconfirmed"
			};
		}
		return new
		{
			ok = true,
			actual = _cpuPlanService.ReadActual(text, num)
		};
	}

	private async Task<object> SetBrightnessFastAsync(JsonElement payload)
	{
		int percent = Math.Clamp(payload.GetProperty("percent").GetInt32(), 0, 100);
		await _brightFastGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			var bRes = await Task.Run(() => _systemController.SetBrightnessFastVerified(percent)).ConfigureAwait(continueOnCapturedContext: false);
			int num = bRes.BrightnessPercent;
			SystemControlState? systemSnapshotLatest = _systemSnapshotLatest;
			if (systemSnapshotLatest != null)
			{
				systemSnapshotLatest.BrightnessPercent = num;
				_systemController.RecomputePowerFlow(systemSnapshotLatest);
				BroadcastEvent("controlValuePatched", new
				{
					kind = "brightness",
					brightnessPercent = num,
					systemDrawWatts = systemSnapshotLatest.SystemDrawWatts,
					estimatedStandbyMinutes = systemSnapshotLatest.EstimatedStandbyMinutes,
					estimatedChargerWatts = systemSnapshotLatest.EstimatedChargerWatts,
					batteryEtaMinutes = systemSnapshotLatest.BatteryEtaMinutes
				});
			}
			else
			{
				BroadcastEvent("controlValuePatched", new
				{
					kind = "brightness",
					brightnessPercent = num
				});
			}
			return new
			{
				ok = true,
				brightnessPercent = num,
				requestedPercent = bRes.SentPercent,
				readbackPercent = bRes.ReadbackPercent,
				verified = bRes.Verified
			};
		}
		finally
		{
			_brightFastGate.Release();
		}
	}

	private async Task<object> SetVolumeFastAsync(JsonElement payload)
	{
		int percent = Math.Clamp(payload.GetProperty("percent").GetInt32(), 0, 100);
		await _volFastGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			(int, bool) obj = await Task.Run(() => _systemController.SetVolumeFast(percent)).ConfigureAwait(continueOnCapturedContext: false);
			int item = obj.Item1;
			bool item2 = obj.Item2;
			SystemControlState? systemSnapshotLatest = _systemSnapshotLatest;
			if (systemSnapshotLatest != null)
			{
				systemSnapshotLatest.VolumePercent = item;
				systemSnapshotLatest.IsMuted = item2;
			}
			BroadcastEvent("controlValuePatched", new
			{
				kind = "volume",
				volumePercent = item,
				isMuted = item2
			});
			return new
			{
				ok = true,
				volumePercent = item,
				isMuted = item2
			};
		}
		finally
		{
			_volFastGate.Release();
		}
	}

	private object SetPreferredOskMode(JsonElement payload)
	{
		JsonElement value;
		string text = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("mode", out value)) ? (value.GetString() ?? "tabtip") : "tabtip");
		_configState.PreferredOskMode = (string.Equals(text.Trim(), "osk", StringComparison.OrdinalIgnoreCase) ? "osk" : "tabtip");
		ScheduleSaveSettings();
		RaiseNotice((_configState.PreferredOskMode == "osk") ? "屏幕键盘 · 传统" : "屏幕键盘 · 触摸");
		return new
		{
			ok = true,
			oskMode = _configState.PreferredOskMode
		};
	}

	private async Task RefreshGamesCacheAsync(bool restoreFound = false)
	{
		await _libraryReadGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			_libraryStatus = "loading";
			_libraryStatusMessage = "正在读取游戏库，可先使用其它功能";
			BroadcastStateSnapshot();
			List<string> filteredIds = _configState.ExcludedGameIds.ToList();
			var scanned = await Task.Run(() => _gameLibrary.ScanAllAsync(filteredIds)).ConfigureAwait(false);
			if (restoreFound && _gameLibrary.RestoreFoundOnManualScan(scanned))
				scanned = await _gameLibrary.ScanAllAsync(filteredIds).ConfigureAwait(false);
			_gameCacheView = scanned;
			_libraryStatus = "ready";
			_libraryStatusMessage = "游戏库读取完成";
		}
		catch (Exception ex)
		{
			LogDiag("game-library read failed: " + ex.Message);
			_libraryStatus = "failed";
			_libraryStatusMessage = "暂时读不到游戏库，可以重试";
			throw new InvalidOperationException(_libraryStatusMessage, ex);
		}
		finally
		{
			_libraryReadGate.Release();
			BroadcastStateSnapshot();
		}
	}

	private async Task<object> SearchArtworkAsync(JsonElement payload)
	{
		JsonElement value;
		string gameId = (payload.TryGetProperty("gameId", out value) ? (value.GetString() ?? "") : "");
		JsonElement value2;
		string keyword = (payload.TryGetProperty("keyword", out value2) ? (value2.GetString() ?? "") : "");
		if (string.IsNullOrWhiteSpace(keyword))
		{
			keyword = FindGameById(gameId)?.Title ?? "";
		}
		(bool, string, List<ArtworkCandidate>) tuple = await _artworkService.SearchAsync(keyword).ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = tuple.Item1,
			message = tuple.Item2,
			keyword = keyword,
			items = tuple.Item3
		};
	}

	private async Task<object> ApplyArtworkAsync(JsonElement payload)
	{
		JsonElement value;
		string gameId = (payload.TryGetProperty("gameId", out value) ? (value.GetString() ?? "") : "");
		JsonElement value2;
		string remoteUrl = (payload.TryGetProperty("coverUrl", out value2) ? (value2.GetString() ?? "") : "");
		(bool Ok, string Message, string? FileName) result = await _artworkService.DownloadAsync(gameId, remoteUrl).ConfigureAwait(continueOnCapturedContext: false);
		if (!result.Ok || result.FileName == null)
		{
			return new
			{
				ok = false,
				message = result.Message
			};
		}
		_gameLibrary.SetCoverOverride(gameId, result.FileName);
		await RefreshGamesCacheAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = true,
			message = result.Message,
			fileName = result.FileName
		};
	}

	private async Task<object> ImportArtworkAsync(JsonElement payload)
	{
		JsonElement value;
		string gameId = (payload.TryGetProperty("gameId", out value) ? (value.GetString() ?? "") : "");
		Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
		{
			Title = "选择封面图片",
			Filter = "图片 (*.jpg;*.jpeg;*.png;*.webp;*.bmp)|*.jpg;*.jpeg;*.png;*.webp;*.bmp|所有文件 (*.*)|*.*",
			CheckFileExists = true
		};
		if (!openFileDialog.ShowDialog().GetValueOrDefault())
		{
			return new
			{
				ok = false,
				message = "已取消"
			};
		}
		(bool Ok, string Message, string? FileName) result = _artworkService.ImportLocalFile(gameId, openFileDialog.FileName);
		if (!result.Ok || result.FileName == null)
		{
			return new
			{
				ok = false,
				message = result.Message
			};
		}
		_gameLibrary.SetCoverOverride(gameId, result.FileName);
		await RefreshGamesCacheAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = true,
			message = result.Message,
			fileName = result.FileName
		};
	}

	private async Task<object> ClearArtworkAsync(JsonElement payload)
	{
		JsonElement value;
		string gameId = (payload.TryGetProperty("gameId", out value) ? (value.GetString() ?? "") : "");
		_artworkService.DeleteCached(_gameLibrary.GetCoverOverride(gameId) ?? "");
		_gameLibrary.RemoveCoverOverride(gameId);
		await RefreshGamesCacheAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = true,
			message = "已恢复官方封面"
		};
	}

	private object ReadGameConfigAndLog(JsonElement payload)
	{
		string gameId = payload.GetProperty("gameId").GetString() ?? "";
		GameEntry gameEntry = FindGameById(gameId) ?? throw new InvalidOperationException("未找到游戏");
		InjectionManifest? injectionManifest = _injectionEngine.ReadManifest(gameEntry.TargetRenderDirectory);
		InjectionEngine.ExternalOptiScalerInfo? externalOptiScalerInfo = ((injectionManifest == null) ? _injectionEngine.DetectExternalOptiScaler(gameEntry.TargetRenderDirectory) : null);
		string? logSnippet = InjectionEngine.ReadOptiScalerLogSnippet(gameEntry.TargetRenderDirectory, 45);
		InjectionEngine.OptiScalerLogSummary logSummary = InjectionEngine.ParseOptiScalerLogSummary(gameEntry.TargetRenderDirectory);
		string path = Path.Combine(gameEntry.TargetRenderDirectory, "OptiScaler.ini");
		string? text = (File.Exists(path) ? File.ReadAllText(path) : null);
		return new
		{
			manifest = injectionManifest,
			injectionSource = ((injectionManifest != null) ? "maxtool" : ((externalOptiScalerInfo != null) ? "external" : "none")),
			externalDetected = (externalOptiScalerInfo != null),
			externalProxyFiles = externalOptiScalerInfo?.DetectedProxyFiles,
			logSnippet = logSnippet,
			logSummary = logSummary,
			iniExists = (text != null),
			iniPreview = ((text != null && text.Length > 4000) ? text.Substring(0, 4000) : text)
		};
	}

	private object SaveOptiIniOnly(JsonElement payload)
	{
		JsonElement value;
		string gameId = (payload.TryGetProperty("gameId", out value) ? (value.GetString() ?? "") : "");
		GameEntry? gameEntry = FindConfirmedGameById(gameId);
		if (gameEntry == null)
		{
			return new
			{
				ok = false,
				message = "当前目标尚未确认为游戏或未在游戏库中找到"
			};
		}
		if (!payload.TryGetProperty("config", out var value2))
		{
			return new
			{
				ok = false,
				message = "缺少配置参数"
			};
		}
		OptiScalerConfig config = JsonSerializer.Deserialize<OptiScalerConfig>(value2.GetRawText(), new JsonSerializerOptions
		{
			PropertyNameCaseInsensitive = true
		}) ?? new OptiScalerConfig();
		InjectionResult injectionResult = _injectionEngine.SaveIniOnly(gameEntry, config);
		_gameLibrary.RefreshInjectionStatus(gameEntry);
		if (_activeRuntimeGame?.Id == gameEntry.Id)
		{
			_gameLibrary.RefreshInjectionStatus(_activeRuntimeGame);
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = injectionResult.Success,
			message = injectionResult.Message
		};
	}

	private int? GetRunningGamePidHint()
	{
		GameEntry? g = _activeRuntimeGame;
		if (g != null && g.IsCurrentlyRunning && g.RunningPid.HasValue && g.RunningPid.Value > 4)
		{
			return g.RunningPid.Value;
		}
		return null;
	}

	internal void RememberFrameForeground(nint preferredHwnd = 0)
	{
		if (preferredHwnd != 0)
		{
			_frameSelection.RememberWindow(preferredHwnd);
		}
		_frameSelection.Current(GetRunningGamePidHint());
	}

	private FrayxelStatusDto GetForegroundFrameStatus()
	{
		FrayxelStatusDto status = _frayxelService.GetStatus();
		FrameCaptureTarget? frameCaptureTarget = _frameSelection.Current(GetRunningGamePidHint());
		status.TargetToken = ForegroundCaptureSelection.Token(frameCaptureTarget);
		if (!status.Running)
		{
			status.TargetTitle = frameCaptureTarget?.Title ?? "";
		}
		return status;
	}

	private FrameCaptureTarget? ResolveFrameCaptureTarget(JsonElement payload, bool stopping = false)
	{
		JsonElement value;
		string? text = ((payload.TryGetProperty("targetToken", out value) && value.ValueKind == JsonValueKind.String) ? value.GetString() : null);
		if (!stopping)
		{
			FrameCaptureTarget? live = _frameSelection.Current(GetRunningGamePidHint());
			return ForegroundCaptureSelection.Match(live, text) ?? live;
		}
		return _frayxelService.BoundTarget(text);
	}

	private static void RestoreTargetWindowFocusForFrameGen(FrameCaptureTarget? target)
	{
		if (target == null || target.Window == 0)
		{
			return;
		}
		try
		{
			nint fg = Win32Interop.NativeGetForegroundWindow();
			if (fg != 0)
			{
				Win32Interop.NativeGetWindowThreadProcessId(fg, out uint fgPid);
				if (fgPid != (uint)Environment.ProcessId)
				{
					return;
				}
			}
			Win32Interop.RestoreWindowFocusIfValid(target.Window);
			Win32Interop.ForceForegroundWindow(target.Window, makeTopmost: false);
		}
		catch
		{
		}
	}

	private object SetFrayxelConfig(JsonElement payload)
	{
		int? multiplier = null;
		string? text = null;
		bool? flag = null;
		bool? adaptiveEnabled = null;
		int? targetFps = null;
		string? text2 = null;
		bool? smartGuard = null;
		if (payload.TryGetProperty("multiplier", out var value) && value.TryGetInt32(out var value2))
		{
			multiplier = Math.Clamp(value2, 2, 6);
		}
		if (payload.TryGetProperty("mode", out var value3) && value3.ValueKind == JsonValueKind.String)
		{
			text = FrayxelFrameGenService.NormalizeMode(value3.GetString());
		}
		if (payload.TryGetProperty("running", out var value4) && (value4.ValueKind == JsonValueKind.True || value4.ValueKind == JsonValueKind.False))
		{
			flag = value4.GetBoolean();
		}
		if (payload.TryGetProperty("adaptiveEnabled", out var value5) && (value5.ValueKind == JsonValueKind.True || value5.ValueKind == JsonValueKind.False))
		{
			adaptiveEnabled = value5.GetBoolean();
		}
		if (payload.TryGetProperty("targetFps", out var value6) && value6.TryGetInt32(out var value7))
		{
			targetFps = Math.Clamp(value7, 60, 240);
		}
		if (payload.TryGetProperty("gpuLuid", out var value8) && value8.ValueKind == JsonValueKind.String)
		{
			text2 = value8.GetString() ?? string.Empty;
		}
		if (payload.TryGetProperty("smartGuard", out var value9) && (value9.ValueKind == JsonValueKind.True || value9.ValueKind == JsonValueKind.False))
		{
			smartGuard = value9.GetBoolean();
		}
		FrameCaptureTarget? target = ResolveFrameCaptureTarget(payload, flag == false);
		var (flag2, text3) = _frayxelService.ApplyLiveUpdate(multiplier, text, flag, target, adaptiveEnabled, targetFps, text2, smartGuard);
		if (flag2)
		{
			FrayxelStatusDto status = _frayxelService.GetStatus();
			if (multiplier.HasValue || text != null || adaptiveEnabled.HasValue || targetFps.HasValue || text2 != null || smartGuard.HasValue)
			{
				_configState.FrayxelMultiplier = status.Multiplier;
				_configState.FrayxelMode = status.Mode;
				_configState.FrayxelAdaptiveEnabled = status.AdaptiveEnabled;
				_configState.FrayxelTargetFps = status.TargetFps;
				_configState.FrayxelGpuLuid = status.GpuLuid;
				_configState.FrayxelSmartGuard = status.SmartGuard;
				PersistSettingsNow();
			}
			if (status.Running)
			{
				if (flag == true)
				{
					RestoreTargetWindowFocusForFrameGen(target);
				}
				string text4 = ApplyFrayxelSmartGuard(target, status);
				if (!string.IsNullOrWhiteSpace(text4))
				{
					text3 = text3 + " · " + text4;
				}
			}
			else
			{
				RestoreFrayxelSmartRtssLimit();
			}
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = flag2,
			message = text3,
			status = _frayxelService.GetStatus()
		};
	}

	private string ApplyFrayxelSmartGuard(FrameCaptureTarget? target, FrayxelStatusDto status)
	{
		if (!status.SmartGuard)
		{
			RestoreFrayxelSmartRtssLimit();
			_frayxelService.SetSmartNotice(string.Empty);
			return string.Empty;
		}
		List<string> list = new List<string>();
		try
		{
			GameEntry? activeGameSnapshot = ActiveGameSnapshot;
			if (activeGameSnapshot != null && activeGameSnapshot.Injection.IsInjected)
			{
				string text = (activeGameSnapshot.Injection.AppliedConfig?.FgType ?? string.Empty).Trim().ToLowerInvariant();
				if (!string.IsNullOrEmpty(text) && text != "none" && text != "off" && ((target != null && !string.IsNullOrWhiteSpace(activeGameSnapshot.Title) && (target.Title.Contains(activeGameSnapshot.Title, StringComparison.OrdinalIgnoreCase) || activeGameSnapshot.Title.Contains(target.Title, StringComparison.OrdinalIgnoreCase))) || activeGameSnapshot.IsCurrentlyRunning))
				{
					list.Add("检测到游戏已启用 OptiScaler 插帧，建议仅保留一套插帧以避免画面重影");
				}
			}
		}
		catch
		{
		}
		try
		{
			if (target != null && _rtssReader.IsRtssProcessRunning())
			{
				int? globalFramerateLimit = _rtssReader.GetGlobalFramerateLimit(forceProbe: true);
				bool frayxelManagedRtssLimit;
				int frayxelSavedRtssLimit;
				int frayxelAppliedRtssLimit;
				lock (_frayxelGuardGate)
				{
					frayxelManagedRtssLimit = _frayxelManagedRtssLimit;
					frayxelSavedRtssLimit = _frayxelSavedRtssLimit;
					frayxelAppliedRtssLimit = _frayxelAppliedRtssLimit;
				}
				if (frayxelManagedRtssLimit && frayxelAppliedRtssLimit > 0 && globalFramerateLimit.HasValue && globalFramerateLimit.Value != frayxelAppliedRtssLimit)
				{
					lock (_frayxelGuardGate)
					{
						_frayxelManagedRtssLimit = false;
						_frayxelAppliedRtssLimit = 0;
					}
					list.Add($"检测到你已手动修改 RTSS 锁帧为 {globalFramerateLimit.Value} FPS，智能锁帧已自动让路");
				}
				else
				{
				int? num = ResolveTargetWindowRefreshHz(target.Window);
				if (!num.HasValue)
				{
					list.Add("未确认目标窗口所在屏幕刷新率，跳过自动锁底帧");
				}
				else if (globalFramerateLimit.HasValue)
				{
					int value = num.Value;
					int num2 = (frayxelManagedRtssLimit ? frayxelSavedRtssLimit : globalFramerateLimit.Value);
					int num3 = ((num2 > 0 && num2 < value) ? num2 : value);
					int num4 = (status.AdaptiveEnabled ? Math.Clamp(status.TargetFps / 2, 30, Math.Max(30, num3 - 4)) : Math.Clamp((int)Math.Floor(((double)num3 - 2.0) / (double)Math.Max(2, status.Multiplier)), 30, Math.Max(30, num3 - 2)));
					if (frayxelManagedRtssLimit || globalFramerateLimit.Value == 0 || globalFramerateLimit.Value > num4)
					{
						var (flag, num5, _) = _rtssReader.SetGlobalFramerateLimit(num4);
						if (flag && num5 == num4)
						{
							int frayxelSavedRtssLimit2;
							lock (_frayxelGuardGate)
							{
								if (!_frayxelManagedRtssLimit)
								{
									_frayxelSavedRtssLimit = globalFramerateLimit.Value;
									_frayxelManagedRtssLimit = true;
								}
								_frayxelAppliedRtssLimit = num4;
								frayxelSavedRtssLimit2 = _frayxelSavedRtssLimit;
							}
							list.Add((frayxelSavedRtssLimit2 > 0) ? $"已临时锁底帧 {num4} FPS（停后还原 {frayxelSavedRtssLimit2}）" : $"已联动锁底帧 {num4} FPS（屏幕 {value}Hz）");
						}
					}
				}
				}
			}
		}
		catch
		{
		}
		string text2 = string.Join("；", list);
		_frayxelService.SetSmartNotice(text2);
		return text2;
	}

	private void RestoreFrayxelSmartRtssLimit()
	{
		int frayxelSavedRtssLimit;
		int frayxelAppliedRtssLimit;
		lock (_frayxelGuardGate)
		{
			if (!_frayxelManagedRtssLimit)
			{
				return;
			}
			frayxelSavedRtssLimit = _frayxelSavedRtssLimit;
			frayxelAppliedRtssLimit = _frayxelAppliedRtssLimit;
		}
		try
		{
			if (!_rtssReader.IsRtssProcessRunning())
			{
				// RTSS 临时退出时保留恢复责任，待 RTSS 回归后再核对原值还原
				return;
			}
			int? globalFramerateLimit = _rtssReader.GetGlobalFramerateLimit(forceProbe: true);
			if (!globalFramerateLimit.HasValue)
			{
				return;
			}
			if (frayxelAppliedRtssLimit > 0 && globalFramerateLimit.Value != frayxelAppliedRtssLimit)
			{
				lock (_frayxelGuardGate)
				{
					_frayxelManagedRtssLimit = false;
					_frayxelAppliedRtssLimit = 0;
					return;
				}
			}
			var (flag, num, _) = _rtssReader.SetGlobalFramerateLimit(Math.Max(0, frayxelSavedRtssLimit));
			if (!flag || num != Math.Max(0, frayxelSavedRtssLimit))
			{
				return;
			}
			lock (_frayxelGuardGate)
			{
				_frayxelManagedRtssLimit = false;
				_frayxelAppliedRtssLimit = 0;
			}
		}
		catch
		{
		}
	}

	private int? ResolveTargetWindowRefreshHz(nint hwnd)
	{
		return SystemControlService.TryGetMonitorRefreshRateHz(hwnd);
	}

	private object OpenLosslessScalingQuick()
	{
		try
		{
			LosslessScalingFallback.Availability availability = _steamLossless.Probe(fresh: true);
			if (!availability.Installed)
			{
				return new
				{
					ok = false,
					message = "未检测到 Steam 正版小黄鸭 (Lossless Scaling)"
				};
			}
			if (availability.ProcessState == "unknown")
			{
				return new
				{
					ok = false,
					message = "小黄鸭可能正以管理员权限运行，请直接切换窗口或点系统托盘图标打开"
				};
			}
			if (availability.ProcessState == "open")
			{
				bool flag = TryBringProcessWindowToFront("LosslessScaling");
				return new
				{
					ok = true,
					message = (flag ? "已将小黄鸭窗口切换至前台" : "小黄鸭已在后台运行中")
				};
			}
			_steamLossless.RequestOpen();
			return new
			{
				ok = true,
				message = "已通过 Steam 启动小黄鸭"
			};
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				message = "打开小黄鸭失败：" + ex.Message
			};
		}
	}

	private static bool TryBringProcessWindowToFront(string processName)
	{
		try
		{
			Process[] processesByName = Process.GetProcessesByName(processName);
			foreach (Process process in processesByName)
			{
				using (process)
				{
					nint mainWindowHandle = process.MainWindowHandle;
					if (mainWindowHandle == 0)
					{
						continue;
					}
					Win32Interop.RestoreWindowFocusIfValid(mainWindowHandle);
					Win32Interop.ForceForegroundWindow(mainWindowHandle, makeTopmost: false);
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	private object ToggleFrayxel(JsonElement payload)
	{
		JsonElement value;
		int value2;
		int? overrideMultiplier = ((payload.TryGetProperty("multiplier", out value) && value.TryGetInt32(out value2)) ? new int?(Math.Clamp(value2, 2, 6)) : null);
		JsonElement value3;
		string? text = ((payload.TryGetProperty("mode", out value3) && value3.ValueKind == JsonValueKind.String) ? FrayxelFrameGenService.NormalizeMode(value3.GetString()) : null);
		JsonElement value4;
		bool flag = payload.TryGetProperty("stopping", out value4) && value4.ValueKind == JsonValueKind.True;
		if (flag != _frayxelService.IsRunning)
		{
			return new
			{
				ok = false,
				message = "插帧状态已变化，请重新选择"
			};
		}
		FrameCaptureTarget? target = ResolveFrameCaptureTarget(payload, flag);
		var (flag2, text2) = _frayxelService.Toggle(overrideMultiplier, text, target);
		if (flag2)
		{
			FrayxelStatusDto status = _frayxelService.GetStatus();
			if (overrideMultiplier.HasValue || text != null)
			{
				_configState.FrayxelMultiplier = status.Multiplier;
				_configState.FrayxelMode = status.Mode;
				PersistSettingsNow();
			}
			if (status.Running)
			{
				RestoreTargetWindowFocusForFrameGen(target);
				string text3 = ApplyFrayxelSmartGuard(target, status);
				if (!string.IsNullOrWhiteSpace(text3))
				{
					text2 = text2 + " · " + text3;
				}
			}
			else
			{
				RestoreFrayxelSmartRtssLimit();
			}
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = flag2,
			message = text2,
			status = _frayxelService.GetStatus()
		};
	}

	private async Task<object> UpdateAllComponentsAsync()
	{
		string mirrorPrefix = _configState.PluginDownloadMirrorPrefix;
		List<ComponentInfo> list = (from c in _componentManager.GetComponents()
			where c.HasUpdate
			select c).ToList();
		if (list.Count == 0)
		{
			return new
			{
				ok = true,
				updated = 0,
				failed = 0,
				message = "所有已安装组件均已是最新版本"
			};
		}
		List<string> done = new List<string>();
		List<string> errs = new List<string>();
		foreach (ComponentInfo item in list)
		{
			try
			{
				ThrottledProgress progress = new ThrottledProgress(delegate(double pct)
				{
					BroadcastEvent("componentProgress", new
					{
						slot = item.Slot.ToString(),
						percent = Math.Round(pct, 1)
					});
				}, 1.0, 120L);
				await _componentManager.InstallOrUpdateAsync(item.Slot, progress, mirrorPrefix).ConfigureAwait(continueOnCapturedContext: false);
				done.Add(item.DisplayName);
			}
			catch (Exception ex)
			{
				errs.Add(item.DisplayName + ": " + ex.Message);
			}
			finally
			{
				BroadcastEvent("componentProgress", new
				{
					slot = item.Slot.ToString(),
					percent = 0,
					done = true
				});
			}
		}
		await _communityCompatCache.SyncAsync(mirrorPrefix, force: true).ConfigureAwait(continueOnCapturedContext: false);
		BroadcastStateSnapshot();
		return new
		{
			ok = (errs.Count == 0),
			updated = done.Count,
			failed = errs.Count,
			message = ((errs.Count == 0) ? $"已全部更新完成（{done.Count} 项）" : $"已更新 {done.Count} 项，失败 {errs.Count} 项：{string.Join("；", errs)}")
		};
	}

	private async Task<ComponentInfo> InstallComponentAsync(JsonElement payload)
	{
		string text = payload.GetProperty("slot").GetString() ?? "";
		if (!Enum.TryParse<ComponentSlot>(text, out var slot))
		{
			throw new ArgumentException("未知组件槽位: " + text);
		}
		if (!_activeComponentSlots.TryAdd(slot, 1))
		{
			throw new InvalidOperationException($"组件 {slot} 正在下载或导入中，请稍候完成后再试");
		}
		string mirrorPrefix = _configState.PluginDownloadMirrorPrefix;
		try
		{
			return await Task.Run(async delegate
			{
				try
				{
					ThrottledProgress progress = new ThrottledProgress(delegate(double pct)
					{
						BroadcastEvent("componentProgress", new
						{
							slot = slot.ToString(),
							percent = Math.Round(pct, 1)
						});
					}, 1.0, 120L);
					ComponentInfo result = await _componentManager.InstallOrUpdateAsync(slot, progress, mirrorPrefix).ConfigureAwait(continueOnCapturedContext: false);
					BroadcastStateSnapshot();
					return result;
				}
				finally
				{
					BroadcastEvent("componentProgress", new
					{
						slot = slot.ToString(),
						percent = 0,
						done = true
					});
				}
			}).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (Exception ex)
		{
			string value = ((ex is TaskCanceledException || ex is TimeoutException || ex is HttpRequestException) ? "连不上 GitHub（网络不通或被拦截）" : ex.Message);
			throw new InvalidOperationException($"组件 {slot} 下载失败：{value}。可在同一行点「离线包」，手动导入已下载的压缩包。");
		}
		finally
		{
			_activeComponentSlots.TryRemove(slot, out _);
		}
	}

	private async Task<ComponentInfo?> ImportComponentFileAsync(JsonElement payload)
	{
		string text = payload.GetProperty("slot").GetString() ?? "";
		if (!Enum.TryParse<ComponentSlot>(text, out var slot))
		{
			throw new ArgumentException("未知组件槽位: " + text);
		}
		if (!_activeComponentSlots.TryAdd(slot, 1))
		{
			throw new InvalidOperationException($"组件 {slot} 正在下载或导入中，请稍候完成后再试");
		}
		try
		{
			string? file = null;
			await _uiThread.InvokeAsync(delegate
			{
				using (QamDialogGuard.BeginScope())
				{
					Window? window = PickDialogOwner();
					Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
					{
						Title = $"导入 {slot} 离线包或二进制文件",
						Filter = "组件压缩包或二进制 (*.7z;*.zip;*.dll;*.asi)|*.7z;*.zip;*.dll;*.asi|所有文件 (*.*)|*.*"
					};
					if (((window != null) ? openFileDialog.ShowDialog(window) : openFileDialog.ShowDialog()).GetValueOrDefault())
					{
						file = openFileDialog.FileName;
					}
				}
			});
			if (string.IsNullOrWhiteSpace(file))
			{
				return null;
			}
			ComponentInfo result = _componentManager.ImportLocalPackage(slot, file);
			BroadcastStateSnapshot();
			return result;
		}
		finally
		{
			_activeComponentSlots.TryRemove(slot, out _);
		}
	}

	private object PickBackgroundImage()
	{
		try
		{
			using (QamDialogGuard.BeginScope())
			{
				Window? window = PickDialogOwner();
				Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
				{
					Title = "选择自定义背景图",
					Filter = "图片文件|*.jpg;*.jpeg;*.png;*.webp;*.bmp|所有文件|*.*",
					CheckFileExists = true
				};
				if (!((window != null) ? openFileDialog.ShowDialog(window) : openFileDialog.ShowDialog()).GetValueOrDefault())
				{
					return new
					{
						ok = false,
						canceled = true,
						message = "已取消"
					};
				}
				string fileName = openFileDialog.FileName;
				FileInfo fileInfo = new FileInfo(fileName);
				if (!fileInfo.Exists || fileInfo.Length > 41943040)
				{
					return new
					{
						ok = false,
						message = "文件不存在或超过 40MB"
					};
				}
				string text = BackgroundWallpaperDir();
				Directory.CreateDirectory(text);
				string ext = Path.GetExtension(fileName).ToLowerInvariant();
				if (ext is not (".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp")) throw new InvalidDataException("请选择支持的图片格式");
				string text3 = "wallpaper." + Guid.NewGuid().ToString("N") + ext;
				lock (_wallGate)
				{
					string destPath = Path.Combine(text, text3);
					if (!TrySaveOptimizedWallpaper(fileName, fileInfo.Length, ext, ref text3, ref destPath))
					{
						File.Copy(fileName, destPath, overwrite: false);
					}
					if (_candidate != null) DiscardWallpaper(_candidate);
					_candidate = text3;
					_candidateSource = fileName;
				}
				return new
				{
					ok = true,
					fileName = text3,
					url = BackgroundWallpaperUrl(text3)
				};
			}
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				message = ex.Message
			};
		}
	}

	private static bool TrySaveOptimizedWallpaper(string sourcePath, long sourceBytes, string ext, ref string fileName, ref string destPath)
	{
		if (ext == ".webp")
		{
			return false;
		}
		try
		{
			using System.Drawing.Image src = System.Drawing.Image.FromFile(sourcePath);
			bool tooLarge = src.Width > 1920 || src.Height > 1200 || sourceBytes > 1572864;
			if (!tooLarge)
			{
				return false;
			}
			double scale = Math.Min(1.0, Math.Min(1920.0 / Math.Max(1, src.Width), 1200.0 / Math.Max(1, src.Height)));
			int targetW = Math.Max(1, (int)Math.Round(src.Width * scale));
			int targetH = Math.Max(1, (int)Math.Round(src.Height * scale));
			bool keepPng = ext == ".png" && System.Drawing.Image.IsAlphaPixelFormat(src.PixelFormat);
			string outExt = keepPng ? ".png" : ".jpg";
			string newFile = "wallpaper." + Guid.NewGuid().ToString("N") + outExt;
			string newDest = Path.Combine(Path.GetDirectoryName(destPath) ?? BackgroundWallpaperDir(), newFile);
			using System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(targetW, targetH);
			using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
			{
				g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
				g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
				g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
				g.DrawImage(src, 0, 0, targetW, targetH);
			}
			if (keepPng)
			{
				bmp.Save(newDest, System.Drawing.Imaging.ImageFormat.Png);
			}
			else
			{
				System.Drawing.Imaging.ImageCodecInfo? jpeg = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders()
					.FirstOrDefault(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
				if (jpeg != null)
				{
					using var ep = new System.Drawing.Imaging.EncoderParameters(1);
					ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L);
					bmp.Save(newDest, jpeg, ep);
				}
				else
				{
					bmp.Save(newDest, System.Drawing.Imaging.ImageFormat.Jpeg);
				}
			}
			fileName = newFile;
			destPath = newDest;
			return true;
		}
		catch
		{
			return false;
		}
	}

	private readonly object _wallGate = new();
	private string? _candidate;
	private string _candidateSource = "";
	private static void DiscardWallpaper(string file)
	{
		if (!file.StartsWith("wallpaper.", StringComparison.OrdinalIgnoreCase) || file != Path.GetFileName(file)) return;
		try { File.Delete(Path.Combine(BackgroundWallpaperDir(), file)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
	}
	private object ClearBackgroundImage() => CommitBackground("");
	private object CommitBackground(string file)
	{
		lock (_wallGate)
		lock (_saveGate)
		{
			if (file.Length != 0 && file != _candidate) return new { ok = false, message = "已切换到其他背景，请重选" };
			var previous = (_configState.BackgroundImagePath, _configState.BackgroundImageSourcePath);
			try
			{
				_configState.BackgroundImagePath = file;
				_configState.BackgroundImageSourcePath = file.Length == 0 ? "" : _candidateSource;
				PersistSettingsNow();
			}
			catch (Exception ex)
			{
				(_configState.BackgroundImagePath, _configState.BackgroundImageSourcePath) = previous;
				return new { ok = false, message = ex.Message };
			}
			if (previous.BackgroundImagePath is { Length: > 0 } old && old != file) DiscardWallpaper(old);
			if (_candidate != null && _candidate != file) DiscardWallpaper(_candidate);
			_candidate = null;
			return new { ok = true };
		}
	}

	private static string BackgroundWallpaperDir()
	{
		return Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "wallpaper");
	}

	private static string BackgroundWallpaperDataUrl(string fileName)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(fileName))
			{
				return string.Empty;
			}
			string path = Path.Combine(BackgroundWallpaperDir(), Path.GetFileName(fileName));
			if (!File.Exists(path))
			{
				return string.Empty;
			}
			byte[] array = File.ReadAllBytes(path);
			if (array.Length == 0 || array.Length > 25165824)
			{
				return string.Empty;
			}
			string text;
			switch (Path.GetExtension(path).ToLowerInvariant())
			{
			case ".jpg":
			case ".jpeg":
				text = "image/jpeg";
				break;
			case ".webp":
				text = "image/webp";
				break;
			case ".bmp":
				text = "image/bmp";
				break;
			default:
				text = "image/png";
				break;
			}
			string text2 = text;
			return "data:" + text2 + ";base64," + Convert.ToBase64String(array);
		}
		catch
		{
			return string.Empty;
		}
	}

	private object GetBackgroundImage()
	{
		string backgroundImagePath = _configState.BackgroundImagePath;
		if (string.IsNullOrWhiteSpace(backgroundImagePath))
		{
			return new
			{
				ok = true,
				url = string.Empty
			};
		}
		string fileName = Path.GetFileName(backgroundImagePath);
		string path = Path.Combine(BackgroundWallpaperDir(), fileName);
		if (!File.Exists(path))
		{
			return new
			{
				ok = true,
				url = string.Empty
			};
		}
		long ticks = File.GetLastWriteTimeUtc(path).Ticks;
		return new
		{
			ok = true,
			url = $"https://{"wallpaper.ansondtrl.local"}/{Uri.EscapeDataString(fileName)}?t={ticks}"
		};
	}

	private object PickHotkeyApp()
	{
		using (QamDialogGuard.BeginScope())
		{
			Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
			{
				Title = "选择要一键启动的程序",
				Filter = "程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
				CheckFileExists = true
			};
			if (!openFileDialog.ShowDialog().GetValueOrDefault())
			{
				return new
				{
					ok = false,
					cancelled = true
				};
			}
			_configState.LaunchAppPath = openFileDialog.FileName;
			PersistSettingsNow();
			BroadcastStateSnapshot();
			return new
			{
				ok = true,
				path = openFileDialog.FileName,
				fileName = Path.GetFileName(openFileDialog.FileName)
			};
		}
	}

	private object PickTargetFile()
	{
		using (QamDialogGuard.BeginScope())
		{
			Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
			{
				Title = "选择要打开的 程序 / 文件",
				Filter = "程序与快捷方式 (*.exe;*.lnk;*.bat;*.cmd;*.ps1;*.url)|*.exe;*.lnk;*.bat;*.cmd;*.ps1;*.url|所有文件 (*.*)|*.*",
				CheckFileExists = true
			};
			if (!openFileDialog.ShowDialog().GetValueOrDefault())
			{
				return new
				{
					ok = false,
					cancelled = true
				};
			}
			return new
			{
				ok = true,
				path = openFileDialog.FileName,
				fileName = Path.GetFileName(openFileDialog.FileName)
			};
		}
	}

	private void EnsureCustomHotkeySlot(int index)
	{
		lock (_saveGate)
		{
			AppSettings configState = _configState;
			if (configState.CustomHotkeys == null)
			{
				List<CustomHotkeyBinding> list2 = (configState.CustomHotkeys = new List<CustomHotkeyBinding>());
			}
			while (_configState.CustomHotkeys.Count <= index)
			{
				_configState.CustomHotkeys.Add(new CustomHotkeyBinding
				{
					Id = Guid.NewGuid().ToString("N").Substring(0, 8)
				});
			}
		}
	}

	private object SaveCustomHotkeys(JsonElement payload)
	{
		List<CustomHotkeyBinding> list = new List<CustomHotkeyBinding>();
		if (payload.TryGetProperty("items", out var value) && value.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement item in value.EnumerateArray())
			{
				if (list.Count >= 10)
				{
					break;
				}
				if (item.ValueKind == JsonValueKind.Object)
				{
					JsonElement value2;
					JsonElement value3;
					JsonElement value4;
					CustomHotkeyBinding customHotkeyBinding = new CustomHotkeyBinding
					{
						Id = ((item.TryGetProperty("id", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? "") : ""),
						Label = ((item.TryGetProperty("label", out value3) && value3.ValueKind == JsonValueKind.String) ? (value3.GetString() ?? "") : ""),
						TargetPath = ((item.TryGetProperty("targetPath", out value4) && value4.ValueKind == JsonValueKind.String) ? (value4.GetString() ?? "") : "")
					};
					if (string.IsNullOrEmpty(customHotkeyBinding.Id))
					{
						customHotkeyBinding.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
					}
					if (item.TryGetProperty("hotkey", out var value5) && value5.ValueKind == JsonValueKind.Object)
					{
						customHotkeyBinding.Hotkey = new HotkeyBinding
						{
							Modifiers = ((value5.TryGetProperty("modifiers", out var value6) && value6.ValueKind == JsonValueKind.Number) ? ((uint)value6.GetInt32()) : 0u),
							VirtualKey = ((value5.TryGetProperty("virtualKey", out var value7) && value7.ValueKind == JsonValueKind.Number) ? ((uint)value7.GetInt32()) : 0u),
							DisplayText = ((value5.TryGetProperty("displayText", out var value8) && value8.ValueKind == JsonValueKind.String) ? (value8.GetString() ?? "") : "")
						};
					}
					list.Add(customHotkeyBinding);
				}
			}
		}
		lock (_saveGate)
		{
			_configState.CustomHotkeys = list;
			PersistSettingsNow();
		}
		_inputHubService.UpdateSettings(_configState);
		_inputHubService.RegisterGlobalHotkeys();
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			count = list.Count
		};
	}

	private object PreviewNotice(JsonElement payload)
	{
		JsonElement value;
		string arg = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("kind", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? "power") : "power");
		JsonElement value2;
		string? arg2 = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("style", out value2) && value2.ValueKind == JsonValueKind.String) ? NoticeStyleCatalog.Normalize(value2.GetString()) : null);
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("scalePercent", out var valueScale) && valueScale.TryGetInt32(out int rawScale))
		{
			_configState.NoticeScalePercent = NormalizeNoticeScale(rawScale);
		}
		this.NoticePreviewRequested?.Invoke(arg, arg2);
		return new
		{
			ok = true
		};
	}

	private object ShowNotice(JsonElement payload)
	{
		if (payload.ValueKind != JsonValueKind.Object)
		{
			return new
			{
				ok = false,
				error = "请求参数格式错误"
			};
		}
		string text = ((payload.TryGetProperty("message", out var value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? "") : "");
		text = text.Trim();
		if (text.Length == 0)
		{
			return new
			{
				ok = false,
				error = "提示内容不能为空"
			};
		}
		if (text.Length > 200)
		{
			text = text.Substring(0, 200);
		}
		JsonElement value2;
		string kind = ((payload.TryGetProperty("kind", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? "info") : "info");
		RaiseNotice(text);
		return new
		{
			ok = true,
			kind = kind
		};
	}

	private static readonly HashSet<string> AllowedUiLayoutBackupKeys = new HashSet<string>(StringComparer.Ordinal)
	{
		"maxTool.homeFreeCanvas.v1",
		"maxTool.homeHiddenSubItems.v1",
		"maxTool.homeSubOrder.v1",
		"maxTool.homeLayoutProfiles.v1",
		"maxTool.homePresentation.v2",
		"maxTool.qamFreeGrid.v4",
		"maxTool.consoleNavPosition",
		"maxtool.fanCalibration.v2"
	};

	private static readonly object UiLayoutBackupGate = new object();

	internal static bool IsAllowedUiLayoutBackupKey(string? key)
	{
		return !string.IsNullOrWhiteSpace(key) && AllowedUiLayoutBackupKeys.Contains(key);
	}

	private static string ResolveUiLayoutBackupPath()
	{
		return Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "layout-state.json");
	}

	private object LoadUiLayoutBackup()
	{
		try
		{
			string path = ResolveUiLayoutBackupPath();
			lock (UiLayoutBackupGate)
			{
				if (!File.Exists(path))
				{
					return new { ok = true, found = false, entries = new Dictionary<string, string>() };
				}
				string raw = File.ReadAllText(path, Encoding.UTF8);
				using JsonDocument doc = JsonDocument.Parse(raw);
				Dictionary<string, string> entries = new Dictionary<string, string>(StringComparer.Ordinal);
				if (doc.RootElement.ValueKind == JsonValueKind.Object &&
					doc.RootElement.TryGetProperty("entries", out JsonElement entriesEl) &&
					entriesEl.ValueKind == JsonValueKind.Object)
				{
					foreach (JsonProperty prop in entriesEl.EnumerateObject())
					{
						if (IsAllowedUiLayoutBackupKey(prop.Name) && prop.Value.ValueKind == JsonValueKind.String)
						{
							string? val = prop.Value.GetString();
							if (!string.IsNullOrEmpty(val))
							{
								entries[prop.Name] = val;
							}
						}
					}
				}
				return new { ok = true, found = entries.Count > 0, entries };
			}
		}
		catch (Exception ex)
		{
			LogDiag("loadUiLayoutBackup failed: " + ex.Message);
			return new { ok = false, found = false, entries = new Dictionary<string, string>(), error = ex.Message };
		}
	}

	private object SaveUiLayoutBackup(JsonElement payload)
	{
		try
		{
			Dictionary<string, string> entries = new Dictionary<string, string>(StringComparer.Ordinal);
			if (payload.ValueKind == JsonValueKind.Object &&
				payload.TryGetProperty("entries", out JsonElement entriesEl) &&
				entriesEl.ValueKind == JsonValueKind.Object)
			{
				foreach (JsonProperty prop in entriesEl.EnumerateObject())
				{
					if (IsAllowedUiLayoutBackupKey(prop.Name) && prop.Value.ValueKind == JsonValueKind.String)
					{
						string? val = prop.Value.GetString();
						if (!string.IsNullOrEmpty(val) && val.Length <= 262144)
						{
							entries[prop.Name] = val;
						}
					}
				}
			}
			bool allowEmpty = payload.ValueKind == JsonValueKind.Object &&
				payload.TryGetProperty("allowEmpty", out JsonElement allowEl) &&
				allowEl.ValueKind == JsonValueKind.True;
			if (entries.Count == 0 && !allowEmpty)
			{
				return new { ok = false, error = "拒绝使用空布局覆盖已有磁盘备份" };
			}
			string serialized = JsonSerializer.Serialize(new
			{
				version = 1,
				updatedUtc = DateTime.UtcNow.ToString("O"),
				entries
			});
			if (Encoding.UTF8.GetByteCount(serialized) > 524288)
			{
				return new { ok = false, error = "布局备份体积超过 512 KB 上限" };
			}
			string path = ResolveUiLayoutBackupPath();
			string? dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrWhiteSpace(dir))
			{
				Directory.CreateDirectory(dir);
			}
			lock (UiLayoutBackupGate)
			{
				string tmp = path + ".tmp";
				File.WriteAllText(tmp, serialized, Encoding.UTF8);
				File.Move(tmp, path, overwrite: true);
			}
			return new { ok = true, count = entries.Count };
		}
		catch (Exception ex)
		{
			LogDiag("saveUiLayoutBackup failed: " + ex.Message);
			return new { ok = false, error = ex.Message };
		}
	}

	private object SetNoticePrefs(JsonElement payload)
	{
		bool flag = payload.TryGetProperty("powerChangeEnabled", out var value);
		if (flag)
		{
			flag = (int)(value.ValueKind - 5) <= 1;
		}
		if (flag)
		{
			_configState.NoticePowerChangeEnabled = value.GetBoolean();
		}
		flag = payload.TryGetProperty("capsLockEnabled", out var value2);
		if (flag)
		{
			flag = (int)(value2.ValueKind - 5) <= 1;
		}
		if (flag)
		{
			_configState.NoticeCapsLockEnabled = value2.GetBoolean();
		}
		flag = payload.TryGetProperty("batteryLowEnabled", out var value3);
		if (flag)
		{
			flag = (int)(value3.ValueKind - 5) <= 1;
		}
		if (flag)
		{
			_configState.NoticeBatteryLowEnabled = value3.GetBoolean();
		}
		if (payload.TryGetProperty("batteryLowPercent", out var value4) && value4.ValueKind == JsonValueKind.Number)
		{
			_configState.NoticeBatteryLowPercent = Math.Clamp(value4.GetInt32(), 5, 60);
		}
		if (payload.TryGetProperty("durationMs", out var value5) && value5.ValueKind == JsonValueKind.Number)
		{
			_configState.NoticeDurationMs = Math.Clamp(value5.GetInt32(), 600, 15000);
		}
		if (payload.TryGetProperty("position", out var value6))
		{
			string? @string = value6.GetString();
			if (@string != null && @string.Length > 0)
			{
				_configState.NoticePosition = @string;
			}
		}
		if (payload.TryGetProperty("tdpStepWatts", out var value7) && value7.ValueKind == JsonValueKind.Number)
		{
			_configState.HotkeyTdpStepWatts = Math.Clamp(value7.GetInt32(), 1, 30);
		}
		PersistSettingsNow();
		this.NoticeAppearanceChanged?.Invoke();
		BroadcastStateSnapshot();
		return new
		{
			ok = true
		};
	}

	private static string BackgroundWallpaperUrl(string fileName)
	{
		if (!string.IsNullOrWhiteSpace(fileName))
		{
			return "https://wallpaper.ansondtrl.local/" + Uri.EscapeDataString(fileName);
		}
		return string.Empty;
	}

	private static string NormalizeGpuSource(string? value)
	{
		string text = (value ?? string.Empty).Trim().ToLowerInvariant();
		if (!(text == "egpu"))
		{
			if (text == "igpu")
			{
				return "igpu";
			}
			return "auto";
		}
		return "egpu";
	}

	private static int CleanTemp(int tempC)
	{
		if (tempC < 1 || tempC > 125)
		{
			return 0;
		}
		return tempC;
	}

	private static int SafeFanTemp(int cpuTempC, int gpuTempC)
	{
		int num = CleanTemp(cpuTempC);
		int num2 = CleanTemp(gpuTempC);
		if (num > 0 && num2 > 0)
		{
			return Math.Max(num, num2);
		}
		if (num <= 0)
		{
			return num2;
		}
		return num;
	}

	private object SaveSettings(JsonElement payload, bool ownsConsole)
	{
		if (payload.ValueKind != JsonValueKind.Object)
		{
			throw new ArgumentException("无效的设置格式");
		}
		lock (_saveGate)
		{
			CancelPendingSettingsSaveLocked();
		}
		string effectiveLanguage = EffectiveLanguage;
		string uiTheme = _configState.UiTheme;
		string noticeStyle = _configState.NoticeStyle;
		int noticeScalePercent = _configState.NoticeScalePercent;
		int uiCardOpacityPercent = _configState.UiCardOpacityPercent;
		string noticePosition = _configState.NoticePosition;
		int uiZoomPercent;
		AppSettings appSettings;
		bool backHotkeyToggledOn;
		bool startupChanged;
		lock (_saveGate)
		{
			uiZoomPercent = _configState.UiZoomPercent;
			appSettings = MergeIncomingSettings(payload, ownsConsole, out backHotkeyToggledOn, out startupChanged);
		}
		RoundedCornerOverlay.Apply(_configState.RoundedCornerEnabled, _configState.RoundedCornerRadius, _configState.RoundedCornerInk);
		string effectiveLanguage2 = EffectiveLanguage;
		if (!string.Equals(effectiveLanguage, effectiveLanguage2, StringComparison.OrdinalIgnoreCase))
		{
			this.LanguageChanged?.Invoke(effectiveLanguage2);
		}
		if (uiTheme != _configState.UiTheme)
		{
			NotifyWindowBackdropChanged();
		}
		else if (noticeStyle != _configState.NoticeStyle || noticeScalePercent != _configState.NoticeScalePercent || uiCardOpacityPercent != _configState.UiCardOpacityPercent || !string.Equals(noticePosition, _configState.NoticePosition, StringComparison.OrdinalIgnoreCase))
		{
			this.NoticeAppearanceChanged?.Invoke();
		}
		SyncTaskMgrHostAppearance();
		SyncDualImeAppearance();
		ApplyBackButtonSettings(backHotkeyToggledOn);
		_inputHubService.UpdateSettings(_configState);
		if (_configState.UiZoomPercent != uiZoomPercent)
		{
			int nextZoom = Math.Clamp((_configState.UiZoomPercent <= 0) ? 100 : _configState.UiZoomPercent, 80, 135);
			_uiThread.BeginInvoke((Action)delegate
			{
				this.RequestResizeWindow?.Invoke($"zoom:{nextZoom}");
			});
		}
		SyncGlobalVirtualGamepadFromSettings();
		SyncGyroEffectiveProfile(_activeRuntimeGame);
		if (!_configState.MuteGameGamepadInOverlay)
		{
			ReleaseGamepadImeMuteIfIdle();
			// A pending request may not have a receipt yet. Release after it completes.
			_overlayRelease.Close(ReleaseOwnedOverlayInput);
		}
		StartupProof? startupProof = null;
		if (startupChanged || (payload.TryGetProperty("retryStartupRegistration", out var value) && value.ValueKind == JsonValueKind.True && payload.TryGetProperty("launchAtWindowsStartup", out var value2)))
		{
			startupProof = ApplyWindowsStartup(appSettings.LaunchAtWindowsStartup, appSettings.RunAsAdministrator);
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = (startupProof?.Verified ?? true),
			preferenceSaved = true,
			startup = startupProof,
			message = (startupProof?.Message ?? "设置已保存"),
			settings = _configState.ForUi(),
			virtualControllerStatus = ((payload.TryGetProperty("virtualControllerEnabled", out value2) || payload.TryGetProperty("virtualControllerProfile", out value2)) ? _virtualControllerService.GetStatus() : null)
		};
	}

	private AppSettings MergeIncomingSettings(JsonElement payload, bool ownsConsole, out bool backHotkeyToggledOn, out bool startupChanged)
	{
		JsonObject jsonObject = JsonSerializer.SerializeToNode(_configState, JsonOptions)?.AsObject() ?? throw new InvalidOperationException("序列化当前设置失败");
		foreach (var item in JsonNode.Parse(payload.GetRawText())?.AsObject() ?? throw new ArgumentException("无效的设置格式"))
		{
			string key = item.Key;
			if (!(key == "disableOwnedLegacyStartup") && !(key == "retryStartupRegistration") && 0 == 0 && !BackendOwnedSettingKeys.Contains(item.Key))
			{
				jsonObject[item.Key] = item.Value?.DeepClone();
			}
		}
		AppSettings appSettings = jsonObject.Deserialize<AppSettings>(JsonOptions) ?? throw new ArgumentException("无效的设置格式");
		appSettings.StartupPresentation = _configState.StartupPresentation;
		appSettings.SleepGuardEnabled = _configState.SleepGuardEnabled;
		backHotkeyToggledOn = appSettings.EnableBackButtonHotkeys && !_configState.EnableBackButtonHotkeys;
		startupChanged = appSettings.LaunchAtWindowsStartup != _configState.LaunchAtWindowsStartup || appSettings.RunAsAdministrator != _configState.RunAsAdministrator;
		appSettings.UiLanguage = UiLanguageResolver.NormalizeUiLanguage(appSettings.UiLanguage);
		appSettings.UiMemoryMode = NormalizeUiMemoryMode(appSettings.UiMemoryMode);
		appSettings.DisabledModules = NormalizeDisabledModules(appSettings.DisabledModules);
		appSettings.QamFontScalePercent = NormalizeQamFontScale(appSettings.QamFontScalePercent);
		appSettings.UiFontScalePercent = NormalizeUiFontScale(appSettings.UiFontScalePercent);
		appSettings.UiCardOpacityPercent = Math.Clamp(appSettings.UiCardOpacityPercent, 0, 100);
		appSettings.NoticeScalePercent = NormalizeNoticeScale(appSettings.NoticeScalePercent);
		appSettings.QamNavPosition = NormalizeQamNavPosition(appSettings.QamNavPosition);
		appSettings.QamWidthDip = NormalizeQamWidthDip(appSettings.QamWidthDip);
		bool qamLayoutChanged = !string.Equals(appSettings.QamNavPosition, _configState.QamNavPosition, StringComparison.OrdinalIgnoreCase)
			|| appSettings.QamWidthDip != _configState.QamWidthDip;
		appSettings.EgpuHasAppliedIntent = _configState.EgpuHasAppliedIntent;
		appSettings.EgpuIntentVoltCapMv = _configState.EgpuIntentVoltCapMv;
		appSettings.EgpuIntentCoreOffsetMhz = _configState.EgpuIntentCoreOffsetMhz;
		appSettings.EgpuIntentMemOffsetMhz = _configState.EgpuIntentMemOffsetMhz;
		appSettings.EgpuIntentAdapterIdentity = _configState.EgpuIntentAdapterIdentity;
		appSettings.EgpuIntentOriginalStockFingerprint = _configState.EgpuIntentOriginalStockFingerprint;
		appSettings.EgpuBoundAutoRestoreAccepted = _configState.EgpuBoundAutoRestoreAccepted;
		appSettings.ConsoleWindowWidth = _configState.ConsoleWindowWidth;
		appSettings.ConsoleWindowHeight = _configState.ConsoleWindowHeight;
		appSettings.ConsoleWindowMaximized = _configState.ConsoleWindowMaximized;
		lock(_undervoltConfigAdmission) { _configState = appSettings; }
		if (qamLayoutChanged)
		{
			try { QamLayoutChanged?.Invoke(); } catch { }
		}
		string gpuSourceMode = _systemController.GpuSourceMode;
		_systemController.GpuSourceMode = NormalizeGpuSource(_configState.EgpuGpuSource);
		if (!string.Equals(gpuSourceMode, _systemController.GpuSourceMode, StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				_systemSnapshotLatest = _systemController.GetState();
			}
			catch
			{
			}
		}
		_configState.BackButtonHotkeysSchemaVersion = 1;
		_configState.GuideMenuButtonSchemaVersion = 1;
		PersistSettingsNow();
		return appSettings;
	}

	private void ApplyBackButtonSettings(bool backHotkeyToggledOn)
	{
		if (backHotkeyToggledOn && CollectAssignedBackButtonFnCodes(_gpdController.CachedConfig).Count == 0)
		{
			_inputHubService.UpdateAssignedBackButtonFnCodes(null);
			_inputHubService.UpdateFirmwareGhostKeySuppression(suppressF14: false, suppressF15: false);
			return;
		}
		GpdControllerConfig? cachedConfig = _gpdController.CachedConfig;
		if (cachedConfig != null && cachedConfig.Connected)
		{
			SyncInputHubWithGpdConfig(cachedConfig);
		}
	}

	private object RelaunchAsAdmin(JsonElement payload)
	{
		JsonElement value;
		bool flag = !payload.TryGetProperty("persist", out value) || value.GetBoolean();
		if (Win32Interop.IsCurrentProcessElevated())
		{
			if (flag && EnablePersistentElevation())
			{
				if (_configState.LaunchAtWindowsStartup)
				{
					ApplyWindowsStartup(enabled: true, runAsAdmin: true);
				}
				BroadcastStateSnapshot();
			}
			return new
			{
				ok = true,
				alreadyElevated = true,
				message = "MaxTool 当前已处于管理员权限模式"
			};
		}
		string exePath = RequireExecutablePath();
		if (flag)
		{
			_configState.RunAsAdministrator = true;
			PersistSettingsNow();
			BroadcastStateSnapshot();
		}
		try
		{
			StartElevatedProcess(exePath);
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			return new
			{
				ok = false,
				cancelled = true,
				message = "已取消管理员提权授权，保持普通权限运行"
			};
		}
		MaxTool.App.BackgroundWork.Observe(SignalRelaunchExitAsync());
		return new
		{
			ok = true,
			relaunching = true,
			message = "正在以管理员权限重启 MaxTool..."
		};
	}

	private bool EnablePersistentElevation()
	{
		if (_configState.RunAsAdministrator)
		{
			return false;
		}
		_configState.RunAsAdministrator = true;
		PersistSettingsNow();
		return true;
	}

	private static string RequireExecutablePath()
	{
		string? processPath = Environment.ProcessPath;
		if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
		{
			throw new InvalidOperationException("无法定位当前 MaxTool 可执行文件路径。");
		}
		return processPath;
	}

	private static void StartElevatedProcess(string exePath)
	{
		Process.Start(new ProcessStartInfo
		{
			FileName = exePath,
			Arguments = $"--relaunch-wait-pid {Environment.ProcessId} --no-auto-elevate",
			WorkingDirectory = (Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory),
			UseShellExecute = true,
			Verb = "runas"
		});
	}

	private async Task SignalRelaunchExitAsync()
	{
		await Task.Delay(120).ConfigureAwait(continueOnCapturedContext: false);
		this.RequestExitForRelaunch?.Invoke();
	}

	private static object OpenPawnIoDownloadPage()
	{
		Process.Start(new ProcessStartInfo("https://pawnio.eu/")
		{
			UseShellExecute = true
		});
		return new
		{
			ok = true,
			url = "https://pawnio.eu/"
		};
	}

	private object BeginRecordGamepadCombo(JsonElement payload)
	{
		string text = SaveStr(payload, "recordingId");
		if (!IsRecordingId(text))
		{
			return new
			{
				ok = false,
				message = "录制标识无效，请重新开始。"
			};
		}
		_inputHubService.BeginRecordGamepadCombo(text);
		return new
		{
			ok = true,
			recording = true,
			recordingId = text
		};
	}

	private object CancelRecordGamepadCombo(JsonElement payload)
	{
		string text = SaveStr(payload, "recordingId");
		if (!IsRecordingId(text))
		{
			return new
			{
				ok = false,
				message = "没有可停止的录制。"
			};
		}
		_inputHubService.CancelRecordGamepadCombo(text);
		return new
		{
			ok = true,
			recording = false,
			recordingId = text
		};
	}

	private static string ReadBackRecordToken(JsonElement payload)
	{
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("token", out var value) && value.ValueKind == JsonValueKind.String)
		{
			string? @string = value.GetString();
			if (@string != null)
			{
				int length = @string.Length;
				if (length > 0 && length <= 96)
				{
					return @string;
				}
			}
		}
		throw new ArgumentException("背键录制缺少有效会话标识");
	}

	private object InvokeBeginRecordBackButton(JsonElement payload)
	{
		string token = ReadBackRecordToken(payload);
		_inputHubService.BeginRecordBackButtonGamepad(token);
		return new
		{
			recording = true,
			token = token
		};
	}

	private object InvokeCancelRecordBackButton(JsonElement payload)
	{
		string token = ReadBackRecordToken(payload);
		return new
		{
			canceled = _inputHubService.CancelRecordBackButtonGamepad(token),
			token = token
		};
	}

	private void PersistSettingsNow()
	{
		lock (_saveGate)
		{
			CancelPendingSettingsSaveLocked();
			_settingsStore.Save(_configState);
		}
	}

	private void CancelPendingSettingsSaveLocked()
	{
		_saveCts?.Cancel();
		_saveCts?.Dispose();
		_saveCts = null;
	}

	private void RememberPickedCustomActionPath(string picked)
	{
		lock (_customActionPickLock)
		{
			_lastPickedCustomActionPath = picked;
			_lastPickedCustomActionAt = DateTime.UtcNow;
		}
	}

	private bool IsRecentlyPickedCustomActionPath(string requested)
	{
		if (string.IsNullOrWhiteSpace(requested))
		{
			return false;
		}
		lock (_customActionPickLock)
		{
			if (string.IsNullOrWhiteSpace(_lastPickedCustomActionPath) || DateTime.UtcNow - _lastPickedCustomActionAt > TimeSpan.FromMinutes(10.0))
			{
				return false;
			}
			try
			{
				return string.Equals(Path.GetFullPath(requested), Path.GetFullPath(_lastPickedCustomActionPath), StringComparison.OrdinalIgnoreCase);
			}
			catch
			{
				return false;
			}
		}
	}

	private void ScheduleSaveSettings(int delayMs = 350)
	{
		CancellationTokenSource nextCts;
		CancellationToken token;
		lock (_saveGate)
		{
			_saveCts?.Cancel();
			_saveCts?.Dispose();
			nextCts = new CancellationTokenSource();
			_saveCts = nextCts;
			token = nextCts.Token;
		}
		Task.Run(async delegate
		{
			try
			{
				await Task.Delay(delayMs, token).ConfigureAwait(continueOnCapturedContext: false);
				lock (_saveGate)
				{
					if (_saveCts == nextCts)
					{
						PersistSettingsNow();
						_saveCts = null;
					}
				}
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex2)
			{
				LogThrottledError("settings.debounced-save", ex2);
			}
		});
	}

	private void FlushPendingSettingsSave()
	{
		lock (_saveGate)
		{
			if (_saveCts != null)
			{
				_saveCts.Cancel();
				_saveCts.Dispose();
				_saveCts = null;
				PersistSettingsNow();
			}
		}
	}

	private async Task HideQamAndWaitForGameFocusAsync()
	{
		Func<Task>? requestHideQamAsync = this.RequestHideQamAsync;
		if (requestHideQamAsync != null)
		{
			await _uiThread.InvokeAsync(requestHideQamAsync).Task.Unwrap().ConfigureAwait(continueOnCapturedContext: false);
		}
		else
		{
			await _uiThread.InvokeAsync(delegate
			{
				this.RequestHideQam?.Invoke();
			});
			await Task.Delay(120).ConfigureAwait(continueOnCapturedContext: false);
		}
		uint selfPid = (uint)Environment.ProcessId;
		DateTime deadline = DateTime.UtcNow.AddMilliseconds(350.0);
		while (DateTime.UtcNow < deadline)
		{
			nint num = Win32Interop.NativeGetForegroundWindow();
			if (num != 0)
			{
				Win32Interop.NativeGetWindowThreadProcessId(num, out var processIdResult);
				if (processIdResult != 0 && processIdResult != selfPid)
				{
					break;
				}
			}
			await Task.Delay(15).ConfigureAwait(continueOnCapturedContext: false);
		}
		await Task.Delay(80).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<object> TriggerInsertFromUiAsync()
	{
		await HideQamAndWaitForGameFocusAsync().ConfigureAwait(continueOnCapturedContext: false);
		await SendInsertKeyToGameAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			sent = true
		};
	}

	private async Task<object> TriggerFgToggleFromUiAsync()
	{
		await HideQamAndWaitForGameFocusAsync().ConfigureAwait(continueOnCapturedContext: false);
		(bool, string, string) tuple = await ReadFgSendResultAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			sent = tuple.Item1,
			keyName = tuple.Item2,
			message = tuple.Item3
		};
	}

	private async Task<object> TriggerOpFpsToggleFromUiAsync()
	{
		await HideQamAndWaitForGameFocusAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			sent = await SendOpFpsToggleKeyToGameAsync().ConfigureAwait(continueOnCapturedContext: false)
		};
	}

	private async Task<object> TriggerOpFpsCycleFromUiAsync()
	{
		await HideQamAndWaitForGameFocusAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			sent = await SendOpFpsCycleKeyToGameAsync().ConfigureAwait(continueOnCapturedContext: false)
		};
	}

	private async Task<object> TriggerLosslessScalingHotkeyFromUiAsync()
	{
		await HideQamAndWaitForGameFocusAsync().ConfigureAwait(continueOnCapturedContext: false);
		bool fgBlockedByUipi = IsForegroundBlockedByUipi();
		await Win32Interop.SendCtrlAltKeyHoldAsync(83, _configState.InsertHoldDurationMs).ConfigureAwait(continueOnCapturedContext: false);
		BroadcastForegroundKeyResult(fgBlockedByUipi, "前台游戏以管理员权限运行，Windows 安全隔离会拦截小黄鸭快捷键 (Ctrl+Alt+S)；请在「手柄与设置」开启「以管理员权限运行」后重试", "已发送小黄鸭插帧热键 (Ctrl+Alt+S)");
		return new
		{
			sent = true
		};
	}

	private async Task<object> ToggleFreezeActiveGameAsync()
	{
		int pid = 0;
		string? gameName = _activeRuntimeGame?.Title;
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		int num;
		if (activeRuntimeGame != null)
		{
			AntiCheatInfo antiCheat = activeRuntimeGame.AntiCheat;
			num = ((antiCheat != null && antiCheat.RiskLevel == AntiCheatRiskLevel.HighRisk) ? 1 : 0);
		}
		else
		{
			num = 0;
		}
		bool hasAntiCheat = (byte)num != 0;
		GameEntry? activeRuntimeGame2 = _activeRuntimeGame;
		if (activeRuntimeGame2 != null && activeRuntimeGame2.IsCurrentlyRunning)
		{
			pid = activeRuntimeGame2.RunningPid.GetValueOrDefault();
		}
		int? num2 = FrozenFallbackPid();
		if (num2.HasValue)
		{
			int frozenPid = num2.GetValueOrDefault();
			if (pid <= 0 || pid == frozenPid || _toolbox.IsPidFrozen(frozenPid))
			{
				pid = frozenPid;
				gameName = _toolbox.GetFrozenGames().FirstOrDefault((FrozenGameRecord f) => f.Pid == frozenPid)?.GameName;
				hasAntiCheat = false;
			}
		}
		if (hasAntiCheat && _toolbox.GetFrozenGames().Count == 0)
		{
			return new
			{
				ok = false,
				frozen = false,
				message = "联机反作弊游戏禁止冻结，避免掉线或封号"
			};
		}
		if (pid <= 0)
		{
			return new
			{
				ok = false,
				frozen = false,
				message = "当前没有正在运行或已冻结的游戏"
			};
		}
		try
		{
			string message = await Task.Run(() => _toolbox.ExecuteAction("toggle_fridge", pid, gameName, hasAntiCheat, _configState.PreferredOskMode)).ConfigureAwait(continueOnCapturedContext: false);
			BroadcastStateSnapshot();
			IReadOnlyList<FrozenGameRecord> frozenGames = _toolbox.GetFrozenGames();
			return new
			{
				ok = true,
				message = message,
				frozen = (frozenGames.Count > 0),
				frozenGames = frozenGames
			};
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				frozen = (_toolbox.GetFrozenGames().Count > 0),
				message = ex.Message
			};
		}
	}

	private async Task<object> RunBackgroundAutoInjectAsync()
	{
		IReadOnlyList<AutoInjectionEvent> readOnlyList = await _backgroundAutoInjector.RunPassAsync(_gameCacheView, _configState, BuildGameRecommendation).ConfigureAwait(continueOnCapturedContext: false);
		if (readOnlyList.Count > 0)
		{
			foreach (GameEntry item in _gameCacheView)
			{
				_gameLibrary.RefreshInjectionStatus(item);
			}
			BroadcastStateSnapshot();
		}
		return readOnlyList;
	}

	private async Task RefreshComponentsCatalogSilentAsync()
	{
		_ = 1;
		try
		{
			await _componentManager.RefreshCatalogAsync(_configState.PluginDownloadMirrorPrefix).ConfigureAwait(continueOnCapturedContext: false);
			await _communityCompatCache.SyncAsync(_configState.PluginDownloadMirrorPrefix, force: false).ConfigureAwait(continueOnCapturedContext: false);
			BroadcastStateSnapshot();
		}
		catch
		{
		}
	}

	private HardwareRecommendContext BuildHardwareRecommendContext(SystemControlState? sysState = null, DeviceCapabilityProfile? profile = null)
	{
		SystemControlState sysState2 = sysState ?? _systemSnapshotLatest ?? new SystemControlState();
		DeviceCapabilityProfile deviceCapabilityProfile = profile ?? DetectCurrentDeviceProfile(sysState2);
		(string Source, string Name) tuple = ReadActiveGpuIdentity();
		string item = tuple.Source;
		string item2 = tuple.Name;
		bool flag = string.Equals(item, "egpu", StringComparison.OrdinalIgnoreCase);
		string gpuName = ((!string.IsNullOrWhiteSpace(item2)) ? item2 : deviceCapabilityProfile.FullGpuName);
		if (!flag && string.Equals(_systemController.GpuSourceMode, "igpu", StringComparison.OrdinalIgnoreCase))
		{
			try
			{
				NvidiaGpuSensors? nvidiaGpuSensors = _systemController.NvidiaGpu?.ReadPrimary();
				if (nvidiaGpuSensors != null)
				{
					flag = true;
					if (!string.IsNullOrWhiteSpace(nvidiaGpuSensors.Name))
					{
						gpuName = nvidiaGpuSensors.Name;
					}
				}
			}
			catch
			{
			}
		}
		bool valueOrDefault = WindowsSleepPolicyService.IsOnBattery().GetValueOrDefault();
		return HardwareRecommendContext.FromGpuName(gpuName, valueOrDefault, deviceCapabilityProfile.IsKnownHandheld, flag);
	}

	private GameDefaultRecommendation BuildGameRecommendation(GameEntry game)
	{
		HardwareRecommendContext hw = BuildHardwareRecommendContext();
		return GameDefaultRecommender.Recommend(game, hw, _communityCompatCache.Lookup(game.Title));
	}

	private Dictionary<string, object> BuildGameRecommendationsMap(IReadOnlyList<GameEntry> games, SystemControlState sysState, DeviceCapabilityProfile profile)
	{
		Dictionary<string, object> dictionary = new Dictionary<string, object>(games.Count, StringComparer.OrdinalIgnoreCase);
		HardwareRecommendContext hw = BuildHardwareRecommendContext(sysState, profile);
		foreach (GameEntry game in games)
		{
			if (!string.IsNullOrWhiteSpace(game.Id))
			{
				GameDefaultRecommendation gameDefaultRecommendation = GameDefaultRecommender.Recommend(game, hw, _communityCompatCache.Lookup(game.Title));
				dictionary[game.Id] = new
				{
					mode = gameDefaultRecommendation.Mode,
					presetId = gameDefaultRecommendation.PresetId,
					config = gameDefaultRecommendation.Config,
					preferOptiPatcher = gameDefaultRecommendation.PreferOptiPatcher,
					communityMatched = gameDefaultRecommendation.CommunityMatched,
					communityNoteShort = gameDefaultRecommendation.CommunityNoteShort
				};
			}
		}
		return dictionary;
	}

	private object? BuildActiveGameLogAlert(GameEntry? activeGame)
	{
		GameEntry? gameEntry = _activeRuntimeGame ?? activeGame;
		if (gameEntry == null || !gameEntry.Injection.IsInjected || string.IsNullOrWhiteSpace(gameEntry.TargetRenderDirectory))
		{
			return null;
		}
		string path = Path.Combine(gameEntry.TargetRenderDirectory, "OptiScaler.log");
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			DateTime lastWriteTimeUtc = File.GetLastWriteTimeUtc(path);
			(string, DateTime, LogFgAlert?)? activeLogAlertCache = _activeLogAlertCache;
			if (activeLogAlertCache.HasValue)
			{
				(string, DateTime, LogFgAlert?) valueOrDefault = activeLogAlertCache.GetValueOrDefault();
				if (string.Equals(valueOrDefault.Item1, gameEntry.Id, StringComparison.OrdinalIgnoreCase) && valueOrDefault.Item2 == lastWriteTimeUtc)
				{
					return ((object?)valueOrDefault.Item3 == null) ? null : FormatLogAlert(valueOrDefault.Item3);
				}
			}
			InjectionEngine.OptiScalerLogSummary log = InjectionEngine.ParseOptiScalerLogSummary(gameEntry.TargetRenderDirectory);
			LogFgAlert? logFgAlert = GameDefaultRecommender.EvaluateLogFgAlert(gameEntry, log);
			_activeLogAlertCache = (gameEntry.Id, lastWriteTimeUtc, logFgAlert);
			return ((object?)logFgAlert == null) ? null : FormatLogAlert(logFgAlert);
		}
		catch
		{
			return null;
		}
	}

	private static object FormatLogAlert(LogFgAlert alert)
	{
		return new
		{
			gameId = alert.GameId,
			fgFailed = alert.FgFailed,
			currentFg = alert.CurrentFg,
			nextFg = alert.NextFg,
			nextFgLabel = alert.NextFgLabel,
			reason = alert.Reason
		};
	}

	private async Task<object> SyncCommunityCompatAsync()
	{
		var (ok, optiCommunityCompatStatus, message) = await _communityCompatCache.SyncAsync(_configState.PluginDownloadMirrorPrefix, force: true).ConfigureAwait(continueOnCapturedContext: false);
		BroadcastStateSnapshot();
		return new
		{
			ok = ok,
			count = optiCommunityCompatStatus.Count,
			syncedAt = optiCommunityCompatStatus.SyncedAtDisplay,
			message = message
		};
	}

	private object ApplyFallbackFgIni(JsonElement payload)
	{
		string gameId = SaveStr(payload, "gameId");
		GameEntry? gameEntry = FindConfirmedGameById(gameId);
		if (gameEntry == null)
		{
			return new
			{
				ok = false,
				message = "当前目标尚未确认为游戏或未在游戏库中找到"
			};
		}
		string currentFg = gameEntry.Injection.AppliedConfig?.FgType ?? "xefg";
		string text = SaveStr(payload, "nextFg");
		string text2 = (string.IsNullOrWhiteSpace(text) ? GameDefaultRecommender.GetNextFallbackFg(currentFg).NextFg : text.Trim().ToLowerInvariant());
		OptiScalerConfig optiScalerConfig = ((gameEntry.Injection.AppliedConfig != null) ? GameDefaultRecommender.CloneConfig(gameEntry.Injection.AppliedConfig) : GameDefaultRecommender.CloneConfig(PresetCatalog.GetById(_configState.DefaultPresetId).Config));
		string text3 = (optiScalerConfig.FgType ?? "xefg").Trim().ToLowerInvariant();
		optiScalerConfig.FgType = text2;
		bool flag = text3 == "dlssg";
		if (flag)
		{
			flag = ((text2 == "xefg" || text2 == "optifg") ? true : false);
		}
		if (flag)
		{
			optiScalerConfig.FgInputMode = "upscaler";
			optiScalerConfig.HudFixMode = "true";
		}
		InjectionResult injectionResult = _injectionEngine.SaveIniOnly(gameEntry, optiScalerConfig);
		_gameLibrary.RefreshInjectionStatus(gameEntry);
		if (_activeRuntimeGame?.Id == gameEntry.Id)
		{
			_gameLibrary.RefreshInjectionStatus(_activeRuntimeGame);
		}
		_activeLogAlertCache = null;
		BroadcastStateSnapshot();
		return new
		{
			ok = injectionResult.Success,
			message = (injectionResult.Success ? ("已切换插帧至 " + text2 + "（免重注热写）") : injectionResult.Message),
			config = optiScalerConfig
		};
	}

	private GameEntry? FindGameById(string gameId)
	{
		string gameId2 = gameId;
		if (_activeRuntimeGame != null && string.Equals(_activeRuntimeGame.Id, gameId2, StringComparison.OrdinalIgnoreCase))
		{
			return _activeRuntimeGame;
		}
		return _gameCacheView.FirstOrDefault((GameEntry g) => string.Equals(g.Id, gameId2, StringComparison.OrdinalIgnoreCase));
	}

	private object InvokeUiAction(Action action)
	{
		_uiThread.Invoke(action);
		return new
		{
			ok = true
		};
	}

	private object ShowConsoleAndNavigate(JsonElement payload)
	{
		JsonElement value;
		string? targetTab = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("tab", out value) && value.ValueKind == JsonValueKind.String) ? value.GetString() : null);
		JsonElement value2;
		string? targetSubTab = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("subtab", out value2) && value2.ValueKind == JsonValueKind.String) ? value2.GetString() : null);
		_uiThread.BeginInvoke((Action)delegate
		{
			this.RequestShowConsole?.Invoke();
			if (!string.IsNullOrWhiteSpace(targetTab))
			{
				BroadcastEvent("navigateConsoleTab", new
				{
					tab = targetTab,
					subtab = targetSubTab
				});
			}
		});
		return new
		{
			ok = true
		};
	}

	private SystemControlState ApplyRefreshRate(JsonElement payload)
	{
		JsonElement value;
		bool flag = payload.TryGetProperty("dynamic", out value);
		if (flag)
		{
			flag = (int)(value.ValueKind - 5) <= 1;
		}
		bool dynamicRefresh = flag && value.GetBoolean();
		JsonElement value2;
		int targetHz = ((payload.TryGetProperty("hz", out value2) && value2.ValueKind == JsonValueKind.Number) ? value2.GetInt32() : 120);
		SystemControlState? result = (_systemSnapshotLatest = _systemController.SetRefreshRate(targetHz, dynamicRefresh, ReadDisplayModeVersion(payload)));
		_uiThread.InvokeAsync(delegate
		{
			this.RequestRepositionQam?.Invoke();
		});
		BroadcastStateSnapshot();
		return result;
	}

	private static string ReadDisplayModeVersion(JsonElement payload)
	{
		if (!payload.TryGetProperty("displayModeVersion", out var value) || value.ValueKind != JsonValueKind.String)
		{
			return string.Empty;
		}
		return value.GetString() ?? string.Empty;
	}

	private SystemControlState ApplyResolution(JsonElement payload)
	{
		int result;
		int result2;
		if (payload.TryGetProperty("resolution", out var value))
		{
			string? @string = value.GetString();
			if (@string != null)
			{
				string[] array = @string.Split('x', 'X');
				if (array != null && array.Length == 2 && int.TryParse(array[0], out result) && int.TryParse(array[1], out result2))
				{
					goto IL_0087;
				}
			}
		}
		result = payload.GetProperty("width").GetInt32();
		result2 = payload.GetProperty("height").GetInt32();
		goto IL_0087;
		IL_0087:
		JsonElement value2;
		int value3;
		int? maximumRefreshHz = ((payload.TryGetProperty("maximumRefreshHz", out value2) && value2.ValueKind == JsonValueKind.Number && value2.TryGetInt32(out value3)) ? new int?(value3) : null);
		SystemControlState? result3 = (_systemSnapshotLatest = _systemController.SetResolution(result, result2, ReadDisplayModeVersion(payload), maximumRefreshHz));
		_uiThread.InvokeAsync(delegate
		{
			this.RequestRepositionQam?.Invoke();
		});
		BroadcastStateSnapshot();
		return result3;
	}

	private SystemControlState BroadcastSystemState(SystemControlState updated)
	{
		EnrichSystemState(updated);
		_systemSnapshotLatest = updated;
		BroadcastEvent("systemTelemetry", updated);
		return updated;
	}

	private SystemControlState RefreshAndCacheSystemState()
	{
		return _systemSnapshotLatest = EnrichSystemState(_systemController.GetState(includeHardwareRefresh: true));
	}

	private SystemControlState EnrichSystemState(SystemControlState state, bool allowWifiHardwareQuery = true)
	{
		state.SteadyEcoActive = _steadyEcoActive;
		state.IsolatedProcessCount = _steadyEcoIsolator.IsolatedCount;
		(bool Supported, bool IsRadioOff) wifiRadioStatus = _toolbox.GetWifiRadioStatus(forceRefresh: false, allowWifiHardwareQuery);
		bool item = wifiRadioStatus.Supported;
		bool item2 = wifiRadioStatus.IsRadioOff;
		state.WifiRadioSupported = item;
		state.WifiRadioOff = item2;
		state.RtssInstalled = _rtssReader.IsRtssInstalled();
		state.RtssRunning = _rtssReader.IsRtssRunning();
		state.RtssLimitToolRunning = state.RtssInstalled && _rtssReader.IsRtssProcessRunning();
		state.RtssFpsLimit = (state.RtssLimitToolRunning ? _rtssReader.GetGlobalFramerateLimit() : null);
		state.ActiveOverlayBackend = ActiveOverlayBackend;
		GameActivitySnapshot activity = _runningTracker.Activity;
		state.ReportGameFps = ((state.CurrentFps > 0 && state.CurrentFps == state.HardwareService.CurrentFps && IsOrdinaryGameFpsWindowVerified(activity, state.HardwareService) && _runningTracker.IsActivityCurrent(activity)) ? new int?(state.CurrentFps) : null);
		state.FrameGenHostBound = false;
		state.FrameGenTargetPid = 0;
		if (state.FrameGenHostActive)
		{
			int? reportGameFps = state.ReportGameFps;
			if (reportGameFps.HasValue && reportGameFps.GetValueOrDefault() > 0 && activity.ProcessId > 4 && Math.Abs(state.HardwareService.GameFpsObservedAtMs - state.HardwareService.FrameGenHostObservedAtMs) <= 750)
			{
				try
				{
					using Process process = Process.GetProcessById(activity.ProcessId);
					nint mainWindowHandle = process.MainWindowHandle;
					state.FrameGenHostBound = mainWindowHandle != 0 && process.StartTime.ToUniversalTime().Ticks == activity.StartTimeUtcTicks && _frayxelService.OwnsWindow(activity.ProcessId, activity.StartTimeUtcTicks, mainWindowHandle, state.HardwareService.FrameGenHostPid);
					if (state.FrameGenHostBound)
					{
						state.FrameGenTargetPid = activity.ProcessId;
					}
				}
				catch
				{
				}
			}
		}
		if (!state.FrameGenHostBound)
		{
			state.FrameGenHostFps = 0;
			state.FrameGenHostActive = false;
			state.HardwareService.FrameGenHostFps = 0;
			state.HardwareService.FrameGenHostActive = false;
		}
		return state;
	}

	private async Task<object> SetSteadyEcoAsync(JsonElement payload)
	{
		if (!TryApplySteadyEcoPayload(payload, out string? steadyErr))
		{
			return new
			{
				ok = false,
				message = steadyErr ?? "无效的稳帧净空模式"
			};
		}
		PersistSettingsNow();
		await Task.Run(delegate
		{
			UpdateSteadyEcoAutomation(_activeRuntimeGame, allowAutoToast: false, forceImmediate: true);
		}).ConfigureAwait(continueOnCapturedContext: false);
		_systemController.InvalidatePowerSchemeCache();
		SystemControlState systemControl = (_systemSnapshotLatest = EnrichSystemState(_systemController.GetState(includeHardwareRefresh: false, ResolveTargetRenderPid())));
		BroadcastStateSnapshot();
		return new
		{
			ok = !_steadyEcoRestorePending,
			restorePending = _steadyEcoRestorePending,
			settings = _configState.ForUi(),
			systemControl = systemControl,
			steadyEcoActive = _steadyEcoActive,
			isolatedProcessCount = _steadyEcoIsolator.IsolatedCount,
			message = BuildSteadyEcoStatusMessage()
		};
	}

	private bool TryApplySteadyEcoPayload(JsonElement payload, out string? error)
	{
		error = null;
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("mode", out var value))
		{
			if (value.ValueKind != JsonValueKind.String)
			{
				error = "无效的稳帧净空模式，仅支持 off / auto / always";
				return false;
			}
			string text = (value.GetString() ?? string.Empty).Trim().ToLowerInvariant();
			if (text == "game")
			{
				text = "auto";
			}
			if (text != "off" && text != "auto" && text != "always")
			{
				error = $"无效的稳帧净空模式「{text}」，仅支持 off / auto / always";
				return false;
			}
			_configState.SteadyEcoMode = text;
		}
		ApplySteadyFlag(payload, "cpuEnabled", delegate(bool steadyEcoCpuEnabled)
		{
			_configState.SteadyEcoCpuEnabled = steadyEcoCpuEnabled;
		});
		ApplySteadyFlag(payload, "backgroundEnabled", delegate(bool steadyEcoBackgroundEnabled)
		{
			_configState.SteadyEcoBackgroundEnabled = steadyEcoBackgroundEnabled;
		});
		ApplySteadyFlag(payload, "peripheralEnabled", delegate(bool steadyEcoPeripheralEnabled)
		{
			_configState.SteadyEcoPeripheralEnabled = steadyEcoPeripheralEnabled;
		});
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("cpuEpp", out var value2) && value2.ValueKind == JsonValueKind.Number)
		{
			_configState.SteadyEcoCpuEpp = Math.Clamp(value2.GetInt32(), 0, 100);
		}
		return true;
	}

	private static void ApplySteadyFlag(JsonElement payload, string name, Action<bool> setter)
	{
		JsonElement value;
		bool flag = payload.TryGetProperty(name, out value);
		if (flag)
		{
			flag = (int)(value.ValueKind - 5) <= 1;
		}
		if (flag)
		{
			setter(value.GetBoolean());
		}
	}

	private string BuildSteadyEcoStatusMessage()
	{
		if (_steadyEcoRestorePending) return "稳帧恢复尚未核实；已保留恢复记录，可再次关闭后重试";
		string steadyEcoMode = _configState.SteadyEcoMode;
		if (!(steadyEcoMode == "always"))
		{
			if (steadyEcoMode == "auto")
			{
				if (!_steadyEcoActive)
				{
					return "已开启「随游戏自动」：检测到游戏启动自动稳帧降耗，退游自动还原";
				}
				return $"稳帧净空已随当前游戏生效（净空 {_steadyEcoIsolator.IsolatedCount} 个后台进程）";
			}
			return "已关闭稳帧净空模式，已释放本工具的调度接管；外部修改保持不动";
		}
		if (!_steadyEcoActive)
		{
			return "稳帧净空已设为常驻（请至少勾选一项子优化）";
		}
		return $"已常驻启用稳帧净空模式（净空 {_steadyEcoIsolator.IsolatedCount} 个后台进程 · EPP {_configState.SteadyEcoCpuEpp}）";
	}

	private object SetCpuEpp(JsonElement payload)
	{
		int prevEppIndex = _configState.CpuEppIndex;
		int num = Math.Clamp(prevEppIndex, 0, 100);
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var value2))
		{
			num = Math.Clamp(value2, 0, 100);
		}
		int num2 = 100 - num;
		_configState.CpuEppIndex = num;
		try
		{
			PersistSettingsNow();
		}
		catch (Exception ex)
		{
			// MT2106-014: 落盘失败时立即回滚内存值，禁止脏值残留并在下次保存时意外写入
			_configState.CpuEppIndex = prevEppIndex;
			return new
			{
				ok = false,
				value = prevEppIndex,
				epp = 100 - prevEppIndex,
				applied = false,
				message = "设置保存失败：" + ex.Message
			};
		}
		CpuEppWriteResult cpuEppWriteResult = _systemController.SetCpuEnergyPreference(num2);
		_systemController.InvalidatePowerSchemeCache();
		BroadcastSystemState(_systemController.GetState());
		BroadcastStateSnapshot();
		return new
		{
			ok = cpuEppWriteResult.Ok,
			value = num,
			epp = num2,
			applied = cpuEppWriteResult.Applied,
			acEpp = cpuEppWriteResult.AcReadBack,
			dcEpp = cpuEppWriteResult.DcReadBack,
			message = (cpuEppWriteResult.Message ?? (cpuEppWriteResult.Applied ? "能效偏好已应用" : "能效偏好未完全应用"))
		};
	}

	private object SetUiTheme(JsonElement payload)
	{
		JsonElement value;
		string text = UiThemeCatalog.Normalize(payload.TryGetProperty("theme", out value) ? (value.GetString() ?? "aurora") : "aurora");
		_configState.UiTheme = text;
		if (payload.TryGetProperty("layout", out var value2) && value2.ValueKind == JsonValueKind.String)
		{
			_configState.UiLayout = (string.Equals(value2.GetString()?.Trim(), "cockpit", StringComparison.OrdinalIgnoreCase) ? "cockpit" : "bento");
		}
		PersistSettingsNow();
		NotifyWindowBackdropChanged();
		SyncTaskMgrHostAppearance();
		SyncDualImeAppearance();
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			theme = text,
			layout = _configState.UiLayout,
			windowBackdrop = CurrentWindowBackdrop.ToString()
		};
	}

	private object SetUiLayout(JsonElement payload)
	{
		JsonElement value;
		string text = (string.Equals((payload.TryGetProperty("layout", out value) ? (value.GetString() ?? "bento") : "bento").Trim(), "cockpit", StringComparison.OrdinalIgnoreCase) ? "cockpit" : "bento");
		_configState.UiLayout = text;
		PersistSettingsNow();
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			layout = text
		};
	}

	private object SetUiStyle(JsonElement payload)
	{
		JsonElement value;
		string raw = (payload.TryGetProperty("style", out value) ? (value.GetString() ?? "default") : "default");
		string style = NormalizeUiStyle(raw);
		_configState.UiStyle = style;
		PersistSettingsNow();
		SyncTaskMgrHostAppearance();
		SyncDualImeAppearance();
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			style = style
		};
	}

	private object SetQamLayout(JsonElement payload)
	{
		bool provided = false;
		bool changed = false;
		if (payload.ValueKind == JsonValueKind.Object)
		{
			if (payload.TryGetProperty("qamNavPosition", out var np) && np.ValueKind == JsonValueKind.String)
			{
				provided = true;
				string norm = NormalizeQamNavPosition(np.GetString());
				if (!string.Equals(norm, _configState.QamNavPosition, StringComparison.OrdinalIgnoreCase))
				{
					_configState.QamNavPosition = norm;
					changed = true;
				}
			}
			if (payload.TryGetProperty("qamWidthDip", out var wd) && wd.TryGetInt32(out int rawW))
			{
				provided = true;
				int normW = NormalizeQamWidthDip(rawW);
				if (normW != _configState.QamWidthDip)
				{
					_configState.QamWidthDip = normW;
					changed = true;
				}
			}
		}
		if (provided)
		{
			try { QamLayoutChanged?.Invoke(); } catch { }
			BroadcastEvent("qamLayout", new
			{
				qamNavPosition = _configState.QamNavPosition,
				qamWidthDip = _configState.QamWidthDip
			});
		}
		if (changed)
		{
			_ = Task.Run(() => { try { PersistSettingsNow(); } catch { } });
		}
		return new
		{
			ok = true,
			qamNavPosition = _configState.QamNavPosition,
			qamWidthDip = _configState.QamWidthDip
		};
	}

	private static readonly HashSet<string> OptionalModuleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"egpu", "gamecenter", "gamepad", "overlay", "ime", "taskmgr", "cpusch", "extras",
		"apps", "sleep", "winopt", "envclean", "battery", "aiapi"
	};

	internal bool IsModuleDisabled(string id)
	{
		if (string.IsNullOrWhiteSpace(id)) return false;
		var list = _configState.DisabledModules;
		if (list == null || list.Count == 0) return false;
		for (int i = 0; i < list.Count; i++)
		{
			if (string.Equals(list[i], id, StringComparison.OrdinalIgnoreCase)) return true;
		}
		return false;
	}

	private static List<string> NormalizeDisabledModules(IEnumerable<string>? raw)
	{
		var outList = new List<string>();
		if (raw == null) return outList;
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string item in raw)
		{
			string norm = (item ?? string.Empty).Trim().ToLowerInvariant();
			if (OptionalModuleIds.Contains(norm) && seen.Add(norm))
			{
				outList.Add(norm);
			}
		}
		return outList;
	}

	private readonly SemaphoreSlim _taskMgrModuleGate = new(1, 1);

	private async Task<MaxTool.TaskMgr.Core.Models.ActionResultDto> ChangeTaskManagerOwnershipAsync(bool enable)
	{
		await _taskMgrModuleGate.WaitAsync().ConfigureAwait(false);
		try
		{
			if (enable && IsModuleDisabled("taskmgr"))
				return new MaxTool.TaskMgr.Core.Models.ActionResultDto { Ok = false, Message = "任务管理模块已停用，不能接管系统入口。" };
			string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MaxTool.exe");
			return await Task.Run(() => MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ApplyReplaceSystemTaskMgrWithElevationIfNeeded(enable, exe, "--taskmgr")).ConfigureAwait(false);
		}
		finally { _taskMgrModuleGate.Release(); }
	}

	private async Task<object> SetDisabledModulesAsync(JsonElement payload)
	{
		await _taskMgrModuleGate.WaitAsync();
		try { return await SetDisabledModulesGuardedAsync(payload).ConfigureAwait(false); }
		finally { _taskMgrModuleGate.Release(); }
	}

	private async Task<object> SetDisabledModulesGuardedAsync(JsonElement payload)
	{
		var requested = new List<string>();
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("disabledModules", out var arr) && arr.ValueKind == JsonValueKind.Array)
		{
			foreach (var el in arr.EnumerateArray())
			{
				if (el.ValueKind == JsonValueKind.String) requested.Add(el.GetString() ?? string.Empty);
			}
		}
		List<string> nextList = NormalizeDisabledModules(requested);
		var prevSet = new HashSet<string>(_configState.DisabledModules ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
		var nextSet = new HashSet<string>(nextList, StringComparer.OrdinalIgnoreCase);
		var notes = new List<string>();

		// MT2106-005: 停用内置任务管理器前使用三态读取确认 IFEO 接管状态；读取失败不得误判为未接管
		if (nextSet.Contains("taskmgr") && !prevSet.Contains("taskmgr"))
		{
			if (!MaxTool.TaskMgr.Core.Services.TaskMgrEngine.TryGetReplaceSystemTaskMgrState(out bool needRestore, out string? readErr))
			{
				return new
				{
					ok = false,
					disabledModules = _configState.DisabledModules ?? new List<string>(),
					settings = _configState.ForUi(),
					message = "停用内置任务管理器失败：无法确认系统默认任务管理器接管状态（" + (readErr ?? "注册表不可读") + "）"
				};
			}
			if (needRestore)
			{
				bool restoreOk = false;
				string restoreMsg = "用户取消或权限不足，系统默认任务管理器未还原";
				try
				{
					string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MaxTool.exe");
					var restoreRes = await Task.Run(() => MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ApplyReplaceSystemTaskMgrWithElevationIfNeeded(false, exePath, "--taskmgr")).ConfigureAwait(continueOnCapturedContext: false);
					bool verifiedOff = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.TryGetReplaceSystemTaskMgrState(out bool stillEnabled, out string? afterErr) && !stillEnabled;
					restoreOk = restoreRes.Ok && verifiedOff;
					if (!string.IsNullOrWhiteSpace(restoreRes.Message)) restoreMsg = restoreRes.Message;
					else if (!string.IsNullOrWhiteSpace(afterErr)) restoreMsg = "回读验证失败：" + afterErr;
				}
				catch (Exception ex)
				{
					restoreMsg = ex.Message;
				}
				if (!restoreOk)
				{
					return new
					{
						ok = false,
						disabledModules = _configState.DisabledModules ?? new List<string>(),
						settings = _configState.ForUi(),
						message = "停用内置任务管理器失败：未能还原系统默认任务管理器（" + restoreMsg + "）"
					};
				}
				notes.Add("已先还原系统默认任务管理器");
			}
		}

		// MT2106-004: 停用「核心调度」模块前必须先确认软关核真正回滚成功，回滚失败直接中止停用
		if (nextSet.Contains("cpusch") && !prevSet.Contains("cpusch") && _configState.CoreParkingEnabled)
		{
			bool resetOk = false;
			string resetMsg = string.Empty;
			try
			{
				lock (_coreParkingApplyGate)
				{
					var (okFlag, msgText, _) = _coreParkingService.ResetAll();
					resetOk = okFlag;
					resetMsg = msgText ?? string.Empty;
				}
			}
			catch (Exception ex)
			{
				resetOk = false;
				resetMsg = ex.Message;
			}
			if (!resetOk)
			{
				return new
				{
					ok = false,
					disabledModules = _configState.DisabledModules ?? new List<string>(),
					settings = _configState.ForUi(),
					message = "停用 CPU 调度模块失败：软关核回滚未完成（" + (string.IsNullOrWhiteSpace(resetMsg) ? "权限不足或电源方案写入失败" : resetMsg) + "），已保留当前模块以便重试恢复"
				};
			}
			_configState.CoreParkingEnabled = false;
			notes.Add("已安全回滚软关核设置");
		}

		// Safe linkage-preserving teardown for each newly disabled module
		if (nextSet.Contains("egpu") && !prevSet.Contains("egpu"))
		{
			if (string.Equals(_configState.EgpuGpuSource, "egpu", StringComparison.OrdinalIgnoreCase))
			{
				_configState.EgpuGpuSource = "auto";
				_systemController.GpuSourceMode = NormalizeGpuSource("auto");
				notes.Add("监控显卡源已切回自动");
			}
			_configState.EgpuApplyEnabled = false;
			_configState.EgpuAutoReapplyOnReconnect = false;
		}
		if (nextSet.Contains("gamecenter") && !prevSet.Contains("gamecenter"))
		{
			_configState.BackgroundAutoInjectEnabled = false;
			try
			{
				if (_frayxelService.IsRunning)
				{
					_frayxelService.Stop();
					notes.Add("已安全停止运行中的插帧");
				}
			}
			catch { }
		}
		if (nextSet.Contains("gamepad") && !prevSet.Contains("gamepad"))
		{
			_inputHubService.SetGamepadModuleDisabled(true);
			_virtualControllerService.SetOverlayInputMuted(muted: true);
			_joyConService?.SetOverlayInputMuted(muted: true);
			_globalWheelOverlay?.CloseWithoutAction();
		}
		if (nextSet.Contains("overlay") && !prevSet.Contains("overlay"))
		{
			if (_configState.OverlayLevel != 0)
			{
				_configState.OverlayLevel = 0;
				try { this.OverlayHudUpdated?.Invoke(); } catch { }
				notes.Add("已关闭悬浮窗");
			}
		}
		if (nextSet.Contains("ime") && !prevSet.Contains("ime"))
		{
			try
			{
				await _uiThread.InvokeAsync(delegate
				{
					try { _touchImeOverlay?.DisposeWebViewForExit(); } catch { }
					_touchImeOverlay = null;
					try { _gamepadImeOverlay?.DisposeWebViewForExit(); } catch { }
					_gamepadImeOverlay = null;
				});
				notes.Add("已释放双模输入法内存");
			}
			catch { }
		}
		if (nextSet.Contains("taskmgr") && !prevSet.Contains("taskmgr"))
		{
			try
			{
				if (_taskUi.IsValueCreated && _taskUi.Value.IsCompletedSuccessfully && _taskMgrForm != null)
				{
					MaxTool.App.BackgroundWork.Observe(_taskUi.Value.Result.BeginInvoke(new Action(() =>
					{
						try { _taskMgrForm?.Close(); } catch { }
						_taskMgrForm = null;
					})).Task);
				}
				_taskEnvironment = null;
			}
			catch { }
		}
		// cpusch 软关核已在前置检查阶段完成校验与安全回滚（MT2106-004）
		if (nextSet.Contains("extras") && !prevSet.Contains("extras"))
		{
			if (_configState.AudioHapticsEnabled)
			{
				_configState.AudioHapticsEnabled = false;
				try { _audioHaptics.Configure(enabled: false, _configState.AudioHapticsIntensity, _configState.AudioHapticsLowMinHz, _configState.AudioHapticsLowMaxHz, _configState.AudioHapticsHighMinHz, _configState.AudioHapticsHighMaxHz); } catch { }
			}
			if (_configState.RoundedCornerEnabled)
			{
				_configState.RoundedCornerEnabled = false;
				try
				{
					await _uiThread.InvokeAsync(delegate
					{
						RoundedCornerOverlay.Apply(false, _configState.RoundedCornerRadius, _configState.RoundedCornerInk);
					});
				}
				catch { }
			}
		}
		if (nextSet.Contains("aiapi") && !prevSet.Contains("aiapi"))
		{
			if (_configState.AiApiEnabled)
			{
				_configState.AiApiEnabled = false;
				try { _localAiApi?.Configure(false, _configState.AiApiPermissionLevel, _configState.AiApiPort, _configState.AiApiToken); } catch { }
				notes.Add("已停止本地 AI 接口监听并释放端口");
			}
		}

		lock (_saveGate)
		{
			_configState.DisabledModules = nextList;
			PersistSettingsNow();
		}
		if (nextSet.Contains("taskmgr") && !prevSet.Contains("taskmgr"))
		{
			// Persisted intent is now visible to standalone/elevated writers. Reconcile
			// a writer that had passed its check before publication of the disabled state.
			bool known = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.TryReadReplacementAfterWriters(out bool ours, out _);
			if (known && ours)
			{
				string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MaxTool.exe");
				await Task.Run(() => MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ApplyReplaceSystemTaskMgrWithElevationIfNeeded(false, exe, "--taskmgr")).ConfigureAwait(false);
				known = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.TryGetReplaceSystemTaskMgrState(out ours, out _);
			}
			if (!known || ours)
			{
				// Keep the local recovery window reachable, never report a completed disable.
				lock (_saveGate) { _configState.DisabledModules = nextList.Where(id => id != "taskmgr").ToList(); PersistSettingsNow(); }
				BroadcastStateSnapshot();
				return new { ok = false, disabledModules = _configState.DisabledModules, settings = _configState.ForUi(),
					message = "无法确认系统任务管理入口已还原，已保留本模块以便重试。" };
			}
		}
		if (prevSet.Contains("gamepad") != nextSet.Contains("gamepad"))
		{
			_inputHubService.SetGamepadModuleDisabled(nextSet.Contains("gamepad"));
			_virtualControllerService.ApplySettings(_configState);
			_joyConService?.ApplySettings(_configState);
			SyncGyroEffectiveProfile(_activeRuntimeGame);
			SyncGamepadImeMuteState();
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			disabledModules = nextList,
			settings = _configState.ForUi(),
			message = notes.Count > 0 ? ("模块设置已更新（" + string.Join("；", notes) + "）") : "模块设置已更新并生效"
		};
	}

	private object SetUiMemoryMode(JsonElement payload)
	{
		string raw = payload.TryGetProperty("mode", out var val) && val.ValueKind == JsonValueKind.String ? (val.GetString() ?? "balanced") : "balanced";
		string mode = NormalizeUiMemoryMode(raw);
		_configState.UiMemoryMode = mode;
		PersistSettingsNow();
		UiMemoryModeChanged?.Invoke(mode);
		if (mode != "fast")
		{
			if (!_consolePresented)
			{
				UpdateViewMemoryTarget("console", visible: false);
			}
			if (!_qamPresented)
			{
				UpdateViewMemoryTarget("qam", visible: false);
			}
		}
		else
		{
			Interlocked.Increment(ref _consoleSuspendToken);
			Interlocked.Increment(ref _qamSuspendToken);
			List<WebView2> allViews;
			lock (_registeredViews)
			{
				allViews = _registeredViews.ToList();
			}
			_uiThread.InvokeAsync(delegate
			{
				foreach (WebView2 view in allViews)
				{
					try
					{
						CoreWebView2 core = view.CoreWebView2;
						if (core != null)
						{
							if (core.IsSuspended) core.Resume();
							if (core.MemoryUsageTargetLevel != CoreWebView2MemoryUsageTargetLevel.Normal)
							{
								core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
							}
						}
					}
					catch { }
				}
				try { _touchImeOverlay?.ResumeForFastMode(); } catch { }
				try { _gamepadImeOverlay?.ResumeForFastMode(); } catch { }
			});
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			mode = mode,
			message = mode == "fast" ? "已切换为流畅模式（窗口常驻）" : mode == "ultra" ? "已切换为轻量模式（隐藏 3 分钟自动释放主界面内核）" : "已切换为均衡模式（推荐 · 隐藏自动休眠）"
		};
	}

	private void SyncDualImeAppearance()
	{
		string theme = UiThemeCatalog.Normalize(_configState.UiTheme);
		string style = NormalizeUiStyle(_configState.UiStyle);
		bool isLight = UiThemeCatalog.IsLight(theme);
		int fontScale = NormalizeUiFontScale(_configState.UiFontScalePercent);
		int cardOpacity = Math.Clamp(_configState.UiCardOpacityPercent, 0, 100);
		try
		{
			_touchImeOverlay?.SyncHostTheme(theme, style, isLight, fontScale, cardOpacity);
		}
		catch
		{
		}
		try
		{
			_gamepadImeOverlay?.SyncHostTheme(theme, style, isLight, fontScale, cardOpacity);
		}
		catch
		{
		}
	}

	private object HandleAppStoreEnqueue(JsonElement payload)
	{
		List<string> ids = new List<string>();
		if (payload.TryGetProperty("ids", out var arr) && arr.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement el in arr.EnumerateArray())
			{
				if (el.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(el.GetString()))
				{
					ids.Add(el.GetString()!);
				}
			}
		}
		else if (payload.TryGetProperty("id", out var single) && single.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(single.GetString()))
		{
			ids.Add(single.GetString()!);
		}
		string mode = payload.TryGetProperty("mode", out var m) && m.ValueKind == JsonValueKind.String ? (m.GetString() ?? "silent") : "silent";
		return EnsureAppDownloadService().Enqueue(_configState, ids, mode);
	}

	private Task<object> HandleAppStorePickDirAsync()
	{
		TaskCompletionSource<object> tcs = new TaskCompletionSource<object>();
		System.Windows.Application.Current?.Dispatcher.InvokeAsync(delegate
		{
			try
			{
				Microsoft.Win32.OpenFolderDialog dlg = new Microsoft.Win32.OpenFolderDialog
				{
					Title = "选择应用安装包下载目录",
					InitialDirectory = EnsureAppDownloadService().ResolveDownloadDir(_configState)
				};
				if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
				{
					_configState.AppStoreDownloadDir = dlg.FolderName.Trim();
					PersistSettingsNow();
					BroadcastStateSnapshot();
					tcs.TrySetResult(new { ok = true, downloadDir = _configState.AppStoreDownloadDir });
				}
				else
				{
					tcs.TrySetResult(new { ok = false, cancelled = true, downloadDir = EnsureAppDownloadService().ResolveDownloadDir(_configState) });
				}
			}
			catch (Exception ex)
			{
				tcs.TrySetResult(new { ok = false, message = ex.Message });
			}
		});
		return tcs.Task;
	}

	private object HandleAppStoreOpenDir()
	{
		try
		{
			string dir = EnsureAppDownloadService().ResolveDownloadDir(_configState);
			Directory.CreateDirectory(dir);
			Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{dir}\"", UseShellExecute = true });
			return new { ok = true, downloadDir = dir };
		}
		catch (Exception ex)
		{
			return new { ok = false, message = ex.Message };
		}
	}

	private object HandleAppStoreAddCustom(JsonElement payload)
	{
		string name = payload.TryGetProperty("name", out var n) ? (n.GetString()?.Trim() ?? "") : "";
		if (string.IsNullOrWhiteSpace(name))
		{
			return new { ok = false, message = "请填写软件名称" };
		}
		string cat = payload.TryGetProperty("cat", out var c) ? (c.GetString()?.Trim() ?? "tools") : "tools";
		string source = payload.TryGetProperty("source", out var s) ? (s.GetString()?.Trim() ?? "winget") : "winget";
		string wingetId = payload.TryGetProperty("wingetId", out var w) ? (w.GetString()?.Trim() ?? "") : "";
		string url = payload.TryGetProperty("url", out var u) ? (u.GetString()?.Trim() ?? "") : "";
		string desc = payload.TryGetProperty("desc", out var d) ? (d.GetString()?.Trim() ?? "") : "";
		if(source is not ("winget" or "github" or "official") ||
            (source=="winget" && !System.Text.RegularExpressions.Regex.IsMatch(wingetId,@"^[A-Za-z0-9][A-Za-z0-9.+_-]{0,199}$")) ||
            ((url.Length>0 || source!="winget") && (!Uri.TryCreate(url,UriKind.Absolute,out var safeUrl) || safeUrl.Scheme!="https")))
            return new {ok=false,message="请填写有效的软件包 ID 或 HTTPS 下载地址"};
        if(_configState.CustomStoreApps?.Any(app=>string.Equals(app.Name,name,StringComparison.OrdinalIgnoreCase) ||
            (wingetId.Length>0 && string.Equals(app.WingetId,wingetId,StringComparison.OrdinalIgnoreCase)) ||
            (url.Length>0 && app.Url==url))==true) return new {ok=false,message="该应用已经添加"};
        CustomStoreApp item = new CustomStoreApp
		{
			Id = "custom_" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
			Name = name,
			Cat = cat,
			Source = source,
			WingetId = wingetId,
			Url = url,
			Desc = string.IsNullOrWhiteSpace(desc) ? "用户自定义添加的常用软件。" : desc
		};
		_configState.CustomStoreApps ??= new List<CustomStoreApp>();
		_configState.CustomStoreApps.Insert(0, item);
		PersistSettingsNow();
		return EnsureAppDownloadService().GetStatus(_configState, false);
	}

	private object HandleAppStoreRemoveCustom(JsonElement payload)
	{
		string id = payload.TryGetProperty("id", out var idEl) ? (idEl.GetString()?.Trim() ?? "") : "";
		if (!string.IsNullOrWhiteSpace(id) && _configState.CustomStoreApps != null)
		{
			_configState.CustomStoreApps.RemoveAll(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
			PersistSettingsNow();
		}
		return EnsureAppDownloadService().GetStatus(_configState, false);
	}

	private object SetUiLanguage(JsonElement payload)
	{
		JsonElement value;
		JsonElement value2;
		string raw = (payload.TryGetProperty("language", out value) ? (value.GetString() ?? "auto") : (payload.TryGetProperty("uiLanguage", out value2) ? (value2.GetString() ?? "auto") : "auto"));
		string effectiveLanguage = EffectiveLanguage;
		string uiLanguage = UiLanguageResolver.NormalizeUiLanguage(raw);
		_configState.UiLanguage = uiLanguage;
		PersistSettingsNow();
		string effectiveLanguage2 = EffectiveLanguage;
		if (!string.Equals(effectiveLanguage, effectiveLanguage2, StringComparison.OrdinalIgnoreCase))
		{
			this.LanguageChanged?.Invoke(effectiveLanguage2);
		}
		SyncTaskMgrHostAppearance();
		SyncDualImeAppearance();
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			uiLanguage = uiLanguage,
			effectiveLanguage = effectiveLanguage2
		};
	}

	private async Task<object> ToggleOfflineWifiAsync(JsonElement payload)
	{
		JsonElement value = default(JsonElement);
		bool flag = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("radioOff", out value);
		if (flag)
		{
			flag = (int)(value.ValueKind - 5) <= 1;
		}
		bool? targetOff = (flag ? new bool?(value.GetBoolean()) : null);
		string message = await Task.Run(() => _toolbox.ToggleOfflineWifi(targetOff)).ConfigureAwait(continueOnCapturedContext: false);
		(bool Supported, bool IsRadioOff) wifiRadioStatus = _toolbox.GetWifiRadioStatus(forceRefresh: true);
		bool item = wifiRadioStatus.Supported;
		bool item2 = wifiRadioStatus.IsRadioOff;
		SystemControlState systemControl = (_systemSnapshotLatest = EnrichSystemState(_systemController.GetState(includeHardwareRefresh: false, ResolveTargetRenderPid())));
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			wifiSupported = item,
			wifiRadioOff = item2,
			message = message,
			systemControl = systemControl
		};
	}

	private void QueueSteadyEcoExitRestore(GameEntry? running, DateTime nowUtc)
	{
		if (IsVerifyOrCaptureCliRun || (!_steadyEcoActive && !_steadyEcoRestorePending))
		{
			return;
		}
		if (running != null && running.IsCurrentlyRunning)
		{
			if (_steadyEcoActive)
			{
				lock (_steadyEcoLock)
				{
					_lastSteadyGameSeenUtc = nowUtc;
				}
			}
		}
		else
		{
			if ((_configState.SteadyEcoMode ?? "off") == "always" || (_steadyEcoActive && nowUtc - _lastSteadyGameSeenUtc < TimeSpan.FromSeconds(3.2)))
			{
				return;
			}
			long tickCount = Environment.TickCount64;
			if (tickCount < Interlocked.Read(ref _steadyEcoExitTickAfter) || (!_steadyEcoActive && (!_steadyEcoRestorePending || _steadyEcoRestoreAttempts >= 3 || tickCount < _steadyEcoRestoreRetryAfter)) || Interlocked.CompareExchange(ref _steadyEcoExitTickRunning, 1, 0) != 0)
			{
				return;
			}
			Interlocked.Exchange(ref _steadyEcoExitTickAfter, tickCount + 750);
			Task.Run(delegate
			{
				try
				{
					lock (_steadyEcoLock)
					{
						GameEntry? activeRuntimeGame = _activeRuntimeGame;
						if ((activeRuntimeGame == null || !activeRuntimeGame.IsCurrentlyRunning) && _configState.SteadyEcoMode != "always")
						{
							UpdateSteadyEcoAutomation(_activeRuntimeGame, allowAutoToast: true);
						}
					}
				}
				catch (Exception ex)
				{
					LogDiag("steady-eco rollback tick: " + ex.GetType().Name);
				}
				finally
				{
					Interlocked.Exchange(ref _steadyEcoExitTickRunning, 0);
				}
			});
		}
	}

	private void UpdateSteadyEcoAutomation(GameEntry? running, bool allowAutoToast, bool forceImmediate = false)
	{
		lock (_steadyEcoLock)
		{
			string mode = (_configState.SteadyEcoMode ?? "off").Trim().ToLowerInvariant();
			bool anySubEnabled = _configState.SteadyEcoCpuEnabled || _configState.SteadyEcoBackgroundEnabled || _configState.SteadyEcoPeripheralEnabled;
			bool flag = running?.IsCurrentlyRunning ?? false;
			if (flag)
			{
				_lastSteadyGameSeenUtc = DateTime.UtcNow;
			}
			if (!WantSteadyEcoActive(mode, anySubEnabled, flag, forceImmediate))
			{
				RollbackSteadyEco(mode, allowAutoToast, forceImmediate);
			}
			else
			{
				EngageSteadyEco(running, flag, mode, allowAutoToast, forceImmediate);
			}
		}
	}

	private bool WantSteadyEcoActive(string mode, bool anySubEnabled, bool gameRunningNow, bool forceImmediate)
	{
		if (!anySubEnabled)
		{
			return false;
		}
		if (mode == "always")
		{
			return true;
		}
		if (mode != "auto")
		{
			return false;
		}
		if (gameRunningNow)
		{
			return true;
		}
		if (!forceImmediate && _steadyEcoActive)
		{
			return DateTime.UtcNow - _lastSteadyGameSeenUtc < TimeSpan.FromSeconds(3.2);
		}
		return false;
	}

	private void RollbackSteadyEco(string mode, bool allowAutoToast, bool forceImmediate)
	{
		long tickCount = Environment.TickCount64;
		bool retry = _steadyEcoRestorePending && (forceImmediate || (_steadyEcoRestoreAttempts < 3 && tickCount >= _steadyEcoRestoreRetryAfter));
		if (_steadyEcoActive || (!_steadyEcoRestorePending && (_powerOptimizer.IsApplied || _steadyEcoIsolator.IsolatedCount > 0)) || retry)
		{
			bool steadyEcoActive = _steadyEcoActive;
			_steadyEcoIsolator.RestoreAll();
			bool flag2 = _powerOptimizer.Restore() && _steadyEcoIsolator.IsolatedCount == 0;
			_systemController.InvalidatePowerSchemeCache();
			_steadyEcoActive = false;
			_lastAppliedSteadyPowerOpts = null;
			_lastSteadyIsolatedGamePid = 0;
			_steadyEcoRestorePending = !flag2;
			if (flag2)
			{
				_steadyEcoRestoreAttempts = 0;
			}
			else
			{
				_steadyEcoRestoreAttempts++;
				_steadyEcoRestoreRetryAfter = tickCount + 10000;
				LogDiag("steady-eco: power/background rollback not verified; recovery record retained");
			}
			if (steadyEcoActive && allowAutoToast && mode == "auto")
			{
				BroadcastEvent("toast", new
				{
					kind = (flag2 ? "info" : "warn"),
					message = (flag2 ? "游戏已退出，已释放本工具的稳帧调度接管" : "游戏已退出，电源或后台调度尚未确认恢复；已保留恢复记录")
				});
			}
		}
	}

	private void EngageSteadyEco(GameEntry? running, bool gameRunningNow, string mode, bool allowAutoToast, bool forceImmediate)
	{
		if (_configState.SteadyEcoBackgroundEnabled || _steadyEcoIsolator.IsolatedCount == 0)
		{
			_steadyEcoRestorePending = false;
			_steadyEcoRestoreAttempts = 0;
		}
		CpuTopologySnapshot current = CpuTopologyInspector.GetCurrent();
		int num;
		if (gameRunningNow)
		{
			AntiCheatInfo? antiCheatInfo = running?.AntiCheat;
			num = ((antiCheatInfo != null && antiCheatInfo.RiskLevel != 0) ? 1 : 0);
		}
		else
		{
			num = 0;
		}
		bool isOnlineAntiCheatGame = (byte)num != 0;
		SteadyEcoPowerOptions steadyEcoPowerOptions = new SteadyEcoPowerOptions(_configState.SteadyEcoCpuEnabled, _configState.SteadyEcoPeripheralEnabled, Math.Clamp(_configState.SteadyEcoCpuEpp, 0, 100), current.Kind, isOnlineAntiCheatGame);
		bool flag = !_steadyEcoActive;
		if (flag || forceImmediate || !object.Equals(steadyEcoPowerOptions, _lastAppliedSteadyPowerOpts))
		{
			_powerOptimizer.Apply(steadyEcoPowerOptions);
			_systemController.InvalidatePowerSchemeCache();
			_lastAppliedSteadyPowerOpts = steadyEcoPowerOptions;
		}
		int activePid = (gameRunningNow ? (running?.RunningPid).GetValueOrDefault() : 0);
		ApplySteadyBackgroundIsolation(current, running, activePid, flag, forceImmediate);
		_steadyEcoActive = true;
		if (flag && allowAutoToast && mode == "auto" && gameRunningNow && running != null)
		{
			BroadcastEvent("toast", new
			{
				kind = "info",
				message = "已随《" + running.Title + "》开启稳帧省电 · CPU EPP 与净空隔离生效"
			});
		}
	}

	private void ApplySteadyBackgroundIsolation(CpuTopologySnapshot topo, GameEntry? running, int activePid, bool newlyActivated, bool forceImmediate)
	{
		if (_configState.SteadyEcoBackgroundEnabled && !IsVerifyOrCaptureCliRun)
		{
			if (newlyActivated || forceImmediate || (activePid > 0 && activePid != _lastSteadyIsolatedGamePid))
			{
				_steadyEcoIsolator.ApplyPass(topo.BackgroundCpuSetIds, activePid, running?.InstallDirectory, running?.TargetRenderDirectory);
				_lastBackgroundIsolatePassUtc = DateTime.UtcNow;
				_lastSteadyIsolatedGamePid = activePid;
			}
		}
		else if (!_configState.SteadyEcoBackgroundEnabled && _steadyEcoIsolator.IsolatedCount > 0 &&
			(forceImmediate || !_steadyEcoRestorePending || (_steadyEcoRestoreAttempts < 3 && Environment.TickCount64 >= _steadyEcoRestoreRetryAfter)))
		{
			_steadyEcoIsolator.RestoreAll();
			_steadyEcoRestorePending = _steadyEcoIsolator.IsolatedCount != 0;
			_steadyEcoRestoreAttempts = _steadyEcoRestorePending ? _steadyEcoRestoreAttempts + 1 : 0;
			_steadyEcoRestoreRetryAfter = Environment.TickCount64 + 10000;
		}
	}

	private object SetCpuMaxFreq(JsonElement payload)
	{
		int @int = payload.GetProperty("mhz").GetInt32();
		int cpuMaxFreqMhz = ((@int > 0) ? Math.Clamp(@int, 1600, 5500) : 0);
		SystemControlState systemControlState = _systemController.SetCpuMaxFreqMhz(cpuMaxFreqMhz);
		_configState.CpuMaxFreqMhz = cpuMaxFreqMhz;
		PersistSettingsNow();
		BroadcastSystemState(systemControlState);
		BroadcastStateSnapshot();
		return systemControlState;
	}

	public int ResolveCpuFreqCeilingMhz()
	{
		if (_configState.CpuFreqCeilingMhz > 0)
		{
			return Math.Clamp(_configState.CpuFreqCeilingMhz, 800, 5500);
		}
		int? probedCpuFreqCeilingMhz = _probedCpuFreqCeilingMhz;
		if (!probedCpuFreqCeilingMhz.HasValue)
		{
			_probedCpuFreqCeilingMhz = probedCpuFreqCeilingMhz = ProbeCpuMaxMhz(out _probedCpuFreqSource);
		}
		return probedCpuFreqCeilingMhz.Value;
	}

	public static int ProbeCpuMaxMhz()
	{
		string source;
		return ProbeCpuMaxMhz(out source);
	}

	public static int ProbeCpuMaxMhz(out string source)
	{
		try
		{
			if (X86Base.IsSupported)
			{
				int num = X86Base.CpuId(22, 0).Ebx & 0xFFFF;
				if (num >= 800)
				{
					source = "cpuid";
					return SnapNominalMhz(num);
				}
			}
		}
		catch
		{
		}
		(int, string) tuple = CpuMaxFreqCatalog.Lookup(CpuMaxFreqCatalog.ReadCpuName());
		if (tuple.Item1 >= 800)
		{
			source = "table:" + tuple.Item2;
			return Math.Clamp(tuple.Item1, 800, 5500);
		}
		source = "default";
		return 5000;
	}

	private static readonly (int Watts, double Ratio)[] CpuFreqTdpAnchors = new (int, double)[]
	{
		(3, 0.255),
		(5, 0.314),
		(8, 0.392),
		(10, 0.451),
		(15, 0.549),
		(20, 0.627),
		(30, 0.745),
		(45, 0.863),
		(55, 0.922),
		(60, 0.961),
		(70, 1.000)
	};

	private static int SnapNominalMhz(int rawMhz)
	{
		return Math.Clamp((int)(Math.Round(rawMhz / 50.0) * 50.0), 800, 5500);
	}

	private static int RoundToStepMhz(double rawMhz, int stepMhz = 100)
	{
		return (int)(Math.Round(rawMhz / stepMhz) * stepMhz);
	}

	private int CpuFreqMaxForTdp(int watts)
	{
		int ceiling = Math.Clamp(SnapNominalMhz(ResolveCpuFreqCeilingMhz()), 800, 5500);
		double ratio;
		if (watts <= CpuFreqTdpAnchors[0].Watts)
		{
			ratio = CpuFreqTdpAnchors[0].Ratio;
		}
		else if (watts >= CpuFreqTdpAnchors[CpuFreqTdpAnchors.Length - 1].Watts)
		{
			ratio = 1.0;
		}
		else
		{
			ratio = 1.0;
			for (int i = 0; i < CpuFreqTdpAnchors.Length - 1; i++)
			{
				var a = CpuFreqTdpAnchors[i];
				var b = CpuFreqTdpAnchors[i + 1];
				if (watts >= a.Watts && watts <= b.Watts)
				{
					double t = (double)(watts - a.Watts) / (b.Watts - a.Watts);
					ratio = a.Ratio + (b.Ratio - a.Ratio) * t;
					break;
				}
			}
		}
		int target = ratio >= 0.999 ? ceiling : Math.Clamp(RoundToStepMhz(ceiling * ratio, 100), 800, ceiling);
		int baseMhz = ResolveCpuBaseMhz();
		string boostMode = _systemController.PeekCpuBoostMode();
		if (baseMhz > 0 && string.Equals(boostMode, "off", StringComparison.OrdinalIgnoreCase))
		{
			target = Math.Min(target, Math.Max(800, baseMhz));
		}
		else if (string.Equals(boostMode, "aggressive", StringComparison.OrdinalIgnoreCase) && watts >= 55)
		{
			target = Math.Min(ceiling, target + 200);
		}
		return target;
	}

	private static int ResolveCpuBaseMhz()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
			if (registryKey?.GetValue("~MHz") is int num && num >= 400)
			{
				return SnapNominalMhz(num);
			}
		}
		catch
		{
		}
		return 0;
	}

	private static int? VerifiedFrequencyTdp(HardwareDaemonStatus? hw, PowerWriteScope scope)
	{
		if (hw == null || !MatchesTdpContext(hw, scope) || !FreshTdpReadback(hw)) return null;
		TdpPowerTarget applied = new TdpPowerTarget(hw.AppliedTdpWatts, hw.AppliedSlowWatts, hw.AppliedFastWatts);
		return applied.StapmWatts >= 3 && applied.StapmWatts <= 120 && applied.SlowWatts >= 3 && applied.SlowWatts <= 130 &&
			applied.FastWatts >= applied.SlowWatts && applied.FastWatts <= 140 && VerifyPowerReadback(applied, hw).Verified
			? applied.StapmWatts : null;
	}

	private bool ApplyCpuFrequencyOptimizationForTdp(int watts, string trigger = "tdp",
		PowerWriteScope? expectedScope = null, HardwareDaemonStatus? verifiedHardware = null)
	{
		lock (_cpuFrequencyApplyGate)
		{
			if (!_configState.CpuFrequencyOptimizationEnabled || IsVerifyOrCaptureCliRun ||
				_watchdogCts.IsCancellationRequested || Volatile.Read(ref _powerSuspended) != 0 ||
				(!_configState.CpuFreqAutoAc && !_configState.CpuFreqAutoDc)) return false;
			PowerWriteScope scope = expectedScope ?? PowerScope();
			HardwareDaemonStatus? hardware = verifiedHardware ?? _systemSnapshotLatest?.HardwareService;
			if (scope != PowerScope() || VerifiedFrequencyTdp(hardware, scope) != watts) return false;
			int target = CpuFreqMaxForTdp(watts);
			lock (_saveGate)
			{
				if (scope != PowerScope() || !_configState.CpuFrequencyOptimizationEnabled) return false;
				int oldAc = _configState.CpuFreqAcMhz;
				int oldDc = _configState.CpuFreqDcMhz;
				if (_configState.CpuFreqAutoAc) _configState.CpuFreqAcMhz = target;
				if (_configState.CpuFreqAutoDc) _configState.CpuFreqDcMhz = target;
				// Explicitly distinguish saved intent from verified Windows plan.
				try
				{
					if (oldAc != _configState.CpuFreqAcMhz || oldDc != _configState.CpuFreqDcMhz) PersistSettingsNow();
				}
				catch (Exception ex)
				{
					_configState.CpuFreqAcMhz = oldAc;
					_configState.CpuFreqDcMhz = oldDc;
					StartupDebug("cpu-freq-opt target not saved: " + ex.GetType().Name);
					return false;
				}
				if (scope != PowerScope() || !_configState.CpuFrequencyOptimizationEnabled) return false;
				try
				{
					CpuPowerPlanResult receipt = _systemController.SetCpuFrequencyVerified(_configState.CpuFreqAcMhz, _configState.CpuFreqDcMhz);
					bool verified = receipt.Complete && scope == PowerScope();
					if (!verified) _cpuFreqLastTdp = -1;
					StartupDebug($"cpu-freq-opt apply trig={trigger} verifiedTdp={watts}W planVerified={verified} scheme={receipt.Scheme}: {receipt.Describe(" MHz")}");
					BroadcastEvent("powerSettingsPatched", new
					{
						cpuFreqAcMhz = _configState.CpuFreqAcMhz,
						cpuFreqDcMhz = _configState.CpuFreqDcMhz,
						cpuFreqAutoAc = _configState.CpuFreqAutoAc,
						cpuFreqAutoDc = _configState.CpuFreqAutoDc,
						cpuFreqPlanVerified = verified,
						cpuFreqTrigger = trigger
					});
					return verified;
				}
				catch (Exception ex)
				{
					_cpuFreqLastTdp = -1;
					StartupDebug($"cpu-freq-opt apply failed trig={trigger} verifiedTdp={watts}W: {ex.Message}");
					return false;
				}
			}
		}
	}

	private void StartCpuFreqWatchdog()
	{
		if (IsVerifyOrCaptureCliRun || _watchdogCts.IsCancellationRequested || _cpuFreqWatchdog != null) return;
		// A saved target is not a successful baseline; start from no confirmed tuple.
		_cpuFreqLastScheme = Guid.Empty;
		_cpuFreqLastTdp = -1;
		_cpuFreqLastBoost = string.Empty;
		_cpuFreqWatchdog = new System.Threading.Timer(delegate { CpuFreqWatchdogTick(); }, null, 3000, 2000);
	}

	private void CpuFreqWatchdogTick()
	{
		if (Interlocked.CompareExchange(ref _cpuFreqWatchdogRunning, 1, 0) != 0) return;
		try
		{
			if (!_configState.CpuFrequencyOptimizationEnabled || IsVerifyOrCaptureCliRun || _watchdogCts.IsCancellationRequested ||
				Volatile.Read(ref _powerSuspended) != 0 || Environment.TickCount64 < Interlocked.Read(ref _cpuFreqRetryAfter)) return;
			PowerWriteScope scope = PowerScope();
			if (!IsStableAutomaticAc(scope.OnAc) || (!_configState.CpuFreqAutoAc && !_configState.CpuFreqAutoDc)) return;
			HardwareDaemonStatus? hw = _systemSnapshotLatest?.HardwareService;
			int? confirmedTdp = VerifiedFrequencyTdp(hw, scope);
			if (!confirmedTdp.HasValue) return; // never a saved or failed CurrentTdpWatts
			Guid scheme = SystemControlService.CurrentPowerSchemeGuid();
			if (scheme == Guid.Empty) return;
			string boost = _systemController.PeekCpuBoostMode();
			int watts = confirmedTdp.Value;
			int expected = CpuFreqMaxForTdp(watts);
			bool changed = scheme != _cpuFreqLastScheme || watts != _cpuFreqLastTdp || !string.Equals(boost, _cpuFreqLastBoost, StringComparison.Ordinal);
			bool drift = (_configState.CpuFreqAutoAc && _configState.CpuFreqAcMhz != expected) ||
				(_configState.CpuFreqAutoDc && _configState.CpuFreqDcMhz != expected);
			if (!changed && !drift) return;
			// Failed/unknown writes don't advance the confirmed tuple; throttle retries.
			Interlocked.Exchange(ref _cpuFreqRetryAfter, Environment.TickCount64 + 10000);
			if (ApplyCpuFrequencyOptimizationForTdp(watts, changed ? "watchdog:confirmed-context" : "watchdog:curve", scope, hw))
			{
				_cpuFreqLastScheme = scheme;
				_cpuFreqLastTdp = watts;
				_cpuFreqLastBoost = boost;
				Interlocked.Exchange(ref _cpuFreqRetryAfter, 0);
			}
		}
		catch (Exception ex) { StartupDebug("cpu-freq-watchdog: " + ex.Message); }
		finally { Interlocked.Exchange(ref _cpuFreqWatchdogRunning, 0); }
	}

	private void TryApplyCpuFrequencyOptimization()
	{
		try
		{
			PowerWriteScope scope = PowerScope();
			HardwareDaemonStatus? hw = _systemSnapshotLatest?.HardwareService;
			int? watts = VerifiedFrequencyTdp(hw, scope);
			if (_configState.CpuFrequencyOptimizationEnabled && watts.HasValue && IsStableAutomaticAc(scope.OnAc))
				ApplyCpuFrequencyOptimizationForTdp(watts.Value, "startup:confirmed", scope, hw);
		}
		catch (Exception ex) { StartupDebug("cpu-freq-opt apply failed: " + ex.Message); }
	}

	private object SetCpuBoostAndResync(JsonElement payload)
	{
		JsonElement value;
		string text = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("mode", out value)) ? (value.GetString() ?? "aggressive") : "aggressive");
		JsonElement value2;
		string text2 = (payload.TryGetProperty("supply", out value2) ? (value2.GetString() ?? "both") : "both");
		bool flag;
		switch (text2)
		{
		case "ac":
		case "dc":
		case "both":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			return new
			{
				ok = false,
				message = "未知供电范围"
			};
		}
		CpuPowerPlanResult cpuPowerPlanResult = _systemController.WriteCpuBoost(text, text2 != "dc", text2 != "ac");
		if (cpuPowerPlanResult.Complete)
		{
			PowerWriteScope scope = PowerScope();
			HardwareDaemonStatus? hw = _systemSnapshotLatest?.HardwareService;
			int? verified = VerifiedFrequencyTdp(hw, scope);
			if (verified.HasValue) ApplyCpuFrequencyOptimizationForTdp(verified.Value, "boost:" + text, scope, hw);
		}
		SystemControlState state = _systemController.GetState();
		BroadcastSystemState(state);
		return new
		{
			ok = cpuPowerPlanResult.Complete,
			result = cpuPowerPlanResult,
			systemControl = state,
			message = cpuPowerPlanResult.Describe()
		};
	}

	private object SetCpuFrequencyOptimization(JsonElement payload)
	{
		lock (_cpuFrequencyApplyGate)
		{
			bool flag = ReadCpuFrequencyFlag(payload, "enabled") ?? _configState.CpuFrequencyOptimizationEnabled;
			_configState.CpuFrequencyOptimizationEnabled = flag;
			_cpuFreqLastTdp = -1;
			Interlocked.Exchange(ref _cpuFreqRetryAfter, 0);
			if (!flag) return DisableCpuFrequencyOptimization();
			return EnableCpuFrequencyOptimization(payload);
		}
	}

	private static bool? ReadCpuFrequencyFlag(JsonElement payload, string property)
	{
		if (payload.TryGetProperty(property, out var value) && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False))
		{
			return value.ValueKind == JsonValueKind.True;
		}
		return null;
	}

	private object DisableCpuFrequencyOptimization()
	{
		PersistSettingsNow();
		return ReportCpuFrequency(_systemController.SetCpuFrequencyVerified(0, 0));
	}

	private object EnableCpuFrequencyOptimization(JsonElement payload)
	{
		ApplyCpuFrequencyModeSwitches(payload);
		ApplyCpuFrequencyLimits(payload);
		PersistSettingsNow();
		if ((_configState.CpuFreqAutoAc || _configState.CpuFreqAutoDc) &&
			!VerifiedFrequencyTdp(_systemSnapshotLatest?.HardwareService, PowerScope()).HasValue)
		{
			// Preserve the user's preference without applying a CPU frequency
			// calculated from an unverified/failed saved TDP target.
			BroadcastStateSnapshot();
			return new { ok = true, preferenceSaved = true, planVerified = false, message = "已保存设置，等待功耗读回核验后同步 CPU 频率" };
		}
		return ReportCpuFrequency(_systemController.SetCpuFrequencyVerified(_configState.CpuFreqAcMhz, _configState.CpuFreqDcMhz));
	}

	private object ReportCpuFrequency(CpuPowerPlanResult receipt)
	{
		SystemControlState state = _systemController.GetState();
		BroadcastSystemState(state);
		BroadcastStateSnapshot();
		string text = receipt.Describe(" MHz");
		StartupDebug($"cpu-freq-opt {receipt.State} plan={receipt.Scheme}: {text}");
		return new
		{
			ok = receipt.Complete,
			preferenceSaved = true,
			planVerified = receipt.Complete,
			result = receipt,
			systemControl = state,
			message = text
		};
	}

	private void ApplyCpuFrequencyModeSwitches(JsonElement payload)
	{
		bool? flag = ReadCpuFrequencyFlag(payload, "autoAc");
		if (flag.HasValue)
		{
			bool valueOrDefault = flag.GetValueOrDefault();
			_configState.CpuFreqAutoAc = valueOrDefault;
		}
		flag = ReadCpuFrequencyFlag(payload, "autoDc");
		if (flag.HasValue)
		{
			bool valueOrDefault2 = flag.GetValueOrDefault();
			_configState.CpuFreqAutoDc = valueOrDefault2;
		}
	}

	private void ApplyCpuFrequencyLimits(JsonElement payload)
	{
		if (payload.TryGetProperty("ceilingMhz", out var value) && value.ValueKind == JsonValueKind.Number)
		{
			_configState.CpuFreqCeilingMhz = Math.Clamp(value.GetInt32(), 0, 5500);
			_probedCpuFreqCeilingMhz = null;
		}
		PowerWriteScope scope = PowerScope();
		int? verifiedWatts = VerifiedFrequencyTdp(_systemSnapshotLatest?.HardwareService, scope);
		int? autoMhz = verifiedWatts.HasValue ? CpuFreqMaxForTdp(verifiedWatts.Value) : null;
		_configState.CpuFreqAcMhz = ReadCpuFrequencyLimit(payload, "acMhz", _configState.CpuFreqAcMhz, autoMhz ?? _configState.CpuFreqAcMhz, _configState.CpuFreqAutoAc);
		_configState.CpuFreqDcMhz = ReadCpuFrequencyLimit(payload, "dcMhz", _configState.CpuFreqDcMhz, autoMhz ?? _configState.CpuFreqDcMhz, _configState.CpuFreqAutoDc);
	}

	private static int ReadCpuFrequencyLimit(JsonElement payload, string property, int current, int autoMhz, bool auto)
	{
		if (payload.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number)
		{
			return Math.Clamp(value.GetInt32(), 800, 5500);
		}
		if (!auto)
		{
			return current;
		}
		return autoMhz;
	}

	private object BuildHdrStatePayload()
	{
		try
		{
			IReadOnlyList<HdrControlService.HdrDisplayState> states = _hdrControl.GetStates();
			HdrControlService.HdrDisplayState? hdrDisplayState = states.FirstOrDefault((HdrControlService.HdrDisplayState s) => s.IsPrimary) ?? states.FirstOrDefault();
			return new
			{
				ok = ((object?)hdrDisplayState != null && hdrDisplayState.Error == null),
				supported = (hdrDisplayState?.Supported ?? false),
				enabled = (hdrDisplayState?.Enabled ?? false),
				displayName = (hdrDisplayState?.DisplayName ?? string.Empty),
				error = hdrDisplayState?.Error,
				states = states
			};
		}
		catch (Exception ex)
		{
			LogDiag("读取 HDR 状态失败：" + ex.Message);
			return new
			{
				ok = false,
				supported = false,
				enabled = false,
				displayName = string.Empty,
				error = "读取 HDR 状态失败：" + ex.Message,
				states = Array.Empty<object>()
			};
		}
	}

	private async Task<object> SetHdrStateAsync(JsonElement payload)
	{
		bool on;
		try
		{
			on = payload.GetProperty("on").GetBoolean();
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				error = "setHdrState 参数错误：" + ex.Message
			};
		}
		try
		{
			HdrControlService.HdrToggleResult hdrToggleResult = await Task.Run(() => _hdrControl.SetHdr(on)).ConfigureAwait(continueOnCapturedContext: false);
			LogDiag($"HDR 切换 on={on} → ok={hdrToggleResult.Ok} enabled={hdrToggleResult.Enabled} display={hdrToggleResult.DisplayName} err={hdrToggleResult.Error ?? "-"}");
			return new
			{
				ok = hdrToggleResult.Ok,
				supported = hdrToggleResult.Supported,
				enabled = hdrToggleResult.Enabled,
				displayName = hdrToggleResult.DisplayName,
				error = hdrToggleResult.Error,
				states = hdrToggleResult.States
			};
		}
		catch (Exception ex2)
		{
			LogDiag("切换 HDR 失败：" + ex2.Message);
			return new
			{
				ok = false,
				supported = false,
				enabled = false,
				displayName = string.Empty,
				error = "切换 HDR 失败：" + ex2.Message,
				states = Array.Empty<object>()
			};
		}
	}

	private async Task<object> SetBatteryChargeLimitAsync(JsonElement payload)
	{
		if (IsVerifyOrCaptureCliRun || !WindowsOptimizePower.ReadableSystemBattery())
		{
			return new
			{
				ok = false,
				applied = false,
				verified = false,
				message = "未确认有可读取的电池，没有更改设置。"
			};
		}
		long request = Interlocked.Increment(ref _chargeRequest);
		long epoch = Interlocked.Read(ref _devicePowerWorkToken);
		return await Task.Run((Func<object>)delegate
		{
			lock (_chargeLimitGate)
			{
				if (request != Interlocked.Read(ref _chargeRequest) || epoch != Interlocked.Read(ref _devicePowerWorkToken) || Volatile.Read(ref _powerSuspended) != 0 || !WindowsOptimizePower.ReadableSystemBattery())
				{
					return new
					{
						ok = false,
						applied = false,
						verified = false,
						message = "设备或设置已变化，没有下发旧请求。"
					};
				}
				BatteryChargeLimitStatus currentBounds = _chargeLimitService.GetStatus(_configState.BatteryChargeLimitEnabled, _configState.BatteryChargeLimitPercent);
				int minPct = (currentBounds.MinPercent >= 20 && currentBounds.MinPercent <= 95) ? currentBounds.MinPercent : 40;
				int maxPct = (currentBounds.MaxPercent >= minPct && currentBounds.MaxPercent <= 100) ? currentBounds.MaxPercent : 100;
				JsonElement value;
				bool flag = (payload.TryGetProperty("enabled", out value) ? value.GetBoolean() : _configState.BatteryChargeLimitEnabled);
				JsonElement value2;
				int num = (payload.TryGetProperty("percent", out value2) ? Math.Clamp(value2.GetInt32(), minPct, maxPct) : Math.Clamp(_configState.BatteryChargeLimitPercent, minPct, maxPct));
				if (flag && num >= 100)
				{
					flag = false;
					num = 100;
				}
				var (flag2, batteryChargeLimitStatus) = _chargeLimitService.Apply(flag, num);
				if (!flag2)
				{
					return new
					{
						ok = false,
						applied = false,
						verified = false,
						status = batteryChargeLimitStatus,
						message = (batteryChargeLimitStatus.Message ?? "充电上限未确认，没有保存。")
					};
				}
				if (epoch != Interlocked.Read(ref _devicePowerWorkToken) || !WindowsOptimizePower.ReadableSystemBattery())
				{
					return new
					{
						ok = false,
						applied = false,
						verified = false,
						message = "提交后设备状态变化，结果未知，没有保存。"
					};
				}
				int retMin = (batteryChargeLimitStatus.MinPercent >= 20 && batteryChargeLimitStatus.MinPercent <= 95) ? batteryChargeLimitStatus.MinPercent : minPct;
				int targetPercent = batteryChargeLimitStatus.TargetPercent;
				int num2 = ((targetPercent >= retMin && targetPercent <= 100) ? batteryChargeLimitStatus.TargetPercent : num);
				lock (_saveGate)
				{
					(bool, int) tuple2 = (_configState.BatteryChargeLimitEnabled, _configState.BatteryChargeLimitPercent);
					_configState.BatteryChargeLimitEnabled = flag;
					_configState.BatteryChargeLimitPercent = num2;
					try
					{
						PersistSettingsNow();
					}
					catch
					{
						(_configState.BatteryChargeLimitEnabled, _configState.BatteryChargeLimitPercent) = tuple2;
						return new
						{
							ok = false,
							applied = true,
							verified = false,
							message = "设备已应答，但设置没有保存；请重新读取。"
						};
					}
				}
				BroadcastStateSnapshot();
				return new
				{
					ok = true,
					applied = flag2,
					verified = (batteryChargeLimitStatus.Backend == "gpd_ec" && batteryChargeLimitStatus.HardwareReadbackPercent == (flag ? num2 : 100)),
					status = batteryChargeLimitStatus,
					batteryChargeLimitEnabled = flag,
					batteryChargeLimitPercent = num2
				};
			}
		}).ConfigureAwait(continueOnCapturedContext: false);
	}

	private LocalAiApiService EnsureLocalAiApiInitialized()
	{
		lock (_aiApiInitGate)
			return _localAiApi ??= new LocalAiApiService(ExecuteAiApiToolAsync, () => CurrentAppVersion, delegate(string m) { LogDiag(m); });
	}

	private MaxTool.TaskMgr.Core.Services.TaskMgrEngine GetOrCreateAiTaskMgrEngine()
	{
		lock (_aiTaskMgrGate)
		{
			if (_sharedAiTaskMgr != null)
			{
				return _sharedAiTaskMgr;
			}
			string dataDir = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.ResolveCanonicalDataDir(Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "TaskMgr"));
			var bridge = new MaxTool.App.TaskMgr.MaxToolTaskMgrBridge(() => _systemSnapshotLatest, (_, _, _) => BroadcastStateSnapshot(), _systemController);
			_sharedAiTaskMgr = new MaxTool.TaskMgr.Core.Services.TaskMgrEngine(bridge, dataDir);
			return _sharedAiTaskMgr;
		}
	}

	private string? TryExportTaskMgrSpikesJson()
	{
		try
		{
			lock (_aiTaskMgrGate)
			{
				return _sharedAiTaskMgr?.ExportRecentSpikesJson();
			}
		}
		catch
		{
			return null;
		}
	}

	private object SaveAiApiSettings(JsonElement payload)
	{
		lock (_saveGate) return SaveAiApiLocked(payload);
	}

	private object SaveAiApiLocked(JsonElement payload)
	{
		var api = EnsureLocalAiApiInitialized();
		bool enabled = _configState.AiApiEnabled;
		string perm = _configState.AiApiPermissionLevel;
		int port = _configState.AiApiPort;
		bool regen = false;
		if (payload.ValueKind == JsonValueKind.Object)
		{
			if (payload.TryGetProperty("enabled", out var en) && (en.ValueKind == JsonValueKind.True || en.ValueKind == JsonValueKind.False))
				enabled = en.GetBoolean();
			if (payload.TryGetProperty("permissionLevel", out var pl) && pl.ValueKind == JsonValueKind.String)
				perm = LocalAiApiService.NormalizePermissionLevel(pl.GetString());
			if (payload.TryGetProperty("port", out var pEl) && pEl.ValueKind == JsonValueKind.Number)
				port = LocalAiApiService.NormalizePort(pEl.GetInt32());
			if (payload.TryGetProperty("regenerateToken", out var rt) && rt.ValueKind == JsonValueKind.True)
				regen = true;
		}
		var previous = new AiApiSaveSnapshot(_configState.AiApiEnabled, _configState.AiApiPermissionLevel, _configState.AiApiPort, _configState.AiApiToken);
		string nextToken = regen || (enabled && string.IsNullOrWhiteSpace(previous.Token)) ? LocalAiApiService.GenerateToken() : previous.Token;
		var requested = new AiApiSaveSnapshot(enabled, perm, port, nextToken);

		AiApiSaveOutcome outcome = LocalAiApiService.ExecuteSaveTransition(
			previous,
			requested,
			snap =>
			{
				_configState.AiApiEnabled = snap.Enabled;
				_configState.AiApiPermissionLevel = snap.PermissionLevel;
				_configState.AiApiPort = snap.Port;
				_configState.AiApiToken = snap.Token;
				PersistSettingsNow();
			},
			snap =>
			{
				api.Configure(snap.Enabled, snap.PermissionLevel, snap.Port, snap.Token);
				return api.IsListening;
			});

		_configState.AiApiEnabled = outcome.Effective.Enabled;
		_configState.AiApiPermissionLevel = outcome.Effective.PermissionLevel;
		_configState.AiApiPort = outcome.Effective.Port;
		_configState.AiApiToken = outcome.Effective.Token;
		_aiApiPersistDirty = !outcome.Persisted;
		_aiApiPersistError = outcome.Persisted ? string.Empty : outcome.Message;

		if (!outcome.Ok)
		{
			QueueFreshState();
			return new
			{
				ok = false,
				persisted = outcome.Persisted,
				runtimeApplied = outcome.RuntimeApplied,
				aiApi = GetAiApiStatusPayload(api),
				message = outcome.Message
			};
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			persisted = true,
			runtimeApplied = true,
			aiApi = GetAiApiStatusPayload(api),
			regenerated = regen
		};
	}

	private object GetAiApiCopyPayload(JsonElement payload)
	{
		lock (_saveGate) return CopyApiLocked(payload);
	}

	private object CopyApiLocked(JsonElement payload)
	{
		if (string.IsNullOrWhiteSpace(_configState.AiApiToken))
		{
			_configState.AiApiToken = LocalAiApiService.GenerateToken();
			PersistSettingsNow();
		}
		using var api = new LocalAiApiService(
			static (_, _) => Task.FromResult(new AiApiCallResult(false, new { }, "preview_only", 403)),
			() => CurrentAppVersion,
			delegate { });
		api.Configure(
			enabled: false,
			_configState.AiApiPermissionLevel,
			_configState.AiApiPort,
			token: _configState.AiApiToken);
		string kind = (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("kind", out var kEl)) ? (kEl.GetString() ?? "mcp") : "mcp";
		string text = kind.ToLowerInvariant() switch
		{
			"guide" => api.BuildApiGuideText(),
			"skill" => api.BuildAiSkillMarkdown(),
			"prompts" => api.BuildAiPromptExamplesText(),
			_ => api.BuildMcpConfigJson()
		};
		return new { ok = true, kind, text };
	}

	private object ExportAiSkill(JsonElement payload)
	{
		try
		{
			string target = SaveStr(payload, "target").ToLowerInvariant();
			if (target != "agents") target = "desktop";
			string markdown;
			lock (_saveGate)
			{
				// 使用临时非监听实例渲染最新配置，避免导出说明时意外启动服务或改动运行态权限
				using var previewApi = new LocalAiApiService(
					static (_, _) => Task.FromResult(new AiApiCallResult(false, new { }, "preview_only", 403)),
					() => CurrentAppVersion,
					delegate { });
				previewApi.Configure(
					enabled: false,
					_configState.AiApiPermissionLevel,
					_configState.AiApiPort,
					token: string.Empty);
				markdown = previewApi.BuildAiSkillMarkdown();
			}
			string profileDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			string outPath = target == "agents"
				? Path.Combine(profileDir, ".agents", "skills", "maxtool", "SKILL.md")
				: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "MaxTool-AI-Skill", "SKILL.md");
			string? dir = Path.GetDirectoryName(outPath);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
			File.WriteAllText(outPath, markdown, new UTF8Encoding(false));
			return new { ok = true, target, path = outPath, message = "已导出 SKILL.md（不含密钥）：" + outPath };
		}
		catch (Exception ex)
		{
			return new { ok = false, message = "导出 AI Skill 失败：" + ex.Message };
		}
	}

	private object CompleteOnboarding(JsonElement payload)
	{
		bool completed = SaveBool(payload, "completed", fallback: true);
		string deviceType = SaveStr(payload, "deviceType").ToLowerInvariant();
		if (deviceType != "handheld" && deviceType != "laptop" && deviceType != "desktop")
		{
			deviceType = string.Empty;
		}
		lock (_saveGate)
		{
			bool oldCompleted = _configState.OnboardingCompleted;
			string oldDeviceType = _configState.OnboardingDeviceType;
			_configState.OnboardingCompleted = completed;
			if (!string.IsNullOrEmpty(deviceType))
			{
				_configState.OnboardingDeviceType = deviceType;
			}
			try
			{
				PersistSettingsNow();
			}
			catch (Exception ex)
			{
				_configState.OnboardingCompleted = oldCompleted;
				_configState.OnboardingDeviceType = oldDeviceType;
				LogDiag("completeOnboarding save failed: " + ex.Message);
				return new { ok = false, message = "新手引导完成标记未保存", settings = _configState.ForUi() };
			}
		}
		BroadcastStateSnapshot();
		return new { ok = true, settings = _configState.ForUi() };
	}

	private object RefreshPeripheralBatteries(bool background = false)
	{
		var items = _systemController.RefreshPeripheralBatteriesNow(out long generation, background);
		BroadcastEvent("peripheralBatteryTelemetry", new { peripheralBatteries = items, peripheralBatteryGeneration = generation });
		return new { ok = true, items, generation };
	}

	internal static AiApiCallResult WrapAiBusinessResult(object? res, int failStatusCode = 409)
	{
		if (res == null)
		{
			return new AiApiCallResult(false, new { }, "底层未返回有效结果", failStatusCode);
		}
		try
		{
			JsonElement je = res is JsonElement raw ? raw : JsonSerializer.SerializeToElement(res);
			if (je.ValueKind == JsonValueKind.Object)
			{
				string? msg = null;
				if (je.TryGetProperty("message", out var mEl) && mEl.ValueKind == JsonValueKind.String) msg = mEl.GetString();
				else if (je.TryGetProperty("error", out var eEl) && eEl.ValueKind == JsonValueKind.String) msg = eEl.GetString();

				if (je.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.False)
				{
					return new AiApiCallResult(false, res, string.IsNullOrWhiteSpace(msg) ? "底层拒绝执行该操作" : msg, failStatusCode);
				}
				bool hasSaved = je.TryGetProperty("saved", out var svEl) && (svEl.ValueKind == JsonValueKind.True || svEl.ValueKind == JsonValueKind.False);
				bool hasHw = je.TryGetProperty("hardwareApplied", out var hwEl) && (hwEl.ValueKind == JsonValueKind.True || hwEl.ValueKind == JsonValueKind.False);
				if (hasSaved && hasHw && !svEl.GetBoolean() && !hwEl.GetBoolean())
				{
					return new AiApiCallResult(false, res, string.IsNullOrWhiteSpace(msg) ? "未保存且未写入硬件" : msg, failStatusCode);
				}
			}
		}
		catch
		{
		}
		return new AiApiCallResult(true, res);
	}

	private static bool TryReadRequiredInt(JsonElement args, string key, int min, int max, out int value, out string? error)
	{
		value = 0;
		error = null;
		if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var el) || el.ValueKind != JsonValueKind.Number || !el.TryGetInt32(out value))
		{
			error = $"缺少有效的整数参数 '{key}'";
			return false;
		}
		if (value < min || value > max)
		{
			error = $"参数 '{key}' 超出允许范围 [{min}, {max}]";
			return false;
		}
		return true;
	}

	private static bool TryReadRequiredBool(JsonElement args, string key, out bool value, out string? error)
	{
		value = false;
		error = null;
		if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var el) || (el.ValueKind != JsonValueKind.True && el.ValueKind != JsonValueKind.False))
		{
			error = $"缺少有效的布尔参数 '{key}'";
			return false;
		}
		value = el.GetBoolean();
		return true;
	}

	private static bool TryReadRequiredString(JsonElement args, string key, out string value, out string? error)
	{
		value = string.Empty;
		error = null;
		if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var el) || el.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(el.GetString()))
		{
			error = $"缺少有效的字符串参数 '{key}'";
			return false;
		}
		value = el.GetString()!.Trim();
		return true;
	}

	private async Task<AiApiCallResult> ExecuteAiApiToolAsync(string tool, JsonElement args)
	{
		try
		{
			switch (tool)
			{
				case "get_status":
				{
					// MT2106-012: 未采样/未知传感器返回 null 并附带采样时间戳与有效标志，不再用 0/false 伪装真实读数
					var s = _systemSnapshotLatest;
					bool hasSample = s != null && s.SampleCapturedUnixMs > 0;
					var sSafe = s ?? new SystemControlState();
					bool hwReady = hasSample && sSafe.HardwareService != null && (sSafe.HardwareService.ServiceRunning || sSafe.HardwareService.FanRpm > 0);
					int? rawFps = hasSample ? ((sSafe.ScreenOutputFps > 0) ? sSafe.ScreenOutputFps : (sSafe.CurrentFps > 0 ? sSafe.CurrentFps : (int?)null)) : null;
					string powerSource = (hasSample && sSafe.BatteryAcLineKnown) ? (sSafe.IsAcOnline ? "ac" : "dc") : "unknown";
					return new AiApiCallResult(true, new
					{
						appVersion = CurrentAppVersion,
						device = DetectCurrentDeviceProfile(sSafe).DisplayModel,
						runningGame = _activeRuntimeGame?.Title,
						sampleValid = hasSample,
						sampleCapturedUnixMs = hasSample ? sSafe.SampleCapturedUnixMs : (long?)null,
						cpuUsagePct = hasSample ? sSafe.CpuUsagePercent : (int?)null,
						cpuTempC = (hasSample && sSafe.CpuTempC > 0) ? sSafe.CpuTempC : (int?)null,
						gpuUsagePct = (hasSample && sSafe.GpuUsageValid) ? sSafe.GpuUsagePercent : (int?)null,
						fanControlLease = sSafe.HardwareService?.FanControlLease ?? string.Empty,
						gpuTempC = (hasSample && sSafe.GpuTempValid) ? sSafe.GpuTempC : (int?)null,
						apuPowerW = (hasSample && sSafe.ApuPowerValid) ? sSafe.ApuPowerWatts : (int?)null,
						targetTdpW = _configState.CurrentTdpWatts,
						systemDrawW = (hasSample && sSafe.SystemDrawWatts > 0) ? sSafe.SystemDrawWatts : (double?)null,
						usedRamGb = (hasSample && sSafe.TotalRamGb > 0) ? sSafe.UsedRamGb : (double?)null,
						totalRamGb = (hasSample && sSafe.TotalRamGb > 0) ? sSafe.TotalRamGb : (double?)null,
						fanRpm = hwReady ? (int?)sSafe.HardwareService!.FanRpm : null,
						fps = rawFps,
						refreshHz = (hasSample && sSafe.RefreshRateHz > 0) ? sSafe.RefreshRateHz : (int?)null,
						batteryPct = (hasSample && sSafe.BatteryPercentKnown) ? sSafe.BatteryPercent : (int?)null,
						hasBattery = (hasSample && sSafe.BatteryPresenceKnown) ? sSafe.HasBattery : (bool?)null,
						isAcOnline = (hasSample && sSafe.BatteryAcLineKnown) ? sSafe.IsAcOnline : (bool?)null,
						powerSource,
						asusControl = BuildAsusControlPayload(),
						displayOrientation = BuildDisplayOrientationPayload()
					});
				}
				case "list_processes":
				{
					int top = (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("top", out var tEl) && tEl.ValueKind == JsonValueKind.Number) ? Math.Clamp(tEl.GetInt32(), 1, 100) : 30;
					string sort = (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("sort", out var sEl)) ? (sEl.GetString() ?? "cpu") : "cpu";
					var tm = GetOrCreateAiTaskMgrEngine();
					var snap = tm.CaptureSnapshot(includeProcessList: true);
					var ordered = string.Equals(sort, "mem", StringComparison.OrdinalIgnoreCase)
						? snap.Processes.OrderByDescending(p => p.WorkingSetMb)
						: snap.Processes.OrderByDescending(p => p.CpuPercent);
					return new AiApiCallResult(true, ordered.Take(top).Select(p => new
					{
						pid = p.Pid,
						name = p.Name,
						cpuPct = p.CpuPercent,
						memMb = p.WorkingSetMb,
						gpuPct = p.GpuPercent,
						ecoMode = p.EcoMode,
						frozen = p.Frozen
					}).ToArray());
				}
				case "get_recent_spikes":
					return new AiApiCallResult(true, _recentSpikes.BuildJsonDto(TryExportTaskMgrSpikesJson()));
				case "check_file_locks":
				{
					string path = (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("path", out var pEl)) ? (pEl.GetString() ?? "") : "";
					if (string.IsNullOrWhiteSpace(path)) return new AiApiCallResult(false, new { }, "缺少 path 参数", 400);
					var tm = GetOrCreateAiTaskMgrEngine();
					return new AiApiCallResult(true, tm.CheckFileLocks(path));
				}
				case "set_tdp":
				{
					if (!TryReadRequiredInt(args, "watts", 3, 120, out int watts, out string? err))
						return new AiApiCallResult(false, new { }, err, 400);
					object res = await SetTdpAsync(JsonSerializer.SerializeToElement(new { watts })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "set_fan_mode":
				{
					if (!TryReadRequiredString(args, "mode", out string rawMode, out string? mErr))
						return new AiApiCallResult(false, new { }, mErr, 400);
					string normMode = rawMode.ToLowerInvariant();
					if (normMode is not ("auto" or "curve" or "max" or "turbo" or "manual"))
						return new AiApiCallResult(false, new { }, $"不支持的风扇模式 '{rawMode}'（允许 auto/curve/max/turbo/manual）", 400);
					int? pct = null;
					if (args.TryGetProperty("percent", out var pcEl))
					{
						if (pcEl.ValueKind != JsonValueKind.Number || !pcEl.TryGetInt32(out int pVal) || pVal < 0 || pVal > 100)
							return new AiApiCallResult(false, new { }, "percent 必须为 0–100 的整数", 400);
						pct = pVal;
					}
					string? lease = (args.TryGetProperty("fanLease", out var flEl) && flEl.ValueKind == JsonValueKind.String) ? flEl.GetString() : null;
					var dict = new Dictionary<string, object> { ["mode"] = normMode == "max" ? "turbo" : normMode };
					if (pct.HasValue) dict["manualPercent"] = pct.Value;
					if (!string.IsNullOrWhiteSpace(lease)) dict["fanLease"] = lease!;
					object fanRes = SetFanMode(JsonSerializer.SerializeToElement(dict));
					return WrapAiBusinessResult(fanRes);
				}
				case "set_refresh_rate":
				{
					if (!TryReadRequiredInt(args, "hz", 24, 540, out int hz, out string? hzErr))
						return new AiApiCallResult(false, new { }, hzErr, 400);
					var state = _systemController.SetRefreshRate(hz);
					_systemSnapshotLatest = state;
					BroadcastStateSnapshot();
					bool matched = state.RefreshRateHz == hz;
					return new AiApiCallResult(matched, new { ok = matched, requestedHz = hz, refreshHz = state.RefreshRateHz }, matched ? null : $"刷新率未切换到 {hz}Hz（当前 {state.RefreshRateHz}Hz）", matched ? 200 : 409);
				}
				case "set_overlay":
				{
					if (args.ValueKind == JsonValueKind.Object && (args.TryGetProperty("renderer", out _) || args.TryGetProperty("autoPrepareRtss", out _) || args.TryGetProperty("installRtss", out _)))
					{
						return new AiApiCallResult(false, new { }, "set_overlay 接口不允许切换渲染器或触发安装 RTSS，请在界面或组件管理中操作", 403);
					}
					var safeOverlay = new Dictionary<string, object>();
					if (args.ValueKind == JsonValueKind.Object)
					{
						if (args.TryGetProperty("level", out var lvEl))
						{
							if (lvEl.ValueKind != JsonValueKind.Number || !lvEl.TryGetInt32(out int lv) || lv < 0 || lv > 5)
								return new AiApiCallResult(false, new { }, "level 参数必须为 0 到 5 的整数", 400);
							safeOverlay["level"] = lv;
						}
						if (args.TryGetProperty("position", out var posEl) && posEl.ValueKind == JsonValueKind.String) safeOverlay["position"] = posEl.GetString() ?? "";
						if (args.TryGetProperty("opacity", out var opEl) && opEl.ValueKind == JsonValueKind.Number) safeOverlay["opacity"] = opEl.GetDouble();
						if (args.TryGetProperty("bgOpacity", out var bopEl) && bopEl.ValueKind == JsonValueKind.Number) safeOverlay["bgOpacity"] = bopEl.GetDouble();
						if (args.TryGetProperty("bgColor", out var bcEl) && bcEl.ValueKind == JsonValueKind.String) safeOverlay["bgColor"] = bcEl.GetString() ?? "";
						if (args.TryGetProperty("textColor", out var tcEl) && tcEl.ValueKind == JsonValueKind.String) safeOverlay["textColor"] = tcEl.GetString() ?? "";
						if (args.TryGetProperty("textScale", out var tsEl) && tsEl.ValueKind == JsonValueKind.Number) safeOverlay["textScale"] = tsEl.GetDouble();
						if (args.TryGetProperty("separator", out var sepEl) && sepEl.ValueKind == JsonValueKind.String) safeOverlay["separator"] = sepEl.GetString() ?? "";
						if (args.TryGetProperty("fontFamily", out var ffEl) && ffEl.ValueKind == JsonValueKind.String) safeOverlay["fontFamily"] = ffEl.GetString() ?? "";
						if (args.TryGetProperty("colorMode", out var cmEl) && cmEl.ValueKind == JsonValueKind.String) safeOverlay["colorMode"] = cmEl.GetString() ?? "";
						if (args.TryGetProperty("textShadow", out var shEl) && (shEl.ValueKind == JsonValueKind.True || shEl.ValueKind == JsonValueKind.False)) safeOverlay["textShadow"] = shEl.GetBoolean();
						if (args.TryGetProperty("items", out var itEl) && itEl.ValueKind == JsonValueKind.String) safeOverlay["items"] = itEl.GetString() ?? "";
					}
					object res = await SetOverlayHudAsync(JsonSerializer.SerializeToElement(safeOverlay), allowRtssInstall: false).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "clean_memory":
				{
					object res = await _memoryCleanTask.RequestAsync().ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "set_asus_gpu_power":
				{
					object res = await SetAsusGpuPowerAsync(args).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "set_process_eco_mode":
				{
					int pid = args.GetProperty("pid").GetInt32();
					bool en = args.GetProperty("enable").GetBoolean();
					var r = GetOrCreateAiTaskMgrEngine().SetEcoMode(pid, en);
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "set_process_priority":
				{
					int pid = args.GetProperty("pid").GetInt32();
					string level = args.GetProperty("level").GetString() ?? "normal";
					var r = GetOrCreateAiTaskMgrEngine().SetProcessPriority(pid, level);
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "trim_process_memory":
				{
					int pid = args.GetProperty("pid").GetInt32();
					var r = GetOrCreateAiTaskMgrEngine().TrimProcessMemory(pid);
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "kill_process":
				{
					int pid = args.GetProperty("pid").GetInt32();
					var r = GetOrCreateAiTaskMgrEngine().KillProcessTree(pid);
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "set_process_frozen":
				{
					int pid = args.GetProperty("pid").GetInt32();
					bool freeze = args.GetProperty("freeze").GetBoolean();
					var r = GetOrCreateAiTaskMgrEngine().SetFrozen(pid, freeze);
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "set_asus_gpu_mode":
				{
					if (!TryReadRequiredString(args, "mode", out string gm, out string? gmErr))
						return new AiApiCallResult(false, new { }, gmErr, 400);
					object res = await SetAsusGpuModeAsync(JsonSerializer.SerializeToElement(new { mode = gm })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "list_startup_items":
					return new AiApiCallResult(true, GetOrCreateAiTaskMgrEngine().Startup.GetAllStartupItems());
				case "list_process_rules":
					return new AiApiCallResult(true, GetOrCreateAiTaskMgrEngine().GetRules());
				case "list_color_profiles":
					return new AiApiCallResult(true, DisplayColorProfileService.ListProfiles());
				case "get_battery_health":
					return new AiApiCallResult(true, await Task.Run(() => BuildBatteryHealthDetails(args)).ConfigureAwait(false));
				case "get_egpu_status":
					return new AiApiCallResult(true, new { egpu = BuildEgpuPayload(), sensors = BuildEgpuSensorsPayload() });
				case "list_windows_optimize_states":
					return new AiApiCallResult(true, new { states = await Task.Run(() => _windowsTuning.GetAllStates()).ConfigureAwait(false), presets = await Task.Run(() => _windowsTuning.ListPresets()).ConfigureAwait(false) });
				case "check_app_update":
					// MT2106-011: 透传 CheckAppUpdateAsync 内部 ok:false，不再外层误包 ok=true
					return WrapAiBusinessResult(await CheckAppUpdateAsync(args).ConfigureAwait(false), 503);
				case "toggle_task_manager":
				{
					bool toggleIfOpen = !(args.ValueKind == JsonValueKind.Object && args.TryGetProperty("toggleIfOpen", out var tf) && tf.ValueKind == JsonValueKind.False);
					object res = await OpenOrFocusTaskManagerAsync(toggleIfForeground: false, toggleIfOpen: toggleIfOpen).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "toggle_dual_ime":
				{
					if (!TryReadRequiredString(args, "mode", out string imeMode, out string? imeErr))
						return new AiApiCallResult(false, new { }, imeErr, 400);
					object res = await ToggleDualImeAsync(JsonSerializer.SerializeToElement(new { mode = imeMode })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "trim_all_background_memory":
				{
					var r = GetOrCreateAiTaskMgrEngine().TrimAllBackgroundMemory();
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "set_brightness":
				{
					if (!TryReadRequiredInt(args, "percent", 0, 100, out int pct, out string? bErr))
						return new AiApiCallResult(false, new { }, bErr, 400);
					object res = await SetBrightnessFastAsync(JsonSerializer.SerializeToElement(new { percent = pct })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "set_volume":
				{
					if (!TryReadRequiredInt(args, "percent", 0, 100, out int pct, out string? vErr))
						return new AiApiCallResult(false, new { }, vErr, 400);
					object res = await SetVolumeFastAsync(JsonSerializer.SerializeToElement(new { percent = pct })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "set_hdr":
				{
					if (!TryReadRequiredBool(args, "enable", out bool enable, out string? hdrErr))
						return new AiApiCallResult(false, new { }, hdrErr, 400);
					object res = await SetHdrStateAsync(JsonSerializer.SerializeToElement(new { on = enable })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "set_color_profile":
				{
					if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("fileName", out var fEl) || fEl.ValueKind != JsonValueKind.String)
						return new AiApiCallResult(false, new { }, "缺少有效的 fileName 参数（空字符串表示恢复默认）", 400);
					if (!TryReadRequiredString(args, "targetId", out string targetId, out string? tidErr))
						return new AiApiCallResult(false, new { }, tidErr + "（请先调用 list_color_profiles 获取当前主屏 targetId）", 400);
					string fn = fEl.GetString() ?? "";
					bool ok = DisplayColorProfileService.ApplyProfile(fn, out string msg, targetId);
					return new AiApiCallResult(ok, new { ok, fileName = fn, targetId, message = msg, list = DisplayColorProfileService.ListProfiles() }, ok ? null : msg, ok ? 200 : 409);
				}
				case "set_rtss_fps_limit":
				{
					if (!TryReadRequiredInt(args, "fps", 0, 1000, out int fps, out string? fpsErr))
						return new AiApiCallResult(false, new { }, fpsErr, 400);
					object res = await SetRtssFpsLimitAsync(JsonSerializer.SerializeToElement(new { limit = fps, allowInstall = false })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "set_cpu_boost":
				{
					if (!TryReadRequiredString(args, "mode", out string mode, out string? cbErr))
						return new AiApiCallResult(false, new { }, cbErr, 400);
					return WrapAiBusinessResult(SetCpuBoostAndResync(JsonSerializer.SerializeToElement(new { mode })));
				}
				case "set_cpu_max_freq":
				{
					var freqPayload = new Dictionary<string, object>();
					bool hasMhz = false;
					bool? autoArg = null;
					if (args.ValueKind == JsonValueKind.Object)
					{
						if (args.TryGetProperty("enabled", out var enEl))
						{
							if (enEl.ValueKind != JsonValueKind.True && enEl.ValueKind != JsonValueKind.False)
								return new AiApiCallResult(false, new { }, "enabled 参数必须是布尔值", 400);
							freqPayload["enabled"] = enEl.GetBoolean();
						}
						if (args.TryGetProperty("mhz", out var mEl))
						{
							if (mEl.ValueKind != JsonValueKind.Number || !mEl.TryGetInt32(out int mhz) || mhz < 800 || mhz > 5500)
								return new AiApiCallResult(false, new { }, "mhz 参数必须在 800 到 5500 之间", 400);
							hasMhz = true;
							freqPayload["acMhz"] = mhz;
							freqPayload["dcMhz"] = mhz;
							if (!freqPayload.ContainsKey("enabled")) freqPayload["enabled"] = true;
						}
						if (args.TryGetProperty("auto", out var aEl))
						{
							if (aEl.ValueKind != JsonValueKind.True && aEl.ValueKind != JsonValueKind.False)
								return new AiApiCallResult(false, new { }, "auto 参数必须是布尔值", 400);
							bool auto = aEl.GetBoolean();
							autoArg = auto;
							freqPayload["autoAc"] = auto;
							freqPayload["autoDc"] = auto;
							if (!freqPayload.ContainsKey("enabled")) freqPayload["enabled"] = true;
						}
					}
					if (hasMhz && autoArg == true)
						return new AiApiCallResult(false, new { }, "mhz 与 auto=true 互斥，请仅指定其一", 400);
					if (hasMhz && autoArg == null)
					{
						freqPayload["autoAc"] = false;
						freqPayload["autoDc"] = false;
					}
					if (freqPayload.Count == 0)
						return new AiApiCallResult(false, new { }, "请至少传入 enabled、mhz 或 auto 参数之一", 400);
					return WrapAiBusinessResult(SetCpuFrequencyOptimization(JsonSerializer.SerializeToElement(freqPayload)));
				}
				case "set_cpu_epp":
				{
					if (!TryReadRequiredInt(args, "value", 0, 100, out int val, out string? eppErr))
						return new AiApiCallResult(false, new { }, eppErr, 400);
					return WrapAiBusinessResult(SetCpuEpp(JsonSerializer.SerializeToElement(new { value = val })));
				}
				case "set_charge_limit":
				{
					bool enabled = (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("enabled", out var enEl)) ? (enEl.ValueKind == JsonValueKind.True) : _configState.BatteryChargeLimitEnabled;
					int pct = (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("percent", out var pEl) && pEl.ValueKind == JsonValueKind.Number) ? Math.Clamp(pEl.GetInt32(), 40, 100) : _configState.BatteryChargeLimitPercent;
					object res = await SetBatteryChargeLimitAsync(JsonSerializer.SerializeToElement(new { enabled, percent = pct })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "set_amd_rsr":
					return WrapAiBusinessResult(ToggleAmdRsr());
				case "set_steady_eco":
				{
					if (!TryReadRequiredString(args, "mode", out string mode, out string? ecoErr))
						return new AiApiCallResult(false, new { }, ecoErr, 400);
					object res = await SetSteadyEcoAsync(JsonSerializer.SerializeToElement(new { mode })).ConfigureAwait(false);
					return WrapAiBusinessResult(res);
				}
				case "toggle_qam":
					await _uiThread.InvokeAsync(delegate { this.RequestToggleQam?.Invoke(); });
					return new AiApiCallResult(true, new { ok = true });
				case "show_console":
				{
					await _uiThread.InvokeAsync(delegate { this.RequestShowConsole?.Invoke(); });
					if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("tab", out var tEl) && tEl.ValueKind == JsonValueKind.String)
					{
						string sub = (args.TryGetProperty("subtab", out var stEl) && stEl.ValueKind == JsonValueKind.String) ? (stEl.GetString() ?? "") : "";
						BroadcastEvent("navigateConsoleTab", new { tab = tEl.GetString(), subtab = sub });
					}
					return new AiApiCallResult(true, new { ok = true });
				}
				case "toggle_global_wheel":
				{
					// MT2106-013: 先校验模块与全局轮盘开关，未开启或已停用时明确返回失败原因
					if (IsModuleDisabled("gamepad"))
					{
						return new AiApiCallResult(false, new { ok = false, message = "按键与手柄模块已停用，无法呼出全局轮盘" }, "按键与手柄模块已停用，无法呼出全局轮盘", 409);
					}
					if (!_configState.GlobalWheelEnabled)
					{
						return new AiApiCallResult(false, new { ok = false, message = "全局轮盘未开启，请先在「按键与手柄 → 快捷轮盘」打开开关" }, "全局轮盘未开启", 409);
					}
					bool toggled = await _uiThread.InvokeAsync(() => ToggleInteractiveGlobalWheel());
					return new AiApiCallResult(true, new { ok = true, visible = toggled });
				}
				case "toggle_freeze_game":
					return WrapAiBusinessResult(await ToggleFreezeActiveGameAsync().ConfigureAwait(false));
				case "export_diagnostic_bundle":
					return WrapAiBusinessResult(await Task.Run(() => ExportDiagnosticBundle(args)).ConfigureAwait(false));
				case "set_disabled_modules":
					return WrapAiBusinessResult(await SetDisabledModulesAsync(args).ConfigureAwait(false));
				case "set_startup_item":
				{
					string id = args.GetProperty("id").GetString() ?? "";
					bool en = args.GetProperty("enable").GetBoolean();
					var r = GetOrCreateAiTaskMgrEngine().Startup.SetEnabled(id, en);
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "restart_process":
				{
					int pid = args.GetProperty("pid").GetInt32();
					var r = GetOrCreateAiTaskMgrEngine().RestartProcess(pid);
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "set_process_affinity":
				{
					int pid = args.GetProperty("pid").GetInt32();
					ulong mask = args.GetProperty("mask").GetUInt64();
					var r = GetOrCreateAiTaskMgrEngine().SetProcessCustomAffinity(pid, mask);
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "apply_process_rule":
				{
					string exeName = args.GetProperty("exeName").GetString() ?? "";
					string rule = args.GetProperty("rule").GetString() ?? "自动";
					int? pid = (args.TryGetProperty("pid", out var pEl) && pEl.ValueKind == JsonValueKind.Number) ? pEl.GetInt32() : null;
					var r = GetOrCreateAiTaskMgrEngine().ApplyRule(exeName, rule, pid);
					if (r.Ok)
					{
						_taskMgrForm?.PushRulesUpdated();
					}
					return new AiApiCallResult(r.Ok, r, r.Ok ? null : r.Message, r.Ok ? 200 : 400);
				}
				case "set_replace_system_taskmgr":
				{
					bool enable = args.GetProperty("enable").GetBoolean();
					var res = await ChangeTaskManagerOwnershipAsync(enable).ConfigureAwait(false);
					_taskMgrForm?.PushSettingsUpdate();
					BroadcastStateSnapshot();
					return new AiApiCallResult(res.Ok, new { ok = res.Ok, enabled = MaxTool.TaskMgr.Core.Services.TaskMgrEngine.IsReplaceSystemTaskMgrEnabled(), message = res.Message }, res.Ok ? null : res.Message, res.Ok ? 200 : 400);
				}
				case "manage_component":
				{
					string act = (args.GetProperty("action").GetString() ?? "").Trim().ToLowerInvariant();
					if (act == "install_vigem") return WrapAiBusinessResult(await InstallViGEmBusAsync().ConfigureAwait(false));
					if (act == "install_hidhide") return WrapAiBusinessResult(await InstallHidHideAsync().ConfigureAwait(false));
					if (act == "install_steamdeck")
					{
						var (ok, msg) = await _virtualControllerService.SteamDeckManager.InstallAsync().ConfigureAwait(false);
						if (ok) _virtualControllerService.ApplySettings(_configState);
						BroadcastStateSnapshot();
						return new AiApiCallResult(ok, new { ok, message = msg }, ok ? null : msg, ok ? 200 : 400);
					}
					if (act == "uninstall_steamdeck")
					{
						var (ok, msg, rebootReq) = await _virtualControllerService.SteamDeckManager.UninstallAsync(_virtualControllerService.StopSteamDeckBridgeForUninstall).ConfigureAwait(false);
						BroadcastStateSnapshot();
						return new AiApiCallResult(ok, new { ok, message = msg, rebootRequired = rebootReq }, ok ? null : msg, ok ? 200 : 400);
					}
					if (act == "install_slot")
					{
						string slot = (args.TryGetProperty("slot", out var sEl) && sEl.ValueKind == JsonValueKind.String) ? (sEl.GetString() ?? "") : "";
						if (string.IsNullOrWhiteSpace(slot)) return new AiApiCallResult(false, new { }, "缺少 slot 参数", 400);
						var info = await InstallComponentAsync(JsonSerializer.SerializeToElement(new { slot })).ConfigureAwait(false);
						return WrapAiBusinessResult(info);
					}
					return new AiApiCallResult(false, new { }, "未知的组件操作 action：" + act, 400);
				}
				case "apply_windows_optimize":
				{
					static string ReadJsonStr(object? obj, string prop)
					{
						if (obj == null) return "";
						var je = JsonSerializer.SerializeToElement(obj);
						if (je.ValueKind == JsonValueKind.Object && je.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String) return el.GetString() ?? "";
						return "";
					}
					static bool ReadJsonOk(object? obj)
					{
						if (obj == null) return false;
						var je = JsonSerializer.SerializeToElement(obj);
						return je.ValueKind == JsonValueKind.Object && je.TryGetProperty("ok", out var el) && el.ValueKind == JsonValueKind.True;
					}
					if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("presetId", out var prEl) && prEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(prEl.GetString()))
					{
						string pidStr = prEl.GetString()!;
						object prev = await Task.Run(() => _windowsTuning.PreviewPreset(pidStr)).ConfigureAwait(false);
						string tok = ReadJsonStr(prev, "token");
						if (string.IsNullOrWhiteSpace(tok)) return new AiApiCallResult(false, prev, string.IsNullOrWhiteSpace(ReadJsonStr(prev, "message")) ? "预览预设未生成令牌" : ReadJsonStr(prev, "message"), 400);
						object applied = await Task.Run(() => _windowsTuning.ApplyPreset(pidStr, tok, null)).ConfigureAwait(false);
						bool ok = ReadJsonOk(applied);
						return new AiApiCallResult(ok, applied, ok ? null : ReadJsonStr(applied, "message"), ok ? 200 : 400);
					}
					if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(idEl.GetString()))
					{
						string itemId = idEl.GetString()!;
						bool revert = args.TryGetProperty("revert", out var rvEl) && rvEl.ValueKind == JsonValueKind.True;
						int idx = (args.TryGetProperty("index", out var ixEl) && ixEl.ValueKind == JsonValueKind.Number) ? ixEl.GetInt32() : 0;
						object prev = await Task.Run(() => _windowsTuning.PreviewItem(itemId, idx, revert, "", false, "")).ConfigureAwait(false);
						string tok = ReadJsonStr(prev, "token");
						if (string.IsNullOrWhiteSpace(tok)) return new AiApiCallResult(false, prev, string.IsNullOrWhiteSpace(ReadJsonStr(prev, "message")) ? "预览优化项未生成令牌" : ReadJsonStr(prev, "message"), 400);
						object res = revert
							? await Task.Run(() => _windowsTuning.RevertItem(itemId, tok)).ConfigureAwait(false)
							: await Task.Run(() => _windowsTuning.ApplyState(itemId, idx, tok, false)).ConfigureAwait(false);
						bool ok = ReadJsonOk(res);
						return new AiApiCallResult(ok, res, ok ? null : ReadJsonStr(res, "message"), ok ? 200 : 400);
					}
					return new AiApiCallResult(false, new { }, "请传入 presetId 或 id 参数", 400);
				}
				case "download_apply_app_update":
				{
					bool confirm = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("confirm", out var cEl) && cEl.ValueKind == JsonValueKind.True;
					if (!confirm) return new AiApiCallResult(false, new { }, "请传入 confirm=true 确认执行软件更新", 400);
					return WrapAiBusinessResult(await DownloadAndApplyAppUpdateAsync(args).ConfigureAwait(false));
				}
				case "regenerate_ai_token":
				{
					bool confirm = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("confirm", out var cEl) && cEl.ValueKind == JsonValueKind.True;
					if (!confirm) return new AiApiCallResult(false, new { }, "请传入 confirm=true 确认重置 AI 密钥", 400);
					return WrapAiBusinessResult(SaveAiApiSettings(JsonSerializer.SerializeToElement(new { regenerateToken = true })));
				}
				case "reset_app_settings":
				{
					bool confirm = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("confirm", out var cEl) && cEl.ValueKind == JsonValueKind.True;
					if (!confirm) return new AiApiCallResult(false, new { }, "请传入 confirm=true 确认重置设置", 400);
					lock (_saveGate)
					{
						_configState.DisabledModules = new List<string>();
						_configState.UiFontScalePercent = 100;
						_configState.UiCardOpacityPercent = 72;
						_configState.NoticeScalePercent = 100;
						_configState.QamNavPosition = "top";
						_configState.QamWidthDip = 380;
						_configState.UiZoomPercent = 100;
						PersistSettingsNow();
					}
					try { QamLayoutChanged?.Invoke(); } catch { }
					try { this.NoticeAppearanceChanged?.Invoke(); } catch { }
					SyncTaskMgrHostAppearance();
					SyncDualImeAppearance();
					BroadcastEvent("qamLayout", new
					{
						qamNavPosition = _configState.QamNavPosition,
						qamWidthDip = _configState.QamWidthDip
					});
					BroadcastStateSnapshot();
					return new AiApiCallResult(true, new { ok = true, message = "已重置界面与可选模块设置为默认值" });
				}
				case "reboot_pc":
				{
					bool confirm = args.ValueKind == JsonValueKind.Object && args.TryGetProperty("confirm", out var cEl) && cEl.ValueKind == JsonValueKind.True;
					if (!confirm) return new AiApiCallResult(false, new { }, "请传入 confirm=true 确认重启电脑", 400);
					bool ok = AsusHardwareControlService.RequestSystemReboot(out string err);
					return new AiApiCallResult(ok, new { ok, message = ok ? "已发起系统重启指令" : ("重启失败：" + err) }, ok ? null : err, ok ? 200 : 500);
				}
				default:
					return new AiApiCallResult(false, new { }, "未实现的工具: " + tool, 404);
			}
		}
		catch (Exception ex)
		{
			return new AiApiCallResult(false, new { }, ex.Message, 400);
		}
	}

	private AsusHardwareStatus BuildAsusControlPayload()
	{
		bool isOnAc = !(WindowsSleepPolicyService.IsOnBattery() ?? false);
		bool nvmlSup = false;
		int nvmlMin = 0;
		int nvmlMax = 0;
		int nvmlCur = 0;
		bool clockCapSup = false;
		int clockCapMax = 0;
		if (_asusControl.IsAsusDeviceOrProbed() && !_nvidiaGpu.IsGpuTopologyCoolingDown)
		{
			nvmlSup = _nvidiaGpu.TryReadPowerLimitConstraints(out nvmlMin, out nvmlMax, out nvmlCur);
			clockCapSup = _nvidiaGpu.TryReadGpuClockCapInfo(out clockCapMax);
		}
		return _asusControl.GetStatus(
			_configState.AsusGpuMode,
			isOnAc,
			_configState.AsusHotkeysEnabled,
			_configState.AsusM123RestoreEnabled,
			_configState.AsusM4Action,
			_configState.AsusHotkeysForceTakeover,
			_configState.AsusGpuDynamicBoostWatts,
			_configState.AsusGpuTempTargetC,
			nvmlPowerLimitSupported: false,
			nvmlPowerLimitMinW: nvmlMin,
			nvmlPowerLimitMaxW: nvmlMax,
			nvmlPowerLimitWatts: nvmlCur,
			configuredTgpOffsetW: _configState.AsusGpuTgpOffsetWatts,
			configuredThermalProfile: _configState.AsusThermalProfile,
			gpuClockCapSupported: clockCapSup,
			gpuClockCapMaxMhz: clockCapMax,
			configuredGpuClockCapMhz: _configState.AsusGpuClockCapMhz,
			autoStopNvidiaSvc: _configState.AsusAutoStopNvidiaSvc,
			stopGpuAppsOnEco: _configState.AsusStopGpuAppsOnEco,
			disableGpuOnUsbC: _configState.AsusDisableGpuOnUsbC,
			configuredBootSound: _configState.AsusBootSoundEnabled,
			configuredGpuCoreOffsetMhz: _configState.AsusGpuCoreOffsetMhz,
			configuredGpuMemOffsetMhz: _configState.AsusGpuMemOffsetMhz,
			fnF4Action: _configState.AsusFnF4Action,
			fnF12Action: _configState.AsusFnF12Action, listenerState: _asusHotkeys.ListenerState);
	}

	private object BuildDisplayOrientationPayload()
	{
		DisplayOrientationInfo info = _systemController.GetPrimaryDisplayOrientationInfo();
		return new
		{
			isNativePortrait = info.IsNativePortrait,
			isPortraitNow = info.IsPortraitNow,
			currentRotation = info.CurrentRotation,
			width = info.Width,
			height = info.Height,
			forceLandscapeOnStartup = _configState.ForceLandscapeOnStartup,
			preferredLandscapeRotation = _configState.PreferredLandscapeRotation,
			rememberedLandscapeDmdo = _configState.RememberedLandscapeDmdo
		};
	}

	private void HandleAsusBrightnessDelta(int delta)
	{
		try
		{
			int cur = _systemSnapshotLatest?.BrightnessPercent ?? 70;
			int next = Math.Clamp(cur + delta, 5, 100);
			_systemController.SetBrightnessFast(next);
			RaiseNotice($"屏幕亮度 · {next}%");
		}
		catch
		{
		}
	}

	private Task<object> SetAsusGpuPowerAsync(JsonElement payload)
	{
		return Task.Run<object>(delegate
		{
			bool reset = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("reset", out JsonElement rEl) && rEl.ValueKind == JsonValueKind.True;
			int? tgpOffW = null;
			int? boostW = null;
			int? tempC = null;
			int? clockCapMhz = null;
			int? coreOffMhz = null;
			int? memOffMhz = null;
			string? thermalProfile = null;
			if (!reset && payload.ValueKind == JsonValueKind.Object)
			{
				if (payload.TryGetProperty("tgpOffsetWatts", out JsonElement toEl) && toEl.ValueKind == JsonValueKind.Number)
				{
					tgpOffW = toEl.GetInt32();
				}
				if (payload.TryGetProperty("gpuTgpWatts", out JsonElement tgEl) && tgEl.ValueKind == JsonValueKind.Number)
				{
					int baseTgp = BuildAsusControlPayload().GpuBaseTgpWatts;
					tgpOffW = baseTgp > 0 ? Math.Clamp(tgEl.GetInt32() - baseTgp, 0, AsusHardwareControlService.GpuTgpOffsetMaxWatts) : Math.Clamp(tgEl.GetInt32(), 0, AsusHardwareControlService.GpuTgpOffsetMaxWatts);
				}
				if (payload.TryGetProperty("dynamicBoostWatts", out JsonElement bEl) && bEl.ValueKind == JsonValueKind.Number)
				{
					boostW = bEl.GetInt32();
				}
				if (payload.TryGetProperty("tempTargetC", out JsonElement tEl) && tEl.ValueKind == JsonValueKind.Number)
				{
					tempC = tEl.GetInt32();
				}
				if (payload.TryGetProperty("gpuClockCapMhz", out JsonElement cEl) && cEl.ValueKind == JsonValueKind.Number)
				{
					clockCapMhz = cEl.GetInt32();
				}
				if (payload.TryGetProperty("gpuCoreOffsetMhz", out JsonElement coEl) && coEl.ValueKind == JsonValueKind.Number)
				{
					coreOffMhz = Math.Clamp(coEl.GetInt32(), -200, 300);
				}
				if (payload.TryGetProperty("gpuMemOffsetMhz", out JsonElement moEl) && moEl.ValueKind == JsonValueKind.Number)
				{
					memOffMhz = Math.Clamp(moEl.GetInt32(), -500, 500);
				}
				if (payload.TryGetProperty("thermalProfile", out JsonElement pEl) && pEl.ValueKind == JsonValueKind.String)
				{
					thermalProfile = pEl.GetString();
				}
			}

			bool ok = false;
			List<string> msgs = new List<string>();

			bool ReleaseFanToAutoWithLease(string reason)
			{
				try
				{
					SystemControlState fanStBefore = _systemController.GetState(includeHardwareRefresh: true);
					string lease = fanStBefore.HardwareService.FanControlLease ?? string.Empty;
					string autoJson = string.IsNullOrEmpty(lease)
						? "{\"mode\":\"auto\"}"
						: JsonSerializer.Serialize(new { mode = "auto", fanLease = lease });
					using JsonDocument autoDoc = JsonDocument.Parse(autoJson);
					SetFanMode(autoDoc.RootElement);
					bool released = string.Equals(_configState.FanMode, "auto", StringComparison.OrdinalIgnoreCase);
					LogDiag($"[asus-gpu] {reason} 前已释放风扇接管 -> mode={_configState.FanMode} lease={(string.IsNullOrEmpty(lease) ? "(none)" : lease)}");
					return released;
				}
				catch (Exception ex)
				{
					LogDiag("[asus-gpu] 自动释放风扇至系统自动失败: " + ex.Message);
					return false;
				}
			}

			bool incomplete=false;
            if (!string.IsNullOrWhiteSpace(thermalProfile))
			{
				bool autoReleasedFan = false;
				string normProfReq = AsusHardwareControlService.NormalizeThermalProfile(thermalProfile);
				string fanModeBefore = _configState.FanMode ?? string.Empty;
				if (normProfReq != "manual" && (fanModeBefore == "curve" || fanModeBefore == "manual"))
				{
					autoReleasedFan = ReleaseFanToAutoWithLease($"切换华硕「{normProfReq}」档");
				}
				var pr = _asusControl.ApplyThermalProfile(thermalProfile);
				if (!pr.Ok) incomplete=true;
                if (pr.Ok)
				{
					_configState.AsusThermalProfile = pr.Profile;
					if (pr.ReadbackTgpOffsetW >= 0)
					{
						_configState.AsusGpuTgpOffsetWatts = pr.ReadbackTgpOffsetW;
					}
					PersistSettingsNow();
					ok = true;
					string fanModeNow = _configState.FanMode ?? string.Empty;
					string fanHint = autoReleasedFan
						? "（已自动将风扇切回「系统自动」跟随华硕档位）"
						: ((fanModeNow == "curve" || fanModeNow == "manual") ? "（当前风扇由 MaxTool 自定义曲线接管）" : string.Empty);
					msgs.Add(pr.Message + fanHint);
				}
				else
				{
					msgs.Add(pr.Message);
				}
			}

			if (reset || tgpOffW.HasValue || boostW.HasValue || tempC.HasValue)
			{
				if (!reset && tgpOffW.HasValue && tgpOffW.Value == 0)
				{
					string fmNow = _configState.FanMode ?? string.Empty;
					if (fmNow == "curve" || fmNow == "manual")
					{
						if (string.Equals(_configState.AsusThermalProfile, "silent", StringComparison.OrdinalIgnoreCase))
						{
							ReleaseFanToAutoWithLease("安静档下将 TGP 拉回底线");
						}
						else
						{
							LogDiag($"[asus-gpu] 注意：当前风扇处于 {fmNow} 模式，温度变化时可能会重写华硕 EC 风扇曲线");
						}
					}
				}
				AsusGpuPowerApplyResult res = _asusControl.ApplyGpuPower(boostW, tempC, reset, tgpOffW);
				if (!res.Ok) incomplete=true;
                if (reset)
                {
					if(res.Ok) {
                    _configState.AsusGpuTgpOffsetWatts = -1;
					_configState.AsusGpuDynamicBoostWatts = -1;
					_configState.AsusGpuTempTargetC = -1;
					_configState.AsusNvmlPowerLimitWatts = -1;
                    }
					bool resetClocks=_nvidiaGpu.TryApplyAsusGpuTuning(0,0,0,out var resetMsg);
                    msgs.Add(resetMsg);
                    if (!resetClocks) incomplete=true;
                    if (resetClocks)
                    {
                    _configState.AsusGpuClockCapMhz = 0;
					_configState.AsusGpuCoreOffsetMhz = 0;
					_configState.AsusGpuMemOffsetMhz = 0;
                    }
					PersistSettingsNow();

					ok = res.Ok;
				}
				else if (res.Ok)
				{
					if (tgpOffW.HasValue) _configState.AsusGpuTgpOffsetWatts = res.TgpOffsetWatts;
					if (boostW.HasValue) _configState.AsusGpuDynamicBoostWatts = res.DynamicBoostWatts;
					if (tempC.HasValue) _configState.AsusGpuTempTargetC = res.TempTargetC;
					string curProf = BuildAsusControlPayload().ThermalProfile;
					if (!string.IsNullOrWhiteSpace(curProf)) _configState.AsusThermalProfile = curProf;
					PersistSettingsNow();
					ok = true;
				}
				msgs.Add(res.Message);
			}

			if (!reset && (clockCapMhz.HasValue || coreOffMhz.HasValue || memOffMhz.HasValue))
			{
				int targetCap = clockCapMhz.HasValue ? (clockCapMhz.Value > 0 ? clockCapMhz.Value : 0) : _configState.AsusGpuClockCapMhz;
				int targetCore = coreOffMhz ?? _configState.AsusGpuCoreOffsetMhz;
				int targetMem = memOffMhz ?? _configState.AsusGpuMemOffsetMhz;
				bool cOk = _nvidiaGpu.TryApplyAsusGpuTuning(targetCap, targetCore, targetMem, out string cMsg);
				LogDiag($"[asus-gpu] 调频目标 cap={targetCap}MHz core={targetCore}MHz mem={targetMem}MHz ok={cOk} msg={cMsg}");
				if (cOk)
				{
					_configState.AsusGpuClockCapMhz = targetCap;
					_configState.AsusGpuCoreOffsetMhz = targetCore;
					_configState.AsusGpuMemOffsetMhz = targetMem;
					PersistSettingsNow();
					ok = true;
				}
				if(!cOk) incomplete=true;
                msgs.Add(cMsg);
			}

			ok &= !incomplete;
            string message = msgs.Count > 0 ? string.Join("；", msgs) : "未变更设置";
			BroadcastStateSnapshot();
			return new { ok, message, asusControl = BuildAsusControlPayload() };
		});
	}

private object SaveLandscapeGuard(JsonElement payload)
	{
		if (payload.ValueKind == JsonValueKind.Object)
		{
			if (payload.TryGetProperty("enabled", out JsonElement en) && (en.ValueKind == JsonValueKind.True || en.ValueKind == JsonValueKind.False))
			{
				_configState.ForceLandscapeOnStartup = en.GetBoolean();
			}
			if (payload.TryGetProperty("preferredRotation", out JsonElement pr) && pr.ValueKind == JsonValueKind.String)
			{
				string val = (pr.GetString() ?? "auto").Trim().ToLowerInvariant();
				_configState.PreferredLandscapeRotation = (val == "90" || val == "270") ? val : "auto";
			}
		}
		PersistSettingsNow();
		BroadcastStateSnapshot();
		return new { ok = true, displayOrientation = BuildDisplayOrientationPayload() };
	}

	private Task<object> ApplyLandscapeCalibrationAsync(JsonElement payload)
	{
		return Task.Run<object>(delegate
		{
			string pref = _configState.PreferredLandscapeRotation;
			if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("preferredRotation", out JsonElement pr) && pr.ValueKind == JsonValueKind.String)
			{
				string val = (pr.GetString() ?? "auto").Trim().ToLowerInvariant();
				pref = (val == "90" || val == "270") ? val : "auto";
				_configState.PreferredLandscapeRotation = pref;
			}
			uint targetRot = pref switch
			{
				"90" => 1u,
				"270" => 3u,
				_ => (_configState.RememberedLandscapeDmdo == 1u || _configState.RememberedLandscapeDmdo == 3u) ? _configState.RememberedLandscapeDmdo : 3u
			};
			bool ok = _systemController.ApplyLandscapeOrientation(targetRot, out string msg);
			if (ok)
			{
				_configState.RememberedLandscapeDmdo = targetRot;
				PersistSettingsNow();
				LogDiag("[display-landscape] manual calibration: " + msg);
			}
			BroadcastStateSnapshot();
			return new { ok, message = msg, displayOrientation = BuildDisplayOrientationPayload() };
		});
	}

	private void HandleAsusCustomFnAction(string keyLabel, string action)
	{
		string norm = AsusHotkeyHidService.NormalizeCustomFnAction(action);
		LogDiag($"[asus-hid] {keyLabel} 自定义动作 -> {norm}");
		switch (norm)
		{
			case "screenshot":
				AsusHotkeyHidService.SendScreenshotShortcut();
				break;
			case "toggle_qam":
			case "open_taskmgr":
			case "cycle_power":
			case "toggle_main":
				HandleAsusM4Action(norm);
				break;
		}
	}

	private void HandleAsusM4Action(string action)
	{
		switch (AsusHotkeyHidService.NormalizeM4Action(action))
		{
			case "toggle_qam":
				this.RequestToggleQam?.Invoke();
				break;
			case "open_taskmgr":
				_ = OpenOrFocusTaskManagerAsync(toggleIfForeground: true);
				break;
			case "cycle_power":
			{
				int[] tiers = new[] { 15, 25, 40, 60 };
				int cur = _configState.CurrentTdpWatts > 0 ? _configState.CurrentTdpWatts : 25;
				int next = tiers[0];
				for (int i = 0; i < tiers.Length; i++)
				{
					if (tiers[i] > cur) { next = tiers[i]; break; }
				}
				_ = Task.Run(() => SetTdpAsync(JsonSerializer.SerializeToElement(new { watts = next })));
				break;
			}
			case "toggle_main":
				if (this.RequestToggleConsole != null) this.RequestToggleConsole.Invoke();
				else this.RequestShowConsole?.Invoke();
				break;
		}
	}

	private async Task ReconcileAsusNvidiaSvcAsync(string effectiveMode, Func<bool>? stillCurrent=null)
	{
		try
		{
			bool wantStop = string.Equals(effectiveMode, "eco", StringComparison.OrdinalIgnoreCase);
			string action = await NvidiaDriverControl.ReconcileAsync(wantStop, "asus:" + effectiveMode, () => !wantStop, stillCurrent:stillCurrent).ConfigureAwait(false);
			if (!string.IsNullOrWhiteSpace(action))
			{
				LogDiag("[asus-gpu] NVIDIA 服务联动: " + action);
			}
		}
		catch (Exception ex)
		{
			LogDiag("[asus-gpu] NVIDIA 服务联动异常: " + ex.Message);
		}
	}

	private object SaveAsusExtraSettings(JsonElement payload)
	{
		List<string> msgs = new List<string>();
		bool bootChanged = false;
		bool bootVal = _configState.AsusBootSoundEnabled;
		bool usbCChanged = false;
		if (payload.ValueKind == JsonValueKind.Object)
		{
			if (payload.TryGetProperty("autoStopNvidiaSvc", out JsonElement aEl) && (aEl.ValueKind == JsonValueKind.True || aEl.ValueKind == JsonValueKind.False))
				_configState.AsusAutoStopNvidiaSvc = aEl.GetBoolean();
			if (payload.TryGetProperty("stopGpuAppsOnEco", out JsonElement sEl) && (sEl.ValueKind == JsonValueKind.True || sEl.ValueKind == JsonValueKind.False))
				_configState.AsusStopGpuAppsOnEco = sEl.GetBoolean();
			if (payload.TryGetProperty("disableGpuOnUsbC", out JsonElement uEl) && (uEl.ValueKind == JsonValueKind.True || uEl.ValueKind == JsonValueKind.False))
			{
				_configState.AsusDisableGpuOnUsbC = uEl.GetBoolean();
				usbCChanged = true;
			}
			if (payload.TryGetProperty("bootSoundEnabled", out JsonElement bEl) && (bEl.ValueKind == JsonValueKind.True || bEl.ValueKind == JsonValueKind.False))
			{
				bootVal = bEl.GetBoolean();
				bootChanged = true;
			}
		}
		bool ok = true;
		if (bootChanged)
		{
			var bRes = _asusControl.ApplyBootSound(bootVal);
			if (bRes.Ok)
			{
				_configState.AsusBootSoundEnabled = bRes.Enabled;
			}
			else
			{
				ok = false;
			}
			msgs.Add(bRes.Message);
		}
		PersistSettingsNow();
		if (usbCChanged && string.Equals(_configState.AsusGpuMode, "optimized", StringComparison.OrdinalIgnoreCase))
		{
			QueueAsusPowerReconcile();
		}
		BroadcastStateSnapshot();
		return new
		{
			ok,
			message = msgs.Count > 0 ? string.Join("；", msgs) : "已保存华硕高级设置",
			asusControl = BuildAsusControlPayload()
		};
	}

	private Task<object> SetAsusGpuModeAsync(JsonElement payload)
	{
		return Task.Run<object>(async delegate
		{
			if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("undo", out JsonElement undoEl) && undoEl.ValueKind == JsonValueKind.True)
			{
				AsusGpuApplyResult undoRes = _asusControl.UndoPendingReboot();
				BroadcastStateSnapshot();
				return new { ok = undoRes.Ok, needsReboot = undoRes.NeedsReboot, effectiveMode = undoRes.EffectiveMode, pendingRebootMode = undoRes.PendingRebootMode, message = undoRes.Message };
			}
			string mode = (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("mode", out JsonElement mEl)) ? (mEl.GetString() ?? "standard") : "standard";
			string norm = AsusHardwareControlService.NormalizeGpuMode(mode);
			bool? linePower = ReadReliableAc();
			if (norm == "optimized" && !linePower.HasValue)
				return new { ok = false, message = "电源状态未知，暂未切换显卡，请稍后重试。" };
			bool isOnAc = linePower == true;
			bool targetEcoNow = norm == "eco" || (norm == "optimized" && (!isOnAc || (_configState.AsusDisableGpuOnUsbC && _asusControl.IsUsbCChargerNow())));
			string extraMsg = string.Empty;
			// 必须在核验本机确实为具备 Eco 能力的华硕设备且目标会即时切入集显后，才允许仅针对内置独显清理占用进程，严禁误杀外接显卡坞程序
			if (targetEcoNow && _configState.AsusStopGpuAppsOnEco)
			{
				if (_asusControl.CanSwitchToEcoNow(norm, isOnAc, _configState.AsusDisableGpuOnUsbC, out string ecoSkipReason))
				{
					if (_nvidiaGpu.TryStopRunningGpuProcesses(out int stopped, out string stopSummary, internalOnly: true) && stopped > 0)
					{
						LogDiag("[asus-gpu] " + stopSummary);
						extraMsg = "（" + stopSummary + "）";
					}
					else if (!string.IsNullOrEmpty(stopSummary))
					{
						LogDiag("[asus-gpu] 跳过进程清理：" + stopSummary);
					}
				}
				else
				{
					LogDiag("[asus-gpu] 切 Eco 前置核验未通过，不清理进程：" + ecoSkipReason);
				}
			}
			if (norm == "optimized" && ReadReliableAc() != linePower)
				return new { ok = false, message = "电源状态已变化，暂未切换显卡，请稍后重试。" + extraMsg };
			if (norm != "ultimate")
			{
				_nvidiaGpu.NotifyGpuTopologySwitching(targetEcoNow ? 2500 : 3000);
			}
			AsusGpuApplyResult res = _asusControl.ApplyGpuMode(norm, isOnAc, _configState.AsusDisableGpuOnUsbC);
			if (res.Ok)
			{
				if (!targetEcoNow && norm != "ultimate")
				{
					// dgpu_disable=0 通电瞬间给 PCIe 显权重枚举留足冷却期，避免紧随其后的快照读旧句柄崩溃
					_nvidiaGpu.NotifyGpuTopologySwitching(3000);
				}
				_configState.AsusGpuMode = norm;
				PersistSettingsNow();
				if (_configState.AsusAutoStopNvidiaSvc)
				{
					await ReconcileAsusNvidiaSvcAsync(res.EffectiveMode).ConfigureAwait(false);
				}
			}
			BroadcastStateSnapshot();
			return new { ok = res.Ok, needsReboot = res.NeedsReboot, effectiveMode = res.EffectiveMode, pendingRebootMode = res.PendingRebootMode, message = res.Message + extraMsg };
		});
	}

	private object SaveAsusHotkeySettings(JsonElement payload)
	{
		lock (_saveGate)
		{
			var previous = _configState.ForUi();
			if (payload.ValueKind == JsonValueKind.Object)
			{
				if (payload.TryGetProperty("enabled", out JsonElement en) && (en.ValueKind == JsonValueKind.True || en.ValueKind == JsonValueKind.False))
					_configState.AsusHotkeysEnabled = en.GetBoolean();
				if (payload.TryGetProperty("m123Restore", out JsonElement m123) && (m123.ValueKind == JsonValueKind.True || m123.ValueKind == JsonValueKind.False))
					_configState.AsusM123RestoreEnabled = m123.GetBoolean();
				if (payload.TryGetProperty("m4Action", out JsonElement m4) && m4.ValueKind == JsonValueKind.String)
					_configState.AsusM4Action = AsusHotkeyHidService.NormalizeM4Action(m4.GetString());
				if (payload.TryGetProperty("fnF4Action", out JsonElement f4) && f4.ValueKind == JsonValueKind.String)
					_configState.AsusFnF4Action = AsusHotkeyHidService.NormalizeCustomFnAction(f4.GetString());
				if (payload.TryGetProperty("fnF12Action", out JsonElement f12) && f12.ValueKind == JsonValueKind.String)
					_configState.AsusFnF12Action = AsusHotkeyHidService.NormalizeCustomFnAction(f12.GetString());
				if (payload.TryGetProperty("forceTakeover", out JsonElement ft) && (ft.ValueKind == JsonValueKind.True || ft.ValueKind == JsonValueKind.False))
					_configState.AsusHotkeysForceTakeover = ft.GetBoolean();
			}
			try { PersistSettingsNow(); }
			catch
			{
				_configState.AsusHotkeysEnabled = previous.AsusHotkeysEnabled;
				_configState.AsusM123RestoreEnabled = previous.AsusM123RestoreEnabled;
				_configState.AsusHotkeysForceTakeover = previous.AsusHotkeysForceTakeover;
				_configState.AsusM4Action = previous.AsusM4Action;
				_configState.AsusFnF4Action = previous.AsusFnF4Action;
				_configState.AsusFnF12Action = previous.AsusFnF12Action;
				QueueFreshState();
				throw;
			}
			_asusHotkeys.UpdateOptions(_configState.AsusHotkeysEnabled, _configState.AsusM123RestoreEnabled, _configState.AsusM4Action, _configState.AsusHotkeysForceTakeover, _configState.AsusFnF4Action, _configState.AsusFnF12Action);
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			asusControl = BuildAsusControlPayload()
		};
	}

	internal int SetUiZoomPercent(int percent)
	{
		int num = Math.Clamp((percent <= 0) ? 100 : percent, 80, 135);
		lock (_saveGate)
		{
			if (_configState.UiZoomPercent != num)
			{
				_configState.UiZoomPercent = num;
				PersistSettingsNow();
			}
		}
		BroadcastStateSnapshot();
		return num;
	}

	internal void SaveConsoleWindowPlacement(double width, double height, bool maximized)
	{
		double num = ((double.IsFinite(width) && width >= 600.0) ? Math.Round(Math.Clamp(width, 880.0, 7680.0)) : 0.0);
		double num2 = ((double.IsFinite(height) && height >= 400.0) ? Math.Round(Math.Clamp(height, 520.0, 4320.0)) : 0.0);
		lock (_saveGate)
		{
			bool flag = false;
			if (num > 0.0 && Math.Abs(_configState.ConsoleWindowWidth - num) >= 1.0)
			{
				_configState.ConsoleWindowWidth = num;
				flag = true;
			}
			if (num2 > 0.0 && Math.Abs(_configState.ConsoleWindowHeight - num2) >= 1.0)
			{
				_configState.ConsoleWindowHeight = num2;
				flag = true;
			}
			if (_configState.ConsoleWindowMaximized != maximized)
			{
				_configState.ConsoleWindowMaximized = maximized;
				flag = true;
			}
			if (flag)
			{
				PersistSettingsNow();
			}
		}
	}

	private object SetPowerControlEnabled(JsonElement payload)
	{
		JsonElement value;
		bool flag = !payload.TryGetProperty("enabled", out value) || value.ValueKind != JsonValueKind.False;
		_configState.PowerControlEnabled = flag;
		ScheduleSaveSettings();
		if (flag)
		{
			try
			{
				_tdpReconciler.RequestInitialSync();
			}
			catch
			{
			}
			RaiseNotice("功耗控制 · 开");
		}
		else
		{
			RaiseNotice("功耗控制 · 关，保留原瓦数");
		}
		BroadcastSystemState(_systemController.GetState());
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			settings = _configState.ForUi(),
			powerControlEnabled = flag
		};
	}

	private object SetKeyboardLock(JsonElement payload)
	{
		JsonElement value;
		bool flag = payload.TryGetProperty("enabled", out value) && value.ValueKind == JsonValueKind.True;
		if (flag && _touchGesture.IsTouchscreenLocked)
		{
			return new
			{
				ok = false,
				keyboardLocked = InputHubService.KeyboardLockActive,
				message = "先解锁触屏，保留可用的实体键盘恢复键。"
			};
		}
		_inputHubService.SetKeyboardLock(flag);
		RaiseNotice(flag ? "键盘已锁 · Ctrl+Alt+F12 解锁" : "键盘锁已解除");
		BroadcastEvent("keyboardLock", new
		{
			enabled = InputHubService.KeyboardLockActive
		});
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			keyboardLocked = InputHubService.KeyboardLockActive
		};
	}

	private object SetTouchscreenLock(JsonElement payload)
	{
		JsonElement value;
		bool flag = payload.TryGetProperty("enabled", out value) && value.ValueKind == JsonValueKind.True;
		if (flag && (!payload.TryGetProperty("recoveryAcknowledged", out var value2) || value2.ValueKind != JsonValueKind.True || !_inputHubService.TryRegisterTouchRecovery()))
		{
			return new
			{
				ok = false,
				touchscreenLocked = _touchGesture.IsTouchscreenLocked,
				affectedCount = 0,
				message = "没有可用并确认的实体键盘恢复键，未锁定触屏。"
			};
		}
		return ApplyTouchscreenLock(flag);
	}

	private void RegisterPendingTouchRecovery()
	{
		if (!Round2InputPolicy.NeedsRescue(IsVerifyOrCaptureCliRun, _touchGesture.IsTouchscreenLocked)) return;
		if (!_inputHubService.TryRegisterTouchRecovery())
		{
			LogDiag("[touch] 启动仍需恢复触屏，Ctrl+Alt+F10 注册失败；请以鼠标或手柄进入快捷工具解除触屏锁。");
			RaiseNotice("触屏仍锁定，恢复键不可用。请用鼠标或手柄进入快捷工具解除触屏锁。");
		}
	}

	private void RestoreTouchscreenFromHotkey()
	{
		if (_touchGesture.IsTouchscreenLocked)
		{
			ApplyTouchscreenLock(enabled: false);
		}
	}

	private object ApplyTouchscreenLock(bool enabled)
	{
		var (ok, flag, affectedCount, text) = _touchGesture.SetTouchscreenLocked(enabled);
		if (!flag)
		{
			_inputHubService.ReleaseTouchRecovery();
		}
		RaiseNotice(text);
		BroadcastEvent("touchscreenLock", new
		{
			enabled = flag
		});
		BroadcastStateSnapshot();
		return new
		{
			ok = ok,
			touchscreenLocked = flag,
			affectedCount = affectedCount,
			message = text
		};
	}

	private object SetEdgeSwipeDisabled(JsonElement payload)
	{
		var (ok, edgeSwipeDisabled, text) = TouchscreenAndGestureService.SetEdgeSwipeDisabled(payload.TryGetProperty("disabled", out var value) && value.ValueKind == JsonValueKind.True);
		RaiseNotice(text);
		BroadcastStateSnapshot();
		return new
		{
			ok = ok,
			edgeSwipeDisabled = edgeSwipeDisabled,
			message = text
		};
	}

	private object SetSmartFpsTdp(JsonElement payload)
	{
		SmartFpsTdpValues values = ReadSmartFpsTdpValues(payload);
		bool smartFpsTdpEnabled = _configState.SmartFpsTdpEnabled;
		SaveSmartFpsTdpSettings(values);
		_smartFpsStableTicks = 0;
		_smartFpsLastAdjustUtc = DateTime.MinValue;
		if (!values.Enabled)
		{
			_smartFpsActive = false;
			_smartFpsAppliedWatts = 0;
			RestoreManualTdpAfterSmartFps(smartFpsTdpEnabled);
		}
		else
		{
			_smartFpsAppliedWatts = Math.Clamp(_configState.CurrentTdpWatts, values.MinWatts, values.MaxWatts);
			RaiseNotice($"智能锁帧 · 目标 {values.TargetFps} FPS，{values.MinWatts}–{values.MaxWatts}W");
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			settings = _configState.ForUi(),
			smartFpsTdp = new
			{
				enabled = _configState.SmartFpsTdpEnabled,
				targetFps = _configState.SmartFpsTargetFps,
				minWatts = _configState.SmartFpsMinWatts,
				maxWatts = _configState.SmartFpsMaxWatts,
				active = _smartFpsActive,
				appliedWatts = _smartFpsAppliedWatts
			}
		};
	}

	private SmartFpsTdpValues ReadSmartFpsTdpValues(JsonElement payload)
	{
		JsonElement value;
		bool enabled = (payload.TryGetProperty("enabled", out value) ? (value.ValueKind == JsonValueKind.True) : _configState.SmartFpsTdpEnabled);
		JsonElement value2;
		int value3;
		int targetFps = ((payload.TryGetProperty("targetFps", out value2) && value2.TryGetInt32(out value3)) ? Math.Clamp(value3, 24, 240) : _configState.SmartFpsTargetFps);
		JsonElement value4;
		int value5;
		int num = ((payload.TryGetProperty("minWatts", out value4) && value4.TryGetInt32(out value5)) ? Math.Clamp(value5, 5, 100) : _configState.SmartFpsMinWatts);
		JsonElement value6;
		int value7;
		int maxWatts = ((payload.TryGetProperty("maxWatts", out value6) && value6.TryGetInt32(out value7)) ? Math.Clamp(value7, Math.Max(10, num + 2), 120) : Math.Max(num + 2, _configState.SmartFpsMaxWatts));
		return new SmartFpsTdpValues(enabled, targetFps, num, maxWatts);
	}

	private void SaveSmartFpsTdpSettings(SmartFpsTdpValues values)
	{
		lock (_saveGate)
		{
			_configState.SmartFpsTdpEnabled = values.Enabled;
			_configState.SmartFpsTargetFps = values.TargetFps;
			_configState.SmartFpsMinWatts = values.MinWatts;
			_configState.SmartFpsMaxWatts = values.MaxWatts;
			_settingsStore.Save(_configState);
		}
	}

	private void RestoreManualTdpAfterSmartFps(bool wasEnabled)
	{
		if (wasEnabled && HardwareControlActive && _configState.PowerControlEnabled)
		{
			PowerWriteScope decision = PowerScope();
			TdpPowerTarget target = TdpLockPolicy.ComputeStageLimits(_configState.CurrentTdpWatts, _configState.FlatPowerLock, _configState.UnlockThreeStagePower, _configState.SlowPptWatts, _configState.FastPptWatts);
			PowerWriteTicket? powerWriteTicket = CaptureBackgroundPower(target, decision);
			if (powerWriteTicket.HasValue)
			{
				PowerWriteTicket current = powerWriteTicket.GetValueOrDefault();
				Task.Run(delegate
				{
					if (SendBackgroundPower(current, delegate(HardwareDaemonStatus _, TdpPowerTarget effective, bool verified)
					{
						if (verified)
						{
							_tdpReconciler.RecordApplied(DateTime.UtcNow, effective);
						}
					}).Verified)
					{
						RaiseNotice("智能锁帧 · 关，手动瓦数已核验");
					}
				});
			}
		}
		RaiseNotice("智能锁帧 · 关");
	}

	private void TickSmartFpsAutoTdp(SystemControlState sys, DateTime nowUtc)
	{
		if (TryActivateSmartFps(sys) && !(nowUtc - _smartFpsLastAdjustUtc < TimeSpan.FromMilliseconds(1500.0)))
		{
			PowerWriteScope decision = PowerScope(sys);
			if (!HasTdpContext(decision) || !IsStableAutomaticAc(decision.OnAc)) return;
			HardwareDaemonStatus hardwareService = sys.HardwareService;
			int targetFps = SmartFpsTarget.Resolve(_configState.SmartFpsTargetFps, sys.RtssLimitToolRunning && sys.RtssFpsLimit.HasValue, sys.RtssFpsLimit.GetValueOrDefault());
			int num = Math.Clamp(_configState.SmartFpsMinWatts, 5, 100);
			int maxW = Math.Clamp(_configState.SmartFpsMaxWatts, Math.Max(10, num + 2), 120);
			int num2 = ResolveSmartFpsCurrentWatts(hardwareService, num, maxW);
			int num3 = ComputeSmartFpsNextWatts(hardwareService.CurrentFps, targetFps, num, maxW, num2);
			_smartFpsLastAdjustUtc = nowUtc;
			if (num3 == num2)
			{
				_smartFpsAppliedWatts = num2;
			}
			else
			{
				ScheduleSmartFpsWatts(num3, decision);
			}
		}
	}

	private bool TryActivateSmartFps(SystemControlState sys)
	{
		if (!_configState.SmartFpsTdpEnabled || !HardwareControlActive || !_configState.PowerControlEnabled)
		{
			_smartFpsActive = false;
			return false;
		}
		HardwareDaemonStatus hardwareService = sys.HardwareService;
		if (hardwareService == null || !hardwareService.ServiceRunning || !hardwareService.SmuReady)
		{
			_smartFpsActive = false;
			return false;
		}
		if (!hardwareService.DesktopMode && hardwareService.HasFreshGameFps(Environment.TickCount64) && hardwareService.CurrentFps >= 10)
		{
			GameEntry? activeRuntimeGame = _activeRuntimeGame;
			if (activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning)
			{
				int? runningPid = activeRuntimeGame.RunningPid;
				if (runningPid.HasValue)
				{
					int valueOrDefault = runningPid.GetValueOrDefault();
					if (valueOrDefault > 4 && (valueOrDefault == hardwareService.FpsTargetPid || valueOrDefault == hardwareService.FpsPid))
					{
						goto IL_00c6;
					}
				}
			}
			if (Win32Interop.IsForegroundFullscreenGameActive(out var _))
			{
				goto IL_00c6;
			}
		}
		_smartFpsActive = false;
		_smartFpsStableTicks = 0;
		return false;
		IL_00c6:
		_smartFpsActive = true;
		return true;
	}

	private int ResolveSmartFpsCurrentWatts(HardwareDaemonStatus hw, int minW, int maxW)
	{
		if (_smartFpsAppliedWatts <= 0)
		{
			return Math.Clamp((hw.AppliedTdpWatts > 0) ? hw.AppliedTdpWatts : _configState.CurrentTdpWatts, minW, maxW);
		}
		return Math.Clamp(_smartFpsAppliedWatts, minW, maxW);
	}

	private int ComputeSmartFpsNextWatts(int fps, int targetFps, int minW, int maxW, int curW)
	{
		int result = curW;
		if (fps < targetFps - 3)
		{
			_smartFpsStableTicks = 0;
			int num = ((targetFps - fps >= 10) ? 4 : 2);
			result = Math.Min(maxW, curW + num);
		}
		else if (fps >= targetFps - 1)
		{
			_smartFpsStableTicks++;
			if (_smartFpsStableTicks >= 3)
			{
				_smartFpsStableTicks = 0;
				int num2 = ((fps < targetFps + 5) ? 1 : 2);
				result = Math.Max(minW, curW - num2);
			}
		}
		else
		{
			_smartFpsStableTicks = 0;
		}
		return result;
	}

	private void ScheduleSmartFpsWatts(int nextW, PowerWriteScope decision)
	{
		if (_gamePowerLease != null || _manualTakeoverGameGeneration == _runningTracker.Activity.Generation)
		{
			return;
		}
		TdpPowerTarget target = new TdpPowerTarget(nextW, nextW, _configState.FlatPowerLock ? nextW : Math.Min(140, nextW + 2));
		PowerWriteTicket? powerWriteTicket = CaptureBackgroundPower(target, decision);
		if (!powerWriteTicket.HasValue)
		{
			return;
		}
		PowerWriteTicket current = powerWriteTicket.GetValueOrDefault();
		Task.Run(() => SendBackgroundPower(current, delegate(HardwareDaemonStatus _, TdpPowerTarget effective, bool verified)
		{
			if (verified)
			{
				_smartFpsAppliedWatts = effective.StapmWatts;
				_tdpReconciler.RecordApplied(DateTime.UtcNow, effective);
			}
		}));
	}

	private object ToggleOnScreenKeyboard()
	{
		string text = (_configState.PreferredOskMode ?? "tabtip").Trim().ToLowerInvariant();
		string text2;
		try
		{
			text2 = HandheldToolboxService.ToggleOnScreenKeyboard(text, fromUiClick: true);
		}
		catch (Exception ex)
		{
			text2 = "呼出失败：" + ex.Message;
		}
		RaiseNotice("手柄输入法：" + text2);
		return new
		{
			ok = true,
			message = text2,
			oskMode = text
		};
	}

	private static string ProviderLabel(string? provider)
	{
		if (!string.IsNullOrWhiteSpace(provider))
		{
			return provider;
		}
		return "-";
	}

	private static bool? ReadSwitchProp(JsonElement payload, string key)
	{
		if (!payload.TryGetProperty(key, out var value))
		{
			return null;
		}
		return value.ValueKind switch
		{
			JsonValueKind.True => true, 
			JsonValueKind.False => false, 
			_ => null, 
		};
	}

	private static int? ReadIntProp(JsonElement payload, string key)
	{
		if (!payload.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Number)
		{
			return null;
		}
		return value.GetInt32();
	}

	private object SavePowerConfig(JsonElement payload)
	{
		JsonElement value;
		bool flag = payload.TryGetProperty("applyNow", out value) && value.GetBoolean();
		if (flag && !HardwareControlActive)
		{
			SystemControlState state = _systemController.GetState();
			BroadcastSystemState(state);
			BroadcastStateSnapshot();
			return new
			{
				ok = false,
				hardwareApplied = false,
				message = "功耗控制已关闭：本次修改未保存，也未写入 PPT/STAPM",
				settings = _configState.ForUi(),
				systemControl = state
			};
		}
		PowerWriteScope decision = PowerScope();
		PowerStageDraft powerStageDraft = ReadPowerStagePayload(payload);
		bool flag2 = false;
		if (flag)
		{
			(bool, bool, string) tuple = PushPowerStages(powerStageDraft, decision);
			if (!tuple.Item1)
			{
				return new
				{
					ok = false,
					hardwareApplied = false,
					message = tuple.Item3,
					settings = _configState.ForUi()
				};
			}
			flag2 = tuple.Item2;
		}
		_configState.CustomTdpPresets = powerStageDraft.Presets;
		_configState.FlatPowerLock = powerStageDraft.Flat;
		_configState.UnlockThreeStagePower = powerStageDraft.Unlocked;
		_configState.SlowPptWatts = powerStageDraft.SlowWatts;
		_configState.FastPptWatts = powerStageDraft.FastWatts;
		PersistSettingsNow();
		SystemControlState state2 = _systemController.GetState(flag);
		BroadcastSystemState(state2);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			hardwareApplied = flag2,
			message = ((!flag) ? "功耗配置已保存" : (flag2 ? "三段功耗已保存并下发" : "三段功耗已保存，硬件服务未运行，未下发")),
			settings = _configState.ForUi(),
			systemControl = state2
		};
	}

	private PowerStageDraft ReadPowerStagePayload(JsonElement payload)
	{
		List<int> presets = _configState.CustomTdpPresets;
		bool flag = _configState.FlatPowerLock;
		bool flag2 = _configState.UnlockThreeStagePower;
		int slowWatts = _configState.SlowPptWatts;
		int fastWatts = _configState.FastPptWatts;
		if (payload.TryGetProperty("customTdpPresets", out var value) && value.ValueKind == JsonValueKind.Array)
		{
			List<int> list = new List<int>();
			foreach (JsonElement item in value.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.Number)
				{
					list.Add(Math.Clamp(item.GetInt32(), 3, 120));
				}
			}
			if (list.Count > 0)
			{
				presets = (from w in list.Distinct()
					orderby w
					select w).ToList();
			}
		}
		bool flag3 = payload.TryGetProperty("flatPowerLock", out var value2);
		if (flag3)
		{
			flag3 = (int)(value2.ValueKind - 5) <= 1;
		}
		if (flag3)
		{
			flag = value2.GetBoolean();
		}
		bool flag4 = flag2;
		flag3 = payload.TryGetProperty("unlockThreeStagePower", out var value3);
		if (flag3)
		{
			flag3 = (int)(value3.ValueKind - 5) <= 1;
		}
		if (flag3)
		{
			flag2 = value3.GetBoolean();
		}
		if (flag2 && !flag4)
		{
			int num = Math.Clamp(_configState.CurrentTdpWatts, 3, 120);
			slowWatts = num;
			fastWatts = (flag ? num : Math.Min(140, num + 2));
		}
		if (payload.TryGetProperty("slowPptWatts", out var value4) && value4.ValueKind == JsonValueKind.Number)
		{
			slowWatts = Math.Clamp(value4.GetInt32(), 3, 130);
		}
		if (payload.TryGetProperty("fastPptWatts", out var value5) && value5.ValueKind == JsonValueKind.Number)
		{
			fastWatts = Math.Clamp(value5.GetInt32(), 3, 140);
		}
		if (!flag2)
		{
			int num2 = Math.Clamp(_configState.CurrentTdpWatts, 3, 120);
			slowWatts = num2;
			fastWatts = (flag ? num2 : Math.Min(140, num2 + 2));
		}
		return new PowerStageDraft(presets, flag, flag2, slowWatts, fastWatts);
	}

	private (bool accepted, bool applied, string error) PushPowerStages(PowerStageDraft draft, PowerWriteScope decision)
	{
		if (!_systemController.HardwareClient.GetStatus(forceRefresh: true).ServiceRunning)
		{
			return (accepted: true, applied: false, error: string.Empty);
		}
		TdpPowerTarget target = TdpLockPolicy.ComputeStageLimits(_configState.CurrentTdpWatts, draft.Flat, draft.Unlocked, draft.SlowWatts, draft.FastWatts);
		PowerWriteTicket? powerWriteTicket = CaptureBackgroundPower(target, decision);
		if (powerWriteTicket.HasValue)
		{
			PowerWriteTicket valueOrDefault = powerWriteTicket.GetValueOrDefault();
			var tuple = SendBackgroundPower(valueOrDefault, delegate(HardwareDaemonStatus _, TdpPowerTarget effective, bool verified)
			{
				if (verified)
				{
					_tdpReconciler.RecordApplied(DateTime.UtcNow, effective);
				}
			});
			if (!tuple.Item1)
			{
				return (accepted: false, applied: false, error: string.IsNullOrWhiteSpace(tuple.Item4) ? "硬件未接受三段功耗配置，未保存本次修改" : tuple.Item4);
			}
			return (accepted: true, applied: tuple.Item2, error: "");
		}
		return (accepted: false, applied: false, error: "已有更新的功耗操作或环境改变，未保存本次修改");
	}

	private object SetPowerLinkage(JsonElement payload)
	{
		JsonElement value;
		bool flag = (payload.TryGetProperty("enabled", out value) ? value.GetBoolean() : _configState.PowerLinkageEnabled);
		JsonElement value2;
		int num = (payload.TryGetProperty("batteryWatts", out value2) ? Math.Clamp(value2.GetInt32(), 3, 120) : _configState.BatteryTdpWatts);
		JsonElement value3;
		int num2 = (payload.TryGetProperty("acWatts", out value3) ? Math.Clamp(value3.GetInt32(), 3, 120) : _configState.AcTdpWatts);
		PowerWriteScope powerWriteScope;
		lock (_manualPowerSubmit)
		{
			powerWriteScope = ReadScopeLocked();
			if (!PowerPreviewMatches(payload, powerWriteScope) || !powerWriteScope.OnAc.HasValue)
			{
				return new
				{
					ok = false,
					hardwareApplied = false,
					message = "供电或设备已变化，请重新预览；本次未写入"
				};
			}
		}
		SystemControlState state = _systemController.GetState();
		if (PowerScope(state) != powerWriteScope)
		{
			return new
			{
				ok = false,
				hardwareApplied = false,
				message = "供电变化中，请稍后重试"
			};
		}
		int num3 = (state.IsAcOnline ? num2 : num);
		bool flag2 = false;
		bool flag3 = false;
		if (flag && !HardwareControlActive)
		{
			return new
			{
				ok = false,
				hardwareApplied = false,
				message = (_configState.PowerControlEnabled ? "当前处于非掌机默认只读保护模式，请点功耗卡上方「一键开启硬件接管」或左上角「环境适配 → 完整硬件接管」后再调节功耗" : "功耗控制总开关已关闭，未保存或写入"),
				settings = _configState.ForUi(),
				systemControl = state
			};
		}
		if (flag && state.HardwareService.ServiceRunning && HardwareControlActive)
		{
			int num4 = (_configState.UnlockThreeStagePower ? Math.Clamp(Math.Min(_configState.SlowPptWatts, num3 + 5), num3, Math.Max(num3, 120)) : _configState.SlowPptWatts);
			int fastPptWatts = (_configState.UnlockThreeStagePower ? Math.Clamp(Math.Min(_configState.FastPptWatts, num3 + 10), num4, Math.Max(num4, 120)) : _configState.FastPptWatts);
			TdpPowerTarget target = TdpLockPolicy.ComputeStageLimits(num3, _configState.FlatPowerLock, _configState.UnlockThreeStagePower, num4, fastPptWatts);
			PowerWriteTicket? powerWriteTicket = CaptureBackgroundPower(target, powerWriteScope);
			if (!powerWriteTicket.HasValue)
			{
				return new
				{
					ok = false,
					hardwareApplied = false,
					message = state.HardwareService.DaemonVersion < ApuTdpWriteContext.ProtocolVersion
						? "硬件服务协议过旧，请重新启用或升级硬件服务"
						: "功耗环境已变化，未写入"
				};
			}
			PowerWriteTicket valueOrDefault = powerWriteTicket.GetValueOrDefault();
			(bool, bool, HardwareDaemonStatus?, string) tuple = SendBackgroundPower(valueOrDefault, delegate(HardwareDaemonStatus _, TdpPowerTarget effective, bool verified)
			{
				if (verified)
				{
					_tdpReconciler.RecordApplied(DateTime.UtcNow, effective);
				}
			});
			if (!tuple.Item1)
			{
				return new
				{
					ok = false,
					hardwareApplied = false,
					message = tuple.Item4,
					settings = _configState.ForUi(),
					systemControl = state
				};
			}
			flag2 = tuple.Item2;
			(flag3, _, _, _) = tuple;
		}
		lock (_manualPowerSubmit)
		{
			if (ReadScopeLocked() != powerWriteScope || !PowerPreviewMatches(payload, powerWriteScope) || Volatile.Read(ref _powerSuspended) != 0)
			{
				return new
				{
					ok = false,
					hardwareApplied = false,
					message = "供电或设备已变化，旧方案不保存"
				};
			}
			_configState.PowerLinkageEnabled = flag;
			_configState.BatteryTdpWatts = num;
			_configState.AcTdpWatts = num2;
			_configState.LastAcOnlineState = state.IsAcOnline;
			if (flag3)
			{
				_configState.CurrentTdpWatts = num3;
			}
			PersistSettingsNow();
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			hardwareApplied = flag2,
			message = ((!flag) ? "已关闭插电/电池联动" : (flag2 ? "插电/电池联动已保存并核验" : (flag3 ? "插电/电池联动已保存，命令已接受但未完全读回" : "插电/电池联动已保存，硬件服务不可用或功耗控制已关闭，未下发"))),
			settings = _configState.ForUi(),
			systemControl = state
		};
	}

	private object SetFanMode(JsonElement payload)
	{
		lock (_saveGate)
		{
			return SetFanModeLocked(payload);
		}
	}

	private object SetFanModeLocked(JsonElement payload)
	{
		FanRequest fanRequest = CaptureFanRequest(payload);
		FanCurveProfile fanCurveProfile = FanCurveEvaluator.ResolveActiveCurve(fanRequest.Curves, fanRequest.CurveId);
		SystemControlState state = _systemController.GetState(includeHardwareRefresh: true);
		HardwareDaemonStatus hardwareService = state.HardwareService;
		bool flag = fanRequest.Mode == "auto";
		bool flag2 = false;
		string? text = null;
		string? text2 = null;
		if (flag && hardwareService.ServiceRunning)
		{
			JsonElement value;
			string? text3 = ((payload.TryGetProperty("fanLease", out value) && value.ValueKind == JsonValueKind.String) ? value.GetString() : null);
			if (!string.IsNullOrEmpty(hardwareService.FanControlLease) && text3 != hardwareService.FanControlLease)
			{
				throw new InvalidOperationException("风扇接管状态已变动，没有释放新控制；刷新后重试。");
			}
			if (string.IsNullOrEmpty(text3))
			{
				text2 = "已保存系统自动；硬件服务未提供接管编号，未确认已交还。";
			}
			else
			{
				(bool, string, HardwareDaemonStatus) tuple = _systemController.HardwareClient.SetFan("auto", fanRequest.ManualPercent, 0, fanCurveProfile.Points, fanRequest.RiseDelaySeconds, fanRequest.ExternalFanControl, fanRequest.ExternalFanMode, fanRequest.ExternalFanPercent, text3);
				if (!tuple.Item1 && tuple.Item2.Contains("接管编号已变动", StringComparison.Ordinal))
				{
					throw new InvalidOperationException(tuple.Item2);
				}
				text = (tuple.Item1 ? tuple.Item3.FanCommandState : "pending");
				flag2 = text == "auto-bit-readback";
				text2 = ((text == "auto-bit-readback") ? "自动位已读回，内置风扇已交回系统。" : ((!(text == "oem-ack")) ? "已保存系统自动；设备尚未确认，保留待恢复状态。" : "设备厂商接口已应答；不能独立读回自动位，实际接管待确认。"));
			}
		}
		else if (!flag)
		{
			flag2 = PushFanPolicy(state, fanRequest, fanCurveProfile);
			Volatile.Write(ref _fanResumeHeld, 0);
		}
		CommitFanRequest(fanRequest, fanCurveProfile);
		if (flag2)
		{
			AnnounceFanSwitch(fanRequest.Mode, fanRequest.ManualPercent, fanCurveProfile.Name);
		}
		SystemControlState state2 = _systemController.GetState(includeHardwareRefresh: true);
		BroadcastSystemState(state2);
		BroadcastStateSnapshot();
		bool gpdConflict = flag2 && fanRequest.Mode != "auto" && state2.HardwareService.GpdServiceRunning;
		return new
		{
			ok = true,
			hardwareApplied = flag2,
			gpdConflict = gpdConflict,
			autoEvidence = text,
			message = (text2 ?? BuildFanSwitchMessage(fanRequest.Mode, fanRequest.ManualPercent, fanCurveProfile.Name, flag2, gpdConflict)),
			systemControl = state2
		};
	}

	private FanRequest CaptureFanRequest(JsonElement payload)
	{
		List<FanCurveProfile> fanCurves = _configState.FanCurves;
		string curveId = _configState.ActiveFanCurveId;
		int riseDelaySeconds = _configState.FanRiseDelaySeconds;
		JsonElement value;
		string obj = (payload.TryGetProperty("mode", out value) ? value.GetString() : "auto") ?? "auto";
		int manualPercent = _configState.ManualFanPercent;
		JsonElement value2;
		if (obj.Trim().Equals("turbo", StringComparison.OrdinalIgnoreCase) || obj.Trim().Equals("max", StringComparison.OrdinalIgnoreCase))
		{
			manualPercent = 100;
		}
		else if (payload.TryGetProperty("manualPercent", out value2))
		{
			manualPercent = Math.Clamp(value2.GetInt32(), 0, 100);
		}
		if (payload.TryGetProperty("curveId", out var value3))
		{
			string? @string = value3.GetString();
			if (@string != null && @string.Length > 0)
			{
				curveId = @string;
			}
		}
		if (payload.TryGetProperty("riseDelaySeconds", out var value4) && value4.ValueKind == JsonValueKind.Number)
		{
			riseDelaySeconds = Math.Clamp(value4.GetInt32(), 0, 20);
		}
		bool flag = _configState.ExternalFanControl;
		if (payload.TryGetProperty("externalFan", out var value5) && (value5.ValueKind == JsonValueKind.True || value5.ValueKind == JsonValueKind.False))
		{
			flag = value5.GetBoolean();
		}
		string text = ClassifyExternalFanMode(_configState.ExternalFanMode);
		if (text == "off" && flag)
		{
			text = "follow";
		}
		if (payload.TryGetProperty("externalFanMode", out var value6) && value6.ValueKind == JsonValueKind.String)
		{
			text = ClassifyExternalFanMode(value6.GetString());
		}
		flag = text != "off";
		int externalFanPercent = _configState.ExternalFanPercent;
		if (payload.TryGetProperty("externalFanPercent", out var value7) && value7.TryGetInt32(out var value8))
		{
			externalFanPercent = Math.Clamp(value8, 0, 100);
		}
		return new FanRequest(ClassifyFanMode(obj), manualPercent, fanCurves, curveId, riseDelaySeconds, flag, text, externalFanPercent);
	}

	private static string ClassifyExternalFanMode(string? raw)
	{
		string text = (raw ?? string.Empty).Trim().ToLowerInvariant();
		if (!(text == "follow"))
		{
			if (text == "independent")
			{
				return "independent";
			}
			return "off";
		}
		return "follow";
	}

	private static string ClassifyFanMode(string rawMode)
	{
		switch (rawMode.Trim().ToLowerInvariant())
		{
		case "manual":
		case "turbo":
		case "max":
			return "manual";
		case "curve":
		case "silent":
		case "balanced":
			return "curve";
		default:
			return "auto";
		}
	}

	private bool PushFanPolicy(SystemControlState current, FanRequest request, FanCurveProfile activeCurve)
	{
		if (!current.HardwareService.ServiceRunning)
		{
			return false;
		}
		int tempC = SafeFanTemp(current.CpuTempC, current.GpuTempC);
		(bool, string, HardwareDaemonStatus) tuple = _systemController.HardwareClient.SetFan(request.Mode, request.ManualPercent, tempC, activeCurve.Points, request.RiseDelaySeconds, request.ExternalFanControl, request.ExternalFanMode, request.ExternalFanPercent);
		if (!tuple.Item1)
		{
			throw new InvalidOperationException(string.IsNullOrWhiteSpace(tuple.Item2) ? "下发 EC 风扇策略失败" : tuple.Item2);
		}
		return tuple.Item3.FanCommandState == "control-readback";
	}

	private void CommitFanRequest(FanRequest request, FanCurveProfile activeCurve)
	{
		_configState.FanCurves = request.Curves;
		_configState.ActiveFanCurveId = activeCurve.Id;
		_configState.FanRiseDelaySeconds = request.RiseDelaySeconds;
		_configState.FanMode = request.Mode;
		_configState.ManualFanPercent = request.ManualPercent;
		_configState.ExternalFanControl = request.ExternalFanControl;
		_configState.ExternalFanMode = request.ExternalFanMode;
		_configState.ExternalFanPercent = request.ExternalFanPercent;
		PersistSettingsNow();
	}

	private object SetExternalFan(JsonElement payload)
	{
		string mode;
		if (payload.TryGetProperty("mode", out var value) && value.ValueKind == JsonValueKind.String)
		{
			mode = ClassifyExternalFanMode(value.GetString());
		}
		else
		{
			JsonElement value2;
			bool flag = payload.TryGetProperty("enabled", out value2) && value2.ValueKind == JsonValueKind.True;
			mode = (flag ? "follow" : "off");
		}
		int percent = _configState.ExternalFanPercent;
		if (payload.TryGetProperty("percent", out var value3) && value3.TryGetInt32(out var value4))
		{
			percent = Math.Clamp(value4, 0, 100);
		}
		FanSettingReceipt fanSettingReceipt = FanSettingReceipt.Apply("external", mode, percent, () => _systemController.HardwareClient.WriteFanSetting("external", mode, percent), delegate
		{
			_configState.ExternalFanMode = mode;
			_configState.ExternalFanControl = mode != "off";
			_configState.ExternalFanPercent = percent;
			PersistSettingsNow();
		});
		SystemControlState state = _systemController.GetState(includeHardwareRefresh: true);
		BroadcastSystemState(state);
		BroadcastStateSnapshot();
		return new
		{
			ok = fanSettingReceipt.Ok,
			saved = fanSettingReceipt.Saved,
			hardwareApplied = fanSettingReceipt.HardwareApplied,
			message = fanSettingReceipt.Message,
			systemControl = state
		};
	}

	private void AnnounceFanSwitch(string mode, int manualPercent, string curveName)
	{
		string text = ((mode == "manual") ? $"风扇 · 手动 {manualPercent}%" : ((!(mode == "curve")) ? "风扇 · 主板自动" : ("风扇曲线 · " + curveName)));
		RaiseNotice(text);
	}

	private static string BuildFanSwitchMessage(string mode, int manualPercent, string curveName, bool applied, bool gpdConflict)
	{
		string text = ((mode == "auto") ? "EC 自动" : ((!(mode == "manual")) ? ("温度曲线 (" + curveName + ")") : $"直接固定 {manualPercent}%"));
		if (!applied)
		{
			return "已保存风扇策略：" + text + "（启用底层硬件服务后生效）";
		}
		if (gpdConflict)
		{
			return "风扇已设为 " + text + "（警告：检测到 GPDToolService 正在运行会覆盖风扇转速，请在硬件监控页暂停 GPD 服务）";
		}
		return "风扇模式已切换为 " + text;
	}

	private object BuildIgpuChipSpecDto(SystemControlState sys)
	{
		IgpuClockChipSpec igpuClockChipSpec = IgpuClockCatalog.Match(sys.IgpuName, sys.CpuName);
		int recommendedForCurrentTdpMhz = IgpuClockCatalog.RecommendClockForTdp(igpuClockChipSpec, _configState.CurrentTdpWatts);
		return new
		{
			chipId = igpuClockChipSpec.ChipId,
			displayName = igpuClockChipSpec.DisplayName,
			vendor = igpuClockChipSpec.Vendor,
			minMhz = igpuClockChipSpec.MinMhz,
			maxMhz = igpuClockChipSpec.MaxMhz,
			defaultFloatMinMhz = igpuClockChipSpec.DefaultFloatMinMhz,
			defaultFloatMaxMhz = igpuClockChipSpec.DefaultFloatMaxMhz,
			recommendedForCurrentTdpMhz = recommendedForCurrentTdpMhz,
			floatTargetMhz = _igpuFloatController.CurrentTargetMhz
		};
	}

	private void TickIgpuClockControl(SystemControlState sys, DateTime nowUtc)
	{
		if (IsVerifyOrCaptureCliRun || !HardwareControlActive || !sys.HardwareService.ServiceRunning)
		{
			return;
		}
		string text = IgpuClockCatalog.NormalizeMode(_configState.IgpuClockMode);
		if (text == "auto")
		{
			return;
		}
		if (!sys.HardwareService.IgpuClockSupported)
		{
			if (sys.HardwareService.SmuReady)
			{
				_configState.IgpuClockMode = "auto";
				_lastAppliedIgpuClockMhz = 0;
				PersistSettingsNow();
				LogDiag("[igpu] 当前硬件不支持核显锁频，IgpuClockMode 已回退为 auto");
				BroadcastStateSnapshot();
			}
			return;
		}
		IgpuClockChipSpec igpuClockChipSpec = IgpuClockCatalog.Match(sys.IgpuName, sys.CpuName);
		if (text == "fixed")
		{
			int num = ((_configState.IgpuAutoTableEnabled || _configState.IgpuFixedClockMhz <= 0) ? IgpuClockCatalog.RecommendClockForTdp(igpuClockChipSpec, _configState.CurrentTdpWatts) : Math.Clamp(_configState.IgpuFixedClockMhz, igpuClockChipSpec.MinMhz, igpuClockChipSpec.MaxMhz));
			bool num2 = num != _lastAppliedIgpuClockMhz;
			bool flag = nowUtc - _lastIgpuClockSyncUtc >= TimeSpan.FromSeconds(18.0);
			if ((num2 || flag) && _systemController.HardwareClient.SetIgpuClock(num).Ok)
			{
				_lastAppliedIgpuClockMhz = num;
				_lastIgpuClockSyncUtc = nowUtc;
			}
		}
		else if (text == "float")
		{
			int num3 = Math.Clamp(_configState.IgpuFloatMinMhz, igpuClockChipSpec.MinMhz, igpuClockChipSpec.MaxMhz);
			int maxMhz = Math.Clamp(Math.Max(num3, _configState.IgpuFloatMaxMhz), igpuClockChipSpec.MinMhz, igpuClockChipSpec.MaxMhz);
			if (!IgpuFloatTelemetry.TryCreate(sys.HardwareService.IgpuClockSupported, text, sys.IgpuUsageValid, sys.IgpuClockValid,
				sys.IgpuUsagePercent, sys.IgpuClockMhz, sys.IgpuTelemetryCapturedTickMs, Environment.TickCount64, out var telemetry)) return;
			var (flag2, num4) = _igpuFloatController.Evaluate(nowUtc, telemetry.UsagePercent, num3, maxMhz, telemetry.ClockMhz);
			if (flag2 && _systemController.HardwareClient.SetIgpuClock(num4).Ok)
			{
				_lastAppliedIgpuClockMhz = num4;
				_lastIgpuClockSyncUtc = nowUtc;
			}
		}
	}

	private object SetIgpuClock(JsonElement payload)
	{
		SystemControlState state = _systemController.GetState(includeHardwareRefresh: true);
		IgpuClockChipSpec spec = IgpuClockCatalog.Match(state.IgpuName, state.CpuName);
		if (ShouldRejectIgpuLock(state, payload))
		{
			return RejectIgpuLock(state, spec);
		}
		ApplyIgpuSettingsPayload(payload, spec);
		PersistSettingsNow();
		_igpuFloatController.Reset();
		_lastAppliedIgpuClockMhz = 0;
		string mode = IgpuClockCatalog.NormalizeMode(_configState.IgpuClockMode);
		bool flag = false;
		int appliedMhz = 0;
		string hwError = string.Empty;
		if (state.HardwareService.ServiceRunning)
		{
			int? targetMhz = ResolveIgpuTargetMhz(spec, state, mode);
			if (targetMhz.HasValue)
				(flag, appliedMhz, hwError) = PushIgpuClock(mode, targetMhz.Value);
			else
				hwError = "已保存设置，等待有效的核显监控数据，本次未写入频率";
		}
		SystemControlState systemControlState = EnrichSystemState(_systemController.GetState(includeHardwareRefresh: true));
		BroadcastSystemState(systemControlState);
		BroadcastStateSnapshot();
		return new
		{
			ok = (!state.HardwareService.ServiceRunning || flag),
			hardwareApplied = flag,
			appliedMhz = appliedMhz,
			message = (mode == "float" && !flag && hwError.StartsWith("已保存设置", StringComparison.Ordinal))
				? hwError : DescribeIgpuOutcome(state, flag, hwError, mode, appliedMhz),
			igpuChipSpec = BuildIgpuChipSpecDto(systemControlState),
			systemControl = systemControlState
		};
	}

	private static bool ShouldRejectIgpuLock(SystemControlState curSys, JsonElement payload)
	{
		bool num = curSys.HardwareService.ServiceRunning && curSys.HardwareService.SmuReady && !curSys.HardwareService.IgpuClockSupported;
		JsonElement value;
		bool flag = payload.TryGetProperty("mode", out value) && value.ValueKind == JsonValueKind.String && !string.Equals(IgpuClockCatalog.NormalizeMode(value.GetString()), "auto", StringComparison.Ordinal);
		return num && flag;
	}

	private object RejectIgpuLock(SystemControlState curSys, IgpuClockChipSpec spec)
	{
		_configState.IgpuClockMode = "auto";
		PersistSettingsNow();
		SystemControlState systemControlState = EnrichSystemState(_systemController.GetState(includeHardwareRefresh: true));
		BroadcastSystemState(systemControlState);
		BroadcastStateSnapshot();
		string text = (string.IsNullOrEmpty(systemControlState.HardwareService.AmdCpuFamily) ? "当前平台" : systemControlState.HardwareService.AmdCpuFamily);
		return new
		{
			ok = false,
			hardwareApplied = false,
			appliedMhz = 0,
			message = text + " 核显固件不响应锁频命令（PSMU 0x89 实测无效），已保持自动频率",
			igpuChipSpec = BuildIgpuChipSpecDto(systemControlState),
			systemControl = systemControlState
		};
	}

	private void ApplyIgpuSettingsPayload(JsonElement payload, IgpuClockChipSpec spec)
	{
		if (payload.TryGetProperty("mode", out var value) && value.ValueKind == JsonValueKind.String)
		{
			_configState.IgpuClockMode = IgpuClockCatalog.NormalizeMode(value.GetString());
		}
		if (payload.TryGetProperty("fixedClockMhz", out var value2) && value2.ValueKind == JsonValueKind.Number)
		{
			int @int = value2.GetInt32();
			_configState.IgpuFixedClockMhz = ((@int > 0) ? Math.Clamp(@int, spec.MinMhz, spec.MaxMhz) : 0);
		}
		if (payload.TryGetProperty("floatMinMhz", out var value3) && value3.ValueKind == JsonValueKind.Number)
		{
			_configState.IgpuFloatMinMhz = Math.Clamp(value3.GetInt32(), spec.MinMhz, spec.MaxMhz);
		}
		if (payload.TryGetProperty("floatMaxMhz", out var value4) && value4.ValueKind == JsonValueKind.Number)
		{
			_configState.IgpuFloatMaxMhz = Math.Clamp(value4.GetInt32(), spec.MinMhz, spec.MaxMhz);
		}
		if (_configState.IgpuFloatMaxMhz < _configState.IgpuFloatMinMhz)
		{
			_configState.IgpuFloatMaxMhz = _configState.IgpuFloatMinMhz;
		}
		JsonElement value5;
		bool flag = payload.TryGetProperty("autoTableEnabled", out value5);
		if (flag)
		{
			flag = (int)(value5.ValueKind - 5) <= 1;
		}
		if (flag)
		{
			_configState.IgpuAutoTableEnabled = value5.GetBoolean();
		}
	}

	private int? ResolveIgpuTargetMhz(IgpuClockChipSpec spec, SystemControlState curSys, string mode)
	{
		if (!(mode == "fixed"))
		{
			if (mode == "float")
			{
				if (!IgpuFloatTelemetry.TryCreate(curSys.HardwareService.IgpuClockSupported, mode, curSys.IgpuUsageValid, curSys.IgpuClockValid,
					curSys.IgpuUsagePercent, curSys.IgpuClockMhz, curSys.IgpuTelemetryCapturedTickMs, Environment.TickCount64, out var telemetry)) return null;
				return _igpuFloatController.Evaluate(DateTime.UtcNow, telemetry.UsagePercent,
					Math.Clamp(_configState.IgpuFloatMinMhz, spec.MinMhz, spec.MaxMhz),
					Math.Clamp(_configState.IgpuFloatMaxMhz, spec.MinMhz, spec.MaxMhz), telemetry.ClockMhz).TargetMhz;
			}
			return 0;
		}
		if (!_configState.IgpuAutoTableEnabled && _configState.IgpuFixedClockMhz > 0)
		{
			return Math.Clamp(_configState.IgpuFixedClockMhz, spec.MinMhz, spec.MaxMhz);
		}
		return IgpuClockCatalog.RecommendClockForTdp(spec, _configState.CurrentTdpWatts);
	}

	private (bool ok, int appliedMhz, string error) PushIgpuClock(string mode, int targetMhz)
	{
		var (flag, item, _) = _systemController.HardwareClient.SetIgpuClock(targetMhz);
		if (!flag)
		{
			return (ok: false, appliedMhz: 0, error: item);
		}
		_lastAppliedIgpuClockMhz = targetMhz;
		_lastIgpuClockSyncUtc = DateTime.UtcNow;
		string text = ((mode == "fixed") ? $"核显锁频 {targetMhz} MHz" : ((!(mode == "float")) ? "核显频率恢复自动" : $"核显动态浮动 {_configState.IgpuFloatMinMhz}–{_configState.IgpuFloatMaxMhz} MHz"));
		RaiseNotice(text);
		return (ok: true, appliedMhz: targetMhz, error: item);
	}

	private string DescribeIgpuOutcome(SystemControlState curSys, bool hardwareApplied, string hwError, string mode, int appliedMhz)
	{
		if (!curSys.HardwareService.ServiceRunning)
		{
			return "已保存核显频率配置（启用底层硬件服务后生效）";
		}
		if (!hardwareApplied)
		{
			return "核显频率下发未生效：" + (string.IsNullOrWhiteSpace(hwError) ? "当前硬件/驱动不支持直控核显频率" : hwError);
		}
		if (!(mode == "fixed"))
		{
			if (mode == "float")
			{
				return $"核显已切换为按负载动态浮动（{_configState.IgpuFloatMinMhz}–{_configState.IgpuFloatMaxMhz} MHz，当前目标 {appliedMhz} MHz）";
			}
			return "核显频率已恢复系统/驱动自动调度";
		}
		return $"核显已锁定至 {appliedMhz} MHz";
	}

	private object SetFanRiseDelay(JsonElement payload)
	{
		JsonElement value;
		int seconds = ((payload.TryGetProperty("seconds", out value) && value.ValueKind == JsonValueKind.Number) ? value.GetInt32() : _configState.FanRiseDelaySeconds);
		seconds = FanRiseDelayController.ClampDelaySeconds(seconds);
		FanSettingReceipt fanSettingReceipt = FanSettingReceipt.Apply("rise", "delay", seconds, () => _systemController.HardwareClient.WriteFanSetting("rise", "delay", seconds), delegate
		{
			_configState.FanRiseDelaySeconds = seconds;
			PersistSettingsNow();
		});
		SystemControlState state = _systemController.GetState(includeHardwareRefresh: true);
		BroadcastSystemState(state);
		BroadcastStateSnapshot();
		return new
		{
			ok = fanSettingReceipt.Ok,
			saved = fanSettingReceipt.Saved,
			hardwareApplied = fanSettingReceipt.HardwareApplied,
			seconds = _configState.FanRiseDelaySeconds,
			message = fanSettingReceipt.Message,
			systemControl = state
		};
	}

	private object CalibrateFanRange(string action, string jobId)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(_systemController.HardwareClient.CalibrateFanRangeJson(action, jobId));
			return jsonDocument.RootElement.Clone();
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				error = "风扇标定失败：" + ex.Message
			};
		}
	}

	private object SetAudioHaptics(JsonElement payload)
	{
		JsonElement value;
		bool flag = payload.TryGetProperty("enabled", out value);
		if (flag)
		{
			flag = (int)(value.ValueKind - 5) <= 1;
		}
		if (flag)
		{
			_configState.AudioHapticsEnabled = value.GetBoolean();
		}
		if (payload.TryGetProperty("intensity", out var value2) && value2.ValueKind == JsonValueKind.Number)
		{
			_configState.AudioHapticsIntensity = Math.Clamp(value2.GetInt32(), 0, 100);
		}
		if (payload.TryGetProperty("lowMinHz", out var value3) && value3.ValueKind == JsonValueKind.Number)
		{
			_configState.AudioHapticsLowMinHz = Math.Clamp(value3.GetInt32(), 15, 250);
		}
		if (payload.TryGetProperty("lowMaxHz", out var value4) && value4.ValueKind == JsonValueKind.Number)
		{
			_configState.AudioHapticsLowMaxHz = Math.Clamp(value4.GetInt32(), _configState.AudioHapticsLowMinHz + 10, 400);
		}
		if (payload.TryGetProperty("highMinHz", out var value5) && value5.ValueKind == JsonValueKind.Number)
		{
			_configState.AudioHapticsHighMinHz = Math.Clamp(value5.GetInt32(), 60, 1000);
		}
		if (payload.TryGetProperty("highMaxHz", out var value6) && value6.ValueKind == JsonValueKind.Number)
		{
			_configState.AudioHapticsHighMaxHz = Math.Clamp(value6.GetInt32(), _configState.AudioHapticsHighMinHz + 20, 4000);
		}
		PersistSettingsNow();
		_audioHaptics.Configure(_configState.AudioHapticsEnabled, _configState.AudioHapticsIntensity, _configState.AudioHapticsLowMinHz, _configState.AudioHapticsLowMaxHz, _configState.AudioHapticsHighMinHz, _configState.AudioHapticsHighMaxHz);
		AudioHapticsStatus status = _audioHaptics.GetStatus();
		int connectedControllerCount = _inputHubService.ConnectedControllerCount;
		BroadcastStateSnapshot();
		string message = ((!status.Enabled) ? "已关闭音频采集" : ((!string.IsNullOrWhiteSpace(status.LastError)) ? ("已保存，采集异常：" + status.LastError) : (status.Running ? "音频正在采集；手柄震动效果未核验" : "已保存，等待音频设备")));
		return new
		{
			ok = true,
			audioHapticsStatus = status,
			controllerCount = connectedControllerCount,
			message = message
		};
	}

	public void ToggleAmdRsrByHotkey()
	{
		AmdRsrToggleResult amdRsrToggleResult = AmdRsrService.TriggerRsrToggle();
		RaiseNotice(amdRsrToggleResult.Ok ? "RSR · 已发送 Alt+U" : "RSR 切换失败");
		BroadcastEvent("toast", new
		{
			kind = (amdRsrToggleResult.Ok ? "info" : "warn"),
			message = amdRsrToggleResult.Message
		});
	}

	private object ToggleAmdRsr()
	{
		AmdRsrToggleResult amdRsrToggleResult = AmdRsrService.TriggerRsrToggle();
		if (amdRsrToggleResult.Ok)
		{
			RaiseNotice("RSR · 已发送 Alt+U");
		}
		return new
		{
			ok = amdRsrToggleResult.Ok,
			driverRunning = amdRsrToggleResult.DriverRunning,
			message = amdRsrToggleResult.Message
		};
	}

	private object SetHybridCoreMode(JsonElement payload)
	{
		JsonElement value;
		string targetMode = HybridCoreSchedulerService.NormalizeMode((payload.TryGetProperty("mode", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? "auto") : _configState.HybridCoreMode);
		var (topologyKind, supported, _, _, _, _) = HybridCoreSchedulerService.DetectTopology();
		if (!supported && targetMode != "auto")
		{
			HybridCoreStatus unsupportedStatus = HybridCoreSchedulerService.ReadStatus("auto", BuildActiveCoreFallbackLabel());
			return new
			{
				ok = false,
				hybridCoreStatus = unsupportedStatus,
				message = "当前为单簇全大核处理器，仅支持系统自动调度"
			};
		}
		bool isOnBattery = WindowsSleepPolicyService.IsOnBattery().GetValueOrDefault();
		CoreParkingStatusDto cpStatus = _coreParkingService.ReadStatus(includeLiveParking: false, isOnBattery, _configState.CoreParkingPreset, _configState.CoreParkingEnabled);
		var (hasConflict, conflictReason) = HybridCoreSchedulerService.CheckCoreParkingConflict(targetMode, cpStatus);
		if (hasConflict)
		{
			HybridCoreStatus currentStatus = HybridCoreSchedulerService.ReadStatus(_configState.HybridCoreMode, BuildActiveCoreFallbackLabel());
			return new
			{
				ok = false,
				hybridCoreStatus = currentStatus,
				message = conflictReason
			};
		}
		_configState.HybridCoreMode = targetMode;
		_cpuPlanService.GlobalCorePreference = targetMode;
		PersistSettingsNow();
		(bool Ok, string Mode, string Error) tuple = HybridCoreSchedulerService.ApplyLiveHeteroPolicy(targetMode);
		bool ok = tuple.Ok;
		string mode = tuple.Mode;
		string err = tuple.Error;
		if (ok && topologyKind == "dual_ccd")
		{
			SyncCpuScheduling(_activeRuntimeGame, gameChanged: true);
		}
		HybridCoreStatus hybridCoreStatus = HybridCoreSchedulerService.ReadStatus(mode, BuildActiveCoreFallbackLabel());
		BroadcastStateSnapshot();
		string displayName = HybridCoreSchedulerService.GetModeDisplayName(mode);
		if (ok)
		{
			RaiseNotice("核心调度 · " + displayName);
		}
		string message;
		if (!ok)
		{
			message = err;
		}
		else if (topologyKind == "dual_ccd")
		{
			CpuApplyState? applied = _cpuApplied;
			if (mode == "auto")
			{
				message = "核心调度已切换为：系统自动调度（已释放运行中游戏的兜底软核心集）";
			}
			else if (_activeRuntimeGame != null && applied != null && applied.Applied && applied.ConfigRevision < 0)
			{
				message = $"核心调度已切换为：{displayName}（已为《{_activeRuntimeGame.Title}》免重启生效）";
			}
			else if (_activeRuntimeGame != null && applied != null && applied.Applied && applied.ConfigRevision >= 0)
			{
				message = $"核心调度已切换为：{displayName}（《{_activeRuntimeGame.Title}》使用专属规则，已自动让路）";
			}
			else if (_activeRuntimeGame != null && applied != null && !applied.Applied && !string.IsNullOrWhiteSpace(applied.Message))
			{
				message = $"核心调度已切换为：{displayName}（当前游戏未接管：{applied.Message}）";
			}
			else
			{
				message = $"核心调度已切换为：{displayName}（暂无运行游戏，启动未单独配置的游戏后自动生效）";
			}
		}
		else
		{
			message = "核心调度已切换为：" + displayName + "（实时生效，无需重启）";
		}
		return new
		{
			ok = ok,
			hybridCoreStatus = hybridCoreStatus,
			message = message
		};
	}

	private object SetSmallProcessorMask(JsonElement payload)
	{
		ulong? smallProcessorMask = null;
		JsonElement value2;
		if (payload.TryGetProperty("maskHex", out var value) && value.ValueKind == JsonValueKind.String)
		{
			string text = (value.GetString() ?? string.Empty).Trim();
			if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
			{
				string text2 = text;
				text = text2.Substring(2, text2.Length - 2);
			}
			if (!string.IsNullOrEmpty(text))
			{
				if (!ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result))
				{
					return new
					{
						ok = false,
						message = "掩码格式无效，请输入十六进制数值（例如 0xF0）或留空清除"
					};
				}
				smallProcessorMask = result;
			}
		}
		else if (payload.TryGetProperty("mask", out value2) && value2.ValueKind == JsonValueKind.Number)
		{
			ulong uInt = value2.GetUInt64();
			if (uInt != 0L)
			{
				smallProcessorMask = uInt;
			}
		}
		(bool Ok, string Message) tuple = HybridCoreSchedulerService.SetSmallProcessorMask(smallProcessorMask);
		bool item = tuple.Ok;
		string item2 = tuple.Message;
		HybridCoreStatus hybridCoreStatus = HybridCoreSchedulerService.ReadStatus(_configState.HybridCoreMode);
		BroadcastStateSnapshot();
		return new
		{
			ok = item,
			hybridCoreStatus = hybridCoreStatus,
			message = item2
		};
	}

	private static object SetDetectLosslessScaling(JsonElement payload)
	{
		return new
		{
			ok = false,
			enabled = false,
			reason = "retired",
			message = "已统一为实时帧率；旧开关不再影响显示"
		};
	}

	private object OpenSettingsJson()
	{
		FlushPendingSettingsSave();
		PersistSettingsNow();
		Process.Start(new ProcessStartInfo
		{
			FileName = "notepad.exe",
			Arguments = "\"" + _settingsStore.SettingsFilePath + "\"",
			UseShellExecute = true
		});
		return new
		{
			ok = true,
			path = _settingsStore.SettingsFilePath,
			message = "已打开 settings.json，修改保存后点击「重载」即可立即生效"
		};
	}

	private object ReloadSettingsJson()
	{
		string effectiveLanguage = EffectiveLanguage;
		if (!TryReloadSettingsFromDisk(out string? reloadErr, out string? aiReloadError))
		{
			return new
			{
				ok = false,
				message = reloadErr ?? "settings.json 读取或解析失败，已保留当前生效配置"
			};
		}
		Win32Interop.IsProcessFrozenPredicate = _toolbox.IsPidFrozen;
		NotifyWindowBackdropChanged();
		NotifyLanguageSwitched(effectiveLanguage);
		SystemControlState systemControlState = _systemController.GetState(includeHardwareRefresh: true);
		if (systemControlState.HardwareService.ServiceRunning)
		{
			systemControlState = PushReloadedPowerTargets(systemControlState);
		}
		ApplyReloadedSubsystems();
		BroadcastSystemState(systemControlState);
		BroadcastStateSnapshot();
		return new
		{
			ok = aiReloadError == null,
			settingsLoaded = true,
			aiApplied = aiReloadError == null,
			settings = _configState.ForUi(),
			systemControl = systemControlState,
			message = aiReloadError ?? "已重新载入 settings.json 并同步 AI、电源与风扇配置"
		};
	}

	private bool TryReloadSettingsFromDisk(out string? error, out string? aiError)
	{
		aiError = null;
		lock (_saveGate)
		{
			if (!_settingsStore.TryLoadStrict(out AppSettings? appSettings, out error) || appSettings == null)
			{
				return false;
			}
			CancelPendingSettingsSaveLocked();
			if (SteamStartupConsent)
			{
				WriteSteamStartupConsent(enabled: false);
			}
			appSettings.UiTheme = UiThemeCatalog.Normalize(appSettings.UiTheme);
			appSettings.UiLayout = (string.Equals(appSettings.UiLayout, "cockpit", StringComparison.OrdinalIgnoreCase) ? "cockpit" : "bento");
			appSettings.UiLanguage = UiLanguageResolver.NormalizeUiLanguage(appSettings.UiLanguage);
			appSettings.GamePerformanceRecordingEnabled = _configState.GamePerformanceRecordingEnabled;
			// A disabled module cannot be reactivated by an inconsistent on-disk preference.
			if (appSettings.DisabledModules?.Contains("aiapi", StringComparer.OrdinalIgnoreCase) == true)
				appSettings.AiApiEnabled = false;
			// Reconcile inside the same settings gate as SaveAiApiSettings, before hardware/UI callbacks.
			if (_localAiApi != null || appSettings.AiApiEnabled)
			{
				var api = EnsureLocalAiApiInitialized();
				var requestedAi = new AiApiSaveSnapshot(appSettings.AiApiEnabled, appSettings.AiApiPermissionLevel, appSettings.AiApiPort, appSettings.AiApiToken);
				aiError = LocalAiApiService.ApplyReloadedAuthorization(requestedAi, snap =>
				{
					api.Configure(snap.Enabled, snap.PermissionLevel, snap.Port, snap.Token);
					return api.IsListening;
				});
				if (aiError != null)
				{
					appSettings.AiApiEnabled = false;
					appSettings.AiApiPermissionLevel = "read_only";
					appSettings.AiApiToken = string.Empty;
				}
				_aiApiPersistDirty = aiError != null;
				_aiApiPersistError = aiError ?? string.Empty;
			}
			bool autoDriverChanged = appSettings.NvidiaAutoPauseWhenNoEgpu != _configState.NvidiaAutoPauseWhenNoEgpu;
			lock(_undervoltConfigAdmission) { _configState = appSettings; }
			if (autoDriverChanged)
			{
				_autoDriverRevision++;
				Interlocked.Exchange(ref _dockDue, 0L);
				_ = Task.Run(() => ReconcileAutoDriverPreferenceAsync("egpu-toggle"));
			}
			return true;
		}
	}

	private void NotifyLanguageSwitched(string previousLanguage)
	{
		string effectiveLanguage = EffectiveLanguage;
		if (!string.Equals(previousLanguage, effectiveLanguage, StringComparison.OrdinalIgnoreCase))
		{
			this.LanguageChanged?.Invoke(effectiveLanguage);
		}
	}

	private SystemControlState PushReloadedPowerTargets(SystemControlState sys)
	{
		PowerWriteScope decision = PowerScope(sys);
		_systemSnapshotLatest = sys;
		TdpPowerTarget target = TdpLockPolicy.ResolveEffectiveTarget(_configState, _activeRuntimeGame, decision.OnAc.GetValueOrDefault());
		try
		{
			if (decision.OnAc.HasValue && TrySetTdp(target, decision))
			{
				_tdpReconciler.RecordApplied(DateTime.UtcNow, target);
			}
		}
		catch
		{
		}
		FanCurveProfile fanCurveProfile = FanCurveEvaluator.ResolveActiveCurve(_configState.FanCurves, _configState.ActiveFanCurveId);
		try
		{
			_systemController.HardwareClient.SetFan(_configState.FanMode, _configState.ManualFanPercent, SafeFanTemp(sys.CpuTempC, sys.GpuTempC), fanCurveProfile.Points, _configState.FanRiseDelaySeconds, _configState.ExternalFanControl, _configState.ExternalFanMode, _configState.ExternalFanPercent);
		}
		catch
		{
		}
		return _systemController.GetState(includeHardwareRefresh: true);
	}

	private void ApplyReloadedSubsystems()
	{
		_audioHaptics.Configure(_configState.AudioHapticsEnabled, _configState.AudioHapticsIntensity, _configState.AudioHapticsLowMinHz, _configState.AudioHapticsLowMaxHz, _configState.AudioHapticsHighMinHz, _configState.AudioHapticsHighMaxHz);
		try
		{
			_cpuPlanService.GlobalCorePreference = _configState.HybridCoreMode;
			HybridCoreSchedulerService.ApplyLiveHeteroPolicy(_configState.HybridCoreMode);
		}
		catch
		{
		}
		ApplyWindowsStartup(_configState.LaunchAtWindowsStartup, _configState.RunAsAdministrator);
		_inputHubService.GamepadMouseModeEnabled = _configState.GamepadMouseModeEnabled;
		_inputHubService.UpdateSettings(_configState);
		SyncGyroEffectiveProfile(_activeRuntimeGame);
		this.OverlayHudUpdated?.Invoke();
	}

	public void TriggerPhysicalOskToggle(bool forceClose = false)
	{
		try
		{
			string message = HandheldToolboxService.ToggleOnScreenKeyboard(_configState.PreferredOskMode, fromUiClick: false, forceClose, fromPhysicalChord: true);
			BroadcastEvent("toast", new
			{
				kind = "info",
				message = message
			});
		}
		catch (Exception ex)
		{
			BroadcastEvent("toast", new
			{
				kind = "warn",
				message = "屏幕键盘切换失败: " + ex.Message
			});
		}
	}

	private static bool IsHexColor(string? hex)
	{
		if (hex == null || hex.Length != 7 || hex[0] != '#')
		{
			return false;
		}
		for (int i = 1; i < hex.Length; i++)
		{
			bool flag;
			switch (hex[i])
			{
			case '0':
			case '1':
			case '2':
			case '3':
			case '4':
			case '5':
			case '6':
			case '7':
			case '8':
			case '9':
			case 'A':
			case 'B':
			case 'C':
			case 'D':
			case 'E':
			case 'F':
			case 'a':
			case 'b':
			case 'c':
			case 'd':
			case 'e':
			case 'f':
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag)
			{
				return false;
			}
		}
		return true;
	}

	private static string NormalizeOverlayCustomItems(string? csv)
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<string> list = new List<string>();
		string[] array = (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		foreach (string raw in array)
		{
			if (Array.Exists(AllowedOverlayItems, (string x) => string.Equals(x, raw, StringComparison.OrdinalIgnoreCase)) && hashSet.Add(raw))
			{
				list.Add(raw.ToLowerInvariant());
			}
		}
		return string.Join(",", list);
	}

	private async Task<object> SetOverlayHudAsync(JsonElement payload, bool allowRtssInstall = true)
	{
		if (IsModuleDisabled("overlay"))
		{
			bool explicitOff = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("level", out var lvEl) && lvEl.ValueKind == JsonValueKind.Number && lvEl.TryGetInt32(out int lv) && lv == 0;
			if (!explicitOff)
			{
				return new
				{
					ok = false,
					disabled = true,
					settings = _configState.ForUi(),
					message = "监控悬浮窗已在「系统设置 → 模块管理」中停用"
				};
			}
		}
		ApplyOverlayLevel(payload);
		lock (_saveGate)
		{
			_configState.OverlayCustomItemIds = ResolveOverlayItems(payload, _configState.OverlayCustomItemIds);
		}
		if (ApplyOverlayAppearance(payload))
		{
			SyncRtssAppearance();
		}
		bool rendererRequested = ApplyOverlayRenderer(payload);
		PersistSettingsNow();
		RtssEnsureResult? rtssEnsureResult = await PrepareRtssForOverlayAsync(payload, rendererRequested, allowRtssInstall).ConfigureAwait(continueOnCapturedContext: false);
		this.OverlayHudUpdated?.Invoke();
		BroadcastStateSnapshot();
		bool rtssRunning = rtssEnsureResult?.Running ?? _rtssReader.IsRtssRunning(rendererRequested);
		bool rtssInstalled = rtssEnsureResult?.Installed ?? _rtssReader.IsRtssInstalled();
		return new
		{
			ok = true,
			settings = _configState.ForUi(),
			items = _configState.OverlayCustomItemIds,
			rtssRunning = rtssRunning,
			rtssInstalled = rtssInstalled,
			launched = (rtssEnsureResult?.Launched ?? false),
			installedNow = (rtssEnsureResult?.InstalledNow ?? false),
			message = (rtssEnsureResult?.Message ?? string.Empty),
			activeOverlayBackend = ActiveOverlayBackend
		};
	}

	private void ApplyOverlayLevel(JsonElement payload)
	{
		if (payload.TryGetProperty("level", out var value))
		{
			int overlayLevel = _configState.OverlayLevel;
			int num = Math.Clamp(value.GetInt32(), 0, 5);
			if (num != overlayLevel)
			{
				_configState.OverlayLevel = num;
				OsdEventLog.Write($"osd level {overlayLevel}->{num} src=rpc");
			}
		}
	}

	private string ResolveOverlayItems(JsonElement payload, string currentItems)
	{
		string text = currentItems;
		if (payload.TryGetProperty("items", out var value))
		{
			string? @string = value.GetString();
			if (@string != null)
			{
				text = NormalizeOverlayCustomItems(@string);
			}
		}
		string? text2 = null;
		JsonElement value2 = default(JsonElement);
		int num;
		if (payload.TryGetProperty("itemId", out var value3) && value3.ValueKind == JsonValueKind.String)
		{
			text2 = value3.GetString();
			if (text2 != null)
			{
				num = (payload.TryGetProperty("itemEnabled", out value2) ? 1 : 0);
				goto IL_006c;
			}
		}
		num = 0;
		goto IL_006c;
		IL_006c:
		bool flag = (byte)num != 0;
		if (flag)
		{
			flag = (int)(value2.ValueKind - 5) <= 1;
		}
		if (flag && text2 != null)
		{
			text = ToggleOverlayItem(text, text2, value2.GetBoolean());
		}
		return text;
	}

	private string ToggleOverlayItem(string items, string rawItem, bool enabled)
	{
		string item = rawItem.Trim();
		if (!Array.Exists(AllowedOverlayItems, (string x) => string.Equals(x, item, StringComparison.OrdinalIgnoreCase)))
		{
			throw new ArgumentException("Unknown overlay item.", "itemId");
		}
		List<string> list = NormalizeOverlayCustomItems(items).Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
		if (enabled)
		{
			if (!list.Contains<string>(item, StringComparer.OrdinalIgnoreCase))
			{
				list.Add(item);
			}
		}
		else
		{
			list.RemoveAll((string x) => string.Equals(x, item, StringComparison.OrdinalIgnoreCase));
		}
		return NormalizeOverlayCustomItems(string.Join(",", list));
	}

	private bool ApplyOverlayAppearance(JsonElement payload)
	{
		bool result = HasOverlayAppearanceKey(payload);
		bool flag;
		if (payload.TryGetProperty("position", out var value))
		{
			string? @string = value.GetString();
			if (@string != null && @string.Length > 0)
			{
				AppSettings configState = _configState;
				switch (@string)
				{
				case "top-left":
				case "top-center":
				case "top-right":
				case "bottom-left":
				case "bottom-center":
				case "bottom-right":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				configState.OverlayPosition = (flag ? @string : "top-center");
			}
		}
		if (payload.TryGetProperty("opacity", out var value2))
		{
			_configState.OverlayOpacity = Math.Clamp(value2.GetDouble(), 0.0, 1.0);
		}
		if (payload.TryGetProperty("bgOpacity", out var value3))
		{
			_configState.OverlayBgOpacity = Math.Clamp(value3.GetDouble(), 0.0, 1.0);
		}
		if (payload.TryGetProperty("bgColor", out var bgColorVal) && bgColorVal.ValueKind == JsonValueKind.String)
		{
			string? rawBg = bgColorVal.GetString();
			if (string.IsNullOrWhiteSpace(rawBg))
			{
				_configState.OverlayBgColor = string.Empty;
			}
			else if (rawBg.Length == 7 && IsHexColor(rawBg))
			{
				_configState.OverlayBgColor = rawBg.ToUpperInvariant();
				if (!payload.TryGetProperty("bgOpacity", out _) && _configState.OverlayBgOpacity <= 0.001)
				{
					_configState.OverlayBgOpacity = 0.65;
				}
			}
		}
		if (payload.TryGetProperty("textColor", out var value4))
		{
			string? string2 = value4.GetString();
			if (string2 != null && string2.Length == 7 && IsHexColor(string2))
			{
				_configState.OverlayTextColor = string2.ToUpperInvariant();
			}
		}
		if (payload.TryGetProperty("textScale", out var value5) && value5.ValueKind == JsonValueKind.Number)
		{
			_configState.OverlayTextScale = Math.Clamp(value5.GetDouble(), 0.8, 1.8);
		}
		if (payload.TryGetProperty("separator", out var value6))
		{
			string? string3 = value6.GetString();
			if (string3 != null && string3.Length > 0)
			{
				AppSettings configState2 = _configState;
				switch (string3)
				{
				case "pipe":
				case "slash":
				case "dot":
				case "dash":
				case "space":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				configState2.OverlaySeparator = (flag ? string3 : "pipe");
			}
		}
		if (payload.TryGetProperty("fontFamily", out var value7))
		{
			string? string4 = value7.GetString();
			if (string4 != null && string4.Length > 0)
			{
				AppSettings configState3 = _configState;
				switch (string4)
				{
				case "default":
				case "mono":
				case "yahei":
				case "hei":
				case "rounded":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				configState3.OverlayFontFamily = (flag ? string4 : "default");
			}
		}
		if (payload.TryGetProperty("colorMode", out var value8) && value8.ValueKind == JsonValueKind.String)
		{
			_configState.OverlayColorMode = RtssOsdFormatter.NormalizeColorMode(value8.GetString());
		}
		flag = payload.TryGetProperty("textShadow", out var value9);
		if (flag)
		{
			flag = (int)(value9.ValueKind - 5) <= 1;
		}
		if (flag)
		{
			_configState.OverlayTextShadow = value9.GetBoolean();
		}
		JsonElement value11;
		if (payload.TryGetProperty("resetItemColors", out var value10) && value10.ValueKind == JsonValueKind.True)
		{
			_configState.OverlayItemColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		}
		else if (payload.TryGetProperty("itemColors", out value11) && value11.ValueKind == JsonValueKind.Object)
		{
			Dictionary<string, string> dictionary = new Dictionary<string, string>(_configState.OverlayItemColors ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
			foreach (JsonProperty prop in value11.EnumerateObject())
			{
				if (Array.Exists(AllowedOverlayItems, (string x) => string.Equals(x, prop.Name, StringComparison.OrdinalIgnoreCase)) && prop.Value.ValueKind == JsonValueKind.String)
				{
					string? string5 = prop.Value.GetString();
					if (string5 != null && string5.Length == 7 && IsHexColor(string5))
					{
						dictionary[prop.Name] = string5.ToUpperInvariant();
					}
				}
			}
			_configState.OverlayItemColors = dictionary;
		}
		if (payload.TryGetProperty("resetItemLabels", out var rLbl) && rLbl.ValueKind == JsonValueKind.True)
		{
			_configState.OverlayItemLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		}
		else if (payload.TryGetProperty("itemLabels", out var lblObj) && lblObj.ValueKind == JsonValueKind.Object)
		{
			var nextLbls = new Dictionary<string, string>(_configState.OverlayItemLabels ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
			foreach (JsonProperty prop in lblObj.EnumerateObject())
			{
				if (!Array.Exists(AllowedOverlayItems, (string x) => string.Equals(x, prop.Name, StringComparison.OrdinalIgnoreCase)) || prop.Value.ValueKind != JsonValueKind.String)
				{
					continue;
				}
				string rawLbl = (prop.Value.GetString() ?? string.Empty).Replace("<", string.Empty).Replace(">", string.Empty);
				rawLbl = new string(rawLbl.Where(c => !char.IsControl(c)).ToArray());
				if (rawLbl.Length == 0)
				{
					nextLbls.Remove(prop.Name);
				}
				else if (string.IsNullOrWhiteSpace(rawLbl))
				{
					nextLbls[prop.Name] = " ";
				}
				else
				{
					string cleaned = rawLbl.Trim();
					if (cleaned.Length > 12) cleaned = cleaned.Substring(0, 12);
					nextLbls[prop.Name] = cleaned;
				}
			}
			_configState.OverlayItemLabels = nextLbls;
		}
		return result;
	}

	private static bool HasOverlayAppearanceKey(JsonElement payload)
	{
		if (!payload.TryGetProperty("bgOpacity", out var value) && !payload.TryGetProperty("bgColor", out value) && !payload.TryGetProperty("textScale", out value) && !payload.TryGetProperty("textColor", out value) && !payload.TryGetProperty("opacity", out value) && !payload.TryGetProperty("fontFamily", out value) && !payload.TryGetProperty("separator", out value) && !payload.TryGetProperty("colorMode", out value) && !payload.TryGetProperty("textShadow", out value) && !payload.TryGetProperty("itemColors", out value) && !payload.TryGetProperty("itemLabels", out value) && !payload.TryGetProperty("resetItemLabels", out value))
		{
			return payload.TryGetProperty("resetItemColors", out value);
		}
		return true;
	}

	private bool ApplyOverlayRenderer(JsonElement payload)
	{
		if (payload.TryGetProperty("renderer", out var value))
		{
			string? @string = value.GetString();
			if (@string != null && @string.Length > 0)
			{
				_configState.OverlayRenderer = RtssOsdFormatter.NormalizeRendererMode(@string);
				return true;
			}
		}
		return false;
	}

	private async Task<RtssEnsureResult?> PrepareRtssForOverlayAsync(JsonElement payload, bool rendererRequested, bool allowRtssInstall = true)
	{
		if (!rendererRequested || (payload.TryGetProperty("autoPrepareRtss", out var value) && !value.GetBoolean()) || !(_configState.OverlayRenderer == "rtss"))
		{
			return null;
		}
		return await _rtssReader.EnsureRtssRunningAsync(allowInstall: allowRtssInstall).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<object> SetRtssFpsLimitAsync(JsonElement payload)
	{
		JsonElement value;
		int num = (payload.TryGetProperty("limit", out value) ? value.GetInt32() : 0);
		int limit = ((num > 0) ? Math.Clamp(num, 15, 300) : 0);
		JsonElement value2;
		bool allowInstall = payload.TryGetProperty("allowInstall", out value2) && value2.GetBoolean();
		long request = Interlocked.Increment(ref _rtssLimitRequest);
		await _rtssLimitGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			if (request != Volatile.Read(ref _rtssLimitRequest))
			{
				return Superseded();
			}
			object? obj = await TryEnsureRtssReadyAsync(limit, allowInstall).ConfigureAwait(continueOnCapturedContext: false);
			if (request != Volatile.Read(ref _rtssLimitRequest))
			{
				return Superseded();
			}
			if (obj != null)
			{
				return obj;
			}
			(bool, int?, string) tuple = _rtssReader.SetGlobalFramerateLimit(limit);
			if (request != Volatile.Read(ref _rtssLimitRequest))
			{
				return Superseded();
			}
			bool flag = tuple.Item1 && tuple.Item2 == limit;
			if (flag)
			{
				_configState.RtssFpsLimit = limit;
				PersistSettingsNow();
			}
			SystemControlState? systemSnapshotLatest = _systemSnapshotLatest;
			if (systemSnapshotLatest != null)
			{
				systemSnapshotLatest.RtssLimitToolRunning = _rtssReader.IsRtssProcessRunning();
				systemSnapshotLatest.RtssFpsLimit = (systemSnapshotLatest.RtssLimitToolRunning ? tuple.Item2 : null);
				BroadcastSystemState(systemSnapshotLatest);
			}
			BroadcastStateSnapshot();
			bool item = tuple.Item1;
			bool rtssInstalled = _rtssReader.IsRtssInstalled();
			bool rtssRunning = _rtssReader.IsRtssRunning();
			int requestedLimit = limit;
			int? item2 = tuple.Item2;
			object obj2;
			if (!tuple.Item1)
			{
				obj2 = (string.IsNullOrWhiteSpace(tuple.Item3) ? "RTSS 未接受写入。" : tuple.Item3);
			}
			else
			{
				int? item3 = tuple.Item2;
				obj2 = ((!item3.HasValue) ? "RTSS 已接收设置，但未读回上限，状态未确认。" : ((!flag) ? $"RTSS 读回 {tuple.Item2} FPS，与请求的 {limit} FPS 不同。" : ((limit > 0) ? $"RTSS 已读回全局上限：{limit} FPS" : "RTSS 已读回不限帧。")));
			}
			return new
			{
				ok = flag,
				accepted = item,
				confirmed = flag,
				rtssInstalled = rtssInstalled,
				rtssRunning = rtssRunning,
				requestedLimit = requestedLimit,
				limit = item2,
				message = (string)obj2
			};
		}
		finally
		{
			_rtssLimitGate.Release();
		}
		object Superseded()
		{
			return new
			{
				ok = false,
				superseded = true,
				requestedLimit = limit,
				message = "已收到更新的限帧请求。"
			};
		}
	}

	private async Task<object?> TryEnsureRtssReadyAsync(int limit, bool allowInstall)
	{
		if (!_rtssReader.IsRtssInstalled(forceProbe: true))
		{
			if (!allowInstall)
			{
				return new
				{
					ok = false,
					rtssInstalled = false,
					rtssRunning = false,
					requestedLimit = limit,
					limit = (int?)null,
					message = "未检测到 RTSS，请先安装或启动 RivaTuner Statistics Server 后使用锁帧。"
				};
			}
			RtssEnsureResult rtssEnsureResult = await _rtssReader.EnsureRtssRunningAsync(allowInstall: true).ConfigureAwait(continueOnCapturedContext: false);
			if (rtssEnsureResult.Running)
			{
				return null;
			}
			BroadcastStateSnapshot();
			return new
			{
				ok = false,
				rtssInstalled = rtssEnsureResult.Installed,
				rtssRunning = rtssEnsureResult.Running,
				requestedLimit = limit,
				limit = (int?)null,
				message = rtssEnsureResult.Message
			};
		}
		if (limit <= 0 || _rtssReader.IsRtssProcessRunning())
		{
			return null;
		}
		RtssEnsureResult rtssEnsureResult2 = await _rtssReader.EnsureRtssRunningAsync(allowInstall: false).ConfigureAwait(continueOnCapturedContext: false);
		if (rtssEnsureResult2.Running || _rtssReader.IsRtssProcessRunning())
		{
			return null;
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = false,
			rtssInstalled = true,
			rtssRunning = false,
			requestedLimit = limit,
			limit = (int?)null,
			message = rtssEnsureResult2.Message
		};
	}

	private object SaveCustomQuickActions(JsonElement payload)
	{
		List<CustomQuickAction> list = ReadCustomQuickActions(payload);
		lock (_saveGate)
		{
			_configState.CustomQuickActions = list;
			PersistSettingsNow();
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			actions = list,
			message = $"已保存 {list.Count} 个自定义快捷程序"
		};
	}

	private static List<CustomQuickAction> ReadCustomQuickActions(JsonElement payload)
	{
		List<CustomQuickAction> list = new List<CustomQuickAction>();
		if (!payload.TryGetProperty("actions", out var value) || value.ValueKind != JsonValueKind.Array)
		{
			return list;
		}
		foreach (JsonElement item in value.EnumerateArray())
		{
			if (list.Count >= MaxCustomQuickActions)
			{
				break;
			}
			CustomQuickAction? customQuickAction = ParseCustomQuickAction(item);
			if (customQuickAction != null)
			{
				list.Add(customQuickAction);
			}
		}
		return list;
	}

	private static CustomQuickAction? ParseCustomQuickAction(JsonElement item)
	{
		string text = ReadActionText(item, "path").Trim('"');
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		string text2 = ResolveCustomActionName(ReadActionText(item, "name"), text);
		if (text2.Length > 18)
		{
			text2 = text2.Substring(0, 18);
		}
		string text3 = ReadActionText(item, "id");
		if (string.IsNullOrWhiteSpace(text3))
		{
			text3 = $"qa_{Guid.NewGuid():N}".Substring(0, 11);
		}
		CustomQuickAction obj = new CustomQuickAction
		{
			Id = text3,
			Name = text2,
			Path = text,
			Arguments = ReadActionText(item, "arguments")
		};
		string text4 = ReadActionText(item, "group");
		obj.Group = ((text4 != null) ? text4.Substring(0, Math.Min(text4.Length, 18)) : string.Empty);
		string text5 = ReadActionText(item, "scene");
		string scene = ((text5 == "dock") ? "dock" : ((!(text5 == "handheld")) ? "all" : "handheld"));
		obj.Scene = scene;
		return obj;
	}

	private static string ReadActionText(JsonElement item, string name)
	{
		if (!item.TryGetProperty(name, out var value))
		{
			return "";
		}
		return (value.GetString() ?? "").Trim();
	}

	private static string ResolveCustomActionName(string requested, string path)
	{
		if (!string.IsNullOrWhiteSpace(requested))
		{
			return requested;
		}
		try
		{
			return Path.GetFileNameWithoutExtension(path);
		}
		catch
		{
			return path;
		}
	}

	private async Task<object> PickCustomActionFileAsync()
	{
		string? text = await _uiThread.InvokeAsync(delegate
		{
			using (QamDialogGuard.BeginScope())
			{
				Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
				{
					Title = "选择要添加到快捷栏的程序或快捷方式",
					Filter = "可执行程序与快捷方式 (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|所有文件 (*.*)|*.*",
					CheckFileExists = true,
					DereferenceLinks = false
				};
				Window? owner = null;
				WindowCollection? windowCollection = System.Windows.Application.Current?.Windows;
				if (windowCollection != null)
				{
					foreach (Window item in windowCollection)
					{
						if (item is QamWindow { IsInteractiveVisible: not false } qamWindow)
						{
							owner = qamWindow;
							break;
						}
						if (item.IsVisible && item.IsActive)
						{
							owner = item;
						}
						else if (owner == null && item.IsVisible)
						{
							owner = item;
						}
					}
				}
				bool flag = owner is QamWindow;
				bool? flag2;
				try
				{
					flag2 = ((owner != null) ? openFileDialog.ShowDialog(owner) : openFileDialog.ShowDialog());
				}
				finally
				{
					if (flag && owner != null)
					{
						owner.Dispatcher.BeginInvoke((Action)delegate
						{
							if (owner.IsVisible)
							{
								owner.Topmost = true;
								owner.Activate();
							}
						});
					}
				}
				return flag2.GetValueOrDefault() ? openFileDialog.FileName : null;
			}
		});
		if (string.IsNullOrWhiteSpace(text))
		{
			return new
			{
				ok = false,
				cancelled = true
			};
		}
		string text2 = Path.GetFileNameWithoutExtension(text);
		if (text2.Length > 18)
		{
			text2 = text2.Substring(0, 18);
		}
		RememberPickedCustomActionPath(text);
		return new
		{
			ok = true,
			path = text,
			suggestedName = text2
		};
	}

	private async Task<object> LaunchCustomActionAsync(JsonElement payload)
	{
		JsonElement value;
		string id = (payload.TryGetProperty("id", out value) ? (value.GetString() ?? "").Trim() : "");
		JsonElement value2;
		bool num = payload.TryGetProperty("fromQam", out value2) && value2.GetBoolean();
		CustomQuickAction? customQuickAction = _configState.CustomQuickActions.FirstOrDefault((CustomQuickAction a) => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
		string targetPath;
		string args;
		if (customQuickAction != null)
		{
			targetPath = customQuickAction.Path;
			args = customQuickAction.Arguments;
		}
		else
		{
			JsonElement value3;
			string text = (payload.TryGetProperty("path", out value3) ? (value3.GetString() ?? "").Trim().Trim('"') : "");
			if (!IsRecentlyPickedCustomActionPath(text))
			{
				throw new UnauthorizedAccessException("只能启动已保存的快捷项，或刚在文件选择框里选中的程序。");
			}
			targetPath = text;
			args = string.Empty;
		}
		string label = customQuickAction?.Name ?? Path.GetFileNameWithoutExtension(targetPath);
		if (string.IsNullOrWhiteSpace(targetPath))
		{
			throw new ArgumentException("未配置目标程序路径。");
		}
		bool isUri = targetPath.Contains("://", StringComparison.Ordinal) || targetPath.StartsWith("ms-", StringComparison.OrdinalIgnoreCase);
		if (!isUri && !File.Exists(targetPath) && !Directory.Exists(targetPath))
		{
			throw new FileNotFoundException("未找到目标程序：" + targetPath, targetPath);
		}
		if (num)
		{
			InvokeUiAction(delegate
			{
				this.RequestHideQam?.Invoke();
			});
			await Task.Delay(90).ConfigureAwait(continueOnCapturedContext: false);
		}
		ProcessStartInfo processStartInfo = new ProcessStartInfo
		{
			FileName = targetPath,
			Arguments = args,
			UseShellExecute = true
		};
		if (!isUri && File.Exists(targetPath))
		{
			string? directoryName = Path.GetDirectoryName(targetPath);
			if (!string.IsNullOrWhiteSpace(directoryName) && Directory.Exists(directoryName))
			{
				processStartInfo.WorkingDirectory = directoryName;
			}
		}
		Process.Start(processStartInfo);
		return new
		{
			ok = true,
			message = "已启动「" + label + "」"
		};
	}

	private async Task<object> EnsureRtssReadyAsync()
	{
		RtssEnsureResult rtssEnsureResult = await _rtssReader.EnsureRtssRunningAsync(allowInstall: true).ConfigureAwait(continueOnCapturedContext: false);
		this.OverlayHudUpdated?.Invoke();
		BroadcastStateSnapshot();
		return new
		{
			ok = rtssEnsureResult.Running,
			rtssRunning = rtssEnsureResult.Running,
			rtssInstalled = rtssEnsureResult.Installed,
			launched = rtssEnsureResult.Launched,
			installedNow = rtssEnsureResult.InstalledNow,
			message = rtssEnsureResult.Message,
			activeOverlayBackend = ActiveOverlayBackend
		};
	}

	private object SetGamepadMouseMode(JsonElement payload)
	{
		bool boolean = payload.GetProperty("enabled").GetBoolean();
		_configState.GamepadMouseModeEnabled = boolean;
		PersistSettingsNow();
		_inputHubService.GamepadMouseModeEnabled = boolean;
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			enabled = boolean
		};
	}

	private object SaveGamepadKeymap(JsonElement payload)
	{
		GamepadKeymapConfig next = GamepadKeymapConfig.Normalize(_configState.GamepadKeymap);
		if (payload.ValueKind == JsonValueKind.Object)
		{
			if (payload.TryGetProperty("applyPreset", out JsonElement presetEl) && presetEl.ValueKind == JsonValueKind.String)
			{
				string preset = (presetEl.GetString() ?? "wasd_fps").Trim().ToLowerInvariant();
				if (preset == "default")
				{
					next = new GamepadKeymapConfig();
				}
				else
				{
					next.ActivePreset = preset;
					next.Bindings = GamepadKeymapConfig.CreatePresetBindings(preset);
					if (preset == "wasd_only")
					{
						next.LeftStickMode = "keys";
						next.RightStickMode = "off";
					}
					else if (preset == "wasd_fps")
					{
						next.LeftStickMode = "keys";
						next.RightStickMode = "mouse";
					}
					else if (preset == "arrows_retro")
					{
						next.LeftStickMode = "keys";
						next.RightStickMode = "off";
					}
					else if (preset == "empty" || preset == "clear")
					{
						next.ActivePreset = "empty";
					}
				}
			}
			if (payload.TryGetProperty("resetDefault", out JsonElement rdEl) && rdEl.ValueKind == JsonValueKind.True)
			{
				next = new GamepadKeymapConfig();
			}
			if (payload.TryGetProperty("enabled", out JsonElement enEl) && (enEl.ValueKind == JsonValueKind.True || enEl.ValueKind == JsonValueKind.False))
			{
				next.Enabled = enEl.GetBoolean();
			}
			if (payload.TryGetProperty("activePreset", out JsonElement apEl) && apEl.ValueKind == JsonValueKind.String)
			{
				next.ActivePreset = apEl.GetString() ?? "custom";
			}
			if (payload.TryGetProperty("leftStickMode", out JsonElement lsEl) && lsEl.ValueKind == JsonValueKind.String)
			{
				next.LeftStickMode = GamepadKeymapConfig.NormalizeStickMode(lsEl.GetString(), next.LeftStickMode);
			}
			if (payload.TryGetProperty("rightStickMode", out JsonElement rsEl) && rsEl.ValueKind == JsonValueKind.String)
			{
				next.RightStickMode = GamepadKeymapConfig.NormalizeStickMode(rsEl.GetString(), next.RightStickMode);
			}
			if (payload.TryGetProperty("stickDeadzonePercent", out JsonElement dzEl) && dzEl.TryGetInt32(out int dz))
			{
				next.StickDeadzonePercent = dz;
			}
			if (payload.TryGetProperty("mouseSensitivity", out JsonElement msEl) && msEl.TryGetInt32(out int ms))
			{
				next.MouseSensitivity = ms;
			}
			if (payload.TryGetProperty("bindings", out JsonElement bindEl) && bindEl.ValueKind == JsonValueKind.Object)
			{
				next.Bindings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
				foreach (JsonProperty prop in bindEl.EnumerateObject())
				{
					if (prop.Value.ValueKind == JsonValueKind.String)
					{
						next.Bindings[prop.Name] = GamepadKeymapConfig.NormalizeToken(prop.Value.GetString());
					}
				}
			}
		}
		_configState.GamepadKeymap = GamepadKeymapConfig.Normalize(next);
		PersistSettingsNow();
		_inputHubService.UpdateSettings(_configState);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			gamepadKeymap = _configState.GamepadKeymap
		};
	}

	private async Task<object> InstallHardwareServiceAsync()
	{
		await RunHardwareServiceInstallerAsync().ConfigureAwait(continueOnCapturedContext: false);
		await Task.Delay(350).ConfigureAwait(continueOnCapturedContext: false);
		SystemControlState systemControlState = _systemController.GetState(includeHardwareRefresh: true);
		if (IsPowerChannelReady(systemControlState))
		{
			systemControlState = PushPowerAfterHardwareInstall(systemControlState);
		}
		BroadcastSystemState(systemControlState);
		BroadcastStateSnapshot();
		string smuChannel = systemControlState.HardwareService.SmuChannel ?? string.Empty;
		return new
		{
			ok = systemControlState.HardwareService.SmuReady,
			smuReady = systemControlState.HardwareService.SmuReady,
			smuChannel = smuChannel,
			cpuVendor = systemControlState.HardwareService.CpuVendor,
			systemControl = systemControlState,
			message = DescribeHardwareServiceState(systemControlState)
		};
	}

	private static async Task RunHardwareServiceInstallerAsync()
	{
		string fileName = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前 MaxTool.exe 路径。");
		ProcessStartInfo startInfo = new ProcessStartInfo
		{
			FileName = fileName,
			Arguments = "--install-hw-service",
			UseShellExecute = true,
			Verb = "runas",
			WindowStyle = ProcessWindowStyle.Hidden
		};
		try
		{
			using Process proc = Process.Start(startInfo) ?? throw new InvalidOperationException("无法拉起管理员安装进程。");
			await proc.WaitForExitAsync().ConfigureAwait(continueOnCapturedContext: false);
			if (proc.ExitCode != 0)
			{
				throw new InvalidOperationException($"注册 MaxToolHardwareSvc 失败（退出码 {proc.ExitCode}）。请确认已安装 PawnIO 驱动或杀毒软件未拦截服务注册。");
			}
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			throw new InvalidOperationException("已取消管理员授权，将继续以普通用户态模式运行。");
		}
	}

	private static bool IsPowerChannelReady(SystemControlState sys)
	{
		string smuChannel = sys.HardwareService.SmuChannel;
		if (sys.HardwareService.ServiceRunning)
		{
			if (!string.Equals(smuChannel, "amd-smu", StringComparison.OrdinalIgnoreCase))
			{
				return string.Equals(smuChannel, "intel-msr", StringComparison.OrdinalIgnoreCase);
			}
			return true;
		}
		return false;
	}

	private SystemControlState PushPowerAfterHardwareInstall(SystemControlState sys)
	{
		PowerWriteScope decision = PowerScope(sys);
		_systemSnapshotLatest = sys;
		TdpPowerTarget target = TdpLockPolicy.ResolveEffectiveTarget(_configState, _activeRuntimeGame, decision.OnAc.GetValueOrDefault());
		if (decision.OnAc.HasValue && TrySetTdp(target, decision))
		{
			_tdpReconciler.RecordApplied(DateTime.UtcNow, target);
		}
		FanCurveProfile fanCurveProfile = FanCurveEvaluator.ResolveActiveCurve(_configState.FanCurves, _configState.ActiveFanCurveId);
		_systemController.HardwareClient.SetFan(_configState.FanMode, _configState.ManualFanPercent, SafeFanTemp(sys.CpuTempC, sys.GpuTempC), fanCurveProfile.Points, _configState.FanRiseDelaySeconds, _configState.ExternalFanControl, _configState.ExternalFanMode, _configState.ExternalFanPercent);
		return _systemController.GetState(includeHardwareRefresh: true);
	}

	private static string DescribeHardwareServiceState(SystemControlState sys)
	{
		string text = sys.HardwareService.SmuChannel ?? string.Empty;
		string text2 = (string.IsNullOrWhiteSpace(sys.HardwareService.CpuVendor) ? "非 AMD" : sys.HardwareService.CpuVendor);
		if (sys.HardwareService.SmuReady)
		{
			if (!(text == "intel-msr"))
			{
				return "已成功启用 MaxTool 底层硬件服务（后续免 UAC 直控 TDP 与风扇）";
			}
			return "已成功启用 MaxTool Intel MSR 底层功耗控制";
		}
		bool flag;
		switch (text)
		{
		case "intel-msr":
			return $"当前是 {text2} 平台：Intel MSR 通道未就绪（{sys.HardwareService.LastError}），请确认已安装 PawnIO 驱动；其余功能正常。";
		case "none":
		case "unknown":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			return "当前平台（" + text2 + "）不支持硬件直控，硬件写操作为只读；其余功能正常。";
		}
		return "服务已启动但底层驱动未就绪：" + sys.HardwareService.LastError;
	}

	private async Task<object> ToggleGpdServiceAsync(JsonElement payload)
	{
		bool paused = payload.GetProperty("paused").GetBoolean();
		if (_systemController.HardwareClient.GetStatus(forceRefresh: true).ServiceRunning)
		{
			var (flag, text, hardwareService) = _systemController.HardwareClient.SetGpdServicePaused(paused);
			if (!flag)
			{
				throw new InvalidOperationException(string.IsNullOrWhiteSpace(text) ? "切换 GPDToolService 失败" : text);
			}
			SystemControlState state = _systemController.GetState(includeHardwareRefresh: true);
			BroadcastSystemState(state);
			BroadcastStateSnapshot();
			return new
			{
				ok = true,
				paused = paused,
				hardwareService = hardwareService,
				message = (paused ? "已暂停 GPDToolService（避免冲突）" : "已恢复运行 GPDToolService")
			};
		}
		string exePath = Environment.ProcessPath ?? throw new InvalidOperationException("找不到主程序路径");
		await RequestGpdServiceToggleAsync(paused, exePath).ConfigureAwait(continueOnCapturedContext: false);
		SystemControlState state2 = _systemController.GetState(includeHardwareRefresh: true);
		BroadcastSystemState(state2);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			paused = paused,
			systemControl = state2,
			message = (paused ? "已暂停 GPDToolService" : "已恢复运行 GPDToolService")
		};
	}

	private static async Task RequestGpdServiceToggleAsync(bool paused, string exePath)
	{
		ProcessStartInfo startInfo = new ProcessStartInfo
		{
			FileName = exePath,
			Arguments = (paused ? "--pause-gpd-service" : "--resume-gpd-service"),
			UseShellExecute = true,
			Verb = "runas",
			WindowStyle = ProcessWindowStyle.Hidden
		};
		try
		{
			using Process proc = Process.Start(startInfo) ?? throw new InvalidOperationException("无法请求管理员权限。");
			await proc.WaitForExitAsync().ConfigureAwait(continueOnCapturedContext: false);
			if (proc.ExitCode != 0)
			{
				throw new InvalidOperationException($"切换 GPDToolService 失败 (退出码 {proc.ExitCode})");
			}
		}
		catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
		{
			throw new InvalidOperationException("用户已取消管理员授权。");
		}
	}

	private async Task<object> RunToolboxActionAsync(JsonElement payload)
	{
		string action = payload.GetProperty("action").GetString() ?? "";
		if (string.Equals(action, "kill_game", StringComparison.OrdinalIgnoreCase))
		{
			return new
			{
				ok = false,
				message = "关闭游戏需要重新确认当前具体游戏。请刷新界面后重试。"
			};
		}
		JsonElement value;
		int pid = (payload.TryGetProperty("pid", out value) ? value.GetInt32() : 0);
		JsonElement value2;
		bool fromQam = payload.TryGetProperty("fromQam", out value2) && value2.GetBoolean();
		if (pid <= 0)
		{
			GameEntry? activeRuntimeGame = _activeRuntimeGame;
			if (activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning)
			{
				pid = activeRuntimeGame.RunningPid.GetValueOrDefault();
			}
		}
		string? gameName = _activeRuntimeGame?.Title;
		GameEntry? activeRuntimeGame2 = _activeRuntimeGame;
		int num;
		if (activeRuntimeGame2 != null)
		{
			AntiCheatInfo antiCheat = activeRuntimeGame2.AntiCheat;
			num = ((antiCheat != null && antiCheat.RiskLevel == AntiCheatRiskLevel.HighRisk) ? 1 : 0);
		}
		else
		{
			num = 0;
		}
		bool hasAntiCheat = (byte)num != 0;
		if (action == "toggle_fridge")
		{
			int? num2 = FrozenFallbackPid();
			if (num2.HasValue)
			{
				int frozenPid = num2.GetValueOrDefault();
				if (pid <= 0 || pid == frozenPid || _toolbox.IsPidFrozen(frozenPid))
				{
					pid = frozenPid;
					gameName = _toolbox.GetFrozenGames().FirstOrDefault((FrozenGameRecord f) => f.Pid == frozenPid)?.GameName;
					hasAntiCheat = false;
				}
			}
		}
		bool? forceCloseOsk = ((action == "osk") ? new bool?(HandheldToolboxService.ShouldCloseOnUiClick()) : null);
		await HideQamBeforeToolboxActionAsync(fromQam, action).ConfigureAwait(continueOnCapturedContext: false);
		if (string.Equals(action, "lock_screen", StringComparison.OrdinalIgnoreCase))
		{
			bool locked = LockWorkStationNative();
			return new
			{
				ok = locked,
				message = locked ? "已锁定 Windows 屏幕" : "锁屏请求未生效",
				frozenGames = _toolbox.GetFrozenGames()
			};
		}
		if (string.Equals(action, "taskmgr", StringComparison.OrdinalIgnoreCase))
		{
			await OpenOrFocusTaskManagerAsync(toggleIfForeground: false, toggleIfOpen: true).ConfigureAwait(continueOnCapturedContext: false);
			bool tmOpenNow = _taskMgrForm != null && !_taskMgrForm.IsDisposed && _taskMgrForm.Visible;
			return new
			{
				ok = true,
				open = tmOpenNow,
				message = tmOpenNow ? "已打开 MaxTool 任务管理" : "已收起 MaxTool 任务管理",
				frozenGames = _toolbox.GetFrozenGames()
			};
		}
		string message = await Task.Run(() => _toolbox.ExecuteAction(action, pid, gameName, hasAntiCheat, _configState.PreferredOskMode, action == "osk", forceCloseOsk)).ConfigureAwait(continueOnCapturedContext: false);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			message = message,
			frozenGames = _toolbox.GetFrozenGames()
		};
	}

	[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true, EntryPoint = "LockWorkStation")]
	private static extern bool LockWorkStationNative();

	private int? FrozenFallbackPid()
	{
		return _toolbox.GetFrozenGames().FirstOrDefault()?.Pid;
	}

	private async Task HideQamBeforeToolboxActionAsync(bool fromQam, string action)
	{
		bool flag = !fromQam;
		if (!flag)
		{
			bool flag2;
			switch (action)
			{
			case "show_desktop":
			case "task_view":
			case "screenshot":
			case "taskmgr":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = !flag2;
		}
		if (!flag)
		{
			InvokeUiAction(delegate
			{
				this.RequestHideQam?.Invoke();
			});
			await Task.Delay(95).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	private static List<ushort>? ParseComboCodes(JsonElement payload, string propName)
	{
		if (!payload.TryGetProperty(propName, out var value) || value.ValueKind != JsonValueKind.Array)
		{
			return null;
		}
		List<ushort> list = new List<ushort>();
		foreach (JsonElement item in value.EnumerateArray())
		{
			if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var value2) && value2 > 0 && value2 <= 65535)
			{
				list.Add((ushort)value2);
			}
		}
		if (list.Count <= 0)
		{
			return null;
		}
		return list;
	}

	private static List<ushort> CollectAssignedBackButtonFnCodes(GpdControllerConfig? cfg)
	{
		HashSet<ushort> hashSet = new HashSet<ushort>();
		if (cfg == null || !cfg.Connected)
		{
			return new List<ushort>();
		}
		List<ushort> l4ComboCodes = cfg.L4ComboCodes;
		if (l4ComboCodes != null && l4ComboCodes.Count >= 2)
		{
			foreach (ushort l4ComboCode in cfg.L4ComboCodes)
			{
				AddIfFn(hashSet, l4ComboCode);
			}
		}
		else if (cfg.L4Slots > 0 && cfg.L4KeyCode != 0)
		{
			AddIfFn(hashSet, cfg.L4KeyCode);
		}
		l4ComboCodes = cfg.R4ComboCodes;
		if (l4ComboCodes != null && l4ComboCodes.Count >= 2)
		{
			foreach (ushort r4ComboCode in cfg.R4ComboCodes)
			{
				AddIfFn(hashSet, r4ComboCode);
			}
		}
		else if (cfg.R4Slots > 0 && cfg.R4KeyCode != 0)
		{
			AddIfFn(hashSet, cfg.R4KeyCode);
		}
		return hashSet.ToList();
		static void AddIfFn(HashSet<ushort> dst, ushort code)
		{
			if (code >= 104 && code <= 107)
			{
				dst.Add(code);
			}
		}
	}

	private async Task<GpdControllerConfig> ReadGpdControllerAsync(JsonElement payload)
	{
		JsonElement value;
		bool force = payload.TryGetProperty("forceRefresh", out value) && value.GetBoolean();
		GpdControllerConfig gpdControllerConfig = await Task.Run(() => _gpdController.ReadConfig(force)).ConfigureAwait(continueOnCapturedContext: false);
		if (gpdControllerConfig.Connected)
		{
			SyncInputHubWithGpdConfig(gpdControllerConfig);
		}
		return gpdControllerConfig;
	}

	private async Task<GpdControllerConfig> SaveGpdControllerAsync(JsonElement payload)
	{
		JsonElement value;
		JsonElement value2;
		JsonElement value3;
		JsonElement value4;
		JsonElement value5;
		GpdControllerUpdateRequest req = new GpdControllerUpdateRequest
		{
			L4SingleHidCode = ((payload.TryGetProperty("l4Key", out value) && value.ValueKind == JsonValueKind.Number) ? new int?(value.GetInt32()) : null),
			R4SingleHidCode = ((payload.TryGetProperty("r4Key", out value2) && value2.ValueKind == JsonValueKind.Number) ? new int?(value2.GetInt32()) : null),
			L4ComboCodes = ParseComboCodes(payload, "l4Combo"),
			R4ComboCodes = ParseComboCodes(payload, "r4Combo"),
			RumbleLevel = ((!payload.TryGetProperty("rumble", out value3)) ? 1 : Math.Clamp(value3.GetInt32(), 0, 2)),
			LeftDeadzone = (payload.TryGetProperty("leftDeadzone", out value4) ? Math.Clamp(value4.GetInt32(), -10, 10) : 0),
			RightDeadzone = (payload.TryGetProperty("rightDeadzone", out value5) ? Math.Clamp(value5.GetInt32(), -10, 10) : 0)
		};
		GpdControllerConfig gpdControllerConfig = await Task.Run(() => _gpdController.WriteConfig(req)).ConfigureAwait(continueOnCapturedContext: false);
		List<ushort> list = CollectAssignedBackButtonFnCodes(gpdControllerConfig);
		_configState.EnableBackButtonHotkeys = list.Count > 0;
		_configState.BackButtonHotkeysSchemaVersion = 1;
		PersistSettingsNow();
		SyncInputHubWithGpdConfig(gpdControllerConfig);
		_inputHubService.UpdateSettings(_configState);
		SyncGyroEffectiveProfile(_activeRuntimeGame);
		BroadcastStateSnapshot();
		return gpdControllerConfig;
	}

	private object SaveGamePerfProfile(JsonElement payload, string mode)
	{
		string targetGame = payload.GetProperty("gameId").GetString() ?? string.Empty;
		if (string.IsNullOrWhiteSpace(targetGame))
		{
			throw new ArgumentException("缺少游戏 ID");
		}
		Func<bool>? func = null;
		if (string.Equals(mode, "qam", StringComparison.OrdinalIgnoreCase))
		{
			GameActivitySnapshot activity = _runningTracker.Activity;
			if (!payload.TryGetProperty("expectedGeneration", out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var generation) || generation <= 0 || activity.Generation != generation || activity.State != GameActivityState.Verified || ReadPayloadInt(payload, "expectedPid") != activity.ProcessId || !string.Equals(activity.GameId, targetGame, StringComparison.OrdinalIgnoreCase))
			{
				return new
				{
					ok = false,
					message = "侧栏的游戏身份已经过期，未修改专属档。"
				};
			}
			func = delegate
			{
				if (_runningTracker.Activity.Generation == generation)
				{
					GameEntry? gameEntry = VerifiedGameForWrite(_activeRuntimeGame);
					if (gameEntry != null && gameEntry.RunningPid == activity.ProcessId && string.Equals(gameEntry.Id, targetGame, StringComparison.OrdinalIgnoreCase))
					{
						return _runningTracker.IsActivityCurrent(activity);
					}
				}
				return false;
			};
			if (!func())
			{
				return new
				{
					ok = false,
					message = "无法核实侧栏对应的当前游戏，没有修改专属档。"
				};
			}
		}
		GamePerformanceProfile? gamePerformanceProfile = StoreGameProfile(targetGame, payload, func);
		if (gamePerformanceProfile == null)
		{
			return new
			{
				ok = false,
				message = "等待保存时游戏实例已变，没有修改专属档。"
			};
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			profile = gamePerformanceProfile
		};
	}

	private GamePerformanceProfile? StoreGameProfile(string targetGame, JsonElement payload, Func<bool>? verifyQamInstance = null)
	{
		lock (_saveGate)
		{
			_configState.PerGameProfiles.TryGetValue(targetGame, out GamePerformanceProfile? value);
			GamePerformanceProfile gamePerformanceProfile = BuildPerGameProfile(targetGame, payload, value);
			if (verifyQamInstance != null && !verifyQamInstance())
			{
				return null;
			}
			_configState.PerGameProfiles[targetGame] = gamePerformanceProfile;
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				if (value == null)
				{
					_configState.PerGameProfiles.Remove(targetGame);
				}
				else
				{
					_configState.PerGameProfiles[targetGame] = value;
				}
				throw;
			}
			return gamePerformanceProfile;
		}
	}

	private GamePerformanceProfile BuildPerGameProfile(string gameId, JsonElement payload, GamePerformanceProfile? previous)
	{
		GamePerformanceProfile obj = new GamePerformanceProfile
		{
			GameId = gameId,
			GameName = (ReadPayloadText(payload, "gameName") ?? previous?.GameName ?? gameId),
			Enabled = (ReadPayloadBool(payload, "enabled") ?? previous?.Enabled ?? false)
		};
		int? num = ReadPayloadInt(payload, "tdpWatts");
		int tdpWatts;
		if (!num.HasValue)
		{
			tdpWatts = previous?.TdpWatts ?? 0;
		}
		else
		{
			int valueOrDefault = num.GetValueOrDefault();
			tdpWatts = ((valueOrDefault > 0) ? Math.Clamp(valueOrDefault, 3, 120) : 0);
		}
		obj.TdpWatts = tdpWatts;
		obj.RefreshRateHz = ReadPayloadInt(payload, "refreshRateHz") ?? previous?.RefreshRateHz ?? 0;
		obj.CpuMaxFreqMhz = ReadPayloadCpuCap(payload, previous);
		obj.GyroModeOverride = ReadPayloadGyroMode(payload, previous);
		obj.GyroSensitivityScale = ReadPayloadGyroScale(payload, previous);
		return obj;
	}

	private static string? ReadPayloadText(JsonElement payload, string name)
	{
		if (!payload.TryGetProperty(name, out var value))
		{
			return null;
		}
		return value.GetString();
	}

	private static bool? ReadPayloadBool(JsonElement payload, string name)
	{
		if (!payload.TryGetProperty(name, out var value))
		{
			return null;
		}
		return value.GetBoolean();
	}

	private static int? ReadPayloadInt(JsonElement payload, string name)
	{
		if (!payload.TryGetProperty(name, out var value))
		{
			return null;
		}
		return value.GetInt32();
	}

	private static int ReadPayloadCpuCap(JsonElement payload, GamePerformanceProfile? previous)
	{
		if (!payload.TryGetProperty("cpuMaxFreqMhz", out var value))
		{
			return previous?.CpuMaxFreqMhz ?? 0;
		}
		int @int = value.GetInt32();
		if (@int > 0)
		{
			return Math.Clamp(@int, 1600, 5500);
		}
		return 0;
	}

	private static string ReadPayloadGyroMode(JsonElement payload, GamePerformanceProfile? previous)
	{
		JsonElement value;
		return GyroSignalProcessor.NormalizeModeOverride((payload.TryGetProperty("gyroModeOverride", out value) && value.ValueKind == JsonValueKind.String) ? value.GetString() : previous?.GyroModeOverride);
	}

	private static double ReadPayloadGyroScale(JsonElement payload, GamePerformanceProfile? previous)
	{
		if (payload.TryGetProperty("gyroSensitivityScale", out var value) && value.ValueKind == JsonValueKind.Number)
		{
			return Math.Clamp(value.GetDouble(), 0.3, 2.5);
		}
		if (previous == null || !(previous.GyroSensitivityScale > 0.0))
		{
			return 1.0;
		}
		return Math.Clamp(previous.GyroSensitivityScale, 0.3, 2.5);
	}

	private void SyncGyroEffectiveProfile(GameEntry? running)
	{
		AppSettings configState = _configState;
		if (configState.Gyro == null)
		{
			GyroSettings gyroSettings2 = (configState.Gyro = new GyroSettings());
		}
		GamePerformanceProfile? value = null;
		GameEntry? gameEntry = VerifiedGameForWrite(running);
		if (gameEntry != null)
		{
			_configState.PerGameProfiles.TryGetValue(gameEntry.Id, out value);
		}
		bool hasGameProfileOverride = value != null && value.Enabled && (!string.IsNullOrEmpty(GyroSignalProcessor.NormalizeModeOverride(value.GyroModeOverride)) || Math.Abs(((value.GyroSensitivityScale <= 0.0) ? 1.0 : value.GyroSensitivityScale) - 1.0) > 0.001);
		GyroSettings effectiveSettings = GyroSignalProcessor.ResolveEffectiveSettings(_configState.Gyro, value);
		_gyroService.UpdateEffectiveSettings(IsModuleDisabled("gamepad") ? new GyroSettings { Mode = "off" } : effectiveSettings, hasGameProfileOverride && !IsModuleDisabled("gamepad"));
	}

	private object UpdateGyroSettings(JsonElement payload)
	{
		AppSettings configState = _configState;
		GyroSettings gyroSettings2 = configState.Gyro ?? (configState.Gyro = new GyroSettings());
		ApplyGyroMode(payload, gyroSettings2);
		gyroSettings2.TriggerBehavior = ReadTextProp(payload, "triggerBehavior") ?? gyroSettings2.TriggerBehavior;
		gyroSettings2.AimOutputTarget = ReadTextProp(payload, "aimOutputTarget") ?? gyroSettings2.AimOutputTarget;
		gyroSettings2.Activation = ReadTextProp(payload, "activation") ?? gyroSettings2.Activation;
		gyroSettings2.HorizontalAxis = ReadTextProp(payload, "horizontalAxis") ?? gyroSettings2.HorizontalAxis;
		gyroSettings2.GainButton = ReadTextProp(payload, "gainButton") ?? gyroSettings2.GainButton;
		gyroSettings2.SensitivityX = ReadDoubleProp(payload, "sensitivityX") ?? gyroSettings2.SensitivityX;
		gyroSettings2.SensitivityY = ReadDoubleProp(payload, "sensitivityY") ?? gyroSettings2.SensitivityY;
		gyroSettings2.DeadzoneDegPerSec = ReadDoubleProp(payload, "deadzoneDegPerSec") ?? gyroSettings2.DeadzoneDegPerSec;
		gyroSettings2.StickAntiDeadzone = ReadDoubleProp(payload, "stickAntiDeadzone") ?? gyroSettings2.StickAntiDeadzone;
		gyroSettings2.Smoothing = ReadDoubleProp(payload, "smoothing") ?? gyroSettings2.Smoothing;
		gyroSettings2.OneEuroMinCutoff = ReadDoubleProp(payload, "oneEuroMinCutoff") ?? gyroSettings2.OneEuroMinCutoff;
		gyroSettings2.OneEuroBeta = ReadDoubleProp(payload, "oneEuroBeta") ?? gyroSettings2.OneEuroBeta;
		gyroSettings2.GainMultiplier = ReadDoubleProp(payload, "gainMultiplier") ?? gyroSettings2.GainMultiplier;
		gyroSettings2.BiasX = ReadDoubleProp(payload, "biasX") ?? gyroSettings2.BiasX;
		gyroSettings2.BiasY = ReadDoubleProp(payload, "biasY") ?? gyroSettings2.BiasY;
		gyroSettings2.BiasZ = ReadDoubleProp(payload, "biasZ") ?? gyroSettings2.BiasZ;
		gyroSettings2.DsuPort = ReadIntProp(payload, "dsuPort") ?? gyroSettings2.DsuPort;
		gyroSettings2.StickPassthrough = ReadSwitchProp(payload, "stickPassthrough") ?? gyroSettings2.StickPassthrough;
		gyroSettings2.UseOneEuroFilter = ReadSwitchProp(payload, "useOneEuroFilter") ?? gyroSettings2.UseOneEuroFilter;
		gyroSettings2.InvertX = ReadSwitchProp(payload, "invertX") ?? gyroSettings2.InvertX;
		gyroSettings2.InvertY = ReadSwitchProp(payload, "invertY") ?? gyroSettings2.InvertY;
		gyroSettings2.SwapXY = ReadSwitchProp(payload, "swapXY") ?? gyroSettings2.SwapXY;
		GyroSignalProcessor.NormalizeSettings(gyroSettings2);
		if (payload.TryGetProperty("deferSave", out var value) && value.GetBoolean())
		{
			ScheduleSaveSettings();
		}
		else
		{
			PersistSettingsNow();
		}
		SyncGyroEffectiveProfile(_activeRuntimeGame);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			gyro = gyroSettings2,
			gyroStatus = _gyroService.GetStatus()
		};
	}

	private static void ApplyGyroMode(JsonElement payload, GyroSettings gyro)
	{
		string? text = ReadTextProp(payload, "mode");
		if (text != null)
		{
			gyro.Mode = text;
		}
		bool? flag = ReadSwitchProp(payload, "mouseEnabled");
		bool? flag2 = ReadSwitchProp(payload, "dsuEnabled");
		if (flag.HasValue || flag2.HasValue)
		{
			(bool MouseEnabled, bool DsuEnabled) tuple = GyroSignalProcessor.SplitMode(gyro.Mode);
			bool item = tuple.MouseEnabled;
			bool item2 = tuple.DsuEnabled;
			gyro.Mode = GyroSignalProcessor.ComposeMode(flag.GetValueOrDefault(item), flag2.GetValueOrDefault(item2));
		}
	}

	private static string? ReadTextProp(JsonElement payload, string key)
	{
		if (!payload.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String)
		{
			return null;
		}
		return value.GetString();
	}

	private static double? ReadDoubleProp(JsonElement payload, string key)
	{
		if (!payload.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.Number)
		{
			return null;
		}
		return value.GetDouble();
	}

	private async Task<object> CalibrateGyroAsync()
	{
		GyroCalibrationResult gyroCalibrationResult = await _gyroService.CalibrateAsync().ConfigureAwait(continueOnCapturedContext: false);
		AppSettings configState = _configState;
		if (configState.Gyro == null)
		{
			configState.Gyro = new GyroSettings();
		}
		_configState.Gyro.BiasX = gyroCalibrationResult.BiasX;
		_configState.Gyro.BiasY = gyroCalibrationResult.BiasY;
		_configState.Gyro.BiasZ = gyroCalibrationResult.BiasZ;
		PersistSettingsNow();
		SyncGyroEffectiveProfile(_activeRuntimeGame);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			biasX = gyroCalibrationResult.BiasX,
			biasY = gyroCalibrationResult.BiasY,
			biasZ = gyroCalibrationResult.BiasZ,
			sampleCount = gyroCalibrationResult.SampleCount,
			gyroStatus = _gyroService.GetStatus(),
			message = $"陀螺仪零漂校准完成（采样 {gyroCalibrationResult.SampleCount} 帧 · 已持久化）"
		};
	}

	private object RefreshViGEmStatus()
	{
		_gyroService.RefreshVirtualGamepadDriverStatus();
		_virtualControllerService.ApplySettings(_configState);
		BroadcastStateSnapshot();
		GyroStatusSnapshot status = _gyroService.GetStatus();
		VirtualControllerStatusDto status2 = _virtualControllerService.GetStatus();
		return new
		{
			ok = true,
			gyroStatus = status,
			virtualControllerStatus = status2,
			message = ((!status.ViGEmInstalled) ? "尚未检测到 ViGEmBus 驱动，请先完成安装" : ((status2.Connected || status.ViGEmConnected) ? "ViGEmBus 虚拟手柄驱动已就绪并连接" : "已检测到 ViGEmBus 虚拟手柄驱动"))
		};
	}

	private async Task<object> InstallHidHideAsync()
	{
		if (ViGEmVirtualGamepad.IsHidHideInstalled())
		{
			return OpenHidHideClient();
		}
		string path = UpdateCachePaths.ResolveUpdateCacheDirectory();
		string installerPath = Path.Combine(path, "HidHide_1.5.230_x64.exe");
		string tmpPath = installerPath + ".part";
		try
		{
			if (!File.Exists(installerPath) || new FileInfo(installerPath).Length < 524288)
			{
				using HttpClient http = new HttpClient
				{
					Timeout = TimeSpan.FromSeconds(75.0)
				};
				http.DefaultRequestHeaders.UserAgent.ParseAdd("MaxTool/0.7.2");
				IReadOnlyList<string> readOnlyList = GitHubMirrorHelper.BuildDownloadCandidateUrls("https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe", _configState.PluginDownloadMirrorPrefix);
				bool downloaded = false;
				foreach (string item in readOnlyList)
				{
					try
					{
						using (HttpResponseMessage resp = await http.GetAsync(item, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(continueOnCapturedContext: false))
						{
							resp.EnsureSuccessStatusCode();
							Stream src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(continueOnCapturedContext: false);
							try
							{
								FileStream dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None);
								try
								{
									await src.CopyToAsync(dst).ConfigureAwait(continueOnCapturedContext: false);
								}
								finally
								{
									if (dst != null)
									{
										await dst.DisposeAsync();
									}
								}
							}
							finally
							{
								if (src != null)
								{
									await src.DisposeAsync();
								}
							}
							if (new FileInfo(tmpPath).Length >= 524288)
							{
								File.Move(tmpPath, installerPath, overwrite: true);
								downloaded = true;
								break;
							}
						}
						continue;
					}
					catch
					{
						try
						{
							if (File.Exists(tmpPath))
							{
								File.Delete(tmpPath);
							}
						}
						catch
						{
						}
						continue;
					}
				}
				if (!downloaded)
				{
					return OpenHidHideClient();
				}
			}
			Process.Start(new ProcessStartInfo
			{
				FileName = installerPath,
				UseShellExecute = true
			});
			return new
			{
				ok = true,
				message = "已启动 HidHide 官方安装向导；安装完成重启后即可自动隐藏原手柄防双输入"
			};
		}
		catch
		{
			return OpenHidHideClient();
		}
	}

	private async Task<object> InstallViGEmBusAsync()
	{
		string path = UpdateCachePaths.ResolveUpdateCacheDirectory();
		string installerPath = Path.Combine(path, "ViGEmBus_1.22.0_x64_x86_arm64.exe");
		if (!IsUsableInstallerFile(installerPath))
		{
			await DownloadViGEmBusInstallerAsync(installerPath, installerPath + ".part").ConfigureAwait(continueOnCapturedContext: false);
		}
		using (File.OpenRead(installerPath))
		{
			if (!IsUsableInstallerFile(installerPath))
			{
				throw new InvalidDataException("虚拟手柄安装包校验失败。");
			}
			Process.Start(new ProcessStartInfo
			{
				FileName = installerPath,
				UseShellExecute = true
			});
			return new
			{
				ok = true,
				message = "已启动 ViGEmBus 官方安装向导，安装完成后点击「刷新驱动状态」即可使用虚拟摇杆"
			};
		}
	}

	private static bool IsUsableInstallerFile(string path)
	{
		if (!File.Exists(path))
		{
			return false;
		}
		using FileStream source = File.OpenRead(path);
		return Convert.ToHexString(SHA256.HashData(source)) == "89220A7865076B342892F98865F3499FB7C4CFD673159E89D352C360FD014C6A";
	}

	private async Task DownloadViGEmBusInstallerAsync(string installerPath, string tmpPath)
	{
		using HttpClient http = new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(90.0)
		};
		http.DefaultRequestHeaders.UserAgent.ParseAdd("MaxTool/0.1.3");
		IReadOnlyList<string> readOnlyList = GitHubMirrorHelper.BuildDownloadCandidateUrls("https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe", _configState.PluginDownloadMirrorPrefix);
		Exception? lastErr = null;
		foreach (string item in readOnlyList)
		{
			try
			{
				using HttpResponseMessage resp = await http.GetAsync(item, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(continueOnCapturedContext: false);
				resp.EnsureSuccessStatusCode();
				Stream src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(continueOnCapturedContext: false);
				try
				{
					FileStream dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None);
					try
					{
						await src.CopyToAsync(dst).ConfigureAwait(continueOnCapturedContext: false);
					}
					finally
					{
						if (dst != null)
						{
							await dst.DisposeAsync();
						}
					}
				}
				finally
				{
					if (src != null)
					{
						await src.DisposeAsync();
					}
				}
				if (IsUsableInstallerFile(tmpPath))
				{
					File.Move(tmpPath, installerPath, overwrite: true);
					return;
				}
			}
			catch (Exception ex)
			{
				lastErr = ex;
			}
			try
			{
				if (File.Exists(tmpPath))
				{
					File.Delete(tmpPath);
				}
			}
			catch
			{
			}
		}
		throw new InvalidOperationException("下载 ViGEmBus 官方安装包失败：" + (lastErr?.Message ?? "网络异常") + "，请检查下载加速线路后重试");
	}

	private object OpenHidHideClient()
	{
		string? text = new string[2] { "C:\\Program Files\\Nefarius Software Solutions\\HidHide\\x64\\HidHideClient.exe", "C:\\Program Files\\Nefarius Software Solutions\\HidHide\\HidHideClient.exe" }.FirstOrDefault(File.Exists);
		if (!string.IsNullOrWhiteSpace(text))
		{
			Process.Start(new ProcessStartInfo
			{
				FileName = text,
				UseShellExecute = true
			});
			return new
			{
				ok = true,
				message = "已打开 HidHide 配置工具：勾选隐藏实体手柄并在 Applications 放行 MaxTool.exe"
			};
		}
		Process.Start(new ProcessStartInfo
		{
			FileName = "https://github.com/nefarius/HidHide/releases/latest",
			UseShellExecute = true
		});
		return new
		{
			ok = true,
			message = "已打开 HidHide 官方下载页"
		};
	}

	private object BeginRecordGyroTrigger()
	{
		CancellationTokenSource cts;
		lock (_gyroRecLock)
		{
			_gyroRecCts?.Cancel();
			_gyroRecCts?.Dispose();
			cts = new CancellationTokenSource(TimeSpan.FromSeconds(10.0));
			_gyroRecCts = cts;
		}
		_inputHubService.IsRecordingGyroTrigger = true;
		CancellationToken token = cts.Token;
		Task.Run(async delegate
		{
			_ = 1;
			try
			{
				GamepadInputSnapshot initialPad = _inputHubService.LatestGamepadSnapshot;
				bool[] initialVk = CaptureHeldVirtualKeys();
				await WaitForMouseReleaseAsync(token).ConfigureAwait(continueOnCapturedContext: false);
				GyroCapture gyroCapture = await WaitForGyroActivationAsync(initialVk, initialPad, token).ConfigureAwait(continueOnCapturedContext: false);
				if (!gyroCapture.CancelledByEsc)
				{
					if (gyroCapture.Activation != null && !token.IsCancellationRequested)
					{
						PublishGyroActivation(gyroCapture.Activation);
					}
					else
					{
						BroadcastEvent("gyroTriggerRecorded", new
						{
							cancelled = true
						});
					}
				}
			}
			catch (OperationCanceledException)
			{
			}
			finally
			{
				FinishGyroRecording(cts);
			}
		}, token);
		return new
		{
			recording = true
		};
	}

	private static bool IsIgnoredRecordKey(int vk)
	{
		if (vk < 8 || vk > 254 || (uint)(vk - 16) <= 2u || vk == 20 || (uint)(vk - 144) <= 1u)
		{
			return true;
		}
		return false;
	}

	private static bool[] CaptureHeldVirtualKeys()
	{
		bool[] array = new bool[256];
		for (int i = 8; i <= 254; i++)
		{
			if (!IsIgnoredRecordKey(i) && ((uint)Win32Interop.NativeGetAsyncKeyState(i) & 0x8000u) != 0)
			{
				array[i] = true;
			}
		}
		return array;
	}

	private static async Task WaitForMouseReleaseAsync(CancellationToken token)
	{
		for (int waited = 0; waited < 400; waited += 15)
		{
			if (token.IsCancellationRequested)
			{
				break;
			}
			if ((Win32Interop.NativeGetAsyncKeyState(1) & 0x8000) == 0)
			{
				break;
			}
			await Task.Delay(15, token).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	private async Task<GyroCapture> WaitForGyroActivationAsync(bool[] heldKeys, GamepadInputSnapshot initialPad, CancellationToken token)
	{
		while (!token.IsCancellationRequested)
		{
			GamepadInputSnapshot latestGamepadSnapshot = _inputHubService.LatestGamepadSnapshot;
			string? text = FindNewlyPressedXInputTrigger(initialPad, latestGamepadSnapshot);
			if (text != null)
			{
				return new GyroCapture(text, CancelledByEsc: false);
			}
			for (int i = 8; i <= 254; i++)
			{
				if (IsIgnoredRecordKey(i))
				{
					continue;
				}
				if ((Win32Interop.NativeGetAsyncKeyState(i) & 0x8000) == 0)
				{
					heldKeys[i] = false;
				}
				else if (!heldKeys[i])
				{
					if (i == 27)
					{
						BroadcastEvent("gyroTriggerRecorded", new
						{
							cancelled = true
						});
						return new GyroCapture(null, CancelledByEsc: true);
					}
					return new GyroCapture($"vk:0x{i:X2}", CancelledByEsc: false);
				}
			}
			initialPad = new GamepadInputSnapshot(latestGamepadSnapshot.Connected, (ushort)(initialPad.Buttons & latestGamepadSnapshot.Buttons), (byte)((latestGamepadSnapshot.LeftTrigger > 40) ? initialPad.LeftTrigger : 0), (byte)((latestGamepadSnapshot.RightTrigger > 40) ? initialPad.RightTrigger : 0), 0, 0, 0, 0);
			await Task.Delay(15, token).ConfigureAwait(continueOnCapturedContext: false);
		}
		return new GyroCapture(null, CancelledByEsc: false);
	}

	private void PublishGyroActivation(string activation)
	{
		string label = GyroSignalProcessor.FormatActivationLabel(activation);
		BroadcastEvent("gyroTriggerRecorded", new
		{
			cancelled = false,
			activation = activation,
			label = label
		});
	}

	private void FinishGyroRecording(CancellationTokenSource cts)
	{
		_inputHubService.IsRecordingGyroTrigger = false;
		lock (_gyroRecLock)
		{
			if (_gyroRecCts == cts)
			{
				_gyroRecCts = null;
				cts.Dispose();
			}
		}
	}

	private object CancelRecordGyroTrigger()
	{
		lock (_gyroRecLock)
		{
			_gyroRecCts?.Cancel();
			_gyroRecCts?.Dispose();
			_gyroRecCts = null;
		}
		_inputHubService.IsRecordingGyroTrigger = false;
		return new
		{
			recording = false
		};
	}

	private object BeginLearnQamKey()
	{
		CancellationTokenSource cts;
		lock (_qamLearnLock)
		{
			_qamLearnCts?.Cancel();
			_qamLearnCts?.Dispose();
			cts = new CancellationTokenSource(TimeSpan.FromSeconds(6.0));
			_qamLearnCts = cts;
		}
		_inputHubService.BeginLearnQamKey();
		CancellationToken token = cts.Token;
		Task.Run(async delegate
		{
			try
			{
				await Task.Delay(TimeSpan.FromSeconds(6.0), token).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch (OperationCanceledException)
			{
				return;
			}
			bool flag = false;
			lock (_qamLearnLock)
			{
				if (_qamLearnCts == cts)
				{
					_qamLearnCts = null;
					cts.Dispose();
					flag = true;
				}
			}
			if (flag)
			{
				_inputHubService.CancelLearnQamKey();
				BroadcastEvent("qamKeyLearned", new
				{
					cancelled = true,
					timedOut = true
				});
			}
		});
		return new
		{
			learning = true,
			timeoutSeconds = 6
		};
	}

	private object CancelLearnQamKey()
	{
		lock (_qamLearnLock)
		{
			_qamLearnCts?.Cancel();
			_qamLearnCts?.Dispose();
			_qamLearnCts = null;
		}
		_inputHubService.CancelLearnQamKey();
		return new
		{
			learning = false
		};
	}

	private void OnQamKeyCaptured(uint modifiers, uint vk)
	{
		lock (_qamLearnLock)
		{
			if (_qamLearnCts == null)
			{
				return;
			}
		}
		uint num = modifiers & 0xFu;
		if (vk == 27 && num == 0)
		{
			CancelLearnQamKey();
			BroadcastEvent("qamKeyLearned", new
			{
				cancelled = true,
				timedOut = false
			});
			return;
		}
		if (!QamKeyLearnValidator.TryValidateLearnedKey(num, vk, out string label, out string reason))
		{
			BroadcastEvent("qamKeyLearned", new
			{
				cancelled = false,
				learned = false,
				rejected = true,
				reason = reason
			});
			return;
		}
		CancelLearnQamKey();
		_configState.QamHotkey = new HotkeyBinding
		{
			Modifiers = num,
			VirtualKey = vk,
			DisplayText = label
		};
		PersistSettingsNow();
		_inputHubService.UpdateSettings(_configState);
		BroadcastStateSnapshot();
		BroadcastEvent("qamKeyLearned", new
		{
			cancelled = false,
			learned = true,
			modifiers = num,
			virtualKey = vk,
			displayText = label
		});
	}

	private static string? FindNewlyPressedXInputTrigger(GamepadInputSnapshot prev, GamepadInputSnapshot cur)
	{
		if (!cur.Connected)
		{
			return null;
		}
		if (cur.LeftTrigger > 80 && prev.LeftTrigger <= 40)
		{
			return "lt";
		}
		if (cur.RightTrigger > 80 && prev.RightTrigger <= 40)
		{
			return "rt";
		}
		ushort num = (ushort)(cur.Buttons & ~prev.Buttons);
		if (num == 0)
		{
			return null;
		}
		if ((num & 0x100u) != 0)
		{
			return "lb";
		}
		if ((num & 0x200u) != 0)
		{
			return "rb";
		}
		if ((num & 0x40u) != 0)
		{
			return "ls";
		}
		if ((num & 0x80u) != 0)
		{
			return "rs";
		}
		if ((num & 0x1000u) != 0)
		{
			return "a";
		}
		if ((num & 0x2000u) != 0)
		{
			return "b";
		}
		if ((num & 0x4000u) != 0)
		{
			return "x";
		}
		if ((num & 0x8000u) != 0)
		{
			return "y";
		}
		if ((num & 0x10u) != 0)
		{
			return "start";
		}
		if ((num & 0x20u) != 0)
		{
			return "back";
		}
		if (((uint)num & (true ? 1u : 0u)) != 0)
		{
			return "dpad_up";
		}
		if ((num & 2u) != 0)
		{
			return "dpad_down";
		}
		if ((num & 4u) != 0)
		{
			return "dpad_left";
		}
		if ((num & 8u) != 0)
		{
			return "dpad_right";
		}
		return null;
	}

	private static object WriteDebugDump(JsonElement payload)
	{
		try
		{
			string path = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "debug-dump.json");
			File.WriteAllText(path, payload.GetRawText(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			return new
			{
				ok = true,
				path = path
			};
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				error = ex.Message
			};
		}
	}

	internal static StartupProof ApplyWindowsStartup(bool enabled, bool runAsAdmin = false)
	{
		lock (StartupRegistrationGate)
		{
			return _lastStartupRegistration = StartupRegistrationProof.Apply(enabled, runAsAdmin, delegate
			{
				ApplyWindowsStartupCore(enabled, runAsAdmin);
			}, ReadStartupRegistration);
		}
	}

	private static StartupReadback ReadStartupRegistration()
	{
		string text = Environment.ProcessPath ?? throw new InvalidOperationException("无法定位当前程序。");
		bool? runEntry = null;
		bool? taskEntry = null;
		bool flag = false;
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run");
			object? obj = registryKey?.GetValue("MaxTool");
			runEntry = obj is string a && string.Equals(a, "\"" + text + "\" --minimized", StringComparison.OrdinalIgnoreCase);
			flag = (obj != null && !runEntry.GetValueOrDefault()) || (registryKey != null && registryKey.GetValue("HandheldCtrl") != null) || registryKey?.GetValue("HandheldOpti") != null;
		}
		catch
		{
			runEntry = null;
		}
		object? obj3 = null;
		try
		{
			Type? typeFromProgID = Type.GetTypeFromProgID("Schedule.Service");
			obj3 = ((typeFromProgID == null) ? null : Activator.CreateInstance(typeFromProgID));
			if (obj3 == null)
			{
				return new StartupReadback(runEntry, null, flag);
			}
			dynamic val3 = obj3;
			val3.Connect();
			dynamic folder = val3.GetFolder("\\");
			bool flag2 = Enabled((object)folder, "MaxTool_AutoStart");
			taskEntry = flag2 && WebUiBridge.StartupTaskMatches(folder, text);
			flag |= (flag2 && !taskEntry.GetValueOrDefault()) || Enabled((object)folder, "HandheldCtrl_AutoStart");
		}
		catch
		{
			taskEntry = null;
		}
		finally
		{
			if (obj3 != null && Marshal.IsComObject(obj3))
			{
				Marshal.ReleaseComObject(obj3);
			}
		}
		return new StartupReadback(runEntry, taskEntry, flag);
		static bool Enabled(dynamic val2, string name)
		{
			try
			{
				return (bool)val2.GetTask(name).Enabled;
			}
			catch (FileNotFoundException)
			{
				return false;
			}
			catch (DirectoryNotFoundException)
			{
				return false;
			}
			catch (COMException ex) when ((uint)(ex.HResult - -2147024894) <= 1u)
			{
				return false;
			}
		}
	}

	private static void ApplyWindowsStartupCore(bool enabled, bool runAsAdmin)
	{
		string? processPath = Environment.ProcessPath;
		bool flag = Win32Interop.IsCurrentProcessElevated();
		StartupDebug($"enter enabled={enabled} runAsAdmin={runAsAdmin} elevated={flag} exe={processPath}");
		if (enabled && !string.IsNullOrWhiteSpace(processPath) && flag)
		{
			bool flag2 = false;
			try
			{
				flag2 = RunAsAdminRequested(processPath, runAsAdmin) && TryRegisterElevatedStartupTask(processPath);
			}
			catch (Exception ex)
			{
				StartupDebug("task register failed: " + ex.GetType().Name + " | " + ex.Message);
			}
			if (flag2)
			{
				StartupDebug("task registered: MaxTool_AutoStart");
				TryDeleteRunValue("MaxTool");
				TryDeleteRunValue("HandheldCtrl");
				TryDeleteRunValue("HandheldOpti");
				TryDeleteStartupTaskByName("HandheldCtrl_AutoStart");
				return;
			}
		}
		if (flag)
		{
			try
			{
				TryDeleteElevatedStartupTask();
				TryDeleteStartupTaskByName("HandheldCtrl_AutoStart");
			}
			catch (Exception ex2)
			{
				StartupDebug("task delete failed: " + ex2.GetType().Name + " | " + ex2.Message);
			}
		}
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: true);
			if (registryKey == null)
			{
				StartupDebug("run key unavailable");
				return;
			}
			registryKey.DeleteValue("HandheldOpti", throwOnMissingValue: false);
			if (enabled)
			{
				if (!string.IsNullOrWhiteSpace(processPath))
				{
					registryKey.SetValue("MaxTool", "\"" + processPath + "\" --minimized");
					registryKey.DeleteValue("HandheldCtrl", throwOnMissingValue: false);
				}
			}
			else
			{
				registryKey.DeleteValue("MaxTool", throwOnMissingValue: false);
				registryKey.DeleteValue("HandheldCtrl", throwOnMissingValue: false);
			}
		}
		catch (Exception ex3)
		{
			StartupDebug("registry fallback failed: " + ex3.GetType().Name + " | " + ex3.Message);
		}
	}

	private static bool RunAsAdminRequested(string exePath, bool runAsAdmin)
	{
		if (runAsAdmin)
		{
			return !string.IsNullOrWhiteSpace(exePath);
		}
		return false;
	}

	private static void TryDeleteRunValue(string name)
	{
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run", writable: true);
			registryKey?.DeleteValue(name, throwOnMissingValue: false);
		}
		catch
		{
		}
	}

	private static void StartupDebug(string line)
	{
		try
		{
			string? text = MaxToolPaths.GetAppDataOverride();
			if (string.IsNullOrWhiteSpace(text))
			{
				text = Path.Combine(AppContext.BaseDirectory, "data");
			}
			Directory.CreateDirectory(text);
			string text2 = Path.Combine(text, "startup-debug.log");
			lock (StartupDebugLock)
			{
				try
				{
					FileInfo fileInfo = new FileInfo(text2);
					if (fileInfo.Exists && fileInfo.Length >= 1048576)
					{
						RotateStartupDebugLog(text, text2);
					}
				}
				catch
				{
				}
				File.AppendAllText(text2, DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + Environment.NewLine);
			}
		}
		catch
		{
		}
	}

	private static void RotateStartupDebugLog(string root, string path)
	{
		string root2 = root;
		try
		{
			if (File.Exists(Slot(3)))
			{
				File.Delete(Slot(3));
			}
		}
		catch
		{
		}
		for (int num = 2; num >= 1; num--)
		{
			try
			{
				if (File.Exists(Slot(num)))
				{
					File.Move(Slot(num), Slot(num + 1), overwrite: true);
				}
			}
			catch
			{
			}
		}
		try
		{
			File.Move(path, Slot(1), overwrite: true);
		}
		catch
		{
		}
		string Slot(int index)
		{
			return Path.Combine(root2, "startup-debug." + index + ".log");
		}
	}

	private static bool TryRegisterElevatedStartupTask(string exePath)
	{
		object? obj = null;
		try
		{
			Type? typeFromProgID = Type.GetTypeFromProgID("Schedule.Service");
			if ((object?)typeFromProgID == null)
			{
				return false;
			}
			obj = Activator.CreateInstance(typeFromProgID);
			if (obj == null)
			{
				return false;
			}
			dynamic val = obj;
			val.Connect();
			dynamic folder = val.GetFolder("\\");
			if (WebUiBridge.StartupTaskMatches(folder, exePath))
			{
				return true;
			}
			dynamic val2 = val.NewTask(0);
			WebUiBridge.FillElevatedStartupTask(val2, exePath);
			folder.RegisterTaskDefinition("MaxTool_AutoStart", val2, 6, null, null, 3, null);
			return true;
		}
		catch (Exception ex)
		{
			StartupDebug("TryRegisterElevatedStartupTask failed: " + ex.GetType().Name + " | " + ex.Message + " | " + ex.StackTrace);
			return TryRegisterStartupTaskViaSchtasks(exePath);
		}
		finally
		{
			if (obj != null && Marshal.IsComObject(obj))
			{
				Marshal.ReleaseComObject(obj);
			}
		}
	}

	private static bool StartupTaskMatches(dynamic rootFolder, string exePath)
	{
		try
		{
			dynamic task = rootFolder.GetTask("MaxTool_AutoStart");
			if ((object)task == null || !(bool)task.Enabled || (int)task.Definition.Principal.RunLevel != 1)
			{
				return false;
			}
			dynamic val = task.Definition.Actions;
			bool flag = false;
			foreach (dynamic item in task.Definition.Triggers)
			{
				if ((int)item.Type == 9 && (bool)item.Enabled)
				{
					flag = true;
				}
			}
			if (!flag || (int)val.Count != 1 || (int)val[1].Type != 0)
			{
				return false;
			}
			string? a = val[1].Path as string;
			string? a2 = val[1].Arguments as string;
			return string.Equals(a, exePath, StringComparison.OrdinalIgnoreCase) && string.Equals(a2, "--minimized", StringComparison.Ordinal);
		}
		catch
		{
			return false;
		}
	}

	private static void FillElevatedStartupTask(dynamic task, string exePath)
	{
		task.RegistrationInfo.Description = "MaxTool · GPD 掌机一体控制台";
		task.RegistrationInfo.Author = "MaxTool";
		task.Principal.LogonType = 3;
		task.Principal.RunLevel = 1;
		task.Settings.Enabled = true;
		task.Settings.DisallowStartIfOnBatteries = false;
		task.Settings.StopIfGoingOnBatteries = false;
		task.Settings.ExecutionTimeLimit = "PT0S";
		task.Settings.MultipleInstances = 2;
		dynamic val = task.Triggers.Create(9);
		val.Enabled = true;
		dynamic val2 = task.Actions.Create(0);
		val2.Path = exePath;
		val2.Arguments = "--minimized";
		val2.WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty;
	}

	private static bool TryRegisterStartupTaskViaSchtasks(string exePath)
	{
		try
		{
			using Process? process = Process.Start(new ProcessStartInfo
			{
				FileName = Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
				Arguments = $"/Create /TN \"{"MaxTool_AutoStart"}\" /TR \"\\\"{exePath}\\\" --minimized\" /SC ONLOGON /RL HIGHEST /F",
				UseShellExecute = false,
				CreateNoWindow = true,
				RedirectStandardOutput = false,
				RedirectStandardError = false
			});
			if (process == null)
			{
				return false;
			}
			if (!process.WaitForExit(15000))
			{
				try
				{
					process.Kill();
				}
				catch
				{
				}
				return false;
			}
			StartupDebug("schtasks exit=" + process.ExitCode);
			return process.ExitCode == 0;
		}
		catch (Exception ex)
		{
			StartupDebug("schtasks fallback failed: " + ex.GetType().Name + " | " + ex.Message);
			return false;
		}
	}

	private static void TryDeleteElevatedStartupTask()
	{
		TryDeleteStartupTaskByName("MaxTool_AutoStart");
	}

	private static void TryDeleteStartupTaskByName(string taskName)
	{
		object? obj = null;
		try
		{
			Type? typeFromProgID = Type.GetTypeFromProgID("Schedule.Service");
			if ((object?)typeFromProgID != null)
			{
				obj = Activator.CreateInstance(typeFromProgID);
				if (obj != null)
				{
					dynamic val = obj;
					val.Connect();
					dynamic folder = val.GetFolder("\\");
					folder.DeleteTask(taskName, 0);
				}
			}
		}
		catch
		{
		}
		finally
		{
			if (obj != null && Marshal.IsComObject(obj))
			{
				Marshal.ReleaseComObject(obj);
			}
		}
	}

	private object OpenExternalUrl(JsonElement payload)
	{
		JsonElement value;
		string text = (payload.TryGetProperty("url", out value) ? value.GetString() : null)?.Trim() ?? "";
		if (!GitHubMirrorHelper.IsAllowedHttpsUrl(text))
		{
			throw new ArgumentException("仅允许在默认浏览器中打开安全的 https:// 链接");
		}
		Process.Start(new ProcessStartInfo
		{
			FileName = text,
			UseShellExecute = true
		});
		return new
		{
			ok = true,
			url = text
		};
	}

	private async Task<object> CheckAppUpdateAsync(JsonElement payload)
	{
		try
		{
			AppUpdateInfo info = await WorkBuddyUpdateClient.CheckForUpdateAsync(CurrentAppVersion, GetLocalBuildStamp()).ConfigureAwait(continueOnCapturedContext: false);
			_latestUpdate = info;
			BroadcastStateSnapshot();
			string msg = info.HasUpdate
				? $"发现新版本 v{info.LatestVersion}" + (string.IsNullOrEmpty(info.TagName) || info.TagName == info.LatestVersion ? "" : $"（{info.TagName}）")
				: $"当前已是最新版本（v{CurrentAppVersion}）";
			return new
			{
				ok = true,
				update = info,
				message = msg
			};
		}
		catch (Exception ex)
		{
			LogDiag("checkAppUpdate failed: " + ex.Message);
			_latestUpdate = null;
			BroadcastStateSnapshot();
			return new
			{
				ok = false,
				update = _latestUpdate,
				fallbackUrl = WorkBuddyUpdateClient.DefaultUpdatePageUrl,
				message = "检查更新失败：" + ex.Message
			};
		}
	}

	private object CancelAppUpdateDownload(JsonElement payload)
	{
		long txId = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("transactionId", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out long value) ? value : -1;
		if (!_appUpdateCancellation.TryCancel(txId))
			return new { ok = false, message = EffectiveLanguage == "en-US" ? "This download has ended or the installer has started." : "该次下载已结束或安装程序已启动，未执行取消。" };
		return new { ok = true, message = EffectiveLanguage == "en-US" ? "Stopping download…" : "正在停止下载…" };
	}

	private async Task<object> DownloadAndApplyAppUpdateAsync(JsonElement payload)
	{
		if (!await _appUpdateGate.WaitAsync(0).ConfigureAwait(continueOnCapturedContext: false))
		{
			return new
			{
				ok = false,
				message = "正在下载或安装更新中，请稍候"
			};
		}
		bool holdGateUntilInstallerExit = false;
		AppUpdateInfo? info = _latestUpdate;
		using var cancellation = new CancellationTokenSource();
		CancellationToken token = cancellation.Token;
		long txId = Interlocked.Increment(ref _appUpdateTxId);
		try
		{
			_appUpdateCancellation.Begin(txId, cancellation);
			bool allowReinstall = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("allowReinstall", out var riEl) && riEl.ValueKind == JsonValueKind.True;
			if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
			{
				info = await WorkBuddyUpdateClient.CheckForUpdateAsync(CurrentAppVersion, GetLocalBuildStamp(), ct: token).ConfigureAwait(continueOnCapturedContext: false);
				_latestUpdate = info;
			}
			if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
			{
				return new
				{
					ok = false,
					fallbackUrl = WorkBuddyUpdateClient.DefaultUpdatePageUrl,
					message = "未找到安装包直链，请点「下载页」手动下载"
				};
			}
			if (!info.HasUpdate && !allowReinstall)
			{
				return new
				{
					ok = false,
					upToDate = true,
					version = info.LatestVersion,
					fallbackUrl = WorkBuddyUpdateClient.DefaultUpdatePageUrl,
					message = $"当前已是最新版本（v{CurrentAppVersion}），无需重复下载安装"
				};
			}
			if (!WorkBuddyUpdateClient.IsValidSha256Hex(info.ExpectedSha256))
			{
				return new
				{
					ok = false,
					fallbackUrl = WorkBuddyUpdateClient.DefaultUpdatePageUrl,
					message = "下载站未提供有效的安装包 SHA-256 校验值，已拒绝自动更新，请点「下载页」手动核验下载"
				};
			}

			BroadcastEvent("appUpdateProgress", new
			{
				status = "downloading",
				transactionId = txId,
				version = info.LatestVersion,
				percent = 0,
				downloadedBytes = info.CachedPartialBytes,
				totalBytes = info.AssetSizeBytes,
				speedBytesPerSec = 0L
			});

			long lastSpeedTick = Environment.TickCount64;
			long lastSpeedBytes = info.CachedPartialBytes;
			double smoothedSpeedBps = 0.0;
			string finalPath = await WorkBuddyUpdateClient.DownloadInstallerAsync(info, (pct, got, total) =>
			{
				long nowTick = Environment.TickCount64;
				long dtMs = nowTick - lastSpeedTick;
				if (dtMs >= 200 && got >= lastSpeedBytes)
				{
					double inst = (got - lastSpeedBytes) * 1000.0 / dtMs;
					smoothedSpeedBps = smoothedSpeedBps <= 0.0 ? inst : (smoothedSpeedBps * 0.65 + inst * 0.35);
					lastSpeedTick = nowTick;
					lastSpeedBytes = got;
				}
				BroadcastEvent("appUpdateProgress", new
				{
					status = "downloading",
				transactionId = txId,
					version = info.LatestVersion,
					percent = pct,
					downloadedBytes = got,
					totalBytes = total,
					speedBytesPerSec = (long)Math.Round(smoothedSpeedBps)
				});
			}, token).ConfigureAwait(continueOnCapturedContext: false);

			// 取消与移交给安装器互斥；取消先到则绝不能启动安装器，交接以后绝不强杀安装器。
			_appUpdateCancellation.SealForInstaller(txId, cancellation);
			long finalBytes = File.Exists(finalPath) ? new FileInfo(finalPath).Length : info.AssetSizeBytes;
			BroadcastEvent("appUpdateProgress", new
			{
				status = "launching",
				version = info.LatestVersion,
				percent = 100,
				downloadedBytes = finalBytes,
				totalBytes = finalBytes,
				speedBytesPerSec = 0L
			});

			var installer = Process.Start(new ProcessStartInfo
			{
				FileName = finalPath,
				UseShellExecute = true
			});
			if (installer == null) throw new InvalidOperationException("安装器未启动");
			holdGateUntilInstallerExit = true;
			_ = Task.Run(async () =>
			{
				try { await installer.WaitForExitAsync(); }
				catch (Exception ex) { LogDiag("[update] " + ex.Message); }
				finally
				{
					try { installer.Dispose(); } catch { }
					try
					{
						if (Interlocked.Read(ref _appUpdateTxId) == txId)
						{
							BroadcastEvent("appUpdateProgress", new { status = "idle", percent = 0 });
						}
					}
					catch { }
					try { _appUpdateGate.Release(); } catch { }
				}
			});
			WorkBuddyUpdateClient.AppendUpdateLog($"launched installer: {finalPath}");

			return new
			{
				ok = true,
				path = finalPath,
				version = info.LatestVersion,
				message = $"已下载完成并启动安装程序（v{info.LatestVersion}）"
			};
		}
		catch (Exception ex)
		{
			long partialBytes = 0L;
			try
			{
				if (info != null && !string.IsNullOrEmpty(info.DownloadUrl))
				{
					string part = WorkBuddyUpdateClient.GetInstallerFilePath(info.DownloadUrl) + ".part";
					if (File.Exists(part))
					{
						partialBytes = new FileInfo(part).Length;
					}
				}
			}
			catch
			{
			}
			BroadcastEvent("appUpdateProgress", new
			{
				status = "idle",
				version = info?.LatestVersion ?? "",
				percent = 0,
				cachedPartialBytes = partialBytes
			});
			LogDiag("downloadAndApplyAppUpdate failed: " + ex.Message);
			return new
			{
				ok = false,
				fallbackUrl = WorkBuddyUpdateClient.DefaultUpdatePageUrl,
				message = token.IsCancellationRequested ? (EffectiveLanguage == "en-US" ? "Download stopped; partial data may be resumed after verification." : "已停止下载，可重新点击续传并核验。") : "下载更新失败：" + ex.Message
			};
		}
		finally
		{
			_appUpdateCancellation.End(cancellation);
			if (!holdGateUntilInstallerExit)
			{
				_appUpdateGate.Release();
			}
		}
	}

	private object SetDownloadMirror(JsonElement payload)
	{
		string rawOrPreset = string.Empty;
		if (payload.ValueKind == JsonValueKind.Object)
		{
			JsonElement value2;
			JsonElement value3;
			if (payload.TryGetProperty("prefix", out var value) && value.ValueKind == JsonValueKind.String)
			{
				rawOrPreset = value.GetString() ?? string.Empty;
			}
			else if (payload.TryGetProperty("preset", out value2) && value2.ValueKind == JsonValueKind.String)
			{
				rawOrPreset = value2.GetString() ?? string.Empty;
			}
			else if (payload.TryGetProperty("pluginDownloadMirrorPrefix", out value3) && value3.ValueKind == JsonValueKind.String)
			{
				rawOrPreset = value3.GetString() ?? string.Empty;
			}
		}
		string pluginDownloadMirrorPrefix = GitHubMirrorHelper.NormalizeMirrorPrefix(rawOrPreset);
		_configState.PluginDownloadMirrorPrefix = pluginDownloadMirrorPrefix;
		PersistSettingsNow();
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			pluginDownloadMirrorPrefix = pluginDownloadMirrorPrefix
		};
	}

	private object BuildDiagnosticReport()
	{
		(string, int, string, string, string) tuple = BuildDiagnosticSnapshot();
		return new
		{
			ok = true,
			report = tuple.Item1,
			dedicatedVramMb = tuple.Item2,
			logsDirectory = tuple.Item3,
			userDataDirectory = tuple.Item4
		};
	}

	private (string Report, int DedicatedVramMb, string LogsDir, string UserDataDir, string HardwareProbeSummary) BuildDiagnosticSnapshot(bool includeLogs = true)
	{
		SystemControlState sys = _systemSnapshotLatest ?? _systemController.GetState(includeHardwareRefresh: false, ResolveTargetRenderPid());
		HardwareDaemonStatus hw = sys.HardwareService;
		GpdControllerConfig? gpd = _gpdController.CachedConfig;
		DeviceCapabilityProfile profile = DetectCurrentDeviceProfile(sys);
		int dedicatedVramMb = ResolveDiagnosticVramMb(sys);
		string userDataDir = MaxToolPaths.ResolveAppDataRoot();
		string logsDir = MaxToolPaths.ResolveLogsDirectory();
		DiagnosticReportInput diagnosticReportInput = CreateDiagnosticReportInput();
		return (Report: DiagnosticReportBuilder.Build(diagnosticReportInput), DedicatedVramMb: dedicatedVramMb, LogsDir: logsDir, UserDataDir: userDataDir, HardwareProbeSummary: diagnosticReportInput.HardwareProbeSummary ?? string.Empty);
		DiagnosticReportInput CreateDiagnosticReportInput()
		{
			return new DiagnosticReportInput
			{
				AppVersion = CurrentAppVersion,
				IsElevated = Win32Interop.IsCurrentProcessElevated(),
				OsVersion = Environment.OSVersion.VersionString,
				DisplayModel = profile.DisplayModel,
				DmiBoard = profile.DmiBoard,
				GpuName = profile.FullGpuName,
				CompatModeLabel = profile.CompatModeLabel,
				CpuName = (sys.CpuName ?? string.Empty),
				DedicatedVramMb = dedicatedVramMb,
				TotalRamGb = sys.TotalRamGb,
				ScreenWidth = sys.ScreenWidth,
				ScreenHeight = sys.ScreenHeight,
				RefreshRateHz = sys.RefreshRateHz,
				IsDynamicRefreshRate = sys.IsDynamicRefreshRate,
				HardwareServiceRunning = hw.ServiceRunning,
				HardwareDaemonVersion = hw.DaemonVersion,
				SmuReady = hw.SmuReady,
				EcReady = hw.EcReady,
				HardwareControlDegraded = hw.ControlDegraded,
				HardwareControlDegradedReason = hw.ControlDegradedReason,
				HardwareConsecutiveControlFailures = hw.ConsecutiveControlFailures,
				CurrentTdpWatts = _configState.CurrentTdpWatts,
				HwStapmLimitWatts = hw.HwStapmLimitWatts,
				FanMode = _configState.FanMode,
				FanRpm = hw.FanRpm,
				GpdConnected = (gpd?.Connected ?? false),
				GpdFirmwareX = (gpd?.FirmwareX ?? string.Empty),
				GpdFirmwareK = (gpd?.FirmwareK ?? string.Empty),
				InterceptPhysicalMenuButton = _configState.InterceptPhysicalMenuButton,
				InterceptGuideMenuButton = _configState.InterceptGuideMenuButton,
				ActiveOptiScalerSlot = _configState.ActiveOptiScalerSlot,
				DownloadMirrorPrefix = _configState.PluginDownloadMirrorPrefix,
				UserDataDirectory = userDataDir,
				LogsDirectory = logsDir,
				Components = (from c in _componentManager.GetComponents()
					select new DiagnosticComponentEntry
					{
						Name = c.DisplayName,
						Installed = c.IsInstalled,
						Version = (c.InstalledVersion ?? string.Empty)
					}).ToList(),
				Plugins = new List<DiagnosticPluginEntry>(),
				HardwareProbeSummary = GpdBoardHardwareCatalog.FormatProbeReport(CollectHardwareCompatProbe(sys)),
				UpdateLogTail = (includeLogs ? DiagnosticReportBuilder.ReadUpdateLogTail() : string.Empty)
			};
		}
	}

	private static int ResolveDiagnosticVramMb(SystemControlState sys)
	{
		int num = DxgiVramDetector.TryDetectDedicatedVramMb();
		if (num <= 0)
		{
			return sys.VramTotalMb;
		}
		return num;
	}

	private DiagnosticBundleResult BuildDiagnosticBundleCore(bool includeDetails, bool includeSettings, string frontendErrors, string? outputDirectory = null)
	{
		(string, int, string, string, string) tuple = BuildDiagnosticSnapshot(includeDetails);
		string text = MaxToolPaths.ResolveAppDataRoot();
		if (includeDetails)
		{
			OsdTraceLog.FlushToFile();
		}
		string logsDir = MaxToolPaths.ResolveLogsDirectory();
		int crashLogCount;
		List<DiagnosticBundleLog> logs = CollectDiagnosticBundleLogs(includeDetails, text, logsDir, out crashLogCount);
		string text2;
		List<string> conflictHits;
		if (includeDetails)
		{
			(text2, conflictHits) = BuildConflictAndDriverSnapshot();
		}
		else
		{
			text2 = string.Empty;
			conflictHits = new List<string>();
		}
		if (includeDetails)
		{
			text2 = (string.IsNullOrWhiteSpace(text2) ? _hidHideService.BuildDiagnosticReport() : (text2 + Environment.NewLine + Environment.NewLine + _hidHideService.BuildDiagnosticReport()));
		}
		string text3 = BuildQuickDiagnosticSummary(conflictHits, crashLogCount, frontendErrors);
		DiagnosticBundleRequest diagnosticBundleRequest = new DiagnosticBundleRequest();
		diagnosticBundleRequest.AppVersion = CurrentAppVersion;
		diagnosticBundleRequest.OutputDirectory = outputDirectory;
		diagnosticBundleRequest.QuickSummary = text3 + Environment.NewLine + QamWindow.RenderReport() + Environment.NewLine + RtssSharedMemoryClient.DisplayReport + Environment.NewLine + _cloudService.Report() + Environment.NewLine + $"帧率：内置={_systemSnapshotLatest?.HardwareService?.HudFps}，内置进程={_systemSnapshotLatest?.HardwareService?.HudPid}，桌面合成={_systemSnapshotLatest?.DesktopFps}，桌面模式={_systemSnapshotLatest?.HardwareService?.DesktopMode}，游戏快照={_systemSnapshotLatest?.CurrentFps}，采样={_systemSnapshotLatest?.HardwareService?.CurrentFps}，进程号={_systemSnapshotLatest?.HardwareService?.FpsPid}，屏幕输出={_systemSnapshotLatest?.ScreenOutputFps}({_systemSnapshotLatest?.ScreenOutputSource})，硬件翻页数={(_systemSnapshotLatest?.HardwareService?.DisplayFlips?.Length).GetValueOrDefault()}" + Environment.NewLine + (PawnIoHardwareDaemon.Embedded?.FpsDiagnostic() ?? "外部硬件服务") + Environment.NewLine + "显卡坞自动恢复状态=" + Volatile.Read(ref _egpuAutoRestoreNotice) + " " + Volatile.Read(ref _restoreDetail);
		diagnosticBundleRequest.ConflictSnapshot = text2;
		diagnosticBundleRequest.SystemEvents = (includeDetails ? SystemIncidentReport.Collect() : string.Empty);
		diagnosticBundleRequest.RecentSpikesReport = (includeDetails ? _recentSpikes.BuildDiagnosticReportText(TryExportTaskMgrSpikesJson()) : string.Empty);
		diagnosticBundleRequest.Report = tuple.Item1;
		string periProbe = string.Empty;
		try { periProbe = _systemController.BuildPeripheralBatteryDiagnosticSummary(); } catch { }
		diagnosticBundleRequest.HardwareProbe = string.IsNullOrWhiteSpace(periProbe) ? tuple.Item5 : (tuple.Item5 + Environment.NewLine + Environment.NewLine + periProbe);
		diagnosticBundleRequest.AdaptationReport = BuildAdaptationReport();
		diagnosticBundleRequest.EnvironmentReport = EnvironmentProbe.BuildReportText();
		diagnosticBundleRequest.FrontendErrorsJson = frontendErrors;
		diagnosticBundleRequest.Logs = logs;
		diagnosticBundleRequest.SettingsJsonPath = (includeSettings ? Path.Combine(text, "settings.json") : null);
		return DiagnosticBundle.Build(diagnosticBundleRequest);
	}

	private object ExportDiagnosticBundle(JsonElement payload)
	{
		try
		{
			DiagnosticBundleOptions opt = ReadDiagnosticBundleOptions(payload);
			DiagnosticBundleResult result = BuildDiagnosticBundleCore(opt.IncludeDetails, opt.IncludeSettings, opt.FrontendErrors);
			if (result.Ok && !string.IsNullOrWhiteSpace(result.Path))
			{
				RaiseNotice("诊断包已生成到桌面 · " + Path.GetFileName(result.Path));
			}
			return new
			{
				ok = result.Ok,
				path = result.Path,
				bytes = result.Bytes,
				warnings = result.Warnings
			};
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				path = (string?)null,
				bytes = 0L,
				warnings = new string[1] { ex.Message }
			};
		}
	}

	private async Task<object> SubmitAppFeedbackAsync(JsonElement payload)
	{
		string name = string.Empty;
		string contact = string.Empty;
		string message = string.Empty;
		bool attachDiagnostic = true;
		string frontendErrors = "(无前端错误记录)";
		string endpointUrl = WorkBuddyUpdateClient.DefaultUpdatePageUrl;
		if (payload.ValueKind == JsonValueKind.Object)
		{
			if (payload.TryGetProperty("name", out var vName) && vName.ValueKind == JsonValueKind.String)
				name = (vName.GetString() ?? string.Empty).Trim();
			if (payload.TryGetProperty("contact", out var vContact) && vContact.ValueKind == JsonValueKind.String)
				contact = (vContact.GetString() ?? string.Empty).Trim();
			if (payload.TryGetProperty("message", out var vMsg) && vMsg.ValueKind == JsonValueKind.String)
				message = (vMsg.GetString() ?? string.Empty).Trim();
			if (payload.TryGetProperty("attachDiagnostic", out var vAttach) && vAttach.ValueKind == JsonValueKind.False)
				attachDiagnostic = false;
			if (payload.TryGetProperty("frontendErrors", out var vErr) && vErr.ValueKind == JsonValueKind.String)
			{
				string s = vErr.GetString() ?? string.Empty;
				if (s.Length > 0) frontendErrors = s;
			}
			if (payload.TryGetProperty("endpointUrl", out var vEp) && vEp.ValueKind == JsonValueKind.String)
			{
				string s = (vEp.GetString() ?? string.Empty).Trim();
				if (!string.IsNullOrEmpty(s)) endpointUrl = s;
			}
		}
		if (name.Length > 60) name = name.Substring(0, 60);
		if (contact.Length > 120) contact = contact.Substring(0, 120);
		if (message.Length > 2000) message = message.Substring(0, 2000);
		if (string.IsNullOrWhiteSpace(message))
		{
			return new { ok = false, message = "请先填写问题描述后再发送" };
		}

		string? tempDir = null;
		bool attached = false;
		long attachBytes = 0L;
		object? attachmentPayload = null;
		try
		{
			if (attachDiagnostic)
			{
				tempDir = Path.Combine(Path.GetTempPath(), "MaxToolFeedback-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(tempDir);
				DiagnosticBundleResult diag = await Task.Run(() => BuildDiagnosticBundleCore(true, true, frontendErrors, tempDir)).ConfigureAwait(continueOnCapturedContext: false);
				if (diag.Ok && !string.IsNullOrWhiteSpace(diag.Path) && File.Exists(diag.Path))
				{
					byte[] bytes = await File.ReadAllBytesAsync(diag.Path).ConfigureAwait(continueOnCapturedContext: false);
					if (bytes.Length > 0 && bytes.Length <= 8 * 1024 * 1024)
					{
						attached = true;
						attachBytes = bytes.Length;
						attachmentPayload = new
						{
							filename = Path.GetFileName(diag.Path),
							contentBase64 = Convert.ToBase64String(bytes)
						};
					}
				}
			}

			if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out Uri? baseUri))
			{
				return new { ok = false, message = "反馈服务地址无效" };
			}
			string origin = baseUri.GetLeftPart(UriPartial.Authority);
			string shareQuery = string.Empty;
			string q = baseUri.Query ?? string.Empty;
			if (q.Contains("sharecode=", StringComparison.OrdinalIgnoreCase))
			{
				foreach (string part in q.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
				{
					if (part.StartsWith("sharecode=", StringComparison.OrdinalIgnoreCase))
					{
						shareQuery = "?" + part;
						break;
					}
				}
			}
			string postUrl = origin + "/api/feedback" + shareQuery;

			System.Net.CookieContainer cookies = new System.Net.CookieContainer();
			using System.Net.Http.HttpClientHandler handler = new System.Net.Http.HttpClientHandler
			{
				CookieContainer = cookies,
				UseCookies = true,
				AllowAutoRedirect = true
			};
			using System.Net.Http.HttpClient client = new System.Net.Http.HttpClient(handler)
			{
				Timeout = TimeSpan.FromSeconds(25.0)
			};
			client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MaxTool-Feedback/" + CurrentAppVersion);
			if (!string.IsNullOrEmpty(shareQuery))
			{
				try
				{
					using var _ = await client.GetAsync(baseUri).ConfigureAwait(continueOnCapturedContext: false);
				}
				catch
				{
				}
			}

			string jsonBody = JsonSerializer.Serialize(new
			{
				name = name,
				contact = contact,
				message = message,
				source = "app",
				appVersion = CurrentAppVersion,
				attachment = attachmentPayload
			});
			using System.Net.Http.StringContent content = new System.Net.Http.StringContent(jsonBody, Encoding.UTF8, "application/json");
			using System.Net.Http.HttpResponseMessage resp = await client.PostAsync(postUrl, content).ConfigureAwait(continueOnCapturedContext: false);
			string respText = await resp.Content.ReadAsStringAsync().ConfigureAwait(continueOnCapturedContext: false);
			int code = (int)resp.StatusCode;
			if (code == 501)
			{
				return new
				{
					ok = false,
					statusCode = 501,
					attached = attached,
					attachBytes = attachBytes,
					message = "线上反馈服务尚未发布上线（请先在 WorkBuddy 发布下载站），如需立即排查可点上方「生成诊断包」发群里"
				};
			}
			if (!resp.IsSuccessStatusCode)
			{
				return new
				{
					ok = false,
					statusCode = code,
					message = $"反馈提交失败（HTTP {code}），请稍后重试或点上方「生成诊断包」发群里"
				};
			}
			bool ok = false;
			string errText = string.Empty;
			try
			{
				using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(respText) ? "{}" : respText);
				ok = doc.RootElement.TryGetProperty("ok", out var vOk) && vOk.ValueKind == JsonValueKind.True;
				if (!ok && doc.RootElement.TryGetProperty("error", out var vErrText) && vErrText.ValueKind == JsonValueKind.String)
					errText = vErrText.GetString() ?? string.Empty;
			}
			catch
			{
			}
			if (!ok)
			{
				return new
				{
					ok = false,
					message = string.IsNullOrWhiteSpace(errText) ? "服务端未确认收到反馈，请稍后重试" : errText
				};
			}
			RaiseNotice(attached ? "问题反馈与诊断包已提交 · 感谢支持" : "问题反馈已提交 · 感谢支持");
			return new
			{
				ok = true,
				attached = attached,
				attachBytes = attachBytes,
				message = attached
					? $"反馈与脱敏诊断包（{Math.Max(1, attachBytes / 1024)} KB）已发送，感谢支持！"
					: "反馈已发送，感谢支持！"
			};
		}
		catch (TaskCanceledException)
		{
			return new { ok = false, message = "发送超时，请检查网络或点上方「生成诊断包」发群里" };
		}
		catch (Exception ex)
		{
			return new { ok = false, message = "发送失败：" + ex.Message };
		}
		finally
		{
			if (!string.IsNullOrEmpty(tempDir) && Directory.Exists(tempDir))
			{
				try { Directory.Delete(tempDir, recursive: true); } catch { }
			}
		}
	}

	private static DiagnosticBundleOptions ReadDiagnosticBundleOptions(JsonElement payload)
	{
		bool includeDetails = true;
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("includeDetails", out var value) && value.ValueKind == JsonValueKind.False)
		{
			includeDetails = false;
		}
		bool includeSettings = true;
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("includeSettings", out var value2) && value2.ValueKind == JsonValueKind.False)
		{
			includeSettings = false;
		}
		string frontendErrors = (includeDetails ? "(无前端错误记录)" : string.Empty);
		if (includeDetails && payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("frontendErrors", out var value3) && value3.ValueKind == JsonValueKind.String)
		{
			string? @string = value3.GetString();
			if (@string != null && @string.Length > 0)
			{
				frontendErrors = @string;
			}
		}
		return new DiagnosticBundleOptions(includeDetails, includeSettings, frontendErrors);
	}

	private static List<DiagnosticBundleLog> CollectDiagnosticBundleLogs(bool includeDetails, string appData, string logsDir, out int crashLogCount)
	{
		crashLogCount = 0;
		if (!includeDetails)
		{
			return new List<DiagnosticBundleLog>();
		}
		int num = 15;
		List<DiagnosticBundleLog> list = new List<DiagnosticBundleLog>(num);
		CollectionsMarshal.SetCount(list, num);
		Span<DiagnosticBundleLog> span = CollectionsMarshal.AsSpan(list);
		int num2 = 0;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "osd-events.log",
			FilePath = OsdEventLog.FilePath,
			MaxBytes = 102400
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "overlay-trace.log",
			FilePath = OsdTraceLog.FilePath,
			MaxBytes = 204800
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "overlay-debug.log",
			FilePath = Path.Combine(appData, "overlay-debug.log"),
			MaxBytes = 204800
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "hotkey-debug.log",
			FilePath = Path.Combine(appData, "hotkey-debug.log"),
			MaxBytes = 204800
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "startup-debug.log",
			FilePath = Path.Combine(appData, "startup-debug.log"),
			MaxBytes = 204800
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "webview2-debug.log",
			FilePath = Path.Combine(appData, "webview2-debug.log"),
			MaxBytes = 102400
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "fan-debug.log",
			FilePath = Path.Combine(appData, "fan-debug.log"),
			MaxBytes = 204800
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "gpu-est-debug.log",
			FilePath = Path.Combine(appData, "gpu-est-debug.log"),
			MaxBytes = 102400
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "boot-probe.log",
			FilePath = Path.Combine(Path.GetTempPath(), "MaxTool-boot.log"),
			MaxBytes = 131072
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "startup-info.log",
			FilePath = Path.Combine(logsDir, "startup-info.log"),
			MaxBytes = 131072
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "last-update.log",
			FilePath = MaxToolPaths.ResolveUpdateLogPath(),
			MaxBytes = 131072
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "optimize-backup.json",
			FilePath = Path.Combine(appData, "optimize-backup.json"),
			MaxBytes = 262144
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "cpu-schedules.json",
			FilePath = Path.Combine(appData, "cpu-schedules.json"),
			MaxBytes = 262144
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "governance.log",
			FilePath = Path.Combine(logsDir, "governance.log"),
			MaxBytes = 204800
		};
		num2++;
		span[num2] = new DiagnosticBundleLog
		{
			EntryName = "framegen-debug.log",
			FilePath = Path.Combine(appData, "framegen-debug.log"),
			MaxBytes = 102400
		};
		num2++;
		List<DiagnosticBundleLog> list2 = list;
		try
		{
			if (Directory.Exists(logsDir))
			{
				List<string> list3 = Directory.EnumerateFiles(logsDir, "crash-*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(3)
					.ToList();
				crashLogCount = list3.Count;
				foreach (string item in list3)
				{
					list2.Add(new DiagnosticBundleLog
					{
						EntryName = Path.GetFileName(item),
						FilePath = item,
						MaxBytes = 131072
					});
				}
			}
		}
		catch
		{
		}
		return list2;
	}

	private static void RevealDiagnosticBundle(string archivePath)
	{
		try
		{
			Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + archivePath + "\"")
			{
				UseShellExecute = true
			});
		}
		catch
		{
		}
	}

	private (string Report, List<string> ConflictHits) BuildConflictAndDriverSnapshot()
	{
		StringBuilder stringBuilder = new StringBuilder();
		List<string> list = new List<string>();
		stringBuilder.AppendLine("=== 冲突软件与驱动/服务快照 ===");
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(6, 1, stringBuilder2);
		handler.AppendLiteral("采样时间: ");
		handler.AppendFormatted(DateTime.Now, "yyyy-MM-dd HH:mm:ss");
		stringBuilder2.AppendLine(ref handler);
		stringBuilder.AppendLine();
		AppendConflictProcessSection(stringBuilder, list);
		stringBuilder.AppendLine();
		AppendDriverServiceSection(stringBuilder);
		stringBuilder.AppendLine();
		AppendPowerStateSection(stringBuilder);
		return (Report: stringBuilder.ToString(), ConflictHits: list);
	}

	private static void AppendConflictProcessSection(StringBuilder sb, List<string> hits)
	{
		sb.AppendLine("[1] 后台相关/潜在冲突进程");
		try
		{
			HashSet<string> hashSet = (from n in Process.GetProcesses().Select(delegate(Process p)
				{
					try
					{
						return p.ProcessName;
					}
					catch
					{
						return string.Empty;
					}
					finally
					{
						try
						{
							p.Dispose();
						}
						catch
						{
						}
					}
				})
				where !string.IsNullOrEmpty(n)
				select n).Distinct<string>(StringComparer.OrdinalIgnoreCase).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
			string[] conflictWatchProcesses = ConflictWatchProcesses;
			foreach (string text in conflictWatchProcesses)
			{
				if (hashSet.Contains(text))
				{
					hits.Add(text);
					StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(8, 1, sb);
					handler.AppendLiteral("  [运行中] ");
					handler.AppendFormatted(text);
					sb.AppendLine(ref handler);
				}
			}
			if (hits.Count == 0)
			{
				sb.AppendLine("  (未检测到常见掌机控制/超频冲突进程)");
			}
		}
		catch (Exception ex)
		{
			StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(12, 1, sb);
			handler2.AppendLiteral("  (进程扫描失败: ");
			handler2.AppendFormatted(ex.Message);
			handler2.AppendLiteral(")");
			sb.AppendLine(ref handler2);
		}
	}

	private static void AppendDriverServiceSection(StringBuilder sb)
	{
		sb.AppendLine("[2] 关键驱动与服务状态");
		string[] array = new string[4] { "PawnIO", "MaxToolHardwareSvc", "HidHide", "ViGEmBus" };
		foreach (string text in array)
		{
			try
			{
				(bool, bool) tuple = PawnIoHardwareDaemon.ProbeWindowsServiceState(text);
				StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(21, 3, sb);
				handler.AppendLiteral("  ");
				handler.AppendFormatted(text);
				handler.AppendLiteral(": exists=");
				handler.AppendFormatted(tuple.Item1);
				handler.AppendLiteral(", running=");
				handler.AppendFormatted(tuple.Item2);
				sb.AppendLine(ref handler);
			}
			catch (Exception ex)
			{
				StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(19, 2, sb);
				handler2.AppendLiteral("  ");
				handler2.AppendFormatted(text);
				handler2.AppendLiteral(": probe failed (");
				handler2.AppendFormatted(ex.Message);
				handler2.AppendLiteral(")");
				sb.AppendLine(ref handler2);
			}
		}
	}

	private void AppendPowerStateSection(StringBuilder sb)
	{
		sb.AppendLine("[3] 当前电源计划与充电上限状态");
		try
		{
			(int, int) tuple = _systemController.ReadProcessorMaxFreqMhz();
			BatteryChargeLimitStatus status = _chargeLimitService.GetStatus(_configState.BatteryChargeLimitEnabled, _configState.BatteryChargeLimitPercent);
			StringBuilder stringBuilder = sb;
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(13, 1, stringBuilder);
			handler.AppendLiteral("  电源方案 GUID: ");
			handler.AppendFormatted(SystemControlService.CurrentPowerSchemeGuid());
			stringBuilder2.AppendLine(ref handler);
			stringBuilder = sb;
			StringBuilder stringBuilder3 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(35, 2, stringBuilder);
			handler.AppendLiteral("  PROCFREQMAX 回读: AC=");
			handler.AppendFormatted(tuple.Item1);
			handler.AppendLiteral(" MHz / DC=");
			handler.AppendFormatted(tuple.Item2);
			handler.AppendLiteral(" MHz");
			stringBuilder3.AppendLine(ref handler);
			stringBuilder = sb;
			StringBuilder stringBuilder4 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(48, 4, stringBuilder);
			handler.AppendLiteral("  充电上限: supported=");
			handler.AppendFormatted(status.Supported);
			handler.AppendLiteral(", backend=");
			handler.AppendFormatted(status.Backend);
			handler.AppendLiteral(", enabled=");
			handler.AppendFormatted(status.Enabled);
			handler.AppendLiteral(", target=");
			handler.AppendFormatted(status.TargetPercent);
			handler.AppendLiteral("%");
			stringBuilder4.AppendLine(ref handler);
		}
		catch (Exception ex)
		{
			StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(14, 1, sb);
			handler2.AppendLiteral("  (读取电源状态失败: ");
			handler2.AppendFormatted(ex.Message);
			handler2.AppendLiteral(")");
			sb.AppendLine(ref handler2);
		}
	}

	private string BuildQuickDiagnosticSummary(List<string> conflictHits, int crashLogCount, string frontendErrors)
	{
		SystemControlState systemControlState = _systemSnapshotLatest ?? _systemController.GetState(includeHardwareRefresh: false, ResolveTargetRenderPid());
		HardwareDaemonStatus hardwareService = systemControlState.HardwareService;
		BatteryChargeLimitStatus status = _chargeLimitService.GetStatus(_configState.BatteryChargeLimitEnabled, _configState.BatteryChargeLimitPercent);
		string text = (frontendErrors ?? string.Empty).Trim();
		bool flag = !string.IsNullOrEmpty(text) && !string.Equals(text, "[]", StringComparison.Ordinal) && !text.Contains("无前端错误记录", StringComparison.Ordinal);
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("=== MaxTool 速览体检表 ===");
		string value = typeof(WebUiBridge).Assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), inherit: false).OfType<AssemblyMetadataAttribute>().FirstOrDefault((AssemblyMetadataAttribute m) => m.Key == "MaxToolBuild")?.Value ?? "未知";
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder3 = stringBuilder2;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(20, 3, stringBuilder2);
		handler.AppendLiteral("构建：");
		handler.AppendFormatted(value);
		handler.AppendLiteral(" | 采样时间 ");
		handler.AppendFormatted(DateTimeOffset.Now, "yyyy-MM-dd HH:mm:ss zzz");
		handler.AppendLiteral(" | 本次开机约 ");
		handler.AppendFormatted(DateTimeOffset.Now.AddMilliseconds(-Environment.TickCount64), "yyyy-MM-dd HH:mm:ss");
		stringBuilder3.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder4 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(25, 3, stringBuilder2);
		handler.AppendLiteral("控制方式：");
		handler.AppendFormatted((PawnIoHardwareDaemon.Embedded != null) ? "内置守护" : (hardwareService.ServiceRunning ? "独立守护" : "未连接"));
		handler.AppendLiteral(" | 显卡服务自动管理=");
		handler.AppendFormatted(_configState.NvidiaAutoPauseWhenNoEgpu);
		handler.AppendLiteral(" | 后台治理=");
		handler.AppendFormatted(_configState.BackgroundGovernanceEnabled);
		stringBuilder4.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder5 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(5, 1, stringBuilder2);
		handler.AppendLiteral("治理恢复：");
		handler.AppendFormatted(BackgroundGovernanceService.Instance.GetSnapshot().RecoveryReport ?? "本次无恢复报告");
		stringBuilder5.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder6 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(22, 3, stringBuilder2);
		handler.AppendLiteral("版本与权限 : v");
		handler.AppendFormatted(CurrentAppVersion);
		handler.AppendLiteral(" | 管理员=");
		handler.AppendFormatted(Win32Interop.IsCurrentProcessElevated());
		handler.AppendLiteral(" | OS=");
		handler.AppendFormatted(Environment.OSVersion.VersionString);
		stringBuilder6.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder7 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(23, 3, stringBuilder2);
		handler.AppendLiteral("设备与硬件 : ");
		handler.AppendFormatted(status.DeviceLabel);
		handler.AppendLiteral(" | CPU=");
		handler.AppendFormatted(systemControlState.CpuName);
		handler.AppendLiteral(" | 内存=");
		handler.AppendFormatted(systemControlState.TotalRamGb, "0.#");
		handler.AppendLiteral("GB");
		stringBuilder7.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder8 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(44, 4, stringBuilder2);
		handler.AppendLiteral("驱动与守护 : ServiceRunning=");
		handler.AppendFormatted(hardwareService.ServiceRunning);
		handler.AppendLiteral(" | SMU=");
		handler.AppendFormatted(hardwareService.SmuReady);
		handler.AppendLiteral(" | EC=");
		handler.AppendFormatted(hardwareService.EcReady);
		handler.AppendLiteral(" | RTSS=");
		handler.AppendFormatted(systemControlState.RtssRunning);
		stringBuilder8.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder9 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(27, 3, stringBuilder2);
		handler.AppendLiteral("功耗与频率 : TDP=");
		handler.AppendFormatted(_configState.CurrentTdpWatts);
		handler.AppendLiteral("W | 频率优化=");
		handler.AppendFormatted(_configState.CpuFrequencyOptimizationEnabled);
		handler.AppendLiteral(" | 睿频=");
		handler.AppendFormatted(systemControlState.CpuBoostMode);
		stringBuilder9.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder10 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(33, 4, stringBuilder2);
		handler.AppendLiteral("风扇与监控 : FanMode=");
		handler.AppendFormatted(_configState.FanMode);
		handler.AppendLiteral(" | RPM=");
		handler.AppendFormatted(hardwareService.FanRpm);
		handler.AppendLiteral(" | OSD=");
		handler.AppendFormatted(_configState.OverlayLevel);
		handler.AppendLiteral(" (");
		handler.AppendFormatted(_configState.OverlayRenderer);
		handler.AppendLiteral(")");
		stringBuilder10.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder11 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(37, 4, stringBuilder2);
		handler.AppendLiteral("充电上限   : Supported=");
		handler.AppendFormatted(status.Supported);
		handler.AppendLiteral(" (");
		handler.AppendFormatted(status.Backend);
		handler.AppendLiteral(") | Enabled=");
		handler.AppendFormatted(status.Enabled);
		handler.AppendLiteral(" (");
		handler.AppendFormatted(status.TargetPercent);
		handler.AppendLiteral("%)");
		stringBuilder11.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder12 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(9, 1, stringBuilder2);
		handler.AppendLiteral("冲突软件   : ");
		handler.AppendFormatted((conflictHits.Count > 0) ? string.Join(", ", conflictHits) : "无");
		stringBuilder12.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder13 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(26, 2, stringBuilder2);
		handler.AppendLiteral("异常记录   : 最近崩溃日志=");
		handler.AppendFormatted(crashLogCount);
		handler.AppendLiteral(" 份 | 前端报错=");
		handler.AppendFormatted(flag ? "有（见 05-前端错误.json）" : "无");
		stringBuilder13.AppendLine(ref handler);
		return stringBuilder.ToString();
	}

	private string BuildAdaptationReport()
	{
		StringBuilder stringBuilder = new StringBuilder();
		try
		{
			SystemControlState systemControlState = _systemSnapshotLatest ?? _systemController.GetState(includeHardwareRefresh: false, ResolveTargetRenderPid());
			DeviceCapabilityProfile profile = DetectCurrentDeviceProfile(systemControlState);
			AppendAdaptationBasics(stringBuilder, systemControlState, profile);
			AppendCapabilityMatrix(stringBuilder, systemControlState.HardwareService);
			AppendLegacyAdaptationFields(stringBuilder, systemControlState.HardwareService, profile);
			AppendFanPowerProbe(stringBuilder, systemControlState.HardwareService, profile);
			AppendLimitedFeatureSection(stringBuilder, profile);
			AppendGpuDriverSection(stringBuilder);
			AppendDisplaySection(stringBuilder, systemControlState);
			AppendHotkeySection(stringBuilder);
			AppendAuthorHints(stringBuilder, systemControlState.HardwareService);
		}
		catch (Exception ex)
		{
			StringBuilder stringBuilder2 = stringBuilder;
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(12, 1, stringBuilder2);
			handler.AppendLiteral("(适配判定生成失败: ");
			handler.AppendFormatted(ex.Message);
			handler.AppendLiteral(")");
			stringBuilder2.AppendLine(ref handler);
		}
		return stringBuilder.ToString();
	}

	private static void AppendAdaptationBasics(StringBuilder sb, SystemControlState sys, DeviceCapabilityProfile profile)
	{
		sb.AppendLine("=== MaxTool 适配判定报告 ===");
		StringBuilder stringBuilder = sb;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(21, 3, stringBuilder);
		handler.AppendLiteral("生成时间: ");
		handler.AppendFormatted(DateTime.Now, "yyyy-MM-dd HH:mm:ss");
		handler.AppendLiteral(" | App v");
		handler.AppendFormatted(CurrentAppVersion);
		handler.AppendLiteral(" | 管理员=");
		handler.AppendFormatted(Win32Interop.IsCurrentProcessElevated());
		stringBuilder2.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder3 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(21, 3, stringBuilder);
		handler.AppendLiteral("系统: ");
		handler.AppendFormatted(Environment.OSVersion.VersionString);
		handler.AppendLiteral(" | CPU: ");
		handler.AppendFormatted(sys.CpuName);
		handler.AppendLiteral(" | 内存: ");
		handler.AppendFormatted(sys.TotalRamGb, "0.#");
		handler.AppendLiteral("GB");
		stringBuilder3.AppendLine(ref handler);
		sb.AppendLine();
		sb.AppendLine("[1] 判定过程");
		foreach (string item in profile.DetectionTrace)
		{
			sb.AppendLine("  " + item);
		}
	}

	private void AppendCapabilityMatrix(StringBuilder sb, HardwareDaemonStatus hw)
	{
		sb.AppendLine();
		sb.AppendLine("[2] 能力矩阵（指纹 + 逐项探测）");
		try
		{
			var (fp, entries) = EvaluateCapabilities(hw);
			sb.Append(HardwareCapabilityMatrix.FormatText(fp, entries));
		}
		catch (Exception ex)
		{
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(14, 1, sb);
			handler.AppendLiteral("  (能力矩阵生成失败: ");
			handler.AppendFormatted(ex.Message);
			handler.AppendLiteral(")");
			sb.AppendLine(ref handler);
		}
	}

	private static void AppendLegacyAdaptationFields(StringBuilder sb, HardwareDaemonStatus hw, DeviceCapabilityProfile profile)
	{
		sb.AppendLine();
		sb.AppendLine("[2b] 旧字段（兼容）");
		StringBuilder stringBuilder = sb;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(17, 1, stringBuilder);
		handler.AppendLiteral("  DisplayModel = ");
		handler.AppendFormatted(profile.DisplayModel);
		stringBuilder2.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder3 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(17, 1, stringBuilder);
		handler.AppendLiteral("  ShortGpuName = ");
		handler.AppendFormatted(profile.ShortGpuName);
		stringBuilder3.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder4 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(20, 1, stringBuilder);
		handler.AppendLiteral("  CompatModeLabel = ");
		handler.AppendFormatted(profile.CompatModeLabel);
		stringBuilder4.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder5 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(14, 1, stringBuilder);
		handler.AppendLiteral("  IsGpdWin5 = ");
		handler.AppendFormatted(profile.IsGpdWin5);
		stringBuilder5.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder6 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(20, 1, stringBuilder);
		handler.AppendLiteral("  IsKnownHandheld = ");
		handler.AppendFormatted(profile.IsKnownHandheld);
		stringBuilder6.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder7 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(24, 1, stringBuilder);
		handler.AppendLiteral("  SupportsGpdBackKeys = ");
		handler.AppendFormatted(profile.SupportsGpdBackKeys);
		stringBuilder7.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder8 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(18, 1, stringBuilder);
		handler.AppendLiteral("  SupportsEcFan = ");
		handler.AppendFormatted(profile.SupportsEcFan);
		stringBuilder8.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder9 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(25, 1, stringBuilder);
		handler.AppendLiteral("  SupportsGpuTelemetry = ");
		handler.AppendFormatted(profile.SupportsGpuTelemetry);
		stringBuilder9.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder10 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(14, 1, stringBuilder);
		handler.AppendLiteral("  GpuVendor = ");
		handler.AppendFormatted((profile.GpuVendor.Length == 0) ? "(未识别)" : profile.GpuVendor);
		stringBuilder10.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder11 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(40, 5, stringBuilder);
		handler.AppendLiteral("  守护进程 running=");
		handler.AppendFormatted(hw.ServiceRunning);
		handler.AppendLiteral(" v");
		handler.AppendFormatted(hw.DaemonVersion);
		handler.AppendLiteral(" | SMU=");
		handler.AppendFormatted(hw.SmuReady);
		handler.AppendLiteral(" | EC=");
		handler.AppendFormatted(hw.EcReady);
		handler.AppendLiteral(" | PawnIO=");
		handler.AppendFormatted(hw.PawnIoInstalled);
		stringBuilder11.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder12 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(15, 1, stringBuilder);
		handler.AppendLiteral("  SmuChannel = ");
		handler.AppendFormatted(string.IsNullOrWhiteSpace(hw.SmuChannel) ? "(旧版服务，无该字段)" : hw.SmuChannel);
		stringBuilder12.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder13 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(14, 1, stringBuilder);
		handler.AppendLiteral("  CpuVendor = ");
		handler.AppendFormatted(string.IsNullOrWhiteSpace(hw.CpuVendor) ? "(未识别)" : hw.CpuVendor);
		stringBuilder13.AppendLine(ref handler);
	}

	private static void AppendFanPowerProbe(StringBuilder sb, HardwareDaemonStatus hw, DeviceCapabilityProfile profile)
	{
		sb.AppendLine();
		sb.AppendLine("[2c] 风扇 / 功耗适配探测（只读）");
		StringBuilder stringBuilder = sb;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(18, 3, stringBuilder);
		handler.AppendLiteral("  DMI: 厂商=");
		handler.AppendFormatted(profile.DmiManufacturer);
		handler.AppendLiteral(" 产品=");
		handler.AppendFormatted(profile.DmiProductName);
		handler.AppendLiteral(" 主板=");
		handler.AppendFormatted(profile.DmiBoard);
		stringBuilder2.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder3 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(23, 2, stringBuilder);
		handler.AppendLiteral("  已知掌机机型=");
		handler.AppendFormatted(profile.IsKnownHandheld ? "是" : "否");
		handler.AppendLiteral(" | GPD EC 主板表=");
		handler.AppendFormatted(DeviceProfileDetector.IsSupportedGpdEcBoard(profile.DmiBoard) ? "命中" : "未命中");
		stringBuilder3.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder4 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(25, 3, stringBuilder);
		handler.AppendLiteral("  EC 通道=");
		handler.AppendFormatted(hw.EcReady ? "就绪" : "未就绪");
		handler.AppendLiteral(" | 风扇转速=");
		handler.AppendFormatted((hw.FanRpm > 0) ? (hw.FanRpm + " RPM") : "读不到");
		handler.AppendLiteral(" | 主板号匹配=");
		handler.AppendFormatted(string.IsNullOrWhiteSpace(profile.DmiBoard) ? "无" : profile.DmiBoard);
		stringBuilder4.AppendLine(ref handler);
		stringBuilder = sb;
		StringBuilder stringBuilder5 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(17, 2, stringBuilder);
		handler.AppendLiteral("  GPU 厂商=");
		handler.AppendFormatted(string.IsNullOrWhiteSpace(profile.GpuVendor) ? "(未识别)" : profile.GpuVendor);
		handler.AppendLiteral(" | 显卡遥测=");
		handler.AppendFormatted(profile.SupportsGpuTelemetry ? "可用" : "不可用");
		stringBuilder5.AppendLine(ref handler);
		sb.AppendLine("  适配结论: " + ((hw.EcReady && profile.SupportsEcFan) ? "风扇控制通道已就绪，本次仅只读采样，未进行写入测试。" : "本次尚未确认风扇控制通道就绪，未进行写入测试。"));
	}

	private static void AppendLimitedFeatureSection(StringBuilder sb, DeviceCapabilityProfile profile)
	{
		sb.AppendLine();
		sb.AppendLine("[3] 本机不可用能力及原因");
		if (profile.LimitedFeatures.Count == 0)
		{
			sb.AppendLine("  (无)");
			return;
		}
		foreach (string limitedFeature in profile.LimitedFeatures)
		{
			sb.AppendLine("  - " + limitedFeature);
		}
	}

	private void AppendGpuDriverSection(StringBuilder sb)
	{
		sb.AppendLine();
		sb.AppendLine("[4] 显卡与驱动");
		foreach (string item in ReadGpuDriverLines())
		{
			sb.AppendLine("  " + item);
		}
	}

	private static void AppendDisplaySection(StringBuilder sb, SystemControlState sys)
	{
		sb.AppendLine();
		sb.AppendLine("[5] 显示");
		try
		{
			Screen? primaryScreen = Screen.PrimaryScreen;
			if (primaryScreen != null)
			{
				using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero))
				{
					int num = (int)Math.Round(graphics.DpiX);
					StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(26, 6, sb);
					handler.AppendLiteral("  主屏 ");
					handler.AppendFormatted(primaryScreen.Bounds.Width);
					handler.AppendLiteral("x");
					handler.AppendFormatted(primaryScreen.Bounds.Height);
					handler.AppendLiteral(" | DPI ");
					handler.AppendFormatted(num);
					handler.AppendLiteral(" (");
					handler.AppendFormatted(num * 100 / 96);
					handler.AppendLiteral("%) | 刷新率 ");
					handler.AppendFormatted(sys.RefreshRateHz);
					handler.AppendLiteral("Hz");
					handler.AppendFormatted(sys.IsDynamicRefreshRate ? " DRR" : "");
					sb.AppendLine(ref handler);
					return;
				}
			}
		}
		catch (Exception ex)
		{
			StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(10, 1, sb);
			handler2.AppendLiteral("  (读取失败: ");
			handler2.AppendFormatted(ex.Message);
			handler2.AppendLiteral(")");
			sb.AppendLine(ref handler2);
		}
	}

	private void AppendHotkeySection(StringBuilder sb)
	{
		sb.AppendLine();
		sb.AppendLine("[6] 全局热键注册结果（实际生效键 ≠ 请求键 表示被占用后自动回退）");
		IReadOnlyList<HotkeyRegistrationResult> hotkeyRegistrationResults = _inputHubService.HotkeyRegistrationResults;
		if (hotkeyRegistrationResults.Count == 0)
		{
			sb.AppendLine("  (无记录)");
			return;
		}
		foreach (HotkeyRegistrationResult item in hotkeyRegistrationResults)
		{
			string value = (item.Ok ? (item.IsFallback ? $"回退生效 {item.Effective}（请求 {item.Requested}）" : "正常") : ((item.SkipReason == "disabled") ? "已关闭" : ((item.SkipReason == "unbound") ? "未绑定" : $"失败 code={item.ErrorCode} reason={item.SkipReason}")));
			StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(7, 3, sb);
			handler.AppendLiteral("  ");
			handler.AppendFormatted<string>(item.Action, -10);
			handler.AppendLiteral(" 请求=");
			handler.AppendFormatted<string>(item.Requested, -22);
			handler.AppendLiteral(" ");
			handler.AppendFormatted(value);
			sb.AppendLine(ref handler);
		}
	}

	private void AppendAuthorHints(StringBuilder sb, HardwareDaemonStatus hw)
	{
		sb.AppendLine();
		sb.AppendLine("[7] 给作者的判断提示");
		try
		{
			(HardwareFingerprint Fp, IReadOnlyList<CapabilityEntry> Caps) tuple = EvaluateCapabilities(hw);
			HardwareFingerprint item = tuple.Fp;
			IReadOnlyList<CapabilityEntry> item2 = tuple.Caps;
			bool flag = false;
			foreach (CapabilityEntry item3 in item2)
			{
				if (item3.Status == CapStatus.Unsupported)
				{
					flag = true;
					StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(13, 3, sb);
					handler.AppendLiteral("  · ");
					handler.AppendFormatted(item3.Label);
					handler.AppendLiteral(" 本机不可用（");
					handler.AppendFormatted(item3.Evidence);
					handler.AppendLiteral("）：");
					handler.AppendFormatted(item3.Detail);
					sb.AppendLine(ref handler);
				}
			}
			if (!flag)
			{
				sb.AppendLine("  · 未发现判定为「不可用」的项；标记为「可能可用」的项表示指纹匹配但本机未做过写入回读校验。");
			}
			if (item.PlatformKind.Length == 0)
			{
				StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(84, 2, sb);
				handler2.AppendLiteral("  · 平台族未识别（族 0x");
				handler2.AppendFormatted(item.Family, "X2");
				handler2.AppendLiteral(" 型号 0x");
				handler2.AppendFormatted(item.Model, "X2");
				handler2.AppendLiteral("）：请把本机 cpuid 与我对照，补进 HardwareCapabilityMatrix.ClassifyPlatform。");
				sb.AppendLine(ref handler2);
			}
		}
		catch (Exception ex)
		{
			StringBuilder.AppendInterpolatedStringHandler handler3 = new StringBuilder.AppendInterpolatedStringHandler(12, 1, sb);
			handler3.AppendLiteral("  (提示生成失败: ");
			handler3.AppendFormatted(ex.Message);
			handler3.AppendLiteral(")");
			sb.AppendLine(ref handler3);
		}
	}

	private static IReadOnlyList<string> ReadGpuDriverLines()
	{
		List<string> list = new List<string>();
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}");
			if (registryKey != null)
			{
				string[] subKeyNames = registryKey.GetSubKeyNames();
				foreach (string text in subKeyNames)
				{
					if (text.Length != 4 || !int.TryParse(text, out var _))
					{
						continue;
					}
					using RegistryKey? registryKey2 = registryKey.OpenSubKey(text);
					string? text2 = registryKey2?.GetValue("DriverDesc") as string;
					if (!string.IsNullOrWhiteSpace(text2))
					{
						string text3 = (registryKey2?.GetValue("DriverVersion") as string) ?? "?";
						list.Add(text2 + " | 驱动 " + text3);
					}
				}
			}
		}
		catch (Exception ex)
		{
			list.Add("(读取失败: " + ex.Message + ")");
		}
		if (list.Count == 0)
		{
			list.Add("(未从注册表读到显示适配器信息)");
		}
		return list;
	}

	private (HardwareFingerprint Fp, IReadOnlyList<CapabilityEntry> Caps) EvaluateCapabilities(HardwareDaemonStatus hw)
	{
		string gpuVendor = DeviceProfileDetector.DetectGpuVendor(string.IsNullOrWhiteSpace(_systemSnapshotLatest?.GpuName) ? _systemController.GpuAdapterName : _systemSnapshotLatest.GpuName);
		HardwareFingerprint hardwareFingerprint = HardwareCapabilityMatrix.BuildFingerprint(_systemController.DmiBaseboardProduct, _systemSnapshotLatest?.CpuName ?? string.Empty, string.Empty, hw.PmTableVersion, gpuVendor);
		HandheldDeviceSpec? matchedSpec = HandheldBrandCatalog.Match(_systemController.DmiManufacturer, _systemController.DmiProductName, _systemController.DmiBaseboardProduct);
		bool hasVendorFan = (matchedSpec?.HasVerifiedFanWrite ?? false) && hw.EcReady;
		string? vendorFanProvider = matchedSpec?.FanBackend == HandheldFanBackendKind.AsusAtkAcpi ? "asus-atkacpi"
			: matchedSpec?.FanBackend == HandheldFanBackendKind.LenovoLegionWmi ? "lenovo-wmi" : null;
		IReadOnlyList<CapabilityEntry> item = HardwareCapabilityMatrix.Probe(hardwareFingerprint, hw.ServiceRunning, hw.SmuReady, hw.EcReady, hw.PawnIoInstalled, IsGpdControllerConnectedLive(), Win32Interop.IsCurrentProcessElevated(), gpuVendor, hasVendorFan, vendorFanProvider);
		return (Fp: hardwareFingerprint, Caps: item);
	}

	private static void LogCapabilityLine(string line)
	{
		try
		{
			string text = MaxToolPaths.ResolveAppDataRoot();
			Directory.CreateDirectory(text);
			File.AppendAllText(Path.Combine(text, "capability-debug.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
		}
		catch
		{
		}
	}

	private Task<object> RunHardwareCompatProbeAsync()
	{
		return Task.Run((Func<object>)delegate
		{
			SystemControlState sys = _systemSnapshotLatest ?? _systemController.GetState(includeHardwareRefresh: false, ResolveTargetRenderPid());
			HardwareCompatProbeResult hardwareCompatProbeResult = CollectHardwareCompatProbe(sys);
			string report = GpdBoardHardwareCatalog.FormatProbeReport(hardwareCompatProbeResult);
			return new
			{
				ok = true,
				probe = hardwareCompatProbeResult,
				report = report
			};
		});
	}

	private HardwareCompatProbeResult CollectHardwareCompatProbe(SystemControlState sys)
	{
		BoardIdentity boardIdentity = ReadBoardIdentity();
		GpdBoardEcSpec? expectedSpec = GpdBoardHardwareCatalog.Match(boardIdentity.Manufacturer, boardIdentity.Product, boardIdentity.BoardProduct, boardIdentity.BoardRevision);
		HardwareEcProbeSnapshot ecProbe = _systemController.HardwareClient.ProbeReadOnlyEc(expectedSpec);
		List<GpdHidProbeEntry> hidDevices = _gpdController.ProbeAllGpdHidInterfaces();
		GpdControllerConfig? cachedConfig = _gpdController.CachedConfig;
		HardwareDaemonStatus hardwareService = sys.HardwareService;
		GyroStatusSnapshot status = _gyroService.GetStatus();
		string path = "C:\\Program Files\\PawnIO\\PawnIOLib.dll";
		return new HardwareCompatProbeResult
		{
			AppVersion = CurrentAppVersion,
			OsVersion = Environment.OSVersion.VersionString,
			DmiManufacturer = boardIdentity.Manufacturer,
			DmiProductName = boardIdentity.Product,
			DmiBaseBoardProduct = boardIdentity.BoardProduct,
			DmiBaseBoardVersion = boardIdentity.BoardRevision,
			DmiBiosVersion = boardIdentity.BiosVersion,
			CpuName = (sys.CpuName ?? string.Empty),
			GpuName = (_systemController.GpuAdapterName ?? string.Empty),
			PawnIoInstalled = (hardwareService.PawnIoInstalled || File.Exists(path)),
			HardwareServiceRunning = hardwareService.ServiceRunning,
			HardwareDaemonVersion = hardwareService.DaemonVersion,
			SmuReady = hardwareService.SmuReady,
			HwStapmLimitWatts = hardwareService.HwStapmLimitWatts,
			GyroSensorAvailable = status.SensorAvailable,
			GyroSensorDetail = FormatGyroSensor(status.SensorName, status.SampleRateHz),
			GpdFirmwareX = (cachedConfig?.FirmwareX ?? string.Empty),
			GpdFirmwareK = (cachedConfig?.FirmwareK ?? string.Empty),
			EcProbe = ecProbe,
			HidDevices = hidDevices
		};
	}

	private BoardIdentity ReadBoardIdentity()
	{
		string text = _systemController.DmiManufacturer;
		string text2 = _systemController.DmiProductName;
		string text3 = _systemController.DmiBaseboardProduct;
		string boardRevision = string.Empty;
		string biosVersion = string.Empty;
		foreach (KeyValuePair<string, string> item in ReadBiosDescriptionValues())
		{
			switch (item.Key)
			{
			case "SystemManufacturer":
				if (string.IsNullOrWhiteSpace(text))
				{
					text = item.Value;
				}
				break;
			case "SystemProductName":
				if (string.IsNullOrWhiteSpace(text2))
				{
					text2 = item.Value;
				}
				break;
			case "BaseBoardProduct":
				if (string.IsNullOrWhiteSpace(text3))
				{
					text3 = item.Value;
				}
				break;
			case "BaseBoardVersion":
				boardRevision = item.Value;
				break;
			case "BIOSVersion":
				biosVersion = item.Value;
				break;
			}
		}
		return new BoardIdentity(text, text2, text3, boardRevision, biosVersion);
	}

	private static IReadOnlyList<KeyValuePair<string, string>> ReadBiosDescriptionValues()
	{
		List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			if (registryKey == null)
			{
				return list;
			}
			string[] array = new string[5] { "SystemManufacturer", "SystemProductName", "BaseBoardProduct", "BaseBoardVersion", "BIOSVersion" };
			foreach (string text in array)
			{
				string value = ((registryKey.GetValue(text) as string) ?? string.Empty).Trim();
				list.Add(new KeyValuePair<string, string>(text, value));
			}
		}
		catch
		{
		}
		return list;
	}

	private static string FormatGyroSensor(string? sensorName, int sampleRateHz)
	{
		if (string.IsNullOrWhiteSpace(sensorName))
		{
			return string.Empty;
		}
		if (sampleRateHz <= 0)
		{
			return sensorName;
		}
		return $"{sensorName} @ {sampleRateHz}Hz";
	}

	private static object OpenDirectorySafe(string directoryPath)
	{
		Directory.CreateDirectory(directoryPath);
		Process.Start(new ProcessStartInfo
		{
			FileName = "explorer.exe",
			Arguments = "\"" + directoryPath + "\"",
			UseShellExecute = true
		});
		return new
		{
			ok = true,
			opened = true,
			path = directoryPath
		};
	}

	private object OpenLogsDirectory()
	{
		return OpenDirectorySafe(MaxToolPaths.ResolveLogsDirectory());
	}

	private object OpenUserDataDirectory()
	{
		return OpenDirectorySafe(MaxToolPaths.ResolveAppDataRoot());
	}

	private object OpenComponentsDirectory()
	{
		return OpenDirectorySafe(_componentManager.ComponentsRoot);
	}

	private bool HasAnyPresentedView()
	{
		lock (_registeredViews)
		{
			foreach (WebView2 registeredView in _registeredViews)
			{
				if (string.Equals(_viewModes.TryGetValue(registeredView, out string? value) ? value : "console", "qam", StringComparison.OrdinalIgnoreCase) ? _qamPresented : _consolePresented)
				{
					return true;
				}
			}
		}
		return false;
	}

	private bool DeferSnapshotWhileSaving()
	{
		if (!Monitor.IsEntered(_saveGate))
		{
			return false;
		}
		if (Interlocked.Exchange(ref _snapshotAfterSaveQueued, 1) == 0)
		{
			Task.Run(delegate
			{
				lock (_saveGate)
				{
				}
				Interlocked.Exchange(ref _snapshotAfterSaveQueued, 0);
				try
				{
					BroadcastStateSnapshot();
				}
				catch (Exception ex)
				{
					LogThrottledError("snapshot.after-save", ex);
				}
			});
		}
		return true;
	}

	private int _refreshDirty, _refreshWorker;
	private void QueueFreshState()
	{
		Interlocked.Exchange(ref _refreshDirty, 1);
		if (Interlocked.Exchange(ref _refreshWorker, 1) != 0) return;
		_ = Task.Run(() =>
		{
			try
			{
				while (Interlocked.Exchange(ref _refreshDirty, 0) != 0 && HasAnyPresentedView())
				{
					long tick = Environment.TickCount64;
					var snapshot = BuildSnapshot();
					long elapsed = Environment.TickCount64 - tick;
					if (elapsed > 1500) LogDiag($"[ui-delay] snapshot={elapsed}ms");
					BroadcastEvent("stateChanged", snapshot);
				}
			}
			catch (Exception ex) { LogDiag("[ui-refresh] " + ex.Message); }
			finally
			{
				Volatile.Write(ref _refreshWorker, 0);
				if (Volatile.Read(ref _refreshDirty) != 0) QueueFreshState();
			}
		});
	}

	private void BroadcastStateSnapshot()
	{
		if (DeferSnapshotWhileSaving() || !HasAnyPresentedView())
		{
			return;
		}
		bool flag = false;
		lock (_snapshotBroadcastGate)
		{
			long tickCount = Environment.TickCount64;
			if (tickCount - _lastSnapshotBroadcastTick >= 40)
			{
				_lastSnapshotBroadcastTick = tickCount;
				_snapshotBroadcastPending = false;
				flag = true;
			}
			else if (!_snapshotBroadcastPending)
			{
				_snapshotBroadcastPending = true;
				Task.Run(async delegate
				{
					await Task.Delay(45).ConfigureAwait(continueOnCapturedContext: false);
					lock (_snapshotBroadcastGate)
					{
						_snapshotBroadcastPending = false;
						_lastSnapshotBroadcastTick = Environment.TickCount64;
					}
					try
					{
						QueueFreshState();
					}
					catch
					{
					}
				});
			}
		}
		if (flag)
		{
			QueueFreshState();
		}
	}

	private GameEntry? ResolveTrainerGame(JsonElement payload)
	{
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("gameId", out var value))
		{
			string explicitId = (value.ValueKind == JsonValueKind.String ? (value.GetString() ?? string.Empty) : string.Empty).Trim();
			if (!string.IsNullOrWhiteSpace(explicitId))
			{
				return FindConfirmedGameById(explicitId);
			}
		}
		GameEntry? candidate = ResolveInspectGame();
		return IsConfirmedLibraryGame(candidate) ? candidate : null;
	}

	private static string TrainerUiOperation(JsonElement payload)
	{
		if (payload.TryGetProperty("uiOperationId", out var value) && value.ValueKind == JsonValueKind.String)
		{
			string? @string = value.GetString();
			if (@string != null && @string.Length <= 96)
			{
				return @string;
			}
		}
		return string.Empty;
	}

	private IProgress<TrainerProgressInfo> BuildTrainerProgress(string gameId, string operationId)
	{
		string gameId2 = gameId;
		string operationId2 = operationId;
		return new ActionProgress<TrainerProgressInfo>(delegate(TrainerProgressInfo p)
		{
			BroadcastEvent("trainerProgress", new
			{
				gameId = gameId2,
				operationId = operationId2,
				phase = p.Phase,
				percent = Math.Round(p.Percent, 1),
				message = p.Message,
				bytesReceived = p.BytesReceived,
				bytesTotal = p.BytesTotal
			});
		});
	}

	private async Task<object> TrainerSearchAsync(JsonElement payload)
	{
		JsonElement value;
		string text = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("query", out value)) ? (value.GetString() ?? string.Empty) : string.Empty);
		if (string.IsNullOrWhiteSpace(text))
		{
			text = ResolveTrainerGame(payload)?.Title ?? string.Empty;
		}
		if (string.IsNullOrWhiteSpace(text))
		{
			throw new InvalidOperationException("缺少搜索关键词，也没有选中的游戏");
		}
		string query = text;
		return new
		{
			ok = true,
			query = query,
			hits = await _trainerCatalog.SearchAsync(text, 6).ConfigureAwait(continueOnCapturedContext: false),
			root = _trainerCatalog.RootDirectory
		};
	}

	private async Task<object> TrainerVersionsAsync(JsonElement payload)
	{
		JsonElement value;
		string text = (payload.TryGetProperty("pageUrl", out value) ? (value.GetString() ?? string.Empty) : string.Empty);
		string pageUrl = text;
		return new
		{
			ok = true,
			pageUrl = pageUrl,
			versions = await _trainerCatalog.GetVersionsAsync(text).ConfigureAwait(continueOnCapturedContext: false)
		};
	}

	private async Task<object> TrainerInstallAsync(JsonElement payload)
	{
		GameEntry game = ResolveTrainerGame(payload) ?? throw new InvalidOperationException("没有选中的游戏");
		JsonElement value;
		string pageUrl = (payload.TryGetProperty("pageUrl", out value) ? (value.GetString() ?? string.Empty) : string.Empty);
		JsonElement value2;
		string wanted = (payload.TryGetProperty("fileName", out value2) ? (value2.GetString() ?? string.Empty) : string.Empty);
		List<TrainerVersionInfo> list = await _trainerCatalog.GetVersionsAsync(pageUrl).ConfigureAwait(continueOnCapturedContext: false);
		if (list.Count == 0)
		{
			throw new InvalidOperationException("该修改器页面没有解析到任何下载版本");
		}
		TrainerVersionInfo version = ((!string.IsNullOrWhiteSpace(wanted)) ? (list.FirstOrDefault((TrainerVersionInfo v) => string.Equals(v.FileName, wanted, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("所选版本已不存在，请重新选择")) : list[0]);
		TrainerInstallInfo trainerInstallInfo = await _trainerCatalog.InstallAsync(game, version, game.Title, pageUrl, BuildTrainerProgress(game.Id, TrainerUiOperation(payload))).ConfigureAwait(continueOnCapturedContext: false);
		long trainerReceiptSequence = Interlocked.Increment(ref _trainerUiSequence);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			trainerReceiptSequence = trainerReceiptSequence,
			message = "已下载 " + trainerInstallInfo.VersionName + " 到本地",
			info = trainerInstallInfo
		};
	}

	private async Task<object> TrainerOneClickAsync(JsonElement payload)
	{
		GameEntry game = ResolveTrainerGame(payload) ?? throw new InvalidOperationException("没有选中的游戏");
		long trainerReceiptSequence = Interlocked.Increment(ref _trainerUiSequence);
		TrainerInstallInfo? installed = _trainerCatalog.GetInstalled(game.Id);
		if (installed != null)
		{
			BroadcastEvent("trainerProgress", new
			{
				gameId = game.Id,
				operationId = TrainerUiOperation(payload),
				phase = "launch",
				percent = 100.0,
				message = "启动本地修改器"
			});
			if (!_trainerCatalog.Launch(installed, out string? error))
			{
				throw new InvalidOperationException(error ?? "启动修改器失败");
			}
			return new
			{
				ok = true,
				trainerReceiptSequence = trainerReceiptSequence,
				launched = true,
				message = $"已启动 {installed.VersionName}（{installed.TrainerTitle}）",
				info = installed
			};
		}
		BroadcastEvent("trainerProgress", new
		{
			gameId = game.Id,
			operationId = TrainerUiOperation(payload),
			phase = "search",
			percent = 0.0,
			message = "官网搜索修改器"
		});
		List<TrainerSearchHit> hits = await _trainerCatalog.SearchAsync(game.Title, 6).ConfigureAwait(continueOnCapturedContext: false);
		if (hits.Count == 0)
		{
			throw new InvalidOperationException("风灵月影官网没有搜到「" + game.Title + "」的修改器");
		}
		TrainerSearchHit best = (from h in hits
			orderby ScoreTitleMatch(game.Title, h.Title) descending, hits.IndexOf(h)
			select h).First();
		if (ScoreTitleMatch(game.Title, best.Title) <= 0)
		{
			throw new InvalidOperationException("风灵月影官网未找到与「" + game.Title + "」可靠匹配的修改器，请打开修改器页手动核对选择");
		}
		BroadcastEvent("trainerProgress", new
		{
			gameId = game.Id,
			operationId = TrainerUiOperation(payload),
			phase = "search",
			percent = 100.0,
			message = "匹配到：" + best.Title
		});
		List<TrainerVersionInfo> list = await _trainerCatalog.GetVersionsAsync(best.Link).ConfigureAwait(continueOnCapturedContext: false);
		if (list.Count == 0)
		{
			throw new InvalidOperationException("「" + best.Title + "」页面没有解析到下载版本");
		}
		TrainerInstallInfo trainerInstallInfo = await _trainerCatalog.InstallAsync(game, list[0], best.Title, best.Link, BuildTrainerProgress(game.Id, TrainerUiOperation(payload))).ConfigureAwait(continueOnCapturedContext: false);
		long trainerReceiptSequence2 = Interlocked.Increment(ref _trainerUiSequence);
		BroadcastEvent("trainerProgress", new
		{
			gameId = game.Id,
			operationId = TrainerUiOperation(payload),
			phase = "launch",
			percent = 100.0,
			message = "启动修改器"
		});
		string? error2;
		bool num = _trainerCatalog.Launch(trainerInstallInfo, out error2);
		BroadcastStateSnapshot();
		if (!num)
		{
			throw new InvalidOperationException(error2 ?? "修改器已下载，但启动失败");
		}
		return new
		{
			ok = true,
			trainerReceiptSequence = trainerReceiptSequence2,
			launched = true,
			message = $"已下载并启动 {trainerInstallInfo.VersionName}（{best.Title}）",
			info = trainerInstallInfo
		};
	}

	private object TrainerLaunch(JsonElement payload)
	{
		GameEntry gameEntry = ResolveTrainerGame(payload) ?? throw new InvalidOperationException("没有选中的游戏");
		TrainerInstallInfo trainerInstallInfo = _trainerCatalog.GetInstalled(gameEntry.Id) ?? throw new InvalidOperationException("该游戏还没有下载过修改器");
		if (!_trainerCatalog.Launch(trainerInstallInfo, out string? error))
		{
			throw new InvalidOperationException(error ?? "启动修改器失败");
		}
		return new
		{
			ok = true,
			message = "已启动 " + trainerInstallInfo.VersionName
		};
	}

	private object TrainerOpenFolder(JsonElement payload)
	{
		GameEntry gameEntry = ResolveTrainerGame(payload) ?? throw new InvalidOperationException("没有选中的游戏");
		TrainerInstallInfo? installed = _trainerCatalog.GetInstalled(gameEntry.Id);
		string text = ((installed != null && Directory.Exists(installed.InstallDirectory)) ? installed.InstallDirectory : Path.Combine(_trainerCatalog.RootDirectory, gameEntry.Id.Replace(':', '_')));
		if (!Directory.Exists(text))
		{
			text = _trainerCatalog.RootDirectory;
		}
		Process.Start(new ProcessStartInfo
		{
			FileName = "explorer.exe",
			Arguments = "\"" + text + "\"",
			UseShellExecute = true
		});
		return new
		{
			ok = true,
			path = text
		};
	}

	private object TrainerUninstall(JsonElement payload)
	{
		GameEntry gameEntry = ResolveTrainerGame(payload) ?? throw new InvalidOperationException("没有选中的游戏");
		(bool, string) tuple = _trainerCatalog.Uninstall(gameEntry.Id);
		long trainerReceiptSequence = Interlocked.Increment(ref _trainerUiSequence);
		if (tuple.Item1)
		{
			BroadcastStateSnapshot();
		}
		return new
		{
			ok = tuple.Item1,
			trainerReceiptSequence = trainerReceiptSequence,
			message = tuple.Item2
		};
	}

	private object TrainerOpenPage(JsonElement payload)
	{
		JsonElement value;
		string text = (payload.TryGetProperty("pageUrl", out value) ? (value.GetString() ?? string.Empty) : string.Empty);
		if (!text.StartsWith("https://flingtrainer.com/", StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("只允许打开风灵月影官网地址");
		}
		Process.Start(new ProcessStartInfo
		{
			FileName = text,
			UseShellExecute = true
		});
		return new
		{
			ok = true
		};
	}

	private static string SaveStr(JsonElement payload, string name)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
		{
			return string.Empty;
		}
		return value.GetString() ?? string.Empty;
	}

	private static int SaveInt(JsonElement payload, string name, int fallback)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var value2))
		{
			return fallback;
		}
		return value2;
	}

	private static double SaveDouble(JsonElement payload, string name, double fallback)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var value2))
		{
			return fallback;
		}
		return value2;
	}

	private static bool SaveBool(JsonElement payload, string name, bool fallback)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value) || (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False))
		{
			return fallback;
		}
		return value.GetBoolean();
	}

	private static bool? SaveBoolOrNull(JsonElement payload, string name)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value) || (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False))
		{
			return null;
		}
		return value.GetBoolean();
	}

	private static int? SaveIntOrNull(JsonElement payload, string name)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var value2))
		{
			return null;
		}
		return value2;
	}

	private object SaveSetTarget(JsonElement payload)
	{
		List<string> list = new List<string>();
		if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("paths", out var value) && value.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement item in value.EnumerateArray())
			{
				if (item.ValueKind == JsonValueKind.String)
				{
					string? @string = item.GetString();
					if (!string.IsNullOrWhiteSpace(@string))
					{
						list.Add(@string);
					}
				}
			}
		}
		return _saveStore.SetTarget(SaveStr(payload, "gameId"), SaveStr(payload, "title"), list, SaveBoolOrNull(payload, "enabled"), SaveBoolOrNull(payload, "autoBackupOnExit"), SaveBoolOrNull(payload, "autoTimedBackup"), SaveBoolOrNull(payload, "autoWatchBackup"), SaveBoolOrNull(payload, "mergeScan").GetValueOrDefault());
	}

	private object SaveDetectPaths(JsonElement payload)
	{
		string gameId = SaveStr(payload, "gameId");
		GameEntry? game = ((gameId.Length > 0) ? _gameCacheView.FirstOrDefault((GameEntry g) => string.Equals(g.Id, gameId, StringComparison.OrdinalIgnoreCase)) : null);
		List<SavePathCandidate> candidates = _saveStore.DetectCandidates(game, SaveStr(payload, "title"), SaveStr(payload, "installDir"), gameId);
		return new
		{
			ok = true,
			gameId = gameId,
			candidates = candidates
		};
	}

	private async Task<object> SaveScanAllAsync()
	{
		IReadOnlyList<GameEntry> games = _gameCacheView;
		if (games.Count == 0)
		{
			try
			{
				games = await _gameLibrary.ScanAllAsync(_configState.ExcludedGameIds).ConfigureAwait(continueOnCapturedContext: false);
				_gameCacheView = games;
			}
			catch
			{
			}
		}
		return await Task.Run(() => _saveStore.ScanAllGames(games)).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<object> SaveCreateBackupAsync(JsonElement payload)
	{
		string gameId = SaveStr(payload, "gameId");
		string kind = SaveStr(payload, "kind");
		string label = SaveStr(payload, "label");
		return await Task.Run(() => _saveStore.CreateBackup(gameId, string.IsNullOrWhiteSpace(kind) ? "manual" : kind, string.IsNullOrWhiteSpace(label) ? null : label)).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<object> SaveVerify(JsonElement payload)
	{
		string gameId = SaveStr(payload, "gameId");
		string backupId = SaveStr(payload, "backupId");
		return await Task.Run(() => _saveStore.VerifyBackup(gameId, backupId)).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<object> SaveExportBundleAsync(JsonElement payload)
	{
		string gameId = SaveStr(payload, "gameId");
		if (string.IsNullOrWhiteSpace(gameId))
		{
			return new
			{
				ok = false,
				message = "缺少游戏 ID"
			};
		}
		SaveGameTarget? saveGameTarget = _saveStore.Snapshot().Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, gameId, StringComparison.OrdinalIgnoreCase));
		string text = new string((string.IsNullOrWhiteSpace(saveGameTarget?.Title) ? gameId : saveGameTarget.Title).Where((char ch) => ch != '\\' && ch != '/' && ch != ':' && ch != '*' && ch != '?' && ch != '"' && ch != '<' && ch != '>' && ch != '|').ToArray()).Trim();
		if (string.IsNullOrWhiteSpace(text))
		{
			text = "存档";
		}
		Microsoft.Win32.SaveFileDialog saveFileDialog = new Microsoft.Win32.SaveFileDialog
		{
			Title = "导出存档备份包",
			Filter = "MaxTool 存档包 (*.mtsave)|*.mtsave|Zip 压缩包 (*.zip)|*.zip",
			FileName = text + "-存档-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".mtsave",
			AddExtension = true,
			OverwritePrompt = true
		};
		using (QamDialogGuard.BeginScope())
		{
			Window? window = PickDialogOwner();
			SaveExportLog("dialog opened gameId=" + gameId);
			bool? value = ((window != null) ? saveFileDialog.ShowDialog(window) : saveFileDialog.ShowDialog());
			SaveExportLog($"dialog closed result={value} fileName=[{saveFileDialog.FileName}]");
			if (!value.GetValueOrDefault())
			{
				return new
				{
					ok = false,
					message = "已取消"
				};
			}
			try
			{
				string exportTarget = saveFileDialog.FileName;
				SaveBundleResult saveBundleResult = await Task.Run(() => _saveStore.ExportBundle(gameId, exportTarget)).ConfigureAwait(continueOnCapturedContext: false);
				SaveExportLog($"export ok={saveBundleResult.Ok} msg={saveBundleResult.Message} path=[{saveBundleResult.Path}] bytes={saveBundleResult.Bytes}");
				return new
				{
					ok = saveBundleResult.Ok,
					message = saveBundleResult.Message,
					path = saveBundleResult.Path,
					gameId = saveBundleResult.GameId,
					gameTitle = saveBundleResult.GameTitle,
					backups = saveBundleResult.Backups,
					bytes = saveBundleResult.Bytes
				};
			}
			catch (Exception ex)
			{
				SaveExportLog("export exception: " + ex.GetType().Name + " :: " + ex.Message);
				return new
				{
					ok = false,
					message = "导出失败：" + ex.Message
				};
			}
		}
	}

	private static void SaveExportLog(string text)
	{
		try
		{
			string text2 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "Saves");
			Directory.CreateDirectory(text2);
			File.AppendAllText(Path.Combine(text2, "bundle.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + text + Environment.NewLine, Encoding.UTF8);
		}
		catch
		{
		}
	}

	private async Task<object> SaveImportBundleAsync(JsonElement payload)
	{
		Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
		{
			Title = "导入存档备份包",
			Filter = "MaxTool 存档包 (*.mtsave;*.zip)|*.mtsave;*.zip|所有文件 (*.*)|*.*",
			CheckFileExists = true,
			Multiselect = false
		};
		using (QamDialogGuard.BeginScope())
		{
			Window? window = PickDialogOwner();
			SaveExportLog("import dialog opened");
			bool? value = ((window != null) ? openFileDialog.ShowDialog(window) : openFileDialog.ShowDialog());
			SaveExportLog($"import dialog closed result={value} fileName=[{openFileDialog.FileName}]");
			if (!value.GetValueOrDefault())
			{
				return new
				{
					ok = false,
					message = "已取消"
				};
			}
			try
			{
				string importSource = openFileDialog.FileName;
				string? targetGameId = SaveStr(payload, "gameId");
				if (string.IsNullOrWhiteSpace(targetGameId)) targetGameId = null;
				string? confirmedWrapperRoot = null;
				if (targetGameId != null)
				{
					string? wrapperCandidate = _saveStore.GetRawWrapperCandidate(importSource, targetGameId);
					if (wrapperCandidate != null)
					{
						string leaf = Path.GetFileName(wrapperCandidate);
						bool english = EffectiveLanguage == "en-US";
						string title = english ? "Check archive folders" : "核对普通存档包目录";
						string warning = english
							? $"Every file in this plain archive is inside '{leaf}'. It may be a legitimate save subfolder.\n\nKeep: {Path.Combine(wrapperCandidate, leaf)}\nRemove this folder: {wrapperCandidate}\n\nIs this only a wrapper folder? Choose No to keep the original structure."
							: $"这份普通压缩包的所有文件都在「{leaf}」目录下。无法自动判断它是否属于存档的一部分。\n\n保留：{Path.Combine(wrapperCandidate, leaf)}\n去掉这一层：{wrapperCandidate}\n\n确认它只是压缩包外壳并去掉这一层吗？选「否」保留原结构。";
						var option = window != null
							? System.Windows.MessageBox.Show(window, warning, title, System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No)
							: System.Windows.MessageBox.Show(warning, title, System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No);
						if (option == System.Windows.MessageBoxResult.Yes) confirmedWrapperRoot = wrapperCandidate;
					}
				}
				SaveBundleResult saveBundleResult = await Task.Run(() => _saveStore.ImportBundle(importSource, targetGameId, confirmedWrapperRoot)).ConfigureAwait(continueOnCapturedContext: false);
				SaveExportLog($"import ok={saveBundleResult.Ok} msg={saveBundleResult.Message} imported={saveBundleResult.Imported} skipped={saveBundleResult.Skipped} gameId={saveBundleResult.GameId}");
				return new
				{
					ok = saveBundleResult.Ok,
					message = saveBundleResult.Message,
					path = saveBundleResult.Path,
					gameId = saveBundleResult.GameId,
					gameTitle = saveBundleResult.GameTitle,
					backups = saveBundleResult.Backups,
					imported = saveBundleResult.Imported,
					skipped = saveBundleResult.Skipped,
					skippedExisting = saveBundleResult.SkippedExisting,
					skippedMissing = saveBundleResult.SkippedMissing,
					skippedInvalid = saveBundleResult.SkippedInvalid
				};
			}
			catch (Exception ex)
			{
				SaveExportLog("import exception: " + ex.GetType().Name + " :: " + ex.Message);
				return new
				{
					ok = false,
					message = "导入失败：" + ex.Message
				};
			}
		}
	}

	private object SaveSetAuto(JsonElement payload)
	{
		return _saveStore.SetAutoSettings(SaveBoolOrNull(payload, "autoOnExitEnabled"), SaveIntOrNull(payload, "autoOnExitDelaySeconds"), SaveBoolOrNull(payload, "autoTimedEnabled"), SaveIntOrNull(payload, "autoTimedIntervalMinutes"), SaveBoolOrNull(payload, "autoWatchEnabled"), SaveIntOrNull(payload, "autoWatchDebounceSeconds"));
	}

	private async Task<object?> SavePickBackupRootAsync()
	{
		string? selected = null;
		await _uiThread.InvokeAsync(delegate
		{
			OpenFolderDialog openFolderDialog = new OpenFolderDialog
			{
				Title = "选择备份存放位置（可选坚果云等网盘的同步文件夹）",
				Multiselect = false
			};
			try
			{
				openFolderDialog.InitialDirectory = _saveStore.BackupRoot;
			}
			catch
			{
			}
			using (QamDialogGuard.BeginScope())
			{
				Window? window = PickDialogOwner();
				if (((window != null) ? openFolderDialog.ShowDialog(window) : openFolderDialog.ShowDialog()).GetValueOrDefault())
				{
					selected = openFolderDialog.FolderName;
				}
			}
		});
		return string.IsNullOrWhiteSpace(selected) ? null : new
		{
			ok = true,
			path = selected
		};
	}

	private static object CloudItemPayload(SaveCloudItem item)
	{
		return new
		{
			id = item.Id,
			gameId = item.GameId,
			gameTitle = (string.IsNullOrWhiteSpace(item.GameTitle) ? item.GameId : item.GameTitle),
			createdAt = item.CreatedAt,
			sizeBytes = item.SizeBytes,
			fileCount = item.FileCount,
			kind = item.Kind,
			existsLocal = item.ExistsLocal,
			existsRemote = item.ExistsRemote
		};
	}

	private object SaveCloudOpen()
	{
		try
		{
			Process.Start(new ProcessStartInfo
			{
				FileName = "https://www.jianguoyun.com/d/home#/settings/safety",
				UseShellExecute = true
			});
			return new
			{
				ok = true,
				message = "已用默认浏览器打开坚果云安全设置页。"
			};
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				message = "打开浏览器失败：" + ex.Message
			};
		}
	}

	private object SaveCloudGetConfig()
	{
		SaveCloudConfig cloudConfig = _saveStore.GetCloudConfig();
		return new
		{
			ok = true,
			configured = cloudConfig.IsConfigured,
			user = cloudConfig.User,
			hasPassword = !string.IsNullOrWhiteSpace(cloudConfig.Password),
			endpoint = cloudConfig.Endpoint,
			remoteDir = cloudConfig.RemoteDir,
			lastSyncAt = cloudConfig.LastSyncAt
		};
	}

	private object SaveCloudSet(JsonElement payload)
	{
		SaveOperationResult saveOperationResult = _saveStore.SetCloudConfig(SaveStr(payload, "user"), SaveStr(payload, "password"), SaveStr(payload, "remoteDir"), SaveStr(payload, "endpoint"));
		return new
		{
			ok = saveOperationResult.Ok,
			message = saveOperationResult.Message
		};
	}

	private async Task<object> SaveCloudTestAsync()
	{
		SaveOperationResult saveOperationResult = await _cloudService.TestAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = saveOperationResult.Ok,
			message = saveOperationResult.Message
		};
	}

	private async Task<object> SaveCloudListAsync()
	{
		try
		{
			SaveCloudState saveCloudState = await _cloudService.GetStateAsync().ConfigureAwait(continueOnCapturedContext: false);
			return new
			{
				ok = saveCloudState.Ok,
				message = saveCloudState.Message,
				configured = saveCloudState.Configured,
				user = saveCloudState.User,
				remoteDir = saveCloudState.RemoteDir,
				lastSyncAt = saveCloudState.LastSyncAt,
				remote = saveCloudState.Remote.Select(CloudItemPayload).ToList(),
				pending = saveCloudState.Pending.Select(CloudItemPayload).ToList()
			};
		}
		catch (Exception ex)
		{
			return new
			{
				ok = false,
				message = "读取云端列表失败：" + ex.Message,
				remote = new List<object>(),
				pending = new List<object>()
			};
		}
	}

	private async Task<object> SaveCloudUploadAsync(JsonElement payload)
	{
		SaveOperationResult saveOperationResult = await _cloudService.UploadAsync(SaveStr(payload, "gameId") ?? string.Empty, SaveStr(payload, "backupId") ?? string.Empty).ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = saveOperationResult.Ok,
			message = saveOperationResult.Message
		};
	}

	private async Task<object> SaveCloudDownloadAsync(JsonElement payload)
	{
		SaveOperationResult saveOperationResult = await _cloudService.DownloadAsync(SaveStr(payload, "gameId") ?? string.Empty, SaveStr(payload, "backupId") ?? string.Empty).ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = saveOperationResult.Ok,
			message = saveOperationResult.Message
		};
	}

	private async Task<object> SaveCloudSyncAllAsync()
	{
		SaveOperationResult saveOperationResult = await _cloudService.SyncAllAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = saveOperationResult.Ok,
			message = saveOperationResult.Message
		};
	}

	private static int ScoreTitleMatch(string gameTitle, string trainerTitle)
	{
		char[] separator = new char[11]
		{
			' ', ':', '-', '_', '.', '\'', '，', '：', '（', '）',
			'·'
		};
		string[] array = (from t in (gameTitle ?? string.Empty).ToLowerInvariant().Split(separator, StringSplitOptions.RemoveEmptyEntries)
			where t.Length >= 2
			select t).Distinct().ToArray();
		if (array.Length == 0)
		{
			return 0;
		}
		string hay = (trainerTitle ?? string.Empty).ToLowerInvariant();
		return array.Count((string t) => hay.Contains(t, StringComparison.Ordinal));
	}

	private void ReplyToSender(WebView2 sender, string id, bool ok, object? result, string? error)
	{
		WebView2 sender2 = sender;
		string payload = JsonSerializer.Serialize(new
		{
			type = "response",
			id = id,
			ok = ok,
			result = result,
			error = error
		}, JsonOptions);
		_uiThread.InvokeAsync(delegate
		{
			try
			{
				sender2.CoreWebView2?.PostWebMessageAsJson(payload);
			}
			catch
			{
			}
		});
	}

	private void BroadcastEvent(string eventName, object data)
	{
		bool flag = ((eventName == "systemTelemetry" || eventName == "stateChanged") ? true : false);
		List<WebView2> views;
		lock (_registeredViews)
		{
			if (!flag)
			{
				views = _registeredViews.ToList();
			}
			else
			{
				views = new List<WebView2>(_registeredViews.Count);
				foreach (WebView2 registeredView in _registeredViews)
				{
					if (string.Equals(_viewModes.TryGetValue(registeredView, out string? value) ? value : "console", "qam", StringComparison.OrdinalIgnoreCase) ? _qamPresented : _consolePresented)
					{
						views.Add(registeredView);
					}
				}
			}
		}
		if (views.Count == 0)
		{
			return;
		}
		string payload = JsonSerializer.Serialize(new
		{
			type = "event",
			eventName = eventName,
			data = data
		}, JsonOptions);
		_uiThread.InvokeAsync(delegate
		{
			foreach (WebView2 item in views)
			{
				try
				{
					item.CoreWebView2?.PostWebMessageAsJson(payload);
				}
				catch
				{
				}
			}
		});
	}

	private void BroadcastEventToMode(string eventName, object data, string targetMode)
	{
		string targetMode2 = targetMode;
		List<WebView2> views;
		lock (_registeredViews)
		{
			views = _registeredViews.Where((WebView2 v) => string.Equals(_viewModes.TryGetValue(v, out string? value) ? value : "console", targetMode2, StringComparison.OrdinalIgnoreCase)).ToList();
		}
		if (views.Count == 0)
		{
			return;
		}
		string payload = JsonSerializer.Serialize(new
		{
			type = "event",
			eventName = eventName,
			data = data
		}, JsonOptions);
		_uiThread.InvokeAsync(delegate
		{
			foreach (WebView2 item in views)
			{
				try
				{
					item.CoreWebView2?.PostWebMessageAsJson(payload);
				}
				catch
				{
				}
			}
		});
	}

	public void NotifyDisplayPowerStateChanged(bool displayOn)
	{
		_sleepRequestOwnership.ObserveDisplay(displayOn, DateTime.UtcNow);
		if (displayOn)
		{
			CancelSleepTimeoutRetry("user-display-wake");
			CancelDarkWakeAutoResleep("user-display-wake");
			Interlocked.Exchange(ref _darkWakeResleepCount, 0);
			bool flag = false;
			long resumeToken = 0L;
			lock (_sleepReportLock)
			{
				if (_deferredGameResumePending || _toolbox.HasSleepFrozenGame)
				{
					flag = _deferredGameResumePending || _toolbox.HasSleepFrozenGame;
					resumeToken = ((_deferredGameResumeToken != 0L) ? _deferredGameResumeToken : Interlocked.Read(ref _devicePowerWorkToken));
					_deferredGameResumePending = false;
				}
			}
			if (!flag || !_toolbox.HasSleepFrozenGame)
			{
				return;
			}
			Task.Run(async delegate
			{
				await Task.Delay(250).ConfigureAwait(continueOnCapturedContext: false);
				lock (_sleepReportLock)
				{
					if (resumeToken != Interlocked.Read(ref _devicePowerWorkToken) || _displayOffSinceUtc.HasValue)
					{
						return;
					}
				}
				SleepGameActionReceipt sleepGameActionReceipt = _toolbox.ResumeGameAfterSleep(resumeToken);
				if (sleepGameActionReceipt.State == "resumed")
				{
					sleepGameActionReceipt = sleepGameActionReceipt with
					{
						Detail = "亮屏已自动恢复「" + sleepGameActionReceipt.GameName + "」。"
					};
				}
				RecordSleepGameAction(resumeToken, sleepGameActionReceipt);
				BroadcastStateSnapshot();
			});
			return;
		}
	}

	private void ArmDarkWakeAutoResleep(long workToken, string source)
	{
		if (IsVerifyOrCaptureCliRun || !_configState.SleepDarkWakeAutoResleep)
		{
			return;
		}
		int num = Volatile.Read(ref _darkWakeResleepCount);
		if (num >= 3)
		{
			lock (_sleepReportLock)
			{
				SetSleepReceiptLocked(new SleepRetryReceipt(Armed: false, 20, num, "已达到黑屏误醒自动保护上限（含自动转休眠），已停止重试以防循环"));
				return;
			}
		}
		bool willHibernate = num >= 2;
		uint? inputTick = WindowsSleepPolicyService.ReadLastInputTick();
		int gen;
		CancellationTokenSource cts;
		lock (_sleepReportLock)
		{
			if (!_displayOffSinceUtc.HasValue || workToken != Interlocked.Read(ref _devicePowerWorkToken))
			{
				return;
			}
			gen = Interlocked.Increment(ref _darkWakeGen);
			try
			{
				_darkWakeCts?.Cancel();
				_darkWakeCts?.Dispose();
			}
			catch
			{
			}
			_darkWakeCts = (cts = new CancellationTokenSource());
			string outcome = (willHibernate ? "连续第 3 次电池下黑屏误醒，20 秒内无操作将自动转「休眠」彻底断电" : $"检测到电池下黑屏静默唤醒（第 {num + 1} 次），20 秒内无操作将自动回睡");
			SetSleepReceiptLocked(new SleepRetryReceipt(Armed: true, 20, num, outcome));
		}
		Task.Run(async delegate
		{
			try
			{
				if (await WaitForSleepRetryAsync(darkWake: true, gen, TimeSpan.FromSeconds(20.0), inputTick, WindowsSleepPolicyService.ReadLastInputTick, cts.Token).ConfigureAwait(continueOnCapturedContext: false) && !cts.IsCancellationRequested && gen == Volatile.Read(ref _darkWakeGen))
				{
					bool allowedToCommit;
					lock (_sleepReportLock)
					{
						allowedToCommit = _configState.SleepDarkWakeAutoResleep
							&& !cts.IsCancellationRequested
							&& gen == Volatile.Read(ref _darkWakeGen)
							&& _displayOffSinceUtc.HasValue
							&& workToken == Interlocked.Read(ref _devicePowerWorkToken);
					}
					if (!allowedToCommit || WindowsSleepPolicyService.GetUserIdleMilliseconds() < 15000 || !WindowsSleepPolicyService.IsOnBattery().GetValueOrDefault())
					{
						SetDarkWakeReceipt(gen, new SleepRetryReceipt(Armed: false, 20, Volatile.Read(ref _darkWakeResleepCount), "已关闭自动回睡、亮屏、插回电源、无法确认电池供电或检测到操作，取消自动回睡"));
					}
					else if (willHibernate)
					{
						if (!WindowsSleepPolicyService.IsHibernateAvailable())
						{
							Interlocked.Exchange(ref _darkWakeResleepCount, 3);
							SetDarkWakeReceipt(gen, new SleepRetryReceipt(Armed: false, 20, 3, "连续第 3 次黑屏误醒，但系统未启用休眠，已停止重试（建议开启系统休眠）"));
						}
						else
						{
							int attempts = Interlocked.Increment(ref _darkWakeResleepCount);
							bool flag = WindowsSleepPolicyService.TryRequestSystemHibernate();
							SetDarkWakeReceipt(gen, new SleepRetryReceipt(Armed: false, 20, attempts, flag ? "连续第 3 次黑屏误醒无人操作，已自动转系统「休眠」彻底断电" : "第 3 次黑屏误醒尝试转系统休眠失败，已停止重试"));
						}
					}
					else
					{
						int num2 = Interlocked.Increment(ref _darkWakeResleepCount);
						bool flag2 = WindowsSleepPolicyService.TryRequestSystemSleep();
						SetDarkWakeReceipt(gen, new SleepRetryReceipt(Armed: false, 20, num2, flag2 ? $"黑屏误醒无人操作，已自动执行第 {num2} 次回睡" : $"第 {num2} 次黑屏误醒自动回睡调用失败"));
					}
				}
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex2)
			{
				SetDarkWakeReceipt(gen, new SleepRetryReceipt(Armed: false, 20, Volatile.Read(ref _darkWakeResleepCount), "自动回睡中断：" + ex2.GetType().Name));
			}
		});
	}

	private async Task<bool> WaitForSleepRetryAsync(bool darkWake, int gen, TimeSpan timeout, uint? input, Func<uint?> observeInput, CancellationToken token)
	{
		if (await SleepRetryInputGuard.WaitWithoutNewInputAsync(timeout, input, observeInput, token).ConfigureAwait(continueOnCapturedContext: false))
		{
			return true;
		}
		if (darkWake)
		{
			CancelDarkWakeAutoResleep("user-input", gen);
		}
		else
		{
			CancelSleepTimeoutRetry("user-input", gen);
		}
		return false;
	}

	private void CancelDarkWakeAutoResleep(string reason, int? owner = null)
	{
		lock (_sleepReportLock)
		{
			if (_darkWakeCts != null && (!owner.HasValue || owner == _darkWakeGen))
			{
				Interlocked.Increment(ref _darkWakeGen);
				try
				{
					_darkWakeCts.Cancel();
					_darkWakeCts.Dispose();
				}
				catch
				{
				}
				_darkWakeCts = null;
				SleepRetryReceipt? lastSleepRetryReceipt = _lastSleepRetryReceipt;
				if ((object?)lastSleepRetryReceipt != null && lastSleepRetryReceipt.Armed && lastSleepRetryReceipt.TimeoutSeconds == 20)
				{
					string outcome = reason switch
					{
						"user-display-wake" => "检测到屏幕点亮，已取消自动回睡", 
						"user-input" => "已检测到操作或无法核验空闲，取消自动回睡", 
						"suspend" => "已重新进入睡眠，自动回睡完成", 
						_ => "已取消自动回睡", 
					};
					SetSleepReceiptLocked(lastSleepRetryReceipt with
					{
						Armed = false,
						Outcome = outcome
					});
				}
			}
		}
	}

	private void SetDarkWakeReceipt(int gen, SleepRetryReceipt receipt)
	{
		lock (_sleepReportLock)
		{
			if (gen == Volatile.Read(ref _darkWakeGen))
			{
				SetSleepReceiptLocked(receipt);
			}
		}
	}

	private void SetSleepReceiptLocked(SleepRetryReceipt receipt)
	{
		_lastSleepRetryReceipt = receipt;
		DeviceSleepReport? deviceLastSleep = _deviceLastSleep;
		if ((object?)deviceLastSleep != null)
		{
			_deviceLastSleep = deviceLastSleep with
			{
				TimeoutRetry = receipt
			};
			WriteDeviceSleepLogLocked();
		}
		BroadcastEvent("sleepRetryChanged", new
		{
			revision = ++_sleepReceiptRevision,
			receipt = receipt
		});
	}

	private void RecordPendingSleepGameAction(SleepGameActionReceipt? receipt)
	{
		lock (_sleepReportLock)
		{
			_pendingSleepGameReceipt = receipt;
		}
	}

	private void RecordSleepGameAction(long workToken, SleepGameActionReceipt receipt)
	{
		lock (_sleepReportLock)
		{
			if (workToken == Interlocked.Read(ref _devicePowerWorkToken))
			{
				DeviceSleepReport? deviceLastSleep = _deviceLastSleep;
				if ((object?)deviceLastSleep != null)
				{
					_deviceLastSleep = deviceLastSleep with
					{
						GameAction = receipt
					};
					WriteDeviceSleepLogLocked();
				}
			}
		}
	}

	private void ArmSleepTimeoutRetry(string source)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return;
		}
		int timeoutSec = Math.Clamp((_configState.SleepTimeoutRetrySeconds <= 0) ? 240 : _configState.SleepTimeoutRetrySeconds, 60, 600);
		uint? inputTick = WindowsSleepPolicyService.ReadLastInputTick();
		int gen;
		CancellationTokenSource cts;
		lock (_sleepReportLock)
		{
			if (!_displayOffSinceUtc.HasValue)
			{
				return;
			}
			gen = Interlocked.Increment(ref _sleepRetryGen);
			try
			{
				_sleepRetryCts?.Cancel();
				_sleepRetryCts?.Dispose();
			}
			catch
			{
			}
			_sleepRetryCts = (cts = new CancellationTokenSource());
			SetSleepReceiptLocked(new SleepRetryReceipt(Armed: true, timeoutSec, 0, $"已布防（{timeoutSec} 秒内未真正入睡则重试）"));
		}
		SleepInterruptClock? clockAtArm = WindowsSleepObservations.ReadInterruptClock();
		Task.Run(async delegate
		{
			try
			{
				for (int attempt = 1; attempt <= 2; attempt++)
				{
					if (!(await WaitForSleepRetryAsync(darkWake: false, gen, TimeSpan.FromSeconds(timeoutSec), inputTick, WindowsSleepPolicyService.ReadLastInputTick, cts.Token).ConfigureAwait(continueOnCapturedContext: false)))
					{
						break;
					}
					if (cts.IsCancellationRequested)
					{
						break;
					}
					if (gen != Volatile.Read(ref _sleepRetryGen))
					{
						break;
					}
					SleepInterruptClock? current = WindowsSleepObservations.ReadInterruptClock();
					if (SleepQualityEvidence.ProvesSleepGap(clockAtArm, current, TimeSpan.FromSeconds(15.0)))
					{
						SetSleepRetryReceipt(gen, new SleepRetryReceipt(Armed: false, timeoutSec, attempt - 1, "已进入低功耗睡眠，取消重试"));
						break;
					}
					if (WindowsSleepPolicyService.GetUserIdleMilliseconds() < 15000)
					{
						SetSleepRetryReceipt(gen, new SleepRetryReceipt(Armed: false, timeoutSec, attempt - 1, "检测到人工操作，已取消重试（人工唤醒优先）"));
						break;
					}
					bool flag = WindowsSleepPolicyService.TryRequestSystemSleep();
					SetSleepRetryReceipt(gen, new SleepRetryReceipt(flag && attempt < 2, timeoutSec, attempt, flag ? $"超时未睡着，已执行第 {attempt} 次重试入睡" : $"第 {attempt} 次重试调用系统睡眠失败"));
					if (!flag)
					{
						break;
					}
				}
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex2)
			{
				SetSleepRetryReceipt(gen, new SleepRetryReceipt(Armed: false, timeoutSec, 0, "重试流程中断：" + ex2.GetType().Name));
			}
		});
	}

	private void CancelSleepTimeoutRetry(string reason, int? owner = null)
	{
		lock (_sleepReportLock)
		{
			if (_sleepRetryCts != null && (!owner.HasValue || owner == _sleepRetryGen))
			{
				Interlocked.Increment(ref _sleepRetryGen);
				try
				{
					_sleepRetryCts.Cancel();
					_sleepRetryCts.Dispose();
				}
				catch
				{
				}
				_sleepRetryCts = null;
				SleepRetryReceipt? lastSleepRetryReceipt = _lastSleepRetryReceipt;
				if ((object?)lastSleepRetryReceipt != null && lastSleepRetryReceipt.Armed && lastSleepRetryReceipt.TimeoutSeconds != 20)
				{
					string outcome = reason switch
					{
						"user-input" => "已检测到操作或无法核验空闲，取消超时重试", 
						"entered-sleep" => "已成功入睡唤醒，超时重试已自动解除", 
						"user-display-wake" => "检测到屏幕点亮，已取消超时重试", 
						_ => "已取消超时重试", 
					};
					SetSleepReceiptLocked(lastSleepRetryReceipt with
					{
						Armed = false,
						Outcome = outcome
					});
				}
			}
		}
	}

	private void SetSleepRetryReceipt(int gen, SleepRetryReceipt receipt)
	{
		lock (_sleepReportLock)
		{
			if (gen == Volatile.Read(ref _sleepRetryGen))
			{
				SetSleepReceiptLocked(receipt);
			}
		}
	}

	private static (double? Wh, bool Battery) ReadSleepBattery(SystemControlState? sys, DateTime now)
	{
		if (sys == null || !sys.HasBattery || sys.BatteryObservationUtc == DateTime.MinValue || now - sys.BatteryObservationUtc > TimeSpan.FromSeconds(20.0) || sys.BatteryObservationUtc > now)
		{
			return (Wh: null, Battery: false);
		}
		return (Wh: (sys.BatteryRemainingWh > 0.0) ? new double?(sys.BatteryRemainingWh) : null, Battery: sys.BatteryAcLineKnown && !sys.IsAcOnline);
	}

	private void NoteDeviceSuspend(DateTime now)
	{
		lock (_sleepReportLock)
		{
			(double? Wh, bool Battery) tuple = ReadSleepBattery(_systemSnapshotLatest, now);
			double? item = tuple.Wh;
			bool item2 = tuple.Battery;
			_sleepBefore = (now, item, item2, _activeRuntimeGame?.IsCurrentlyRunning ?? false);
		}
	}

	private void NoteDeviceResume(DateTime now, string source)
	{
		lock (_sleepReportLock)
		{
			(DateTime, double?, bool, bool)? sleepBefore = _sleepBefore;
			_sleepBefore = null;
			_sleepFileLoaded = true;
			_deviceLastSleep = DeviceSleepReport.FromTransition(sleepBefore?.Item1, now, source, sleepBefore?.Item2, sleepBefore?.Item4 ?? false, sleepBefore?.Item3 ?? false);
			DeviceSleepReport? deviceLastSleep = _deviceLastSleep;
			if ((object?)deviceLastSleep != null)
			{
				bool flag = _configState.ResumeFanPolicy;
				if (flag)
				{
					string fanMode = _configState.FanMode;
					flag = ((fanMode == "curve" || fanMode == "manual") ? true : false);
				}
				_deviceLastSleep = deviceLastSleep with
				{
					DeviceRecovery = SleepRecoveryReport.Planned(flag, _configState.ResumeBatteryLimit && _configState.BatteryChargeLimitEnabled, _configState.ResumeDockTuning && IsBoundEgpuAutoRestoreEnabled && _configState.EgpuHasAppliedIntent).AwaitDockPresence(),
					GameAction = _pendingSleepGameReceipt,
					TimeoutRetry = _lastSleepRetryReceipt
				};
			}
			_pendingSleepGameReceipt = null;
			_sleepBatteryPending = (object?)_deviceLastSleep != null;
			WriteDeviceSleepLogLocked();
		}
		BroadcastEventToMode("sleepReportSessionChanged", new
		{
			resumedUtc = now
		}, "console");
	}

	private void ObserveWakeDock(long token, string state)
	{
		string state2 = state;
		RecordDeviceRecovery(token, (SleepRecoveryReport last) => last.WithDockPresence(state2));
	}

	private void RecordDeviceRecovery(long workToken, Func<SleepRecoveryReport, SleepRecoveryReport> record)
	{
		lock (_sleepReportLock)
		{
			if (workToken != Interlocked.Read(ref _devicePowerWorkToken))
			{
				return;
			}
			DeviceSleepReport? deviceLastSleep = _deviceLastSleep;
			if ((object?)deviceLastSleep == null)
			{
				return;
			}
			SleepRecoveryReport? deviceRecovery = deviceLastSleep.DeviceRecovery;
			if ((object?)deviceRecovery != null)
			{
				SleepRecoveryReport sleepRecoveryReport = record(deviceRecovery);
				if (!(sleepRecoveryReport == deviceRecovery))
				{
					_deviceLastSleep = deviceLastSleep with
					{
						DeviceRecovery = sleepRecoveryReport
					};
					WriteDeviceSleepLogLocked();
					BroadcastEvent("sleepRecoveryChanged", new
					{
						resumedUtc = deviceLastSleep.ResumedUtc,
						deviceRecovery = sleepRecoveryReport
					});
				}
			}
		}
	}

	private void TickDeviceSleepEvidence(SystemControlState sys, DateTime now)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return;
		}
		Volatile.Write(ref _dockGameObservation, new DockGameObservation(sys, now));
		if (!sys.HardwareService.ServiceRunning)
		{
			Interlocked.Exchange(ref _resumeOptionsSent, 0);
		}
		else if (sys.HardwareService.DaemonVersion >= 8 && Interlocked.CompareExchange(ref _resumeOptionsSent, 1, 0) == 0)
		{
			Task.Run(delegate
			{
				if (!PushResumeOptions())
				{
					Interlocked.Exchange(ref _resumeOptionsSent, 0);
				}
			});
		}
		lock (_sleepReportLock)
		{
			if (!_sleepBatteryPending)
			{
				return;
			}
			DeviceSleepReport? deviceLastSleep = _deviceLastSleep;
			if ((object?)deviceLastSleep == null)
			{
				return;
			}
			if (now < deviceLastSleep.ResumedUtc || now - deviceLastSleep.ResumedUtc > TimeSpan.FromSeconds(30.0))
			{
				_sleepBatteryPending = false;
				return;
			}
			var (afterWh, afterOnBattery) = ReadSleepBattery(sys, now);
			if (afterWh.HasValue && sys.BatteryObservationUtc >= deviceLastSleep.ResumedUtc)
			{
				_deviceLastSleep = deviceLastSleep.WithBattery(afterWh, afterOnBattery);
				_sleepBatteryPending = false;
				WriteDeviceSleepLogLocked();
			}
		}
	}

	private void WriteDeviceSleepLogLocked()
	{
		try
		{
			string deviceSleepLogPath = DeviceSleepLogPath;
			Directory.CreateDirectory(Path.GetDirectoryName(deviceSleepLogPath) ?? throw new IOException("Missing path component."));
			string text = deviceSleepLogPath + ".tmp";
			File.WriteAllText(text, JsonSerializer.Serialize(_deviceLastSleep, JsonOptions));
			File.Move(text, deviceSleepLogPath, overwrite: true);
		}
		catch (Exception ex)
		{
			LogDiag("sleep report save: " + ex.GetType().Name);
		}
	}

	private object BuildDeviceSleepReport(bool readWindowsEvidence = false)
	{
		DeviceSleepReport? deviceLastSleep;
		bool sleepBatteryPending;
		lock (_sleepReportLock)
		{
			if (!_sleepFileLoaded && !IsVerifyOrCaptureCliRun)
			{
				_sleepFileLoaded = true;
				try
				{
					string deviceSleepLogPath = DeviceSleepLogPath;
					if (File.Exists(deviceSleepLogPath))
					{
						long length = new FileInfo(deviceSleepLogPath).Length;
						if (length > 0 && length <= 16384)
						{
							_deviceLastSleep = JsonSerializer.Deserialize<DeviceSleepReport>(File.ReadAllText(deviceSleepLogPath), JsonOptions);
							SleepRetryReceipt? sleepRetryReceipt = _deviceLastSleep?.TimeoutRetry;
							if ((object?)sleepRetryReceipt != null && sleepRetryReceipt.Armed && _darkWakeCts == null && _sleepRetryCts == null)
							{
								SetSleepReceiptLocked(sleepRetryReceipt with
								{
									Armed = false,
									Outcome = "程序已重新启动，旧的自动回睡任务未运行。"
								});
							}
						}
					}
				}
				catch
				{
					_deviceLastSleep = null;
				}
			}
			deviceLastSleep = _deviceLastSleep;
			sleepBatteryPending = _sleepBatteryPending;
		}
		WindowsWakeEvidence windows = ((readWindowsEvidence && !IsVerifyOrCaptureCliRun) ? WindowsSleepObservations.ReadWake(deviceLastSleep) : new WindowsWakeEvidence("not-queried"));
		bool flag = readWindowsEvidence && !IsVerifyOrCaptureCliRun;
		SleepHistorySummary? history = (flag ? WindowsSleepHistory.ReadHistory(DateTime.UtcNow) : null);
		SleepSupport? support = (flag ? WindowsSleepHistory.ReadSupport() : null);
		Standby507Result standby = WindowsStandby507Reader.Read(flag, deviceLastSleep);
		return new
		{
			report = deviceLastSleep,
			pending = sleepBatteryPending,
			standby507 = standby,
			evidenceReadAtUtc = (flag ? new DateTime?(DateTime.UtcNow) : null),
			acceptance = SleepQualityEvidence.Build(deviceLastSleep, sleepBatteryPending, windows),
			history = history,
			support = support,
			fan = _configState.ResumeFanPolicy,
			charge = _configState.ResumeBatteryLimit,
			dock = _configState.ResumeDockTuning,
			daemonV8 = ((_systemSnapshotLatest?.HardwareService.DaemonVersion ?? 0) >= 8)
		};
	}

	private void ConfigureAudioEpoch(bool requested)
	{
		lock (_audioEpochGate)
		{
			if (!requested)
			{
				_audioEpoch?.Dispose();
				_audioEpoch = null;
				_audioEpochStatus = "off";
			}
			else if (_audioEpoch == null)
			{
				string status;
				ModernStandbyEpoch? audioEpoch = ModernStandbyEpoch.Subscribe(delegate(bool hold)
				{
					_audioHaptics.SetEpochYield(hold);
					_audioEpochStatus = (hold ? "audio-yield-requested" : "listening");
				}, out status);
				_audioEpoch = audioEpoch;
				bool flag = status != "listening";
				if (!flag)
				{
					string audioEpochStatus = _audioEpochStatus;
					flag = ((audioEpochStatus == "off" || audioEpochStatus == "signal-unverified") ? true : false);
				}
				if (flag)
				{
					_audioEpochStatus = status;
				}
			}
		}
	}

	private void RestoreWakeDevicesAfterGuardDisabled(ref bool restored, ref string detail)
	{
		restored = TryRestoreSleepWakeDevicesOnDisable(out detail);
	}

	private bool PushResumeOptions()
	{
		return _systemController.HardwareClient.SetResumePolicy(_configState.ResumeFanPolicy, _configState.ResumeBatteryLimit, _configState.SleepGuardEnabled);
	}

	private object SaveDeviceResumeChoices(JsonElement payload)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			throw new InvalidOperationException("离线检查模式不会修改恢复偏好。");
		}
		JsonElement value = default(JsonElement);
		JsonElement value2;
		bool flag = !payload.TryGetProperty("name", out value2) || value2.ValueKind != JsonValueKind.String || !payload.TryGetProperty("enabled", out value);
		if (!flag)
		{
			flag = (int)(value.ValueKind - 5) > 1;
		}
		if (flag)
		{
			throw new InvalidOperationException("恢复项目无效。");
		}
		lock (_saveGate)
		{
			(bool, bool, bool) tuple = (_configState.ResumeFanPolicy, _configState.ResumeBatteryLimit, _configState.ResumeDockTuning);
			switch (value2.GetString())
			{
			case "fan":
				_configState.ResumeFanPolicy = value.GetBoolean();
				break;
			case "charge":
				_configState.ResumeBatteryLimit = value.GetBoolean();
				break;
			case "dock":
				_configState.ResumeDockTuning = value.GetBoolean();
				break;
			default:
				throw new InvalidOperationException("未知恢复项目。");
			}
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				(_configState.ResumeFanPolicy, _configState.ResumeBatteryLimit, _configState.ResumeDockTuning) = tuple;
				throw;
			}
		}
		bool flag2 = PushResumeOptions();
		Interlocked.Exchange(ref _resumeOptionsSent, flag2 ? 1 : 0);
		if (_configState.ResumeFanPolicy)
		{
			Volatile.Write(ref _fanResumeHeld, 0);
		}
		if (_configState.ResumeDockTuning)
		{
			Volatile.Write(ref _dockResumeHeld, 0);
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			synced = flag2,
			state = BuildDeviceSleepReport()
		};
	}

	private object BuildSleepCenterState(bool readWindowsEvidence = false)
	{
		WindowsSleepPolicySnapshot policy = (IsVerifyOrCaptureCliRun ? new WindowsSleepPolicySnapshot
		{
			Error = "离线检查模式不读取电源方案"
		} : WindowsSleepPolicyService.ReadCurrentPolicy());
		object reportState = BuildDeviceSleepReport(readWindowsEvidence);
		FrozenGameRecord? sleepFrozenGame = _toolbox.GetSleepFrozenGame();
		SleepRetryReceipt? lastSleepRetryReceipt;
		long sleepReceiptRevision;
		lock (_sleepReportLock)
		{
			lastSleepRetryReceipt = _lastSleepRetryReceipt;
			sleepReceiptRevision = _sleepReceiptRevision;
		}
		return new
		{
			ok = true,
			policy = policy,
			reportState = reportState,
			s0GuardStatus = _audioEpochStatus,
			prefs = new
			{
				sleepGuardEnabled = _configState.SleepGuardEnabled,
				sleepAutoPauseGame = _configState.SleepAutoPauseGame,
				sleepTimeoutRetryEnabled = _configState.SleepTimeoutRetryEnabled,
				sleepTimeoutRetrySeconds = _configState.SleepTimeoutRetrySeconds,
				sleepStrictSuspendOnly = _configState.SleepStrictSuspendOnly,
				sleepDarkWakeAutoResleep = _configState.SleepDarkWakeAutoResleep,
				resumeFanPolicy = _configState.ResumeFanPolicy,
				resumeBatteryLimit = _configState.ResumeBatteryLimit,
				resumeDockTuning = _configState.ResumeDockTuning
			},
			sleepFrozen = ((sleepFrozenGame == null) ? null : new { sleepFrozenGame.Pid, sleepFrozenGame.GameName, sleepFrozenGame.FrozenAtUtc }),
			deferredGameResume = _deferredGameResumePending,
			retryState = lastSleepRetryReceipt,
			retryRevision = sleepReceiptRevision,
			displayOff = _displayOffSinceUtc.HasValue
		};
	}

	private object SaveSleepPolicy(JsonElement payload)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			throw new InvalidOperationException("离线检查模式不会修改 Windows 电源方案。");
		}
		WindowsSleepPolicyApplyResult windowsSleepPolicyApplyResult = WindowsSleepPolicyService.ApplyPolicy(new WindowsSleepPolicyPatch
		{
			AcPowerButton = ReadNullableInt(payload, "acPowerButton"),
			DcPowerButton = ReadNullableInt(payload, "dcPowerButton"),
			AcDisplayTimeoutSec = ReadNullableInt(payload, "acDisplayTimeoutSec"),
			DcDisplayTimeoutSec = ReadNullableInt(payload, "dcDisplayTimeoutSec"),
			AcSleepTimeoutSec = ReadNullableInt(payload, "acSleepTimeoutSec"),
			DcSleepTimeoutSec = ReadNullableInt(payload, "dcSleepTimeoutSec"),
			AcHibernateTimeoutSec = ReadNullableInt(payload, "acHibernateTimeoutSec"),
			DcHibernateTimeoutSec = ReadNullableInt(payload, "dcHibernateTimeoutSec"),
			AcRequireWakePassword = ReadNullableBool(payload, "acRequireWakePassword"),
			DcRequireWakePassword = ReadNullableBool(payload, "dcRequireWakePassword"),
			AcStandbyNetwork = ReadNullableInt(payload, "acStandbyNetwork"),
			DcStandbyNetwork = ReadNullableInt(payload, "dcStandbyNetwork"),
			AcLidAction = ReadNullableInt(payload, "acLidAction"),
			DcLidAction = ReadNullableInt(payload, "dcLidAction"),
			AcPcieAspm = ReadNullableInt(payload, "acPcieAspm"),
			DcPcieAspm = ReadNullableInt(payload, "dcPcieAspm"),
			AcUsbSuspend = ReadNullableInt(payload, "acUsbSuspend"),
			DcUsbSuspend = ReadNullableInt(payload, "dcUsbSuspend"),
			AcWakeTimers = ReadNullableInt(payload, "acWakeTimers"),
			DcWakeTimers = ReadNullableInt(payload, "dcWakeTimers")
		});
		return new
		{
			ok = windowsSleepPolicyApplyResult.Ok,
			verified = windowsSleepPolicyApplyResult.Verified,
			message = windowsSleepPolicyApplyResult.Message,
			policy = windowsSleepPolicyApplyResult.Policy
		};
		static bool? ReadNullableBool(JsonElement obj, string key)
		{
			JsonElement value;
			bool flag = obj.TryGetProperty(key, out value);
			if (flag)
			{
				flag = (int)(value.ValueKind - 5) <= 1;
			}
			if (!flag)
			{
				return null;
			}
			return value.GetBoolean();
		}
		static int? ReadNullableInt(JsonElement obj, string key)
		{
			if (!obj.TryGetProperty(key, out var value2) || value2.ValueKind != JsonValueKind.Number || !value2.TryGetInt32(out var value3))
			{
				return null;
			}
			return value3;
		}
	}

	private object SaveSleepPrefs(JsonElement payload)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			throw new InvalidOperationException("离线检查模式不会修改睡眠偏好。");
		}
		lock (_saveGate)
		{
			(bool, bool, bool, int, bool, bool, bool, bool, bool) tuple = (_configState.SleepGuardEnabled, _configState.SleepAutoPauseGame, _configState.SleepTimeoutRetryEnabled, _configState.SleepTimeoutRetrySeconds, _configState.SleepStrictSuspendOnly, _configState.SleepDarkWakeAutoResleep, _configState.ResumeFanPolicy, _configState.ResumeBatteryLimit, _configState.ResumeDockTuning);
			bool flag = payload.TryGetProperty("sleepGuardEnabled", out var value);
			if (flag)
			{
				flag = (int)(value.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				_configState.SleepGuardEnabled = value.GetBoolean();
			}
			flag = payload.TryGetProperty("sleepAutoPauseGame", out var value2);
			if (flag)
			{
				flag = (int)(value2.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				_configState.SleepAutoPauseGame = value2.GetBoolean();
			}
			flag = payload.TryGetProperty("sleepTimeoutRetryEnabled", out var value3);
			if (flag)
			{
				flag = (int)(value3.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				_configState.SleepTimeoutRetryEnabled = value3.GetBoolean();
			}
			if (payload.TryGetProperty("sleepTimeoutRetrySeconds", out var value4) && value4.ValueKind == JsonValueKind.Number && value4.TryGetInt32(out var value5))
			{
				_configState.SleepTimeoutRetrySeconds = ((value5 == 180 || value5 == 240 || value5 == 300) ? value5 : Math.Clamp(value5, 60, 600));
			}
			flag = payload.TryGetProperty("sleepStrictSuspendOnly", out var value6);
			if (flag)
			{
				flag = (int)(value6.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				_configState.SleepStrictSuspendOnly = value6.GetBoolean();
			}
			flag = payload.TryGetProperty("sleepDarkWakeAutoResleep", out var value7);
			if (flag)
			{
				flag = (int)(value7.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				_configState.SleepDarkWakeAutoResleep = value7.GetBoolean();
			}
			flag = payload.TryGetProperty("resumeFanPolicy", out var value8);
			if (flag)
			{
				flag = (int)(value8.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				_configState.ResumeFanPolicy = value8.GetBoolean();
			}
			flag = payload.TryGetProperty("resumeBatteryLimit", out var value9);
			if (flag)
			{
				flag = (int)(value9.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				_configState.ResumeBatteryLimit = value9.GetBoolean();
			}
			flag = payload.TryGetProperty("resumeDockTuning", out var value10);
			if (flag)
			{
				flag = (int)(value10.ValueKind - 5) <= 1;
			}
			if (flag)
			{
				_configState.ResumeDockTuning = value10.GetBoolean();
			}
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				AppSettings configState = _configState;
				AppSettings configState2 = _configState;
				AppSettings configState3 = _configState;
				AppSettings configState4 = _configState;
				AppSettings configState5 = _configState;
				AppSettings configState6 = _configState;
				AppSettings configState7 = _configState;
				AppSettings configState8 = _configState;
				AppSettings configState9 = _configState;
				(bool, bool, bool, int, bool, bool, bool, bool, bool) tuple2 = tuple;
				configState.SleepGuardEnabled = tuple2.Item1;
				configState2.SleepAutoPauseGame = tuple2.Item2;
				configState3.SleepTimeoutRetryEnabled = tuple2.Item3;
				configState4.SleepTimeoutRetrySeconds = tuple2.Item4;
				configState5.SleepStrictSuspendOnly = tuple2.Item5;
				configState6.SleepDarkWakeAutoResleep = tuple2.Item6;
				configState7.ResumeFanPolicy = tuple2.Item7;
				configState8.ResumeBatteryLimit = tuple2.Rest.Item1;
				configState9.ResumeDockTuning = tuple2.Rest.Item2;
				throw;
			}
		}
		bool flag2 = PushResumeOptions();
		Interlocked.Exchange(ref _resumeOptionsSent, flag2 ? 1 : 0);
		if (_configState.ResumeFanPolicy)
		{
			Volatile.Write(ref _fanResumeHeld, 0);
		}
		if (_configState.ResumeDockTuning)
		{
			Volatile.Write(ref _dockResumeHeld, 0);
		}
		BroadcastStateSnapshot();
		bool restored = true;
		string detail = string.Empty;
		JsonElement value11;
		bool flag3 = payload.TryGetProperty("sleepGuardEnabled", out value11);
		if (flag3)
		{
			flag3 = (int)(value11.ValueKind - 5) <= 1;
		}
		if (flag3)
		{
			ConfigureAudioEpoch(_configState.SleepGuardEnabled);
			if (!_configState.SleepGuardEnabled)
			{
				RestoreWakeDevicesAfterGuardDisabled(ref restored, ref detail);
			}
		}
		if (!_configState.SleepTimeoutRetryEnabled)
		{
			CancelSleepTimeoutRetry("disabled");
		}
		if (!_configState.SleepDarkWakeAutoResleep)
		{
			CancelDarkWakeAutoResleep("disabled");
		}
		return new
		{
			ok = true,
			synced = flag2,
			wakeRestored = restored,
			message = (restored ? "睡眠设置已保存" : ("偏好已保存；设备唤醒还原未完成：" + detail)),
			state = BuildSleepCenterState()
		};
	}

	private object TriggerSleepNow()
	{
		if (IsVerifyOrCaptureCliRun)
		{
			throw new InvalidOperationException("离线检查模式不会触发系统睡眠。");
		}
		long manualTicket = PrepareSystemPowerSuspend("ManualSleepButton", manual: true);
		if (manualTicket == 0) return new { ok = false, message = "已有电源状态切换，本次未重复发起睡眠。" };
		bool rolledBack = false;
		bool flag = WindowsSleepPolicyService.TryRequestSystemSleep();
		if (!flag)
		{
			if (_sleepRequestOwnership.Reject(manualTicket, () => _bridgeDevicePowerGate.TryResume(DateTime.UtcNow)))
			{
				rolledBack = true;
				CancelSleepTimeoutRetry("sleep-request-rejected");
				InvalidatePowerWrites(suspended: false);
				Volatile.Write(ref _fanResumeHeld, 0);
				Volatile.Write(ref _dockResumeHeld, 0);
				Volatile.Write(ref _egpuSuspended, 0);
				if (_toolbox.HasSleepFrozenGame)
				{
					try
					{
						_toolbox.ResumeGameAfterSleep();
					}
					catch
					{
					}
				}
				try
				{
					_systemController.HardwareClient.NotifyPowerState("resume", "SleepRejectedRollback");
				}
				catch
				{
				}
				BroadcastStateSnapshot();
			}
		}
		return new
		{
			ok = flag,
			message = (flag ? "正在进入系统睡眠…" : rolledBack ? "系统拒绝了睡眠请求，已撤销本次准备。" : "系统拒绝了本次请求；已有新的电源状态，未改动。")
		};
	}

	private object BuildBatteryHealthDetails(JsonElement payload)
	{
		BatteryHealthReading batteryHealthReading = _systemController.ReadBatteryHealth();
		int num = ReadPayloadInt(payload, "minutes", 120);
		BatteryBudget budget = BatteryHealthPolicy.ForMinutes(batteryHealthReading, num);
		return new
		{
			health = batteryHealthReading,
			budget = budget,
			minutes = num
		};
	}

	private Dictionary<string, string> BuildFanCurveVersions()
	{
		lock (_saveGate)
		{
			return _fanCurveVersions.Observe(_configState.FanCurves);
		}
	}

	private object SaveFanCurveEdit(JsonElement payload)
	{
		JsonElement value = default(JsonElement);
		JsonElement value2 = default(JsonElement);
		JsonElement value3 = default(JsonElement);
		bool flag = payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("curveId", out value) || value.ValueKind != JsonValueKind.String || !payload.TryGetProperty("version", out value2) || value2.ValueKind != JsonValueKind.String || !payload.TryGetProperty("points", out value3) || value3.ValueKind != JsonValueKind.Array;
		if (!flag)
		{
			int arrayLength = value3.GetArrayLength();
			flag = ((arrayLength < 1 || arrayLength > 91) ? true : false);
		}
		if (flag)
		{
			return new
			{
				ok = false,
				message = "原曲线版本或数据缺失，请重新载入后再保存。"
			};
		}
		List<FanCurvePoint>? list = JsonSerializer.Deserialize<List<FanCurvePoint>>(value3.GetRawText(), JsonOptions);
		if (list == null || list.Any((FanCurvePoint p) => p == null))
		{
			return new
			{
				ok = false,
				message = "曲线数据无效，草稿未覆盖原曲线。"
			};
		}
		lock (_saveGate)
		{
			string? id = value.GetString();
			List<FanCurveProfile> fanCurves = _configState.FanCurves;
			List<FanCurveProfile>? list2 = id != null && value2.GetString() is string version ? _fanCurveVersions.TryEdit(fanCurves, id, version, list) : null;
			if (list2 == null || id == null)
			{
				return new
				{
					ok = false,
					conflict = true,
					message = "这条曲线已在别处修改。草稿保留；请先重新载入已保存版本，再决定使用哪一份。"
				};
			}
			FanCurveProfile fanCurveProfile = list2.Single((FanCurveProfile c) => c.Id == id);
			_configState.FanCurves = list2;
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				_configState.FanCurves = fanCurves;
				throw;
			}
			Dictionary<string, string> dictionary = _fanCurveVersions.Observe(list2);
			bool flag2 = _configState.FanMode == "curve" && _configState.ActiveFanCurveId == id;
			SystemControlState state = _systemController.GetState(flag2);
			bool flag3 = false;
			bool flag4 = false;
			if (flag2 && state.HardwareService.ServiceRunning)
			{
				(bool, string, HardwareDaemonStatus) tuple = _systemController.HardwareClient.SetFan("curve", _configState.ManualFanPercent, SafeFanTemp(state.CpuTempC, state.GpuTempC), fanCurveProfile.Points, _configState.FanRiseDelaySeconds, _configState.ExternalFanControl, _configState.ExternalFanMode, _configState.ExternalFanPercent);
				flag3 = tuple.Item1;
				flag4 = flag3 && tuple.Item3.FanCommandState == "control-readback";
				state = _systemController.GetState(includeHardwareRefresh: true);
				BroadcastSystemState(state);
			}
			BroadcastStateSnapshot();
			string message = ((!flag2) ? "仅保存了这条曲线，当前风扇模式和活动曲线未改变。" : (flag4 ? "曲线已保存 · 控制值已读回；实际转速以 RPM 读数为准。" : (flag3 ? "曲线已保存 · 控制服务已接收，尚未确认实际控制值。" : "曲线已保存 · 控制服务未确认应用。")));
			return new
			{
				ok = true,
				hardwareApplied = flag4,
				controlReceived = flag3,
				message = message,
				version = dictionary[id],
				activeCurve = fanCurveProfile,
				systemControl = state
			};
		}
	}

	private object ResetFanCurveEdit(JsonElement payload)
	{
		JsonElement value;
		string id = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("curveId", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? string.Empty).Trim() : string.Empty);
		if (string.IsNullOrEmpty(id))
		{
			return new
			{
				ok = false,
				message = "未指定要恢复默认值的风扇曲线。"
			};
		}
		lock (_saveGate)
		{
			List<FanCurveProfile> source = FanCurveEvaluator.CreateDefaultCurves();
			FanCurveProfile fanCurveProfile = source.FirstOrDefault((FanCurveProfile c) => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) ?? source.First((FanCurveProfile c) => c.Id == "linear_60");
			List<FanCurveProfile> list = FanCurveEvaluator.NormalizeCurves(_configState.FanCurves);
			int num = list.FindIndex((FanCurveProfile c) => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
			if (num < 0)
			{
				return new
				{
					ok = false,
					message = "未找到该风扇曲线。"
				};
			}
			bool flag = BuiltInFanCurveIds.Contains(id);
			FanCurveProfile fanCurveProfile2 = new FanCurveProfile
			{
				Id = list[num].Id,
				Name = (flag ? fanCurveProfile.Name : list[num].Name),
				Points = FanCurveEvaluator.NormalizePoints(fanCurveProfile.Points)
			};
			List<FanCurveProfile> fanCurves = _configState.FanCurves;
			list[num] = fanCurveProfile2;
			_configState.FanCurves = list;
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				_configState.FanCurves = fanCurves;
				throw;
			}
			Dictionary<string, string> dictionary = _fanCurveVersions.Observe(list);
			bool flag2 = _configState.FanMode == "curve" && string.Equals(_configState.ActiveFanCurveId, fanCurveProfile2.Id, StringComparison.OrdinalIgnoreCase);
			SystemControlState state = _systemController.GetState(flag2);
			bool hardwareApplied = false;
			if (flag2 && state.HardwareService.ServiceRunning)
			{
				(bool, string, HardwareDaemonStatus) tuple = _systemController.HardwareClient.SetFan("curve", _configState.ManualFanPercent, SafeFanTemp(state.CpuTempC, state.GpuTempC), fanCurveProfile2.Points, _configState.FanRiseDelaySeconds, _configState.ExternalFanControl, _configState.ExternalFanMode, _configState.ExternalFanPercent);
				hardwareApplied = tuple.Item1 && tuple.Item3.FanCommandState == "control-readback";
				state = _systemController.GetState(includeHardwareRefresh: true);
				BroadcastSystemState(state);
			}
			BroadcastStateSnapshot();
			return new
			{
				ok = true,
				hardwareApplied = hardwareApplied,
				message = (flag ? ("已将「" + fanCurveProfile2.Name + "」恢复为最新官方默认曲线") : ("已将「" + fanCurveProfile2.Name + "」重置为标准线性曲线")),
				version = dictionary[fanCurveProfile2.Id],
				activeCurve = fanCurveProfile2,
				settings = _configState.ForUi(),
				fanCurveVersions = dictionary,
				systemControl = state
			};
		}
	}

	private object CreateFanCurveEdit(JsonElement payload)
	{
		lock (_saveGate)
		{
			List<FanCurveProfile> list = FanCurveEvaluator.NormalizeCurves(_configState.FanCurves);
			if (list.Count >= 8)
			{
				return new
				{
					ok = false,
					message = "最多保存 8 套温控曲线（含 3 套内置预设），请先删除不用的自定义曲线。"
				};
			}
			JsonElement value;
			string text = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("name", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? string.Empty).Trim() : string.Empty);
			JsonElement value2;
			string activeId = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("sourceCurveId", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? string.Empty).Trim() : _configState.ActiveFanCurveId);
			JsonElement value3;
			bool flag = payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("activate", out value3) || value3.ValueKind != JsonValueKind.False;
			List<FanCurvePoint>? list2 = null;
			if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("points", out var value4) && value4.ValueKind == JsonValueKind.Array)
			{
				list2 = JsonSerializer.Deserialize<List<FanCurvePoint>>(value4.GetRawText(), JsonOptions);
			}
			if (list2 == null)
			{
				list2 = FanCurveEvaluator.ResolveActiveCurve(list, activeId).Points;
			}
			int customNum = 1;
			while (list.Any((FanCurveProfile c) => string.Equals(c.Id, $"custom_{customNum}", StringComparison.OrdinalIgnoreCase) || string.Equals(c.Name, $"自定义曲线 {customNum}", StringComparison.OrdinalIgnoreCase)))
			{
				customNum++;
			}
			string id = $"custom_{customNum}";
			string name = (string.IsNullOrWhiteSpace(text) ? $"自定义曲线 {customNum}" : ((text.Length > 20) ? text.Substring(0, 20) : text));
			FanCurveProfile fanCurveProfile = new FanCurveProfile
			{
				Id = id,
				Name = name,
				Points = FanCurveEvaluator.NormalizePoints(list2)
			};
			List<FanCurveProfile> fanCurves = _configState.FanCurves;
			string activeFanCurveId = _configState.ActiveFanCurveId;
			list.Add(fanCurveProfile);
			_configState.FanCurves = list;
			if (flag)
			{
				_configState.ActiveFanCurveId = fanCurveProfile.Id;
			}
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				_configState.FanCurves = fanCurves;
				_configState.ActiveFanCurveId = activeFanCurveId;
				throw;
			}
			Dictionary<string, string> dictionary = _fanCurveVersions.Observe(list);
			bool flag2 = flag && _configState.FanMode == "curve";
			SystemControlState state = _systemController.GetState(flag2);
			bool hardwareApplied = false;
			if (flag2 && state.HardwareService.ServiceRunning)
			{
				(bool, string, HardwareDaemonStatus) tuple = _systemController.HardwareClient.SetFan("curve", _configState.ManualFanPercent, SafeFanTemp(state.CpuTempC, state.GpuTempC), fanCurveProfile.Points, _configState.FanRiseDelaySeconds, _configState.ExternalFanControl, _configState.ExternalFanMode, _configState.ExternalFanPercent);
				hardwareApplied = tuple.Item1 && tuple.Item3.FanCommandState == "control-readback";
				state = _systemController.GetState(includeHardwareRefresh: true);
				BroadcastSystemState(state);
			}
			BroadcastStateSnapshot();
			return new
			{
				ok = true,
				hardwareApplied = hardwareApplied,
				message = "已新建「" + fanCurveProfile.Name + "」",
				version = dictionary[fanCurveProfile.Id],
				activeCurve = fanCurveProfile,
				settings = _configState.ForUi(),
				fanCurveVersions = dictionary,
				systemControl = state
			};
		}
	}

	private object RenameFanCurveEdit(JsonElement payload)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("curveId", out var value) || value.ValueKind != JsonValueKind.String || !payload.TryGetProperty("name", out var value2) || value2.ValueKind != JsonValueKind.String)
		{
			return new
			{
				ok = false,
				message = "缺少曲线编号或新名称。"
			};
		}
		string id = (value.GetString() ?? string.Empty).Trim();
		string text = (value2.GetString() ?? string.Empty).Trim();
		if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(text))
		{
			return new
			{
				ok = false,
				message = "曲线名称不能为空。"
			};
		}
		if (text.Length > 20)
		{
			text = text.Substring(0, 20);
		}
		lock (_saveGate)
		{
			List<FanCurveProfile> list = FanCurveEvaluator.NormalizeCurves(_configState.FanCurves);
			FanCurveProfile? fanCurveProfile = list.FirstOrDefault((FanCurveProfile c) => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
			if (fanCurveProfile == null)
			{
				return new
				{
					ok = false,
					message = "未找到要重命名的曲线。"
				};
			}
			List<FanCurveProfile> fanCurves = _configState.FanCurves;
			fanCurveProfile.Name = text;
			_configState.FanCurves = list;
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				_configState.FanCurves = fanCurves;
				throw;
			}
			Dictionary<string, string> dictionary = _fanCurveVersions.Observe(list);
			BroadcastStateSnapshot();
			return new
			{
				ok = true,
				message = "曲线已重命名为「" + text + "」",
				version = dictionary[fanCurveProfile.Id],
				activeCurve = fanCurveProfile,
				settings = _configState.ForUi(),
				fanCurveVersions = dictionary
			};
		}
	}

	private object DeleteFanCurveEdit(JsonElement payload)
	{
		JsonElement value;
		string id = ((payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("curveId", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? string.Empty).Trim() : string.Empty);
		if (string.IsNullOrEmpty(id))
		{
			return new
			{
				ok = false,
				message = "未指定要删除的曲线。"
			};
		}
		if (BuiltInFanCurveIds.Contains(id))
		{
			return new
			{
				ok = false,
				message = "内置预设曲线不可删除，可使用「恢复默认」还原。"
			};
		}
		lock (_saveGate)
		{
			List<FanCurveProfile> list = FanCurveEvaluator.NormalizeCurves(_configState.FanCurves);
			if (list.RemoveAll((FanCurveProfile c) => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) == 0)
			{
				return new
				{
					ok = false,
					message = "该自定义曲线已不存在。"
				};
			}
			List<FanCurveProfile> fanCurves = _configState.FanCurves;
			string activeFanCurveId = _configState.ActiveFanCurveId;
			bool flag = string.Equals(_configState.ActiveFanCurveId, id, StringComparison.OrdinalIgnoreCase);
			if (flag)
			{
				_configState.ActiveFanCurveId = list.FirstOrDefault((FanCurveProfile c) => c.Id == "linear_60")?.Id ?? list[0].Id;
			}
			_configState.FanCurves = list;
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				_configState.FanCurves = fanCurves;
				_configState.ActiveFanCurveId = activeFanCurveId;
				throw;
			}
			Dictionary<string, string> dictionary = _fanCurveVersions.Observe(list);
			FanCurveProfile fanCurveProfile = FanCurveEvaluator.ResolveActiveCurve(list, _configState.ActiveFanCurveId);
			bool flag2 = flag && _configState.FanMode == "curve";
			SystemControlState state = _systemController.GetState(flag2);
			if (flag2 && state.HardwareService.ServiceRunning)
			{
				_systemController.HardwareClient.SetFan("curve", _configState.ManualFanPercent, SafeFanTemp(state.CpuTempC, state.GpuTempC), fanCurveProfile.Points, _configState.FanRiseDelaySeconds, _configState.ExternalFanControl, _configState.ExternalFanMode, _configState.ExternalFanPercent);
				state = _systemController.GetState(includeHardwareRefresh: true);
				BroadcastSystemState(state);
			}
			BroadcastStateSnapshot();
			return new
			{
				ok = true,
				message = (flag ? ("已删除自定义曲线，并切回「" + fanCurveProfile.Name + "」") : "已删除自定义曲线"),
				activeCurve = fanCurveProfile,
				version = dictionary[fanCurveProfile.Id],
				settings = _configState.ForUi(),
				fanCurveVersions = dictionary,
				systemControl = state
			};
		}
	}

	internal void CaptureDockTimeline(string phase)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return;
		}
		EgpuReadinessTracker.Status egpuReadiness = GetEgpuReadiness();
		NvidiaDriverSnapshot nvidiaDriverSnapshot = NvidiaDriverControl.Probe();
		string[]? windowsDisplayPaths = SystemControlService.ReadActiveDisplayNames();
		DockTimelineEntry dockTimelineEntry = new DockTimelineEntry(DateTimeOffset.UtcNow, phase, nvidiaDriverSnapshot.DeviceState, windowsDisplayPaths, (nvidiaDriverSnapshot.DeviceState == "unknown") ? null : new bool?(nvidiaDriverSnapshot.DisplayServiceRunning), (nvidiaDriverSnapshot.DeviceState == "unknown") ? null : new bool?(nvidiaDriverSnapshot.ContainerServiceRunning), egpuReadiness.AutoRestore);
		lock (_dockEvidenceLock)
		{
			DockTimelineEntry? dockTimelineEntry2 = _dockTimeline.LastOrDefault();
			if ((object?)dockTimelineEntry2 == null || !(dockTimelineEntry2.Phase == dockTimelineEntry.Phase) || !(dockTimelineEntry2.Connection == dockTimelineEntry.Connection) || dockTimelineEntry2.DisplayService != dockTimelineEntry.DisplayService || dockTimelineEntry2.ContainerService != dockTimelineEntry.ContainerService || !(dockTimelineEntry2.Tuning == dockTimelineEntry.Tuning) || !(dockTimelineEntry2.WindowsDisplayPaths ?? Array.Empty<string>()).SequenceEqual(dockTimelineEntry.WindowsDisplayPaths ?? Array.Empty<string>()))
			{
				_dockTimeline.Add(dockTimelineEntry);
				if (_dockTimeline.Count > 24)
				{
					_dockTimeline.RemoveAt(0);
				}
			}
		}
	}

	private void AddDockTuningTimeline(string tuning)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return;
		}
		lock (_dockEvidenceLock)
		{
			_dockTimeline.Add(new DockTimelineEntry(DateTimeOffset.UtcNow, "tuning", "unknown", null, null, null, tuning));
			if (_dockTimeline.Count > 24)
			{
				_dockTimeline.RemoveAt(0);
			}
		}
	}

	private List<DockPerformanceSample> ReadDockComparisonsLocked()
	{
		if (_dockComparisons != null)
		{
			return _dockComparisons;
		}
		try
		{
			string dockComparisonsPath = DockComparisonsPath;
			if (!IsVerifyOrCaptureCliRun && File.Exists(dockComparisonsPath))
			{
				long length = new FileInfo(dockComparisonsPath).Length;
				if (length > 0 && length <= 128000)
				{
					_dockComparisons = JsonSerializer.Deserialize<List<DockPerformanceSample>>(File.ReadAllText(dockComparisonsPath), JsonOptions);
				}
			}
		}
		catch
		{
			_dockComparisons = null;
		}
		return _dockComparisons ?? (_dockComparisons = new List<DockPerformanceSample>());
	}

	private void RecordDockComparison(DockPerformanceSample row)
	{
		lock (_dockEvidenceLock)
		{
			List<DockPerformanceSample> list = ReadDockComparisonsLocked().TakeLast(15).Append(row).ToList();
			string dockComparisonsPath = DockComparisonsPath;
			Directory.CreateDirectory(Path.GetDirectoryName(dockComparisonsPath) ?? throw new IOException("Missing path component."));
			string text = dockComparisonsPath + ".tmp";
			File.WriteAllText(text, JsonSerializer.Serialize(list, JsonOptions));
			File.Move(text, dockComparisonsPath, overwrite: true);
			_dockComparisons = list;
		}
	}

	private object BuildDockEvidence(JsonElement payload)
	{
		lock (_dockEvidenceLock)
		{
			List<DockPerformanceSample> list = ReadDockComparisonsLocked();
			Guid first = ReadDockComparisonId(payload, "previous");
			Guid second = ReadDockComparisonId(payload, "current");
			DockPerformanceSample? previous = list.Find((DockPerformanceSample row) => row.Id == first);
			DockPerformanceSample? current = list.Find((DockPerformanceSample row) => row.Id == second);
			return new
			{
				timeline = _dockTimeline.ToArray(),
				comparison = DockPerformanceEvidence.Compare(previous, current),
				history = (from x in list.AsEnumerable().Reverse()
					select new
					{
						x.Id,
						x.CapturedUtc,
						x.CardName,
						x.Game,
						x.Conditions.Quality,
						x.Conditions.Scene,
						x.ProfileEvidence,
						x.CurveEstimateMv,
						x.TempC,
						x.Watts,
						x.LowFps
					}).ToArray()
			};
		}
	}

	private static Guid ReadDockComparisonId(JsonElement payload, string key)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var value2))
		{
			return Guid.Empty;
		}
		return value2;
	}

	private async Task<object> CaptureDockPerformanceAsync(JsonElement payload)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return new
			{
				ok = false,
				message = "离线检查不启动采样。"
			};
		}
		if (Interlocked.CompareExchange(ref _dockCaptureBusy, 1, 0) != 0)
		{
			return new
			{
				ok = false,
				message = "已有采样正在完成。"
			};
		}
		try
		{
			string quality = ReadText("quality");
			string scene = ReadText("scene");
			int length = quality.Length;
			bool flag = ((length < 1 || length > 80) ? true : false);
			bool flag2 = flag;
			if (!flag2)
			{
				int length2 = scene.Length;
				flag2 = ((length2 < 1 || length2 > 80) ? true : false);
			}
			if (flag2)
			{
				return new
				{
					ok = false,
					message = "请填写同一画质（含帧率上限、插帧等）和游戏场景，各不超过 80 字。"
				};
			}
			GameEntry? running = _activeRuntimeGame;
			if (running != null && running.IsCurrentlyRunning)
			{
				int? runningPid = running.RunningPid;
				if (runningPid.HasValue)
				{
					int pid = runningPid.GetValueOrDefault();
					if (pid > 4)
					{
						using Process game = Process.GetProcessById(pid);
						DateTime instance = game.StartTime;
						if (!TryGetDockPerformanceTarget(out NvidiaExternalAttachment.Snapshot attached, out string driver, out int index))
						{
							return new
							{
								ok = false,
								message = "未能把当前传感器唯一绑定到外接显卡；未保存估算值。"
							};
						}
						List<(double Temp, double Power, double Low)> results = new List<(double, double, double)>();
						NvidiaTuningProbe before = _nvidiaTuner.Probe(force: true);
						EgpuReadinessTracker.Status readiness = GetEgpuReadiness();
						string display = SystemControlService.ActiveDisplayPaths();
						string? displayCondition = SystemControlService.ReadDisplayConditionFingerprint();
						if (string.IsNullOrEmpty(display) || string.IsNullOrEmpty(displayCondition) || !before.FullCurveDeltaRead || before.VerifiedAdapterIdentity != attached.Identity || readiness.Target != "ready")
						{
							return new
							{
								ok = false,
								message = "显示路径或曲线读回未确认，未保存样本。"
							};
						}
						await Task.Delay(3000, _watchdogCts.Token).ConfigureAwait(continueOnCapturedContext: false);
						bool? ac = null;
						DockFrameCapture frames = new DockFrameCapture(pid, Environment.TickCount64);
						for (int i = 0; i < 3; i++)
						{
							if (i != 0)
							{
								await Task.Delay(1500, _watchdogCts.Token).ConfigureAwait(continueOnCapturedContext: false);
							}
							SystemControlState? sys = null;
							long deadline = Environment.TickCount64 + 2000;
							do
							{
								long tickCount = Environment.TickCount64;
								DockGameObservation? dockGameObservation = Volatile.Read(ref _dockGameObservation);
								int fpsTargetPid;
								int fpsPid;
								string gameFpsSource;
								string gameFpsStream;
								long gameFpsSampleStamp;
								long gameFpsObservedAtMs;
								bool fresh;
								int num;
								if ((object?)dockGameObservation != null)
								{
									double totalSeconds = (DateTime.UtcNow - dockGameObservation.At).TotalSeconds;
									if (totalSeconds >= 0.0 && totalSeconds <= 3.0)
									{
										HardwareDaemonStatus hardwareService = dockGameObservation.State.HardwareService;
										fpsTargetPid = hardwareService.FpsTargetPid;
										fpsPid = hardwareService.FpsPid;
										gameFpsSource = hardwareService.GameFpsSource;
										gameFpsStream = hardwareService.GameFpsStream;
										gameFpsSampleStamp = hardwareService.GameFpsSampleStamp;
										gameFpsObservedAtMs = hardwareService.GameFpsObservedAtMs;
										fresh = !hardwareService.DesktopMode && hardwareService.HasFreshGameFps(tickCount);
										double? fpsLow = dockGameObservation.State.FpsLow1;
										if (fpsLow.HasValue)
										{
											double valueOrDefault = fpsLow.GetValueOrDefault();
											if (double.IsFinite(valueOrDefault))
											{
												num = ((valueOrDefault > 0.0) ? 1 : 0);
												goto IL_04f9;
											}
										}
										num = 0;
										goto IL_04f9;
									}
								}
								goto IL_0483;
								IL_0483:
								await Task.Delay(125, _watchdogCts.Token).ConfigureAwait(continueOnCapturedContext: false);
								continue;
								IL_04f9:
								switch (frames.Observe(fpsTargetPid, fpsPid, gameFpsSource, gameFpsStream, gameFpsSampleStamp, gameFpsObservedAtMs, tickCount, fresh, (byte)num != 0))
								{
								default:
									goto IL_0483;
								case DockFrameAdmission.ScopeChanged:
									return new
									{
										ok = false,
										message = "游戏帧率的目标或采样来源变了；未保存样本。"
									};
								case DockFrameAdmission.Accepted:
									break;
								}
								sys = dockGameObservation.State;
								break;
							}
							while (Environment.TickCount64 < deadline);
							if (sys == null)
							{
								return new
								{
									ok = false,
									message = "未取得三条独立且新鲜的游戏帧率读数；未保存样本。"
								};
							}
							NvidiaGpuSensors? nvidiaGpuSensors3 = _nvidiaGpu.ReadSensors().SingleOrDefault((NvidiaGpuSensors nvidiaGpuSensors2) => nvidiaGpuSensors2.Ok && nvidiaGpuSensors2.Index == index);
							NvidiaExternalAttachment.Snapshot snapshot = NvidiaExternalAttachment.Read();
							GameEntry? activeRuntimeGame = _activeRuntimeGame;
							int num2;
							if (activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning && !(activeRuntimeGame.Id != running.Id) && activeRuntimeGame.RunningPid == pid && !game.HasExited && !(game.StartTime != instance) && sys.HardwareService.FpsPid == pid)
							{
								double? fpsLow2 = sys.FpsLow1;
								if (fpsLow2.HasValue && fpsLow2.GetValueOrDefault() > 0.0 && sys.CurrentFps > 0 && sys.BatteryAcLineKnown && (!ac.HasValue || ac.Value == sys.IsAcOnline) && !(sys.GpuSourceActive != "egpu") && string.Equals(sys.GpuName, attached.Name, StringComparison.OrdinalIgnoreCase))
								{
									num2 = ((nvidiaGpuSensors3 == null) ? 1 : 0);
									goto IL_070e;
								}
							}
							num2 = 1;
							goto IL_070e;
							IL_070e:
							flag2 = (byte)num2 != 0;
							if (!flag2 && nvidiaGpuSensors3 != null)
							{
								length = nvidiaGpuSensors3.TempC;
								flag2 = ((length <= 0 || length > 125) ? true : false);
							}
							flag = flag2;
							if (!flag && nvidiaGpuSensors3 != null)
							{
								double powerW = nvidiaGpuSensors3.PowerW;
								flag = ((powerW <= 0.0 || powerW > 900.0) ? true : false);
							}
							if (flag || nvidiaGpuSensors3 == null || sys.FpsLow1 is not double verifiedLow || nvidiaGpuSensors3.GpuUsagePercent < 20 || snapshot.Identity != attached.Identity || snapshot.AttachmentToken != attached.AttachmentToken || snapshot.NvmlIndex != index || display != SystemControlService.ActiveDisplayPaths())
							{
								return new
								{
									ok = false,
									message = "游戏、输出、供电或显卡读数未持续确认。请保持同场景运行并等待本游戏 1% 低帧出现。"
								};
							}
							ac = sys.IsAcOnline;
							results.Add((nvidiaGpuSensors3.TempC, nvidiaGpuSensors3.PowerW, verifiedLow));
						}
						NvidiaTuningProbe nvidiaTuningProbe = _nvidiaTuner.Probe(force: true);
						if (nvidiaTuningProbe.AdapterGeneration != before.AdapterGeneration || nvidiaTuningProbe.VerifiedAdapterIdentity != before.VerifiedAdapterIdentity || !nvidiaTuningProbe.FullCurveDeltaRead || !before.DeltasKhz.SequenceEqual(nvidiaTuningProbe.DeltasKhz) || nvidiaTuningProbe.VerifiedMemoryOffsetKhz != before.VerifiedMemoryOffsetKhz || !ac.HasValue || displayCondition != SystemControlService.ReadDisplayConditionFingerprint())
						{
							return new
							{
								ok = false,
								message = "采样中显卡方案变了，未保存样本。"
							};
						}
						string text = ((readiness.Profile == "verified") ? "读回吻合" : "所采曲线未与保存方案确认");
						string s = string.Join(",", nvidiaTuningProbe.DeltasKhz) + ":" + nvidiaTuningProbe.VerifiedMemoryOffsetKhz;
						string text2 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).Substring(0, 8);
						text = text + " · 曲线 " + text2;
						int capVoltMv;
						int? curveEstimateMv = (EgpuCurveAnalysis.CappedVoltFromCurve(nvidiaTuningProbe.Curve, out capVoltMv) ? new int?(capVoltMv) : null);
						DockPerformanceConditions conditions = new DockPerformanceConditions(attached.Identity, running.Id, driver, quality, scene, displayCondition, ac.Value);
						DockPerformanceSample row = new DockPerformanceSample(Guid.NewGuid(), DateTimeOffset.UtcNow, attached.Name, running.Title, conditions, text, curveEstimateMv, Median(((double Temp, double Power, double Low) x) => x.Temp), Median(((double Temp, double Power, double Low) x) => x.Power), Median(((double Temp, double Power, double Low) x) => x.Low));
						RecordDockComparison(row);
						return new
						{
							ok = true,
							message = "已保存 3 条独立且新鲜读数的中间值；未改变显卡设置。",
							evidence = BuildDockEvidence(default(JsonElement))
						};
						double Median(Func<(double Temp, double Power, double Low), double> project)
						{
							return Math.Round(results.Select(project).Order().ElementAt(1), 1);
						}
					}
				}
			}
			return new
			{
				ok = false,
				message = "没有确认正在运行的游戏，未保存样本。"
			};
		}
		catch (Exception ex)
		{
			LogDiag("dock performance capture: " + ex.GetType().Name);
			return new
			{
				ok = false,
				message = "未能完成同条件采样，未保存本条记录。"
			};
		}
		finally
		{
			Interlocked.Exchange(ref _dockCaptureBusy, 0);
		}
		string ReadText(string name)
		{
			if (payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
			{
				return value.GetString()?.Trim() ?? string.Empty;
			}
			return string.Empty;
		}
	}

	private bool TryGetDockPerformanceTarget(out NvidiaExternalAttachment.Snapshot target, out string driver, out int index)
	{
		target = NvidiaExternalAttachment.Read();
		driver = string.Empty;
		index = -1;
		if (target.Target != "ready" || target.Identity.Length == 0 || target.NvmlIndex < 0 || !NvidiaNvApi.TryGetBusId(target.Handle, out var bus))
		{
			return false;
		}
		uint domain;
		uint bus2;
		uint device;
		uint function;
		NvidiaGpuInfo[] array = _nvidiaGpu.Probe().Gpus.Where((NvidiaGpuInfo g) => NvidiaExternalAttachment.TryParseBusId(g.BusId, out domain, out bus2, out device, out function) && bus2 == bus).ToArray();
		if (array.Length != 1 || string.IsNullOrWhiteSpace(array[0].DriverVersion) || !string.Equals(array[0].Name, target.Name, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		driver = array[0].DriverVersion;
		index = target.NvmlIndex;
		return true;
	}

	private EgpuReadinessTracker.RequestedProfile EgpuDesired()
	{
		return new EgpuReadinessTracker.RequestedProfile(_configState.EgpuApplyEnabled || _configState.EgpuHasAppliedIntent, _configState.EgpuVoltCapMv, _configState.EgpuCoreOffsetMhz, _configState.EgpuMemOffsetMhz);
	}

	private EgpuReadinessTracker.Status WithEgpuAutoRestore(EgpuReadinessTracker.Status value)
	{
		return value with
		{
			AutoRestoreEnabled = IsBoundEgpuAutoRestoreEnabled,
			AutoRestore = ((!_configState.EgpuAutoReapplyOnReconnect) ? "off" : ((!_configState.EgpuBoundAutoRestoreAccepted) ? "awaiting-opt-in" : ((string.IsNullOrWhiteSpace(_configState.EgpuIntentAdapterIdentity) || string.IsNullOrWhiteSpace(_configState.EgpuIntentOriginalStockFingerprint)) ? "needs-bound-profile" : Volatile.Read(ref _egpuAutoRestoreNotice))))
		};
	}

	private EgpuReadinessTracker.Status GetEgpuReadiness()
	{
		return WithEgpuAutoRestore(_egpuReadiness.Get(Environment.TickCount64, DateTimeOffset.UtcNow, EgpuDesired()));
	}

	private void SetEgpuAutoNotice(string notice)
	{
		if (!string.Equals(Interlocked.Exchange(ref _egpuAutoRestoreNotice, notice), notice, StringComparison.Ordinal))
		{
			LogDiag("[dock] auto=" + notice);
			AddDockTuningTimeline(notice);
			BroadcastEvent("egpuReadinessChanged", WithEgpuAutoRestore(_egpuReadiness.IncrementRevision()));
		}
	}

	private object SetEgpuBoundAutoRestore(JsonElement payload)
	{
		JsonElement value = default(JsonElement);
		bool flag = IsVerifyOrCaptureCliRun || payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("enabled", out value);
		if (!flag)
		{
			flag = (int)(value.ValueKind - 5) > 1;
		}
		if (flag)
		{
			return new
			{
				ok = false,
				enabled = IsBoundEgpuAutoRestoreEnabled,
				egpuReadiness = GetEgpuReadiness()
			};
		}
		bool boolean = value.GetBoolean();
		lock (_saveGate)
		{
			EgpuReadinessTracker.Status egpuReadiness = GetEgpuReadiness();
			if (boolean && !EgpuReadinessTracker.IsEpochAuthorized(egpuReadiness, ReadEgpuRequestedEpoch(payload)))
			{
				return new
				{
					ok = false,
					enabled = IsBoundEgpuAutoRestoreEnabled,
					message = "独显当前连接状态未确认，本次未保存自动恢复设置",
					egpuReadiness = egpuReadiness
				};
			}
			AppSettings configState = _configState;
			bool egpuAutoReapplyOnReconnect = configState.EgpuAutoReapplyOnReconnect;
			bool egpuBoundAutoRestoreAccepted = configState.EgpuBoundAutoRestoreAccepted;
			try
			{
				configState.EgpuAutoReapplyOnReconnect = boolean;
				configState.EgpuBoundAutoRestoreAccepted = boolean;
				PersistSettingsNow();
				if (egpuAutoReapplyOnReconnect != boolean || egpuBoundAutoRestoreAccepted != boolean)
					Interlocked.Increment(ref _restoreTicket);
			}
			catch (Exception ex)
			{
				configState.EgpuAutoReapplyOnReconnect = egpuAutoReapplyOnReconnect;
				configState.EgpuBoundAutoRestoreAccepted = egpuBoundAutoRestoreAccepted;
				LogDiag("egpu auto consent not saved: " + ex.GetType().Name);
				return new
				{
					ok = false,
					enabled = IsBoundEgpuAutoRestoreEnabled,
					message = "自动恢复设置没有保存，原设置保留",
					egpuReadiness = GetEgpuReadiness()
				};
			}
		}
		Volatile.Write(ref _egpuAutoRestoreNotice, "waiting-confirmation");
		EgpuReadinessTracker.Status status = WithEgpuAutoRestore(_egpuReadiness.IncrementRevision());
		BroadcastEvent("egpuReadinessChanged", status);
		return new
		{
			ok = true,
			enabled = boolean,
			egpuReadiness = status
		};
	}

	public void InvalidateEgpuReadiness(bool suspended = false)
	{
		if (IsVerifyOrCaptureCliRun) return;
		int sequence;
		lock (_egpuInvalidationGate)
		{
			sequence = ++_egpuInvalidationSequence;
			Interlocked.Exchange(ref _dockDue, 0L);
			if (suspended) Volatile.Write(ref _egpuSuspended, 1);
			// First event invalidates the write epoch synchronously. Subsequent USB
			// notification bursts extend quiet time without repeating NVML resets.
			if (Volatile.Read(ref _egpuInvalidationPending) == 0 || suspended)
			{
				_nvidiaTuner.InvalidateAttachment();
				_nvidiaGpu.ResetNvml();
				_frayxelService?.InvalidateGpuCache();
				Volatile.Write(ref _egpuUiObservedTarget, null);
				if (suspended || Volatile.Read(ref _egpuAutoRestoreNotice) == "checking")
					Volatile.Write(ref _egpuAutoRestoreNotice, "waiting-confirmation");
				Interlocked.Exchange(ref _egpuMisses, 0);
				EgpuReadinessTracker.Status value = _egpuReadiness.Invalidate(Environment.TickCount64, DateTimeOffset.UtcNow, suspended ? "unknown" : "enumerating", EgpuDesired());
				BroadcastEvent("egpuReadinessChanged", WithEgpuAutoRestore(value));
			}
			Interlocked.Exchange(ref _egpuNextObservation, Environment.TickCount64 + 2500);
			Volatile.Write(ref _egpuInvalidationPending, suspended ? 0 : 1);
		}
		if (suspended) return;
		_ = Task.Run(async () =>
		{
			try
			{
				await Task.Delay(2000, _watchdogCts.Token).ConfigureAwait(false);
				lock (_egpuInvalidationGate)
				{
					if (sequence != _egpuInvalidationSequence || Volatile.Read(ref _egpuSuspended) != 0) return;
					Volatile.Write(ref _egpuInvalidationPending, 0);
				}
				_frayxelService?.RefreshGpusIfNeeded(force: true);
				lock (_egpuInvalidationGate)
				{
					if (sequence == _egpuInvalidationSequence && Volatile.Read(ref _egpuSuspended) == 0)
						BroadcastStateSnapshot();
				}
			}
			catch (OperationCanceledException) { }
			catch (Exception ex) { LogDiag("dock cache refresh: " + ex.GetType().Name); }
		});
	}

	private void QueueEgpuReadiness()
	{
		if (IsVerifyOrCaptureCliRun || Volatile.Read(ref _egpuSuspended) != 0)
		{
			return;
		}
		long tickCount = Environment.TickCount64;
		if (PendingEgpuDeviceNotice != 0 || Volatile.Read(ref _egpuInvalidationPending) != 0 || NvidiaDriverControl.Settling || tickCount < Interlocked.Read(ref _egpuNextObservation) || Interlocked.CompareExchange(ref _egpuObserveRunning, 1, 0) != 0)
		{
			return;
		}
		Interlocked.Exchange(ref _egpuNextObservation, tickCount + 4000);
		long generation = _egpuReadiness.Generation;
		long revision = NvidiaDriverControl.Revision;
		Task.Run(delegate
		{
			try
			{
				NvidiaTuningProbe nvidiaTuningProbe = _nvidiaTuner.Probe(force: true);
				EgpuReadinessTracker.RequestedProfile requestedProfile = EgpuDesired();
				NvidiaExternalAttachment.Snapshot attachment = nvidiaTuningProbe.Attachment;
				lock (_egpuInvalidationGate)
				{
				if (generation == _egpuReadiness.Generation && revision == NvidiaDriverControl.Revision &&
					PendingEgpuDeviceNotice == 0 && Volatile.Read(ref _egpuInvalidationPending) == 0 && Volatile.Read(ref _egpuSuspended) == 0 &&
					nvidiaTuningProbe.AdapterGeneration == _nvidiaTuner.AttachmentGeneration)
				{
					bool flag = nvidiaTuningProbe.CurveReadable && nvidiaTuningProbe.FullCurveDeltaRead;
					int? voltage = null;
					bool flag2 = false;
					if (flag && EgpuCurveAnalysis.CappedVoltFromCurve(nvidiaTuningProbe.Curve, out var capVoltMv))
					{
						flag2 = true;
						voltage = capVoltMv;
					}
					int voltageCapMv = ((requestedProfile.Voltage > 0) ? requestedProfile.Voltage : voltage.GetValueOrDefault());
					int? core = (flag ? EgpuReadinessTracker.ObserveCoreOffset(nvidiaTuningProbe.Curve, nvidiaTuningProbe.DeltasKhz, voltageCapMv) : null);
					int? verifiedMemoryOffsetKhz = nvidiaTuningProbe.VerifiedMemoryOffsetKhz;
					int? num;
					if (verifiedMemoryOffsetKhz.HasValue)
					{
						int valueOrDefault = verifiedMemoryOffsetKhz.GetValueOrDefault();
						num = (int)Math.Round((double)valueOrDefault / 1000.0);
					}
					else
					{
						num = null;
					}
					int? memory = num;
					bool flag3 = false;
					if (nvidiaTuningProbe.VerifiedAdapterIdentity == _configState.EgpuIntentAdapterIdentity && !string.IsNullOrEmpty(nvidiaTuningProbe.VerifiedAdapterIdentity) && flag)
					{
						int[] egpuVerifiedDeltasKhz = _configState.EgpuVerifiedDeltasKhz;
						if (egpuVerifiedDeltasKhz != null && egpuVerifiedDeltasKhz.Length > 1 && NvidiaTuningService.CurveMatches(egpuVerifiedDeltasKhz, nvidiaTuningProbe.DeltasKhz))
						{
							int voltage2 = requestedProfile.Voltage;
							int core2 = requestedProfile.Core;
							int memory2 = requestedProfile.Memory;
							int egpuIntentVoltCapMv = _configState.EgpuIntentVoltCapMv;
							int egpuIntentCoreOffsetMhz = _configState.EgpuIntentCoreOffsetMhz;
							int egpuIntentMemOffsetMhz = _configState.EgpuIntentMemOffsetMhz;
							if (voltage2 == egpuIntentVoltCapMv && core2 == egpuIntentCoreOffsetMhz && memory2 == egpuIntentMemOffsetMhz)
							{
								flag3 = true;
							}
						}
					}
					string target = ((attachment.Target == "ready" && !nvidiaTuningProbe.CurveReadable) ? "not-ready" : attachment.Target);
					EgpuReadinessTracker.Observation obs = new EgpuReadinessTracker.Observation(attachment.Connection, target, attachment.DriverReady, attachment.Name, attachment.Identity, attachment.AttachmentToken, voltage, flag2 && (nvidiaTuningProbe.LastAuthoredCurveMatches || flag3), core, memory, nvidiaTuningProbe.LastAuthoredCurveMatches || flag3)
					{
						CompleteCurvePlateauObserved = (flag && flag2),
						RequestedProfileIdentity = (_configState.EgpuIntentAdapterIdentity ?? string.Empty)
					};
					EgpuReadinessTracker.Status? status = _egpuReadiness.Commit(generation, Environment.TickCount64, DateTimeOffset.UtcNow, requestedProfile, obs);
					if ((object?)status != null && nvidiaTuningProbe.AdapterGeneration == _nvidiaTuner.AttachmentGeneration)
					{
						string connection = status.Connection;
						if (connection == "disconnected" || connection == "unknown")
						{
							Interlocked.Exchange(ref _egpuNextObservation, Environment.TickCount64 + ((status.Connection == "disconnected" && Environment.TickCount64 < Interlocked.Read(ref _dockPanelUntil)) ? 8000 : NvidiaDriverControl.RetryDelay(Interlocked.Increment(ref _egpuMisses))));
						}
						else
						{
							Interlocked.Exchange(ref _egpuMisses, 0);
						}
						if (status.Connection == "disconnected" && NvidiaDriverControl.ObserveStablePresence() == "absent")
						{
							if (NvidiaDriverControl.GuardComplete)
							{
								Volatile.Write(ref _dockResumeHeld, 0);
							}
							Interlocked.Exchange(ref _egpuObservedAbsent, 1);
							Interlocked.Exchange(ref _egpuReconnectEligibleGeneration, -1L);
						}
						if (status.Connection == "attached" && status.Target != "ready" && !attachment.DriverReady)
						{
							Interlocked.Exchange(ref _driverWasUnavailable, 1);
						}
						if ((object)status != null && status.Connection == "attached" && status.Target == "ready" && status.IdentityVerified)
						{
							Volatile.Write(ref _egpuUiObservedTarget, new EgpuTarget(attachment.Identity, nvidiaTuningProbe.AdapterGeneration, status.Epoch));
							bool num2 = Interlocked.Exchange(ref _egpuObservedAbsent, 0) != 0;
							bool flag4 = Interlocked.Exchange(ref _driverWasUnavailable, 0) != 0;
							if (num2 || flag4)
							{
								Interlocked.Exchange(ref _egpuReconnectEligibleGeneration, nvidiaTuningProbe.AdapterGeneration);
								MaxTool.App.BackgroundWork.Observe(TryReapplyEgpuAfterReconnectAsync("driver-ready"));
							}
						}
						else
						{
							Volatile.Write(ref _egpuUiObservedTarget, null);
						}
						if (status == null) return;
						string text = status.Connection + "|" + status.Target + "|" + status.Epoch;
						if (Interlocked.Exchange(ref _dockLastTimelineObservation, text) != text)
						{
							CaptureDockTimeline("detection");
						}
						BroadcastEvent("egpuReadinessChanged", WithEgpuAutoRestore(status));
					}
				}
				}
			}
			catch (Exception ex)
			{
				if (generation == _egpuReadiness.Generation)
				{
					Interlocked.Exchange(ref _egpuNextObservation, Environment.TickCount64 + NvidiaDriverControl.RetryDelay(Interlocked.Increment(ref _egpuMisses)));
				}
				LogDiag("egpu readonly probe: " + ex.GetType().Name);
			}
			finally
			{
				Interlocked.Exchange(ref _egpuObserveRunning, 0);
			}
		});
	}

	private static long? ReadEgpuRequestedEpoch(JsonElement payload)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("egpuEpoch", out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var value2))
		{
			return null;
		}
		return value2;
	}

	private bool TryGetEgpuWriteTarget(JsonElement payload, out EgpuTarget target, out string message)
	{
		target = new EgpuTarget("", -1L, -1L);
		message = "外接显卡身份或当前读回未确认，本次没有写入";
		if (IsVerifyOrCaptureCliRun || Volatile.Read(ref _egpuSuspended) != 0 || PendingEgpuDeviceNotice != 0)
		{
			return false;
		}
		EgpuReadinessTracker.Status egpuReadiness = GetEgpuReadiness();
		EgpuTarget? egpuTarget = Volatile.Read(ref _egpuUiObservedTarget);
		long? supplied = ReadEgpuRequestedEpoch(payload);
		if (!EgpuReadinessTracker.IsEpochAuthorized(egpuReadiness, supplied) || (object?)egpuTarget == null || egpuTarget.Epoch != egpuReadiness.Epoch)
		{
			message = "显卡确认信息已失效；请等待重新检测，再确认本次写入";
			return false;
		}
		NvidiaTuningProbe nvidiaTuningProbe = _nvidiaTuner.Probe(force: true);
		bool flag = NvidiaExternalAttachment.IsCompetingTunerRunning();
		if (!EgpuReadinessTracker.CanUseBoundTarget(egpuTarget.Identity, nvidiaTuningProbe.VerifiedAdapterIdentity, nvidiaTuningProbe.Attachment.Target == "ready" && nvidiaTuningProbe.CurveReadable, flag, egpuTarget.Generation, nvidiaTuningProbe.AdapterGeneration) || PendingEgpuDeviceNotice != 0 || GetEgpuReadiness().Epoch != egpuReadiness.Epoch || nvidiaTuningProbe.AdapterGeneration != _nvidiaTuner.AttachmentGeneration)
		{
			if (flag)
			{
				message = "检测到其它显卡调校工具正在运行，本次没有写入";
			}
			return false;
		}
		target = egpuTarget;
		return true;
	}

	private void AuditDock(string detail)
	{
		Volatile.Write(ref _restoreDetail, $"{DateTime.Now:HH:mm:ss} {detail}");
		LogDiag("[dock] " + detail);
	}

	private async Task CheckBoundEgpuAutoRestoreAsync(string reason, long ticket, string paths, long revision, Action<string>? resumeProof = null)
	{
		string paths2 = paths;
		if (Interlocked.CompareExchange(ref _egpuReapplyRunning, 1, 0) != 0)
		{
			return;
		}
		try
		{
			string identity = _configState.EgpuIntentAdapterIdentity;
			string fingerprint = _configState.EgpuIntentOriginalStockFingerprint;
			var savedAnchors = _configState.EgpuAnchorVoltages?.ToArray();
            string savedCurveRaw = _configState.EgpuCurvePoints ?? string.Empty;
			List<(int Mv, int Mhz)>? savedCurve = ParseEgpuCurvePoints(savedCurveRaw);
			int[] history = (_configState.EgpuVerifiedDeltasKhz ?? Array.Empty<int>()).ToArray();
			if ((!string.IsNullOrEmpty(savedCurveRaw) && (savedCurve == null || savedCurve.Count != savedCurveRaw.Split(';',StringSplitOptions.RemoveEmptyEntries).Length)) ||
                string.IsNullOrWhiteSpace(identity) || string.IsNullOrWhiteSpace(fingerprint))
            {
                SetEgpuAutoNotice("needs-bound-profile");
				return;
			}
			(int EgpuIntentVoltCapMv, int EgpuIntentCoreOffsetMhz, int EgpuIntentMemOffsetMhz) desired = (EgpuIntentVoltCapMv: _configState.EgpuIntentVoltCapMv, EgpuIntentCoreOffsetMhz: _configState.EgpuIntentCoreOffsetMhz, EgpuIntentMemOffsetMhz: _configState.EgpuIntentMemOffsetMhz);
			(int, int, int) tuple = desired;
			int cap = tuple.Item1;
			int core = tuple.Item2;
			int mem = tuple.Item3;
			tuple = desired;
			if (tuple.Item1 == 0 && tuple.Item2 == 0 && tuple.Item3 == 0 && (savedCurve == null || savedCurve.Count <= 1))
			{
				return;
			}
			long generation = _nvidiaTuner.AttachmentGeneration;
			string token = "";
			for (int pass = 0; pass < 2; pass++)
			{
				if (!Current())
				{
					break;
				}
				if (NvidiaExternalAttachment.IsCompetingTunerRunning())
				{
					SetEgpuAutoNotice("blocked-competing-tuner");
					return;
				}
				NvidiaTuningProbe first = _nvidiaTuner.Probe(force: true);
				string state = Inspect(first);
				AuditDock($"{reason} pass={pass} state={state} cap={cap} core={core} mem={mem}");
				if (!Current())
				{
					return;
				}
				string text = state;
				if (!(text == "factory") && !(text == "partial"))
				{
					if (state == "already-matches" && Current())
					{
						if (!EnsureP2()) return;
						SetEgpuAutoNotice(state);
						resumeProof?.Invoke("readback-matched");
					}
					else SetEgpuAutoNotice(state);
					return;
				}
				if (Defer(identity))
				{
					return;
				}
				if (pass == 0)
				{
					token = first.Attachment.AttachmentToken;
				}
				if (string.IsNullOrWhiteSpace(token) || first.Attachment.AttachmentToken != token)
				{
					SetEgpuAutoNotice("waiting-confirmation");
					return;
				}
				SetEgpuAutoNotice("checking");
				await Task.Delay(900).ConfigureAwait(continueOnCapturedContext: false);
				if (!Current())
				{
					return;
				}
				NvidiaTuningProbe confirm = _nvidiaTuner.Probe(force: true);
				if (Inspect(confirm) != state || confirm.Attachment.AttachmentToken != token || !first.DeltasKhz.SequenceEqual(confirm.DeltasKhz) || first.VerifiedMemoryOffsetKhz != confirm.VerifiedMemoryOffsetKhz || NvidiaDriverControl.Settling || !NvidiaDriverControl.IsReadyNow())
				{
					SetEgpuAutoNotice("waiting-confirmation");
					return;
				}
				if (!Current() || Defer(identity))
				{
					return;
				}
				if (!StableOutput())
				{
					SetEgpuAutoNotice("waiting-confirmation");
					return;
				}
				NvidiaTuningResult nvidiaTuningResult = _nvidiaTuner.Apply(savedCurve, core, mem, cap, identity, generation,
					(NvidiaTuningProbe p) => CanAutoWrite(identity) && p.Attachment.AttachmentToken == token && Inspect(p) == state &&
						p.DeltasKhz.SequenceEqual(confirm.DeltasKhz) && p.VerifiedMemoryOffsetKhz == confirm.VerifiedMemoryOffsetKhz,
					autoContinueGuard: () => CanAutoWrite(identity),
					autoDrsWriteGuard: () => CanAutoWrite(null));
				if (!Current())
				{
					return;
				}
				if (!nvidiaTuningResult.Ok || !nvidiaTuningResult.Verified)
				{
					if (!Defer(identity))
					{
						SetEgpuAutoNotice(NvidiaExternalAttachment.IsCompetingTunerRunning() ? "blocked-competing-tuner" : "unverified");
					}
					return;
				}
				lock (_saveGate)
				{
					if (!Current()) return;
					history = nvidiaTuningResult.AppliedDeltasKhz.ToArray();
					_configState.EgpuVerifiedDeltasKhz = history;
					if (!string.IsNullOrWhiteSpace(nvidiaTuningResult.OriginalStockFingerprint))
					{
						// This is our own verified same-card temperature-dependent stock update.
						// Advance the transaction's local fingerprint together with settings,
						// so delayed 2s/10s readback does not self-cancel.
						fingerprint = nvidiaTuningResult.OriginalStockFingerprint;
						_configState.EgpuIntentOriginalStockFingerprint = fingerprint;
					}
					ScheduleSaveSettings();
				}
				bool stable = true;
				int[] array = new int[2] { 2000, 8000 };
				int[] array2 = array;
				foreach (int delay in array2)
				{
					await Task.Delay(delay).ConfigureAwait(continueOnCapturedContext: false);
					if (!Current())
					{
						return;
					}
					NvidiaTuningProbe nvidiaTuningProbe = _nvidiaTuner.Probe(force: true);
					string text2 = Inspect(nvidiaTuningProbe);
					AuditDock($"{reason} after={((delay == 2000) ? 2 : 10)}s result={text2}");
					Interlocked.Exchange(ref _egpuNextObservation, 0L);
					QueueEgpuReadiness();
					if (nvidiaTuningProbe.Attachment.AttachmentToken != token)
					{
						SetEgpuAutoNotice("unverified");
						return;
					}
					bool flag;
					switch (text2)
					{
					case "factory":
					case "partial":
						flag = true;
						break;
					default:
						flag = false;
						break;
					case "already-matches":
						continue;
					}
					if (!flag)
					{
						SetEgpuAutoNotice(text2);
						return;
					}
					stable = false;
					break;
				}
				if (stable && Current())
				{
					if (!EnsureP2()) return;
					SetEgpuAutoNotice("restored");
					resumeProof?.Invoke("restored-readback");
					return;
				}
			}
			if (Current())
			{
				SetEgpuAutoNotice("reset-again");
			}
			bool Current()
			{
				if (ticket == Interlocked.Read(ref _restoreTicket) && !_watchdogCts.IsCancellationRequested && IsBoundEgpuAutoRestoreEnabled && _configState.EgpuHasAppliedIntent && !_egpuSearch.IsRunning && Volatile.Read(ref _egpuSuspended) == 0 && Volatile.Read(ref _dockResumeHeld) == 0 && PendingEgpuDeviceNotice == 0 && revision == NvidiaDriverControl.Revision &&
					generation == _nvidiaTuner.AttachmentGeneration && identity == _configState.EgpuIntentAdapterIdentity && fingerprint == _configState.EgpuIntentOriginalStockFingerprint &&
					string.Equals(savedCurveRaw, _configState.EgpuCurvePoints ?? string.Empty, StringComparison.Ordinal))
				{
					(int, int, int) tuple2 = desired;
					int egpuIntentVoltCapMv = _configState.EgpuIntentVoltCapMv;
					int egpuIntentCoreOffsetMhz = _configState.EgpuIntentCoreOffsetMhz;
					int egpuIntentMemOffsetMhz = _configState.EgpuIntentMemOffsetMhz;
					if (tuple2.Item1 == egpuIntentVoltCapMv && tuple2.Item2 == egpuIntentCoreOffsetMhz)
					{
						return tuple2.Item3 == egpuIntentMemOffsetMhz;
					}
					return false;
				}
				return false;
			}
			bool CanAutoWrite(string? preferred)
			{
				if (!Current() || !StableOutput() || DriverGameActive() || NvidiaExternalAttachment.IsCompetingTunerRunning())
					return false;
				if (!DriverTargetIdle(preferred, revision, forceFresh: true, out _)) return false;
				// Device notifications and user changes can arrive during NVML read.
				return Current() && StableOutput() && !DriverGameActive() && !NvidiaExternalAttachment.IsCompetingTunerRunning();
			}
			bool EnsureP2()
			{
				if (!Current()) return false;
				bool guardDenied = false;
				bool AllowWrite()
				{
					bool allowed = CanAutoWrite(null); // DRS is global to affected NVIDIA cards.
					if (!allowed) guardDenied = true;
					return allowed;
				}
				if (NvidiaNvApi.TrySetCudaForceP2State(forceP2: false, out string note, allowWrite: AllowWrite))
				{
					AuditDock("p2-off " + note);
					return Current();
				}
				AuditDock("p2-off deferred/unverified " + note);
				if (Current())
				{
					if (!guardDenied || !Defer(null)) SetEgpuAutoNotice("waiting-confirmation");
				}
				return false;
			}
			string Inspect(NvidiaTuningProbe p)
			{
				if (p.Attachment.Target != "ready" || p.AdapterGeneration != generation || !p.Attachment.DriverReady)
				{
					return "waiting-confirmation";
				}
				if (p.VerifiedAdapterIdentity != identity)
				{
					return "different-card";
				}
				return NvidiaTuningService.RestoreState(p, fingerprint, history, cap, core, mem, savedCurve, savedAnchors);
			}
		}
		catch (Exception ex)
		{
			AuditDock("核验异常 " + ex.GetType().Name);
			SetEgpuAutoNotice("unverified");
		}
		finally
		{
			Interlocked.Exchange(ref _egpuReapplyRunning, 0);
		}
		bool Defer(string? preferred)
		{
			bool game = DriverGameActive();
			string busyReason = "game";
			if (!game && DriverTargetIdle(preferred, revision, forceFresh: true, out busyReason)) return false;
			if (!game) AuditDock("defer restore workload=" + busyReason);
			if (string.IsNullOrWhiteSpace(preferred)) Interlocked.Exchange(ref _deferredGlobalDrsRestore, 1);
			Interlocked.Exchange(ref _deferredGameRestore, 1);
			// Reuse neutral existing state for NVIDIA-only busy/unknown. No new AI
			// front-end prompt, and preserve the genuine game-deferred notice.
			SetEgpuAutoNotice(game ? "game-deferred" : "waiting-confirmation");
			return true;
		}
		bool StableOutput()
		{
			if (NvidiaDriverControl.GuardAge >= 15000 && revision == NvidiaDriverControl.Revision && !NvidiaDriverControl.Settling)
			{
				return SystemControlService.ActiveDisplayPaths() == paths2;
			}
			return false;
		}
	}

	private GameEntry? VerifiedGameForWrite(GameEntry? candidate)
	{
		if (candidate != null && candidate.IsCurrentlyRunning)
		{
			int? runningPid = candidate.RunningPid;
			if (runningPid.HasValue)
			{
				int valueOrDefault = runningPid.GetValueOrDefault();
				if (valueOrDefault > 4)
				{
					GameActivitySnapshot activity = _runningTracker.Activity;
					if (activity.State != GameActivityState.Verified || activity.ProcessId != valueOrDefault || !string.Equals(activity.GameId, candidate.Id, StringComparison.OrdinalIgnoreCase) || !_runningTracker.IsActivityCurrent(activity))
					{
						return null;
					}
					return candidate;
				}
			}
		}
		return null;
	}

	private object DescribeGameActivity()
	{
		GameActivitySnapshot activity = _runningTracker.Activity;
		return new
		{
			state = activity.State.ToString().ToLowerInvariant(),
			GameId = activity.GameId,
			IsForeground = activity.IsForeground,
			Generation = activity.Generation
		};
	}

	private void DisarmGameCompanion()
	{
		_gameCompanion?.Dispose();
		_gameCompanion = null;
		_gameCompanionPads?.Dispose();
		_gameCompanionPads = null;
	}

	private object HandleGameCompanion(string method, JsonElement payload, WebView2 sender)
	{
		WebView2 sender2 = sender;
		string method2 = method;
		return _uiThread.Invoke((Func<object>)delegate
		{
			if (!(Window.GetWindow(sender2) is MainWindow mainWindow) || mainWindow != System.Windows.Application.Current.MainWindow)
			{
				return new
				{
					ok = false,
					reason = "main_window_required"
				};
			}
			if (method2 == "disarmGameCompanion")
			{
				DisarmGameCompanion();
				return new
				{
					ok = true
				};
			}
			if (payload.ValueKind != JsonValueKind.Object || !TryReadBoundedInt(payload, "key", 119, 121, out var result) || !TryReadBoundedInt(payload, "slot", 0, 3, out var result2) || !TryReadBoundedInt(payload, "width", 12, 24, out var width) || !TryReadBoundedInt(payload, "opacity", 20, 85, out var opacity))
			{
				return new
				{
					ok = false,
					reason = "invalid_explicit_settings"
				};
			}
			string text = SaveStr(payload, "mode");
			string gameId = SaveStr(payload, "gameId");
			GameActivitySnapshot? pin;
			if ((text == "wheel" || text == "pads") && !string.IsNullOrWhiteSpace(gameId))
			{
				GameEntry? gameEntry = FindGameById(gameId);
				if (gameEntry != null && gameEntry.Platform != GamePlatform.RunningProcess)
				{
					JsonElement value;
					bool en = payload.TryGetProperty("english", out value) && value.ValueKind == JsonValueKind.True;
					pin = null;
					DisarmGameCompanion();
					try
					{
						_gameCompanion = GameCompanion.TryArm(_uiThread, result, result2, width, opacity, text == "pads", en, Verify, delegate(int direction)
						{
							switch (direction)
							{
							case 0:
								this.RequestToggleQam?.Invoke();
								break;
							case 1:
								if (this.RequestToggleConsole != null) this.RequestToggleConsole.Invoke();
								else this.RequestShowConsole?.Invoke();
								break;
							case 2:
							{
								nint handle = Win32Interop.NativeGetForegroundWindow();
								if (Verify(handle))
								{
									_gameCompanionPads = LocalTouchOverlay.TryOpenTarget(handle, _uiThread, width, opacity, en, () => Verify(handle));
								}
								break;
							}
							}
						}, text == "pads" && payload.TryGetProperty("pointer", out var value2) && value2.ValueKind == JsonValueKind.True);
						return new
						{
							ok = (_gameCompanion != null),
							reason = ((_gameCompanion == null) ? "hotkey_conflict_or_unavailable" : "registered_30_seconds")
						};
					}
					catch (Exception ex) when (((ex is InvalidOperationException || ex is Win32Exception) ? 1 : 0) != 0)
					{
						DisarmGameCompanion();
						return new
						{
							ok = false,
							reason = "hotkey_conflict_or_unavailable"
						};
					}
				}
			}
			return new
			{
				ok = false,
				reason = "select_registered_game"
			};
			bool Verify(nint hwnd)
			{
				if (hwnd == 0 || Win32Interop.NativeGetForegroundWindow() != hwnd || !Win32Interop.NativeIsWindowVisible(hwnd) || Win32Interop.NativeIsIconic(hwnd) || Win32Interop.IsForegroundFullscreenGameActive(out var _) || (Win32Interop.NativeGetWindowLong(hwnd, -16) & 0xC00000) != 12582912)
				{
					return false;
				}
				GameActivitySnapshot activity = _runningTracker.Activity;
				bool elevated = false;
				if (Win32Interop.NativeGetWindowThreadProcessId(hwnd, out var processIdResult) == 0 || !Win32Interop.TryReadCompanionTargetElevation(processIdResult, out elevated) || elevated)
				{
					return false;
				}
				if (activity.State != GameActivityState.Verified || !activity.IsForeground || activity.ProcessId <= 4 || activity.ProcessId != processIdResult || activity.StartTimeUtcTicks <= 0 || !string.Equals(gameId, activity.GameId, StringComparison.OrdinalIgnoreCase) || !_runningTracker.IsActivityCurrent(pin ?? activity))
				{
					return false;
				}
				if ((object?)pin == null)
				{
					pin = activity;
				}
				return true;
			}
		});
	}

	private object GameLocalExtrasStatus(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		if (FindLibraryTarget(text) == null)
		{
			return new
			{
				ok = false
			};
		}
		lock (_saveGate)
		{
			_configState.GameLocalApps.TryGetValue(text, out GameLocalAppShortcut? value);
			bool hasMotion = _configState.GameCoverMotion.ContainsKey(text);
			return new
			{
				ok = true,
				hasMotion = hasMotion,
				shortcutName = (((object?)value == null) ? null : Path.GetFileName(value.Path))
			};
		}
	}

	private object PickGameCoverMotion(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		if (FindLibraryTarget(text) == null)
		{
			return new
			{
				ok = false,
				message = "请先选游戏。"
			};
		}
		Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
		{
			Title = "选本地 MP4 封面（不超过 8 MB）",
			Filter = "MP4 视频 (*.mp4)|*.mp4",
			CheckFileExists = true,
			Multiselect = false
		};
		using (QamDialogGuard.BeginScope())
		{
			if (!openFileDialog.ShowDialog().GetValueOrDefault())
			{
				return new
				{
					ok = false,
					cancelled = true
				};
			}
			if (!TryReadCoverMotion(openFileDialog.FileName, out byte[] _))
			{
				return new
				{
					ok = false,
					message = "只支持本机普通 MP4 文件，最多 8 MB。封面没有改变。"
				};
			}
			lock (_saveGate)
			{
				_configState.GameCoverMotion.TryGetValue(text, out string? value);
				_configState.GameCoverMotion[text] = openFileDialog.FileName;
				try
				{
					PersistSettingsNow();
				}
				catch
				{
					if (value == null)
					{
						_configState.GameCoverMotion.Remove(text);
					}
					else
					{
						_configState.GameCoverMotion[text] = value;
					}
					throw;
				}
			}
			return new
			{
				ok = true,
				message = "动态封面已保存。进游戏时会自动停播。"
			};
		}
	}

	private object GameCoverMotionData(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		if (FindLibraryTarget(text) != null)
		{
			GameEntry? activeRuntimeGame = _activeRuntimeGame;
			if (activeRuntimeGame == null || !activeRuntimeGame.IsCurrentlyRunning)
			{
				string? value;
				lock (_saveGate)
				{
					_configState.GameCoverMotion.TryGetValue(text, out value);
				}
				if (value == null || !TryReadCoverMotion(value, out byte[] data))
				{
					return new
					{
						ok = false,
						message = "找不到可用的动态封面，改用静态封面。"
					};
				}
				return new
				{
					ok = true,
					base64 = Convert.ToBase64String(data)
				};
			}
		}
		return new
		{
			ok = false,
			message = "游戏运行时不播放动态封面。"
		};
	}

	private static bool TryReadCoverMotion(string path, out byte[] data)
	{
		data = Array.Empty<byte>();
		try
		{
			if (!IsPlainLocalFile(path, ".mp4"))
			{
				return false;
			}
			using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
			long length = fileStream.Length;
			if (length < 16 || ((length > 8388608) ? true : false))
			{
				return false;
			}
			data = new byte[(int)fileStream.Length];
			fileStream.ReadExactly(data);
			return data.AsSpan(4, 4).SequenceEqual("ftyp"u8);
		}
		catch
		{
			return false;
		}
	}

	private object ForgetGameLocalExtra(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		string text2 = SaveStr(payload, "kind");
		bool flag = FindLibraryTarget(text) == null;
		if (!flag)
		{
			flag = (!(text2 == "motion") && !(text2 == "app")) || 1 == 0;
		}
		if (flag)
		{
			return new
			{
				ok = false
			};
		}
		lock (_saveGate)
		{
			if (text2 == "motion")
			{
				_configState.GameCoverMotion.Remove(text, out string? value);
				try
				{
					PersistSettingsNow();
				}
				catch
				{
					if (value != null)
					{
						_configState.GameCoverMotion[text] = value;
					}
					throw;
				}
			}
			else
			{
				_configState.GameLocalApps.Remove(text, out GameLocalAppShortcut? value2);
				try
				{
					PersistSettingsNow();
				}
				catch
				{
					if ((object?)value2 != null)
					{
						_configState.GameLocalApps[text] = value2;
					}
					throw;
				}
			}
		}
		return new
		{
			ok = true,
			message = "已取消关联。没有删除本机文件。"
		};
	}

	private object PreviewGameLocalShortcut(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		if (FindLibraryTarget(text) == null)
		{
			return new
			{
				ok = false,
				message = "请先选游戏。"
			};
		}
		object obj = _saveGate;
		bool lockTaken = false;
		try
		{
			Monitor.Enter(obj, ref lockTaken);
			_pendingLocalShortcut = null;
		}
		finally
		{
			if (lockTaken)
			{
				Monitor.Exit(obj);
			}
		}
		Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
		{
			Title = "选择你信任的普通本机应用",
			Filter = "已签名的 Windows 应用 (*.exe)|*.exe",
			CheckFileExists = true,
			Multiselect = false
		};
		using (QamDialogGuard.BeginScope())
		{
			string? hash;
			FileStream? locked;
			if (!openFileDialog.ShowDialog().GetValueOrDefault())
			{
				obj = new
				{
					ok = false,
					cancelled = true
				};
			}
			else if (!TryTrustShortcut(openFileDialog.FileName, null, out hash, out locked) || hash == null)
			{
				obj = new
				{
					ok = false,
					message = "未确认是可信本机签名应用，没有保存，也没有启动。"
				};
			}
			else
			{
				locked?.Dispose();
				string ticket = Guid.NewGuid().ToString("N");
				lock (_saveGate)
				{
					_pendingLocalShortcut = new PendingLocalShortcut(ticket, text, new GameLocalAppShortcut(openFileDialog.FileName, hash), Environment.TickCount64 + 90000);
				}
				obj = new
				{
					ok = true,
					ticket = ticket,
					application = Path.GetFileName(openFileDialog.FileName)
				};
			}
		}
		return obj;
	}

	private object SaveGameLocalShortcut(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		string text2 = SaveStr(payload, "ticket");
		if (FindLibraryTarget(text) == null)
		{
			return new
			{
				ok = false,
				message = "游戏已离开当前库。"
			};
		}
		lock (_saveGate)
		{
			PendingLocalShortcut? pendingLocalShortcut = _pendingLocalShortcut;
			if ((object?)pendingLocalShortcut == null || pendingLocalShortcut.GameId != text || pendingLocalShortcut.Ticket != text2 || pendingLocalShortcut.Expires <= Environment.TickCount64)
			{
				return new
				{
					ok = false,
					message = "应用选择预览已失效，未保存。"
				};
			}
			_pendingLocalShortcut = null;
			if (!TryTrustShortcut(pendingLocalShortcut.Entry.Path, pendingLocalShortcut.Entry.Sha256, out string? _, out FileStream? locked))
			{
				return new
				{
					ok = false,
					message = "应用已变化或签名不再可信，未保存。"
				};
			}
			locked?.Dispose();
			_configState.GameLocalApps.TryGetValue(text, out GameLocalAppShortcut? value);
			_configState.GameLocalApps[text] = pendingLocalShortcut.Entry;
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				if ((object?)value == null)
				{
					_configState.GameLocalApps.Remove(text);
				}
				else
				{
					_configState.GameLocalApps[text] = value;
				}
				throw;
			}
			return new
			{
				ok = true,
				message = "已保存普通本机应用快捷项，没有启动。"
			};
		}
	}

	private object LaunchGameLocalShortcut(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		if (FindLibraryTarget(text) == null)
		{
			return new
			{
				ok = false,
				message = "游戏已离开当前库。"
			};
		}
		using WindowsIdentity ntIdentity = WindowsIdentity.GetCurrent();
		if (new WindowsPrincipal(ntIdentity).IsInRole(WindowsBuiltInRole.Administrator))
		{
			return new
			{
				ok = false,
				message = "当前 MaxTool 以管理员运行。为免顺带提权，请手动打开这款应用。"
			};
		}
		GameLocalAppShortcut? value;
		lock (_saveGate)
		{
			_configState.GameLocalApps.TryGetValue(text, out value);
		}
		if ((object?)value == null || !TryTrustShortcut(value.Path, value.Sha256, out string? _, out FileStream? locked))
		{
			return new
			{
				ok = false,
				message = "路径失效、签名不可信或文件已变，未启动。"
			};
		}
		using (locked)
		{
			using Process? process = Process.Start(new ProcessStartInfo(value.Path)
			{
				WorkingDirectory = Path.GetDirectoryName(value.Path),
				UseShellExecute = false
			});
			return new
			{
				ok = (process != null),
				message = ((process != null) ? "已向 Windows 请求打开应用。" : "未确认打开应用。")
			};
		}
	}

	private static bool TryTrustShortcut(string path, string? expected, out string? hash, out FileStream? locked)
	{
		hash = null;
		locked = null;
		try
		{
			if (!IsPlainLocalFile(path, ".exe"))
			{
				return false;
			}
			FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
			try
			{
				long length = fileStream.Length;
				if (length < 4096 || length > 134217728 || false || !HasTrustedWindowsSignature(path, fileStream))
				{
					return false;
				}
				hash = Convert.ToHexString(SHA256.HashData(fileStream));
				if (expected != null && !string.Equals(hash, expected, StringComparison.Ordinal))
				{
					return false;
				}
				locked = fileStream;
				return true;
			}
			finally
			{
				if (locked == null)
				{
					fileStream.Dispose();
				}
			}
		}
		catch
		{
			return false;
		}
	}

	private static bool IsPlainLocalFile(string path, string extension)
	{
		if (!Path.IsPathFullyQualified(path) || !string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		string fullPath = Path.GetFullPath(path);
		if (fullPath.Length < 4 || fullPath[1] != ':' || fullPath.AsSpan(2).Contains(':') || !File.Exists(fullPath) || new DriveInfo(Path.GetPathRoot(fullPath) ?? throw new IOException("Missing path component.")).DriveType != DriveType.Fixed)
		{
			return false;
		}
		for (string? text = fullPath; text != null; text = Path.GetDirectoryName(text))
		{
			if ((File.GetAttributes(text) & FileAttributes.ReparsePoint) != 0)
			{
				return false;
			}
		}
		return true;
	}

	[DllImport("wintrust.dll", ExactSpelling = true)]
	private static extern int WinVerifyTrust(nint hwnd, ref Guid action, ref SignaturePolicy data);

	internal static bool HasTrustedWindowsSignature(string path, FileStream file)
	{
		SignatureFile signatureFile = default(SignatureFile);
		signatureFile.Size = Marshal.SizeOf<SignatureFile>();
		signatureFile.Path = path;
		signatureFile.Handle = file.SafeFileHandle.DangerousGetHandle();
		SignatureFile structure = signatureFile;
		nint num = Marshal.AllocHGlobal(structure.Size);
		try
		{
			Marshal.StructureToPtr(structure, num, fDeleteOld: false);
			SignaturePolicy signaturePolicy = default(SignaturePolicy);
			signaturePolicy.Size = Marshal.SizeOf<SignaturePolicy>();
			signaturePolicy.UiChoice = 2u;
			signaturePolicy.RevocationChecks = 0u;
			signaturePolicy.UnionChoice = 1u;
			signaturePolicy.File = num;
			signaturePolicy.StateAction = 1u;
			signaturePolicy.ProviderFlags = 4224u;
			SignaturePolicy data = signaturePolicy;
			Guid action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
			int num2 = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
			try
			{
				return num2 == 0;
			}
			finally
			{
				data.StateAction = 2u;
				WinVerifyTrust(new IntPtr(-1), ref action, ref data);
			}
		}
		finally
		{
			Marshal.DestroyStructure<SignatureFile>(num);
			Marshal.FreeHGlobal(num);
		}
	}

	private static int FpsWindowWidth(HardwareDaemonStatus sample)
	{
		string gameFpsSource = sample.GameFpsSource;
		if (!(gameFpsSource == "etw"))
		{
			if (gameFpsSource == "rtss")
			{
				return 5000;
			}
			return 0;
		}
		return 2000;
	}

	private static bool IsOrdinaryGameFpsWindowVerified(GameActivitySnapshot game, HardwareDaemonStatus sample)
	{
		long tickCount = Environment.TickCount64;
		if (game.State == GameActivityState.Verified && !sample.DesktopMode && sample.FpsTargetPid == game.ProcessId && sample.HasFreshGameFps(tickCount))
		{
			return GamePresentAccumulator.PrimaryWindowMatches(game.ProcessId, sample.FpsPid, game.StartTimeUtcTicks, DateTime.UtcNow.Ticks, (int)(tickCount - sample.GameFpsObservedAtMs), FpsWindowWidth(sample));
		}
		return false;
	}

	private string PerformanceReportPath()
	{
		return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_settingsStore.SettingsFilePath)) ?? throw new IOException("Missing path component."), "last-game-performance.json");
	}

	private Dictionary<string, GamePerformanceReport> LoadPerformanceReports()
	{
		if (_performanceReports != null)
		{
			return _performanceReports;
		}
		Dictionary<string, GamePerformanceReport> dictionary = new Dictionary<string, GamePerformanceReport>(StringComparer.OrdinalIgnoreCase);
		try
		{
			string text = PerformanceReportPath();
			if (File.Exists(text) && new FileInfo(text).Length <= 2097152)
			{
				GamePerformanceReport[] array = JsonSerializer.Deserialize<GamePerformanceReport[]>(File.ReadAllText(text)) ?? Array.Empty<GamePerformanceReport>();
				foreach (GamePerformanceReport gamePerformanceReport in array)
				{
					if (!string.IsNullOrEmpty(gamePerformanceReport.GameId) && gamePerformanceReport.Sources != null)
					{
						dictionary[gamePerformanceReport.GameId] = gamePerformanceReport;
					}
				}
			}
		}
		catch (Exception ex)
		{
			LogDiag("performance report read: " + ex.GetType().Name);
		}
		return _performanceReports = dictionary;
	}

	private bool SavePerformanceReport(GamePerformanceReport report)
	{
		GamePerformanceReport report2 = report;
		Dictionary<string, GamePerformanceReport> reports = LoadPerformanceReports();
		reports[report2.GameId] = report2 with
		{
			Sources = report2.Sources.Select((GamePerformanceSource source) => source with
			{
				Pid = 0
			}).ToArray()
		};
		if (reports.Count > 64)
		{
			RemoveOldest(reports.Count - 64);
		}
		string text = PerformanceReportPath();
		string text2 = text + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(text) ?? throw new IOException("Missing path component."));
			byte[] array = JsonSerializer.SerializeToUtf8Bytes(reports.Values.Select((GamePerformanceReport item) => item with
			{
				Sources = item.Sources.Select((GamePerformanceSource source) => source with
				{
					Pid = 0
				}).ToArray()
			}));
			while (array.Length > 2097152 && reports.Count > 1)
			{
				RemoveOldest(Math.Max(1, reports.Count / 4));
				array = JsonSerializer.SerializeToUtf8Bytes(reports.Values.Select((GamePerformanceReport item) => item with
				{
					Sources = item.Sources.Select((GamePerformanceSource source) => source with
					{
						Pid = 0
					}).ToArray()
				}));
			}
			if (array.Length > 2097152)
			{
				throw new IOException("Performance report storage limit exceeded");
			}
			File.WriteAllBytes(text2, array);
			File.Move(text2, text, overwrite: true);
			return true;
		}
		catch (Exception ex)
		{
			LogDiag("performance report save: " + ex.GetType().Name);
			try
			{
				File.Delete(text2);
			}
			catch
			{
			}
			return false;
		}
		void RemoveOldest(int count)
		{
			GamePerformanceReport[] array2 = (from item in reports.Values
				where !string.Equals(item.GameId, report2.GameId, StringComparison.OrdinalIgnoreCase)
				orderby item.EndedUtc
				select item).Take(count).ToArray();
			foreach (GamePerformanceReport gamePerformanceReport in array2)
			{
				reports.Remove(gamePerformanceReport.GameId);
			}
		}
	}

	private GamePerformanceReport? ReadPerformanceReport(string? gameId, bool loadHistory = true)
	{
		if (string.IsNullOrWhiteSpace(gameId))
		{
			return null;
		}
		lock (_performanceReportGate)
		{
			GamePerformanceRun? performanceRun = _performanceRun;
			if (performanceRun != null && string.Equals(performanceRun.GameId, gameId, StringComparison.OrdinalIgnoreCase))
			{
				return performanceRun.Render(DateTime.UtcNow, Environment.TickCount64, running: true);
			}
			return (loadHistory ? LoadPerformanceReports() : _performanceReports)?.GetValueOrDefault(gameId);
		}
	}

	private object SetGamePerformanceRecording(JsonElement payload)
	{
		JsonElement value = default(JsonElement);
		bool flag = payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("enabled", out value);
		if (!flag)
		{
			flag = (int)(value.ValueKind - 5) > 1;
		}
		if (flag)
		{
			return new
			{
				ok = false,
				enabled = _configState.GamePerformanceRecordingEnabled
			};
		}
		bool boolean = value.GetBoolean();
		lock (_saveGate)
		{
			if (_configState.GamePerformanceRecordingEnabled != boolean)
			{
				GamePerformanceConsent.Write(_settingsStore.SettingsFilePath, boolean);
				if (boolean)
				{
					Interlocked.Exchange(ref _performanceOptInUtcTicks, DateTime.UtcNow.Ticks);
				}
				_configState.GamePerformanceRecordingEnabled = boolean;
			}
		}
		if (!boolean)
		{
			lock (_performanceReportGate)
			{
				_performanceRun = null;
			}
		}
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			enabled = boolean
		};
	}

	private Guid? PreparePerformanceRun(GameActivitySnapshot activity, DateTime now, long tick)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return null;
		}
		bool flag = false;
		Guid value = Guid.Empty;
		lock (_performanceReportGate)
		{
			if (!_configState.GamePerformanceRecordingEnabled)
			{
				_performanceRun = null;
				return Guid.Empty;
			}
			if (_runningTracker.Activity.Generation != activity.Generation)
			{
				return Guid.Empty;
			}
			if (activity.State == GameActivityState.Unknown || (activity.State == GameActivityState.Verified && !_runningTracker.IsActivityCurrent(activity)))
			{
				_performanceRun?.BreakSegment();
				return Guid.Empty;
			}
			GamePerformanceRun? performanceRun = _performanceRun;
			if (performanceRun != null && !performanceRun.Owns(activity))
			{
				_performanceRun = null;
				if (performanceRun.HasEvidence)
				{
					flag = SavePerformanceReport(performanceRun.Render(now, tick, running: false, activity.State == GameActivityState.Verified));
				}
			}
			if ((object)activity != null && activity.State == GameActivityState.Verified)
			{
				string? id = activity.GameId;
				if (id != null && id.Length > 0 && activity.ProcessId > 4 && activity.StartTimeUtcTicks > 0 && !id.StartsWith("running:", StringComparison.OrdinalIgnoreCase) && _gameCacheView.Any((GameEntry entry) => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase)))
				{
					if (_performanceRun == null)
					{
						_performanceRun = new GamePerformanceRun(activity, now, tick, Interlocked.Read(ref _performanceOptInUtcTicks));
					}
					value = _performanceRun.ReportSession;
				}
			}
		}
		if (flag)
		{
			SetPerformanceReportReadyNotice();
		}
		return value;
	}

	private void ObservePerformanceRun(GameActivitySnapshot activity, SystemControlState state, Guid? session)
	{
		if (session.GetValueOrDefault() == Guid.Empty)
		{
			return;
		}
		lock (_performanceReportGate)
		{
			if (!_configState.GamePerformanceRecordingEnabled)
			{
				return;
			}
			GamePerformanceRun? performanceRun = _performanceRun;
			if (performanceRun == null)
			{
				return;
			}
			Guid reportSession = performanceRun.ReportSession;
			Guid? guid = session;
			if (guid.HasValue && !(reportSession != guid.GetValueOrDefault()) && performanceRun.Owns(activity))
			{
				if (_runningTracker.Activity.Generation != activity.Generation || !_runningTracker.IsActivityCurrent(activity))
				{
					performanceRun.BreakSegment();
				}
				else
				{
					performanceRun.Observe(state.HardwareService, state.ReportSensors, Environment.TickCount64);
				}
			}
		}
	}

	private void SetPerformanceReportReadyNotice()
	{
		BroadcastEvent("toast", new
		{
			kind = "info",
			message = "本局性能报告已整理，可在游戏详情查看。"
		});
	}

	internal void SetLivingRoomMode(bool active)
	{
		if (LivingRoomMode != active)
		{
			LivingRoomMode = active;
			this.RequestLivingRoomMode?.Invoke(active);
			BroadcastStateSnapshot();
		}
	}

	private object ChangeLivingRoomMode(JsonElement payload)
	{
		JsonElement value;
		bool flag = !payload.TryGetProperty("enabled", out value);
		if (!flag)
		{
			flag = (int)(value.ValueKind - 5) > 1;
		}
		if (flag)
		{
			return new
			{
				ok = false
			};
		}
		SetLivingRoomMode(value.GetBoolean());
		return new
		{
			ok = true,
			livingRoomMode = LivingRoomMode
		};
	}

	private object SetStartupPresentation(JsonElement payload)
	{
		string text = SaveStr(payload, "mode");
		bool flag;
		switch (text)
		{
		case "desktop":
		case "living-room":
		case "steam":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (!flag)
		{
			return new
			{
				ok = false,
				message = "没有选择开机入口。"
			};
		}
		JsonElement value;
		bool flag2 = text == "steam" && payload.TryGetProperty("confirmSteamStartup", out value) && value.ValueKind == JsonValueKind.True;
		if (text == "steam" && !flag2)
		{
			return new
			{
				ok = false,
				message = "没有确认下次启动可打开 Steam，当前开机入口未改。"
			};
		}
		lock (_saveGate)
		{
			string startupPresentation = _configState.StartupPresentation;
			_configState.StartupPresentation = text;
			try
			{
				PersistSettingsNow();
				WriteSteamStartupConsent(flag2);
			}
			catch
			{
				_configState.StartupPresentation = startupPresentation;
				PersistSettingsNow();
				throw;
			}
		}
		return new
		{
			ok = true,
			mode = text,
			automaticStartupConfirmed = flag2,
			message = (flag2 ? "确认下次启动可以请求 Steam 大屏。找不到可信 Steam 时留在桌面，未改自启动开关。" : "已保存，未改自启动开关。")
		};
	}

	private object ToggleLibraryFavorite(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		if (FindLibraryTarget(text) == null)
		{
			return new
			{
				ok = false,
				message = "这项游戏已不在当前库。"
			};
		}
		lock (_saveGate)
		{
			HashSet<string> favoriteGameIds = _configState.FavoriteGameIds;
			HashSet<string> hashSet = new HashSet<string>(favoriteGameIds ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
			if (!hashSet.Remove(text))
			{
				hashSet.Add(text);
			}
			_configState.FavoriteGameIds = hashSet;
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				_configState.FavoriteGameIds = favoriteGameIds ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				throw;
			}
			return new
			{
				ok = true,
				favorites = hashSet
			};
		}
	}

	private object BigGameLibraryOverview()
	{
		if (_libraryStatus != "ready")
		{
			return new
			{
				ok = false,
				message = "游戏库仍在读取。"
			};
		}
		string[] entries = (from g in _gameCacheView
			where g.Platform != GamePlatform.RunningProcess
			select g.Id).Distinct<string>(StringComparer.OrdinalIgnoreCase).Take(150).ToArray();
		HashSet<string> known = _saveStore.Snapshot().Games.Select((SaveGameTarget x) => x.GameId).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
		Dictionary<string, DateTimeOffset> dates = (from b in _saveStore.ListBackups(null)
			where known.Contains(b.GameId) && entries.Contains<string>(b.GameId, StringComparer.OrdinalIgnoreCase)
			select b).GroupBy<SaveBackupRecord, string>((SaveBackupRecord b) => b.GameId, StringComparer.OrdinalIgnoreCase).ToDictionary<IGrouping<string, SaveBackupRecord>, string, DateTimeOffset>((IGrouping<string, SaveBackupRecord> g) => g.Key, (IGrouping<string, SaveBackupRecord> g) => g.Max((SaveBackupRecord b) => b.CreatedAt), StringComparer.OrdinalIgnoreCase);
		return new
		{
			ok = true,
			dates = dates
		};
	}

	private bool TryApplyGamePower(GameActivitySnapshot activity, int watts)
	{
		lock (_manualPowerSubmit)
		{
			if (watts < 3 || watts > 120)
			{
				_gamePowerMessage = "未启用专属功耗，跟随全局";
				return true;
			}
			if (!HardwareControlActive)
			{
				_gamePowerMessage = "功耗控制未启用，未下发专属档";
				return true;
			}
			if (activity.State != GameActivityState.Verified || !_runningTracker.IsActivityCurrent(activity))
			{
				return false;
			}
			PowerWriteScope decision = ReadScopeLocked();
			GamePowerLease? gamePowerLease = _gamePowerLease;
			if (gamePowerLease != null && (gamePowerLease.Ticket.Scope.OnAc != decision.OnAc ||
				gamePowerLease.Ticket.Scope.TdpWriteContext != decision.TdpWriteContext))
			{
				if (gamePowerLease.WorkerRunning || gamePowerLease.Restoring) return false;
				_gamePowerLease = null;
				gamePowerLease = null;
			}
			if (gamePowerLease != null)
			{
				if (gamePowerLease.Activity.Generation != activity.Generation)
				{
					return false;
				}
				if (gamePowerLease.Ticket.Target.StapmWatts == watts)
				{
					return true;
				}
				if (!TryRestoreGamePower(activity))
				{
					return false;
				}
			}
			TdpPowerTarget target = BuildManualPowerTarget(watts, _configState.FlatPowerLock, unlocked: false, watts, watts);
			PowerWriteTicket? powerWriteTicket = CaptureBackgroundPower(target, decision);
			if (powerWriteTicket.HasValue)
			{
				PowerWriteTicket valueOrDefault = powerWriteTicket.GetValueOrDefault();
				if (valueOrDefault.Scope.GameGeneration == activity.Generation)
				{
					GamePowerLease lease = new GamePowerLease(valueOrDefault, activity, _manualPowerOwner);
					_manualTakeoverGameGeneration = -1L;
					_gamePowerLease = lease;
					_gamePowerMessage = "已排队，等待功耗服务与读回";
					Task.Run(() => RunGamePowerApplyAsync(lease));
					return true;
				}
			}
			return false;
		}
	}

	private async Task RunGamePowerApplyAsync(GamePowerLease lease)
	{
		await _tdpFastGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			HardwareDaemonStatus? beforeHw = _systemController.HardwareClient.ReadFreshTdp();
			TdpPowerTarget? before = MatchesTdpContext(beforeHw, lease.Ticket.Scope) ? ReadExactTdp(beforeHw) : null;
			lock (_manualPowerSubmit)
			{
				PowerWriteScope powerWriteScope = ReadScopeLocked();
				if (_gamePowerLease != lease || lease.ManualOwner != _manualPowerOwner || !_backgroundPowerEpoch.IsCurrent(lease.Ticket) || powerWriteScope.GameGeneration != lease.Activity.Generation || !_runningTracker.IsActivityCurrent(lease.Activity))
				{
					return;
				}
				lease.Before = before;
				if (!before.HasValue)
				{
					lease.AwaitingService = true;
					lease.RetryAfterUtc = DateTime.UtcNow.AddSeconds(6.0);
					_gamePowerMessage = "等待可读的功耗服务，未写入专属档";
					return;
				}
				if (before.Value == lease.Ticket.Target)
				{
					_gamePowerMessage = "现有功耗上限与专属档吻合，无需写入";
					return;
				}
				lease.MayHaveWritten = true;
			}
			TdpPowerTarget target = lease.Ticket.Target;
			var (flag, text, hw) = _systemController.HardwareClient.SetTdp(target.StapmWatts, target.SlowWatts, target.FastWatts,
				expectedOnAc: lease.Ticket.Scope.OnAc, expectedPowerContext: lease.Ticket.Scope.TdpWriteContext);
			flag = flag && MatchesTdpContext(hw, lease.Ticket.Scope);
			lock (_manualPowerSubmit)
			{
				PowerWriteScope powerWriteScope2 = ReadScopeLocked();
				if (_gamePowerLease != lease || lease.ManualOwner != _manualPowerOwner || powerWriteScope2.GameGeneration != lease.Activity.Generation || !_backgroundPowerEpoch.IsCurrent(lease.Ticket) || !_runningTracker.IsActivityCurrent(lease.Activity))
				{
					LogDiag($"game-power late receipt game={lease.Activity.Generation}, accepted={flag}");
					return;
				}
				TdpVerification tdpVerification = VerifyPowerReadback(target, hw);
				_gamePowerMessage = ((flag && tdpVerification.Verified) ? $"专属功耗已核验 {target.StapmWatts} W" : ("专属功耗未完全核验" + (string.IsNullOrWhiteSpace(text) ? "" : ("：" + text))));
				if (flag && tdpVerification.Verified)
				{
					_tdpReconciler.RecordApplied(DateTime.UtcNow, target);
				}
				BroadcastEvent("gamePowerOutcome", new
				{
					generation = lease.Activity.Generation,
					accepted = flag,
					verification = tdpVerification,
					message = _gamePowerMessage
				});
			}
		}
		catch (Exception ex)
		{
			LogDiag("game-power apply: " + ex.Message);
		}
		finally
		{
			lock (_manualPowerSubmit)
			{
				lease.WorkerRunning = false;
				if (_gamePowerLease == lease && !lease.MayHaveWritten && !lease.AwaitingService && !lease.Before.HasValue)
				{
					_gamePowerLease = null;
				}
			}
			_tdpFastGate.Release();
		}
	}

	private bool HoldGenericPowerForOwnedProfile(PowerWriteScope scope, bool serviceReady, DateTime now)
	{
		lock (_manualPowerSubmit)
		{
			GameActivitySnapshot activity = _runningTracker.Activity;
			if ((object)activity != null && activity.State == GameActivityState.Verified)
			{
				string? gameId = activity.GameId;
				if (gameId != null && _manualTakeoverGameGeneration != scope.GameGeneration && _configState.PerGameProfiles.TryGetValue(gameId, out GamePerformanceProfile? value) && value.Enabled)
				{
					int tdpWatts = value.TdpWatts;
					if (tdpWatts >= 3 && tdpWatts <= 120)
					{
						GamePowerLease? gamePowerLease = _gamePowerLease;
						if (gamePowerLease != null && (gamePowerLease.Ticket.Scope.OnAc != scope.OnAc ||
							gamePowerLease.Ticket.Scope.TdpWriteContext != scope.TdpWriteContext) && !gamePowerLease.WorkerRunning && !gamePowerLease.Restoring)
						{
							_gamePowerLease = null;
							TryApplyGamePower(activity, tdpWatts);
							return true;
						}
						if (gamePowerLease == null || gamePowerLease.Activity.Generation != scope.GameGeneration)
						{
							TryApplyGamePower(activity, tdpWatts);
							return true;
						}
						if (gamePowerLease.AwaitingService && !gamePowerLease.WorkerRunning && serviceReady && now >= gamePowerLease.RetryAfterUtc && gamePowerLease.ManualOwner == _manualPowerOwner && scope == gamePowerLease.Ticket.Scope)
						{
							_gamePowerLease = null;
							TryApplyGamePower(gamePowerLease.Activity, gamePowerLease.Ticket.Target.StapmWatts);
							return true;
						}
						return gamePowerLease.WorkerRunning || gamePowerLease.Restoring || !gamePowerLease.Before.HasValue;
					}
				}
			}
			return false;
		}
	}

	private bool TryRestoreGamePower(GameActivitySnapshot activity)
	{
		lock (_manualPowerSubmit)
		{
			GamePowerLease? lease = _gamePowerLease;
			if (lease == null || lease.Activity.Generation != activity.Generation)
			{
				return true;
			}
			if (lease.WorkerRunning)
			{
				return false;
			}
			PowerWriteScope scope = ReadScopeLocked();
			if (!lease.MayHaveWritten || lease.ManualOwner != _manualPowerOwner || lease.Ticket.Scope.OnAc != scope.OnAc || lease.Ticket.Scope.TdpWriteContext != scope.TdpWriteContext || lease.Ticket.Scope.DeviceGeneration != scope.DeviceGeneration)
			{
				_gamePowerLease = null;
				_gamePowerMessage = "没有属于旧游戏且需撤回的功耗；保留当前功耗控制";
				return true;
			}
			if (lease.Restoring || DateTime.UtcNow < lease.RetryAfterUtc || Volatile.Read(ref _powerSuspended) != 0)
			{
				return false;
			}
			lease.Restoring = true;
			lease.RetryAfterUtc = DateTime.UtcNow.AddSeconds(3.0);
			Task.Run(() => RestoreGamePowerAsync(lease, scope));
			return false;
		}
	}

	private async Task RestoreGamePowerAsync(GamePowerLease lease, PowerWriteScope expectedScope)
	{
		await _tdpFastGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			HardwareDaemonStatus? beforeHw = _systemController.HardwareClient.ReadFreshTdp();
			TdpPowerTarget? tdpPowerTarget = MatchesTdpContext(beforeHw, expectedScope) ? ReadExactTdp(beforeHw) : null;
			lock (_manualPowerSubmit)
			{
				if (!HasTdpContext(expectedScope) || lease != _gamePowerLease || ReadScopeLocked() != expectedScope || lease.ManualOwner != _manualPowerOwner || Volatile.Read(ref _powerSuspended) != 0)
				{
					return;
				}
				if (!tdpPowerTarget.HasValue || !lease.Before.HasValue)
				{
					_gamePowerMessage = "旧专属档原值或读回不全，暂不覆盖现值";
					return;
				}
				TdpPowerTarget value = lease.Before.Value;
				TdpPowerTarget target = lease.Ticket.Target;
				TdpPowerTarget value2 = tdpPowerTarget.Value;
				if (value2 == value || !PartOwned(value2.StapmWatts, value.StapmWatts, target.StapmWatts) || !PartOwned(value2.SlowWatts, value.SlowWatts, target.SlowWatts) || !PartOwned(value2.FastWatts, value.FastWatts, target.FastWatts))
				{
					_gamePowerLease = null;
					_gamePowerMessage = ((value2 == value) ? "专属档已恢复原上限" : "现有功耗不同于本次改动，保留现值");
					return;
				}
			}
			TdpPowerTarget value3 = lease.Before.Value;
			var (flag, _, hw) = _systemController.HardwareClient.SetTdp(value3.StapmWatts, value3.SlowWatts, value3.FastWatts,
				expectedOnAc: expectedScope.OnAc, expectedPowerContext: expectedScope.TdpWriteContext);
			flag = flag && MatchesTdpContext(hw, expectedScope);
			lock (_manualPowerSubmit)
			{
				if (lease == _gamePowerLease && !(ReadScopeLocked() != expectedScope) && lease.ManualOwner == _manualPowerOwner && Volatile.Read(ref _powerSuspended) == 0)
				{
					if (flag && VerifyPowerReadback(value3, hw).Verified)
					{
						_gamePowerLease = null;
						_gamePowerMessage = "专属档已恢复并读回原上限";
						_tdpReconciler.RecordApplied(DateTime.UtcNow, value3);
					}
					else
					{
						_gamePowerMessage = "专属档恢复尚未核验";
					}
				}
			}
		}
		catch (Exception ex)
		{
			LogDiag("game-power restore: " + ex.Message);
		}
		finally
		{
			lock (_manualPowerSubmit)
			{
				lease.Restoring = false;
			}
			_tdpFastGate.Release();
		}
		static bool PartOwned(int num, int previous, int requested)
		{
			if (num != requested)
			{
				return num == previous;
			}
			return true;
		}
	}

	private static TdpPowerTarget? ReadExactTdp(HardwareDaemonStatus? hardware)
	{
		if (FreshTdpReadback(hardware))
		{
			double? hwStapmLimitWatts = hardware.HwStapmLimitWatts;
			if (hwStapmLimitWatts.HasValue)
			{
				double valueOrDefault = hwStapmLimitWatts.GetValueOrDefault();
				hwStapmLimitWatts = hardware.HwSlowLimitWatts;
				if (hwStapmLimitWatts.HasValue)
				{
					double valueOrDefault2 = hwStapmLimitWatts.GetValueOrDefault();
					hwStapmLimitWatts = hardware.HwFastLimitWatts;
					if (hwStapmLimitWatts.HasValue)
					{
						double valueOrDefault3 = hwStapmLimitWatts.GetValueOrDefault();
						if (double.IsFinite(valueOrDefault) && double.IsFinite(valueOrDefault2) && double.IsFinite(valueOrDefault3) && valueOrDefault == Math.Round(valueOrDefault) && valueOrDefault2 == Math.Round(valueOrDefault2) && valueOrDefault3 == Math.Round(valueOrDefault3) && !(valueOrDefault < 3.0) && !(valueOrDefault > 120.0) && !(valueOrDefault2 < 3.0) && !(valueOrDefault2 > 130.0) && !(valueOrDefault3 < valueOrDefault2) && !(valueOrDefault3 > 140.0))
						{
							return new TdpPowerTarget((int)valueOrDefault, (int)valueOrDefault2, (int)valueOrDefault3);
						}
					}
				}
			}
		}
		return null;
	}

	private GameEntry? FindLibraryTarget(string id)
	{
		string id2 = id;
		if (_libraryStatus != "ready" || string.IsNullOrWhiteSpace(id2))
		{
			return null;
		}
		GameEntry[] array = _gameCacheView.Where((GameEntry g) => g.Platform != GamePlatform.RunningProcess && string.Equals(g.Id, id2, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
		if (array.Length != 1)
		{
			return null;
		}
		return array[0];
	}

	private void InitGlobalInputTools()
	{
		_inputHubService.GlobalWheelStateChanged += OnGlobalWheelStateChanged;
		_inputHubService.ToggleGlobalWheelRequested += OnGlobalWheelHotkeyTriggered;
		_inputHubService.TouchImeToggleRequested += OnTouchImeHotkeyTriggered;
		_inputHubService.GamepadImeToggleRequested += OnGamepadImeHotkeyTriggered;
		_inputHubService.TaskMgrToggleRequested += OnTaskMgrHotkeyTriggered;
		_inputHubService.DualImeDisconnected = () => _gamepadImeOverlay?.DisconnectPad();
		_inputHubService.DualImeGamepadConsumer = (XInputGamepad gp) => _gamepadImeOverlay?.TryConsumeGamepadFrame(gp) ?? false;
		if (!IsVerifyOrCaptureCliRun)
		{
			_virtualControllerService.SetScreenTouchpadGyroDemand(_configState.GlobalTouchpadEnabled && !string.Equals(_configState.GlobalVpadGyroMode, "off", StringComparison.OrdinalIgnoreCase));
			_virtualControllerService.ApplySettings(_configState);
			if (_configState.GlobalTouchpadEnabled)
			{
				_uiThread.BeginInvoke(new Action(SyncGlobalVirtualGamepadFromSettings));
			}
		}
	}

	private async Task<object> ToggleDualImeAsync(JsonElement payload)
	{
		if (IsModuleDisabled("ime"))
		{
			return new { ok = false, message = "双模输入法已在「系统设置 → 模块管理」中停用", touchImeOpen = false, gamepadImeOpen = false };
		}
		string mode = "touch";
		if (payload.TryGetProperty("mode", out var value) && value.ValueKind == JsonValueKind.String)
		{
			mode = (value.GetString() ?? "touch").Trim().ToLowerInvariant();
		}
		if (mode == "close")
		{
			await _uiThread.InvokeAsync(delegate
			{
				_touchImeOverlay?.HideOverlay();
				_gamepadImeOverlay?.HideOverlay();
			});
			return new
			{
				ok = true,
				touchImeOpen = false,
				gamepadImeOpen = false,
				activeMode = ""
			};
		}
		if (mode != "gamepad")
		{
			mode = "touch";
		}
		this.RequestHideQam?.Invoke();
		bool opened=true;
        await _uiThread.InvokeAsync((Func<Task>)async delegate
		{
			string webUiRoot = Path.Combine(AppContext.BaseDirectory, "WebUI");
			if (mode == "gamepad")
			{
				if (_gamepadImeOverlay?.IsActiveOrLoading ?? false)
				{
					_gamepadImeOverlay.HideOverlay();
				}
				else
				{
					_touchImeOverlay?.HideOverlay();
					if (_gamepadImeOverlay == null)
					{
						_gamepadImeOverlay = new DualImeOverlayWindow(() => GetUiEnvironmentAsync(Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "WebView2")), webUiRoot, "gamepad", () => { SyncGamepadImeMuteState(); BroadcastStateSnapshot(); }, () => NormalizeUiMemoryMode(_configState.UiMemoryMode));
					}
					SyncDualImeAppearance();
					await _gamepadImeOverlay.ShowOverlayAsync();
                    opened=_gamepadImeOverlay.IsActiveOrLoading;
				}
			}
			else if (_touchImeOverlay?.IsActiveOrLoading ?? false)
			{
				_touchImeOverlay.HideOverlay();
			}
			else
			{
				_gamepadImeOverlay?.HideOverlay();
				if (_touchImeOverlay == null)
				{
					_touchImeOverlay = new DualImeOverlayWindow(() => GetUiEnvironmentAsync(Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "WebView2")), webUiRoot, "touch", BroadcastStateSnapshot, () => NormalizeUiMemoryMode(_configState.UiMemoryMode));
				}
				SyncDualImeAppearance();
				await _touchImeOverlay.ShowOverlayAsync();
                    opened=_touchImeOverlay.IsActiveOrLoading;
			}
		}).Task.Unwrap();
		SyncGamepadImeMuteState();
		bool flag = _touchImeOverlay?.IsActiveOrLoading ?? false;
		bool flag2 = _gamepadImeOverlay?.IsActiveOrLoading ?? false;
		return new
		{
			ok = opened,
            message=opened ? "" : "输入法初始化失败，请重试",
            touchImeOpen = flag,
			gamepadImeOpen = flag2,
			activeMode = (flag2 ? "gamepad" : (flag ? "touch" : ""))
		};
	}

	private void SyncGamepadImeMuteState()
	{
		if (_gamepadImeOverlay?.IsOpen ?? false)
		{
			_virtualControllerService.SetOverlayInputMuted(muted: true);
			_gyroService.SetOverlayInputMuted(muted: true);
			_joyConService?.SetOverlayInputMuted(muted: true);
		}
		else
		{
			ReleaseGamepadImeMuteIfIdle();
		}
	}

	private void ReleaseGamepadImeMuteIfIdle()
	{
		DualImeOverlayWindow? gamepadImeOverlay = _gamepadImeOverlay;
		if (Round2InputPolicy.CanUnmute(IsModuleDisabled("gamepad"), gamepadImeOverlay?.IsOpen ?? false, _qamPresented && _configState.MuteGameGamepadInOverlay))
		{
			_virtualControllerService.SetOverlayInputMuted(muted: false);
			_gyroService.SetOverlayInputMuted(muted: false);
			_joyConService?.SetOverlayInputMuted(muted: false);
			_globalVirtualGamepad?.SetOverlayInputMuted(muted: false);
		}
	}

	private void DisposeGlobalInputTools()
	{
		_inputHubService.GlobalWheelStateChanged -= OnGlobalWheelStateChanged;
		_inputHubService.ToggleGlobalWheelRequested -= OnGlobalWheelHotkeyTriggered;
		_inputHubService.TouchImeToggleRequested -= OnTouchImeHotkeyTriggered;
		_inputHubService.GamepadImeToggleRequested -= OnGamepadImeHotkeyTriggered;
		_inputHubService.TaskMgrToggleRequested -= OnTaskMgrHotkeyTriggered;
		try
		{
			if (_taskUi.IsValueCreated && _taskUi.Value.IsCompletedSuccessfully)
			{
				var dispatcher = _taskUi.Value.Result;
				if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
				{
					dispatcher.Invoke(() =>
					{
						try { _taskMgrForm?.Close(); } catch { }
						_taskMgrForm = null;
					}, DispatcherPriority.Normal, System.Threading.CancellationToken.None, TimeSpan.FromSeconds(2));
					dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
				}
			}
		}
		catch (Exception ex) { LogDiag("[task-close] " + ex.Message); }
		_inputHubService.DualImeDisconnected = null;
		_inputHubService.DualImeGamepadConsumer = null;
		try
		{
			_touchImeOverlay?.DisposeWebViewForExit();
		}
		catch
		{
		}
		_touchImeOverlay = null;
		try
		{
			_gamepadImeOverlay?.DisposeWebViewForExit();
		}
		catch
		{
		}
		_gamepadImeOverlay = null;
		try
		{
			_globalWheelOverlay?.CloseWithoutAction();
		}
		catch
		{
		}
		_globalWheelOverlay = null;
		try
		{
			_globalVirtualGamepad?.Dispose();
		}
		catch
		{
		}
		_globalVirtualGamepad = null;
	}

	private void SyncGlobalVirtualGamepadFromSettings()
	{
		_virtualControllerService.SetScreenTouchpadGyroDemand(_configState.GlobalTouchpadEnabled && !string.Equals(_configState.GlobalVpadGyroMode, "off", StringComparison.OrdinalIgnoreCase));
		_virtualControllerService.ApplySettings(_configState);
		if (IsVerifyOrCaptureCliRun || (!_configState.GlobalTouchpadEnabled && _globalVirtualGamepad == null))
		{
			return;
		}
		_uiThread.Invoke(delegate
		{
			if (!_configState.GlobalTouchpadEnabled)
			{
				if (_globalVirtualGamepad != null)
				{
					_globalVirtualGamepad.Dispose();
					_globalVirtualGamepad = null;
				}
			}
			else
			{
				string layoutMode = GlobalVirtualGamepadOverlay.NormalizeLayout(_configState.GlobalVirtualGamepadLayout);
				string leftPadMode = GlobalVirtualGamepadOverlay.NormalizeLeftPad(_configState.GlobalTouchpadLeftMode);
				string rightPadMode = GlobalVirtualGamepadOverlay.NormalizeRightPad(_configState.GlobalTouchpadRightMode);
				bool globalVpadHapticsEnabled = _configState.GlobalVpadHapticsEnabled;
				string hapticsStrength = GlobalVirtualGamepadOverlay.NormalizeHapticsStrength(_configState.GlobalVpadHapticsStrength);
				string gyroMode = GlobalVirtualGamepadOverlay.NormalizeGyroMode(_configState.GlobalVpadGyroMode);
				int widthPercent = Math.Clamp(_configState.GlobalTouchpadWidthPercent, 14, 28);
				int opacityPercent = Math.Clamp(_configState.GlobalTouchpadOpacityPercent, 20, 85);
				if (_globalVirtualGamepad == null)
				{
					_globalVirtualGamepad = new GlobalVirtualGamepadOverlay(_uiThread, layoutMode, leftPadMode, rightPadMode, globalVpadHapticsEnabled, hapticsStrength, gyroMode, widthPercent, opacityPercent, ReadVirtualGamepadGyro, DisableGlobalTouchpadFromOverlay, _virtualControllerService.UpdateExternalDs4Touch);
				}
				else
				{
					_globalVirtualGamepad.UpdateOptions(layoutMode, leftPadMode, rightPadMode, globalVpadHapticsEnabled, hapticsStrength, gyroMode, widthPercent, opacityPercent);
				}
			}
		});
	}

	private (bool Available, double YawDegPerSec, double PitchDegPerSec) ReadVirtualGamepadGyro()
	{
		GyroLiveReadingSnapshot liveReading = _gyroService.GetLiveReading();
		return (Available: liveReading.SensorAvailable, YawDegPerSec: liveReading.YawDegPerSec, PitchDegPerSec: liveReading.PitchDegPerSec);
	}

	private void DisableGlobalTouchpadFromOverlay()
	{
		_uiThread.BeginInvoke((Action)delegate
		{
			lock (_saveGate)
			{
				_configState.GlobalTouchpadEnabled = false;
				PersistSettingsNow();
			}
			SyncGlobalVirtualGamepadFromSettings();
			BroadcastStateSnapshot();
		});
	}

	private void SaveWheelPositionFromOverlay(int posXPermille, int posYPermille)
	{
		_uiThread.BeginInvoke((Action)delegate
		{
			lock (_saveGate)
			{
				_configState.GlobalWheelPosXPermille = Math.Clamp(posXPermille, 50, 950);
				_configState.GlobalWheelPosYPermille = Math.Clamp(posYPermille, 50, 950);
				PersistSettingsNow();
			}
			BroadcastStateSnapshot();
		});
	}

	private double? GetLatestLiveFpsForTaskMgr()
	{
		try
		{
			var snap = _systemSnapshotLatest;
			int fps = snap?.ScreenOutputFps ?? snap?.CurrentFps ?? 0;
			return fps > 0 ? fps : null;
		}
		catch
		{
			return null;
		}
	}

	private MaxTool.App.TaskMgr.TaskMgrHostAppearance BuildTaskMgrHostAppearance()
	{
		string theme = UiThemeCatalog.Normalize(_configState.UiTheme);
		string style = NormalizeUiStyle(_configState.UiStyle);
		int fontScale = NormalizeUiFontScale(_configState.UiFontScalePercent);
		int cardOpacity = Math.Clamp(_configState.UiCardOpacityPercent, 0, 100);
		return new MaxTool.App.TaskMgr.TaskMgrHostAppearance(theme, style, UiThemeCatalog.IsLight(theme), EffectiveLanguage, fontScale, cardOpacity);
	}

	private void SyncTaskMgrHostAppearance()
	{
		var form = _taskMgrForm;
		if (form != null && !form.IsDisposed)
		{
			form.SyncHostAppearance(BuildTaskMgrHostAppearance());
		}
	}

	internal Action<bool>? TaskMgrWindowVisibility { get; set; }

	public async void OpenOrFocusTaskManagerFromSignal()
	{
		try
		{
			bool ownedRecovery = IsModuleDisabled("taskmgr") && MaxTool.TaskMgr.Core.Services.TaskMgrEngine.TryGetReplaceSystemTaskMgrState(out bool ours, out _) && ours;
			await OpenOrFocusTaskManagerAsync(toggleIfForeground: false, ownedRecovery: ownedRecovery).ConfigureAwait(false);
		}
		catch (Exception ex) { LogDiag("[task-signal] " + ex.Message); }
	}

	private async Task<object> OpenOrFocusTaskManagerAsync(bool toggleIfForeground, bool toggleIfOpen = false, bool ownedRecovery = false)
	{
		if (IsModuleDisabled("taskmgr") && !ownedRecovery)
		{
			return new { ok = false, message = "内置任务管理器已在「系统设置 → 模块管理」中停用" };
		}
		if (Interlocked.CompareExchange(ref _taskMgrOpening, 1, 0) != 0)
		{
			return new { ok = true, open = true, message = "正在打开 MaxTool 任务管理" };
		}
		try
		{
		this.RequestHideQam?.Invoke();
		bool isOpen = false;
		var taskDispatcher = await _taskUi.Value.ConfigureAwait(false);
		await taskDispatcher.InvokeAsync(delegate
		{
			if (_taskMgrForm != null && !_taskMgrForm.IsDisposed)
			{
				if (toggleIfOpen || (toggleIfForeground && _taskMgrForm.Visible && _taskMgrForm.WindowState != System.Windows.Forms.FormWindowState.Minimized && Win32Interop.NativeGetForegroundWindow() == _taskMgrForm.Handle))
				{
					_taskMgrForm.Close();
					_taskMgrForm = null;
					isOpen = false;
					return;
				}
				if (_taskMgrForm.WindowState == System.Windows.Forms.FormWindowState.Minimized)
				{
					_taskMgrForm.WindowState = System.Windows.Forms.FormWindowState.Normal;
				}
				_taskMgrForm.Show();
				_taskMgrForm.BringToFront();
				_taskMgrForm.Activate();
				TaskMgrWindowVisibility?.Invoke(true);
				isOpen = true;
				return;
			}
			var engine = GetOrCreateAiTaskMgrEngine();
			var form = new MaxTool.App.TaskMgr.TaskMgrWindowForm(
				engine,
				ownsEngine: false,
				hostAppearanceProvider: BuildTaskMgrHostAppearance,
				sharedEnvProvider: TaskEnvironmentAsync, ownershipChange: ChangeTaskManagerOwnershipAsync);
			form.FormClosed += delegate
			{
				TaskMgrWindowVisibility?.Invoke(false);
				if (ReferenceEquals(_taskMgrForm, form))
				{
					_taskMgrForm = null;
					_taskEnvironment = null;
				}
				try { BroadcastStateSnapshot(); } catch { }
			};
			form.Show();
			_taskMgrForm = form;
			form.Activate();
			TaskMgrWindowVisibility?.Invoke(true);
			isOpen = true;
		});
		try { BroadcastStateSnapshot(); } catch { }
		return new
		{
			ok = true,
			open = isOpen,
			message = isOpen ? "已打开 MaxTool 任务管理" : "已收起 MaxTool 任务管理"
		};
		}
		finally
		{
			Volatile.Write(ref _taskMgrOpening, 0);
		}
	}

	private Task ToggleDualImeByModeAsync(string mode)
	{
		using JsonDocument doc = JsonDocument.Parse($"{{\"mode\":\"{mode}\"}}");
		return ToggleDualImeAsync(doc.RootElement.Clone());
	}

	private void OnTouchImeHotkeyTriggered()
	{
		if (IsVerifyOrCaptureCliRun) return;
		_ = Task.Run(async delegate
		{
			try
			{
				await ToggleDualImeByModeAsync("touch").ConfigureAwait(false);
				BroadcastStateSnapshot();
			}
			catch
			{
			}
		});
	}

	private void OnGamepadImeHotkeyTriggered()
	{
		if (IsVerifyOrCaptureCliRun) return;
		_ = Task.Run(async delegate
		{
			try
			{
				await ToggleDualImeByModeAsync("gamepad").ConfigureAwait(false);
				BroadcastStateSnapshot();
			}
			catch
			{
			}
		});
	}

	private void OnTaskMgrHotkeyTriggered()
	{
		if (IsVerifyOrCaptureCliRun) return;
		_ = Task.Run(async delegate
		{
			try
			{
				await OpenOrFocusTaskManagerAsync(toggleIfForeground: true, toggleIfOpen: true).ConfigureAwait(false);
			}
			catch
			{
			}
		});
	}

	private void OnGlobalWheelHotkeyTriggered()
	{
		if (IsVerifyOrCaptureCliRun || IsModuleDisabled("gamepad")) return;
		if (!_configState.GlobalWheelEnabled)
		{
			this.FormattedNotice?.Invoke("全局轮盘未开启，请在「按键与手柄 → 快捷轮盘」打开开关", "🎡");
			return;
		}
		_uiThread.BeginInvoke((Func<bool>)(() => ToggleInteractiveGlobalWheel()));
	}

	private void OnGlobalWheelStateChanged(bool isHeld, double stickX, double stickY, bool cancelPressed)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			return;
		}
		if (IsModuleDisabled("gamepad"))
		{
			if (_globalWheelOverlay != null)
			{
				_uiThread.BeginInvoke((Action)delegate
				{
					_globalWheelOverlay?.CloseWithoutAction();
					_globalWheelOverlay = null;
				});
			}
			return;
		}
		bool r3Held = (_inputHubService.LatestGamepadSnapshot.Buttons & 0x80) != 0;
		_uiThread.BeginInvoke((Action)delegate
		{
			if (!isHeld)
			{
				if (_globalWheelOverlay != null)
				{
					GlobalWheelOverlay globalWheelOverlay = _globalWheelOverlay;
					_globalWheelOverlay = null;
					if (cancelPressed)
					{
						globalWheelOverlay.CloseWithoutAction();
					}
					else
					{
						globalWheelOverlay.CommitAndClose();
					}
				}
				return;
			}
			if (cancelPressed)
			{
				_globalWheelOverlay?.CloseWithoutAction();
				_globalWheelOverlay = null;
				return;
			}
			List<string> slotActions;
			int sliceCount;
			object obj;
			if (_globalWheelOverlay == null)
			{
				slotActions = _configState.GlobalWheelSlots ?? new List<string>();
				sliceCount = ((_configState.GlobalWheelSliceCount == 4) ? 4 : 8);
				GamepadComboBinding wheelGamepadCombo = _configState.WheelGamepadCombo;
				if (wheelGamepadCombo != null)
				{
					List<string> buttons = wheelGamepadCombo.Buttons;
					if (buttons != null && buttons.Count > 0)
					{
						obj = string.Join(" + ", _configState.WheelGamepadCombo.Buttons);
						goto IL_00c9;
					}
				}
				obj = "LB + RB";
				goto IL_00c9;
			}
			goto IL_014b;
			IL_014b:
			_globalWheelOverlay.UpdateFromStick(stickX, stickY, r3Held);
			return;
			IL_00c9:
			string text = (string)obj;
			_globalWheelOverlay = new GlobalWheelOverlay(slotActions, sliceCount, _configState.GlobalWheelPosXPermille, _configState.GlobalWheelPosYPermille, "松开 " + text + " 执行 · 按住 R3 移位置", interactiveMode: false, ExecuteGlobalWheelAction, SaveWheelPositionFromOverlay, delegate
			{
				_globalWheelOverlay = null;
			});
			_globalWheelOverlay.ShowAtSavedPosition();
			goto IL_014b;
		});
	}

	private bool ToggleInteractiveGlobalWheel()
	{
		if (_globalWheelOverlay != null)
		{
			_globalWheelOverlay.CloseWithoutAction();
			_globalWheelOverlay = null;
			return false;
		}
		List<string> slotActions = _configState.GlobalWheelSlots ?? new List<string>();
		int sliceCount = ((_configState.GlobalWheelSliceCount == 4) ? 4 : 8);
		_globalWheelOverlay = new GlobalWheelOverlay(slotActions, sliceCount, _configState.GlobalWheelPosXPermille, _configState.GlobalWheelPosYPermille, "1-8/方向键/点击执行 · 长按中心拖位置", interactiveMode: true, ExecuteGlobalWheelAction, SaveWheelPositionFromOverlay, delegate
		{
			_globalWheelOverlay = null;
		});
		_globalWheelOverlay.ShowAtSavedPosition();
		return true;
	}

	private object PreviewGlobalWheel(JsonElement payload)
	{
		return _uiThread.Invoke((Func<object>)delegate
		{
			bool open = ToggleInteractiveGlobalWheel();
			return new
			{
				ok = true,
				open = open
			};
		});
	}

	private void ExecuteGlobalWheelAction(string actionId)
	{
		string text = (actionId ?? string.Empty).Trim().ToLowerInvariant();
		if (text == null)
		{
			return;
		}
		switch (text.Length)
		{
		case 3:
			switch (text[0])
			{
			case 'q':
				if (text == "qam")
				{
					this.RequestToggleQam?.Invoke();
				}
				break;
			case 'o':
				if (text == "osd")
				{
					CycleOverlayHud(OsdCycleSource.GamepadCombo);
				}
				break;
			case 'r':
				if (text == "rsr")
				{
					try
					{
						ToggleAmdRsrByHotkey();
						break;
					}
					catch
					{
						break;
					}
				}
				break;
			case 'p':
				break;
			}
			break;
		case 7:
			switch (text[0])
			{
			case 'c':
				if (text == "console")
				{
					if (this.RequestToggleConsole != null) this.RequestToggleConsole.Invoke();
					else this.RequestShowConsole?.Invoke();
				}
				break;
			case 'm':
				if (text == "monitor")
				{
					ToggleMonitorOverlay();
				}
				break;
			}
			break;
		case 10:
			switch (text[0])
			{
			case 's':
				if (!(text == "screenshot"))
				{
					break;
				}
				Task.Run(delegate
				{
					try
					{
						string receipt = HandheldToolboxService.CaptureFullScreenSilent();
						this.FormattedNotice?.Invoke(NoticeCopy.Screenshot(receipt, EffectiveLanguage == "en-US"), "\ud83d\udcf7");
					}
					catch
					{
					}
				});
				break;
			case 'm':
				if (text == "mouse_mode")
				{
					ToggleGamepadMouseMode();
				}
				break;
			}
			break;
		case 6:
			switch (text[0])
			{
			case 't':
				if (text == "tdp_up")
				{
					try
					{
						AdjustTdpByHotkey(Math.Max(1, _configState.HotkeyTdpStepWatts));
						break;
					}
					catch
					{
						break;
					}
				}
				break;
			case 'i':
				if (text == "insert")
				{
					Task.Run(async delegate
					{
						await Task.Delay(80);
						await SendInsertKeyToGameAsync();
					});
				}
				break;
			}
			break;
		case 8:
			switch (text[1])
			{
			case 'd':
				if (text == "tdp_down")
				{
					try
					{
						int val = ((_configState.HotkeyTdpDownStepWatts > 0) ? _configState.HotkeyTdpDownStepWatts : _configState.HotkeyTdpStepWatts);
						AdjustTdpByHotkey(-Math.Max(1, val));
						break;
					}
					catch
					{
						break;
					}
				}
				break;
			case 'o':
				if (text == "touchpad")
				{
					lock (_saveGate)
					{
						_configState.GlobalTouchpadEnabled = !_configState.GlobalTouchpadEnabled;
						PersistSettingsNow();
					}
					SyncGlobalVirtualGamepadFromSettings();
					BroadcastStateSnapshot();
				}
				break;
			}
			break;
		case 12:
			if (!(text == "memory_clean"))
			{
				break;
			}
			Task.Run(async delegate
			{
				try
				{
					await _memoryCleanTask.RequestAsync();
				}
				catch
				{
				}
			});
			break;
		case 11:
			if (text == "big_picture")
			{
				_uiThread.Invoke(delegate
				{
					SetLivingRoomMode(active: true);
					this.RequestShowConsole?.Invoke();
				});
			}
			break;
		case 9:
			if (text == "steam_big")
			{
				_uiThread.Invoke(delegate
				{
					SteamRequest steamRequest = RequestVerifiedSteam(bigPicture: true);
					this.NoticeRequested?.Invoke(steamRequest.Message);
				});
			}
			break;
		case 4:
		case 5:
			break;
		}
	}

	private object GetLiveGamepadState()
	{
		GamepadInputSnapshot latestGamepadSnapshot = _inputHubService.LatestGamepadSnapshot;
		List<string> buttons = (latestGamepadSnapshot.Connected ? XInputInterop.ToButtonNames((XInputButtons)latestGamepadSnapshot.Buttons) : new List<string>());
		if (_inputHubService.IsVendorModeKeyActive && !buttons.Contains("MODE", StringComparer.OrdinalIgnoreCase))
		{
			buttons.Add("MODE");
		}
		VirtualControllerStatusDto status = _virtualControllerService.GetStatus();
		return new
		{
			ok = true,
			connectedCount = latestGamepadSnapshot.PhysicalCount,
			connected = latestGamepadSnapshot.Connected,
			slotMask = latestGamepadSnapshot.PhysicalSlotMask,
			connectionEpoch = latestGamepadSnapshot.ConnectionEpoch,
			sampleTick = latestGamepadSnapshot.SampleTick,
			sampleAgeMs = (latestGamepadSnapshot.Connected ? (Environment.TickCount64 - latestGamepadSnapshot.SampleTick) : (-1)),
			buttons = buttons,
			lt = Math.Round((double)(int)latestGamepadSnapshot.LeftTrigger / 255.0, 3),
			rt = Math.Round((double)(int)latestGamepadSnapshot.RightTrigger / 255.0, 3),
			lx = Math.Round((double)latestGamepadSnapshot.ThumbLX / 32768.0, 3),
			ly = Math.Round((double)latestGamepadSnapshot.ThumbLY / 32768.0, 3),
			rx = Math.Round((double)latestGamepadSnapshot.ThumbRX / 32768.0, 3),
			ry = Math.Round((double)latestGamepadSnapshot.ThumbRY / 32768.0, 3),
			vigemInstalled = status.ViGEmInstalled,
			virtualGamepadActive = (status.Enabled || _globalVirtualGamepad != null),
			virtualGamepadConnected = (status.Connected || (_globalVirtualGamepad?.IsConnected ?? false)),
			virtualGamepadSlot = (status.AssignedSlot ?? _globalVirtualGamepad?.AssignedSlot),
			virtualGamepadError = ((!string.IsNullOrWhiteSpace(status.ErrorText)) ? status.ErrorText : (_globalVirtualGamepad?.LastError ?? string.Empty)),
			virtualController = status
		};
	}

	private object HandleInputTest(string method, JsonElement payload, WebView2 sender)
	{
		WebView2 sender2 = sender;
		string method2 = method;
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("operation", out var value) || value.ValueKind != JsonValueKind.String || !Guid.TryParseExact(value.GetString(), "D", out var op) || op == Guid.Empty)
		{
			return new
			{
				ok = false
			};
		}
		return _uiThread.Invoke((Func<object>)delegate
		{
			if (!(Window.GetWindow(sender2) is MainWindow mainWindow) || mainWindow != System.Windows.Application.Current.MainWindow)
			{
				return new
				{
					ok = false
				};
			}
			if (method2 == "endInputTest")
			{
				_inputHubService.EndInputTest(op);
				return new
				{
					ok = true
				};
			}
			long num = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
			JsonElement value2;
			long value3;
			return (mainWindow.IsActive && mainWindow.IsVisible && payload.TryGetProperty("expiresAt", out value2) && value2.ValueKind == JsonValueKind.Number && value2.TryGetInt64(out value3) && value3 > num && value3 <= num + 2100) ? new
			{
				ok = _inputHubService.TryBeginInputTest(op)
			} : new
			{
				ok = false
			};
		});
	}

	private object HandleLocalTouchOverlay(string method, JsonElement payload, WebView2 sender)
	{
		string method2 = method;
		WebView2 sender2 = sender;
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("operation", out var value) || value.ValueKind != JsonValueKind.String || !Guid.TryParseExact(value.GetString(), "D", out var result))
		{
			return new
			{
				ok = false,
				reason = "invalid_operation"
			};
		}
		string operation = result.ToString("D");
		return _uiThread.Invoke((Func<object>)delegate
		{
			if (method2 == "closeLocalTouchOverlay")
			{
				if (_localTouchOperation == operation)
				{
					_localTouchOverlay?.Dispose();
					_localTouchOverlay = null;
					_localTouchOperation = null;
				}
				return new
				{
					ok = true
				};
			}
			LocalTouchOverlay? localTouchOverlay = _localTouchOverlay;
			if (localTouchOverlay != null && !localTouchOverlay.IsClosed)
			{
				return new
				{
					ok = false,
					reason = "already_open"
				};
			}
			if (!payload.TryGetProperty("expiresAt", out var value2) || value2.ValueKind != JsonValueKind.Number || !value2.TryGetInt64(out var value3) || !LocalTouchPadGeometry.IsInLease(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), value3) || !TryReadBoundedInt(payload, "width", 12, 24, out var result2) || !TryReadBoundedInt(payload, "opacity", 20, 85, out var result3))
			{
				return new
				{
					ok = false,
					reason = "invalid_or_stale"
				};
			}
			if (!(Window.GetWindow(sender2) is MainWindow mainWindow) || mainWindow != System.Windows.Application.Current.MainWindow)
			{
				return new
				{
					ok = false,
					reason = "unverified_owner"
				};
			}
			JsonElement value4;
			bool english = payload.TryGetProperty("english", out value4) && value4.ValueKind == JsonValueKind.True;
			_localTouchOverlay = LocalTouchOverlay.TryOpen(mainWindow, result2, result3, english);
			_localTouchOperation = ((_localTouchOverlay == null) ? null : operation);
			return new
			{
				ok = (_localTouchOverlay != null),
				reason = ((_localTouchOverlay == null) ? "owner_not_in_foreground_or_geometry_unavailable" : "native_overlay_opened")
			};
		});
	}

	private static bool TryReadBoundedInt(JsonElement obj, string key, int minimum, int maximum, out int result)
	{
		result = 0;
		if (obj.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out result) && result >= minimum)
		{
			return result <= maximum;
		}
		return false;
	}

	private static string? LosslessField(JsonElement payload, string key)
	{
		if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String)
		{
			return null;
		}
		return value.GetString();
	}

	private LosslessScalingFallback.Game? LookupLosslessGame(string id)
	{
		string id2 = id;
		IReadOnlyList<GameEntry> gameCacheView = _gameCacheView;
		GameEntry[] array = gameCacheView.Where((GameEntry g) => g.Platform != GamePlatform.RunningProcess && string.Equals(g.Id, id2, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
		if (array.Length != 1)
		{
			return null;
		}
		GameEntry game = array[0];
		bool restricted = game.AntiCheat.HasAntiCheat || game.AntiCheat.RiskLevel != AntiCheatRiskLevel.None;
		string? session = null;
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		if (activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning)
		{
			int? runningPid = activeRuntimeGame.RunningPid;
			if (runningPid.HasValue)
			{
				int valueOrDefault = runningPid.GetValueOrDefault();
				if (valueOrDefault > 0 && string.Equals(game.Id, activeRuntimeGame.Id, StringComparison.OrdinalIgnoreCase))
				{
					try
					{
						using Process process = Process.GetProcessById(valueOrDefault);
						if (!process.HasExited && process.MainWindowHandle != 0)
						{
							string? text = process.MainModule?.FileName;
							if (text != null)
							{
								string full = Path.GetFullPath(text);
								bool exact = ExactImage(game.MainExecutablePath, full);
								bool flag = InGameFolder(full, game);
								bool flag2 = gameCacheView.Any((GameEntry other) => other.Id != game.Id && (ExactImage(other.MainExecutablePath, full) || (!exact && InGameFolder(full, other))));
								if ((exact || flag) && !flag2)
								{
									session = valueOrDefault + ":" + process.StartTime.ToUniversalTime().Ticks;
								}
							}
						}
					}
					catch
					{
					}
				}
			}
		}
		return new LosslessScalingFallback.Game(game.Id, game.Title, session, restricted);
	}

	private static bool ExactImage(string? candidate, string full)
	{
		try
		{
			return !string.IsNullOrWhiteSpace(candidate) && Path.IsPathFullyQualified(candidate) && string.Equals(Path.GetFullPath(candidate), full, StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return false;
		}
	}

	private static bool InGameFolder(string full, GameEntry g)
	{
		string[] array = new string[2] { g.InstallDirectory, g.TargetRenderDirectory };
		foreach (string text in array)
		{
			try
			{
				if (string.IsNullOrWhiteSpace(text) || !Path.IsPathFullyQualified(text))
				{
					continue;
				}
				string text2 = Path.GetFullPath(text).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
				if (text2.Length > 3 && Path.GetExtension(full).Equals(".exe", StringComparison.OrdinalIgnoreCase))
				{
					ReadOnlySpan<char> readOnlySpan = text2;
					char reference = Path.DirectorySeparatorChar;
					if (full.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase))
					{
						return true;
					}
				}
			}
			catch
			{
			}
		}
		return false;
	}

	private bool IsLosslessEnabled(string id)
	{
		lock (_saveGate)
		{
			bool value;
			return _configState.LosslessScalingFallbackByGame.TryGetValue(id, out value) && value;
		}
	}

	private void SaveLosslessSetting(string id, bool enabled)
	{
		lock (_saveGate)
		{
			Dictionary<string, bool> losslessScalingFallbackByGame = _configState.LosslessScalingFallbackByGame;
			Dictionary<string, bool> dictionary = new Dictionary<string, bool>(losslessScalingFallbackByGame, StringComparer.OrdinalIgnoreCase);
			if (enabled)
			{
				if (dictionary.Count >= 512 && !dictionary.ContainsKey(id))
				{
					throw new InvalidOperationException();
				}
				dictionary[id] = true;
			}
			else
			{
				dictionary.Remove(id);
			}
			_configState.LosslessScalingFallbackByGame = dictionary;
			try
			{
				PersistSettingsNow();
			}
			catch
			{
				_configState.LosslessScalingFallbackByGame = losslessScalingFallbackByGame;
				throw;
			}
		}
	}

	private Task<LosslessScalingFallback.Status> SetLosslessFallbackAsync(JsonElement payload)
	{
		string? id = LosslessField(payload, "gameId");
		JsonElement value = default(JsonElement);
		bool flag = payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("enabled", out value);
		if (!flag)
		{
			flag = (int)(value.ValueKind - 5) > 1;
		}
		if (flag)
		{
			return Task.Run(() => _losslessFallback.Read(id)with
			{
				Ok = false,
				ReasonCode = "save-error"
			});
		}
		bool enabled = value.GetBoolean();
		return Task.Run(() => _losslessFallback.Save(id, enabled));
	}

	private void RequestGamePowerLink(GameActivitySnapshot activity, int watts, ref bool accepted)
	{
		accepted = TryApplyGamePower(activity, watts);
	}

	private void ReleaseGamePowerLink(GameActivitySnapshot activity, ref bool released)
	{
		released = TryRestoreGamePower(activity);
	}

	private void ApplyGameDisplayLink(int requestedHz, ref GameDisplayReceipt? result)
	{
		if (Screen.AllScreens.Length != 1)
		{
			return;
		}
		GameActivitySnapshot activity = _runningTracker.Activity;
		SystemControlState state = _systemController.GetState();
		long displayRefreshWriteGeneration = _systemController.DisplayRefreshWriteGeneration;
		bool flag = string.IsNullOrWhiteSpace(state.DisplayModeVersion);
		if (!flag)
		{
			int refreshRateHz = state.RefreshRateHz;
			flag = ((refreshRateHz < 30 || refreshRateHz > 360) ? true : false);
		}
		if (flag)
		{
			return;
		}
		bool flag2 = requestedHz == -1;
		int num = (flag2 ? state.DynamicCeilingHz : requestedHz);
		if (num < 30 || num > 360 || false || (flag2 && !state.DynamicRefreshSupported) || (state.IsDynamicRefreshRate == flag2 && Math.Abs(state.RefreshRateHz - num) <= 1))
		{
			return;
		}
		nint num2 = Win32Interop.NativeGetForegroundWindow();
		if (!activity.IsForeground || num2 == 0 || Win32Interop.NativeGetWindowThreadProcessId(num2, out var processIdResult) == 0 || processIdResult != activity.ProcessId || !_runningTracker.IsActivityCurrent(activity))
		{
			return;
		}
		try
		{
			SystemControlState systemControlState = _systemController.SetRefreshRate(num, flag2, state.DisplayModeVersion, displayRefreshWriteGeneration, state.RefreshRateHz, state.IsDynamicRefreshRate);
			long displayRefreshWriteGeneration2 = _systemController.DisplayRefreshWriteGeneration;
			if (displayRefreshWriteGeneration2 == displayRefreshWriteGeneration + 1 && systemControlState.DisplayModeVersion == state.DisplayModeVersion && systemControlState.IsDynamicRefreshRate == flag2 && Math.Abs(systemControlState.RefreshRateHz - num) <= 1)
			{
				result = new GameDisplayReceipt(state.DisplayModeVersion, displayRefreshWriteGeneration2, state.RefreshRateHz, state.IsDynamicRefreshRate, systemControlState.RefreshRateHz, systemControlState.IsDynamicRefreshRate);
			}
		}
		catch (Exception ex)
		{
			LogDiag("Game display profile skipped: " + ex.GetType().Name);
		}
	}

	private void RestoreGameDisplayLink(GameDisplayReceipt receipt, ref bool released)
	{
		SystemControlState state = _systemController.GetState();
		if (string.IsNullOrWhiteSpace(state.DisplayModeVersion))
		{
			return;
		}
		if (_systemController.DisplayRefreshWriteGeneration != receipt.AppliedGeneration || state.DisplayModeVersion != receipt.DisplayModeVersion || Screen.AllScreens.Length != 1 || state.RefreshRateHz != receipt.AppliedHz || state.IsDynamicRefreshRate != receipt.AppliedDynamic)
		{
			released = true;
			return;
		}
		try
		{
			SystemControlState systemControlState = _systemController.SetRefreshRate(receipt.BeforeHz, receipt.BeforeDynamic, receipt.DisplayModeVersion, receipt.AppliedGeneration, receipt.AppliedHz, receipt.AppliedDynamic);
			released = systemControlState.DisplayModeVersion == receipt.DisplayModeVersion && Math.Abs(systemControlState.RefreshRateHz - receipt.BeforeHz) <= 1 && systemControlState.IsDynamicRefreshRate == receipt.BeforeDynamic;
		}
		catch (Exception ex)
		{
			LogDiag("Game display recovery not confirmed: " + ex.GetType().Name);
		}
	}

	private void TryApplyProfileTransition(GameEntry? running)
	{
		GameActivitySnapshot activity = _runningTracker.Activity;
		if (activity.State == GameActivityState.Unknown)
		{
			return;
		}
		GameEntry? gameEntry = VerifiedGameForWrite(running);
		if (activity.State == GameActivityState.Verified && gameEntry == null)
		{
			return;
		}
		GamePerformanceProfile? value = null;
		if (gameEntry != null)
		{
			_configState.PerGameProfiles.TryGetValue(gameEntry.Id, out value);
		}
		GameProfileSignature? gameProfileSignature = ((value != null && value.Enabled) ? new GameProfileSignature(HardwareControlActive ? value.TdpWatts : 0, value.RefreshRateHz, value.CpuMaxFreqMhz, value.GyroModeOverride, value.GyroSensitivityScale) : null);
		GameProfileLease? gameProfileLease = _gameProfileLease;
		if ((object?)gameProfileLease != null && gameProfileLease.Activity.Generation == activity.Generation && gameProfileLease.Signature == gameProfileSignature)
		{
			return;
		}
		if ((object?)gameProfileLease != null)
		{
			bool released = !gameProfileLease.PowerRequested;
			if (!released)
			{
				ReleaseGamePowerLink(gameProfileLease.Activity, ref released);
			}
			bool released2 = (object?)gameProfileLease.Display == null;
			GameDisplayReceipt? display = gameProfileLease.Display;
			if ((object?)display != null)
			{
				RestoreGameDisplayLink(display, ref released2);
			}
			if (!released || !released2)
			{
				_gameProfileLease = gameProfileLease with
				{
					PowerRequested = !released,
					Display = (released2 ? null : gameProfileLease.Display),
					PowerNote = (released ? "旧功耗档已释放" : "等待核对旧功耗档，未套用新档"),
					DisplayNote = (released2 ? "旧刷新率档已释放" : "等待核对旧刷新率，未套用新档")
				};
				return;
			}
			_gameProfileLease = null;
		}
		if (gameEntry == null || (object?)gameProfileSignature == null)
		{
			SyncGyroEffectiveProfile(null);
		}
		else if (_runningTracker.IsActivityCurrent(activity))
		{
			bool accepted = false;
			int watts = gameProfileSignature.Watts;
			if (watts >= 3 && watts <= 120)
			{
				RequestGamePowerLink(activity, gameProfileSignature.Watts, ref accepted);
			}
			GameDisplayReceipt? result = null;
			if (gameProfileSignature.RefreshHz != 0 && _runningTracker.IsActivityCurrent(activity))
			{
				ApplyGameDisplayLink(gameProfileSignature.RefreshHz, ref result);
			}
			_gameProfileLease = new GameProfileLease(activity, gameProfileSignature, accepted, result, (gameProfileSignature.Watts == 0) ? "跟随全局功耗" : (accepted ? "功耗请求已受理，等待读回" : "功耗仅保存，未确认安全写入"), (gameProfileSignature.RefreshHz == 0) ? "跟随全局刷新率" : (((object?)result != null) ? "已读回本次刷新率" : "刷新率仅保存，未确认安全写入"));
			SyncGyroEffectiveProfile(gameEntry);
		}
	}

	private object? DescribeAppliedGameProfile()
	{
		GameProfileLease? gameProfileLease = _gameProfileLease;
		if ((object?)gameProfileLease != null)
		{
			return new
			{
				gameProfileLease.Activity.GameId,
				gameProfileLease.Activity.Generation,
				gameProfileLease.PowerNote,
				gameProfileLease.DisplayNote
			};
		}
		return null;
	}

	private object PreviewPowerScene(JsonElement payload)
	{
		string text = SaveStr(payload, "scene");
		if (!(text == "manual") && !(text == "ac-battery"))
		{
			return new
			{
				ok = false,
				message = "请选择供电场景。"
			};
		}
		lock (_powerSceneGate)
		{
			SystemControlState state = _systemController.GetState();
			bool flag = text == "ac-battery";
			PowerSceneTicket powerSceneTicket = (_powerSceneTicket = new PowerSceneTicket(Guid.NewGuid().ToString("N"), flag, state.IsAcOnline, _nvidiaTuner.AttachmentGeneration, _runningTracker.Activity.Generation, _configState.CurrentTdpWatts, _configState.AcTdpWatts, _configState.BatteryTdpWatts, _configState.PowerLinkageEnabled, Environment.TickCount64 + 45000));
			return new
			{
				ok = true,
				ticket = powerSceneTicket.Id,
				automatic = flag,
				OnAc = powerSceneTicket.OnAc,
				targetWatts = ((!flag) ? powerSceneTicket.Manual : (powerSceneTicket.OnAc ? powerSceneTicket.Ac : powerSceneTicket.Battery)),
				Ac = powerSceneTicket.Ac,
				Battery = powerSceneTicket.Battery
			};
		}
	}

	private object ApplyPowerScene(JsonElement payload)
	{
		string text = SaveStr(payload, "ticket");
		lock (_powerSceneGate)
		{
			PowerSceneTicket? powerSceneTicket = _powerSceneTicket;
			if ((object?)powerSceneTicket == null || powerSceneTicket.Id != text || powerSceneTicket.Deadline <= Environment.TickCount64)
			{
				return new
				{
					ok = false,
					message = "预览已失效。请重新选择供电场景。"
				};
			}
			_powerSceneTicket = null;
			if (_systemController.GetState().IsAcOnline != powerSceneTicket.OnAc || _nvidiaTuner.AttachmentGeneration != powerSceneTicket.Device || _runningTracker.Activity.Generation != powerSceneTicket.Game || _configState.CurrentTdpWatts != powerSceneTicket.Manual || _configState.AcTdpWatts != powerSceneTicket.Ac || _configState.BatteryTdpWatts != powerSceneTicket.Battery || _configState.PowerLinkageEnabled != powerSceneTicket.OriginalAutomatic)
			{
				return new
				{
					ok = false,
					message = "设备、供电、游戏或手动功耗已变化，已取消待应用场景。"
				};
			}
			return SetPowerLinkage(JsonSerializer.SerializeToElement(new
			{
				enabled = powerSceneTicket.Automatic,
				acWatts = powerSceneTicket.Ac,
				batteryWatts = powerSceneTicket.Battery,
				expectedOnAc = powerSceneTicket.OnAc,
				expectedDeviceGeneration = powerSceneTicket.Device,
				expectedGameGeneration = powerSceneTicket.Game
			}));
		}
	}

	private object StartPowerTest(JsonElement payload)
	{
		int valueOrDefault = ReadIntProp(payload, "low").GetValueOrDefault();
		int valueOrDefault2 = ReadIntProp(payload, "high").GetValueOrDefault();
		lock (_manualPowerSubmit)
		{
			PowerWriteScope powerWriteScope = PowerScope();
			GameActivitySnapshot activity = _runningTracker.Activity;
			PowerTestRun? powerTest = _powerTest;
			if (powerTest != null && powerTest.Active)
			{
				return new
				{
					ok = false,
					message = "已有能效采样在运行"
				};
			}
			if (valueOrDefault < 3 || valueOrDefault2 > 120 || valueOrDefault2 <= valueOrDefault)
			{
				return new
				{
					ok = false,
					message = "请填两个不同的现有瓦数档，较低值写在前面"
				};
			}
			if (!powerWriteScope.OnAc.HasValue || (object?)_latestManualPower != null || Volatile.Read(ref _powerSuspended) != 0 || activity.State != GameActivityState.Verified || !_runningTracker.IsActivityCurrent(activity))
			{
				return new
				{
					ok = false,
					message = "请先运行已登记游戏，并等手动调档及供电状态稳定"
				};
			}
			SystemControlState? systemSnapshotLatest = _systemSnapshotLatest;
			if (systemSnapshotLatest?.GpuSourceActive == "egpu")
			{
				return new
				{
					ok = false,
					message = "当前功耗读数不含外接独显部分，暂不能据此推荐功耗"
				};
			}
			HardwareDaemonStatus? hardwareDaemonStatus = systemSnapshotLatest?.HardwareService;
			int? num = PowerTestSamples.ResolveRecordedLimit(valueOrDefault, valueOrDefault2, hardwareDaemonStatus?.HwStapmLimitWatts, FreshTdpReadback(hardwareDaemonStatus));
			if (num.HasValue)
			{
				int valueOrDefault3 = num.GetValueOrDefault();
				long num2 = Interlocked.Read(ref _devicePowerWorkToken);
				JsonElement value;
				bool flag = payload.TryGetProperty("automatic", out value) && value.ValueKind == JsonValueKind.True;
				int valueOrDefault4 = ReadIntProp(payload, "goal").GetValueOrDefault(60);
				if (valueOrDefault4 < 10 || valueOrDefault4 > 360)
				{
					return new
					{
						ok = false,
						message = "目标帧率应为 10–360"
					};
				}
				if (flag && (valueOrDefault3 != valueOrDefault2 || !CanSweep(powerWriteScope, hardwareDaemonStatus, valueOrDefault, valueOrDefault2)))
				{
					return new
					{
						ok = false,
						message = "自动对比需要插电、已锁定并读回高档、温度低于85℃。关闭智能控瓦与节能接管，低档至少10W，最多降低15W。"
					};
				}
				PowerTestRun run = new PowerTestRun(powerWriteScope, _manualPowerOwner, num2, activity, valueOrDefault, valueOrDefault2, valueOrDefault3)
				{
					Auto = flag,
					Goal = valueOrDefault4
				};
				if (!flag)
				{
					PowerTestRun? powerTest2 = _powerTest;
					if (powerTest2 != null && !powerTest2.Auto && powerTest2.Scope == powerWriteScope && powerTest2.SleepEpoch == num2 && powerTest2.Low == valueOrDefault && powerTest2.High == valueOrDefault2)
					{
						long num3 = Environment.TickCount64 - powerTest2.OpenedTick;
						if (num3 >= 0 && num3 <= 360000)
						{
							run.OpenedTick = powerTest2.OpenedTick;
							run.First = powerTest2.First;
							run.Second = powerTest2.Second;
							run.Source = powerTest2.Source;
							run.Stream = powerTest2.Stream;
							run.SourcePid = powerTest2.SourcePid;
						}
					}
				}
				if (valueOrDefault3 == valueOrDefault)
				{
					run.First = null;
				}
				else
				{
					run.Second = null;
				}
				_powerTest = run;
				Task.Run(() => RunPowerTestAsync(run));
				return new
				{
					ok = true,
					testId = run.TestId,
					message = $"正在准备记录已确认的 {valueOrDefault3} W 档。请保持场景不变并切回游戏。"
				};
			}
			return new
			{
				ok = false,
				message = "先用现有功耗控件手动调整到这两档之一，等硬件确认上限后再记录。手动记录不会调瓦，自动对比请先设到高档。"
			};
		}
	}

	private object ReadPowerTest(bool stop, JsonElement payload = default(JsonElement))
	{
		lock (_manualPowerSubmit)
		{
			PowerTestRun? powerTest = _powerTest;
			if (powerTest == null)
			{
				return new
				{
					active = false,
					status = "未开始"
				};
			}
			if (stop && powerTest.Active && payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("testId", out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == powerTest.TestId)
			{
				powerTest.Stop.Cancel();
			}
			bool flag = powerTest.Scope != PowerScope() || powerTest.SleepEpoch != Interlocked.Read(ref _devicePowerWorkToken);
			if (!flag)
			{
				long num = Environment.TickCount64 - powerTest.OpenedTick;
				flag = ((num < 0 || num > 360000) ? true : false);
			}
			if (flag)
			{
				return new
				{
					active = false,
					status = "游戏、设备或供电场景已变化，或记录已过期；请重新采样。"
				};
			}
			return new
			{
				active = powerTest.Active,
				testId = powerTest.TestId,
				Low = powerTest.Low,
				High = powerTest.High,
				Status = powerTest.Status,
				sampleCount = powerTest.Count,
				First = powerTest.First,
				Second = powerTest.Second,
				recommendedWatts = powerTest.Recommended,
				restore = powerTest.Restore,
				automatic = powerTest.Auto,
				goal = powerTest.Goal
			};
		}
	}

	private bool PowerTestCurrentLocked(PowerTestRun run)
	{
		if (run == _powerTest && !run.Stop.IsCancellationRequested && _manualPowerOwner == run.ManualOwner && Interlocked.Read(ref _devicePowerWorkToken) == run.SleepEpoch && PowerScope() == run.Scope && Volatile.Read(ref _powerSuspended) == 0 && _runningTracker.Activity.IsForeground && _runningTracker.IsActivityCurrent(run.Game))
		{
			return _systemSnapshotLatest?.GpuSourceActive != "egpu";
		}
		return false;
	}

	private async Task RunPowerTestAsync(PowerTestRun run)
	{
		TdpPowerTarget? before = null;
		try
		{
			_ = 2;
			try
			{
				CancellationToken token = run.Stop.Token;
				Stopwatch refocus = Stopwatch.StartNew();
				lock (_manualPowerSubmit)
				{
					run.Status = "请在 15 秒内切回游戏，保持同一场景";
				}
				while (!_runningTracker.Activity.IsForeground && refocus.Elapsed < TimeSpan.FromSeconds(15.0))
				{
					lock (_manualPowerSubmit)
					{
						if (run != _powerTest || run.Scope != PowerScope() || _manualPowerOwner != run.ManualOwner || run.SleepEpoch != Interlocked.Read(ref _devicePowerWorkToken))
						{
							throw new OperationCanceledException();
						}
					}
					await Task.Delay(300, token).ConfigureAwait(continueOnCapturedContext: false);
				}
				for (int step = 0; step < ((!run.Auto) ? 1 : 2); step++)
				{
					if (step == 1)
					{
						if ((object?)run.Second == null)
						{
							return;
						}
						await LowerForSweep(run, delegate(TdpPowerTarget target)
						{
							before = target;
						}).ConfigureAwait(continueOnCapturedContext: false);
						lock (_manualPowerSubmit)
						{
							run.LimitWatts = run.Low;
							run.Count = 0;
						}
					}
					await CollectPowerWindow(run, token).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
			catch (OperationCanceledException)
			{
				lock (_manualPowerSubmit)
				{
					run.Recommended = null;
					run.Status = "已停止，未完成的对比不作推荐";
				}
			}
			catch (Exception ex2)
			{
				LogDiag("power-test: " + ex2.Message);
				lock (_manualPowerSubmit)
				{
					run.Recommended = null;
					run.Status = "采样未完成，无法确认当前功耗或帧率";
				}
			}
		}
		finally
		{
			try
			{
				if (before.HasValue)
				{
					TdpPowerTarget valueOrDefault = before.GetValueOrDefault();
					await RestoreSweep(run, valueOrDefault).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
			catch (Exception ex3)
			{
				LogDiag("power-restore: " + ex3.Message);
				lock (_manualPowerSubmit)
				{
					run.Restore = "恢复未确认，请检查当前功耗";
				}
			}
			finally
			{
				lock (_manualPowerSubmit)
				{
					run.Active = false;
				}
			}
		}
	}

	private async Task CollectPowerWindow(PowerTestRun run, CancellationToken token)
	{
		await Task.Delay(TimeSpan.FromSeconds(3.0), token).ConfigureAwait(continueOnCapturedContext: false);
		PowerTestSamples samples = new PowerTestSamples(run.LimitWatts);
		Stopwatch window = Stopwatch.StartNew();
		long observationStart = Environment.TickCount64;
		long lastStamp = 0L;
		string source = run.Source;
		string stream = run.Stream;
		int sourcePid = run.SourcePid;
		DateTime? firstLimitProof = null;
		DateTime? lastLimitProof = null;
		while (window.Elapsed < TimeSpan.FromSeconds(12.0))
		{
			token.ThrowIfCancellationRequested();
			lock (_manualPowerSubmit)
			{
				if (!PowerTestCurrentLocked(run))
				{
					throw new OperationCanceledException();
				}
				run.Status = $"只读记录 {run.LimitWatts} W 档，请保持同一场景";
				SystemControlState? systemSnapshotLatest = _systemSnapshotLatest;
				HardwareDaemonStatus? hardwareDaemonStatus = systemSnapshotLatest?.HardwareService;
				if (hardwareDaemonStatus == null || PowerTestSamples.ResolveRecordedLimit(run.Low, run.High, hardwareDaemonStatus.HwStapmLimitWatts, FreshTdpReadback(hardwareDaemonStatus)) != run.LimitWatts)
				{
					throw new OperationCanceledException();
				}
				DateTime? dateTime = firstLimitProof;
				if (!dateTime.HasValue)
				{
					firstLimitProof = hardwareDaemonStatus.TdpReadbackUtc;
				}
				lastLimitProof = hardwareDaemonStatus.TdpReadbackUtc;
				if (hardwareDaemonStatus == null || hardwareDaemonStatus.CpuTempC < 95)
				{
					if (!run.Auto)
					{
						goto IL_026c;
					}
					if (hardwareDaemonStatus != null)
					{
						int cpuTempC = hardwareDaemonStatus.CpuTempC;
						if (cpuTempC > 0 && cpuTempC < 85)
						{
							goto IL_026c;
						}
					}
				}
				throw new OperationCanceledException();
				IL_026c:
				if (systemSnapshotLatest != null && hardwareDaemonStatus != null && hardwareDaemonStatus.GameFpsSampleValid && !hardwareDaemonStatus.DesktopMode)
				{
					HardwareDaemonStatus hardwareDaemonStatus2 = hardwareDaemonStatus;
					if (hardwareDaemonStatus2.FpsTargetPid == run.Game.ProcessId && hardwareDaemonStatus2.FpsPid == run.Game.ProcessId && hardwareDaemonStatus2.GameFpsObservedAtMs >= observationStart && IsOrdinaryGameFpsWindowVerified(run.Game, hardwareDaemonStatus2) && GamePresentAccumulator.CoversObservationStart(observationStart, hardwareDaemonStatus2.GameFpsObservedAtMs, FpsWindowWidth(hardwareDaemonStatus2)) && !string.IsNullOrWhiteSpace(hardwareDaemonStatus2.GameFpsStream) && hardwareDaemonStatus2.GameFpsSampleStamp != lastStamp && hardwareDaemonStatus2.HasFreshGameFps(Environment.TickCount64) && !string.IsNullOrWhiteSpace(hardwareDaemonStatus2.GameFpsSource))
					{
						if (source.Length > 0 && (source != hardwareDaemonStatus2.GameFpsSource || stream != hardwareDaemonStatus2.GameFpsStream || sourcePid != hardwareDaemonStatus2.FpsPid))
						{
							throw new OperationCanceledException();
						}
						if (samples.Add(hardwareDaemonStatus2.GameFpsSampleStamp, valid: true, hardwareDaemonStatus2.GameFpsSampleAgeMs, hardwareDaemonStatus2.CurrentFps, systemSnapshotLatest.ApuPowerWatts, hardwareDaemonStatus2.FpsLow1, hardwareDaemonStatus2.CpuTempC))
						{
							source = hardwareDaemonStatus2.GameFpsSource;
							stream = hardwareDaemonStatus2.GameFpsStream;
							sourcePid = hardwareDaemonStatus2.FpsPid;
							lastStamp = hardwareDaemonStatus2.GameFpsSampleStamp;
							run.Count = samples.Count;
						}
					}
				}
			}
			await Task.Delay(500, token).ConfigureAwait(continueOnCapturedContext: false);
		}
		lock (_manualPowerSubmit)
		{
			if (!PowerTestCurrentLocked(run))
			{
				throw new OperationCanceledException();
			}
			PowerTestSummary? powerTestSummary = ((lastLimitProof > firstLimitProof) ? samples.Summarize() : null);
			if ((object?)powerTestSummary != null)
			{
				if (run.LimitWatts == run.Low)
				{
					run.First = powerTestSummary;
				}
				else
				{
					run.Second = powerTestSummary;
				}
				run.Source = source;
				run.Stream = stream;
				run.SourcePid = sourcePid;
			}
			run.Recommended = (run.Auto ? PowerTestSamples.ForGoal(run.First, run.Second, run.Goal) : PowerTestSamples.Recommend(run.First, run.Second));
			object obj;
			if (!run.Auto || run.LimitWatts != run.High || !(powerTestSummary != null))
			{
				if (!run.Auto || !(run.First != null) || !(run.Second != null) || run.Recommended.HasValue)
				{
					if ((object?)powerTestSummary != null)
					{
						int? recommended = run.Recommended;
						if (!recommended.HasValue)
						{
							obj = (((object?)run.First != null && (object?)run.Second != null) ? "两档已记录；低帧证据不足、两项表现不一致或差异太小，不推荐" : "本档已记录。请用原功耗控件手动切换另一档并等待读回，再记录同一场景。");
						}
						else
						{
							int valueOrDefault = recommended.GetValueOrDefault();
							obj = $"本轮同场景较划算：{valueOrDefault} W（只比较帧率、低帧和 APU 实耗）";
						}
					}
					else
					{
						obj = "有效样本或独立上限读回不足，不给本档推荐";
					}
				}
				else
				{
					obj = "没有同时满足目标、低帧和功耗条件的可靠推荐";
				}
			}
			else
			{
				obj = "高档记录完成，准备降低功耗";
			}
			run.Status = (string)obj;
		}
	}

	private PowerWriteScope PowerScope(SystemControlState? decisionSample = null)
	{
		GameActivitySnapshot activity = _runningTracker.Activity;
		SystemControlState? sample = decisionSample ?? _systemSnapshotLatest;
		bool? onAc = ConfirmedSampleAc(sample);
		HardwareDaemonStatus? hardware = sample?.HardwareService;
		// The v10 service independently observes AC and issues an opaque context
		// bound to its own instance/AC/APU generation. Never manufacture a token or
		// relabel a target at the later IPC send site.
		string? context = onAc.HasValue && hardware?.ServiceRunning == true &&
			hardware.TdpWriteOnAc == onAc && !string.IsNullOrWhiteSpace(hardware.TdpWriteContext)
			? hardware.TdpWriteContext : null;
		int mode = (HardwareControlActive ? 1 : 0) | (_configState.SmartFpsTdpEnabled ? 2 : 0) | (_configState.PowerLinkageEnabled ? 4 : 0);
		string steady = _configState.SteadyEcoMode;
		return new PowerWriteScope(Mode: mode | ((steady == "always" || steady == "auto") ? 8 : 0), OnAc: onAc,
			GameId: activity.GameId, GamePid: activity.ProcessId, GameGeneration: activity.Generation,
			DeviceGeneration: ApuPreviewGeneration(context), TdpWriteContext: context);
	}

	private static long ApuPreviewGeneration(string? context)
	{
		if (!Guid.TryParseExact(context, "N", out Guid id)) return 0L;
		// JS-safe legacy numeric field; full opaque token above remains authoritative.
		return (BitConverter.ToInt64(id.ToByteArray(), 0) & 0x0fffffffffffffL) + 1L;
	}

	private static bool HasTdpContext(PowerWriteScope scope) =>
		scope.OnAc.HasValue && !string.IsNullOrWhiteSpace(scope.TdpWriteContext);

	private static bool MatchesTdpContext(HardwareDaemonStatus? hw, PowerWriteScope scope) =>
		HasTdpContext(scope) && hw != null && hw.TdpWriteOnAc == scope.OnAc &&
		string.Equals(hw.TdpWriteContext, scope.TdpWriteContext, StringComparison.Ordinal);


	private void InvalidatePowerWrites(bool suspended)
	{
		Volatile.Write(ref _powerSuspended, suspended ? 1 : 0);
		lock (_acObservationGate)
		{
			_acObservationStable = false;
			_pendingAcOnline = null;
			_pendingAcConfirmCount = 0;
		}
		lock (_coreParkingApplyGate)
		{
			_lastAutomaticCoreParking = null; // resume revalidates even the same plan; lower layer skips equal values.
			_coreParkingNextCheck = 0;
		}
		lock (_manualPowerSubmit)
		{
			_powerTest?.Stop.Cancel();
			_powerWriteEpoch.Invalidate(suspended);
			_backgroundPowerEpoch.Invalidate(suspended);
			_latestManualPower = null;
			_lastPowerReport = null;
		}
	}

	private void RefreshPowerWriteScope()
	{
		lock (_manualPowerSubmit)
		{
			ReadScopeLocked();
		}
	}

	private PowerWriteScope ReadScopeLocked()
	{
		PowerWriteScope powerWriteScope = PowerScope();
		_backgroundPowerEpoch.Observe(powerWriteScope);
		if (_powerWriteEpoch.Observe(powerWriteScope))
		{
			_latestManualPower = null;
			_lastPowerReport = null;
			_smartFpsAppliedWatts = 0;
			_tdpSyncNotBefore = DateTime.MinValue;
			_powerDriftEvidence = "";
			_tdpReconciler.InvalidateContext();
			_tdpReconciler.RequestInitialSync();
		}
		return powerWriteScope;
	}

	private bool PowerPreviewMatches(JsonElement payload, PowerWriteScope scope)
	{
		if (payload.TryGetProperty("expectedPowerEpoch", out var epoch) &&
			(!epoch.TryGetInt64(out long generation) || generation != _powerWriteEpoch.Generation)) return false;
		bool? flag = ReadSwitchProp(payload, "expectedOnAc");
		if ((!flag.HasValue || flag.GetValueOrDefault() == scope.OnAc) && (!payload.TryGetProperty("expectedDeviceGeneration", out var value) || !value.TryGetInt64(out var value2) || value2 == scope.DeviceGeneration))
		{
			if (payload.TryGetProperty("expectedGameGeneration", out var value3) && value3.TryGetInt64(out var value4))
			{
				return value4 == scope.GameGeneration;
			}
			return true;
		}
		return false;
	}

	private object DescribePowerContext()
	{
		lock (_manualPowerSubmit)
		{
			PowerWriteScope powerWriteScope = ReadScopeLocked();
			return new
			{
				epoch = _powerWriteEpoch.Generation,
				onAc = powerWriteScope.OnAc,
				deviceGeneration = powerWriteScope.DeviceGeneration,
				gameGeneration = powerWriteScope.GameGeneration
			};
		}
	}

	private TdpPowerTarget BuildManualPowerTarget(int watts, bool flat, bool unlocked, int slow, int fast)
	{
		TdpPowerTarget tdpPowerTarget = TdpLockPolicy.ComputeStageLimits(watts, flat, unlocked, slow, fast);
		return tdpPowerTarget with
		{
			FastWatts = Math.Max(tdpPowerTarget.SlowWatts, tdpPowerTarget.FastWatts)
		};
	}

	private ManualPowerPlan QueueManualPowerLocked(int watts, bool quiet, JsonElement? payload)
	{
		ManualPowerPlan? latestManualPower = _latestManualPower;
		bool flag = latestManualPower?.Flat ?? _configState.FlatPowerLock;
		bool flag2 = latestManualPower?.Unlocked ?? _configState.UnlockThreeStagePower;
		int num = latestManualPower?.Ticket.Target.SlowWatts ?? _configState.SlowPptWatts;
		int num2 = latestManualPower?.Ticket.Target.FastWatts ?? _configState.FastPptWatts;
		if (payload.HasValue)
		{
			JsonElement valueOrDefault = payload.GetValueOrDefault();
			flag = ReadSwitchProp(valueOrDefault, "flatPowerLock").GetValueOrDefault(flag);
			flag2 = ReadSwitchProp(valueOrDefault, "unlockThreeStage").GetValueOrDefault(flag2);
			num = ReadIntProp(valueOrDefault, "slowWatts").GetValueOrDefault(num);
			num2 = ReadIntProp(valueOrDefault, "fastWatts").GetValueOrDefault(num2);
		}
		_powerTest?.Stop.Cancel();
		_manualPowerOwner++;
		_manualTakeoverGameGeneration = PowerScope().GameGeneration;
		_backgroundPowerEpoch.Invalidate();
		_tdpSyncNotBefore = DateTime.UtcNow.AddSeconds(3.0);
		return _latestManualPower = new ManualPowerPlan(_powerWriteEpoch.Issue(BuildManualPowerTarget(watts, flag, flag2, num, num2)), flag, flag2, quiet);
	}

	private Task<object> SetTdpAsync(JsonElement payload)
	{
		int watts = Math.Clamp(payload.GetProperty("watts").GetInt32(), 3, 120);
		bool valueOrDefault = ReadSwitchProp(payload, "silent").GetValueOrDefault();
		ManualPowerPlan plan;
		lock (_manualPowerSubmit)
		{
			PowerWriteScope scope = ReadScopeLocked();
			if (!HardwareControlActive || !scope.OnAc.HasValue || Volatile.Read(ref _powerSuspended) != 0)
			{
				string reasonMsg = !HardwareControlActive
					? (_configState.PowerControlEnabled
						? "当前处于非掌机默认只读保护模式，请点功耗卡上方「一键开启硬件接管」或左上角「环境适配 → 完整硬件接管」后再调节功耗"
						: "功耗控制总开关已关闭，未保存或写入")
					: "功耗控制未就绪，未保存或写入";
				return Task.FromResult((object)new
				{
					ok = false,
					saved = false,
					hardwareApplied = false,
					message = reasonMsg
				});
			}
			if (!PowerWriteEpoch.MatchesManualPreview(payload, scope, _powerWriteEpoch.Generation))
			{
				return Task.FromResult((object)new
				{
					ok = false,
					saved = false,
					obsolete = true,
					hardwareApplied = false,
					message = "游戏、设备或供电已变化，旧功耗请求未下发"
				});
			}
			plan = QueueManualPowerLocked(watts, valueOrDefault, payload);
		}
		return RunManualPowerAsync(plan);
	}

	public int AdjustTdpByHotkey(int delta)
	{
		int num2;
		ManualPowerPlan plan;
		lock (_manualPowerSubmit)
		{
			PowerWriteScope powerWriteScope = ReadScopeLocked();
			int num = _latestManualPower?.Ticket.Target.StapmWatts ?? _configState.CurrentTdpWatts;
			if (!HardwareControlActive || !powerWriteScope.OnAc.HasValue || Volatile.Read(ref _powerSuspended) != 0)
			{
				return num;
			}
			num2 = PowerWriteEpoch.AdjustWatts(num, delta, 3, 120);
			if (num2 == num)
			{
				return num;
			}
			plan = QueueManualPowerLocked(num2, quiet: false, null);
		}
		MaxTool.App.BackgroundWork.Observe(RunManualPowerAsync(plan));
		return num2;
	}

	private async Task<object> RunManualPowerAsync(ManualPowerPlan plan)
	{
		ManualPowerPlan plan2 = plan;
		await _tdpFastGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		bool durable = false;
		try
		{
			PowerWriteTicket ticket = plan2.Ticket;
			TdpPowerTarget target = ticket.Target;
			string text = await Task.Run(delegate
			{
				lock (_manualPowerSubmit)
				{
					ReadScopeLocked();
					if (!_powerWriteEpoch.IsCurrent(ticket) || !HardwareControlActive)
					{
						return "obsolete";
					}
				}
				lock (_saveGate)
				{
					if (!_powerWriteEpoch.IsCurrent(ticket) || !HardwareControlActive || PowerScope() != ticket.Scope)
					{
						return "obsolete";
					}
					(int, int, int, bool, bool) tuple3 = (_configState.CurrentTdpWatts, _configState.SlowPptWatts, _configState.FastPptWatts, _configState.FlatPowerLock, _configState.UnlockThreeStagePower);
					AppSettings configState = _configState;
					AppSettings configState2 = _configState;
					AppSettings configState3 = _configState;
					AppSettings configState4 = _configState;
					AppSettings configState5 = _configState;
					int stapmWatts = target.StapmWatts;
					int slowWatts = target.SlowWatts;
					int fastWatts = target.FastWatts;
					bool flat = plan2.Flat;
					bool unlocked = plan2.Unlocked;
					configState.CurrentTdpWatts = stapmWatts;
					configState2.SlowPptWatts = slowWatts;
					configState3.FastPptWatts = fastWatts;
					configState4.FlatPowerLock = flat;
					configState5.UnlockThreeStagePower = unlocked;
					try
					{
						_settingsStore.Save(_configState);
					}
					catch (Exception ex2)
					{
						(_configState.CurrentTdpWatts, _configState.SlowPptWatts, _configState.FastPptWatts, _configState.FlatPowerLock, _configState.UnlockThreeStagePower) = tuple3;
						LogDiag("power-settings save failed: " + ex2.Message);
						return "failed";
					}
					CancelPendingSettingsSaveLocked();
					return "saved";
				}
			}).ConfigureAwait(continueOnCapturedContext: false);
			if (text == "obsolete")
			{
				return ObsoletePowerReply(ticket, started: false);
			}
			if (text != "saved")
			{
				lock (_manualPowerSubmit)
				{
					if (_powerWriteEpoch.IsCurrent(ticket))
					{
						if ((object?)_latestManualPower == plan2)
						{
							_latestManualPower = null;
						}
						_lastPowerReport = new PowerWriteReport(ticket.Sequence, target, Saved: false, Accepted: false, null, VerifyPowerReadback(target, null), "功耗目标保存失败，未向硬件写入。");
						BroadcastEvent("powerSettingsSaveFailed", new
						{
							sequence = ticket.Sequence,
							saved = false,
							message = "功耗目标保存失败，未向硬件写入。"
						});
					}
				}
				return new
				{
					ok = false,
					saved = false,
					hardwareApplied = false,
					message = "功耗目标保存失败，未向硬件写入。"
				};
			}
			durable = true;
			(bool, bool, string, HardwareDaemonStatus?) tuple = await Task.Run<(bool, bool, string, HardwareDaemonStatus?)>(delegate
			{
				HardwareDaemonStatus hardwareDaemonStatus = _systemSnapshotLatest?.HardwareService ?? _systemController.HardwareClient.GetStatus();
				if (!hardwareDaemonStatus.ServiceRunning || !hardwareDaemonStatus.SmuReady || !MatchesTdpContext(hardwareDaemonStatus, ticket.Scope))
				{
					string wait = hardwareDaemonStatus.ServiceRunning && hardwareDaemonStatus.DaemonVersion < ApuTdpWriteContext.ProtocolVersion
						? "已记录目标，硬件服务协议过旧，请重新启用或升级硬件服务"
						: "已记录目标，等待可信供电与硬件服务";
					return ((bool, bool, string, HardwareDaemonStatus?))(false, false, wait, null);
				}
				CapabilityEntry? capabilityEntry = EvaluateCapabilities(hardwareDaemonStatus).Caps.FirstOrDefault((CapabilityEntry c) => c.Id == "tdp");
				if ((object?)capabilityEntry != null && capabilityEntry.Status == CapStatus.Unsupported)
				{
					return ((bool, bool, string, HardwareDaemonStatus?))(false, false, "已记录目标，本机不支持该功耗写入", null);
				}
				lock (_manualPowerSubmit)
				{
					ReadScopeLocked();
					if (!_powerWriteEpoch.IsCurrent(ticket) || !HardwareControlActive)
					{
						return ((bool, bool, string, HardwareDaemonStatus?))(false, false, "功耗请求已失效", null);
					}
				}
				var (item3, item4, item5) = _systemController.HardwareClient.SetTdp(target.StapmWatts, target.SlowWatts, target.FastWatts,
					expectedOnAc: ticket.Scope.OnAc, expectedPowerContext: ticket.Scope.TdpWriteContext);
				return (true, item3 && MatchesTdpContext(item5, ticket.Scope), item4, item5);
			}).ConfigureAwait(continueOnCapturedContext: false);
			PowerWriteReport powerWriteReport;
			lock (_manualPowerSubmit)
			{
				ReadScopeLocked();
				if (!_powerWriteEpoch.IsCurrent(ticket))
				{
					LogDiag($"power-ticket: obsolete seq={ticket.Sequence}, started={tuple.Item1}, accepted={tuple.Item2}");
					return ObsoletePowerReply(ticket, tuple.Item1, saved: true);
				}
				HardwareDaemonStatus? item = tuple.Item4;
				TdpPowerTarget tdpPowerTarget;
				if (item != null)
				{
					int daemonVersion = item.DaemonVersion;
					if (daemonVersion > 0 && daemonVersion < 2)
					{
						tdpPowerTarget = target with
						{
							StapmWatts = Math.Clamp(target.StapmWatts, 12, 85)
						};
						goto IL_0420;
					}
				}
				tdpPowerTarget = target;
				goto IL_0420;
				IL_0420:
				TdpPowerTarget target2 = tdpPowerTarget;
				TdpVerification tdpVerification = VerifyPowerReadback(target2, item);
				bool item2 = tuple.Item2;
				string message = ((tdpVerification.Verified && item2) ? $"功耗上限已核验 {target2.StapmWatts} W" : ((tuple.Item1 && item2) ? "功耗命令已接受，硬件读回未全部确认" : (string.IsNullOrWhiteSpace(tuple.Item3) ? "已记录目标，写入结果未知" : tuple.Item3)));
				powerWriteReport = (_lastPowerReport = new PowerWriteReport(ticket.Sequence, target2, Saved: true, item2, item?.TdpWrites, tdpVerification, message));
				_latestManualPower = null;
				if (tdpVerification.Verified && item2)
				{
					_tdpReconciler.RecordApplied(DateTime.UtcNow, target2);
					if (!plan2.Quiet && _configState.NoticePowerChangeEnabled)
					{
						this.FormattedNotice?.Invoke(NoticeCopy.Power(ticket.Scope.OnAc, target2.StapmWatts, verified: true, EffectiveLanguage == "en-US"), "⚡");
					}
				}
				BroadcastEvent("powerSettingsPatched", new
				{
					currentTdpWatts = target.StapmWatts,
					unlockThreeStagePower = plan2.Unlocked,
					slowPptWatts = target.SlowWatts,
					fastPptWatts = target.FastWatts,
					hardwareApplied = (tdpVerification.Verified && item2),
					cpuFreqAcMhz = _configState.CpuFreqAcMhz,
					cpuFreqDcMhz = _configState.CpuFreqDcMhz,
					cpuFreqAutoAc = _configState.CpuFreqAutoAc,
					cpuFreqAutoDc = _configState.CpuFreqAutoDc,
					message = message,
					operation = powerWriteReport
				});
			}
			if (powerWriteReport.Accepted && powerWriteReport.Verification.Verified)
			{
				lock (_manualPowerSubmit)
				{
					ReadScopeLocked();
					if (_powerWriteEpoch.IsCurrent(ticket))
					{
						ApplyCpuFrequencyOptimizationForTdp(powerWriteReport.Target.StapmWatts, "tdp:verified", ticket.Scope, tuple.Item4);
					}
				}
			}
			return new
			{
				ok = (powerWriteReport.Saved && (!tuple.Item1 || powerWriteReport.Accepted)),
				saved = powerWriteReport.Saved,
				accepted = powerWriteReport.Accepted,
				hardwareApplied = (powerWriteReport.Accepted && powerWriteReport.Verification.Verified),
				watts = powerWriteReport.Target.StapmWatts,
				currentTdpWatts = target.StapmWatts,
				slowWatts = target.SlowWatts,
				fastWatts = target.FastWatts,
				Message = powerWriteReport.Message,
				operation = powerWriteReport
			};
		}
		catch (Exception ex)
		{
			lock (_manualPowerSubmit)
			{
				if ((object?)_latestManualPower == plan2)
				{
					_latestManualPower = null;
					_lastPowerReport = null;
				}
			}
			LogDiag("power-ticket failed: " + ex.Message);
			return new
			{
				ok = false,
				saved = durable,
				hardwareApplied = false,
				message = (durable ? "功耗目标已保存，硬件结果未确认。" : "功耗请求失败，目标未保存。")
			};
		}
		finally
		{
			_tdpFastGate.Release();
		}
	}

	private PowerWriteTicket? CaptureBackgroundPower(TdpPowerTarget target, PowerWriteScope expectedScope)
	{
		lock (_manualPowerSubmit)
		{
			PowerWriteScope powerWriteScope = ReadScopeLocked();
			PowerTestRun? powerTest = _powerTest;
			if ((powerTest == null || !powerTest.Active || !powerTest.Auto) && _latestManualPower is null && HasTdpContext(powerWriteScope) && IsStableAutomaticAc(powerWriteScope.OnAc) && HardwareControlActive && Volatile.Read(ref _powerSuspended) == 0 && expectedScope == powerWriteScope)
			{
				TdpPowerTarget target2 = target with
				{
					FastWatts = Math.Max(target.SlowWatts, target.FastWatts)
				};
				return _backgroundPowerEpoch.Issue(target2);
			}
			return null;
		}
	}

	private (bool Accepted, bool Verified, HardwareDaemonStatus? Hardware, string Error) SendBackgroundPower(PowerWriteTicket ticket, Action<HardwareDaemonStatus, TdpPowerTarget, bool>? publish = null)
	{
		if (!_tdpFastGate.Wait(0))
		{
			return (Accepted: false, Verified: false, Hardware: null, Error: "另一笔功耗操作正在进行");
		}
		try
		{
			lock (_manualPowerSubmit)
			{
				ReadScopeLocked();
				if (!_backgroundPowerEpoch.IsCurrent(ticket) || !HardwareControlActive || !HasTdpContext(ticket.Scope) || !IsStableAutomaticAc(ticket.Scope.OnAc))
				{
					return (Accepted: false, Verified: false, Hardware: null, Error: "功耗请求已失效");
				}
			}
			TdpPowerTarget target = ticket.Target;
			var (flag, item, hardwareDaemonStatus) = _systemController.HardwareClient.SetTdp(target.StapmWatts, target.SlowWatts, target.FastWatts,
				expectedOnAc: ticket.Scope.OnAc, expectedPowerContext: ticket.Scope.TdpWriteContext);
			flag = flag && MatchesTdpContext(hardwareDaemonStatus, ticket.Scope);
			lock (_manualPowerSubmit)
			{
				ReadScopeLocked();
				if (!_backgroundPowerEpoch.IsCurrent(ticket))
				{
					LogDiag($"power-ticket: obsolete background seq={ticket.Sequence}, accepted={flag}");
					return (Accepted: false, Verified: false, Hardware: null, Error: "功耗环境已变化，旧结果不采纳");
				}
				bool flag2 = flag && VerifyPowerReadback(target, hardwareDaemonStatus).Verified;
				publish?.Invoke(hardwareDaemonStatus, target, flag2);
				return (Accepted: flag, Verified: flag2, Hardware: hardwareDaemonStatus, Error: item);
			}
		}
		catch (Exception ex)
		{
			LogDiag("background-power failed: " + ex.Message);
			return (Accepted: false, Verified: false, Hardware: null, Error: "功耗写入结果未知");
		}
		finally
		{
			_tdpFastGate.Release();
		}
	}

	private static object ObsoletePowerReply(PowerWriteTicket ticket, bool started, bool saved = false)
	{
		return new
		{
			ok = false,
			saved = saved,
			hardwareApplied = false,
			obsolete = true,
			started = started,
			sequence = ticket.Sequence,
			message = "游戏、供电或模式已变化，旧功耗请求不再更新状态"
		};
	}

	private static bool FreshTdpReadback([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] HardwareDaemonStatus? hw)
	{
		if (hw != null && hw.ServiceRunning && hw.SmuReady && !hw.ControlDegraded)
		{
			DateTime? tdpReadbackUtc = hw.TdpReadbackUtc;
			if (tdpReadbackUtc.HasValue)
			{
				DateTime valueOrDefault = tdpReadbackUtc.GetValueOrDefault();
				double totalSeconds = (DateTime.UtcNow - valueOrDefault).TotalSeconds;
				if (totalSeconds >= -1.0)
				{
					return totalSeconds <= 15.0;
				}
				return false;
			}
		}
		return false;
	}

	private static TdpVerification VerifyPowerReadback(TdpPowerTarget target, HardwareDaemonStatus? hw)
	{
		if (!FreshTdpReadback(hw))
		{
			return TdpVerification.Compare(target, null, null, null);
		}
		return TdpVerification.Compare(target, hw.HwStapmLimitWatts, hw.HwSlowLimitWatts, hw.HwFastLimitWatts);
	}

	private object ReadPowerConflict()
	{
		string powerDriftEvidence;
		lock (_manualPowerSubmit)
		{
			ReadScopeLocked();
			powerDriftEvidence = _powerDriftEvidence;
		}
		string[] obj = new string[5] { "MotionAssistant", "GPD MotionAssistant", "HandheldCompanion", "Universal x86 Tuning Utility", "Universalx86TuningUtility" };
		List<string> list = new List<string>();
		string[] array = obj;
		foreach (string text in array)
		{
			try
			{
				Process[] processesByName = Process.GetProcessesByName(text);
				if (processesByName.Length != 0)
				{
					list.Add(text);
				}
				Process[] array2 = processesByName;
				for (int j = 0; j < array2.Length; j++)
				{
					array2[j].Dispose();
				}
			}
			catch (Exception ex)
			{
				LogDiag("power-conflict process visibility: " + ex.Message);
			}
		}
		return new
		{
			evidence = (string.IsNullOrWhiteSpace(powerDriftEvidence) ? "暂未观察到反复偏离的功耗上限。" : powerDriftEvidence),
			candidates = list,
			confirmed = false,
			next = "软件在运行不代表它改了设置。请先确认哪个软件负责功耗；如需排查，由你在另一工具里暂时关闭同一项控制，再看核验读数。也可能是设备固件限制。"
		};
	}

	private object ReadPowerVerification()
	{
		lock (_manualPowerSubmit)
		{
			PowerWriteScope powerWriteScope = ReadScopeLocked();
			SystemControlState? systemSnapshotLatest = _systemSnapshotLatest;
			TdpPowerTarget target = _latestManualPower?.Ticket.Target ?? TdpLockPolicy.ResolveEffectiveTarget(_configState, (_manualTakeoverGameGeneration == powerWriteScope.GameGeneration) ? null : _activeRuntimeGame, powerWriteScope.OnAc.GetValueOrDefault());
			HardwareDaemonStatus? hardwareDaemonStatus = systemSnapshotLatest?.HardwareService;
			bool flag = FreshTdpReadback(hardwareDaemonStatus);
			return new
			{
				target = target,
				pending = ((object?)_latestManualPower != null),
				onAc = powerWriteScope.OnAc,
				deviceGeneration = powerWriteScope.DeviceGeneration,
				operation = _lastPowerReport,
				gameOperation = _gamePowerMessage,
				constraints = new
				{
					minWatts = 3,
					maxWatts = 120,
					maxSlowWatts = 130,
					maxFastWatts = 140
				},
				sustainedReadbackWatts = ((!flag) ? null : hardwareDaemonStatus?.HwStapmLimitWatts),
				slowReadbackWatts = ((!flag) ? null : hardwareDaemonStatus?.HwSlowLimitWatts),
				fastReadbackWatts = ((!flag) ? null : hardwareDaemonStatus?.HwFastLimitWatts),
				measuredApuWatts = ((systemSnapshotLatest != null && systemSnapshotLatest.ApuPowerWatts > 0) ? new int?(systemSnapshotLatest.ApuPowerWatts) : null),
				verification = VerifyPowerReadback(target, hardwareDaemonStatus)
			};
		}
	}

	private static bool IsRecordingId(string? id)
	{
		if (id != null)
		{
			int length = id.Length;
			if (length > 0 && length <= 96)
			{
				return id.All(delegate(char c)
				{
					bool flag = char.IsAsciiLetterOrDigit(c);
					if (!flag)
					{
						flag = ((c == '-' || c == ':' || c == '_') ? true : false);
					}
					return flag;
				});
			}
		}
		return false;
	}

	private object PrepareCloseTrackedGame(JsonElement payload)
	{
		string text = SaveStr(payload, "gameId");
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		if (!string.IsNullOrWhiteSpace(text) && activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning)
		{
			int? runningPid = activeRuntimeGame.RunningPid;
			if (runningPid.HasValue)
			{
				int valueOrDefault = runningPid.GetValueOrDefault();
				if (valueOrDefault > 4 && valueOrDefault != Environment.ProcessId && string.Equals(text, activeRuntimeGame.Id, StringComparison.OrdinalIgnoreCase))
				{
					try
					{
						using Process process = Process.GetProcessById(valueOrDefault);
						long ticks = process.StartTime.ToUniversalTime().Ticks;
						if (process.HasExited)
						{
							return new
							{
								ok = false,
								message = "游戏已经退出。"
							};
						}
						CloseTicket closeTicket = new CloseTicket(Guid.NewGuid().ToString("N"), activeRuntimeGame.Id, activeRuntimeGame.Title, valueOrDefault, ticks, DateTimeOffset.UtcNow.AddSeconds(8.0));
						lock (_closeTicketGate)
						{
							_closeTicket = closeTicket;
						}
						return new
						{
							ok = true,
							targetToken = closeTicket.Key,
							gameId = closeTicket.GameId,
							title = closeTicket.Title,
							expiresAt = closeTicket.ExpiresAt
						};
					}
					catch
					{
						return new
						{
							ok = false,
							message = "没有确认到可安全关闭的游戏进程。"
						};
					}
				}
			}
		}
		return new
		{
			ok = false,
			message = "当前跟踪的游戏变了或没有在运行。请重新选择。"
		};
	}

	private object CloseBoundGame(JsonElement payload)
	{
		string b = SaveStr(payload, "targetToken");
		CloseTicket? closeTicket;
		lock (_closeTicketGate)
		{
			closeTicket = _closeTicket;
			if ((object?)closeTicket == null || !string.Equals(closeTicket.Key, b, StringComparison.Ordinal))
			{
				return new
				{
					ok = false,
					message = "确认已过期，请重新确认。"
				};
			}
			_closeTicket = null;
		}
		GameEntry? activeRuntimeGame = _activeRuntimeGame;
		if (!(closeTicket.ExpiresAt <= DateTimeOffset.UtcNow) && activeRuntimeGame != null && activeRuntimeGame.IsCurrentlyRunning)
		{
			int? runningPid = activeRuntimeGame.RunningPid;
			if (runningPid.HasValue && runningPid.GetValueOrDefault() == closeTicket.Pid && string.Equals(activeRuntimeGame.Id, closeTicket.GameId, StringComparison.OrdinalIgnoreCase))
			{
				try
				{
					using Process process = Process.GetProcessById(closeTicket.Pid);
					_ = process.SafeHandle;
					if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != closeTicket.ProcessStartUtc)
					{
						return new
						{
							ok = false,
							message = "游戏进程已换过，没有关闭。请重新确认。"
						};
					}
					activeRuntimeGame = _activeRuntimeGame;
					if (activeRuntimeGame == null || !activeRuntimeGame.IsCurrentlyRunning || activeRuntimeGame.RunningPid != closeTicket.Pid || !string.Equals(activeRuntimeGame.Id, closeTicket.GameId, StringComparison.OrdinalIgnoreCase))
					{
						return new
						{
							ok = false,
							message = "当前游戏变了，没有执行关闭。"
						};
					}
					process.Kill(entireProcessTree: false);
					return new
					{
						ok = true,
						message = "已请求结束「" + closeTicket.Title + "」。"
					};
				}
				catch
				{
					return new
					{
						ok = false,
						message = "系统未确认关闭。可以在游戏内退出后重试。"
					};
				}
			}
		}
		return new
		{
			ok = false,
			message = "确认后已换游戏或目标已退出，没有执行关闭。"
		};
	}

	private async Task<object> DisconnectLocalCloudAsync()
	{
		SaveOperationResult saveOperationResult = await _cloudService.DisconnectLocalAsync().ConfigureAwait(continueOnCapturedContext: false);
		return new
		{
			ok = saveOperationResult.Ok,
			message = saveOperationResult.Message,
			configured = (saveOperationResult.Ok ? new bool?(false) : null),
			hasPassword = (saveOperationResult.Ok ? new bool?(false) : null)
		};
	}

	private async Task<object> ApplyLibraryManagementAsync(JsonElement payload)
	{
		string action = SaveStr(payload, "action");
		string id = SaveStr(payload, "gameId");
		string undo = SaveStr(payload, "undoToken");
		string removalId = SaveStr(payload, "removalId");
		IReadOnlyList<GameEntry> snapshot = _gameCacheView;
		GameEntry[] array = snapshot.Where((GameEntry x) => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
		string text = action;
		if (((text == "remove" || text == "removeManual") ? true : false) && array.Length > 1)
		{
			return new
			{
				ok = false,
				message = "扫描到了两条编号相同的游戏，无法确认你选的是哪一条。没有改动，可刷新后再试。"
			};
		}
		GameEntry? current = ((array.Length == 1) ? array[0] : null);
		GameLibraryService.LocalLibraryMutation localLibraryMutation = await Task.Run(() => _gameLibrary.MutateLocalManagement(id, action, current, undo, removalId, snapshot)).ConfigureAwait(continueOnCapturedContext: false);
		GameLibraryService.LocalLibraryManagement? management = (localLibraryMutation.Ok ? _gameLibrary.GetLocalManagement(_gameCacheView) : null);
		if (localLibraryMutation.Ok && localLibraryMutation.ManualRegistrationChanged)
		{
			MaxTool.App.BackgroundWork.Observe(Task.Run(async delegate
			{
				try
				{
					await RefreshGamesCacheAsync().ConfigureAwait(continueOnCapturedContext: false);
				}
				catch
				{
				}
			}));
		}
		return new
		{
			ok = localLibraryMutation.Ok,
			message = localLibraryMutation.Message,
			undoToken = localLibraryMutation.UndoToken,
			libraryChanged = localLibraryMutation.LibraryChanged,
			management = management
		};
	}

	private object SaveOpenFolder(JsonElement payload)
	{
		try
		{
			string path = SaveStr(payload, "path");
			if (string.IsNullOrWhiteSpace(path))
			{
				string gameId = SaveStr(payload, "gameId");
				if (!string.IsNullOrWhiteSpace(gameId))
				{
					var cfg = _saveStore.Snapshot();
					var game = cfg.Games.FirstOrDefault(g => string.Equals(g.GameId, gameId, StringComparison.OrdinalIgnoreCase));
					path = game?.Paths?.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p)) ?? string.Empty;
				}
			}
			if (string.IsNullOrWhiteSpace(path))
			{
				return new { ok = false, message = "未配置该游戏的存档目录" };
			}
			if (!Directory.Exists(path))
			{
				string? parent = Path.GetDirectoryName(path);
				if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
				{
					path = parent;
				}
				else
				{
					return new { ok = false, message = "存档目录尚不存在：" + path };
				}
			}
			Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
			return new { ok = true, path, message = "已打开存档目录" };
		}
		catch (Exception ex)
		{
			return new { ok = false, message = "打开目录失败：" + ex.Message };
		}
	}

	private async Task<object> SavePreviewRestoreAsync(JsonElement payload)
	{
		string gameId = SaveStr(payload, "gameId");
		string backupId = SaveStr(payload, "backupId");
		return await Task.Run(delegate
		{
			SaveOperationResult saveOperationResult = _saveStore.PreviewRestore(gameId, backupId);
			saveOperationResult.RestoreAllowed = saveOperationResult.Ok && GameConfirmedIdleForSave(gameId);
			return saveOperationResult;
		}).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<object> SaveRestoreBackupAsync(JsonElement payload)
	{
		string gameId = SaveStr(payload, "gameId");
		string backupId = SaveStr(payload, "backupId");
		string previewToken = SaveStr(payload, "previewToken");
		return await Task.Run(() => _saveStore.RestoreBackup(gameId, backupId, previewToken, GameConfirmedIdleForSave)).ConfigureAwait(continueOnCapturedContext: false);
	}

	private bool GameConfirmedIdleForSave(string gameId)
	{
		if (!IsVerifyOrCaptureCliRun && !_watchdogCts.IsCancellationRequested)
		{
			return CanRetrySaveForGame(gameId, _libraryStatus, _gameCacheView, _activeRuntimeGame, File.Exists, HasNamedProcess);
		}
		return false;
	}

	private async Task<object> SaveRetryInterruptedRestoreAsync()
	{
		if (IsVerifyOrCaptureCliRun || _watchdogCts.IsCancellationRequested)
		{
			return new
			{
				ok = false,
				reasonCode = "not-available"
			};
		}
		return await Task.Run(() => _saveStore.RetryInterruptedRestores(GameConfirmedIdleForSave)).ConfigureAwait(continueOnCapturedContext: false);
	}

	internal static bool CanRetrySaveForGame(string gameId, string libraryStatus, IReadOnlyList<GameEntry> library, GameEntry? current, Func<string, bool> imageExists, Func<string, bool> hasNamedProcess)
	{
		string gameId2 = gameId;
		Func<string, bool> hasNamedProcess2 = hasNamedProcess;
		try
		{
			if (string.IsNullOrWhiteSpace(gameId2) || libraryStatus != "ready")
			{
				return false;
			}
			GameEntry[] array = library.Where((GameEntry g) => string.Equals(g.Id, gameId2, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
			if (array.Length != 1 || array[0].Platform == GamePlatform.RunningProcess)
			{
				return false;
			}
			GameEntry gameEntry = array[0];
			if (gameEntry.IsCurrentlyRunning || (current != null && current.IsCurrentlyRunning && string.Equals(current.Id, gameEntry.Id, StringComparison.OrdinalIgnoreCase)))
			{
				return false;
			}
			if (string.IsNullOrWhiteSpace(gameEntry.MainExecutablePath) || !Path.IsPathFullyQualified(gameEntry.MainExecutablePath))
			{
				return false;
			}
			string fullPath = Path.GetFullPath(gameEntry.MainExecutablePath);
			if (!InGameFolder(fullPath, gameEntry) || !imageExists(fullPath))
			{
				return false;
			}
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFileNameWithoutExtension(fullPath) };
			if (!string.IsNullOrWhiteSpace(gameEntry.LaunchExecutablePath) && string.Equals(Path.GetExtension(gameEntry.LaunchExecutablePath), ".exe", StringComparison.OrdinalIgnoreCase))
			{
				if (!Path.IsPathFullyQualified(gameEntry.LaunchExecutablePath))
				{
					return false;
				}
				hashSet.Add(Path.GetFileNameWithoutExtension(gameEntry.LaunchExecutablePath));
			}
			return !hashSet.Any((string name) => string.IsNullOrWhiteSpace(name) || hasNamedProcess2(name));
		}
		catch
		{
			return false;
		}
	}

	private static bool HasNamedProcess(string processName)
	{
		Process[] processesByName = Process.GetProcessesByName(processName);
		try
		{
			return processesByName.Length != 0;
		}
		finally
		{
			Process[] array = processesByName;
			for (int i = 0; i < array.Length; i++)
			{
				array[i].Dispose();
			}
		}
	}

	private void WriteSteamStartupConsent(bool enabled)
	{
		if (enabled)
		{
			using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey("Software\\MaxTool", writable: true) ?? throw new UnauthorizedAccessException("无法保存当前用户的 Steam 开机确认。");
			registryKey.SetValue("SteamBigPictureOptIn20261221", 1, RegistryValueKind.DWord);
		}
		else
		{
			using RegistryKey? registryKey2 = Registry.CurrentUser.OpenSubKey("Software\\MaxTool", writable: true);
			registryKey2?.DeleteValue("SteamBigPictureOptIn20261221", throwOnMissingValue: false);
		}
		_steamConsentSnapshot = enabled;
	}

	private static IEnumerable<string> ConfiguredSteamRoots()
	{
		using RegistryKey? user = Registry.CurrentUser.OpenSubKey("Software\\Valve\\Steam");
		if (user?.GetValue("SteamPath") is string text)
		{
			yield return text;
		}
		RegistryView[] array = new RegistryView[2]
		{
			RegistryView.Registry32,
			RegistryView.Registry64
		};
		RegistryView[] array2 = array;
		foreach (RegistryView view in array2)
		{
			using RegistryKey hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
			using RegistryKey? install = hive.OpenSubKey("SOFTWARE\\Valve\\Steam");
			if (install?.GetValue("InstallPath") is string text2)
			{
				yield return text2;
			}
		}
	}

	private static bool TryLexicalLocalPath(string path, out string? normalized)
	{
		normalized = null;
		if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || (path[2] != Path.DirectorySeparatorChar && path[2] != Path.AltDirectorySeparatorChar) || path.AsSpan(2).Contains(':') || path.IndexOf('\0') >= 0 || !Path.IsPathFullyQualified(path))
		{
			return false;
		}
		try
		{
			normalized = Path.GetFullPath(path);
			return normalized.Length >= 3 && normalized[1] == ':' && normalized[2] == Path.DirectorySeparatorChar;
		}
		catch
		{
			return false;
		}
	}

	private static bool TryLexicalSteamPath(string directory, out string? candidate)
	{
		candidate = null;
		if (!TryLexicalLocalPath(directory, out string? normalized) || normalized == null)
		{
			return false;
		}
		return TryLexicalLocalPath(Path.Combine(normalized, "steam.exe"), out candidate);
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateFileW", SetLastError = true)]
	private static extern SafeFileHandle OpenSteamPathPart(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

	[DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandle", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ReadSteamFileInfo(SafeFileHandle handle, out SteamFileInfo info);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
	private static extern uint ReadSteamFinalPath(SafeFileHandle handle, StringBuilder final, uint capacity, uint flags);

	private static SteamClientLock? LockLocalExecutablePath(string requested, bool readFileContents)
	{
		if (!string.Equals(Path.GetExtension(requested), ".exe", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		return LockLocalSteamPath(requested, readFileContents, wantDirectory: false);
	}

	private static SteamClientLock? LockLocalSteamPath(string requested, bool readFileContents, bool wantDirectory)
	{
		if (TryLexicalLocalPath(requested, out string? normalized) && normalized != null)
		{
			string text = normalized;
			if (!(wantDirectory && readFileContents))
			{
				string? pathRoot = Path.GetPathRoot(text);
				if (string.IsNullOrEmpty(pathRoot) || new DriveInfo(pathRoot).DriveType != DriveType.Fixed)
				{
					return null;
				}
				List<SafeFileHandle> list = new List<SafeFileHandle>();
				SafeFileHandle? safeFileHandle = null;
				bool flag = false;
				try
				{
					string text2 = text;
					int length = pathRoot.Length;
					string[] array = text2.Substring(length, text2.Length - length).Split(Path.DirectorySeparatorChar);
					string text3 = pathRoot;
					for (int i = -1; i < array.Length - 1; i++)
					{
						if (i >= 0)
						{
							text3 = Path.Combine(text3, array[i]);
						}
						SafeFileHandle safeFileHandle2 = OpenSteamPathPart(text3, 128u, 1u, IntPtr.Zero, 3u, 35651584u, IntPtr.Zero);
						list.Add(safeFileHandle2);
						if (safeFileHandle2.IsInvalid || !ReadSteamFileInfo(safeFileHandle2, out var info) || (info.Attributes & 0x400u) != 0 || (info.Attributes & 0x10) == 0)
						{
							return null;
						}
					}
					safeFileHandle = OpenSteamPathPart(text, readFileContents ? 2147483648u : 128u, 1u, IntPtr.Zero, 3u, 0x200000u | (wantDirectory ? 33554432u : 0u), IntPtr.Zero);
					if (safeFileHandle.IsInvalid || !ReadSteamFileInfo(safeFileHandle, out var info2) || (info2.Attributes & 0x400u) != 0 || (info2.Attributes & 0x10) != 0 != wantDirectory)
					{
						return null;
					}
					StringBuilder stringBuilder = new StringBuilder(32768);
					uint num = ReadSteamFinalPath(safeFileHandle, stringBuilder, (uint)stringBuilder.Capacity, 0u);
					if (num == 0 || num >= stringBuilder.Capacity || !string.Equals(stringBuilder.ToString(), "\\\\?\\" + text, StringComparison.OrdinalIgnoreCase))
					{
						return null;
					}
					FileStream? file = (readFileContents ? new FileStream(safeFileHandle, FileAccess.Read) : null);
					SteamClientLock result = new SteamClientLock(safeFileHandle, file, list);
					flag = true;
					return result;
				}
				finally
				{
					if (!flag)
					{
						safeFileHandle?.Dispose();
						foreach (SafeFileHandle item in list)
						{
							item.Dispose();
						}
					}
				}
			}
		}
		return null;
	}

	private static SteamCheck CheckSteamClient(out SteamClientLock? retained)
	{
		retained = null;
		try
		{
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string item in ConfiguredSteamRoots())
			{
				if (!TryLexicalSteamPath(item, out string? candidate) || candidate == null)
				{
					return new SteamCheck("steam-not-verified");
				}
				hashSet.Add(candidate);
			}
			if (hashSet.Count == 0)
			{
				return new SteamCheck("steam-missing");
			}
			if (hashSet.Count != 1)
			{
				return new SteamCheck("steam-path-ambiguous");
			}
			string text = hashSet.Single();
			SteamClientLock? steamClientLock = LockLocalExecutablePath(text, readFileContents: true);
			if (steamClientLock == null)
			{
				return new SteamCheck("steam-not-verified");
			}
			try
			{
				FileStream? file = steamClientLock.File;
				if (file == null || !HasTrustedWindowsSignature(text, file))
				{
					return new SteamCheck("steam-not-verified");
				}
				using X509Certificate certificate = X509Certificate.CreateFromSignedFile(text);
				using X509Certificate2 x509Certificate = new X509Certificate2(certificate);
				string nameInfo = x509Certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
				if (!(nameInfo == "Valve Corp.") && !(nameInfo == "Valve Corporation"))
				{
					return new SteamCheck("steam-not-verified");
				}
				string? fileVersion = FileVersionInfo.GetVersionInfo(text).FileVersion;
				retained = steamClientLock;
				return new SteamCheck("steam-verified", fileVersion, text);
			}
			finally
			{
				if (retained == null)
				{
					steamClientLock.Dispose();
				}
			}
		}
		catch
		{
			return new SteamCheck("steam-not-verified");
		}
	}

	private static bool SteamAlreadyRunning()
	{
		Process[] processesByName = Process.GetProcessesByName("steam");
		try
		{
			return processesByName.Length != 0;
		}
		finally
		{
			Process[] array = processesByName;
			for (int i = 0; i < array.Length; i++)
			{
				array[i].Dispose();
			}
		}
	}

	private object SteamLinkStatus()
	{
		SteamClientLock? retained;
		SteamCheck steamCheck = CheckSteamClient(out retained);
		retained?.Dispose();
		string? version = steamCheck.Version;
		string state = steamCheck.State;
		bool flag = steamCheck.Path != null;
		bool steamStartupConsent = SteamStartupConsent;
		string? text = _steamStartupLast?.State;
		string? text2 = _steamStartupLast?.Message;
		string obj = ((steamCheck.State == "steam-missing") ? "steam-missing" : "supported-panel-host-missing");
		string? version2 = version;
		string state2 = state;
		bool canRequestClient = flag;
		bool automaticStartupConfirmed = steamStartupConsent;
		string? startupState = text;
		string? startupMessage = text2;
		string panelState = obj;
		return new
		{
			ok = true,
			Version = version2,
			state = state2,
			canRequestClient = canRequestClient,
			automaticStartupConfirmed = automaticStartupConfirmed,
			startupState = startupState,
			startupMessage = startupMessage,
			panelState = panelState,
			panelVersionState = "not-testable-without-panel-host",
			pluginConnected = false,
			message = steamCheck.State switch
			{
				"steam-verified" => "已核验 Valve 签名的 Steam 客户端。可请求打开大屏，但这不是插件连接。", 
				"steam-missing" => "本机没有找到 Steam。MaxTool 独立快捷侧栏仍可使用。", 
				"steam-path-ambiguous" => "发现多个 Steam 路径，未替你选择或打开。", 
				_ => "Steam 路径或签名未确认，不自动打开。", 
			},
			panelMessage = "当前没有已确认的官方 Steam 大屏侧栏扩展入口。不能安装、配对或核对插件协议版本。"
		};
	}

	internal void TrySteamStartupPresentation()
	{
		if (string.Equals(_configState.StartupPresentation, "steam", StringComparison.Ordinal))
		{
			if (!SteamStartupConsent)
			{
				_steamStartupLast = new SteamRequest("not-confirmed", "旧设置仅为偏好。未确认自动启动，保留普通桌面。");
				return;
			}
			_steamStartupLast = RequestVerifiedSteam(bigPicture: true);
			LogDiag("[steam-entry] " + _steamStartupLast.State);
		}
	}

	private object RequestSteamClient(JsonElement payload)
	{
		string text = SaveStr(payload, "intent");
		if (!(text == "client") && !(text == "big-picture"))
		{
			return new
			{
				ok = false,
				message = "没有确认要打开什么。"
			};
		}
		SteamRequest steamRequest = RequestVerifiedSteam(text == "big-picture");
		string state = steamRequest.State;
		return new
		{
			ok = ((state == "requested" || state == "already-running") ? true : false),
			State = steamRequest.State,
			Message = steamRequest.Message
		};
	}

	private SteamRequest RequestVerifiedSteam(bool bigPicture)
	{
		lock (_steamEntryGate)
		{
			try
			{
				if (!bigPicture && SteamAlreadyRunning())
				{
					return new SteamRequest("already-running", "Steam 已经运行，请使用现有窗口。");
				}
				SteamClientLock? retained;
				SteamCheck steamCheck = CheckSteamClient(out retained);
				using (retained)
				{
					string? path = steamCheck.Path;
					if (path == null || retained == null)
					{
						return new SteamRequest(steamCheck.State, "没有核实可用的 Steam，保留普通桌面。");
					}
					bool flag = SteamAlreadyRunning();
					if (!bigPicture && flag)
					{
						return new SteamRequest("already-running", "Steam 已开启，未重复启动。");
					}
					string fixedArguments = ((!bigPicture) ? "" : (flag ? "steam://open/bigpicture" : "-gamepadui"));
					if (!RequestSteamThroughNormalUser(path, fixedArguments, bigPicture))
					{
						return new SteamRequest("shell-not-verified", "未确认安全的普通用户桌面，未代开 Steam，保留普通桌面。");
					}
					return new SteamRequest("requested", (!bigPicture) ? "已向 Steam 发送启动请求。" : (flag ? "已向运行中的 Steam 发送大屏切换请求。" : "已发送 Steam 大屏启动请求。"));
				}
			}
			catch
			{
				return new SteamRequest("request-failed", "未能发出 Steam 启动请求，保留普通桌面。");
			}
		}
	}

	[DllImport("user32.dll", EntryPoint = "GetShellWindow")]
	private static extern nint GetSteamCallerShellWindow();

	[DllImport("advapi32.dll", EntryPoint = "OpenProcessToken", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ReadSteamShellToken(SafeProcessHandle process, uint requested, out SafeAccessTokenHandle token);

	[DllImport("advapi32.dll", EntryPoint = "GetTokenInformation", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ReadSteamShellElevation(SafeAccessTokenHandle token, int information, out uint elevation, uint bytes, out uint written);

	private static bool StartSteamDirect(string path, string fixedArguments)
	{
		if (string.Equals(fixedArguments, "steam://open/bigpicture", StringComparison.OrdinalIgnoreCase))
		{
			using (Process? process = Process.Start(new ProcessStartInfo("steam://open/bigpicture")
			{
				UseShellExecute = true
			}))
			{
				return process != null || SteamAlreadyRunning();
			}
		}
		ProcessStartInfo processStartInfo = new ProcessStartInfo(path)
		{
			UseShellExecute = false,
			WorkingDirectory = Path.GetDirectoryName(path)
		};
		if (fixedArguments.Length != 0)
		{
			processStartInfo.ArgumentList.Add(fixedArguments);
		}
		using Process? process2 = Process.Start(processStartInfo);
		return process2 != null;
	}

	private static bool RequestSteamThroughNormalUser(string path, string fixedArguments, bool allowWhenRunning = false)
	{
		using WindowsIdentity windowsIdentity = WindowsIdentity.GetCurrent();
		if (!new WindowsPrincipal(windowsIdentity).IsInRole(WindowsBuiltInRole.Administrator))
		{
			return StartSteamDirect(path, fixedArguments);
		}
		if (Thread.CurrentThread.GetApartmentState() != 0)
		{
			return false;
		}
		nint steamCallerShellWindow = GetSteamCallerShellWindow();
		if (steamCallerShellWindow == IntPtr.Zero || Win32Interop.NativeGetWindowThreadProcessId(steamCallerShellWindow, out var processIdResult) == 0)
		{
			return false;
		}
		using Process process = Process.GetProcessById(checked((int)processIdResult));
		using Process process2 = Process.GetCurrentProcess();
		string b = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
		if (process.SessionId != process2.SessionId || !string.Equals(process.MainModule?.FileName, b, StringComparison.OrdinalIgnoreCase) || !ReadSteamShellToken(process.SafeHandle, 8u, out SafeAccessTokenHandle token))
		{
			return false;
		}
		bool flag;
		using (token)
		{
			if (!ReadSteamShellElevation(token, 20, out var elevation, 4u, out var written) || written != 4)
			{
				return false;
			}
			flag = elevation != 0;
			using WindowsIdentity windowsIdentity2 = new WindowsIdentity(token.DangerousGetHandle());
			if ((object?)windowsIdentity.User == null || !object.Equals(windowsIdentity2.User, windowsIdentity.User))
			{
				return false;
			}
		}
		if (flag)
		{
			if (!allowWhenRunning && SteamAlreadyRunning())
			{
				return false;
			}
			return StartSteamDirect(path, fixedArguments);
		}
		Type? typeFromCLSID = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"));
		if ((object?)typeFromCLSID == null)
		{
			return false;
		}
		dynamic? val = Activator.CreateInstance(typeFromCLSID);
		if ((object?)val == null)
		{
			return false;
		}
		object obj = 0;
		object? obj2 = null;
		int num = 0;
		dynamic val2 = val.FindWindowSW(ref obj, ref obj2, 8, out num, 1);
		if ((object)val2 == null || num == 0 || Win32Interop.NativeGetWindowThreadProcessId(new IntPtr(num), out var processIdResult2) == 0 || processIdResult2 != processIdResult || GetSteamCallerShellWindow() != steamCallerShellWindow || (!allowWhenRunning && SteamAlreadyRunning()))
		{
			return false;
		}
		dynamic val3 = val2.Document.Application;
		if (string.Equals(fixedArguments, "steam://open/bigpicture", StringComparison.OrdinalIgnoreCase))
		{
			val3.ShellExecute("steam://open/bigpicture", "", "", "open", 1);
		}
		else
		{
			val3.ShellExecute(path, fixedArguments, Path.GetDirectoryName(path), "open", 1);
		}
		return true;
	}

	private static string? SteamAddExecutable(GameEntry game)
	{
		try
		{
			if (game.Platform != 0)
			{
				string? mainExecutablePath = game.MainExecutablePath;
				if (mainExecutablePath != null && mainExecutablePath.Length > 0 && TryLexicalLocalPath(mainExecutablePath, out string? normalized) && normalized != null)
				{
					using (SteamClientLock? steamClientLock = LockLocalExecutablePath(normalized, readFileContents: false))
					{
						return (steamClientLock == null) ? null : normalized;
					}
				}
			}
			return null;
		}
		catch
		{
			return null;
		}
	}

	private object PreviewSteamAdds(JsonElement payload)
	{
		lock (_steamEntryGate)
		{
			_steamAddPlan = null;
			JsonElement value;
			bool flag = !payload.TryGetProperty("gameIds", out value) || value.ValueKind != JsonValueKind.Array;
			if (!flag)
			{
				int arrayLength = value.GetArrayLength();
				flag = ((arrayLength < 1 || arrayLength > 60) ? true : false);
			}
			if (flag)
			{
				return new
				{
					ok = false,
					message = "请选择 1 到 60 个游戏。"
				};
			}
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			List<SteamAddEntry> list = new List<SteamAddEntry>();
			foreach (JsonElement item in value.EnumerateArray())
			{
				if (item.ValueKind != JsonValueKind.String)
				{
					continue;
				}
				GameEntry? gameEntry = FindLibraryTarget(item.GetString() ?? "");
				if (gameEntry != null)
				{
					string? text = SteamAddExecutable(gameEntry);
					if (text != null && hashSet.Add(text))
					{
						list.Add(new SteamAddEntry(gameEntry.Id, gameEntry.Title, Path.GetFileName(text), text));
					}
				}
			}
			string ticket = Guid.NewGuid().ToString("N");
			_steamAddPlan = new SteamAddPlan(ticket, list.ToArray(), Environment.TickCount64 + 300000);
			return new
			{
				ok = true,
				ticket = ticket,
				entries = list.Select((SteamAddEntry row) => new { row.Id, row.Title, row.Exe }).ToArray(),
				writesSteam = false,
				skipped = value.GetArrayLength() - list.Count,
				message = "从 Steam「游戏 → 添加非 Steam 游戏」核对未添加的项目，用浏览选择。撤销时只在 Steam 移除快捷方式，不卸载原游戏。"
			};
		}
	}

	private object CopySteamAddPath(JsonElement payload)
	{
		string id = SaveStr(payload, "gameId");
		string text = SaveStr(payload, "ticket");
		lock (_steamEntryGate)
		{
			SteamAddPlan? steamAddPlan = _steamAddPlan;
			if ((object?)steamAddPlan != null && !(steamAddPlan.Ticket != text) && steamAddPlan.Expires > Environment.TickCount64)
			{
				SteamAddEntry? steamAddEntry = steamAddPlan.Entries.SingleOrDefault((SteamAddEntry row) => row.Id == id);
				if ((object?)steamAddEntry != null)
				{
					GameEntry? gameEntry = FindLibraryTarget(id);
					if (gameEntry != null)
					{
						string? text2 = SteamAddExecutable(gameEntry);
						if (text2 != null && string.Equals(text2, steamAddEntry.FullPath, StringComparison.OrdinalIgnoreCase))
						{
							try
							{
								System.Windows.Clipboard.SetText(text2);
								return new
								{
									ok = true,
									message = "已复制一个游戏路径，没有改 Steam。"
								};
							}
							catch
							{
								return new
								{
									ok = false,
									message = "剪贴板暂不可用，未改 Steam。"
								};
							}
						}
					}
				}
			}
			return new
			{
				ok = false,
				message = "预览已失效或本机路径已变，请重新预览。"
			};
		}
	}

	private static T? ReadSteamInstallDocument<T>(string path, Func<TextReader, T?> read) where T : class
	{
		try
		{
			using SteamClientLock? steamClientLock = LockLocalSteamPath(path, readFileContents: true, wantDirectory: false);
			FileStream? fileStream = steamClientLock?.File;
			if (fileStream == null) return null;
			{
				long length = fileStream.Length;
				if (length < 1 || length > 1048576) return null;
			}
			using StreamReader arg = new StreamReader(fileStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true, 4096, leaveOpen: true);
			return read(arg);
		}
		catch (Exception ex) when (((ex is IOException || ex is FormatException || ex is UnauthorizedAccessException || ex is DecoderFallbackException) ? 1 : 0) != 0)
		{
			return null;
		}
	}

	private static SteamInstalledScan ScanSteamInstalledManifests()
	{
		SteamClientLock? retained;
		SteamCheck steamCheck = CheckSteamClient(out retained);
		using (retained)
		{
			string? path = steamCheck.Path;
			if (path == null || retained == null || Path.GetDirectoryName(path) is not string installRoot)
			{
				return new SteamInstalledScan(steamCheck.State, null, Array.Empty<GameEntry>(), LimitReached: false);
			}
			return ScanSteamInstalledManifestsAtRoot(installRoot, path);
		}
	}

	private static SteamInstalledScan ScanSteamInstalledManifestsAtRoot(string root, string clientIdentity)
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
		IReadOnlyList<string>? readOnlyList = ReadSteamInstallDocument(Path.Combine(root, "steamapps", "libraryfolders.vdf"), SteamInstallProjection.ReadLibraryRoots);
		foreach (string item in readOnlyList ?? Array.Empty<string>())
		{
			if (TryLexicalLocalPath(item, out string? normalized) && normalized != null)
			{
				hashSet.Add(Path.TrimEndingDirectorySeparator(normalized));
			}
		}
		Dictionary<string, GameEntry> dictionary = new Dictionary<string, GameEntry>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		int num = 0;
		bool flag = false;
		foreach (string item2 in hashSet)
		{
			string text = Path.Combine(item2, "steamapps");
			using SteamClientLock? steamClientLock = LockLocalSteamPath(text, readFileContents: false, wantDirectory: true);
			if (steamClientLock == null)
			{
				continue;
			}
			try
			{
				foreach (string item3 in Directory.EnumerateFiles(text, "appmanifest_*.acf", SearchOption.TopDirectoryOnly))
				{
					if (++num > 1500)
					{
						flag = true;
						break;
					}
					string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(item3);
					if (!fileNameWithoutExtension.StartsWith("appmanifest_", StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					string text2 = fileNameWithoutExtension;
					int length = "appmanifest_".Length;
					string id = text2.Substring(length, text2.Length - length);
					if (!SteamLibraryScanner.IsInstallImportAppId(id) || hashSet2.Contains(id))
					{
						continue;
					}
					SteamInstallProjection.InstalledApp? installedApp = ReadSteamInstallDocument(item3, (TextReader reader) => SteamInstallProjection.ReadInstalledApp(reader, id));
					if ((object?)installedApp == null)
					{
						continue;
					}
					string text3 = Path.Combine(text, "common", installedApp.Folder);
					using SteamClientLock? steamClientLock2 = LockLocalSteamPath(text3, readFileContents: false, wantDirectory: true);
					if (steamClientLock2 == null)
					{
						continue;
					}
					if (dictionary.TryGetValue(id, out var value))
					{
						if (!string.Equals(value.InstallDirectory, text3, StringComparison.OrdinalIgnoreCase))
						{
							dictionary.Remove(id);
							hashSet2.Add(id);
						}
						continue;
					}
					dictionary.Add(id, new GameEntry
					{
						Id = "steam:" + id,
						Title = installedApp.Title,
						Platform = GamePlatform.Steam,
						InstallDirectory = text3,
						TargetRenderDirectory = text3,
						IsWritable = false,
						AutoInjectExcluded = true,
						LaunchUri = "steam://rungameid/" + id
					});
				}
			}
			catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
			{
			}
			if (!flag)
			{
				continue;
			}
			break;
		}
		return new SteamInstalledScan("scanned", clientIdentity, dictionary.Values.OrderBy<GameEntry, string>((GameEntry x) => x.Title, StringComparer.OrdinalIgnoreCase).ToArray(), flag);
	}

	private object PreviewSteamReceive()
	{
		lock (_steamEntryGate)
		{
			_steamReceivePlan = null;
			SteamInstalledScan steamInstalledScan = ScanSteamInstalledManifests();
			string? clientPath = steamInstalledScan.ClientPath;
			if (clientPath == null)
			{
				return new
				{
					ok = false,
					State = steamInstalledScan.State,
					message = "没有确认可信的本机 Steam 安装，没有读取游戏清单。"
				};
			}
			try
			{
				HashSet<string> known = _gameLibrary.RegisteredSteamGameIds().ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
				GameLibraryService.LocalLibraryManagement localManagement = _gameLibrary.GetLocalManagement(_gameCacheView);
				if (!localManagement.Ok)
				{
					return new
					{
						ok = false,
						message = "MaxTool 本机游戏库记录不可核实，没有改动。"
					};
				}
				HashSet<string> excluded = localManagement.ExcludedGameIds.Concat(_configState.ExcludedGameIds).Concat(localManagement.Hidden.Select((GameLibraryService.HiddenGame x) => x.GameId)).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
				string ticket = Guid.NewGuid().ToString("N");
				Dictionary<string, GameEntry> options = steamInstalledScan.Entries.Where((GameEntry e) => !known.Contains(e.Id) && !excluded.Contains(e.Id)).ToDictionary<GameEntry, string>((GameEntry e) => e.Id, StringComparer.OrdinalIgnoreCase);
				_steamReceivePlan = new SteamReceivePlan(ticket, clientPath, options, Environment.TickCount64 + 180000);
				return new
				{
					ok = true,
					ticket = ticket,
					LimitReached = steamInstalledScan.LimitReached,
					entries = steamInstalledScan.Entries.Select((GameEntry e) => new
					{
						Id = e.Id,
						Title = e.Title,
						selectable = options.ContainsKey(e.Id),
						reason = (known.Contains(e.Id) ? "MaxTool 已登记" : (excluded.Contains(e.Id) ? "之前已移出或隐藏" : ""))
					}).ToArray(),
					message = "这是本机安装清单，不是账户全库。选中后只登记到 MaxTool，既不复制游戏，也不修改 Steam。"
				};
			}
			catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? 1 : 0) != 0)
			{
				return new
				{
					ok = false,
					message = "MaxTool 本机游戏库记录不可核实，没有改动。"
				};
			}
		}
	}

	private async Task<object> ConfirmSteamReceiveAsync(JsonElement payload)
	{
		JsonElement value;
		bool flag = !payload.TryGetProperty("gameIds", out value) || value.ValueKind != JsonValueKind.Array;
		if (!flag)
		{
			int arrayLength = value.GetArrayLength();
			flag = ((arrayLength < 1 || arrayLength > 60) ? true : false);
		}
		if (flag || value.EnumerateArray().Any((JsonElement x) => x.ValueKind != JsonValueKind.String))
		{
			return new
			{
				ok = false,
				message = "请从预览选中 1 到 60 项，不会自动接收全部游戏。"
			};
		}
		string[] ids = value.EnumerateArray().Select(delegate(JsonElement x)
		{
			JsonElement jsonElement = x;
			return jsonElement.GetString() ?? "";
		}).ToArray();
		if (ids.Distinct<string>(StringComparer.OrdinalIgnoreCase).Count() != ids.Length)
		{
			return new
			{
				ok = false,
				message = "选中项目重复，请重新选择。"
			};
		}
		string ticket = SaveStr(payload, "ticket");
		await _libraryReadGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			return await Task.Run((Func<object>)delegate
			{
				lock (_steamEntryGate)
				{
					SteamReceivePlan? plan = _steamReceivePlan;
					if ((object?)plan == null || ticket != plan.Ticket || plan.Expires <= Environment.TickCount64 || ids.Any((string id) => !plan.Entries.ContainsKey(id)))
					{
						return new
						{
							ok = false,
							message = "Steam 安装清单预览已过期或所选不在预览里，请重新扫描。"
						};
					}
					_steamReceivePlan = null;
					SteamInstalledScan steamInstalledScan = ScanSteamInstalledManifests();
					if (string.Equals(steamInstalledScan.ClientPath, plan.ClientPath, StringComparison.OrdinalIgnoreCase))
					{
						Dictionary<string, GameEntry> dictionary = steamInstalledScan.Entries.ToDictionary<GameEntry, string>((GameEntry e) => e.Id, StringComparer.OrdinalIgnoreCase);
						List<GameEntry> list = new List<GameEntry>();
						string[] array = ids;
						foreach (string key in array)
						{
							if (!dictionary.TryGetValue(key, out var value2) || !string.Equals(value2.InstallDirectory, plan.Entries[key].InstallDirectory, StringComparison.OrdinalIgnoreCase) || !string.Equals(value2.Title, plan.Entries[key].Title, StringComparison.Ordinal))
							{
								return new
								{
									ok = false,
									message = "选中的游戏安装状态已变，未接收。请重新预览。"
								};
							}
							list.Add(value2);
						}
						try
						{
							GameLibraryService.SteamReceiveResult steamReceiveResult = _gameLibrary.ReceiveSteamInstallations(list, _configState.ExcludedGameIds);
							List<GameEntry> list2 = _gameCacheView.ToList();
							foreach (GameEntry entry in steamReceiveResult.Saved)
							{
								if (!list2.Any((GameEntry existing) => string.Equals(existing.Id, entry.Id, StringComparison.OrdinalIgnoreCase) || string.Equals(existing.InstallDirectory, entry.InstallDirectory, StringComparison.OrdinalIgnoreCase)))
								{
									list2.Add(entry);
								}
							}
							if (steamReceiveResult.Saved.Count > 0)
							{
								_gameCacheView = list2;
							}
							BroadcastStateSnapshot();
							return new
							{
								ok = true,
								count = steamReceiveResult.Saved.Count,
								duplicates = steamReceiveResult.DuplicateCount,
								excluded = steamReceiveResult.ExcludedCount,
								message = $"已登记 {steamReceiveResult.Saved.Count} 项到 MaxTool，已登记或同目录 {steamReceiveResult.DuplicateCount} 项，跳过已移出/无效 {steamReceiveResult.ExcludedCount} 项。没有改动 Steam。"
							};
						}
						catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) ? 1 : 0) != 0)
						{
							return new
							{
								ok = false,
								message = "MaxTool 游戏库记录未能写回并核验，没有确认接收。"
							};
						}
					}
					return new
					{
						ok = false,
						message = "Steam 安装位置或身份已变，未接收。"
					};
				}
			}).ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			_libraryReadGate.Release();
		}
	}

	private bool CanSweep(PowerWriteScope scope, HardwareDaemonStatus? hw, int low, int high)
	{
		if (scope.OnAc == true && MatchesTdpContext(hw, scope) && IsStableAutomaticAc(scope.OnAc) && (scope.Mode & 0xB) == 1 && low >= 10 && high > low && high - low <= 15 && hw != null && hw.TdpLockActive)
		{
			int cpuTempC = hw.CpuTempC;
			if (cpuTempC > 0 && cpuTempC < 85)
			{
				TdpPowerTarget? tdpPowerTarget = ReadExactTdp(hw);
				if (tdpPowerTarget.HasValue)
				{
					TdpPowerTarget valueOrDefault = tdpPowerTarget.GetValueOrDefault();
					if (valueOrDefault.StapmWatts == high && valueOrDefault.SlowWatts >= high)
					{
						return valueOrDefault == new TdpPowerTarget(hw.AppliedTdpWatts, hw.AppliedSlowWatts, hw.AppliedFastWatts);
					}
				}
			}
		}
		return false;
	}

	private async Task LowerForSweep(PowerTestRun run, Action<TdpPowerTarget> remember)
	{
		await _tdpFastGate.WaitAsync(run.Stop.Token).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			HardwareDaemonStatus? hardwareDaemonStatus = _systemController.HardwareClient.ReadFreshTdp();
			lock (_manualPowerSubmit)
			{
				if (!PowerTestCurrentLocked(run) || !CanSweep(run.Scope, hardwareDaemonStatus, run.Low, run.High))
				{
					goto IL_0177;
				}
				TdpPowerTarget? tdpPowerTarget = ReadExactTdp(hardwareDaemonStatus);
				if (!tdpPowerTarget.HasValue)
				{
					goto IL_0177;
				}
				TdpPowerTarget valueOrDefault = tdpPowerTarget.GetValueOrDefault();
				if (ReadExactTdp(_systemSnapshotLatest?.HardwareService) != valueOrDefault)
				{
					goto IL_0177;
				}
				_backgroundPowerEpoch.Invalidate();
				remember(valueOrDefault);
				run.Restore = "临时降档中，结束后核对原档";
				goto end_IL_00a7;
				IL_0177:
				throw new OperationCanceledException();
				end_IL_00a7:;
			}
			int low = run.Low;
			if (!_systemController.HardwareClient.SetTdp(low, low, low,
				expectedOnAc: run.Scope.OnAc, expectedPowerContext: run.Scope.TdpWriteContext).Ok)
			{
				throw new OperationCanceledException();
			}
			HardwareDaemonStatus? lowered = _systemController.HardwareClient.ReadFreshTdp();
			if (!MatchesTdpContext(lowered, run.Scope) || ReadExactTdp(lowered) != new TdpPowerTarget(low, low, low))
			{
				throw new OperationCanceledException();
			}
		}
		finally
		{
			_tdpFastGate.Release();
		}
	}

	private async Task RestoreSweep(PowerTestRun run, TdpPowerTarget original)
	{
		PowerTestRun run2 = run;
		await _tdpFastGate.WaitAsync().ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			HardwareDaemonStatus? hardwareDaemonStatus = _systemController.HardwareClient.ReadFreshTdp();
			lock (_manualPowerSubmit)
			{
				run2.Restore = "环境、温度或控制权变化，未强制恢复；请核对当前功耗";
				TdpPowerTarget? tdpPowerTarget = ReadExactTdp(hardwareDaemonStatus);
				if (!tdpPowerTarget.HasValue || !MatchesTdpContext(hardwareDaemonStatus, run2.Scope) || !IsStableAutomaticAc(run2.Scope.OnAc))
				{
					return;
				}
				TdpPowerTarget valueOrDefault = tdpPowerTarget.GetValueOrDefault();
				if (hardwareDaemonStatus == null)
				{
					return;
				}
				int cpuTempC = hardwareDaemonStatus.CpuTempC;
				if (cpuTempC <= 0 || cpuTempC >= 85 || !hardwareDaemonStatus.TdpLockActive || _manualPowerOwner != run2.ManualOwner || _latestManualPower != null || run2.SleepEpoch != Interlocked.Read(ref _devicePowerWorkToken) || PowerScope() != run2.Scope || Volatile.Read(ref _powerSuspended) != 0 || run2 != _powerTest || !Own(valueOrDefault.StapmWatts, original.StapmWatts) || !Own(valueOrDefault.SlowWatts, original.SlowWatts) || !Own(valueOrDefault.FastWatts, original.FastWatts))
				{
					return;
				}
				if (valueOrDefault == original)
				{
					run2.Restore = "已核对原档";
					return;
				}
			}
			bool item = _systemController.HardwareClient.SetTdp(original.StapmWatts, original.SlowWatts, original.FastWatts,
				expectedOnAc: run2.Scope.OnAc, expectedPowerContext: run2.Scope.TdpWriteContext).Ok;
			HardwareDaemonStatus? hardware = _systemController.HardwareClient.ReadFreshTdp();
			lock (_manualPowerSubmit)
			{
				run2.Restore = ((item && MatchesTdpContext(hardware, run2.Scope) && ReadExactTdp(hardware) == original && run2.Scope == PowerScope() && _manualPowerOwner == run2.ManualOwner) ? "已读回原三段上限" : "原档恢复未确认，请核对当前功耗");
			}
		}
		finally
		{
			_tdpFastGate.Release();
		}
		bool Own(int value, int previous)
		{
			if (value != previous)
			{
				return value == run2.Low;
			}
			return true;
		}
	}

	private bool TryRestoreSleepWakeDevicesOnDisable(out string detail)
	{
		if (IsVerifyOrCaptureCliRun)
		{
			detail = "验证环境不写实体设备。";
			return false;
		}
		WakeReceipt wakeReceipt = _wakeGuard.Value.Restore(null, confirmed: true);
		detail = wakeReceipt.Message;
		if (wakeReceipt.Ok)
		{
			return wakeReceipt.Verified;
		}
		return false;
	}

	private object WakeUnitCommand(string method, JsonElement p)
	{
		if (IsVerifyOrCaptureCliRun || _watchdogCts.IsCancellationRequested)
		{
			return new
			{
				ok = false,
				message = "当前会话不操作实体设备。"
			};
		}
		if (method == "listWakeDevices")
		{
			return _wakeGuard.Value.List();
		}
		JsonElement value;
		bool confirmed = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("confirmed", out value) && value.ValueKind == JsonValueKind.True;
		JsonElement value2;
		if (!(method == "disableDeviceWake"))
		{
			return _wakeGuard.Value.Restore(Field(p, "id"), confirmed, p.ValueKind == JsonValueKind.Object && p.TryGetProperty("acknowledgeUnverified", out value2) && value2.ValueKind == JsonValueKind.True);
		}
		return _wakeGuard.Value.Disable(Field(p, "token"), confirmed);
		static string Field(JsonElement jsonElement, string k)
		{
			if (jsonElement.ValueKind != JsonValueKind.Object || !jsonElement.TryGetProperty(k, out var value3) || value3.ValueKind != JsonValueKind.String)
			{
				return "";
			}
			return value3.GetString() ?? "";
		}
	}

	[System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_joyConService))]
	private void InitJoyConService()
	{
		_joyConService = new JoyConMergeService(_hidHideService, ProbeActiveGameForJoyCon, !IsVerifyOrCaptureCliRun, TriggerScreenshotFromJoyCon);
		_joyConService.ApplySettings(_configState);
		_systemController.RegisterJoyConBatteryProvider(delegate
		{
			List<PeripheralBatteryItem> list = new List<PeripheralBatteryItem>();
			try
			{
				JoyConStatusDto st = _joyConService.GetStatus();
				if (st?.Pairs != null)
				{
					foreach (JoyConPairDto p in st.Pairs)
					{
						if (p.LeftBatteryPercent >= 0)
						{
							list.Add(new PeripheralBatteryItem
							{
								Id = "joycon:left:" + (p.PairId ?? "default"),
								Name = "Joy-Con (L)",
								Kind = "gamepad",
								Percent = Math.Clamp(p.LeftBatteryPercent, 0, 100),
								LevelText = p.LeftBatteryPercent + "%",
								Source = "joycon",
								IsCharging = false
							});
						}
						if (p.RightBatteryPercent >= 0)
						{
							list.Add(new PeripheralBatteryItem
							{
								Id = "joycon:right:" + (p.PairId ?? "default"),
								Name = "Joy-Con (R)",
								Kind = "gamepad",
								Percent = Math.Clamp(p.RightBatteryPercent, 0, 100),
								LevelText = p.RightBatteryPercent + "%",
								Source = "joycon",
								IsCharging = false
							});
						}
					}
				}
			}
			catch
			{
			}
			return list;
		});
	}

	private void TriggerScreenshotFromJoyCon()
	{
		try
		{
			string text = HandheldToolboxService.CaptureFullScreenSilent();
			RaiseNotice(string.IsNullOrWhiteSpace(text) ? "已全屏截图保存" : text);
		}
		catch
		{
		}
	}

	private (bool IsGameRunning, string ExeName) ProbeActiveGameForJoyCon()
	{
		string text = string.Empty;
		try
		{
			nint num = Win32Interop.NativeGetForegroundWindow();
			if (num != 0)
			{
				Win32Interop.NativeGetWindowThreadProcessId(num, out var processIdResult);
				if (processIdResult > 4)
				{
					using Process process = Process.GetProcessById((int)processIdResult);
					string text2 = process.ProcessName ?? string.Empty;
					if (!string.IsNullOrWhiteSpace(text2))
					{
						text = (text2.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? text2 : (text2 + ".exe"));
					}
				}
			}
		}
		catch
		{
		}
		try
		{
			GameEntry? activeRuntimeGame = _activeRuntimeGame;
			if (activeRuntimeGame != null)
			{
				string text3 = (string.IsNullOrWhiteSpace(activeRuntimeGame.MainExecutablePath) ? (activeRuntimeGame.Title ?? string.Empty) : Path.GetFileName(activeRuntimeGame.MainExecutablePath));
				return (IsGameRunning: (!string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(text3) && string.Equals(text, text3, StringComparison.OrdinalIgnoreCase)) || string.IsNullOrWhiteSpace(text), ExeName: string.IsNullOrWhiteSpace(text) ? text3 : text);
			}
		}
		catch
		{
		}
		return (IsGameRunning: false, ExeName: text);
	}

	private object HandleGetJoyConStatus()
	{
		return new
		{
			ok = true,
			joyConStatus = _joyConService.GetStatus()
		};
	}

	private object HandleScanJoyCons()
	{
		List<JoyConDeviceDto> devices = _joyConService.ScanDevices();
		return new
		{
			ok = true,
			devices = devices,
			joyConStatus = _joyConService.GetStatus()
		};
	}

	private object HandlePairJoyCon(JsonElement payload)
	{
		JsonElement value;
		string leftId = ((payload.TryGetProperty("leftId", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? string.Empty) : string.Empty);
		JsonElement value2;
		string rightId = ((payload.TryGetProperty("rightId", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? string.Empty) : string.Empty);
		JsonElement value3;
		string modeRaw = ((payload.TryGetProperty("mode", out value3) && value3.ValueKind == JsonValueKind.String) ? (value3.GetString() ?? "combined") : "combined");
		var (flag, message) = _joyConService.Pair(leftId, rightId, modeRaw, out string _);
		if (flag)
		{
			_configState.JoyConPairs = _joyConService.GetPairsSnapshot();
			ScheduleSaveSettings();
			_joyConService.ApplySettings(_configState);
			BroadcastStateSnapshot();
		}
		return new
		{
			ok = flag,
			message = message,
			joyConStatus = _joyConService.GetStatus()
		};
	}

	private object HandleUnpairJoyCon(JsonElement payload)
	{
		JsonElement value;
		string pairId = ((payload.TryGetProperty("pairId", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? string.Empty) : string.Empty);
		var (flag, message) = _joyConService.Unpair(pairId);
		if (flag)
		{
			_configState.JoyConPairs = _joyConService.GetPairsSnapshot();
			ScheduleSaveSettings();
			BroadcastStateSnapshot();
		}
		return new
		{
			ok = flag,
			message = message,
			joyConStatus = _joyConService.GetStatus()
		};
	}

	private object HandleSetJoyConSettings(JsonElement payload)
	{
		if (payload.TryGetProperty("enabled", out var value) && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False))
		{
			_configState.JoyConMergeEnabled = value.GetBoolean();
		}
		if (payload.TryGetProperty("outputProfile", out var value2) && value2.ValueKind == JsonValueKind.String)
		{
			_configState.JoyConOutputProfile = (string.Equals(value2.GetString(), "ds4", StringComparison.OrdinalIgnoreCase) ? "ds4" : "xbox");
		}
		if (payload.TryGetProperty("swapAbxy", out var value3) && (value3.ValueKind == JsonValueKind.True || value3.ValueKind == JsonValueKind.False))
		{
			_configState.JoyConSwapAbxy = value3.GetBoolean();
		}
		if (payload.TryGetProperty("rawGyro", out var value4) && (value4.ValueKind == JsonValueKind.True || value4.ValueKind == JsonValueKind.False))
		{
			_configState.JoyConRawGyro = value4.GetBoolean();
		}
		if (payload.TryGetProperty("rumbleEnabled", out var value5) && (value5.ValueKind == JsonValueKind.True || value5.ValueKind == JsonValueKind.False))
		{
			_configState.JoyConRumbleEnabled = value5.GetBoolean();
		}
		if (payload.TryGetProperty("autoHidHide", out var value6) && (value6.ValueKind == JsonValueKind.True || value6.ValueKind == JsonValueKind.False))
		{
			_configState.JoyConAutoHidHide = value6.GetBoolean();
		}
		if (payload.TryGetProperty("routingMode", out var value7) && value7.ValueKind == JsonValueKind.String)
		{
			string text = value7.GetString() ?? "auto_desktop_mouse";
			AppSettings configState = _configState;
			bool flag = ((text == "gamepad_only" || text == "desktop_mouse_only") ? true : false);
			configState.JoyConRoutingMode = (flag ? text : "auto_desktop_mouse");
		}
		if (payload.TryGetProperty("mouseSensitivity", out var value8) && value8.TryGetInt32(out var value9))
		{
			_configState.JoyConMouseSensitivity = Math.Clamp(value9, 30, 250);
		}
		if (payload.TryGetProperty("mouseDeadzone", out var value10) && value10.TryGetInt32(out var value11))
		{
			_configState.JoyConMouseDeadzone = Math.Clamp(value11, 5, 40);
		}
		if (payload.TryGetProperty("mouseScrollMs", out var value12) && value12.TryGetInt32(out var value13))
		{
			_configState.JoyConMouseScrollMs = Math.Clamp(value13, 40, 300);
		}
		ScheduleSaveSettings();
		_joyConService.ApplySettings(_configState);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			message = "已保存 NS 手柄合并设置",
			joyConStatus = _joyConService.GetStatus()
		};
	}

	private object HandleSetJoyConAppRules(JsonElement payload)
	{
		List<JoyConAppRule> list = new List<JoyConAppRule>();
		if (payload.TryGetProperty("rules", out var value) && value.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement item in value.EnumerateArray())
			{
				JsonElement value2;
				string text = ((item.TryGetProperty("exeName", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? string.Empty).Trim() : string.Empty);
				JsonElement value3;
				string text2 = ((item.TryGetProperty("route", out value3) && value3.ValueKind == JsonValueKind.String) ? (value3.GetString() ?? "auto").Trim().ToLowerInvariant() : "auto");
				if (!string.IsNullOrWhiteSpace(text))
				{
					List<JoyConAppRule> list2 = list;
					JoyConAppRule joyConAppRule = new JoyConAppRule();
					joyConAppRule.ExeName = text;
					JoyConAppRule joyConAppRule2 = joyConAppRule;
					bool flag = ((text2 == "gamepad" || text2 == "mouse") ? true : false);
					joyConAppRule2.Route = (flag ? text2 : "auto");
					list2.Add(joyConAppRule);
				}
			}
		}
		_configState.JoyConAppRules = list.Take(64).ToList();
		ScheduleSaveSettings();
		_joyConService.ApplySettings(_configState);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			message = $"已保存 {_configState.JoyConAppRules.Count} 条程序路由规则",
			joyConStatus = _joyConService.GetStatus()
		};
	}

	private object HandleCalibrateJoyConStick(JsonElement payload)
	{
		JsonElement value;
		string deviceId = ((payload.TryGetProperty("deviceId", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? string.Empty) : string.Empty);
		var (ok, message) = _joyConService.CalibrateStick(deviceId);
		return new
		{
			ok = ok,
			message = message,
			joyConStatus = _joyConService.GetStatus()
		};
	}

	private object HandleTestJoyConRumble(JsonElement payload)
	{
		JsonElement value;
		string side = ((payload.TryGetProperty("side", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? "both") : "both");
		var (ok, message) = _joyConService.TestRumble(side);
		return new { ok, message };
	}

	private object HandleSetJoyConBindings(JsonElement payload)
	{
		JsonElement value;
		string text = ((payload.TryGetProperty("reset", out value) && value.ValueKind == JsonValueKind.String) ? (value.GetString() ?? string.Empty).Trim().ToLowerInvariant() : string.Empty);
		if (text == "desktop")
		{
			_configState.JoyConDesktopBindings = JoyConButtonMappings.CreateDefaultDesktopBindings();
		}
		else if (text == "game")
		{
			_configState.JoyConGameBindings = JoyConButtonMappings.CreateDefaultGameBindings();
		}
		else
		{
			JsonElement value2;
			bool flag = ((payload.TryGetProperty("target", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? "desktop").Trim().ToLowerInvariant() : "desktop") == "game";
			Dictionary<string, string> dictionary = (flag ? JoyConButtonMappings.Normalize(_configState.JoyConGameBindings, isGame: true) : JoyConButtonMappings.Normalize(_configState.JoyConDesktopBindings, isGame: false));
			if (payload.TryGetProperty("bindings", out var value3) && value3.ValueKind == JsonValueKind.Object)
			{
				foreach (JsonProperty item in value3.EnumerateObject())
				{
					if (item.Value.ValueKind == JsonValueKind.String && JoyConButtonMappings.AllPhysicalKeys.Contains<string>(item.Name, StringComparer.OrdinalIgnoreCase))
					{
						string key = item.Name.ToUpperInvariant();
						dictionary[key] = (item.Value.GetString() ?? "none").Trim();
					}
				}
			}
			if (flag)
			{
				_configState.JoyConGameBindings = dictionary;
			}
			else
			{
				_configState.JoyConDesktopBindings = dictionary;
			}
		}
		ScheduleSaveSettings();
		_joyConService.ApplySettings(_configState);
		BroadcastStateSnapshot();
		return new
		{
			ok = true,
			message = ((text == "desktop") ? "已恢复桌面效率布局" : ((text == "game") ? "已恢复游戏默认映射" : "已保存 NS 手柄按键映射")),
			joyConStatus = _joyConService.GetStatus()
		};
	}

	private object HandlePickJoyConRuleExe()
	{
		string picked = string.Empty;
		bool cancelled = true;
		_uiThread.Invoke(delegate
		{
			Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
			{
				Title = "选择要指定路由规则的程序 (.exe)",
				Filter = "可执行程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
				CheckFileExists = true
			};
			if (openFileDialog.ShowDialog().GetValueOrDefault() && !string.IsNullOrWhiteSpace(openFileDialog.FileName))
			{
				picked = Path.GetFileName(openFileDialog.FileName);
				cancelled = false;
			}
		});
		return new
		{
			ok = !cancelled,
			exeName = picked
		};
	}

	private object HandleGetJoyConRunningApps()
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		try
		{
			Process[] processes = Process.GetProcesses();
			foreach (Process process in processes)
			{
				try
				{
					if (process.MainWindowHandle != 0)
					{
						string processName = process.ProcessName;
						if (!string.IsNullOrWhiteSpace(processName) && !string.Equals(processName, "MaxTool", StringComparison.OrdinalIgnoreCase) && !string.Equals(processName, "TextInputHost", StringComparison.OrdinalIgnoreCase) && !string.Equals(processName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
						{
							hashSet.Add(processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName : (processName + ".exe"));
						}
					}
				}
				catch
				{
				}
				finally
				{
					process.Dispose();
				}
			}
		}
		catch
		{
		}
		return new
		{
			ok = true,
			apps = hashSet.OrderBy<string, string>((string x) => x, StringComparer.OrdinalIgnoreCase).ToList()
		};
	}
}
