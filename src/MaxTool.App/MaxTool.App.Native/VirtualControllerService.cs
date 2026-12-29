using System.Linq;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Models;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

internal sealed class VirtualControllerService : IDisposable
{
	public const string ProfilePs4 = "ps4";

	public const string ProfileNs = "ns";

	public const string ProfileXbox = "xbox";

	public const string ProfileSteamDeck = "steamdeck";

	public const string TouchpadComboBackStart = "back_start";

	public const string TouchpadComboLsRs = "ls_rs";

	public const string TouchpadComboGuide = "guide";

	public const string TouchpadComboOff = "off";

	private readonly GyroMotionService _gyro;

	private readonly HidHideAutomationService _hidHide;

	private readonly bool _enableHardware;

	private readonly Action? _onAsyncStateChanged;

	private readonly ViGEmVirtualGamepad _pad = new ViGEmVirtualGamepad(XInputInterop.SetIgnoredProtocolVirtualSlot);

	private readonly SteamDeckComponentManager _steamDeckManager;

	private readonly SteamDeckBridgeClient _steamDeckBridge;

	private readonly object _configGate = new object();

	private readonly object _reconcileGate = new object();

	private readonly ManualResetEventSlim _activeWake = new ManualResetEventSlim(initialState: false);

	private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();

	private readonly Thread? _worker;

	private long _vigemCacheTick;

	private bool _vigemCachedInstalled;

	private volatile bool _enabled;

	private string _profile = "ps4";

	private volatile bool _swapAbxy;

	private volatile bool _rawGyro = true;

	private string _touchpadCombo = "back_start";

	private volatile bool _rumblePassthrough = true;

	private volatile bool _autoHidHide = true;

	private volatile bool _backKeysToDs4Touchpad;

	private volatile bool _screenTouchGyroNeeded;

	private readonly object _touchGate = new object();

	private bool _extTouch1Active;

	private byte _extTouch1Id = 1;

	private ushort _extTouch1X = 460;

	private ushort _extTouch1Y = 470;

	private bool _extTouch2Active;

	private byte _extTouch2Id = 1;

	private ushort _extTouch2X = 1460;

	private ushort _extTouch2Y = 470;

	private long _extTouchClickUntilMs;

	private bool _prevBackL4Down;

	private bool _prevBackR4Down;

	private byte _backL4Id = 10;

	private byte _backR4Id = 20;

	private byte _touchPacketCounter;

	private int _reconcileVersion;

	private int _settledVersion;

	private string _lastError = string.Empty;

	private long _lastRumbleTick;

	private bool _hadActiveRumble;

	private bool _disposed;

	private OverlayOutputIsolation OverlayOutput => _gyro.OverlayOutput;

	public SteamDeckComponentManager SteamDeckManager => _steamDeckManager;

	public void SetOverlayInputMuted(bool muted)
	{
		_gyro.SetOverlayInputMuted(muted);
	}

	public VirtualControllerService(GyroMotionService gyro, HidHideAutomationService hidHide, bool enableHardware, Action? onAsyncStateChanged = null)
	{
		_gyro = gyro;
		_hidHide = hidHide;
		_enableHardware = enableHardware;
		_onAsyncStateChanged = onAsyncStateChanged;
		_pad.RumbleReceived += OnVirtualRumbleReceived;
		_steamDeckManager = new SteamDeckComponentManager(onAsyncStateChanged);
		_steamDeckBridge = new SteamDeckBridgeClient(_steamDeckManager);
		_steamDeckBridge.RumbleReceived += OnVirtualRumbleReceived;
		if (!_enableHardware)
		{
			return;
		}
		Task.Run(delegate
		{
			try
			{
				_hidHide.RecoverLeftoverSessionOnStartup();
			}
			catch
			{
			}
		});
		_worker = new Thread(WorkerLoop)
		{
			Name = "MaxTool.VirtualControllerPump",
			IsBackground = true,
			Priority = ThreadPriority.Normal
		};
		_worker.Start();
	}

	public void StopSteamDeckBridgeForUninstall()
	{
		bool flag = false;
		lock (_configGate)
		{
			if (_profile == "steamdeck")
			{
				flag = true;
				_enabled = false;
				_reconcileVersion++;
			}
		}
		_steamDeckBridge.Disconnect();
		if (flag)
		{
			_activeWake.Reset();
			_hidHide.ReleaseCloak();
			SyncGyroDemand();
		}
		_onAsyncStateChanged?.Invoke();
	}

