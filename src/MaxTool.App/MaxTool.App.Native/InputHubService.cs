using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;
using MaxTool.Core.Config;
using MaxTool.Core.Models;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed class InputHubService : IDisposable
{
	public const int HotkeyQamId = 20737;

	public const int HotkeyInsertId = 20738;

	public const int HotkeyConsoleId = 20739;

	public const int HotkeyOsdId = 20740;

	public const int HotkeyPaddleQamF13Id = 20753;

	public const int HotkeyPaddleOsdF14Id = 20754;

	public const int HotkeyPaddleInsF15Id = 20755;

	public const int HotkeyPaddleConsoleF16Id = 20756;

	public const int HotkeyTdpUpId = 20741;

	public const int HotkeyTdpDownId = 20742;

	public const int HotkeyLaunchAppId = 20743;

	public const int HotkeyRsrId = 20744;

	public const int HotkeyScreenshotId = 20745;

	public const int HotkeyMonitorId = 20746;

	private const int HotkeyTouchRecoveryId = 20747;

	public const int HotkeyWheelId = 20748;

	public const int HotkeyTouchImeId = 20749;

	public const int HotkeyGamepadImeId = 20750;

	public const int HotkeyTaskMgrId = 20751;

	public const int HotkeyCustomBaseId = 20992;

	private readonly List<HotkeyRegistrationResult> _hotkeyResults = new List<HotkeyRegistrationResult>();

	private readonly Dictionary<string, (uint Mods, uint Vk)> _effectiveBindings = new Dictionary<string, (uint, uint)>(StringComparer.Ordinal);

	private uint _effectiveQamMods;

	private uint _effectiveQamVk;

	private string? _lastRegisteredHotkeySig;

	private const short StickThreshold = 18000;

	private const short MouseStickDeadzone = 7849;

	private const int InitialRepeatMs = 260;

	private const int RepeatIntervalMs = 95;

	private const int OsdComboHoldMs = 500;

	private readonly CancellationTokenSource _cts = new CancellationTokenSource();

	private readonly Dictionary<string, DateTime> _directionRepeatAt = new Dictionary<string, DateTime>();

	private readonly Dictionary<int, long> _lastHotkeyTickMs = new Dictionary<int, long>();

	private AppSettings _settings;
	private readonly object _mappedOutputGate = new();
	private volatile bool _gamepadModuleDisabled;
	private bool _restoreNavigationOnNeutral;

	public void SetGamepadModuleDisabled(bool disabled)
	{
		lock (_mappedOutputGate)
		{
			if (_gamepadModuleDisabled == disabled) return;
			_gamepadModuleDisabled = disabled;
			_restoreNavigationOnNeutral = true;
			ReleaseHeldMouseButtons();
			ReleaseAllKeymapInputs();
		}
	}


	private HashSet<ushort>? _assignedBackButtonFnHidCodes;

	private nint _hotkeyWindowHwnd;

	private HwndSource? _hwndSource;

	private XInputButtons _prevButtons;

	private bool _consoleComboArmed = true;

	private bool _qamComboArmed = true;

	private bool _insertComboArmed = true;

	private bool _osdComboArmed = true;

	private bool _screenshotComboArmed = true;

	private bool _touchImeComboArmed = true;

	private bool _gamepadImeComboArmed = true;

	private bool _taskMgrComboArmed = true;

	private long _osdComboHoldSinceMs;

	private bool _osdComboFired;

	private bool _mouseComboArmed = true;

	private bool _wheelHoldActive;

	private bool _wheelCancelLatched;

	private double _wheelLastX;

	private double _wheelLastY;

	private volatile bool _suppressNavigationUntilRelease;

	private readonly object _ordinaryComboGate = new object();

	private string? _ordinaryComboRecordingId;

	private bool _recordingGamepadCombo;

	private bool _recordGamepadWaitRelease;

	private uint _recordedMask;

	private volatile bool _recordingBackButtonGamepad;

	private volatile bool _recordBackWaitRelease;

	private readonly HashSet<ushort> _recordedBackButtonCodes = new HashSet<ushort>();

	private readonly object _recordBackKbLock = new object();

	private readonly HashSet<ushort> _recordedBackKbHeld = new HashSet<ushort>();

	private readonly List<ushort> _recordedBackKbBurst = new List<ushort>();

	private long _recordedBackKbLastDownMs;

	private volatile bool _recordingGyroTrigger;

	private volatile bool _learningQamKey;

	private long _lastLearnCaptureTickMs;

	private volatile string? _activeUiTarget;

	private volatile bool _gamepadMouseModeEnabled;

	private volatile GamepadInputSnapshot _latestGamepadSnapshot = GamepadInputSnapshot.Empty;

	private bool _mouseLeftHeld;

	private bool _mouseRightHeld;

	private readonly object _keymapGate = new object();

	private readonly HashSet<ushort> _keymapHeldVks = new HashSet<ushort>();

	private readonly HashSet<string> _keymapHeldMouse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _keymapActiveStickDirs = new HashSet<string>(StringComparer.Ordinal);

	private double _keymapMouseCarryX;

	private double _keymapMouseCarryY;

	private double _keymapWheelCarry;

	private long _keymapBtnWheelNextMs;

	private double _mouseCarryX;

	private double _mouseCarryY;

	private double _wheelCarry;

	private Dispatcher? _uiDispatcher;

	private readonly object _keyboardHookLifecycleLock = new object();

	private Thread? _keyboardHookThread;

	private uint _keyboardHookNativeThreadId;

	private volatile bool _keyboardHookStopRequested;

	private bool _powerEventsSubscribed;

	private nint _keyboardHook;

	private Win32Interop.KeyboardHookCallback? _keyboardHookProc;

	private readonly PhysicalOskChordTracker _oskChordTracker = new PhysicalOskChordTracker(4000L);

	private readonly OskRawFallbackGuard _oskRawFallbackGuard = new OskRawFallbackGuard(150L, 600L, 650L, 400L, 2500L);

	private long _lastKeyboardHookHitTickMs;

	private long _keyboardHookHitCount;

	private int _lastKeyboardHookError;

	private static volatile bool _keyboardLockActive;

	private static volatile bool _hookCtrlDown;

	private static volatile bool _hookAltDown;

	private int _hookWatchdogPending;

	private int _rawOskWatchPending;

	private long _lastOskTriggerTickMs = -1000L;

	private int _oskReleaseDispatchPending;

	private readonly GuideMenuTriggerGuard _guideMenuGuard = new GuideMenuTriggerGuard(450L, 350L);

	private readonly GpdVendorHidMenuListener _vendorHidListener = new GpdVendorHidMenuListener();

	private readonly GpdVendorHidMenuParser _rawHidParser = new GpdVendorHidMenuParser();

	private bool _rawInputRegistered;

	private volatile bool _prevAsyncF13Down;

	private volatile bool _suppressFirmwareGhostF14;

	private volatile bool _suppressFirmwareGhostF15;

	private long _lastPaddleF14TriggerMs;

	private long _lastPaddleF15TriggerMs;

	private long _lastPaddleF16TriggerMs;

	private string? _backRecordToken;

	private readonly object _directionRepeatGate = new object();

	private long _diagnosticConnectionEpoch;

	private bool _touchRecoveryRegistered;

	public const string TouchRecoveryShortcut = "Ctrl+Alt+F10";

	private static readonly object DiagLogGate = new object();

	private const long MaxDiagLogBytes = 524288L;

	private const int KeepDiagTailBytes = 65536;

	private readonly object _inputTestGate = new object();

	private readonly Dictionary<Guid, long> _endedInputTests = new Dictionary<Guid, long>();

	private Guid _inputTestOwner;

	private long _inputTestUntil;

	private bool _waitForTestNeutral;

	private static readonly Dictionary<nint, (uint VendorId, uint ProductId, ushort UsagePage, ushort Usage)> _hidIdentityCache = new Dictionary<nint, (uint, uint, ushort, ushort)>();

	private static readonly object _hidIdentityCacheGate = new object();

	public IReadOnlyList<HotkeyRegistrationResult> HotkeyRegistrationResults
	{
		get
		{
			lock (_hotkeyResults)
			{
				return _hotkeyResults.ToArray();
			}
		}
	}

	public static bool KeyboardLockActive => _keyboardLockActive;

	public bool LastRegisterF13Success { get; private set; }

	public int LastRegisterF13Error { get; private set; }

	public bool IsLearningQamKey => _learningQamKey;

	public int ConnectedControllerCount { get; private set; }

	public bool GamepadMouseModeEnabled
	{
		get
		{
			return _gamepadMouseModeEnabled;
		}
		set
		{
			if (_gamepadMouseModeEnabled != value)
			{
				_gamepadMouseModeEnabled = value;
				if (!value)
				{
					ReleaseHeldMouseButtons();
				}
			}
		}
	}

	public string? ActiveUiTarget
	{
		get
		{
			return _activeUiTarget;
		}
		set
		{
			bool flag = !string.IsNullOrEmpty(_activeUiTarget);
			bool num = !string.IsNullOrEmpty(value);
			_activeUiTarget = value;
			if (num)
			{
				ReleaseHeldMouseButtons();
				ReleaseAllKeymapInputs();
				if (!flag)
				{
					lock (_directionRepeatGate)
					{
						_directionRepeatAt.Clear();
					}
					if (XInputInterop.HasAnyActiveInput(18000, 30))
					{
						_suppressNavigationUntilRelease = true;
					}
				}
			}
			else if (flag)
			{
				lock (_directionRepeatGate)
				{
					_directionRepeatAt.Clear();
				}
				_suppressNavigationUntilRelease = true;
			}
		}
	}

	public bool IsUiActive => !string.IsNullOrEmpty(_activeUiTarget);

	public GamepadInputSnapshot LatestGamepadSnapshot => _latestGamepadSnapshot;

	public bool IsRecordingGyroTrigger
	{
		get
		{
			return _recordingGyroTrigger;
		}
		set
		{
			if (_recordingGyroTrigger != value)
			{
				_recordingGyroTrigger = value;
				if (!value)
				{
					SuppressUntilGamepadRelease();
				}
			}
		}
	}

	private bool IsInputTestActive => Environment.TickCount64 < Volatile.Read(ref _inputTestUntil);

	internal Action? DualImeDisconnected { get; set; }
	internal Func<XInputGamepad, bool>? DualImeGamepadConsumer { get; set; }

	public event Action? KeyboardLockReleased;

	public event Action? ToggleQamRequested;

	public event Action? ToggleConsoleRequested;

	public event Action? SendInsertToGameRequested;

	public event Action<OsdCycleSource>? CycleOsdRequested;

	public event Action? ToggleMonitorOverlayRequested;

	public event Action? ToggleMouseModeRequested;

	public event Action<bool>? ToggleOnScreenKeyboardRequested;

	public event Action<string>? UiGamepadAction;

	public event Action<int>? GamepadCountChanged;

	public event Action<string, List<string>>? GamepadComboRecorded;

	public event Action<string, List<ushort>>? BackButtonGamepadRecorded;

	public event Action<uint, uint>? QamKeyCaptured;

	public event Action? TdpUpRequested;

	public event Action? TdpDownRequested;

	public event Action? LaunchAppRequested;

	public event Action? RsrHotkeyRequested;

	public event Action? ScreenshotRequested;

	public event Action? TouchscreenRecoveryRequested;

	public event Action<int>? CustomHotkeyRequested;

	public event Action<bool>? CapsLockToggled;

	public event Action<bool, double, double, bool>? GlobalWheelStateChanged;

	public event Action? ToggleGlobalWheelRequested;

	public event Action? TouchImeToggleRequested;

	public event Action? GamepadImeToggleRequested;

	public event Action? TaskMgrToggleRequested;

	public (uint Mods, uint Vk)? GetEffectiveBinding(string action)
	{
		lock (_hotkeyResults)
		{
			(uint, uint) value;
			return _effectiveBindings.TryGetValue(action, out value) ? new(uint, uint)?(value) : null;
		}
	}

	public void SuppressUntilGamepadRelease()
	{
		_suppressNavigationUntilRelease = true;
		lock (_directionRepeatGate)
		{
			_directionRepeatAt.Clear();
		}
	}

	public InputHubService(AppSettings settings)
	{
		_settings = settings;
		_gamepadModuleDisabled = settings.DisabledModules?.Contains("gamepad", StringComparer.OrdinalIgnoreCase) == true;
		_gamepadMouseModeEnabled = settings.GamepadMouseModeEnabled;
		_vendorHidListener.MenuButtonPressed += OnVendorHidMenuButtonPressed;
	}

	private long _vendorModePulseUntilTick;

	public bool IsVendorModeKeyActive => IsAsyncDown(124) || Environment.TickCount64 <= Volatile.Read(ref _vendorModePulseUntilTick);

	private void PulseVendorModeKey()
	{
		Volatile.Write(ref _vendorModePulseUntilTick, Environment.TickCount64 + 220L);
	}

	private bool HasAnyEnabledComboWithMask(uint requiredBit)
	{
		if (requiredBit == 0)
		{
			return false;
		}
		bool Has(GamepadComboBinding? b, bool requireEnabled = true)
		{
			return b != null && (!requireEnabled || b.Enabled) && (XInputInterop.CombineExtendedMask(b.Buttons) & requiredBit) != 0;
		}
		return Has(_settings.ConsoleGamepadCombo)
			|| Has(_settings.QamGamepadCombo)
			|| Has(_settings.InsertGamepadCombo)
			|| Has(_settings.OsdGamepadCombo)
			|| Has(_settings.ScreenshotGamepadCombo)
			|| Has(_settings.TouchImeGamepadCombo)
			|| Has(_settings.GamepadImeGamepadCombo)
			|| Has(_settings.TaskMgrGamepadCombo)
			|| Has(_settings.MouseModeGamepadCombo, requireEnabled: false)
			|| (_settings.GlobalWheelEnabled && Has(_settings.WheelGamepadCombo, requireEnabled: false));
	}

	private void OnVendorHidMenuButtonPressed()
	{
		if (_recordingGamepadCombo || HasAnyEnabledComboWithMask(XInputInterop.ExtendedModeKeyMask))
		{
			PulseVendorModeKey();
			return;
		}
		if (!_settings.InterceptPhysicalMenuButton || _learningQamKey)
		{
			return;
		}
		long tickCount = Environment.TickCount64;
		if (!IsInputTestActive && _guideMenuGuard.TryClaimQamMenuToggle(tickCount))
		{
			Task.Run(delegate
			{
				this.ToggleQamRequested?.Invoke();
			});
		}
	}

	public void UpdateSettings(AppSettings settings)
	{
		_settings = settings;
		SetGamepadModuleDisabled(settings.DisabledModules?.Contains("gamepad", StringComparer.OrdinalIgnoreCase) == true);
		GamepadMouseModeEnabled = settings.GamepadMouseModeEnabled;
		ReleaseAllKeymapInputs();
		DispatchOnUi(delegate
		{
			RegisterGlobalHotkeys();
		});
	}

	private void DispatchOnUi(Action action)
	{
		Dispatcher? uiDispatcher = _uiDispatcher;
		if (uiDispatcher != null && !uiDispatcher.CheckAccess())
		{
			uiDispatcher.BeginInvoke(action);
		}
		else
		{
			action();
		}
	}

	public void UpdateAssignedBackButtonFnCodes(IEnumerable<ushort>? hidCodes)
	{
		_assignedBackButtonFnHidCodes = ((hidCodes == null) ? null : new HashSet<ushort>(hidCodes));
		DispatchOnUi(delegate
		{
			RegisterGlobalHotkeys();
		});
	}

	public void UpdateFirmwareGhostKeySuppression(bool suppressF14, bool suppressF15)
	{
		_suppressFirmwareGhostF14 = suppressF14;
		_suppressFirmwareGhostF15 = suppressF15;
	}

	public void BeginRecordGamepadCombo(string recordingId)
	{
		lock (_ordinaryComboGate)
		{
			_ordinaryComboRecordingId = recordingId;
			_recordedMask = 0u;
			_recordGamepadWaitRelease = true;
			_recordingGamepadCombo = true;
		}
	}

	public void CancelRecordGamepadCombo(string recordingId)
	{
		lock (_ordinaryComboGate)
		{
			if (string.Equals(_ordinaryComboRecordingId, recordingId, StringComparison.Ordinal))
			{
				_ordinaryComboRecordingId = null;
				_recordingGamepadCombo = false;
				_recordGamepadWaitRelease = false;
				_recordedMask = 0u;
			}
		}
	}

	public void BeginRecordBackButtonGamepad(string token)
	{
		lock (_recordBackKbLock)
		{
			_backRecordToken = token;
			_recordedBackButtonCodes.Clear();
			_recordedBackKbHeld.Clear();
			_recordedBackKbBurst.Clear();
			_recordedBackKbLastDownMs = 0L;
			_recordBackWaitRelease = true;
			_recordingBackButtonGamepad = true;
		}
	}

	public bool CancelRecordBackButtonGamepad(string token)
	{
		lock (_recordBackKbLock)
		{
			if (!string.Equals(_backRecordToken, token, StringComparison.Ordinal))
			{
				return false;
			}
			_backRecordToken = null;
			_recordingBackButtonGamepad = false;
			_recordBackWaitRelease = false;
			_recordedBackButtonCodes.Clear();
			_recordedBackKbHeld.Clear();
			_recordedBackKbBurst.Clear();
			_recordedBackKbLastDownMs = 0L;
			return true;
		}
	}

	public void BeginLearnQamKey()
	{
		Interlocked.Exchange(ref _lastLearnCaptureTickMs, 0L);
		_learningQamKey = true;
	}

	public void CancelLearnQamKey()
	{
		_learningQamKey = false;
		_guideMenuGuard.Reset();
	}

	public void Dispose()
	{
		// Reject new keymap outputs first, cancel polling, then release any held keys to avoid post-release re-press races.
		_cts.Cancel();
		_vendorHidListener.MenuButtonPressed -= OnVendorHidMenuButtonPressed;
		_vendorHidListener.Dispose();
		RemoveKeyboardHook();
		UnregisterGlobalHotkeys();
		_hwndSource?.RemoveHook(WndProc);
		ReleaseHeldMouseButtons();
		ReleaseAllKeymapInputs();
		_cts.Dispose();
	}

	public void StartPolling()
	{
		_vendorHidListener.Start();
		Task.Run(() => PollLoopAsync(_cts.Token), _cts.Token);
	}

	private async Task PollLoopAsync(CancellationToken ct)
	{
		try
		{
			while (!ct.IsCancellationRequested)
			{
				try
				{
					PollAsyncF13Edge();
					if (XInputInterop.TryGetCombinedGamepadState(out var combined, out var connectedCount, out var slotMask))
					{
						if (ct.IsCancellationRequested) break;
						if (!HandleConnectedGamepad(combined, connectedCount, slotMask))
						{
							goto IL_00cc;
						}
						await Task.Delay(12, ct).ConfigureAwait(continueOnCapturedContext: false);
						continue;
					}
					HandleGamepadDisconnected();
					goto IL_00cc;
					IL_00cc:
					await Task.Delay(10, ct).ConfigureAwait(continueOnCapturedContext: false);
				}
				catch (OperationCanceledException)
				{
					break;
				}
				catch
				{
					await Task.Delay(50, ct).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
		}
		finally
		{
			ReleaseHeldMouseButtons();
			ReleaseAllKeymapInputs();
		}
	}

	private void PollAsyncF13Edge()
	{
		bool flag = IsAsyncDown(124);
		bool handledByCombo = _recordingGamepadCombo || HasAnyEnabledComboWithMask(XInputInterop.ExtendedModeKeyMask);
		if (flag && !_prevAsyncF13Down && !handledByCombo && _settings.InterceptPhysicalMenuButton && !_learningQamKey)
		{
			long tickCount = Environment.TickCount64;
			if (!IsInputTestActive && _guideMenuGuard.TryClaimQamMenuToggle(tickCount))
			{
				this.ToggleQamRequested?.Invoke();
			}
		}
		_prevAsyncF13Down = flag;
	}

	private void HandleGamepadDisconnected()
	{
		if (ConnectedControllerCount != 0)
		{
			DualImeDisconnected?.Invoke();
			_latestGamepadSnapshot = GamepadInputSnapshot.Empty;
			ConnectedControllerCount = 0;
			_prevButtons = XInputButtons.None;
			_suppressNavigationUntilRelease = false;
			if (_wheelHoldActive)
			{
				_wheelHoldActive = false;
				_wheelCancelLatched = false;
				this.GlobalWheelStateChanged?.Invoke(arg1: false, 0.0, 0.0, arg4: true);
			}
			lock (_directionRepeatGate)
			{
				_directionRepeatAt.Clear();
			}
			ReleaseHeldMouseButtons();
			ReleaseAllKeymapInputs();
			this.GamepadCountChanged?.Invoke(0);
		}
		uint num = ReadLiveBackKeyMask();
		if (!PollBackOnlyRecording(num) && (num != 0 || !_consoleComboArmed || !_qamComboArmed || !_insertComboArmed || !_screenshotComboArmed || !_touchImeComboArmed || !_gamepadImeComboArmed || !_taskMgrComboArmed || !_mouseComboArmed))
		{
			EvaluateExtendedCombos(num, IsUiActive);
		}
	}

	private uint ReadLiveBackKeyMask()
	{
		uint num = 0u;
		if (IsAsyncDown(129))
		{
			num |= 0x10000u;
		}
		if (IsAsyncDown(130))
		{
			num |= 0x20000u;
		}
		if (IsAsyncDown(131))
		{
			num |= 0x40000u;
		}
		if (IsAsyncDown(132))
		{
			num |= 0x80000u;
		}
		if (IsAsyncDown(133))
		{
			num |= 0x100000u;
		}
		if (IsAsyncDown(134))
		{
			num |= 0x200000u;
		}
		if (IsAsyncDown(135))
		{
			num |= 0x400000u;
		}
		if (IsAsyncDown(124) || Environment.TickCount64 <= Volatile.Read(ref _vendorModePulseUntilTick))
		{
			num |= XInputInterop.ExtendedModeKeyMask;
		}
		return num;
	}

	private bool PollBackOnlyRecording(uint extButtons)
	{
		string? text = null;
		List<string>? list = null;
		bool flag = false;
		lock (_ordinaryComboGate)
		{
			if (_recordingGamepadCombo)
			{
				flag = true;
				if (_recordGamepadWaitRelease)
				{
					if (extButtons == 0)
					{
						_recordGamepadWaitRelease = false;
					}
				}
				else if (extButtons != 0)
				{
					_recordedMask |= extButtons;
				}
				else if (_recordedMask != 0)
				{
					list = XInputInterop.ToExtendedButtonNames(_recordedMask);
					text = _ordinaryComboRecordingId;
					_ordinaryComboRecordingId = null;
					_recordingGamepadCombo = false;
					_recordedMask = 0u;
					BlockNavigationUntilRelease();
				}
			}
		}
		if (flag && text != null && list != null)
		{
			this.GamepadComboRecorded?.Invoke(text, list);
		}
		return flag;
	}

	private void EvaluateExtendedCombos(uint extButtons, bool isUiActive)
	{
		GamepadComboBinding consoleGamepadCombo = _settings.ConsoleGamepadCombo;
		uint mask = ((consoleGamepadCombo != null && consoleGamepadCombo.Enabled) ? XInputInterop.CombineExtendedMask(_settings.ConsoleGamepadCombo.Buttons) : 0u);
		if (ProcessCombo(extButtons, mask, ref _consoleComboArmed))
		{
			this.ToggleConsoleRequested?.Invoke();
		}
		uint mask2 = (_settings.QamGamepadCombo.Enabled ? XInputInterop.CombineExtendedMask(_settings.QamGamepadCombo.Buttons) : 0u);
		if (ProcessCombo(extButtons, mask2, ref _qamComboArmed))
		{
			this.ToggleQamRequested?.Invoke();
		}
		uint mask3 = (_settings.InsertGamepadCombo.Enabled ? XInputInterop.CombineExtendedMask(_settings.InsertGamepadCombo.Buttons) : 0u);
		if (ProcessCombo(extButtons, mask3, ref _insertComboArmed, !isUiActive))
		{
			this.SendInsertToGameRequested?.Invoke();
		}
		PollOsdCombo(extButtons);
		uint mask4 = (_settings.ScreenshotGamepadCombo.Enabled ? XInputInterop.CombineExtendedMask(_settings.ScreenshotGamepadCombo.Buttons) : 0u);
		if (ProcessCombo(extButtons, mask4, ref _screenshotComboArmed, !isUiActive))
		{
			Task.Run(delegate
			{
				this.ScreenshotRequested?.Invoke();
			});
		}
		uint maskTouchIme = (_settings.TouchImeGamepadCombo?.Enabled == true ? XInputInterop.CombineExtendedMask(_settings.TouchImeGamepadCombo.Buttons) : 0u);
		if (ProcessCombo(extButtons, maskTouchIme, ref _touchImeComboArmed, eligible: true))
		{
			Task.Run(delegate
			{
				this.TouchImeToggleRequested?.Invoke();
			});
		}
		uint maskGamepadIme = (_settings.GamepadImeGamepadCombo?.Enabled == true ? XInputInterop.CombineExtendedMask(_settings.GamepadImeGamepadCombo.Buttons) : 0u);
		if (ProcessCombo(extButtons, maskGamepadIme, ref _gamepadImeComboArmed, eligible: true))
		{
			Task.Run(delegate
			{
				this.GamepadImeToggleRequested?.Invoke();
			});
		}
		uint maskTaskMgr = (_settings.TaskMgrGamepadCombo?.Enabled == true ? XInputInterop.CombineExtendedMask(_settings.TaskMgrGamepadCombo.Buttons) : 0u);
		if (ProcessCombo(extButtons, maskTaskMgr, ref _taskMgrComboArmed, eligible: true))
		{
			Task.Run(delegate
			{
				this.TaskMgrToggleRequested?.Invoke();
			});
		}
		uint mask5 = XInputInterop.CombineExtendedMask(_settings.MouseModeGamepadCombo.Buttons);
		if (ProcessCombo(extButtons, mask5, ref _mouseComboArmed, !isUiActive))
		{
			this.ToggleMouseModeRequested?.Invoke();
		}
	}

	private bool HandleConnectedGamepad(XInputGamepad gamepad, int count, int mask)
	{
		GamepadInputSnapshot latestGamepadSnapshot = _latestGamepadSnapshot;
		long tickCount = Environment.TickCount64;
		if (!latestGamepadSnapshot.Connected || latestGamepadSnapshot.PhysicalSlotMask != mask || tickCount - latestGamepadSnapshot.SampleTick > 350)
		{
			_diagnosticConnectionEpoch++;
		}
		_latestGamepadSnapshot = new GamepadInputSnapshot(Connected: true, gamepad.wButtons, gamepad.bLeftTrigger, gamepad.bRightTrigger, gamepad.sThumbLX, gamepad.sThumbLY, gamepad.sThumbRX, gamepad.sThumbRY)
		{
			PhysicalSlotMask = mask,
			PhysicalCount = count,
			SampleTick = tickCount,
			ConnectionEpoch = _diagnosticConnectionEpoch
		};
		if (count != ConnectedControllerCount)
		{
			ConnectedControllerCount = count;
			this.GamepadCountChanged?.Invoke(count);
		}
		XInputButtons wButtons = (XInputButtons)gamepad.wButtons;
		if (IsInputTestActive || _waitForTestNeutral)
		{
			bool flag = wButtons == XInputButtons.None && gamepad.bLeftTrigger <= 30 && gamepad.bRightTrigger <= 30 && Math.Abs((int)gamepad.sThumbLX) <= 18000 && Math.Abs((int)gamepad.sThumbLY) <= 18000 && Math.Abs((int)gamepad.sThumbRX) <= 18000 && Math.Abs((int)gamepad.sThumbRY) <= 18000;
			_waitForTestNeutral = IsInputTestActive || !flag;
			_prevButtons = wButtons;
			_guideMenuGuard.Reset();
			_osdComboHoldSinceMs = 0L;
			BlockNavigationUntilRelease();
			ReleaseHeldMouseButtons();
			ReleaseAllKeymapInputs();
			return true;
		}
		if (TrySampleBackButtonRecording(gamepad, wButtons, out var recording) && recording)
		{
			return true;
		}
		uint num = (uint)wButtons | ReadLiveBackKeyMask();
		if (PollBackOnlyRecording(num))
		{
			_prevButtons = wButtons;
			return true;
		}
		PollGuideMenu(gamepad, wButtons);
		if (DualImeGamepadConsumer != null && DualImeGamepadConsumer(gamepad))
		{
			ReleaseHeldMouseButtons();
			ReleaseAllKeymapInputs();
			BlockNavigationUntilRelease();
			_prevButtons = wButtons;
			return true;
		}
		if (!_gamepadModuleDisabled && PollGlobalWheel(gamepad, num))
		{
			ReleaseHeldMouseButtons();
			ReleaseAllKeymapInputs();
			_prevButtons = wButtons;
			return false;
		}
		EvaluateExtendedCombos(num, IsUiActive);
		if (wButtons == XInputButtons.None && gamepad.bLeftTrigger <= 30 && gamepad.bRightTrigger <= 30 && Math.Abs((int)gamepad.sThumbLX) <= 18000 && Math.Abs((int)gamepad.sThumbLY) <= 18000)
		{
			_suppressNavigationUntilRelease = false;
		}
		if (IsUiActive && !_suppressNavigationUntilRelease && !_recordingGyroTrigger)
		{
			ReleaseAllKeymapInputs();
			DispatchUiNavigation(gamepad, wButtons);
		}
		else if (!IsUiActive && !_suppressNavigationUntilRelease && !_recordingGyroTrigger)
		{
			lock (_mappedOutputGate)
			{
			if (_restoreNavigationOnNeutral && wButtons == XInputButtons.None && gamepad.bLeftTrigger <= 30 && gamepad.bRightTrigger <= 30
				&& Math.Abs((int)gamepad.sThumbLX) <= 8000 && Math.Abs((int)gamepad.sThumbLY) <= 8000
				&& Math.Abs((int)gamepad.sThumbRX) <= 8000 && Math.Abs((int)gamepad.sThumbRY) <= 8000)
				_restoreNavigationOnNeutral = false;
			if (_gamepadModuleDisabled || _restoreNavigationOnNeutral) { _prevButtons = wButtons; return false; }
			GamepadKeymapConfig keymap = _settings.GamepadKeymap;
			if (keymap != null && keymap.Enabled)
			{
				ReleaseHeldMouseButtons();
				ProcessGamepadKeymapTick(gamepad, wButtons, keymap);
			}
			else
			{
				ReleaseAllKeymapInputs();
				if (_gamepadMouseModeEnabled)
				{
					ProcessDesktopMouseTick(gamepad, wButtons);
				}
			}
			}
		}
		_prevButtons = wButtons;
		return false;
	}

	private bool TrySampleBackButtonRecording(XInputGamepad gamepad, XInputButtons buttons, out bool recording)
	{
		recording = false;
		List<ushort>? list = null;
		string? text = null;
		lock (_recordBackKbLock)
		{
			if (!_recordingBackButtonGamepad)
			{
				return false;
			}
			recording = true;
			List<ushort> list2 = ExtractV2GamepadCodes(gamepad, buttons);
			if (_recordBackWaitRelease)
			{
				if (list2.Count == 0)
				{
					_recordBackWaitRelease = false;
				}
			}
			else if (list2.Count > 0)
			{
				foreach (ushort item in list2)
				{
					if (_recordedBackButtonCodes.Count < 4)
					{
						_recordedBackButtonCodes.Add(item);
					}
				}
			}
			else if (_recordedBackButtonCodes.Count > 0)
			{
				list = _recordedBackButtonCodes.ToList();
				text = _backRecordToken;
				_backRecordToken = null;
				_recordingBackButtonGamepad = false;
				_recordedBackButtonCodes.Clear();
				BlockNavigationUntilRelease();
			}
		}
		if (list != null && text != null)
		{
			string arg = text;
			this.BackButtonGamepadRecorded?.Invoke(arg, list);
		}
		if (recording)
		{
			_prevButtons = buttons;
		}
		return recording;
	}

	private void PollGuideMenu(XInputGamepad gamepad, XInputButtons buttons)
	{
		if (!_settings.InterceptGuideMenuButton || HasAnyEnabledComboWithMask((uint)XInputButtons.Guide))
		{
			_guideMenuGuard.Reset();
			return;
		}
		bool guideDown = buttons.HasFlag(XInputButtons.Guide);
		bool anyOtherButtonOrTriggerActive = (buttons & (XInputButtons.DPadUp | XInputButtons.DPadDown | XInputButtons.DPadLeft | XInputButtons.DPadRight | XInputButtons.Start | XInputButtons.Back | XInputButtons.LeftThumb | XInputButtons.RightThumb | XInputButtons.LeftShoulder | XInputButtons.RightShoulder | XInputButtons.A | XInputButtons.B | XInputButtons.X | XInputButtons.Y)) != 0 || gamepad.bLeftTrigger > 30 || gamepad.bRightTrigger > 30;
		if (_guideMenuGuard.UpdateGuideState(guideDown, anyOtherButtonOrTriggerActive, Environment.TickCount64))
		{
			BlockNavigationUntilRelease();
			this.ToggleQamRequested?.Invoke();
		}
	}

	private bool ProcessCombo(uint buttons, uint mask, ref bool armed, bool eligible = true)
	{
		if (mask == 0)
		{
			return false;
		}
		if ((buttons & mask) == mask)
		{
			if (!eligible || !armed)
			{
				return false;
			}
			armed = false;
			BlockNavigationUntilRelease();
			return true;
		}
		if ((buttons & mask) == 0)
		{
			armed = true;
		}
		return false;
	}

	private bool PollGlobalWheel(XInputGamepad gamepad, uint buttons)
	{
		GamepadComboBinding wheelGamepadCombo = _settings.WheelGamepadCombo;
		uint num = 0u;
		if (_settings.GlobalWheelEnabled && (wheelGamepadCombo == null || wheelGamepadCombo.Enabled))
		{
			List<string>? list = wheelGamepadCombo?.Buttons;
			if (list != null && list.Count > 0)
			{
				num = XInputInterop.CombineExtendedMask(list);
			}
		}
		if (num == 0)
		{
			if (_wheelHoldActive)
			{
				_wheelHoldActive = false;
				_wheelCancelLatched = false;
				this.GlobalWheelStateChanged?.Invoke(arg1: false, 0.0, 0.0, arg4: true);
			}
			return false;
		}
		if ((buttons & num) == num)
		{
			if ((buttons & 0x2000u) != 0 || IsAsyncDown(27))
			{
				_wheelCancelLatched = true;
			}
			_wheelHoldActive = true;
			BlockNavigationUntilRelease();
			double num2 = (double)gamepad.sThumbLX / 32768.0;
			double num3 = (double)gamepad.sThumbLY / 32768.0;
			double num4 = (double)gamepad.sThumbRX / 32768.0;
			double num5 = (double)gamepad.sThumbRY / 32768.0;
			double num6 = 0.0;
			double num7 = 0.0;
			if (num2 * num2 + num3 * num3 >= 0.06)
			{
				num6 = num2;
				num7 = num3;
			}
			else if (num4 * num4 + num5 * num5 >= 0.06)
			{
				num6 = num4;
				num7 = num5;
			}
			else
			{
				if ((buttons & 8u) != 0)
				{
					num6 += 1.0;
				}
				if ((buttons & 4u) != 0)
				{
					num6 -= 1.0;
				}
				if ((buttons & (true ? 1u : 0u)) != 0)
				{
					num7 += 1.0;
				}
				if ((buttons & 2u) != 0)
				{
					num7 -= 1.0;
				}
			}
			_wheelLastX = num6;
			_wheelLastY = num7;
			this.GlobalWheelStateChanged?.Invoke(arg1: true, num6, num7, _wheelCancelLatched);
			return true;
		}
		if (_wheelHoldActive)
		{
			bool wheelCancelLatched = _wheelCancelLatched;
			_wheelHoldActive = false;
			_wheelCancelLatched = false;
			BlockNavigationUntilRelease();
			this.GlobalWheelStateChanged?.Invoke(arg1: false, _wheelLastX, _wheelLastY, wheelCancelLatched);
			return true;
		}
		return false;
	}

	private void PollOsdCombo(uint buttons)
	{
		uint num = (_settings.OsdGamepadCombo.Enabled ? XInputInterop.CombineExtendedMask(_settings.OsdGamepadCombo.Buttons) : 0u);
		if (num == 0 || IsUiActive)
		{
			return;
		}
		long tickCount = Environment.TickCount64;
		if ((buttons & num) == num)
		{
			if (_osdComboArmed)
			{
				_osdComboArmed = false;
				_osdComboHoldSinceMs = tickCount;
				_osdComboFired = false;
			}
			else if (!_osdComboFired && _osdComboHoldSinceMs > 0 && tickCount - _osdComboHoldSinceMs >= 500)
			{
				_osdComboFired = true;
				BlockNavigationUntilRelease();
				this.CycleOsdRequested?.Invoke(OsdCycleSource.GamepadCombo);
			}
		}
		else if ((buttons & num) == 0)
		{
			_osdComboArmed = true;
			_osdComboHoldSinceMs = 0L;
			_osdComboFired = false;
		}
	}

	private void BlockNavigationUntilRelease()
	{
		_suppressNavigationUntilRelease = true;
		lock (_directionRepeatGate)
		{
			_directionRepeatAt.Clear();
		}
	}

	private void DispatchUiNavigation(XInputGamepad gamepad, XInputButtons buttons)
	{
		XInputButtons newlyPressed = (XInputButtons)((uint)buttons & (uint)(ushort)(~(uint)_prevButtons));
		DispatchButtonAction(newlyPressed, XInputButtons.A, "A");
		DispatchButtonAction(newlyPressed, XInputButtons.B, "B");
		DispatchButtonAction(newlyPressed, XInputButtons.X, "X");
		DispatchButtonAction(newlyPressed, XInputButtons.Y, "Y");
		DispatchButtonAction(newlyPressed, XInputButtons.LeftShoulder, "LB");
		DispatchButtonAction(newlyPressed, XInputButtons.RightShoulder, "RB");
		DispatchButtonAction(newlyPressed, XInputButtons.Start, "START");
		DateTime utcNow = DateTime.UtcNow;
		HandleDirectionalRepeat("UP", buttons.HasFlag(XInputButtons.DPadUp) || gamepad.sThumbLY > 18000, _prevButtons.HasFlag(XInputButtons.DPadUp), utcNow);
		HandleDirectionalRepeat("DOWN", buttons.HasFlag(XInputButtons.DPadDown) || gamepad.sThumbLY < -18000, _prevButtons.HasFlag(XInputButtons.DPadDown), utcNow);
		HandleDirectionalRepeat("LEFT", buttons.HasFlag(XInputButtons.DPadLeft) || gamepad.sThumbLX < -18000, _prevButtons.HasFlag(XInputButtons.DPadLeft), utcNow);
		HandleDirectionalRepeat("RIGHT", buttons.HasFlag(XInputButtons.DPadRight) || gamepad.sThumbLX > 18000, _prevButtons.HasFlag(XInputButtons.DPadRight), utcNow);
	}

	internal static bool IsValidGlobalComboMask(XInputButtons mask)
	{
		return GamepadComboRule.IsGlobalCombo((ushort)mask);
	}

	private static List<ushort> ExtractV2GamepadCodes(XInputGamepad gp, XInputButtons buttons)
	{
		List<ushort> codes = new List<ushort>();
		AddIf(32768, XInputButtons.DPadUp);
		AddIf(32769, XInputButtons.DPadDown);
		AddIf(32770, XInputButtons.DPadLeft);
		AddIf(32771, XInputButtons.DPadRight);
		AddIf(32772, XInputButtons.Start);
		AddIf(32773, XInputButtons.Back);
		AddIf(32775, XInputButtons.A);
		AddIf(32776, XInputButtons.B);
		AddIf(32777, XInputButtons.X);
		AddIf(32778, XInputButtons.Y);
		AddIf(32779, XInputButtons.LeftShoulder);
		AddIf(32780, XInputButtons.RightShoulder);
		if (gp.bLeftTrigger > 65)
		{
			codes.Add(32781);
		}
		if (gp.bRightTrigger > 65)
		{
			codes.Add(32782);
		}
		AddIf(32783, XInputButtons.LeftThumb);
		AddIf(32784, XInputButtons.RightThumb);
		return codes;
		void AddIf(ushort code, XInputButtons flag)
		{
			if (buttons.HasFlag(flag))
			{
				codes.Add(code);
			}
		}
	}

	private void DispatchButtonAction(XInputButtons newlyPressed, XInputButtons flag, string actionName)
	{
		if (newlyPressed.HasFlag(flag))
		{
			this.UiGamepadAction?.Invoke(actionName);
		}
	}

	private void HandleDirectionalRepeat(string direction, bool isHeld, bool wasDpadHeld, DateTime now)
	{
		bool flag = false;
		lock (_directionRepeatGate)
		{
			if (!isHeld)
			{
				_directionRepeatAt.Remove(direction);
				return;
			}
			if (!_directionRepeatAt.TryGetValue(direction, out var value))
			{
				_directionRepeatAt[direction] = now.AddMilliseconds(260.0);
				flag = true;
			}
			else if (now >= value || (!wasDpadHeld && value > now.AddMilliseconds(260.0)))
			{
				_directionRepeatAt[direction] = now.AddMilliseconds(95.0);
				flag = true;
			}
		}
		if (flag)
		{
			this.UiGamepadAction?.Invoke(direction);
		}
	}

	private void ProcessDesktopMouseTick(XInputGamepad gp, XInputButtons buttons)
	{
		double num = ((gp.bLeftTrigger > 120) ? 0.35 : 1.0);
		double num2 = NormalizeMouseAxis(gp.sThumbLX);
		double num3 = NormalizeMouseAxis(gp.sThumbLY);
		if (num2 != 0.0 || num3 != 0.0)
		{
			_mouseCarryX += num2 * 16.0 * num;
			_mouseCarryY += (0.0 - num3) * 16.0 * num;
			int num4 = (int)Math.Truncate(_mouseCarryX);
			int num5 = (int)Math.Truncate(_mouseCarryY);
			_mouseCarryX -= num4;
			_mouseCarryY -= num5;
			if (num4 != 0 || num5 != 0)
			{
				Win32Interop.SendMouseMove(num4, num5);
			}
		}
		else
		{
			_mouseCarryX = 0.0;
			_mouseCarryY = 0.0;
		}
		double num6 = NormalizeMouseAxis(gp.sThumbRY);
		if (num6 != 0.0)
		{
			_wheelCarry += num6 * 32.0;
			int num7 = (int)Math.Truncate(_wheelCarry);
			if (Math.Abs(num7) >= 15)
			{
				_wheelCarry -= num7;
				Win32Interop.SendMouseWheel(num7);
			}
		}
		else
		{
			_wheelCarry = 0.0;
		}
		UpdateMouseButton(ref _mouseLeftHeld, buttons.HasFlag(XInputButtons.A), isLeft: true);
		UpdateMouseButton(ref _mouseRightHeld, buttons.HasFlag(XInputButtons.B), isLeft: false);
	}

	private static double NormalizeMouseAxis(short raw)
	{
		int num = Math.Abs((int)raw);
		if (num <= 7849)
		{
			return 0.0;
		}
		double value = (double)(num - 7849) / 24918.0;
		return (double)Math.Sign(raw) * Math.Pow(Math.Clamp(value, 0.0, 1.0), 1.65);
	}

	private void UpdateMouseButton(ref bool held, bool wanted, bool isLeft)
	{
		if (wanted != held)
		{
			held = wanted;
			Win32Interop.SendMouseButton(isLeft, wanted);
		}
	}

	private void ReleaseHeldMouseButtons()
	{
		if (_mouseLeftHeld)
		{
			_mouseLeftHeld = false;
			Win32Interop.SendMouseButton(isLeft: true, isDown: false);
		}
		if (_mouseRightHeld)
		{
			_mouseRightHeld = false;
			Win32Interop.SendMouseButton(isLeft: false, isDown: false);
		}
		_mouseCarryX = 0.0;
		_mouseCarryY = 0.0;
		_wheelCarry = 0.0;
	}

	private void ReleaseAllKeymapInputs()
	{
		lock (_keymapGate)
		{
			if (_keymapHeldVks.Count > 0)
			{
				foreach (ushort vk in _keymapHeldVks)
				{
					Win32Interop.SendKeyState(vk, isDown: false);
				}
				_keymapHeldVks.Clear();
			}
			if (_keymapHeldMouse.Count > 0)
			{
				foreach (string btn in _keymapHeldMouse)
				{
					Win32Interop.SendMouseButtonEx(btn, isDown: false);
				}
				_keymapHeldMouse.Clear();
			}
			_keymapActiveStickDirs.Clear();
			_keymapMouseCarryX = 0.0;
			_keymapMouseCarryY = 0.0;
			_keymapWheelCarry = 0.0;
			_keymapBtnWheelNextMs = 0L;
		}
	}

	private void ProcessGamepadKeymapTick(XInputGamepad gp, XInputButtons buttons, GamepadKeymapConfig cfg)
	{
		Dictionary<string, string>? bindings = cfg.Bindings;
		if (bindings == null)
		{
			ReleaseAllKeymapInputs();
			return;
		}
		double dz = Math.Clamp(cfg.StickDeadzonePercent, 10, 65) / 100.0;
		double dzOff = Math.Max(0.06, dz - 0.05);
		short onTh = (short)Math.Round(32767.0 * dz);
		short offTh = (short)Math.Round(32767.0 * dzOff);
		string lsMode = GamepadKeymapConfig.NormalizeStickMode(cfg.LeftStickMode, "keys");
		string rsMode = GamepadKeymapConfig.NormalizeStickMode(cfg.RightStickMode, "mouse");
		HashSet<ushort> wantedVks = new HashSet<ushort>();
		HashSet<string> wantedMouse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		int wheelBtnDelta = 0;

		bool StickDir(string id, short val, bool positive)
		{
			lock (_keymapGate)
			{
				bool active = _keymapActiveStickDirs.Contains(id);
				bool next = positive ? (val >= (active ? offTh : onTh)) : (val <= (active ? -offTh : -onTh));
				if (next)
				{
					_keymapActiveStickDirs.Add(id);
				}
				else
				{
					_keymapActiveStickDirs.Remove(id);
				}
				return next;
			}
		}

		void AddBinding(string controlId, bool pressed)
		{
			if (!pressed || !bindings.TryGetValue(controlId, out string? token) || string.IsNullOrWhiteSpace(token))
			{
				return;
			}
			if (!GamepadKeymapConfig.TryParseTarget(token, out ushort vk, out string? mouse))
			{
				return;
			}
			if (mouse != null)
			{
				if (mouse == "WHEEL_UP")
				{
					wheelBtnDelta += 120;
				}
				else if (mouse == "WHEEL_DOWN")
				{
					wheelBtnDelta -= 120;
				}
				else
				{
					wantedMouse.Add(mouse);
				}
			}
			else if (vk != 0)
			{
				wantedVks.Add(vk);
			}
		}

		if (lsMode == "keys")
		{
			AddBinding("LS_UP", StickDir("LS_UP", gp.sThumbLY, positive: true));
			AddBinding("LS_DOWN", StickDir("LS_DOWN", gp.sThumbLY, positive: false));
			AddBinding("LS_LEFT", StickDir("LS_LEFT", gp.sThumbLX, positive: false));
			AddBinding("LS_RIGHT", StickDir("LS_RIGHT", gp.sThumbLX, positive: true));
		}
		else
		{
			lock (_keymapGate)
			{
				_keymapActiveStickDirs.Remove("LS_UP");
				_keymapActiveStickDirs.Remove("LS_DOWN");
				_keymapActiveStickDirs.Remove("LS_LEFT");
				_keymapActiveStickDirs.Remove("LS_RIGHT");
			}
		}
		if (rsMode == "keys")
		{
			AddBinding("RS_UP", StickDir("RS_UP", gp.sThumbRY, positive: true));
			AddBinding("RS_DOWN", StickDir("RS_DOWN", gp.sThumbRY, positive: false));
			AddBinding("RS_LEFT", StickDir("RS_LEFT", gp.sThumbRX, positive: false));
			AddBinding("RS_RIGHT", StickDir("RS_RIGHT", gp.sThumbRX, positive: true));
		}
		else
		{
			lock (_keymapGate)
			{
				_keymapActiveStickDirs.Remove("RS_UP");
				_keymapActiveStickDirs.Remove("RS_DOWN");
				_keymapActiveStickDirs.Remove("RS_LEFT");
				_keymapActiveStickDirs.Remove("RS_RIGHT");
			}
		}
		AddBinding("DPAD_UP", buttons.HasFlag(XInputButtons.DPadUp));
		AddBinding("DPAD_DOWN", buttons.HasFlag(XInputButtons.DPadDown));
		AddBinding("DPAD_LEFT", buttons.HasFlag(XInputButtons.DPadLeft));
		AddBinding("DPAD_RIGHT", buttons.HasFlag(XInputButtons.DPadRight));
		AddBinding("A", buttons.HasFlag(XInputButtons.A));
		AddBinding("B", buttons.HasFlag(XInputButtons.B));
		AddBinding("X", buttons.HasFlag(XInputButtons.X));
		AddBinding("Y", buttons.HasFlag(XInputButtons.Y));
		AddBinding("LB", buttons.HasFlag(XInputButtons.LeftShoulder));
		AddBinding("RB", buttons.HasFlag(XInputButtons.RightShoulder));
		AddBinding("LT", gp.bLeftTrigger > 45);
		AddBinding("RT", gp.bRightTrigger > 45);
		AddBinding("BACK", buttons.HasFlag(XInputButtons.Back));
		AddBinding("START", buttons.HasFlag(XInputButtons.Start));
		AddBinding("L3", buttons.HasFlag(XInputButtons.LeftThumb));
		AddBinding("R3", buttons.HasFlag(XInputButtons.RightThumb));

		lock (_keymapGate)
		{
			if (_keymapHeldVks.Count > 0)
			{
				foreach (ushort heldVk in new List<ushort>(_keymapHeldVks))
				{
					if (!wantedVks.Contains(heldVk))
					{
						_keymapHeldVks.Remove(heldVk);
						Win32Interop.SendKeyState(heldVk, isDown: false);
					}
				}
			}
			foreach (ushort vk in wantedVks)
			{
				if (_keymapHeldVks.Add(vk))
				{
					Win32Interop.SendKeyState(vk, isDown: true);
				}
			}
			if (_keymapHeldMouse.Count > 0)
			{
				foreach (string heldBtn in new List<string>(_keymapHeldMouse))
				{
					if (!wantedMouse.Contains(heldBtn))
					{
						_keymapHeldMouse.Remove(heldBtn);
						Win32Interop.SendMouseButtonEx(heldBtn, isDown: false);
					}
				}
			}
			foreach (string btn in wantedMouse)
			{
				if (_keymapHeldMouse.Add(btn))
				{
					Win32Interop.SendMouseButtonEx(btn, isDown: true);
				}
			}
			long nowMs = Environment.TickCount64;
			if (wheelBtnDelta != 0)
			{
				if (nowMs >= _keymapBtnWheelNextMs)
				{
					Win32Interop.SendMouseWheel(wheelBtnDelta);
					_keymapBtnWheelNextMs = nowMs + 110;
				}
			}
			else
			{
				_keymapBtnWheelNextMs = 0L;
			}
		}

		double sens = Math.Clamp(cfg.MouseSensitivity, 20, 300) / 100.0;
		double mx = 0.0;
		double my = 0.0;
		double scroll = 0.0;
		if (lsMode == "mouse")
		{
			mx += NormalizeMouseAxis(gp.sThumbLX);
			my += NormalizeMouseAxis(gp.sThumbLY);
		}
		else if (lsMode == "scroll")
		{
			scroll += NormalizeMouseAxis(gp.sThumbLY);
		}
		if (rsMode == "mouse")
		{
			mx += NormalizeMouseAxis(gp.sThumbRX);
			my += NormalizeMouseAxis(gp.sThumbRY);
		}
		else if (rsMode == "scroll")
		{
			scroll += NormalizeMouseAxis(gp.sThumbRY);
		}
		if (mx != 0.0 || my != 0.0)
		{
			_keymapMouseCarryX += Math.Clamp(mx, -1.0, 1.0) * 16.0 * sens;
			_keymapMouseCarryY += (0.0 - Math.Clamp(my, -1.0, 1.0)) * 16.0 * sens;
			int dx = (int)Math.Truncate(_keymapMouseCarryX);
			int dy = (int)Math.Truncate(_keymapMouseCarryY);
			_keymapMouseCarryX -= dx;
			_keymapMouseCarryY -= dy;
			if (dx != 0 || dy != 0)
			{
				Win32Interop.SendMouseMove(dx, dy);
			}
		}
		else
		{
			_keymapMouseCarryX = 0.0;
			_keymapMouseCarryY = 0.0;
		}
		if (scroll != 0.0)
		{
			_keymapWheelCarry += Math.Clamp(scroll, -1.0, 1.0) * 32.0 * sens;
			int wd = (int)Math.Truncate(_keymapWheelCarry);
			if (Math.Abs(wd) >= 15)
			{
				_keymapWheelCarry -= wd;
				Win32Interop.SendMouseWheel(wd);
			}
		}
		else
		{
			_keymapWheelCarry = 0.0;
		}
	}

	private static uint ReadCurrentAsyncModifiers()
	{
		uint num = 0u;
		if (IsAsyncDown(17) || IsAsyncDown(162) || IsAsyncDown(163))
		{
			num |= 2u;
		}
		if (IsAsyncDown(18) || IsAsyncDown(164) || IsAsyncDown(165))
		{
			num |= 1u;
		}
		if (IsAsyncDown(16) || IsAsyncDown(160) || IsAsyncDown(161))
		{
			num |= 4u;
		}
		if (IsAsyncDown(91) || IsAsyncDown(92))
		{
			num |= 8u;
		}
		return num;
	}

	private static bool IsAsyncDown(int virtualKey)
	{
		return (Win32Interop.NativeGetAsyncKeyState(virtualKey) & 0x8000) != 0;
	}

	private bool MatchesCustomQamHotkey(uint vk, uint mods)
	{
		HotkeyBinding qamHotkey = _settings.QamHotkey;
		if (_learningQamKey || qamHotkey == null || !qamHotkey.Enabled || qamHotkey.VirtualKey == 0)
		{
			return false;
		}
		bool num = _effectiveQamVk != 0;
		uint num2 = (num ? _effectiveQamVk : qamHotkey.VirtualKey);
		uint num3 = (num ? _effectiveQamMods : qamHotkey.Modifiers);
		if (vk == num2)
		{
			return (mods & 0xF) == (num3 & 0xF);
		}
		return false;
	}

	private bool TryEmitLearnedQamKey(uint vk, long nowMs)
	{
		if (!_learningQamKey || QamKeyLearnValidator.IsModifierVirtualKey(vk))
		{
			return false;
		}
		long num = Interlocked.Read(ref _lastLearnCaptureTickMs);
		if (num > 0 && nowMs - num < 120)
		{
			return true;
		}
		Interlocked.Exchange(ref _lastLearnCaptureTickMs, nowMs);
		uint mods = ReadCurrentAsyncModifiers();
		Task.Run(delegate
		{
			this.QamKeyCaptured?.Invoke(mods, vk);
		});
		return true;
	}

	private string BuildHotkeyRegistrationSignature()
	{
		bool value = _settings.VirtualControllerEnabled && (string.Equals(_settings.VirtualControllerProfile, "ps4", StringComparison.OrdinalIgnoreCase) || string.Equals(_settings.VirtualControllerProfile, "steamdeck", StringComparison.OrdinalIgnoreCase)) && _settings.VirtualControllerBackKeysToDs4Touchpad;
		StringBuilder stringBuilder = new StringBuilder(256);
		stringBuilder.Append(B(_settings.QamHotkey)).Append(';');
		stringBuilder.Append(B(_settings.InsertHotkey)).Append(';');
		stringBuilder.Append(B(_settings.ConsoleHotkey)).Append(';');
		stringBuilder.Append(B(_settings.OsdHotkey)).Append(';');
		stringBuilder.Append(B(_settings.MonitorHotkey)).Append(';');
		stringBuilder.Append(B(_settings.TdpUpHotkey)).Append(';');
		stringBuilder.Append(B(_settings.TdpDownHotkey)).Append(';');
		stringBuilder.Append(B(_settings.LaunchAppHotkey)).Append(';');
		stringBuilder.Append(B(_settings.RsrHotkey)).Append(';');
		stringBuilder.Append(B(_settings.ScreenshotHotkey)).Append(';');
		stringBuilder.Append(B(_settings.TouchImeHotkey)).Append(';');
		stringBuilder.Append(B(_settings.GamepadImeHotkey)).Append(';');
		stringBuilder.Append(B(_settings.TaskMgrHotkey)).Append(';');
		stringBuilder.Append(_settings.GlobalWheelEnabled).Append('|').Append(B(_settings.WheelHotkey))
			.Append(';');
		stringBuilder.Append(_settings.InterceptPhysicalMenuButton).Append('|');
		stringBuilder.Append(_settings.EnableBackButtonHotkeys).Append('|');
		stringBuilder.Append(value).Append(';');
		HashSet<ushort>? assignedBackButtonFnHidCodes = _assignedBackButtonFnHidCodes;
		if (assignedBackButtonFnHidCodes != null && assignedBackButtonFnHidCodes.Count > 0)
		{
			foreach (ushort item in assignedBackButtonFnHidCodes.OrderBy((ushort c) => c))
			{
				stringBuilder.Append(item).Append(',');
			}
		}
		stringBuilder.Append(';');
		List<CustomHotkeyBinding> customHotkeys = _settings.CustomHotkeys;
		if (customHotkeys != null && customHotkeys.Count > 0)
		{
			int num = Math.Min(customHotkeys.Count, 10);
			for (int i = 0; i < num; i++)
			{
				stringBuilder.Append(i).Append(':').Append(B(customHotkeys[i]?.Hotkey))
					.Append(',');
			}
		}
		return stringBuilder.ToString();
		static string B(HotkeyBinding? b)
		{
			if (b != null)
			{
				return $"{b.Enabled}|{b.Modifiers}|{b.VirtualKey}";
			}
			return "";
		}
	}

	public void RegisterGlobalHotkeys(bool force = false)
	{
		if (_hotkeyWindowHwnd == 0)
		{
			return;
		}
		string text = BuildHotkeyRegistrationSignature();
		if (!force && string.Equals(_lastRegisteredHotkeySig, text, StringComparison.Ordinal))
		{
			return;
		}
		UnregisterGlobalHotkeys();
		lock (_hotkeyResults)
		{
			_hotkeyResults.Clear();
			_effectiveBindings.Clear();
		}
		_effectiveQamVk = 0u;
		_effectiveQamMods = 0u;
		List<string> list = new List<string>(24);
		TryRegisterHotkey(20737, _settings.QamHotkey, "qam", list);
		TryRegisterHotkey(20738, _settings.InsertHotkey, "insert", list);
		TryRegisterHotkey(20739, _settings.ConsoleHotkey, "console", list);
		TryRegisterHotkey(20740, _settings.OsdHotkey, "osd", list);
		TryRegisterHotkey(20746, _settings.MonitorHotkey, "monitor", list);
		TryRegisterHotkey(20741, _settings.TdpUpHotkey, "tdpUp", list);
		TryRegisterHotkey(20742, _settings.TdpDownHotkey, "tdpDown", list);
		TryRegisterHotkey(20743, _settings.LaunchAppHotkey, "launchApp", list);
		TryRegisterHotkey(20744, _settings.RsrHotkey, "rsr", list);
		TryRegisterHotkey(20745, _settings.ScreenshotHotkey, "screenshot", list);
		TryRegisterHotkey(20748, _settings.GlobalWheelEnabled ? _settings.WheelHotkey : null, "wheel", list);
		TryRegisterHotkey(20749, _settings.TouchImeHotkey, "touchIme", list);
		TryRegisterHotkey(20750, _settings.GamepadImeHotkey, "gamepadIme", list);
		TryRegisterHotkey(20751, _settings.TaskMgrHotkey, "taskMgr", list);
		List<CustomHotkeyBinding> list2 = _settings.CustomHotkeys ?? new List<CustomHotkeyBinding>();
		int num = Math.Min(list2.Count, 10);
		for (int i = 0; i < num; i++)
		{
			HotkeyBinding? hotkeyBinding = list2[i]?.Hotkey;
			if (hotkeyBinding != null && hotkeyBinding.VirtualKey != 0)
			{
				TryRegisterHotkey(20992 + i, hotkeyBinding, $"custom{i}", list);
			}
		}
		RegisterPaddleHotkeys();
		_lastRegisteredHotkeySig = text;
		DiagLogBatch(list);
	}

	public bool TryRegisterTouchRecovery()
	{
		if (_hotkeyWindowHwnd == 0 || KeyboardLockActive)
		{
			return false;
		}
		if (_touchRecoveryRegistered)
		{
			return true;
		}
		_touchRecoveryRegistered = Win32Interop.NativeRegisterHotKey(_hotkeyWindowHwnd, 20747, 16387u, 121u);
		return _touchRecoveryRegistered;
	}

	public void ReleaseTouchRecovery()
	{
		if (_touchRecoveryRegistered && _hotkeyWindowHwnd != 0)
		{
			Win32Interop.NativeUnregisterHotKey(_hotkeyWindowHwnd, 20747);
		}
		_touchRecoveryRegistered = false;
	}

	private void RegisterPaddleHotkeys()
	{
		HashSet<ushort>? assignedBackButtonFnHidCodes = _assignedBackButtonFnHidCodes;
		bool flag = assignedBackButtonFnHidCodes != null;
		bool flag2 = _settings.EnableBackButtonHotkeys && (assignedBackButtonFnHidCodes == null || assignedBackButtonFnHidCodes.Contains(104));
		if (_settings.InterceptPhysicalMenuButton || flag2)
		{
			LastRegisterF13Success = Win32Interop.NativeRegisterHotKey(_hotkeyWindowHwnd, 20753, 16384u, 124u);
			LastRegisterF13Error = ((!LastRegisterF13Success) ? Marshal.GetLastWin32Error() : 0);
		}
		else
		{
			LastRegisterF13Success = false;
			LastRegisterF13Error = 0;
		}
		bool flag3 = _settings.VirtualControllerEnabled && (string.Equals(_settings.VirtualControllerProfile, "ps4", StringComparison.OrdinalIgnoreCase) || string.Equals(_settings.VirtualControllerProfile, "steamdeck", StringComparison.OrdinalIgnoreCase)) && _settings.VirtualControllerBackKeysToDs4Touchpad;
		if (_settings.EnableBackButtonHotkeys)
		{
			if (!flag3 && (assignedBackButtonFnHidCodes == null || assignedBackButtonFnHidCodes.Contains(105)))
			{
				Win32Interop.NativeRegisterHotKey(_hotkeyWindowHwnd, 20754, 16384u, 125u);
			}
			if (!flag3 && (assignedBackButtonFnHidCodes == null || assignedBackButtonFnHidCodes.Contains(106)))
			{
				Win32Interop.NativeRegisterHotKey(_hotkeyWindowHwnd, 20755, 16384u, 126u);
			}
			if (assignedBackButtonFnHidCodes == null || assignedBackButtonFnHidCodes.Contains(107))
			{
				Win32Interop.NativeRegisterHotKey(_hotkeyWindowHwnd, 20756, 16384u, 127u);
			}
		}
	}

	public void UnregisterGlobalHotkeys()
	{
		_lastRegisteredHotkeySig = null;
		lock (_hotkeyResults)
		{
			_hotkeyResults.Clear();
			_effectiveBindings.Clear();
		}
		if (_hotkeyWindowHwnd != 0)
		{
			int[] array = new int[18]
			{
				20737, 20738, 20739, 20740, 20746, 20741, 20742, 20743, 20744, 20745,
				20748, 20749, 20750, 20751, 20753, 20754, 20755, 20756
			};
			foreach (int identifier in array)
			{
				Win32Interop.NativeUnregisterHotKey(_hotkeyWindowHwnd, identifier);
			}
			for (int j = 0; j < 10; j++)
			{
				Win32Interop.NativeUnregisterHotKey(_hotkeyWindowHwnd, 20992 + j);
			}
		}
	}

	private void TryRegisterHotkey(int id, HotkeyBinding? binding, string action, List<string> logLines)
	{
		if (binding == null || binding.VirtualKey == 0)
		{
			RecordHotkey(new HotkeyRegistrationResult(id, action, string.Empty, string.Empty, Ok: false, 0, IsFallback: false, "unbound"));
			logLines.Add($"skip id=0x{id:X4} action={action} (未绑定)");
			return;
		}
		if (!binding.Enabled)
		{
			string requested = DescribeHotkey(binding.Modifiers, binding.VirtualKey);
			RecordHotkey(new HotkeyRegistrationResult(id, action, requested, string.Empty, Ok: false, 0, IsFallback: false, "disabled"));
			logLines.Add($"skip id=0x{id:X4} action={action} (已关闭开关)");
			return;
		}
		uint modifiers = binding.Modifiers;
		uint virtualKey = binding.VirtualKey;
		string text = DescribeHotkey(modifiers, virtualKey);
		bool flag = Win32Interop.NativeRegisterHotKey(_hotkeyWindowHwnd, id, modifiers | 0x4000u, virtualKey);
		int num = ((!flag) ? Marshal.GetLastWin32Error() : 0);
		logLines.Add($"register id=0x{id:X4} action={action} mods={modifiers} vk={virtualKey} ok={flag} err={num}");
		if (flag)
		{
			MarkBinding(id, action, text, text, modifiers, virtualKey, num, fallback: false);
			return;
		}
		foreach (uint item in FallbackModifierCombos(modifiers))
		{
			if (Win32Interop.NativeRegisterHotKey(_hotkeyWindowHwnd, id, item | 0x4000u, virtualKey))
			{
				string text2 = DescribeHotkey(item, virtualKey);
				MarkBinding(id, action, text, text2, item, virtualKey, num, fallback: true);
				logLines.Add($"fallback id=0x{id:X4} action={action} {text} -> {text2} (原 err={num})");
				return;
			}
		}
		string skipReason = ((num == 1409) ? "conflict" : "error");
		RecordHotkey(new HotkeyRegistrationResult(id, action, text, string.Empty, Ok: false, num, IsFallback: false, skipReason));
		logLines.Add($"register-failed id=0x{id:X4} action={action} {text} err={num} (无可用回退)");
	}

	private void MarkBinding(int id, string action, string requested, string effective, uint mods, uint vk, int err, bool fallback)
	{
		HotkeyRegistrationResult item = (fallback ? new HotkeyRegistrationResult(id, action, requested, effective, Ok: true, err, IsFallback: true, string.Empty) : new HotkeyRegistrationResult(id, action, requested, effective, Ok: true, 0, IsFallback: false, string.Empty));
		lock (_hotkeyResults)
		{
			_hotkeyResults.Add(item);
			_effectiveBindings[action] = (mods, vk);
		}
		if (string.Equals(action, "qam", StringComparison.Ordinal))
		{
			_effectiveQamMods = mods;
			_effectiveQamVk = vk;
		}
	}

	private void RecordHotkey(HotkeyRegistrationResult result)
	{
		lock (_hotkeyResults)
		{
			_hotkeyResults.Add(result);
		}
	}

	private static IEnumerable<uint> FallbackModifierCombos(uint requested)
	{
		uint[] obj = new uint[6] { 3u, 6u, 5u, 7u, 9u, 12u };
		HashSet<uint> offered = new HashSet<uint> { requested };
		uint[] array = obj;
		uint[] array2 = array;
		foreach (uint num in array2)
		{
			if (num != 0 && offered.Add(num))
			{
				yield return num;
			}
		}
	}

	public static string DescribeHotkey(uint mods, uint vk)
	{
		return HotkeyText.Format(mods, vk);
	}

	internal static void DiagLog(string line)
	{
		DiagLogBatch(new string[1] { line });
	}

	internal static void DiagLogBatch(IReadOnlyList<string> lines)
	{
		if (lines.Count == 0)
		{
			return;
		}
		try
		{
			string text = MaxToolPaths.ResolveAppDataRoot();
			string text2 = Path.Combine(text, "hotkey-debug.log");
			string value = DateTime.Now.ToString("HH:mm:ss.fff");
			StringBuilder stringBuilder = new StringBuilder(lines.Count * 64);
			foreach (string line in lines)
			{
				stringBuilder.Append(value).Append(' ').AppendLine(line);
			}
			lock (DiagLogGate)
			{
				Directory.CreateDirectory(text);
				if (File.Exists(text2) && new FileInfo(text2).Length > 524288)
				{
					byte[] array = File.ReadAllBytes(text2);
					int num = Math.Max(0, array.Length - 65536);
					int num2 = Array.IndexOf(array, (byte)10, num);
					if (num2 >= 0 && num2 + 1 < array.Length)
					{
						num = num2 + 1;
					}
					byte[] array2 = new byte[array.Length - num];
					Buffer.BlockCopy(array, num, array2, 0, array2.Length);
					File.WriteAllBytes(text2, array2);
				}
				File.AppendAllText(text2, stringBuilder.ToString());
			}
		}
		catch
		{
		}
	}

	private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		switch (msg)
		{
		case 255:
			HandleRawInput(lParam);
			return 0;
		default:
			return 0;
		case 786:
		{
			nint num = wParam;
			int num2 = ((IntPtr)num).ToInt32();
			DiagLog($"wm_hotkey id=0x{num2:X4}");
			long tickCount = Environment.TickCount64;
			if (IsInputTestActive && num2 != 20747)
			{
				handled = true;
				return 0;
			}
			if (_lastHotkeyTickMs.TryGetValue(num2, out var value) && tickCount - value < 280)
			{
				handled = true;
				return 0;
			}
			_lastHotkeyTickMs[num2] = tickCount;
			if (DispatchHotkey(num2, tickCount))
			{
				handled = true;
			}
			return 0;
		}
		}
	}

	private bool DispatchHotkey(int id, long now)
	{
		switch (id)
		{
		case 20737:
		case 20753:
			if (!_learningQamKey && _guideMenuGuard.TryClaimQamMenuToggle(now))
			{
				this.ToggleQamRequested?.Invoke();
			}
			return true;
		case 20738:
			this.SendInsertToGameRequested?.Invoke();
			return true;
		case 20755:
			if (TryClaimTimestampDebounce(ref _lastPaddleF15TriggerMs, now, 280L))
			{
				this.SendInsertToGameRequested?.Invoke();
			}
			return true;
		case 20739:
			this.ToggleConsoleRequested?.Invoke();
			return true;
		case 20756:
			if (TryClaimTimestampDebounce(ref _lastPaddleF16TriggerMs, now, 280L))
			{
				this.ToggleConsoleRequested?.Invoke();
			}
			return true;
		case 20740:
			this.CycleOsdRequested?.Invoke(OsdCycleSource.Hotkey);
			return true;
		case 20746:
			Task.Run(delegate
			{
				this.ToggleMonitorOverlayRequested?.Invoke();
			});
			return true;
		case 20754:
			if (TryClaimTimestampDebounce(ref _lastPaddleF14TriggerMs, now, 280L))
			{
				this.CycleOsdRequested?.Invoke(OsdCycleSource.BackButton);
			}
			return true;
		case 20741:
			Task.Run(delegate
			{
				this.TdpUpRequested?.Invoke();
			});
			return true;
		case 20742:
			Task.Run(delegate
			{
				this.TdpDownRequested?.Invoke();
			});
			return true;
		case 20743:
			Task.Run(delegate
			{
				this.LaunchAppRequested?.Invoke();
			});
			return true;
		case 20744:
			Task.Run(delegate
			{
				this.RsrHotkeyRequested?.Invoke();
			});
			return true;
		case 20747:
			if (_touchRecoveryRegistered)
			{
				this.TouchscreenRecoveryRequested?.Invoke();
			}
			return true;
		case 20745:
			Task.Run(delegate
			{
				this.ScreenshotRequested?.Invoke();
			});
			return true;
		case 20748:
			Task.Run(delegate
			{
				this.ToggleGlobalWheelRequested?.Invoke();
			});
			return true;
		case 20749:
			Task.Run(delegate
			{
				this.TouchImeToggleRequested?.Invoke();
			});
			return true;
		case 20750:
			Task.Run(delegate
			{
				this.GamepadImeToggleRequested?.Invoke();
			});
			return true;
		case 20751:
			Task.Run(delegate
			{
				this.TaskMgrToggleRequested?.Invoke();
			});
			return true;
		case 20992:
		case 20993:
		case 20994:
		case 20995:
		case 20996:
		case 20997:
		case 20998:
		case 20999:
		case 21000:
		case 21001:
		{
			int customIndex = id - 20992;
			Task.Run(delegate
			{
				this.CustomHotkeyRequested?.Invoke(customIndex);
			});
			return true;
		}
		default:
			return false;
		}
	}

	private void PruneEndedTests(long now)
	{
		KeyValuePair<Guid, long>[] array = _endedInputTests.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<Guid, long> keyValuePair = array[i];
			var (key, num2) = keyValuePair;
			if (num2 <= now)
			{
				_endedInputTests.Remove(key);
			}
		}
	}

	public bool TryBeginInputTest(Guid op)
	{
		lock (_inputTestGate)
		{
			long tickCount = Environment.TickCount64;
			PruneEndedTests(tickCount);
			if (op == Guid.Empty || _endedInputTests.ContainsKey(op) || IsInputTestActive || _recordingBackButtonGamepad || _recordingGyroTrigger || _learningQamKey || Volatile.Read(ref _recordingGamepadCombo))
			{
				return false;
			}
			_inputTestOwner = op;
			Volatile.Write(ref _inputTestUntil, tickCount + 17000);
			return true;
		}
	}

	public void EndInputTest(Guid op)
	{
		lock (_inputTestGate)
		{
			long tickCount = Environment.TickCount64;
			PruneEndedTests(tickCount);
			if (_endedInputTests.Count < 64)
			{
				_endedInputTests[op] = tickCount + 3500;
			}
			if (!(_inputTestOwner != op))
			{
				_inputTestOwner = Guid.Empty;
				Volatile.Write(ref _inputTestUntil, 0L);
			}
		}
	}

	private bool IsAssignedBackButtonFn(ushort hidCode)
	{
		if (!_settings.EnableBackButtonHotkeys)
		{
			return false;
		}
		return _assignedBackButtonFnHidCodes?.Contains(hidCode) ?? true;
	}

	private bool IsBackKeyReservedForDs4Touch()
	{
		if (_settings.VirtualControllerEnabled && (string.Equals(_settings.VirtualControllerProfile, "ps4", StringComparison.OrdinalIgnoreCase) || string.Equals(_settings.VirtualControllerProfile, "steamdeck", StringComparison.OrdinalIgnoreCase)))
		{
			return _settings.VirtualControllerBackKeysToDs4Touchpad;
		}
		return false;
	}

	private bool TryDispatchAssignedBackButtonFn(uint vkCode, long nowMs)
	{
		bool flag = IsBackKeyReservedForDs4Touch();
		switch (vkCode)
		{
		case 125u:
			if (flag || !IsAssignedBackButtonFn(105))
			{
				break;
			}
			if (TryClaimTimestampDebounce(ref _lastPaddleF14TriggerMs, nowMs, 280L))
			{
				Task.Run(delegate
				{
					this.CycleOsdRequested?.Invoke(OsdCycleSource.BackButton);
				});
			}
			return true;
		case 126u:
			if (flag || !IsAssignedBackButtonFn(106))
			{
				break;
			}
			if (TryClaimTimestampDebounce(ref _lastPaddleF15TriggerMs, nowMs, 280L))
			{
				Task.Run(delegate
				{
					this.SendInsertToGameRequested?.Invoke();
				});
			}
			return true;
		case 127u:
			if (!IsAssignedBackButtonFn(107))
			{
				break;
			}
			if (TryClaimTimestampDebounce(ref _lastPaddleF16TriggerMs, nowMs, 280L))
			{
				Task.Run(delegate
				{
					this.ToggleConsoleRequested?.Invoke();
				});
			}
			return true;
		}
		return false;
	}

	private static bool TryClaimTimestampDebounce(ref long lastMsField, long nowMs, long windowMs)
	{
		long num;
		do
		{
			num = Volatile.Read(ref lastMsField);
			if (num != 0L && nowMs - num < windowMs)
			{
				return false;
			}
		}
		while (Interlocked.CompareExchange(ref lastMsField, nowMs, num) != num);
		return true;
	}

	private bool TryHandleBackButtonKeyboardRecord(uint vkCode, uint scanCode, uint flags, bool isDown, bool isUp, long nowMs)
	{
		if (GpdV2PacketCodec.IsAltGrSyntheticLeftCtrl(vkCode, scanCode, flags))
		{
			return true;
		}
		ushort num = GpdV2PacketCodec.MapWindowsVkToHidUsage(vkCode, scanCode, flags);
		if (num == 0)
		{
			return false;
		}
		List<ushort>? completed = null;
		string? text = null;
		lock (_recordBackKbLock)
		{
			if (!_recordingBackButtonGamepad)
			{
				return false;
			}
			if (isDown)
			{
				if (num == 230 && _recordedBackKbBurst.Contains(224) && nowMs - _recordedBackKbLastDownMs <= 35)
				{
					_recordedBackKbBurst.Remove(224);
					_recordedBackKbHeld.Remove(224);
				}
				_recordedBackKbHeld.Add(num);
				if (!_recordedBackKbBurst.Contains(num) && _recordedBackKbBurst.Count < 4)
				{
					_recordedBackKbBurst.Add(num);
				}
				_recordedBackKbLastDownMs = nowMs;
			}
			else if (isUp)
			{
				_recordedBackKbHeld.Remove(num);
				if (_recordedBackKbHeld.Count == 0 && _recordedBackKbBurst.Count > 0)
				{
					completed = _recordedBackKbBurst.ToList();
					text = _backRecordToken;
					_backRecordToken = null;
					_recordingBackButtonGamepad = false;
					_recordedBackKbBurst.Clear();
					_recordedBackKbHeld.Clear();
				}
			}
		}
		if (completed != null && completed.Count > 0 && text != null)
		{
			string token = text;
			ThreadPool.UnsafeQueueUserWorkItem(delegate
			{
				this.BackButtonGamepadRecorded?.Invoke(token, completed);
			}, null);
		}
		return true;
	}

	private void EnsureKeyboardHookInstalled()
	{
		lock (_keyboardHookLifecycleLock)
		{
			SubscribePowerEvents();
			bool flag = _keyboardHookThread?.IsAlive ?? false;
			if (!_keyboardHookStopRequested && flag && _keyboardHookNativeThreadId != 0)
			{
				return;
			}
			if (flag)
			{
				uint keyboardHookNativeThreadId = _keyboardHookNativeThreadId;
				if (keyboardHookNativeThreadId != 0)
				{
					Win32Interop.NativePostThreadMessageW(keyboardHookNativeThreadId, 18u, 0, 0);
				}
				try
				{
					_keyboardHookThread?.Join(300);
				}
				catch (Exception ex)
				{
					DiagLog("[err:inputhub.kbjoin] " + ex.GetType().Name + ": " + ex.Message);
				}
			}
			_keyboardHookStopRequested = false;
			if (_keyboardHookProc == null)
			{
				_keyboardHookProc = KeyboardHookCallback;
			}
			ManualResetEventSlim ready = new ManualResetEventSlim(initialState: false);
			try
			{
				Thread obj = new Thread((ThreadStart)delegate
				{
					KeyboardHookThreadMain(ready);
				})
				{
					Name = "MaxTool.KeyboardHookLL",
					IsBackground = true,
					Priority = ThreadPriority.AboveNormal
				};
				Thread thread = obj;
				_keyboardHookThread = obj;
				thread.Start();
				ready.Wait(1000);
			}
			finally
			{
				if (ready != null)
				{
					((IDisposable)ready).Dispose();
				}
			}
		}
	}

	private void SubscribePowerEvents()
	{
		if (_powerEventsSubscribed)
		{
			return;
		}
		try
		{
			SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
			_powerEventsSubscribed = true;
		}
		catch
		{
		}
	}

	public void SetKeyboardLock(bool enabled)
	{
		_keyboardLockActive = enabled;
		if (enabled)
		{
			EnsureKeyboardHookInstalled();
		}
	}

	public void ReinstallKeyboardHook()
	{
		lock (_keyboardHookLifecycleLock)
		{
			if (_keyboardHookStopRequested)
			{
				return;
			}
			uint keyboardHookNativeThreadId = _keyboardHookNativeThreadId;
			Thread? keyboardHookThread = _keyboardHookThread;
			if (keyboardHookThread != null && keyboardHookThread.IsAlive && keyboardHookNativeThreadId != 0)
			{
				Win32Interop.NativePostThreadMessageW(keyboardHookNativeThreadId, 32833u, 0, 0);
				return;
			}
		}
		EnsureKeyboardHookInstalled();
	}

	private void OnSystemPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
	{
		if (e.Mode == PowerModes.Resume)
		{
			_prevAsyncF13Down = false;
			ReinstallKeyboardHook();
			DispatchOnUi(delegate
			{
				RegisterGlobalHotkeys(force: true);
			});
		}
	}

	private void KeyboardHookThreadMain(ManualResetEventSlim ready)
	{
		_keyboardHookNativeThreadId = Win32Interop.NativeGetCurrentThreadId();
		Win32Interop.NativePeekMessageW(out var _, 0, 0u, 0u, 0u);
		InstallKeyboardHookOnCurrentThread();
		try
		{
			ready.Set();
		}
		catch
		{
		}
		try
		{
			Win32Interop.WindowMessageData lpMsg2;
			while (!_keyboardHookStopRequested && Win32Interop.NativeGetMessageW(out lpMsg2, 0, 0u, 0u) > 0)
			{
				if (lpMsg2.hwnd == 0 && lpMsg2.message == 32833)
				{
					ReinstallKeyboardHookOnCurrentThread();
					continue;
				}
				Win32Interop.NativeTranslateMessage(ref lpMsg2);
				Win32Interop.NativeDispatchMessageW(ref lpMsg2);
			}
		}
		finally
		{
			UnhookKeyboardHookOnCurrentThread();
			_keyboardHookNativeThreadId = 0u;
		}
	}

	private void InstallKeyboardHookOnCurrentThread()
	{
		_oskChordTracker.Reset();
		if (_keyboardHookProc == null)
		{
			_keyboardHookProc = KeyboardHookCallback;
		}
		nint module = Win32Interop.NativeGetModuleHandleW(null);
		nint num = Win32Interop.NativeSetWindowsHookExW(13, _keyboardHookProc, module, 0u);
		int value = ((num == 0) ? Marshal.GetLastWin32Error() : 0);
		Volatile.Write(ref _lastKeyboardHookError, value);
		Volatile.Write(ref _keyboardHook, num);
	}

	private void UnhookKeyboardHookOnCurrentThread()
	{
		nint num = Interlocked.Exchange(ref _keyboardHook, 0);
		if (num != 0)
		{
			Win32Interop.NativeUnhookWindowsHookEx(num);
		}
		_oskChordTracker.Reset();
	}

	private void ReinstallKeyboardHookOnCurrentThread()
	{
		UnhookKeyboardHookOnCurrentThread();
		InstallKeyboardHookOnCurrentThread();
	}

	private void RemoveKeyboardHook()
	{
		uint keyboardHookNativeThreadId;
		Thread? keyboardHookThread;
		lock (_keyboardHookLifecycleLock)
		{
			if (_powerEventsSubscribed)
			{
				try
				{
					SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
				}
				catch
				{
				}
				_powerEventsSubscribed = false;
			}
			_keyboardHookStopRequested = true;
			keyboardHookNativeThreadId = _keyboardHookNativeThreadId;
			keyboardHookThread = _keyboardHookThread;
		}
		if (keyboardHookNativeThreadId != 0)
		{
			Win32Interop.NativePostThreadMessageW(keyboardHookNativeThreadId, 18u, 0, 0);
		}
		if (keyboardHookThread != null && keyboardHookThread.IsAlive && Thread.CurrentThread != keyboardHookThread)
		{
			try
			{
				keyboardHookThread.Join(500);
			}
			catch
			{
			}
		}
		lock (_keyboardHookLifecycleLock)
		{
			if (_keyboardHookThread == keyboardHookThread)
			{
				_keyboardHookThread = null;
			}
			if (_keyboardHookThread == null)
			{
				_keyboardHookProc = null;
			}
		}
	}

	private nint KeyboardHookCallback(int nCode, nint wParam, nint lParam)
	{
		nint hookHandle = Volatile.Read(ref _keyboardHook);
		if (nCode < 0 || lParam == 0)
		{
			return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
		}
		Win32Interop.KeyboardHookData keyboardHookData = Marshal.PtrToStructure<Win32Interop.KeyboardHookData>(lParam);
		if (keyboardHookData.dwExtraInfo == 1212435266)
		{
			return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
		}
		long tickCount = Environment.TickCount64;
		Volatile.Write(ref _lastKeyboardHookHitTickMs, tickCount);
		Interlocked.Increment(ref _keyboardHookHitCount);
		bool flag = (keyboardHookData.flags & 0x10) != 0;
		nint num = wParam;
		int num2 = ((IntPtr)num).ToInt32();
		bool flag2 = ((num2 == 256 || num2 == 260) ? true : false);
		bool flag3 = flag2;
		flag2 = ((num2 == 257 || num2 == 261) ? true : false);
		bool flag4 = flag2;
		TrackLockModifiers(keyboardHookData.vkCode, flag3, flag4);
		if (_keyboardLockActive && TryProcessKeyboardLock(keyboardHookData.vkCode, flag3))
		{
			return 1;
		}
		if (IsInputTestActive)
		{
			return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
		}
		if (_learningQamKey)
		{
			if (flag3 && TryEmitLearnedQamKey(keyboardHookData.vkCode, tickCount))
			{
				return 1;
			}
			return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
		}
		if (_recordingBackButtonGamepad && (flag3 || flag4))
		{
			if (!TryHandleBackButtonKeyboardRecord(keyboardHookData.vkCode, keyboardHookData.scanCode, keyboardHookData.flags, flag3, flag4, tickCount))
			{
				return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
			}
			return 1;
		}
		if (flag4 && keyboardHookData.vkCode == 20)
		{
			bool capsOn = (Win32Interop.NativeGetKeyState(20) & 1) != 0;
			Task.Run(delegate
			{
				this.CapsLockToggled?.Invoke(capsOn);
			});
		}
		if (flag3 && MatchesCustomQamHotkey(keyboardHookData.vkCode, ReadCurrentAsyncModifiers()))
		{
			if (_guideMenuGuard.TryClaimQamMenuToggle(tickCount))
			{
				Task.Run(delegate
				{
					this.ToggleQamRequested?.Invoke();
				});
			}
			return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
		}
		if (!_learningQamKey && keyboardHookData.vkCode == 124 && _settings.InterceptPhysicalMenuButton)
		{
			if (!_recordingGamepadCombo && !HasAnyEnabledComboWithMask(XInputInterop.ExtendedModeKeyMask) && flag3 && _guideMenuGuard.TryClaimQamMenuToggle(tickCount))
			{
				Task.Run(delegate
				{
					this.ToggleQamRequested?.Invoke();
				});
			}
			return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
		}
		bool asyncCtrlDown = false;
		bool asyncWinDown = false;
		if (keyboardHookData.vkCode == 79 && flag3 && _settings.InterceptPhysicalOskButton)
		{
			asyncCtrlDown = IsAsyncDown(17) || IsAsyncDown(162) || IsAsyncDown(163);
			asyncWinDown = IsAsyncDown(91) || IsAsyncDown(92);
		}
		switch (_oskChordTracker.ProcessKeyEvent(keyboardHookData.vkCode, flag3, flag4, keyboardHookData.dwExtraInfo, flag, _settings.InterceptPhysicalOskButton, asyncCtrlDown, asyncWinDown, tickCount))
		{
		case PhysicalOskChordAction.SwallowKeyDownAndTrigger:
			QueueOskToggleFromHook(tickCount);
			return 1;
		case PhysicalOskChordAction.SwallowKeyDownRepeat:
		case PhysicalOskChordAction.SwallowKeyUp:
			flag2 = true;
			break;
		default:
			flag2 = false;
			break;
		}
		if (flag2)
		{
			return 1;
		}
		if (flag)
		{
			return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
		}
		flag2 = flag3;
		if (flag2)
		{
			flag2 = keyboardHookData.vkCode - 125 <= 2;
		}
		if (flag2)
		{
			TryDispatchAssignedBackButtonFn(keyboardHookData.vkCode, tickCount);
		}
		if ((keyboardHookData.vkCode == 125 && _suppressFirmwareGhostF14) || (keyboardHookData.vkCode == 126 && _suppressFirmwareGhostF15))
		{
			return 1;
		}
		return Win32Interop.NativeCallNextHookEx(hookHandle, nCode, wParam, lParam);
	}

	private static void TrackLockModifiers(uint vkCode, bool keyDown, bool keyUp)
	{
		if (vkCode == 17 || vkCode - 162 <= 1)
		{
			if (keyDown)
			{
				_hookCtrlDown = true;
			}
			else if (keyUp)
			{
				_hookCtrlDown = false;
			}
		}
		else if (vkCode == 18 || vkCode - 164 <= 1)
		{
			if (keyDown)
			{
				_hookAltDown = true;
			}
			else if (keyUp)
			{
				_hookAltDown = false;
			}
		}
	}

	private bool TryProcessKeyboardLock(uint vkCode, bool keyDown)
	{
		if (!keyDown)
		{
			return false;
		}
		if (vkCode == 123 && _hookCtrlDown && _hookAltDown)
		{
			_keyboardLockActive = false;
			Task.Run(delegate
			{
				this.KeyboardLockReleased?.Invoke();
			});
			return false;
		}
		return true;
	}

	private void QueueOskToggleFromHook(long nowMs)
	{
		bool shouldClose = HandheldToolboxService.ShouldCloseFromHookSnapshotFast();
		ThreadPool.UnsafeQueueUserWorkItem(delegate
		{
			Win32Interop.SendSyntheticChordBreak();
		}, null);
		long num = Interlocked.Read(ref _lastOskTriggerTickMs);
		if (nowMs - num < 420 || Interlocked.CompareExchange(ref _oskReleaseDispatchPending, 1, 0) != 0)
		{
			return;
		}
		Interlocked.Exchange(ref _lastOskTriggerTickMs, nowMs);
		Task.Run(async delegate
		{
			_ = 1;
			try
			{
				await WaitForOskChordReleaseAsync().ConfigureAwait(continueOnCapturedContext: false);
				await Task.Delay(50).ConfigureAwait(continueOnCapturedContext: false);
				this.ToggleOnScreenKeyboardRequested?.Invoke(shouldClose);
			}
			finally
			{
				Interlocked.Exchange(ref _oskReleaseDispatchPending, 0);
			}
		});
	}

	private static async Task WaitForOskChordReleaseAsync()
	{
		for (int elapsed = 0; elapsed < 600; elapsed += 15)
		{
			if (!IsAsyncDown(79) && !IsAsyncDown(17) && !IsAsyncDown(162) && !IsAsyncDown(163) && !IsAsyncDown(91) && !IsAsyncDown(92))
			{
				break;
			}
			await Task.Delay(15).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	internal event Action? HotkeyWindowReady;

	public void AttachHotkeyWindow(nint hwnd)
	{
		_uiDispatcher = Dispatcher.CurrentDispatcher;
		_hotkeyWindowHwnd = hwnd;
		_hwndSource = HwndSource.FromHwnd(hwnd);
		_hwndSource?.AddHook(WndProc);
		EnsureKeyboardHookInstalled();
		RegisterGlobalHotkeys(force: true);
		RegisterRawInputChannels(hwnd);
		HotkeyWindowReady?.Invoke();
	}

	private void RegisterRawInputChannels(nint hwnd)
	{
		if (hwnd == 0 || _rawInputRegistered)
		{
			return;
		}
		Win32Interop.RawInputDeviceSpec[] array = new Win32Interop.RawInputDeviceSpec[3]
		{
			new Win32Interop.RawInputDeviceSpec
			{
				usUsagePage = 1,
				usUsage = 6,
				dwFlags = 256u,
				hwndTarget = hwnd
			},
			new Win32Interop.RawInputDeviceSpec
			{
				usUsagePage = 12,
				usUsage = 1,
				dwFlags = 256u,
				hwndTarget = hwnd
			},
			new Win32Interop.RawInputDeviceSpec
			{
				usUsagePage = 65280,
				usUsage = 1,
				dwFlags = 256u,
				hwndTarget = hwnd
			}
		};
		try
		{
			_rawInputRegistered = Win32Interop.NativeRegisterRawInputDevices(array, (uint)array.Length, (uint)Marshal.SizeOf<Win32Interop.RawInputDeviceSpec>());
		}
		catch
		{
			_rawInputRegistered = false;
		}
	}

	private unsafe void HandleRawInput(nint hRawInput)
	{
		if (hRawInput == 0)
		{
			return;
		}
		uint num = (uint)Marshal.SizeOf<Win32Interop.RawInputHeaderData>();
		uint sizeInOut = 0u;
		if (Win32Interop.NativeGetRawInputData(hRawInput, 268435459u, 0, ref sizeInOut, num) != 0 || sizeInOut < num || sizeInOut > 4096)
		{
			return;
		}
		if (sizeInOut <= 512)
		{
			fixed (byte* ptr = stackalloc byte[(int)sizeInOut])
			{
				nint num2 = (nint)ptr;
				uint num3 = Win32Interop.NativeGetRawInputData(hRawInput, 268435459u, num2, ref sizeInOut, num);
				if (num3 == uint.MaxValue || num3 < num)
				{
					return;
				}
				Win32Interop.RawInputHeaderData header = Marshal.PtrToStructure<Win32Interop.RawInputHeaderData>(num2);
				if (header.dwType == 1)
				{
					HandleRawKeyboard(header, num2, num3, num);
				}
				else if (header.dwType == 2)
				{
					HandleRawHidReport(header, num2, num3, num);
				}
			}
			return;
		}
		nint num4 = Marshal.AllocHGlobal((int)sizeInOut);
		try
		{
			uint num5 = Win32Interop.NativeGetRawInputData(hRawInput, 268435459u, num4, ref sizeInOut, num);
			if (num5 != uint.MaxValue && num5 >= num)
			{
				Win32Interop.RawInputHeaderData header2 = Marshal.PtrToStructure<Win32Interop.RawInputHeaderData>(num4);
				if (header2.dwType == 1)
				{
					HandleRawKeyboard(header2, num4, num5, num);
				}
				else if (header2.dwType == 2)
				{
					HandleRawHidReport(header2, num4, num5, num);
				}
			}
		}
		catch
		{
		}
		finally
		{
			Marshal.FreeHGlobal(num4);
		}
	}

	private void HandleRawKeyboard(Win32Interop.RawInputHeaderData header, nint buf, uint read, uint headerSize)
	{
		if (read < (uint)((int)headerSize + Marshal.SizeOf<Win32Interop.RawKeyboardData>()))
		{
			return;
		}
		Win32Interop.RawKeyboardData rawKeyboardData = Marshal.PtrToStructure<Win32Interop.RawKeyboardData>(buf + (int)headerSize);
		if (((uint)rawKeyboardData.Flags & (true ? 1u : 0u)) != 0)
		{
			return;
		}
		bool flag = RawKeyboardMenuMatcher.IsF13KeyDown(rawKeyboardData.VKey, rawKeyboardData.MakeCode, rawKeyboardData.Flags);
		long tickCount = Environment.TickCount64;
		if (_learningQamKey && !IsInputTestActive)
		{
			TryEmitLearnedQamKey(rawKeyboardData.VKey, tickCount);
		}
		else
		{
			if (IsInputTestActive)
			{
				return;
			}
			if (MatchesCustomQamHotkey(rawKeyboardData.VKey, ReadCurrentAsyncModifiers()) && _guideMenuGuard.TryClaimQamMenuToggle(tickCount))
			{
				Task.Run(delegate
				{
					this.ToggleQamRequested?.Invoke();
				});
			}
			else if (!_learningQamKey && _settings.InterceptPhysicalMenuButton && flag && !_recordingGamepadCombo && !HasAnyEnabledComboWithMask(XInputInterop.ExtendedModeKeyMask) && _guideMenuGuard.TryClaimQamMenuToggle(tickCount))
			{
				Task.Run(delegate
				{
					this.ToggleQamRequested?.Invoke();
				});
			}
			else if ((uint)(rawKeyboardData.VKey - 125) <= 2u)
			{
				TryDispatchAssignedBackButtonFn(rawKeyboardData.VKey, tickCount);
			}
			ScheduleHookWatchdog(tickCount);
			ScheduleRawOskFallback(rawKeyboardData.VKey, tickCount);
		}
	}

	private void ScheduleHookWatchdog(long now)
	{
		if (!_oskRawFallbackGuard.ShouldScheduleWatchdogCheck(now, Volatile.Read(ref _lastKeyboardHookHitTickMs)) || Interlocked.CompareExchange(ref _hookWatchdogPending, 1, 0) != 0)
		{
			return;
		}
		Task.Run(async delegate
		{
			try
			{
				await Task.Delay(80).ConfigureAwait(continueOnCapturedContext: false);
				long tickCount = Environment.TickCount64;
				string foregroundWindowClassName = Win32Interop.GetForegroundWindowClassName();
				bool uiAccessForeground = string.Equals(foregroundWindowClassName, "OSKMainClass", StringComparison.OrdinalIgnoreCase) || string.Equals(foregroundWindowClassName, "IPTip_Main_Window", StringComparison.OrdinalIgnoreCase);
				if (_oskRawFallbackGuard.TryClaimWatchdogReinstall(tickCount, Volatile.Read(ref _lastKeyboardHookHitTickMs), uiAccessForeground))
				{
					ReinstallKeyboardHook();
				}
			}
			catch
			{
			}
			finally
			{
				Interlocked.Exchange(ref _hookWatchdogPending, 0);
			}
		});
	}

	private void ScheduleRawOskFallback(ushort vkCode, long now)
	{
		if (!_settings.InterceptPhysicalOskButton || string.Equals((_settings.PreferredOskMode ?? "tabtip").Trim(), "osk", StringComparison.OrdinalIgnoreCase) || !_oskRawFallbackGuard.ProcessRawKeyDown(vkCode, now))
		{
			return;
		}
		bool shouldClose = HandheldToolboxService.ShouldCloseFromHookSnapshotFast();
		if (Interlocked.CompareExchange(ref _rawOskWatchPending, 1, 0) != 0)
		{
			return;
		}
		Task.Run(async delegate
		{
			_ = 2;
			try
			{
				HandheldToolboxService.IsLegacyOskProcessRunning();
				for (int elapsed = 0; elapsed <= 500; elapsed += 35)
				{
					if (HandheldToolboxService.IsLegacyOskProcessRunning())
					{
						HandheldToolboxService.TryDismissLegacyOsk();
						long tickCount = Environment.TickCount64;
						if (_oskRawFallbackGuard.EvaluateLeakedOskAction(tickCount, Interlocked.Read(ref _lastOskTriggerTickMs)) == LeakedOskResolution.DismissLegacyOskAndTriggerTabTip)
						{
							ReinstallKeyboardHook();
							Interlocked.Exchange(ref _lastOskTriggerTickMs, tickCount);
							await WaitForOskChordReleaseAsync().ConfigureAwait(continueOnCapturedContext: false);
							await Task.Delay(50).ConfigureAwait(continueOnCapturedContext: false);
							this.ToggleOnScreenKeyboardRequested?.Invoke(shouldClose);
						}
						break;
					}
					await Task.Delay(35).ConfigureAwait(continueOnCapturedContext: false);
				}
			}
			catch
			{
			}
			finally
			{
				Interlocked.Exchange(ref _rawOskWatchPending, 0);
			}
		});
	}

	private void HandleRawHidReport(Win32Interop.RawInputHeaderData header, nint buf, uint read, uint headerSize)
	{
		uint num = (uint)Marshal.SizeOf<Win32Interop.RawHidData>();
		if (read < headerSize + num)
		{
			return;
		}
		Win32Interop.RawHidData rawHidData = Marshal.PtrToStructure<Win32Interop.RawHidData>(buf + (int)headerSize);
		int num2 = (int)(headerSize + num);
		int num3 = (int)read - num2;
		long num4 = (long)rawHidData.dwSizeHid * (long)rawHidData.dwCount;
		if (num3 <= 0 || num4 <= 0)
		{
			return;
		}
		int num5 = (int)Math.Min(num3, Math.Min(num4, 256L));
		byte[] array = new byte[num5];
		Marshal.Copy(buf + num2, array, 0, num5);
		(uint, uint, ushort, ushort) tuple = QueryHidDeviceIdentity(header.hDevice);
		bool flag = tuple.Item3 == 65280 && tuple.Item1 == 12068 && !GpdControllerService.IsConfigTransferActive && _rawHidParser.ProcessReport(array);
		long tickCount = Environment.TickCount64;
		if (!IsInputTestActive && flag)
		{
			if (_recordingGamepadCombo || HasAnyEnabledComboWithMask(XInputInterop.ExtendedModeKeyMask))
			{
				PulseVendorModeKey();
			}
			else if (_settings.InterceptPhysicalMenuButton && !_learningQamKey && _guideMenuGuard.TryClaimQamMenuToggle(tickCount))
			{
				Task.Run(delegate
				{
					this.ToggleQamRequested?.Invoke();
				});
			}
		}
	}

	private static (uint VendorId, uint ProductId, ushort UsagePage, ushort Usage) QueryHidDeviceIdentity(nint hDevice)
	{
		if (hDevice == 0)
		{
			return (VendorId: 0u, ProductId: 0u, UsagePage: 0, Usage: 0);
		}
		lock (_hidIdentityCacheGate)
		{
			if (_hidIdentityCache.TryGetValue(hDevice, out (uint, uint, ushort, ushort) value))
			{
				return value;
			}
		}
		uint sizeInOut = (uint)Marshal.SizeOf<Win32Interop.RawInputDeviceInfo>();
		nint num = Marshal.AllocHGlobal((int)sizeInOut);
		try
		{
			Marshal.WriteInt32(num, (int)sizeInOut);
			if (Win32Interop.NativeGetRawInputDeviceInfoW(hDevice, 536870923u, num, ref sizeInOut) == uint.MaxValue)
			{
				return (VendorId: 0u, ProductId: 0u, UsagePage: 0, Usage: 0);
			}
			Win32Interop.RawInputDeviceInfo rawInputDeviceInfo = Marshal.PtrToStructure<Win32Interop.RawInputDeviceInfo>(num);
			(uint, uint, int, int) tuple = ((rawInputDeviceInfo.dwType != 2) ? (0u, 0u, 0, 0) : (rawInputDeviceInfo.hid.dwVendorId, rawInputDeviceInfo.hid.dwProductId, (int)rawInputDeviceInfo.hid.usUsagePage, (int)rawInputDeviceInfo.hid.usUsage));
			(uint, uint, ushort, ushort) tuple2 = (tuple.Item1, tuple.Item2, (ushort)tuple.Item3, (ushort)tuple.Item4);
			lock (_hidIdentityCacheGate)
			{
				if (_hidIdentityCache.Count > 64)
				{
					_hidIdentityCache.Clear();
				}
				_hidIdentityCache[hDevice] = tuple2;
			}
			return tuple2;
		}
		finally
		{
			Marshal.FreeHGlobal(num);
		}
	}
}
