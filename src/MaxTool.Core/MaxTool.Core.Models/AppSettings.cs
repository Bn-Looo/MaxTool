using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace MaxTool.Core.Models;

public sealed class AppSettings
{
	private Dictionary<string, bool> _losslessScalingFallbackByGame = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	public const int MaxCustomHotkeys = 10;

	private string _noticeStyle = "capsule";

	private string _overlayCustomItemIds = "fps,cpu_usage,cpu_temp,gpu_usage,gpu_temp";

	public Dictionary<string, bool> LosslessScalingFallbackByGame
	{
		get
		{
			return _losslessScalingFallbackByGame;
		}
		set
		{
			Dictionary<string, bool> dictionary = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
			if (value != null)
			{
				foreach (KeyValuePair<string, bool> item in value.Where((KeyValuePair<string, bool> x) => x.Value && !string.IsNullOrWhiteSpace(x.Key) && x.Key.Length <= 256).Take(512))
				{
					dictionary[item.Key] = true;
				}
			}
			_losslessScalingFallbackByGame = dictionary;
		}
	}

	public string ActiveOptiScalerSlot { get; set; } = "OptiScalerNightly";


	public string DefaultPresetId { get; set; } = "strix-halo-quality";


	public string UiTheme { get; set; } = "aurora";


	public string UiLayout { get; set; } = "bento";


	public string UiStyle { get; set; } = "default";


	public string UiMemoryMode { get; set; } = "balanced";


	public string AppStoreDownloadDir { get; set; } = string.Empty;


	public List<CustomStoreApp> CustomStoreApps { get; set; } = new List<CustomStoreApp>();


	public string UiLanguage { get; set; } = "auto";


	public int QamFontScalePercent { get; set; } = 100;


	public int UiFontScalePercent { get; set; } = 100;


	public int UiCardOpacityPercent { get; set; } = 72;


	public int NoticeScalePercent { get; set; } = 100;

	public List<string> DisabledModules { get; set; } = new List<string>();

	public bool OnboardingCompleted { get; set; }

	public string OnboardingDeviceType { get; set; } = string.Empty;


	public string QamNavPosition { get; set; } = "top";


	public int QamWidthDip { get; set; } = 380;


	public string ExperienceMode { get; set; } = "auto";


	public string BackgroundImagePath { get; set; } = string.Empty;


	public string BackgroundImageSourcePath { get; set; } = string.Empty;


	public bool BackgroundImageEnabled { get; set; } = true;


	public bool BackgroundAutoInjectEnabled { get; set; }

	public string AsusGpuMode { get; set; } = "standard";

	public int AsusGpuDynamicBoostWatts { get; set; } = -1;

	public int AsusGpuTempTargetC { get; set; } = -1;

	public int AsusNvmlPowerLimitWatts { get; set; } = -1;

	public int AsusGpuTgpOffsetWatts { get; set; } = -1;

	public string AsusThermalProfile { get; set; } = string.Empty;

	public int AsusGpuClockCapMhz { get; set; }

	public int AsusGpuCoreOffsetMhz { get; set; }

	public int AsusGpuMemOffsetMhz { get; set; }

	public bool AsusAutoStopNvidiaSvc { get; set; }

	public bool AsusStopGpuAppsOnEco { get; set; }

	public bool AsusDisableGpuOnUsbC { get; set; }

	public bool AsusBootSoundEnabled { get; set; } = true;

	public bool AsusHotkeysEnabled { get; set; } = true;

	public bool AsusM123RestoreEnabled { get; set; } = true;

	public string AsusM4Action { get; set; } = "toggle_main";

	public string AsusFnF4Action { get; set; } = "default";

	public string AsusFnF12Action { get; set; } = "default";

	public bool AsusHotkeysForceTakeover { get; set; }

	public bool ForceLandscapeOnStartup { get; set; }

	public string PreferredLandscapeRotation { get; set; } = "auto";

	public uint RememberedLandscapeDmdo { get; set; } = 3u;

	public bool AiApiEnabled { get; set; }

	public string AiApiPermissionLevel { get; set; } = "read_only";

	public int AiApiPort { get; set; } = 28765;

	public string AiApiToken { get; set; } = string.Empty;

	public AppSettings ForUi()
	{
		var copy = (AppSettings)MemberwiseClone();
		copy.AiApiToken = string.Empty;
		return copy;
	}