	public static string NormalizeProfile(string? raw)
	{
		switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
		{
		case "steamdeck":
		case "deck":
			return "steamdeck";
		case "ns":
		case "switch":
			return "ns";
		case "xbox":
		case "x360":
			return "xbox";
		default:
			return "ps4";
		}
	}

	public static string NormalizeTouchpadCombo(string? raw)
	{
		switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
		{
		case "ls_rs":
			return "ls_rs";
		case "guide":
			return "guide";
		case "off":
		case "none":
			return "off";
		default:
			return "back_start";
		}
	}

	public void SetScreenTouchpadGyroDemand(bool needed)
	{
		_screenTouchGyroNeeded = needed;
		SyncGyroDemand();
	}

	public void UpdateExternalDs4Touch(bool isRightHalf, bool active, double normX, double normY, bool clickPressed)
	{
		double num = Math.Clamp(normX, -1.0, 1.0);
		double num2 = Math.Clamp(normY, -1.0, 1.0);
		double num3 = (num + 1.0) * 0.5;
		double num4 = (num2 + 1.0) * 0.5;
		ushort num5 = (ushort)Math.Clamp(Math.Round(20.0 + num4 * 900.0), 0.0, 941.0);
		lock (_touchGate)
		{
			if (isRightHalf)
			{
				if (active && !_extTouch2Active)
				{
					_extTouch2Id = (byte)((uint)(_extTouch2Id + 1) & 0x7Fu);
				}
				_extTouch2Active = active;
				_extTouch2X = (ushort)Math.Clamp(Math.Round(980.0 + num3 * 920.0), 960.0, 1919.0);
				_extTouch2Y = num5;
			}
			else
			{
				if (active && !_extTouch1Active)
				{
					_extTouch1Id = (byte)((uint)(_extTouch1Id + 1) & 0x7Fu);
				}
				_extTouch1Active = active;
				_extTouch1X = (ushort)Math.Clamp(Math.Round(20.0 + num3 * 920.0), 0.0, 959.0);
				_extTouch1Y = num5;
			}
			if (clickPressed)
			{
				_extTouchClickUntilMs = Math.Max(_extTouchClickUntilMs, Environment.TickCount64 + 85);
			}
		}
	}

	public void ApplySettings(AppSettings settings)
	{
		if (_disposed)
		{
			return;
		}
		bool virtualControllerEnabled = settings.VirtualControllerEnabled && settings.DisabledModules?.Contains("gamepad", StringComparer.OrdinalIgnoreCase) != true;
		string text = NormalizeProfile(settings.VirtualControllerProfile);
		bool swapAbxy = text == "ns" || settings.VirtualControllerSwapAbxy;
		bool virtualControllerRawGyro = settings.VirtualControllerRawGyro;
		string touchpadCombo = NormalizeTouchpadCombo(settings.VirtualControllerTouchpadCombo);
		bool virtualControllerRumblePassthrough = settings.VirtualControllerRumblePassthrough;
		bool virtualControllerAutoHidHide = settings.VirtualControllerAutoHidHide;
		bool virtualControllerBackKeysToDs4Touchpad = settings.VirtualControllerBackKeysToDs4Touchpad;
		bool flag;
		int targetVersion;
		lock (_configGate)
		{
			flag = virtualControllerEnabled != _enabled || text != _profile || virtualControllerAutoHidHide != _autoHidHide || (virtualControllerEnabled && text == "steamdeck" && !_steamDeckBridge.IsConnected) || (virtualControllerEnabled && text != "steamdeck" && !_pad.IsConnected);
			_enabled = virtualControllerEnabled;
			_profile = text;
			_swapAbxy = swapAbxy;
			_rawGyro = virtualControllerRawGyro;
			_touchpadCombo = touchpadCombo;
			_rumblePassthrough = virtualControllerRumblePassthrough;
			_autoHidHide = virtualControllerAutoHidHide;
			_backKeysToDs4Touchpad = virtualControllerBackKeysToDs4Touchpad;
			if (!virtualControllerRumblePassthrough && _hadActiveRumble)
			{
				_hadActiveRumble = false;
				if (_enableHardware)
				{
					XInputInterop.SetVibration(0, 0);
				}
			}
			targetVersion = (flag ? (++_reconcileVersion) : _reconcileVersion);
		}
		SyncGyroDemand();
		if (!_enableHardware)
		{
			return;
		}
		if (flag)
		{
			Task.Run(delegate
			{
				ReconcileHardwareState(targetVersion);
			});
		}
		else if (virtualControllerEnabled)
		{
			_activeWake.Set();
		}
	}

	private void SyncGyroDemand()
	{
		bool flag = _enabled && (_profile == "ps4" || _profile == "steamdeck") && _rawGyro;
		_gyro.SetExternalImuDemand(flag || _screenTouchGyroNeeded, _enabled);
	}

	private void InvalidateVigemCache()
	{
		Interlocked.Exchange(ref _vigemCacheTick, 0L);
	}

	private bool IsVigemInstalledCached()
	{
		if (!_enableHardware)
		{
			return true;
		}
		long tickCount = Environment.TickCount64;
		long num = Interlocked.Read(ref _vigemCacheTick);
		if (num != 0L && tickCount - num < 5000)
		{
			return _vigemCachedInstalled;
		}
		bool result = (_vigemCachedInstalled = ViGEmVirtualGamepad.IsDriverInstalled());
		Interlocked.Exchange(ref _vigemCacheTick, tickCount);
		return result;
	}

	private void ReconcileHardwareState(int version)
	{
		if (_disposed || !_enableHardware)
		{
			return;
		}
		lock (_reconcileGate)
		{
			ReconcileHardwareStateLocked(version);
			lock (_configGate)
			{
				if (version != _reconcileVersion)
				{
					return;
				}
				_settledVersion = version;
			}
		}
		_onAsyncStateChanged?.Invoke();
	}

	private void ReconcileHardwareStateLocked(int version)
	{
		if (_disposed || !_enableHardware)
		{
			return;
		}
		InvalidateVigemCache();
		bool enabled;
		string profile;
		bool autoHidHide;
		lock (_configGate)
		{
			if (version != _reconcileVersion)
			{
				return;
			}
			enabled = _enabled;
			profile = _profile;
			autoHidHide = _autoHidHide;
		}
		if (!enabled)
		{
			_activeWake.Reset();
			StopRumbleIfNeeded();
			_pad.Disconnect();
			_steamDeckBridge.Disconnect();
			_lastError = string.Empty;
			_hidHide.ReleaseCloak();
			SyncGyroDemand();
			return;
		}
		bool flag = profile == "steamdeck";
		bool useDualShock = profile == "ps4";
		if (_pad.IsConnected)
		{
			StopRumbleIfNeeded();
			_pad.Disconnect();
		}
		if (_steamDeckBridge.IsConnected)
		{
			StopRumbleIfNeeded();
			_steamDeckBridge.Disconnect();
		}
		if (autoHidHide)
		{
			_hidHide.ApplyPhysicalControllerCloak();
		}
		else
		{
			_hidHide.ReleaseCloak();
		}
		lock (_configGate)
		{
			if (version != _reconcileVersion || !_enabled || _disposed)
			{
				_hidHide.ReleaseCloak();
				return;
			}
		}
		if (flag)
		{
			if (!_steamDeckManager.IsComponentInstalled())
			{
				_lastError = "尚未安装 Steam Deck 虚拟手柄组件，请先在「虚拟手柄」页点击「下载并安装」";
				_activeWake.Reset();
				_hidHide.ReleaseCloak();
				return;
			}
			if (_steamDeckBridge.TryConnect(out string error))
			{
				_lastError = string.Empty;
				_activeWake.Set();
			}
			else
			{
				_lastError = error;
				_activeWake.Reset();
				_hidHide.ReleaseCloak();
			}
			SyncGyroDemand();
		}
		else if (!ViGEmVirtualGamepad.IsDriverInstalled())
		{
			_lastError = "未安装 ViGEmBus 虚拟手柄驱动，请先点击下方「一键安装 ViGEmBus」";
			_activeWake.Reset();
			_hidHide.ReleaseCloak();
		}
		else
		{
			if (_pad.TryConnect(useDualShock, out string failure))
			{
				_lastError = string.Empty;
				_activeWake.Set();
			}
			else
			{
				_lastError = failure;
				_activeWake.Reset();
				_hidHide.ReleaseCloak();
			}
			SyncGyroDemand();
		}
	}