	public bool StartMinimizedToTray { get; set; } = true;


	public bool LaunchConsoleFullscreen { get; set; }

	public string StartupPresentation { get; set; } = "";


	public HashSet<string> FavoriteGameIds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);


	public Dictionary<string, string> GameCoverMotion { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);


	public Dictionary<string, GameLocalAppShortcut> GameLocalApps { get; set; } = new Dictionary<string, GameLocalAppShortcut>(StringComparer.OrdinalIgnoreCase);


	public bool LaunchAtWindowsStartup { get; set; } = true;


	public bool RunAsAdministrator { get; set; } = true;


	public int InsertHoldDurationMs { get; set; } = 65;


	public string HybridCoreMode { get; set; } = "auto";


	public List<CustomQuickAction> CustomQuickActions { get; set; } = new List<CustomQuickAction>();


	public bool GamepadMouseModeEnabled { get; set; }

	public GamepadKeymapConfig GamepadKeymap { get; set; } = new GamepadKeymapConfig();

	public Dictionary<string, GamePerformanceProfile> PerGameProfiles { get; set; } = new Dictionary<string, GamePerformanceProfile>(StringComparer.OrdinalIgnoreCase);


	public List<string> ExcludedGameIds { get; set; } = new List<string>();


	public string PluginDownloadMirrorPrefix { get; set; } = string.Empty;


	public bool MemoryCleanOnStartup { get; set; }

	public bool BackgroundGovernanceEnabled { get; set; }

	public string BackgroundGovernanceLevel { get; set; } = "narrow";


	public string BackgroundGovernanceMode { get; set; } = "smart";


	public bool BackgroundGovernanceCpuPriority { get; set; } = true;


	public bool BackgroundGovernanceEcoQos { get; set; } = true;


	public bool BackgroundGovernanceTimerSuppression { get; set; } = true;


	public bool BackgroundGovernanceIoPriority { get; set; } = true;


	public bool BackgroundGovernanceMemoryPriority { get; set; } = true;


	public GyroSettings Gyro { get; set; } = new GyroSettings();


	public int FrayxelMultiplier { get; set; } = 2;


	public string FrayxelMode { get; set; } = "balanced";


	public bool FrayxelAdaptiveEnabled { get; set; }

	public int FrayxelTargetFps { get; set; } = 120;


	public string FrayxelGpuLuid { get; set; } = string.Empty;


	public bool FrayxelSmartGuard { get; set; } = true;


	public string FrayxelHotkey { get; set; } = "Ctrl+Alt+F";


	public bool SleepGuardEnabled { get; set; }

	public bool ResumeFanPolicy { get; set; } = true;


	public bool ResumeBatteryLimit { get; set; } = true;


	public bool ResumeDockTuning { get; set; } = true;


	public bool SleepAutoPauseGame { get; set; }

	public bool SleepTimeoutRetryEnabled { get; set; } = true;


	public int SleepTimeoutRetrySeconds { get; set; } = 240;


	public bool SleepStrictSuspendOnly { get; set; } = true;


	public bool SleepDarkWakeAutoResleep { get; set; } = true;


	public bool EgpuAutoDriverEnabled { get; set; }

	public bool NvidiaAutoPauseWhenNoEgpu { get; set; } = true;


	public string EgpuGpuSource { get; set; } = "auto";


	public int EgpuVoltCapMv { get; set; }

	public int EgpuCoreOffsetMhz { get; set; }

	public int EgpuMemOffsetMhz { get; set; }

	public int[] EgpuAnchorVoltages { get; set; } = Array.Empty<int>();

    public string EgpuCurvePoints { get; set; } = string.Empty;


	public bool EgpuApplyEnabled { get; set; }

	public bool EgpuAutoReapplyOnReconnect { get; set; } = true;


	public bool EgpuHasAppliedIntent { get; set; }

	public int EgpuIntentVoltCapMv { get; set; }

	public int EgpuIntentCoreOffsetMhz { get; set; }

	public int EgpuIntentMemOffsetMhz { get; set; }

	public bool EgpuBoundAutoRestoreAccepted { get; set; }

	public string EgpuIntentAdapterIdentity { get; set; } = string.Empty;


	public int[] EgpuVerifiedDeltasKhz { get; set; } = Array.Empty<int>();


	public bool EgpuCustomRestoreBlocked { get; set; }

	public string EgpuIntentOriginalStockFingerprint { get; set; } = string.Empty;


	public int EgpuAutoVoltFloorMv { get; set; } = 810;


	public int EgpuAutoVoltStartMv { get; set; } = 1000;


	public int EgpuAutoVoltStepMv { get; set; } = 15;


	public int EgpuAutoVoltBackoff1Mv { get; set; } = 10;


	public int EgpuAutoVoltBackoff2Mv { get; set; } = 5;


	public int EgpuAutoCoreStepMhz { get; set; } = 50;


	public int EgpuAutoMemStepMhz { get; set; } = 300;


	public int EgpuAutoMemProbeStepMhz { get; set; } = 150;


	public GamepadComboBinding ConsoleGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "BACK", "LB" }
	};


	public GamepadComboBinding QamGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "BACK", "RB" }
	};


	public GamepadComboBinding InsertGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "BACK", "START" }
	};


	public GamepadComboBinding OsdGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "BACK", "Y" }
	};


	public GamepadComboBinding ScreenshotGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "BACK", "X" }
	};


	public GamepadComboBinding TouchImeGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "BACK", "DPAD_LEFT" },
		Enabled = false
	};


	public GamepadComboBinding GamepadImeGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "BACK", "DPAD_RIGHT" },
		Enabled = false
	};


	public GamepadComboBinding TaskMgrGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "BACK", "DPAD_UP" },
		Enabled = false
	};


	public GamepadComboBinding MouseModeGamepadCombo { get; set; } = new GamepadComboBinding();


	public GamepadComboBinding WheelGamepadCombo { get; set; } = new GamepadComboBinding
	{
		Buttons = new List<string> { "LB", "RB" },
		Enabled = true
	};


	public bool GlobalWheelEnabled { get; set; }

	public int GlobalWheelSliceCount { get; set; } = 8;


	public int GlobalWheelPosXPermille { get; set; } = 500;


	public int GlobalWheelPosYPermille { get; set; } = 500;


	public List<string> GlobalWheelSlots { get; set; } = new List<string> { "qam", "console", "osd", "screenshot", "tdp_up", "tdp_down", "insert", "memory_clean" };


	public bool GlobalTouchpadEnabled { get; set; }

	public string GlobalVirtualGamepadLayout { get; set; } = "full";


	public string GlobalTouchpadLeftMode { get; set; } = "dpad";


	public string GlobalTouchpadRightMode { get; set; } = "rstick";


	public bool GlobalVpadHapticsEnabled { get; set; } = true;


	public string GlobalVpadHapticsStrength { get; set; } = "standard";


	public string GlobalVpadGyroMode { get; set; } = "off";


	public int GlobalTouchpadWidthPercent { get; set; } = 18;


	public int GlobalTouchpadOpacityPercent { get; set; } = 52;


	public bool VirtualControllerEnabled { get; set; }

	public string VirtualControllerProfile { get; set; } = "ps4";


	public bool VirtualControllerSwapAbxy { get; set; }

	public bool VirtualControllerRawGyro { get; set; } = true;


	public string VirtualControllerTouchpadCombo { get; set; } = "back_start";


	public bool VirtualControllerRumblePassthrough { get; set; } = true;


	public bool VirtualControllerAutoHidHide { get; set; } = true;


	public bool VirtualControllerBackKeysToDs4Touchpad { get; set; }

	public bool JoyConMergeEnabled { get; set; }

	public string JoyConOutputProfile { get; set; } = "xbox";


	public bool JoyConSwapAbxy { get; set; }

	public bool JoyConRawGyro { get; set; } = true;


	public bool JoyConRumbleEnabled { get; set; } = true;


	public bool JoyConAutoHidHide { get; set; } = true;


	public string JoyConRoutingMode { get; set; } = "auto_desktop_mouse";


	public int JoyConMouseSensitivity { get; set; } = 100;


	public int JoyConMouseDeadzone { get; set; } = 17;


	public int JoyConMouseScrollMs { get; set; } = 110;


	public Dictionary<string, string> JoyConDesktopBindings { get; set; } = new Dictionary<string, string>();


	public Dictionary<string, string> JoyConGameBindings { get; set; } = new Dictionary<string, string>();


	public List<JoyConPairConfig> JoyConPairs { get; set; } = new List<JoyConPairConfig>();


	public List<JoyConAppRule> JoyConAppRules { get; set; } = new List<JoyConAppRule>();


	public bool CoreParkingEnabled { get; set; }

	public string CoreParkingPreset { get; set; } = "all";
    public string CoreParkingAcPreset { get; set; } = "";
    public string CoreParkingDcPreset { get; set; } = "";


	public int CoreParkingAcMaxCores { get; set; }

	public int CoreParkingDcMaxCores { get; set; }

	public int CoreParkingAcMaxPCores { get; set; }

	public int CoreParkingAcMaxECores { get; set; }

	public int CoreParkingDcMaxPCores { get; set; }

	public int CoreParkingDcMaxECores { get; set; }

	public bool UndervoltEnabled { get; set; }

	public bool UndervoltApplyOnBoot { get; set; }

	public bool UndervoltBootPolicyChosen { get; set; }

	public bool UndervoltAllowExtendedRange { get; set; }

	public int UndervoltAmdAllCoreCo { get; set; }

	public List<int> UndervoltAmdPerCoreCo { get; set; } = new List<int>();


	public int UndervoltIntelCoreMv { get; set; }

	public int UndervoltIntelCacheMv { get; set; }

	public int UndervoltIntelIgpuMv { get; set; }

	public string UndervoltFingerprintKey { get; set; } = string.Empty;


	public int UiZoomPercent { get; set; } = 100;


	public double ConsoleWindowWidth { get; set; }

	public double ConsoleWindowHeight { get; set; }

	public bool ConsoleWindowMaximized { get; set; }

	public HotkeyBinding QamHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 79u,
		DisplayText = "Ctrl + Alt + O"
	};


	public HotkeyBinding WheelHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 87u,
		DisplayText = "Ctrl + Alt + W"
	};


	public HotkeyBinding InsertHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 73u,
		DisplayText = "Ctrl + Alt + I"
	};


	public HotkeyBinding ConsoleHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 6u,
		VirtualKey = 79u,
		DisplayText = "Ctrl + Shift + O"
	};


	public HotkeyBinding OsdHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 77u,
		DisplayText = "Ctrl + Alt + M"
	};


	public HotkeyBinding MonitorHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 0u,
		VirtualKey = 0u,
		DisplayText = string.Empty
	};


	public HotkeyBinding TdpUpHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 38u,
		DisplayText = "Ctrl + Alt + ↑"
	};


	public HotkeyBinding TdpDownHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 40u,
		DisplayText = "Ctrl + Alt + ↓"
	};


	public HotkeyBinding RsrHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 82u,
		DisplayText = "Ctrl + Alt + R",
		Enabled = false
	};


	public HotkeyBinding ScreenshotHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 83u,
		DisplayText = "Ctrl + Alt + S",
		Enabled = false
	};


	public HotkeyBinding TouchImeHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 75u,
		DisplayText = "Ctrl + Alt + K",
		Enabled = false
	};


	public HotkeyBinding GamepadImeHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 71u,
		DisplayText = "Ctrl + Alt + G",
		Enabled = false
	};


	public HotkeyBinding TaskMgrHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 3u,
		VirtualKey = 84u,
		DisplayText = "Ctrl + Alt + T",
		Enabled = false
	};


	public HotkeyBinding LaunchAppHotkey { get; set; } = new HotkeyBinding
	{
		Modifiers = 0u,
		VirtualKey = 0u,
		DisplayText = string.Empty
	};


	public string LaunchAppPath { get; set; } = string.Empty;


	public List<CustomHotkeyBinding> CustomHotkeys { get; set; } = new List<CustomHotkeyBinding>();


	public int HotkeyTdpStepWatts { get; set; } = 5;


	public int HotkeyTdpDownStepWatts { get; set; }

	public bool RoundedCornerEnabled { get; set; }

	public int RoundedCornerRadius { get; set; } = 90;


	public string RoundedCornerInk { get; set; } = "dark";


	public bool NoticePowerChangeEnabled { get; set; } = true;


	public bool NoticeCapsLockEnabled { get; set; } = true;


	public bool NoticeBatteryLowEnabled { get; set; } = true;


	public int NoticeBatteryLowPercent { get; set; } = 20;


	public int NoticeDurationMs { get; set; } = 2000;


	public string NoticePosition { get; set; } = "bottom-center";


	public string NoticeStyle
	{
		get
		{
			return _noticeStyle;
		}
		set
		{
			_noticeStyle = NoticeStyleCatalog.Normalize(value);
		}
	}

	public bool InterceptPhysicalOskButton { get; set; } = true;


	public bool InterceptPhysicalMenuButton { get; set; } = true;


	public bool InterceptGuideMenuButton { get; set; }

	public int GuideMenuButtonSchemaVersion { get; set; } = 1;


	public bool AutoCheckUpdatesOnStartup { get; set; } = true;


	public string PreferredOskMode { get; set; } = "tabtip";


	public bool EnableBackButtonHotkeys { get; set; }

	public int BackButtonHotkeysSchemaVersion { get; set; } = 1;


	public bool MuteGameGamepadInOverlay { get; set; } = true;


	public bool GamePerformanceRecordingEnabled { get; set; }

	public int OverlayLevel { get; set; }

	public string OverlayPosition { get; set; } = "top-center";


	public double OverlayOpacity { get; set; } = 0.86;


	public double OverlayBgOpacity { get; set; } = 0.86;


	public string OverlayBgColor { get; set; } = string.Empty;


	public string OverlayRenderer { get; set; } = "native";


	public int RtssFpsLimit { get; set; }

	public string OverlayCustomItemIds
	{
		get
		{
			return _overlayCustomItemIds;
		}
		set
		{
			_overlayCustomItemIds = NormalizeOverlayItems(value);
		}
	}

	public string OverlayTextColor { get; set; } = "#F2F6FC";


	public string OverlayColorMode { get; set; } = "single";


	public Dictionary<string, string> OverlayItemColors { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);


	public Dictionary<string, string> OverlayItemLabels { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);


	public bool OverlayTextShadow { get; set; }

	public double OverlayTextScale { get; set; } = 1.0;


	public string OverlaySeparator { get; set; } = "pipe";


	public string OverlayFontFamily { get; set; } = "default";


	public int TdpPresetSilent { get; set; } = 18;


	public int TdpPresetBalanced { get; set; } = 40;


	public int TdpPresetTurbo { get; set; } = 80;


	public List<int> CustomTdpPresets { get; set; }

	public int CurrentTdpWatts { get; set; }

	public bool FlatPowerLock { get; set; }

	public bool PowerControlEnabled { get; set; }

	public bool UnlockThreeStagePower { get; set; }

	public bool BatteryChargeLimitEnabled { get; set; }

	public int BatteryChargeLimitPercent { get; set; }

	public bool SmartFpsTdpEnabled { get; set; }

	public int SmartFpsTargetFps { get; set; }

	public int SmartFpsMinWatts { get; set; }

	public int SmartFpsMaxWatts { get; set; }

	public int SlowPptWatts { get; set; }

	public int FastPptWatts { get; set; }

	public bool PowerLinkageEnabled { get; set; }

	public int BatteryTdpWatts { get; set; }

	public int AcTdpWatts { get; set; }

	public bool? LastAcOnlineState { get; set; }

	public int CpuMaxFreqMhz { get; set; }

	public bool CpuFrequencyOptimizationEnabled { get; set; }

	public int CpuFreqAcMhz { get; set; }

	public int CpuFreqDcMhz { get; set; }

	public bool CpuFreqAutoAc { get; set; }

	public bool CpuFreqAutoDc { get; set; }

	public int CpuFreqCeilingMhz { get; set; }

	public int CpuEppIndex { get; set; }

	public string FanMode { get; set; }

	public int ManualFanPercent { get; set; }

	public int FanRiseDelaySeconds { get; set; }

	public string ActiveFanCurveId { get; set; }

	public List<FanCurveProfile> FanCurves { get; set; }

	public bool ExternalFanControl { get; set; }

	public string ExternalFanMode { get; set; }

	public int ExternalFanPercent { get; set; }

	public string IgpuClockMode { get; set; }

	public int IgpuFixedClockMhz { get; set; }

	public int IgpuFloatMinMhz { get; set; }

	public int IgpuFloatMaxMhz { get; set; }

	public bool IgpuAutoTableEnabled { get; set; }

	public bool AudioHapticsEnabled { get; set; }

	public int AudioHapticsIntensity { get; set; }

	public int AudioHapticsLowMinHz { get; set; }

	public int AudioHapticsLowMaxHz { get; set; }

	public int AudioHapticsHighMinHz { get; set; }

	public int AudioHapticsHighMaxHz { get; set; }

	public string SteadyEcoMode { get; set; }

	public bool SteadyEcoCpuEnabled { get; set; }

	public bool SteadyEcoBackgroundEnabled { get; set; }

	public bool SteadyEcoPeripheralEnabled { get; set; }

	public int SteadyEcoCpuEpp { get; set; }

	public AppSettings()
		: this(existingDocument: false)
	{
	}

	internal AppSettings(bool existingDocument)
	{
		int num = 7;
		List<int> list = new List<int>(num);
		CollectionsMarshal.SetCount(list, num);
		Span<int> span = CollectionsMarshal.AsSpan(list);
		int num2 = 0;
		span[num2] = 10;
		num2++;
		span[num2] = 15;
		num2++;
		span[num2] = 20;
		num2++;
		span[num2] = 25;
		num2++;
		span[num2] = 30;
		num2++;
		span[num2] = 45;
		num2++;
		span[num2] = 60;
		num2++;
		CustomTdpPresets = list;
		CurrentTdpWatts = 40;
		PowerControlEnabled = true;
		BatteryChargeLimitPercent = 80;
		SmartFpsTargetFps = 60;
		SmartFpsMinWatts = 10;
		SmartFpsMaxWatts = 45;
		SlowPptWatts = 45;
		FastPptWatts = 50;
		BatteryTdpWatts = 25;
		AcTdpWatts = 55;
		CpuFrequencyOptimizationEnabled = true;
		CpuFreqDcMhz = 4000;
		CpuFreqAutoAc = true;
		CpuFreqAutoDc = true;
		CpuEppIndex = 50;
		FanMode = "auto";
		ManualFanPercent = 55;
		ActiveFanCurveId = "linear_60";
		FanCurves = FanCurveEvaluator.CreateDefaultCurves();
		ExternalFanMode = "off";
		ExternalFanPercent = 50;
		IgpuClockMode = "auto";
		IgpuFloatMinMhz = 1000;
		IgpuFloatMaxMhz = 2600;
		AudioHapticsIntensity = 55;
		AudioHapticsLowMinHz = 20;
		AudioHapticsLowMaxHz = 100;
		AudioHapticsHighMinHz = 100;
		AudioHapticsHighMaxHz = 350;
		SteadyEcoMode = "off";
		SteadyEcoCpuEnabled = true;
		SteadyEcoBackgroundEnabled = true;
		SteadyEcoPeripheralEnabled = true;
		SteadyEcoCpuEpp = 70;
		if (!existingDocument)
		{
			LaunchAtWindowsStartup = (StartMinimizedToTray = (AutoCheckUpdatesOnStartup = false));
			CpuFrequencyOptimizationEnabled = (CpuFreqAutoAc = (CpuFreqAutoDc = false));
			SteadyEcoCpuEnabled = (SteadyEcoBackgroundEnabled = (SteadyEcoPeripheralEnabled = false));
			SleepStrictSuspendOnly = (SleepDarkWakeAutoResleep = (SleepTimeoutRetryEnabled = false));
			ResumeBatteryLimit = (ResumeDockTuning = (SleepAutoPauseGame = false));
			NvidiaAutoPauseWhenNoEgpu = (EgpuAutoReapplyOnReconnect = false);
			InterceptPhysicalOskButton = (InterceptPhysicalMenuButton = false);
			GlobalVpadHapticsEnabled = (VirtualControllerEnabled = (VirtualControllerSwapAbxy = false));
			VirtualControllerRawGyro = (VirtualControllerRumblePassthrough = (VirtualControllerAutoHidHide = false));
			VirtualControllerBackKeysToDs4Touchpad = (NoticeCapsLockEnabled = false);
		}
	}

	public static string NormalizeOverlayItems(string? value)
	{
		return string.Join(",", (from id in (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
			select id.Equals("ls_fps", StringComparison.OrdinalIgnoreCase) ? "fps" : id).Distinct<string>(StringComparer.OrdinalIgnoreCase));
	}
}

public sealed class CustomStoreApp
{
	public string Id { get; set; } = string.Empty;

	public string Name { get; set; } = string.Empty;

	public string Cat { get; set; } = "tools";

	public string Source { get; set; } = "winget";

	public string WingetId { get; set; } = string.Empty;

	public string Url { get; set; } = string.Empty;

	public string Desc { get; set; } = string.Empty;

	public string Version { get; set; } = "自定义";

	public string Size { get; set; } = "按源获取";
}