	private void WorkerLoop()
	{
		CancellationToken token = _shutdown.Token;
		long num = 0L;
		long num2 = 0L;
		long num3 = -1L;
		string a = string.Empty;
		uint num4 = uint.MaxValue;
		byte b = byte.MaxValue;
		float num5 = -1f;
		float num6 = -1f;
		float num7 = -1f;
		float num8 = -1f;
		float num9 = -1f;
		float num10 = -1f;
		bool flag = false;
		bool flag2 = false;
		ushort num11 = 0;
		ushort num12 = 0;
		ushort num13 = 0;
		ushort num14 = 0;
		double num15 = 0.0;
		double num16 = 0.0;
		double num17 = 0.0;
		ushort num18 = ushort.MaxValue;
		byte b2 = 0;
		byte b3 = 0;
		short num19 = 0;
		short num20 = 0;
		short num21 = 0;
		short num22 = 0;
		byte b4 = byte.MaxValue;
		bool flag3 = false;
		bool flag4 = false;
		bool flag5 = false;
		ushort num23 = 0;
		ushort num24 = 0;
		ushort num25 = 0;
		ushort num26 = 0;
		while (!token.IsCancellationRequested)
		{
			try
			{
				_activeWake.Wait(token);
			}
			catch (OperationCanceledException)
			{
				break;
			}
			if (!_enabled || _disposed)
			{
				_activeWake.Reset();
				a = string.Empty;
				continue;
			}
			string profile;
			bool swapAbxy;
			bool rawGyro;
			string touchpadCombo;
			lock (_configGate)
			{
				profile = _profile;
				swapAbxy = _swapAbxy;
				rawGyro = _rawGyro;
				touchpadCombo = _touchpadCombo;
			}
			if (!string.Equals(a, profile, StringComparison.Ordinal))
			{
				a = profile;
				num2 = 0L;
				num4 = uint.MaxValue;
				num18 = ushort.MaxValue;
				b4 = byte.MaxValue;
			}
			int connectedCount;
			if (profile == "steamdeck")
			{
				if (!_steamDeckBridge.IsConnected)
				{
					long tickCount = Environment.TickCount64;
					if (tickCount - num >= 3500)
					{
						num = tickCount;
						if (_steamDeckManager.IsComponentInstalled())
						{
							_lastError = (_steamDeckBridge.TryConnect(out string error) ? string.Empty : error);
						}
						else
						{
							_lastError = "尚未安装 Steam Deck 虚拟手柄组件";
						}
					}
					Thread.Sleep(50);
					continue;
				}
				long ticket = OverlayOutput.Ticket;
				lock (OverlayOutput.StreamLock(OverlayOutputChannel.Protocol))
				{
					XInputGamepad combined;
					bool flag6 = XInputInterop.TryGetCombinedGamepadState(out combined, out connectedCount);
					OverlayOutput.Filter(ticket, OverlayOutputChannel.Protocol, flag6, ref combined);
					bool flag7 = OverlayOutput.Neutralize(ticket);
					ushort num27 = (ushort)((flag6 && !flag7) ? ((ushort)(combined.wButtons & 0xF3FFu)) : 0);
					if (flag6 && !flag7 && swapAbxy)
					{
						num27 = ViGEmVirtualGamepad.ApplyAbxySwap(num27);
					}
					uint num28 = MapXInputToHmButtons(num27);
					byte b5 = MapXInputDpadToHmHat(num27);
					int num29;
					int num30;
					if (_backKeysToDs4Touchpad)
					{
						num29 = ((!flag7) ? 1 : 0);
						if (num29 != 0)
						{
							num30 = (((Win32Interop.NativeGetAsyncKeyState(125) & 0x8000) != 0) ? 1 : 0);
							goto IL_02b1;
						}
					}
					else
					{
						num29 = 0;
					}
					num30 = 0;
					goto IL_02b1;
					IL_02b1:
					bool num31 = (byte)num30 != 0;
					bool flag8 = num29 != 0 && (Win32Interop.NativeGetAsyncKeyState(126) & 0x8000) != 0;
					if (num31)
					{
						num28 |= 0x4000u;
					}
					if (flag8)
					{
						num28 |= 0x2000u;
					}
					double num32 = 0.0;
					double num33 = 0.0;
					double num34 = 0.0;
					double num35 = 0.0;
					double num36 = (flag7 ? 0.0 : 1.0);
					double num37 = 0.0;
					if (!flag7 && rawGyro && _gyro.TryGetRawCalibratedImu(out var pitchDegPerSec, out var yawDegPerSec, out var rollDegPerSec, out var accelXG, out var accelYG, out var accelZG))
					{
						num32 = pitchDegPerSec;
						num33 = yawDegPerSec;
						num34 = rollDegPerSec;
						num35 = accelXG;
						num36 = accelYG;
						num37 = accelZG;
					}
					bool flag9;
					byte t0Id;
					ushort num38;
					ushort num39;
					bool flag10;
					byte t1Id;
					ushort num40;
					ushort num41;
					lock (_touchGate)
					{
						flag9 = !flag7 && _extTouch1Active;
						t0Id = (byte)((!flag7) ? _extTouch1Id : 0);
						num38 = (ushort)(flag9 ? ((ushort)Math.Clamp(_extTouch1X * 1919 / 959, 0, 1919)) : 960);
						num39 = (ushort)(flag9 ? ((ushort)Math.Clamp(_extTouch1Y * 1079 / 941, 0, 1079)) : 540);
						flag10 = !flag7 && _extTouch2Active;
						t1Id = (byte)((!flag7) ? _extTouch2Id : 0);
						num40 = (ushort)(flag10 ? ((ushort)Math.Clamp((_extTouch2X - 960) * 1919 / 959, 0, 1919)) : 960);
						num41 = (ushort)(flag10 ? ((ushort)Math.Clamp(_extTouch2Y * 1079 / 941, 0, 1079)) : 540);
					}
					float num42 = (flag6 ? NormalizeStickToUnit01(combined.sThumbLX, invertY: false) : 0.5f);
					float num43 = (flag6 ? NormalizeStickToUnit01(combined.sThumbLY, invertY: true) : 0.5f);
					float num44 = (flag6 ? NormalizeStickToUnit01(combined.sThumbRX, invertY: false) : 0.5f);
					float num45 = (flag6 ? NormalizeStickToUnit01(combined.sThumbRY, invertY: true) : 0.5f);
					float num46 = (flag6 ? Math.Clamp((float)(int)combined.bLeftTrigger / 255f, 0f, 1f) : 0f);
					float num47 = (flag6 ? Math.Clamp((float)(int)combined.bRightTrigger / 255f, 0f, 1f) : 0f);
					bool flag11 = Math.Abs(num32) >= 0.05 || Math.Abs(num33) >= 0.05 || Math.Abs(num34) >= 0.05 || Math.Abs(num35 - num15) >= 0.02 || Math.Abs(num36 - num16) >= 0.02 || Math.Abs(num37 - num17) >= 0.02;
					bool flag12 = num28 != num4 || b5 != b || num42 != num5 || num43 != num6 || num44 != num7 || num45 != num8 || num46 != num9 || num47 != num10 || flag9 != flag || flag10 != flag2 || num38 != num11 || num39 != num12 || num40 != num13 || num41 != num14 || flag11;
					long tickCount2 = Environment.TickCount64;
					if (num3 != ticket || flag12 || tickCount2 - num2 >= 50)
					{
						if (!OverlayOutput.Admit(ticket))
						{
							continue;
						}
						_steamDeckBridge.SubmitState(num28, b5, num42, num43, num44, num45, num46, num47, (float)num32, (float)num33, (float)num34, (float)num35, (float)num36, (float)num37, flag9, t0Id, num38, num39, flag10, t1Id, num40, num41);
						num3 = ticket;
						num2 = tickCount2;
						num4 = num28;
						b = b5;
						num5 = num42;
						num6 = num43;
						num7 = num44;
						num8 = num45;
						num9 = num46;
						num10 = num47;
						flag = flag9;
						flag2 = flag10;
						num11 = num38;
						num12 = num39;
						num13 = num40;
						num14 = num41;
						num15 = num35;
						num16 = num36;
						num17 = num37;
					}
				}
				Thread.Sleep(8);
				continue;
			}
			bool flag13 = profile == "ps4";
			if (!_pad.IsConnected || _pad.IsDualShock4Mode != flag13)
			{
				long tickCount3 = Environment.TickCount64;
				if (tickCount3 - num >= 2500)
				{
					num = tickCount3;
					if (IsVigemInstalledCached())
					{
						_lastError = (_pad.TryConnect(flag13, out string failure) ? string.Empty : failure);
					}
					else
					{
						_lastError = "未检测到 ViGEmBus 虚拟手柄驱动";
					}
				}
				Thread.Sleep(50);
				continue;
			}
			long ticket2 = OverlayOutput.Ticket;
			lock (OverlayOutput.StreamLock(OverlayOutputChannel.Protocol))
			{
				XInputGamepad combined2;
				bool valid = XInputInterop.TryGetCombinedGamepadState(out combined2, out connectedCount);
				OverlayOutput.Filter(ticket2, OverlayOutputChannel.Protocol, valid, ref combined2);
				bool flag14 = OverlayOutput.Neutralize(ticket2);
				byte b6;
				double pitchDegPerSec2;
				double yawDegPerSec2;
				double rollDegPerSec2;
				double accelXG2;
				double accelYG2;
				double accelZG2;
				ushort timestamp;
				int num48;
				int num49;
				if (flag13)
				{
					b6 = (byte)((!flag14) ? ExtractDs4SpecialAndFilterChord(ref combined2, touchpadCombo) : 0);
					pitchDegPerSec2 = 0.0;
					yawDegPerSec2 = 0.0;
					rollDegPerSec2 = 0.0;
					accelXG2 = 0.0;
					accelYG2 = 0.0;
					accelZG2 = (flag14 ? 0.0 : (-1.0));
					if (rawGyro && !flag14)
					{
						_gyro.TryGetRawCalibratedImu(out pitchDegPerSec2, out yawDegPerSec2, out rollDegPerSec2, out accelXG2, out accelYG2, out accelZG2);
					}
					timestamp = (ushort)(Stopwatch.GetTimestamp() * 187500 / Stopwatch.Frequency);
					if (_backKeysToDs4Touchpad)
					{
						num48 = ((!flag14) ? 1 : 0);
						if (num48 != 0)
						{
							num49 = (((Win32Interop.NativeGetAsyncKeyState(125) & 0x8000) != 0) ? 1 : 0);
							goto IL_0a64;
						}
					}
					else
					{
						num48 = 0;
					}
					num49 = 0;
					goto IL_0a64;
				}
				ushort num50 = (ushort)(combined2.wButtons & 0xF3FFu);
				if (swapAbxy)
				{
					num50 = ViGEmVirtualGamepad.ApplyAbxySwap(num50);
				}
				short num51 = combined2.sThumbLX;
				short num52 = combined2.sThumbLY;
				short num53 = combined2.sThumbRX;
				short num54 = combined2.sThumbRY;
				(bool, bool, short, short) tuple = (flag14 ? default((bool, bool, short, short)) : _gyro.GetComputedStickOffset());
				if (tuple.Item1)
				{
					if (tuple.Item2)
					{
						num51 = GyroSignalProcessor.MergeStickAxis(num51, tuple.Item3);
						num52 = GyroSignalProcessor.MergeStickAxis(num52, tuple.Item4);
					}
					else
					{
						num53 = GyroSignalProcessor.MergeStickAxis(num53, tuple.Item3);
						num54 = GyroSignalProcessor.MergeStickAxis(num54, tuple.Item4);
					}
				}
				long tickCount4 = Environment.TickCount64;
				bool flag15 = num50 != num18 || combined2.bLeftTrigger != b2 || combined2.bRightTrigger != b3 || num51 != num19 || num52 != num20 || num53 != num21 || num54 != num22;
				if (num3 != ticket2 || flag15 || tickCount4 - num2 >= 50)
				{
					ViGEmXusbReport viGEmXusbReport = default(ViGEmXusbReport);
					viGEmXusbReport.Buttons = num50;
					viGEmXusbReport.LeftTrigger = combined2.bLeftTrigger;
					viGEmXusbReport.RightTrigger = combined2.bRightTrigger;
					viGEmXusbReport.ThumbLX = num51;
					viGEmXusbReport.ThumbLY = num52;
					viGEmXusbReport.ThumbRX = num53;
					viGEmXusbReport.ThumbRY = num54;
					ViGEmXusbReport report = viGEmXusbReport;
					if (!OverlayOutput.Admit(ticket2))
					{
						continue;
					}
					_pad.SubmitReport(report);
					num3 = ticket2;
					num2 = tickCount4;
					num18 = num50;
					b2 = combined2.bLeftTrigger;
					b3 = combined2.bRightTrigger;
					num19 = num51;
					num20 = num52;
					num21 = num53;
					num22 = num54;
				}
				goto end_IL_0798;
				IL_0a64:
				bool flag16 = (byte)num49 != 0;
				bool flag17 = num48 != 0 && (Win32Interop.NativeGetAsyncKeyState(126) & 0x8000) != 0;
				if (flag16 && !_prevBackL4Down)
				{
					_backL4Id = (byte)((uint)(_backL4Id + 1) & 0x7Fu);
				}
				if (flag17 && !_prevBackR4Down)
				{
					_backR4Id = (byte)((uint)(_backR4Id + 1) & 0x7Fu);
				}
				_prevBackL4Down = flag16;
				_prevBackR4Down = flag17;
				long tickCount5 = Environment.TickCount64;
				Ds4TouchState touchState;
				lock (_touchGate)
				{
					bool finger1Active = _extTouch1Active || flag16;
					byte finger1Id = (_extTouch1Active ? _extTouch1Id : _backL4Id);
					ushort finger1X = (ushort)(_extTouch1Active ? _extTouch1X : 460);
					ushort finger1Y = (ushort)(_extTouch1Active ? _extTouch1Y : 470);
					bool finger2Active = _extTouch2Active || flag17;
					byte finger2Id = (_extTouch2Active ? _extTouch2Id : _backR4Id);
					ushort finger2X = (ushort)(_extTouch2Active ? _extTouch2X : 1460);
					ushort finger2Y = (ushort)(_extTouch2Active ? _extTouch2Y : 470);
					bool clickPressed = flag16 || flag17 || tickCount5 < _extTouchClickUntilMs;
					touchState = (flag14 ? default(Ds4TouchState) : new Ds4TouchState(finger1Active, finger1Id, finger1X, finger1Y, finger2Active, finger2Id, finger2X, finger2Y, clickPressed));
				}
				bool flag18 = Math.Abs(pitchDegPerSec2) >= 0.05 || Math.Abs(yawDegPerSec2) >= 0.05 || Math.Abs(rollDegPerSec2) >= 0.05 || Math.Abs(accelXG2 - num15) >= 0.02 || Math.Abs(accelYG2 - num16) >= 0.02 || Math.Abs(accelZG2 - num17) >= 0.02;
				bool flag19 = combined2.wButtons != num18 || b6 != b4 || combined2.bLeftTrigger != b2 || combined2.bRightTrigger != b3 || combined2.sThumbLX != num19 || combined2.sThumbLY != num20 || combined2.sThumbRX != num21 || combined2.sThumbRY != num22 || touchState.Finger1Active != flag3 || touchState.Finger2Active != flag4 || touchState.Finger1X != num23 || touchState.Finger1Y != num24 || touchState.Finger2X != num25 || touchState.Finger2Y != num26 || touchState.ClickPressed != flag5 || flag18;
				if (num3 != ticket2 || flag19 || tickCount5 - num2 >= 50)
				{
					ViGEmDs4ReportEx report2 = ViGEmVirtualGamepad.BuildDs4ReportFromXInput(combined2, !flag14, pitchDegPerSec2, yawDegPerSec2, rollDegPerSec2, accelXG2, accelYG2, accelZG2, timestamp, swapAbxy, b6, touchState, _touchPacketCounter++);
					if (!OverlayOutput.Admit(ticket2))
					{
						continue;
					}
					_pad.SubmitDs4ReportEx(report2);
					num3 = ticket2;
					num2 = tickCount5;
					num18 = combined2.wButtons;
					b4 = b6;
					b2 = combined2.bLeftTrigger;
					b3 = combined2.bRightTrigger;
					num19 = combined2.sThumbLX;
					num20 = combined2.sThumbLY;
					num21 = combined2.sThumbRX;
					num22 = combined2.sThumbRY;
					flag3 = touchState.Finger1Active;
					flag4 = touchState.Finger2Active;
					num23 = touchState.Finger1X;
					num24 = touchState.Finger1Y;
					num25 = touchState.Finger2X;
					num26 = touchState.Finger2Y;
					flag5 = touchState.ClickPressed;
					num15 = accelXG2;
					num16 = accelYG2;
					num17 = accelZG2;
				}
				end_IL_0798:;
			}
			Thread.Sleep(8);
		}
	}

	internal static float NormalizeStickToUnit01(short raw, bool invertY)
	{
		if (Math.Abs((int)raw) < 1800)
		{
			return 0.5f;
		}
		float num = ((raw >= 0) ? ((float)(raw - 1800) / 30967f) : ((float)(raw + 1800) / 30968f));
		if (invertY)
		{
			num = 0f - num;
		}
		return Math.Clamp(0.5f + num * 0.5f, 0f, 1f);
	}

	internal static byte ExtractDs4SpecialAndFilterChord(ref XInputGamepad phys, string touchpadCombo)
	{
		return ViGEmVirtualGamepad.ExtractDs4SpecialAndFilterChord(ref phys, touchpadCombo);
	}

	private static uint MapXInputToHmButtons(ushort w)
	{
		uint num = 0u;
		if ((w & 0x1000u) != 0)
		{
			num |= 1u;
		}
		if ((w & 0x2000u) != 0)
		{
			num |= 2u;
		}
		if ((w & 0x4000u) != 0)
		{
			num |= 4u;
		}
		if ((w & 0x8000u) != 0)
		{
			num |= 8u;
		}
		if ((w & 0x100u) != 0)
		{
			num |= 0x10u;
		}
		if ((w & 0x200u) != 0)
		{
			num |= 0x20u;
		}
		if ((w & 0x20u) != 0)
		{
			num |= 0x40u;
		}
		if ((w & 0x10u) != 0)
		{
			num |= 0x80u;
		}
		if ((w & 0x40u) != 0)
		{
			num |= 0x100u;
		}
		if ((w & 0x80u) != 0)
		{
			num |= 0x200u;
		}
		return num;
	}

	private static byte MapXInputDpadToHmHat(ushort w)
	{
		bool flag = (w & 1) != 0;
		bool flag2 = (w & 2) != 0;
		bool flag3 = (w & 4) != 0;
		bool flag4 = (w & 8) != 0;
		if (flag && flag4)
		{
			return 2;
		}
		if (flag2 && flag4)
		{
			return 4;
		}
		if (flag2 && flag3)
		{
			return 6;
		}
		if (flag && flag3)
		{
			return 8;
		}
		if (flag)
		{
			return 1;
		}
		if (flag4)
		{
			return 3;
		}
		if (flag2)
		{
			return 5;
		}
		if (flag3)
		{
			return 7;
		}
		return 0;
	}

	private void OnVirtualRumbleReceived(byte largeMotor, byte smallMotor)
	{
		if (_enableHardware && _enabled && _rumblePassthrough)
		{
			bool flag = largeMotor > 0 || smallMotor > 0;
			if (flag)
			{
				Interlocked.Exchange(ref _lastRumbleTick, Environment.TickCount64);
			}
			_hadActiveRumble = flag;
			XInputInterop.SetVibration((ushort)(largeMotor * 257), (ushort)(smallMotor * 257));
		}
	}

	private void StopRumbleIfNeeded()
	{
		if (_enableHardware && _hadActiveRumble)
		{
			_hadActiveRumble = false;
			XInputInterop.SetVibration(0, 0);
		}
	}

	public VirtualControllerStatusDto GetStatus()
	{
		string profile;
		bool enabled;
		bool flag;
		bool connected;
		bool swapAbxy;
		bool rawGyro;
		string touchpadCombo;
		bool rumblePassthrough;
		bool autoHidHide;
		bool backKeysToDs4Touchpad;
		lock (_configGate)
		{
			profile = _profile;
			enabled = _enabled;
			flag = _settledVersion == _reconcileVersion;
			connected = flag && enabled && ((profile == "steamdeck") ? _steamDeckBridge.IsConnected : (_pad.IsConnected && _pad.IsDualShock4Mode == (profile == "ps4")));
			swapAbxy = _swapAbxy;
			rawGyro = _rawGyro;
			touchpadCombo = _touchpadCombo;
			rumblePassthrough = _rumblePassthrough;
			autoHidHide = _autoHidHide;
			backKeysToDs4Touchpad = _backKeysToDs4Touchpad;
		}
		bool viGEmInstalled = IsVigemInstalledCached();
		long num = Environment.TickCount64 - Interlocked.Read(ref _lastRumbleTick);
		return new VirtualControllerStatusDto
		{
			Enabled = enabled,
			Settled = flag,
			Profile = profile,
			SwapAbxyEffective = swapAbxy,
			RawGyroActive = (_enabled && (profile == "ps4" || profile == "steamdeck") && rawGyro),
			TouchpadCombo = touchpadCombo,
			RumblePassthrough = rumblePassthrough,
			AutoHidHide = autoHidHide,
			BackKeysToDs4Touchpad = backKeysToDs4Touchpad,
			ViGEmInstalled = viGEmInstalled,
			Connected = connected,
			IsDualShock4 = (profile == "ps4" && _pad.IsDualShock4Mode),
			IsSteamDeck = (profile == "steamdeck" && _steamDeckBridge.IsConnected),
			AssignedSlot = ((profile == "steamdeck") ? null : _pad.AssignedUserIndex),
			ErrorText = ((!string.IsNullOrWhiteSpace(_lastError)) ? _lastError : ((profile == "steamdeck") ? _steamDeckBridge.LastError : _pad.LastError)),
			RumbleReceiving = (_enabled && num >= 0 && num <= 1200),
			HidHide = _hidHide.GetStatus(),
			SteamDeckComponent = _steamDeckManager.GetStatus()
		};
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			_enabled = false;
			_shutdown.Cancel();
			_activeWake.Set();
			try
			{
				_worker?.Join(150);
			}
			catch
			{
			}
			StopRumbleIfNeeded();
			_steamDeckBridge.RumbleReceived -= OnVirtualRumbleReceived;
			_steamDeckBridge.Dispose();
			_pad.RumbleReceived -= OnVirtualRumbleReceived;
			_pad.Dispose();
			_hidHide.Dispose();
			_activeWake.Dispose();
			_shutdown.Dispose();
		}
	}
}
