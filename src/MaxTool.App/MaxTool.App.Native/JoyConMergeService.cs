using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using MaxTool.Core.Models;

namespace MaxTool.App.Native;

internal sealed class JoyConMergeService : IDisposable
{
	private struct INPUT
	{
		public uint type;

		public INPUTUNION U;
	}

	[StructLayout(LayoutKind.Explicit)]
	private struct INPUTUNION
	{
		[FieldOffset(0)]
		public MOUSEINPUT mi;

		[FieldOffset(0)]
		public KEYBDINPUT ki;
	}

	private struct MOUSEINPUT
	{
		public MOUSEINPUT() { }

		public int dx;

		public int dy;

		public uint mouseData;

		public uint dwFlags;

		public uint time = default;

		public nint dwExtraInfo = default;
	}

	private struct KEYBDINPUT
	{
		public KEYBDINPUT() { }

		public ushort wVk;

		public ushort wScan = default;

		public uint dwFlags;

		public uint time = default;

		public nint dwExtraInfo = default;
	}

	private const uint INPUT_MOUSE = 0u;

	private const uint INPUT_KEYBOARD = 1u;

	private const uint MOUSEEVENTF_MOVE = 1u;

	private const uint MOUSEEVENTF_LEFTDOWN = 2u;

	private const uint MOUSEEVENTF_LEFTUP = 4u;

	private const uint MOUSEEVENTF_RIGHTDOWN = 8u;

	private const uint MOUSEEVENTF_RIGHTUP = 16u;

	private const uint MOUSEEVENTF_MIDDLEDOWN = 32u;

	private const uint MOUSEEVENTF_MIDDLEUP = 64u;

	private const uint MOUSEEVENTF_WHEEL = 2048u;

	private const uint KEYEVENTF_KEYUP = 2u;

	private readonly object _gate = new object();

	private readonly HidHideAutomationService _hidHide;

	private readonly Func<(bool IsGameRunning, string ExeName)> _activeProcessProbe;

	private readonly Action? _onScreenshotRequested;

	private readonly ViGEmVirtualGamepad _gamepad;

	private readonly bool _enableHardware;

	private bool _enabled;

	private string _outputProfile = "xbox";

	private bool _swapAbxy;

	private bool _rawGyro = true;

	private bool _rumbleEnabled = true;

	private bool _autoHidHide = true;

	private string _routingMode = "auto_desktop_mouse";

	private int _mouseSensitivity = 100;

	private int _mouseDeadzone = 17;

	private int _mouseScrollMs = 110;

	private List<JoyConPairConfig> _pairs = new List<JoyConPairConfig>();

	private List<JoyConAppRule> _appRules = new List<JoyConAppRule>();

	private Dictionary<string, string> _desktopBindings = JoyConButtonMappings.CreateDefaultDesktopBindings();

	private Dictionary<string, string> _gameBindings = JoyConButtonMappings.CreateDefaultGameBindings();

	private List<JoyConDeviceDto> _scannedDevices = new List<JoyConDeviceDto>();

	private JoyConHidDevice? _leftDevice;

	private JoyConHidDevice? _rightDevice;

	private JoyConParsedReport? _lastLeft;

	private JoyConParsedReport? _lastRight;

	private long _lastLeftReportTick;

	private long _lastRightReportTick;

	private long _nextLeftRetryTick;

	private long _nextRightRetryTick;

	private readonly HashSet<string> _lastCloakedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private bool _lastCloakRequested;

	private long _nextCloakRetryTick;
	private long _nextCloakReleaseRetryTick;

	private string _activeRoute = "idle";

	private string _activeProcessName = string.Empty;

	private string _errorText = string.Empty;

	private bool _hidHideCloaked;

	private bool _overlayInputMuted;
	private bool _virtualOutputReady;
	private JoyConButtons _blockedUntilRelease;
	private long _inputEpoch;

	private string _lastEffectiveRoute = "idle";

	private bool _mouseLeftDown;

	private bool _mouseRightDown;

	private bool _mouseMiddleDown;

	private readonly HashSet<ushort> _heldVks = new HashSet<ushort>();

	private JoyConButtons _prevButtons;

	private long _lastScrollTick;

	private long _lastButtonWheelTick;

	private JoyConLiveButtonsDto _liveButtons = new JoyConLiveButtonsDto();

	private CancellationTokenSource? _cts;

	private Thread? _worker;

	private bool _disposed;

	private static readonly (string Key, JoyConButtons Flag)[] PhysicalKeyFlags = new(string, JoyConButtons)[18]
	{
		("UP", JoyConButtons.Up),
		("DOWN", JoyConButtons.Down),
		("LEFT", JoyConButtons.Left),
		("RIGHT", JoyConButtons.Right),
		("MINUS", JoyConButtons.Minus),
		("LSTICK", JoyConButtons.LStick),
		("L", JoyConButtons.L),
		("ZL", JoyConButtons.ZL),
		("CAPTURE", JoyConButtons.Capture),
		("B", JoyConButtons.B),
		("A", JoyConButtons.A),
		("Y", JoyConButtons.Y),
		("X", JoyConButtons.X),
		("PLUS", JoyConButtons.Plus),
		("HOME", JoyConButtons.Home),
		("RSTICK", JoyConButtons.RStick),
		("R", JoyConButtons.R),
		("ZR", JoyConButtons.ZR)
	};

	[DllImport("user32.dll", SetLastError = true)]
	private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

	public JoyConMergeService(HidHideAutomationService hidHide, Func<(bool IsGameRunning, string ExeName)> activeProcessProbe, bool enableHardware = true, Action? onScreenshotRequested = null)
	{
		_hidHide = hidHide;
		_activeProcessProbe = activeProcessProbe;
		_enableHardware = enableHardware;
		_onScreenshotRequested = onScreenshotRequested;
		_gamepad = new ViGEmVirtualGamepad(XInputInterop.SetIgnoredJoyConVirtualSlot);
		_gamepad.RumbleReceived += OnRumbleReceived;
	}

	public void ApplySettings(AppSettings settings)
	{
		if (settings == null)
		{
			return;
		}
		bool flag;
		bool flag2;
		lock (_gate)
		{
			string text = (string.Equals(settings.JoyConOutputProfile, "ds4", StringComparison.OrdinalIgnoreCase) ? "ds4" : "xbox");
			flag = !string.Equals(_outputProfile, text, StringComparison.OrdinalIgnoreCase);
			_enabled = settings.JoyConMergeEnabled && settings.DisabledModules?.Contains("gamepad", StringComparer.OrdinalIgnoreCase) != true;
			_outputProfile = text;
			_swapAbxy = settings.JoyConSwapAbxy;
			_rawGyro = settings.JoyConRawGyro;
			_rumbleEnabled = settings.JoyConRumbleEnabled;
			_autoHidHide = settings.JoyConAutoHidHide;
			_routingMode = NormalizeRoutingMode(settings.JoyConRoutingMode);
			_mouseSensitivity = Math.Clamp(settings.JoyConMouseSensitivity, 30, 250);
			_mouseDeadzone = Math.Clamp(settings.JoyConMouseDeadzone, 5, 40);
			_mouseScrollMs = Math.Clamp(settings.JoyConMouseScrollMs, 40, 300);
			var before = _pairs.FirstOrDefault();
			_pairs = (settings.JoyConPairs ?? new List<JoyConPairConfig>()).ToList();
			if (!SameActivePair(before, _pairs.FirstOrDefault())) ResetPairLocked();
			_appRules = (settings.JoyConAppRules ?? new List<JoyConAppRule>()).ToList();
			_desktopBindings = JoyConButtonMappings.Normalize(settings.JoyConDesktopBindings, isGame: false);
			_gameBindings = JoyConButtonMappings.Normalize(settings.JoyConGameBindings, isGame: true);
			flag2 = _enabled && _enableHardware && !_disposed;
		}
		if (!flag2)
		{
			StopWorker();
			return;
		}
		if (flag)
		{
			lock (_gate) _virtualOutputReady = false;
			_gamepad.Disconnect();
		}
		EnsureWorkerStarted();
	}

	public List<JoyConDeviceDto> ScanDevices()
	{
		List<JoyConDeviceDto> list = (_enableHardware ? JoyConHidTransport.EnumerateDevices() : new List<JoyConDeviceDto>());
		lock (_gate)
		{
			foreach (JoyConDeviceDto d in list)
			{
				JoyConPairConfig? joyConPairConfig = _pairs.FirstOrDefault((JoyConPairConfig p) => string.Equals(p.LeftDeviceId, d.DeviceId, StringComparison.OrdinalIgnoreCase) || string.Equals(p.RightDeviceId, d.DeviceId, StringComparison.OrdinalIgnoreCase));
				d.PairedId = joyConPairConfig?.PairId ?? string.Empty;
				if (_leftDevice != null && string.Equals(_leftDevice.DeviceId, d.DeviceId, StringComparison.OrdinalIgnoreCase))
				{
					d.BatteryPercent = _leftDevice.BatteryPercent;
					d.BatteryLevelText = _leftDevice.BatteryLevelText;
					d.Charging = _leftDevice.Charging;
					d.Calibrated = _leftDevice.Calibrated;
				}
				else if (_rightDevice != null && string.Equals(_rightDevice.DeviceId, d.DeviceId, StringComparison.OrdinalIgnoreCase))
				{
					d.BatteryPercent = _rightDevice.BatteryPercent;
					d.BatteryLevelText = _rightDevice.BatteryLevelText;
					d.Charging = _rightDevice.Charging;
					d.Calibrated = _rightDevice.Calibrated;
				}
			}
			_scannedDevices = list;
			return list.ToList();
		}
	}

	public (bool Ok, string Message) Pair(string? leftId, string? rightId, string modeRaw, out string pairId)
	{
		string? leftId2 = leftId;
		string? rightId2 = rightId;
		pairId = Guid.NewGuid().ToString("N").Substring(0, 8);
		string? text = modeRaw?.ToLowerInvariant();
		JoyConPairMode joyConPairMode = ((text == "single_left") ? JoyConPairMode.SingleLeft : ((text == "single_right") ? JoyConPairMode.SingleRight : JoyConPairMode.Combined));
		JoyConPairMode joyConPairMode2 = joyConPairMode;
		if (joyConPairMode2 == JoyConPairMode.Combined && (string.IsNullOrWhiteSpace(leftId2) || string.IsNullOrWhiteSpace(rightId2)))
		{
			return (Ok: false, Message: "左右合并需要同时选择一只 Joy-Con (L) 和一只 Joy-Con (R)");
		}
		if (joyConPairMode2 == JoyConPairMode.SingleLeft && string.IsNullOrWhiteSpace(leftId2))
		{
			return (Ok: false, Message: "请选择一只 Joy-Con (L)");
		}
		if (joyConPairMode2 == JoyConPairMode.SingleRight && string.IsNullOrWhiteSpace(rightId2))
		{
			return (Ok: false, Message: "请选择一只 Joy-Con (R)");
		}
		lock (_gate)
		{
			var before = _pairs.FirstOrDefault();
			_pairs.RemoveAll((JoyConPairConfig p) => (!string.IsNullOrWhiteSpace(leftId2) && string.Equals(p.LeftDeviceId, leftId2, StringComparison.OrdinalIgnoreCase)) || (!string.IsNullOrWhiteSpace(rightId2) && string.Equals(p.RightDeviceId, rightId2, StringComparison.OrdinalIgnoreCase)));
			_pairs.Insert(0, new JoyConPairConfig
			{
				PairId = pairId,
				LeftDeviceId = (leftId2 ?? string.Empty),
				RightDeviceId = (rightId2 ?? string.Empty),
				Mode = joyConPairMode2
			});
			if (!SameActivePair(before, _pairs.FirstOrDefault())) ResetPairLocked();
		}
		return (Ok: true, Message: (joyConPairMode2 == JoyConPairMode.Combined) ? "已完成 Joy-Con 左右合并配对" : "已设为单只横握模式");
	}

	private static bool SameActivePair(JoyConPairConfig? a, JoyConPairConfig? b)
	{
		return a == null || b == null ? a == b :
			a.Mode == b.Mode && string.Equals(a.LeftDeviceId, b.LeftDeviceId, StringComparison.OrdinalIgnoreCase) &&
			string.Equals(a.RightDeviceId, b.RightDeviceId, StringComparison.OrdinalIgnoreCase);
	}

	private void ResetPairLocked()
	{
		_inputEpoch++;
		ReleaseSyntheticInputsLocked();
		CloseHandlesLocked();
		SubmitNeutralReport();
		_nextLeftRetryTick = _nextRightRetryTick = 0;
		_blockedUntilRelease = (JoyConButtons)uint.MaxValue;
		_prevButtons = JoyConButtons.None;
	}

	private void SubmitNeutralReport()
	{
		if (_gamepad.IsConnected)
		{
			if (string.Equals(_outputProfile, "ds4", StringComparison.OrdinalIgnoreCase))
			{
				_gamepad.SubmitDs4ReportEx(new ViGEmDs4ReportEx
				{
					ThumbLX = 128,
					ThumbLY = 128,
					ThumbRX = 128,
					ThumbRY = 128,
					Buttons = 8
				});
			}
			else
			{
				_gamepad.SubmitReport(default(ViGEmXusbReport));
			}
		}
	}

	public void SetOverlayInputMuted(bool muted)
	{
		lock (_gate)
		{
			if (_overlayInputMuted == muted) return;
			_overlayInputMuted = muted;
			_inputEpoch++;
			if (muted)
			{
				ReleaseSyntheticInputsLocked();
				SubmitNeutralReport();
			}
			else
			{
				// Block any held physical button in the first fresh post-overlay sample.
				_blockedUntilRelease = (JoyConButtons)uint.MaxValue;
				_prevButtons = JoyConButtons.None;
			}
		}
	}

	public (bool Ok, string Message) Unpair(string pairId)
	{
		string pairId2 = pairId;
		lock (_gate)
		{
			if (_pairs.RemoveAll((JoyConPairConfig p) => string.Equals(p.PairId, pairId2, StringComparison.OrdinalIgnoreCase)) == 0)
			{
				return (Ok: false, Message: "未找到该配对记录");
			}
			ResetPairLocked();
		}
		ReleaseHidHideIfNeeded();
		return (Ok: true, Message: "已解除该组 Joy-Con 合并并恢复独立状态");
	}

	public List<JoyConPairConfig> GetPairsSnapshot()
	{
		lock (_gate)
		{
			return _pairs.ToList();
		}
	}

	public List<JoyConAppRule> GetAppRulesSnapshot()
	{
		lock (_gate)
		{
			return _appRules.ToList();
		}
	}

	public (bool Ok, string Message) CalibrateStick(string deviceId)
	{
		lock (_gate)
		{
			if (_leftDevice != null && string.Equals(_leftDevice.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) && _lastLeft != null)
			{
				_leftDevice.LeftCal.CenterX = _lastLeft.RawLeftX;
				_leftDevice.LeftCal.CenterY = _lastLeft.RawLeftY;
				_leftDevice.LeftCal.IsCustomLoaded = true;
				return (Ok: true, Message: "已将左摇杆当前位置设为新中心点");
			}
			if (_rightDevice != null && string.Equals(_rightDevice.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) && _lastRight != null)
			{
				_rightDevice.RightCal.CenterX = _lastRight.RawRightX;
				_rightDevice.RightCal.CenterY = _lastRight.RawRightY;
				_rightDevice.RightCal.IsCustomLoaded = true;
				return (Ok: true, Message: "已将右摇杆当前位置设为新中心点");
			}
		}
		return (Ok: false, Message: "未检测到该手柄的实时摇杆数据（请先连接并开启合并手柄）");
	}

	public (bool Ok, string Message) TestRumble(string side)
	{
		JoyConHidDevice? left;
		JoyConHidDevice? right;
		lock (_gate)
		{
			left = _leftDevice;
			right = _rightDevice;
		}
		if (left == null && right == null)
		{
			return (Ok: false, Message: "当前没有已连接的 Joy-Con");
		}
		byte[] rumble = JoyConHdRumbleEncoder.Encode(180, 120);
		byte[] stop = JoyConHdRumbleEncoder.NeutralFrame;
		bool flag = false;
		bool flag2;
		switch (side)
		{
		case "left":
		case "both":
		case null:
		case "":
			flag2 = true;
			break;
		default:
			flag2 = false;
			break;
		}
		if (flag2 && left != null)
		{
			flag |= left.SendRumble(rumble);
		}
		switch (side)
		{
		case "right":
		case "both":
		case null:
		case "":
			flag2 = true;
			break;
		default:
			flag2 = false;
			break;
		}
		if (flag2 && right != null)
		{
			flag |= right.SendRumble(rumble);
		}
		if (flag)
		{
			ThreadPool.QueueUserWorkItem(delegate
			{
				Thread.Sleep(220);
				left?.SendRumble(stop);
				right?.SendRumble(stop);
			});
			return (Ok: true, Message: "已发送测试震动脉冲");
		}
		return (Ok: false, Message: "震动指令写入失败");
	}

	public JoyConStatusDto GetStatus()
	{
		lock (_gate)
		{
			List<JoyConPairDto> pairs = _pairs.Select(delegate(JoyConPairConfig p)
			{
				bool flag = _leftDevice != null && string.Equals(_leftDevice.DeviceId, p.LeftDeviceId, StringComparison.OrdinalIgnoreCase);
				bool flag2 = _rightDevice != null && string.Equals(_rightDevice.DeviceId, p.RightDeviceId, StringComparison.OrdinalIgnoreCase);
				JoyConPairDto joyConPairDto = new JoyConPairDto
				{
					PairId = p.PairId,
					LeftDeviceId = p.LeftDeviceId,
					RightDeviceId = p.RightDeviceId
				};
				JoyConPairDto joyConPairDto2 = joyConPairDto;
				joyConPairDto2.Mode = p.Mode switch
				{
					JoyConPairMode.SingleLeft => "single_left", 
					JoyConPairMode.SingleRight => "single_right", 
					_ => "combined", 
				};
				joyConPairDto.LeftConnected = flag;
				joyConPairDto.RightConnected = flag2;
				joyConPairDto.LeftBatteryPercent = (flag ? _leftDevice?.BatteryPercent ?? -1 : (-1));
				joyConPairDto.RightBatteryPercent = (flag2 ? _rightDevice?.BatteryPercent ?? -1 : (-1));
				return joyConPairDto;
			}).ToList();
			return new JoyConStatusDto
			{
				Enabled = _enabled,
				ConnectedCount = ((_leftDevice != null) ? 1 : 0) + ((_rightDevice != null) ? 1 : 0),
				OutputProfile = _outputProfile,
				RoutingMode = _routingMode,
				ActiveRoute = _activeRoute,
				ActiveProcessName = _activeProcessName,
				ViGEmInstalled = (_enableHardware && ViGEmVirtualGamepad.IsDriverInstalled()),
				HidHideInstalled = (_enableHardware && ViGEmVirtualGamepad.IsHidHideInstalled()),
				HidHideCloaked = _hidHideCloaked,
				AssignedSlot = null,
				ErrorText = _errorText,
				Devices = _scannedDevices.ToList(),
				Pairs = pairs,
				AppRules = _appRules.ToList(),
				DesktopBindings = new Dictionary<string, string>(_desktopBindings, StringComparer.OrdinalIgnoreCase),
				GameBindings = new Dictionary<string, string>(_gameBindings, StringComparer.OrdinalIgnoreCase),
				LiveButtons = new JoyConLiveButtonsDto
				{
					Pressed = _liveButtons.Pressed.ToList(),
					LeftStickX = _liveButtons.LeftStickX,
					LeftStickY = _liveButtons.LeftStickY,
					RightStickX = _liveButtons.RightStickX,
					RightStickY = _liveButtons.RightStickY
				}
			};
		}
	}

	private static string NormalizeRoutingMode(string? raw)
	{
		string text = (raw ?? string.Empty).Trim().ToLowerInvariant();
		if (!(text == "gamepad_only"))
		{
			if (text == "desktop_mouse_only")
			{
				return "desktop_mouse_only";
			}
			return "auto_desktop_mouse";
		}
		return "gamepad_only";
	}

	private void EnsureWorkerStarted()
	{
		lock (_gate)
		{
			if (_worker == null || !_worker.IsAlive)
			{
				_cts = new CancellationTokenSource();
				CancellationToken ct = _cts.Token;
				_worker = new Thread((ThreadStart)delegate
				{
					WorkerLoop(ct);
				})
				{
					IsBackground = true,
					Name = "MaxTool.JoyConMerge"
				};
				_worker.Start();
			}
		}
	}

	private void StopWorker()
	{
		CancellationTokenSource? cts;
		Thread? worker;
		lock (_gate)
		{
			cts = _cts;
			worker = _worker;
			_cts = null;
			_worker = null;
		}
		if (cts != null)
		{
			try
			{
				cts.Cancel();
			}
			catch
			{
			}
		}
		if (worker != null && worker.IsAlive)
		{
			try
			{
				worker.Join(600);
			}
			catch
			{
			}
		}
		cts?.Dispose();
		lock (_gate)
		{
			ReleaseSyntheticInputsLocked();
			CloseHandlesLocked();
			_activeRoute = "idle";
			_prevButtons = JoyConButtons.None;
			_liveButtons = new JoyConLiveButtonsDto();
		}
		try
		{
			lock (_gate) _virtualOutputReady = false;
			_gamepad.Disconnect();
		}
		catch
		{
		}
		ReleaseHidHideIfNeeded();
	}

	private void WorkerLoop(CancellationToken ct)
	{
		byte[] array = new byte[64];
		long num = 0L;
		while (!ct.IsCancellationRequested)
		{
			try
			{
				long tickCount = Environment.TickCount64;
				if (tickCount >= num)
				{
					num = tickCount + 2000;
					RefreshPairedConnections();
				}
				JoyConHidDevice? joyConHidDevice;
				JoyConHidDevice? joyConHidDevice2;
				JoyConPairConfig? joyConPairConfig;
				string outputProfile;
				bool swapAbxy;
				bool rawGyro;
				string routingMode;
				List<JoyConAppRule> rules;
				long inputEpoch;
				lock (_gate)
				{
					inputEpoch = _inputEpoch;
					joyConHidDevice = _leftDevice;
					joyConHidDevice2 = _rightDevice;
					joyConPairConfig = _pairs.FirstOrDefault();
					outputProfile = _outputProfile;
					swapAbxy = _swapAbxy;
					rawGyro = _rawGyro;
					routingMode = _routingMode;
					rules = _appRules.ToList();
				}
				if (joyConHidDevice == null && joyConHidDevice2 == null)
				{
					lock (_gate)
					{
						_activeRoute = "idle";
					}
					Thread.Sleep(250);
					continue;
				}
				if (joyConHidDevice != null)
				{
					int num2 = joyConHidDevice.ReadReport(array, 8);
					if (num2 < 0)
					{
						lock (_gate)
						{
							if (!ReferenceEquals(_leftDevice, joyConHidDevice)) continue;
							_leftDevice?.Dispose();
							_leftDevice = null;
							_lastLeft = null;
							_lastLeftReportTick = 0L;
						}
						joyConHidDevice = null;
					}
					else if (num2 >= 12)
					{
						JoyConParsedReport? joyConParsedReport = JoyConReportParser.ParseReport0x30(array.AsSpan(0, num2));
						if (joyConParsedReport != null)
						{
							joyConHidDevice.BatteryPercent = joyConParsedReport.BatteryPercent;
							joyConHidDevice.BatteryLevelText = JoyConReportParser.BatteryLevelToText(joyConParsedReport.BatteryLevel, joyConParsedReport.Charging);
							joyConHidDevice.Charging = joyConParsedReport.Charging;
							lock (_gate)
							{
								if (inputEpoch != _inputEpoch || !ReferenceEquals(_leftDevice, joyConHidDevice)) continue;
								_lastLeft = joyConParsedReport;
								_lastLeftReportTick = Environment.TickCount64;
							}
						}
					}
				}
				if (joyConHidDevice2 != null)
				{
					int num3 = joyConHidDevice2.ReadReport(array, 8);
					if (num3 < 0)
					{
						lock (_gate)
						{
							if (!ReferenceEquals(_rightDevice, joyConHidDevice2)) continue;
							_rightDevice?.Dispose();
							_rightDevice = null;
							_lastRight = null;
							_lastRightReportTick = 0L;
						}
						joyConHidDevice2 = null;
					}
					else if (num3 >= 12)
					{
						JoyConParsedReport? joyConParsedReport2 = JoyConReportParser.ParseReport0x30(array.AsSpan(0, num3));
						if (joyConParsedReport2 != null)
						{
							joyConHidDevice2.BatteryPercent = joyConParsedReport2.BatteryPercent;
							joyConHidDevice2.BatteryLevelText = JoyConReportParser.BatteryLevelToText(joyConParsedReport2.BatteryLevel, joyConParsedReport2.Charging);
							joyConHidDevice2.Charging = joyConParsedReport2.Charging;
							lock (_gate)
							{
								if (inputEpoch != _inputEpoch || !ReferenceEquals(_rightDevice, joyConHidDevice2)) continue;
								_lastRight = joyConParsedReport2;
								_lastRightReportTick = Environment.TickCount64;
							}
						}
					}
				}
				(bool, string) tuple = _activeProcessProbe();
				bool item = tuple.Item1;
				string item2 = tuple.Item2;
				string text = ResolveEffectiveRoute(routingMode, item, item2, rules);
				lock (_gate)
				{
					_activeRoute = text;
					_activeProcessName = item2 ?? string.Empty;
				}
				long tickCount2 = Environment.TickCount64;
				bool flag = false;
				bool flag2 = false;
				JoyConParsedReport? lastLeft;
				JoyConParsedReport? lastRight;
				lock (_gate)
				{
					if (_lastLeft != null && (_lastLeftReportTick <= 0 || tickCount2 - _lastLeftReportTick > 250))
					{
						_lastLeft = null;
						flag = true;
					}
					if (_lastRight != null && (_lastRightReportTick <= 0 || tickCount2 - _lastRightReportTick > 250))
					{
						_lastRight = null;
						flag2 = true;
					}
					lastLeft = _lastLeft;
					lastRight = _lastRight;
				}
				if (flag || flag2)
				{
					lock (_gate)
					{
						ReleaseSyntheticInputsLocked();
					}
				}
				double num4;
				double num5;
				if (lastLeft != null && joyConHidDevice != null)
				{
					(num4, num5) = joyConHidDevice.LeftCal.Normalize(lastLeft.RawLeftX, lastLeft.RawLeftY);
				}
				else
				{
					num4 = 0.0;
					num5 = 0.0;
				}
				double num6;
				double num7;
				if (lastRight != null && joyConHidDevice2 != null)
				{
					(num6, num7) = joyConHidDevice2.RightCal.Normalize(lastRight.RawRightX, lastRight.RawRightY);
				}
				else
				{
					num6 = 0.0;
					num7 = 0.0;
				}
				JoyConButtons joyConButtons = (lastLeft?.Buttons ?? JoyConButtons.None) | (lastRight?.Buttons ?? JoyConButtons.None);
				if (joyConPairConfig != null && joyConPairConfig.Mode == JoyConPairMode.SingleLeft && lastLeft != null)
				{
					(num4, num5) = JoyConReportParser.RotateSingleSidewaysStick(num4, num5, JoyConSide.Left);
				}
				else if (joyConPairConfig != null && joyConPairConfig.Mode == JoyConPairMode.SingleRight && lastRight != null)
				{
					(double X, double Y) tuple5 = JoyConReportParser.RotateSingleSidewaysStick(num6, num7, JoyConSide.Right);
					num4 = tuple5.X;
					num5 = tuple5.Y;
					num6 = 0.0;
					num7 = 0.0;
				}
				lock (_gate)
				{
				if (inputEpoch != _inputEpoch) continue;
				UpdateLiveSnapshot(joyConButtons, num4, num5, num6, num7);
				if (_overlayInputMuted)
				{
					_prevButtons = joyConButtons;
					continue;
				}
				joyConButtons = FilterHeldButtons(ref _blockedUntilRelease, joyConButtons);
				if (!string.Equals(text, _lastEffectiveRoute, StringComparison.Ordinal))
				{
					lock (_gate)
					{
						ReleaseSyntheticInputsLocked();
					}
					if (_lastEffectiveRoute == "gamepad")
					{
						SubmitNeutralReport();
					}
					if (text != "gamepad") { _virtualOutputReady = false; ReleaseHidHideIfNeeded(); }
					_lastEffectiveRoute = text;
				}
				if (text == "desktop_mouse")
				{
					SendDesktopMouseStep(num4, num5, num7, joyConButtons);
				}
				else
				{
					SubmitVirtualGamepad(outputProfile, swapAbxy, rawGyro, joyConButtons, num4, num5, num6, num7, lastRight?.ImuSamples ?? lastLeft?.ImuSamples);
				}
				_prevButtons = joyConButtons;
				}
			}
			catch (Exception ex)
			{
				lock (_gate)
				{
					_errorText = ex.Message;
				}
				Thread.Sleep(200);
			}
		}
	}

	private static string ResolveEffectiveRoute(string mode, bool isGameRunning, string? exeName, List<JoyConAppRule> rules)
	{
		string? exeName2 = exeName;
		if (!string.IsNullOrWhiteSpace(exeName2))
		{
			JoyConAppRule? joyConAppRule = rules.FirstOrDefault((JoyConAppRule r) => !string.IsNullOrWhiteSpace(r.ExeName) && string.Equals(r.ExeName.Trim(), exeName2.Trim(), StringComparison.OrdinalIgnoreCase));
			if (joyConAppRule != null)
			{
				if (string.Equals(joyConAppRule.Route, "gamepad", StringComparison.OrdinalIgnoreCase))
				{
					return "gamepad";
				}
				if (string.Equals(joyConAppRule.Route, "mouse", StringComparison.OrdinalIgnoreCase))
				{
					return "desktop_mouse";
				}
			}
		}
		if (mode == "gamepad_only")
		{
			return "gamepad";
		}
		if (mode == "desktop_mouse_only")
		{
			return "desktop_mouse";
		}
		if (!isGameRunning)
		{
			return "desktop_mouse";
		}
		return "gamepad";
	}

	private void RefreshPairedConnections()
	{
		long tickCount = Environment.TickCount64;
		List<JoyConDeviceDto> list = JoyConHidTransport.EnumerateDevices();
		List<string> list2 = new List<string>();
		bool flag = false;
		bool flag3;
		lock (_gate)
		{
			_scannedDevices = list;
			JoyConPairConfig? pair = _pairs.FirstOrDefault();
			bool flag2 = Round2InputPolicy.CanOwnPairCloak(_enabled, _autoHidHide, pair != null, _lastEffectiveRoute, _virtualOutputReady, _gamepad.IsConnected);
			flag3 = !flag2 && (_lastCloakRequested || _hidHideCloaked || _lastCloakedPaths.Count > 0 || _hidHide.HasTargetedLease);
			_lastCloakRequested = flag2;
			if (pair != null)
			{
				if (_leftDevice == null && tickCount >= _nextLeftRetryTick && (pair.Mode == JoyConPairMode.Combined || pair.Mode == JoyConPairMode.SingleLeft))
				{
					JoyConDeviceDto? joyConDeviceDto = list.FirstOrDefault((JoyConDeviceDto d) => string.Equals(d.Side, "left", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrWhiteSpace(pair.LeftDeviceId) || string.Equals(d.DeviceId, pair.LeftDeviceId, StringComparison.OrdinalIgnoreCase)));
					// A same-side anonymous device does not establish pair identity.
                    if (joyConDeviceDto != null)
					{
						JoyConHidDevice? joyConHidDevice = JoyConHidTransport.OpenDevice(joyConDeviceDto);
						if (joyConHidDevice != null)
						{
							if (joyConHidDevice.InitializeStandardFullMode())
							{
								_leftDevice = joyConHidDevice;
								_lastLeftReportTick = tickCount;
								if (_errorText.Contains("初始化失败", StringComparison.Ordinal))
								{
									_errorText = string.Empty;
								}
							}
							else
							{
								joyConHidDevice.Dispose();
								_nextLeftRetryTick = tickCount + 4000;
								_errorText = "左侧 Joy-Con 初始化失败，稍后自动重试";
							}
						}
					}
				}
				if (_rightDevice == null && tickCount >= _nextRightRetryTick && (pair.Mode == JoyConPairMode.Combined || pair.Mode == JoyConPairMode.SingleRight))
				{
					JoyConDeviceDto? joyConDeviceDto2 = list.FirstOrDefault((JoyConDeviceDto d) => string.Equals(d.Side, "right", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrWhiteSpace(pair.RightDeviceId) || string.Equals(d.DeviceId, pair.RightDeviceId, StringComparison.OrdinalIgnoreCase)));
					// A same-side anonymous device does not establish pair identity.
                    if (joyConDeviceDto2 != null)
					{
						JoyConHidDevice? joyConHidDevice2 = JoyConHidTransport.OpenDevice(joyConDeviceDto2);
						if (joyConHidDevice2 != null)
						{
							if (joyConHidDevice2.InitializeStandardFullMode())
							{
								_rightDevice = joyConHidDevice2;
								_lastRightReportTick = tickCount;
								if (_errorText.Contains("初始化失败", StringComparison.Ordinal))
								{
									_errorText = string.Empty;
								}
							}
							else
							{
								joyConHidDevice2.Dispose();
								_nextRightRetryTick = tickCount + 4000;
								_errorText = "右侧 Joy-Con 初始化失败，稍后自动重试";
							}
						}
					}
				}
			}
			if (_leftDevice != null)
			{
				list2.Add(_leftDevice.DevicePath);
			}
			if (_rightDevice != null)
			{
				list2.Add(_rightDevice.DevicePath);
			}
			if (flag2 && list2.Count > 0 && (!_hidHideCloaked || !_lastCloakedPaths.SetEquals(list2)) && tickCount >= _nextCloakRetryTick)
			{
				flag = true;
			}
		}
		if (flag3)
		{
			ReleaseHidHideIfNeeded();
		}
		else
		{
			if (!flag)
			{
				return;
			}
			bool flag4 = _hidHide.ApplyTargetedDeviceCloak(list2);
			lock (_gate)
			{
				_hidHideCloaked = flag4;
				if (flag4 && !Round2InputPolicy.CanOwnPairCloak(_enabled, _autoHidHide, _pairs.FirstOrDefault() != null, _lastEffectiveRoute, _virtualOutputReady, _gamepad.IsConnected))
				{
					ReleaseHidHideIfNeeded(); // module or virtual endpoint changed while the request was outstanding
					return;
				}
				if (flag4)
				{
					_lastCloakedPaths.Clear();
					foreach (string item in list2)
					{
						_lastCloakedPaths.Add(item);
					}
					_nextCloakRetryTick = 0L;
					if (_errorText.Contains("HidHide", StringComparison.Ordinal))
					{
						_errorText = string.Empty;
					}
				}
				else
				{
					_nextCloakRetryTick = tickCount + 5000;
					_errorText = "HidHide 隐身未生效，请确认已安装且未被客户端占用";
				}
			}
		}
	}

	private static bool TryParseVkAction(string action, out ushort vk)
	{
		vk = 0;
		if (action.StartsWith("vk:", StringComparison.OrdinalIgnoreCase))
		{
			string text = action.Substring(3).Trim();
			if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
			{
				text = text.Substring(2);
			}
			if (ushort.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vk) && vk > 0)
			{
				return vk < 256;
			}
			return false;
		}
		return false;
	}

	private void TriggerScreenshot()
	{
		if (_onScreenshotRequested != null)
		{
			ThreadPool.QueueUserWorkItem(delegate
			{
				try
				{
					_onScreenshotRequested();
				}
				catch
				{
				}
			});
		}
		else
		{
			SendKeyTap(44);
		}
	}

	private void SubmitVirtualGamepad(string outputProfile, bool swapAbxy, bool rawGyro, JoyConButtons b, double lx, double ly, double rx, double ry, JoyConImuSample[]? imu)
	{
		bool flag = string.Equals(outputProfile, "ds4", StringComparison.OrdinalIgnoreCase);
		if (!_gamepad.IsConnected)
		{
			if (!_gamepad.TryConnect(flag, out string failure))
			{
				lock (_gate)
				{
					_virtualOutputReady = false;
					ReleaseHidHideIfNeeded();
					_errorText = failure;
					return;
				}
			}
			lock (_gate)
			{
				_errorText = string.Empty;
			}
		}
		Dictionary<string, string> gameBindings;
		lock (_gate)
		{
			gameBindings = _gameBindings;
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		HashSet<ushort> hashSet2 = new HashSet<ushort>();
		JoyConButtons joyConButtons = b & ~_prevButtons;
		(string, JoyConButtons)[] physicalKeyFlags = PhysicalKeyFlags;
		for (int i = 0; i < physicalKeyFlags.Length; i++)
		{
			(string, JoyConButtons) tuple = physicalKeyFlags[i];
			string item = tuple.Item1;
			JoyConButtons item2 = tuple.Item2;
			bool flag2 = (b & item2) != 0;
			bool flag3 = (joyConButtons & item2) != 0;
			if ((!flag2 && !flag3) || !gameBindings.TryGetValue(item, out var value) || string.IsNullOrWhiteSpace(value) || value == "none")
			{
				continue;
			}
			ushort vk;
			if (value.StartsWith("gp:", StringComparison.OrdinalIgnoreCase))
			{
				if (flag2)
				{
					hashSet.Add(value.Substring(3).ToUpperInvariant());
				}
			}
			else if (string.Equals(value, "screenshot", StringComparison.OrdinalIgnoreCase))
			{
				if (flag3)
				{
					TriggerScreenshot();
				}
			}
			else if (TryParseVkAction(value, out vk) && flag2)
			{
				hashSet2.Add(vk);
			}
		}
		if (swapAbxy)
		{
			bool num = hashSet.Contains("A");
			bool num2 = hashSet.Contains("B");
			bool flag4 = hashSet.Contains("X");
			bool flag5 = hashSet.Contains("Y");
			hashSet.Remove("A");
			hashSet.Remove("B");
			hashSet.Remove("X");
			hashSet.Remove("Y");
			if (num2)
			{
				hashSet.Add("A");
			}
			if (num)
			{
				hashSet.Add("B");
			}
			if (flag5)
			{
				hashSet.Add("X");
			}
			if (flag4)
			{
				hashSet.Add("Y");
			}
		}
		lock (_gate)
		{
			SyncHeldVksLocked(hashSet2);
		}
		bool flag6 = hashSet.Contains("A");
		bool flag7 = hashSet.Contains("B");
		bool flag8 = hashSet.Contains("X");
		bool flag9 = hashSet.Contains("Y");
		bool flag10 = hashSet.Contains("UP");
		bool flag11 = hashSet.Contains("DOWN");
		bool flag12 = hashSet.Contains("LEFT");
		bool flag13 = hashSet.Contains("RIGHT");
		if (flag)
		{
			ushort num3 = 8;
			if (flag10 && flag13)
			{
				num3 = 1;
			}
			else if (flag13 && flag11)
			{
				num3 = 3;
			}
			else if (flag11 && flag12)
			{
				num3 = 5;
			}
			else if (flag12 && flag10)
			{
				num3 = 7;
			}
			else if (flag10)
			{
				num3 = 0;
			}
			else if (flag13)
			{
				num3 = 2;
			}
			else if (flag11)
			{
				num3 = 4;
			}
			else if (flag12)
			{
				num3 = 6;
			}
			ushort num4 = num3;
			if (flag6)
			{
				num4 = (ushort)(num4 | 0x20u);
			}
			if (flag7)
			{
				num4 = (ushort)(num4 | 0x40u);
			}
			if (flag8)
			{
				num4 = (ushort)(num4 | 0x10u);
			}
			if (flag9)
			{
				num4 = (ushort)(num4 | 0x80u);
			}
			if (hashSet.Contains("LB"))
			{
				num4 = (ushort)(num4 | 0x100u);
			}
			if (hashSet.Contains("RB"))
			{
				num4 = (ushort)(num4 | 0x200u);
			}
			if (hashSet.Contains("LT"))
			{
				num4 = (ushort)(num4 | 0x400u);
			}
			if (hashSet.Contains("RT"))
			{
				num4 = (ushort)(num4 | 0x800u);
			}
			if (hashSet.Contains("BACK"))
			{
				num4 = (ushort)(num4 | 0x1000u);
			}
			if (hashSet.Contains("START"))
			{
				num4 = (ushort)(num4 | 0x2000u);
			}
			if (hashSet.Contains("L3"))
			{
				num4 = (ushort)(num4 | 0x4000u);
			}
			if (hashSet.Contains("R3"))
			{
				num4 = (ushort)(num4 | 0x8000u);
			}
			JoyConImuSample joyConImuSample = ((rawGyro && imu != null && imu.Length != 0) ? imu[^1] : default(JoyConImuSample));
			_virtualOutputReady = _gamepad.SubmitDs4ReportEx(new ViGEmDs4ReportEx
			{
				ThumbLX = (byte)Math.Clamp((int)Math.Round((lx + 1.0) * 127.5), 0, 255),
				ThumbLY = (byte)Math.Clamp((int)Math.Round((1.0 - ly) * 127.5), 0, 255),
				ThumbRX = (byte)Math.Clamp((int)Math.Round((rx + 1.0) * 127.5), 0, 255),
				ThumbRY = (byte)Math.Clamp((int)Math.Round((1.0 - ry) * 127.5), 0, 255),
				Buttons = num4,
				Special = (hashSet.Contains("GUIDE") ? ((byte)1) : ((byte)0)),
				TriggerL = (byte)(hashSet.Contains("LT") ? 255u : 0u),
				TriggerR = (byte)(hashSet.Contains("RT") ? 255u : 0u),
				GyroX = joyConImuSample.GyroX,
				GyroY = joyConImuSample.GyroY,
				GyroZ = joyConImuSample.GyroZ,
				AccelX = joyConImuSample.AccelX,
				AccelY = joyConImuSample.AccelY,
				AccelZ = joyConImuSample.AccelZ,
				Reserved1 = new byte[5],
				Reserved2 = new byte[2],
				TouchAndPadding = new byte[30]
			});
		}
		else
		{
			ushort num5 = 0;
			if (flag10)
			{
				num5 = (ushort)(num5 | 1u);
			}
			if (flag11)
			{
				num5 = (ushort)(num5 | 2u);
			}
			if (flag12)
			{
				num5 = (ushort)(num5 | 4u);
			}
			if (flag13)
			{
				num5 = (ushort)(num5 | 8u);
			}
			if (hashSet.Contains("START"))
			{
				num5 = (ushort)(num5 | 0x10u);
			}
			if (hashSet.Contains("BACK"))
			{
				num5 = (ushort)(num5 | 0x20u);
			}
			if (hashSet.Contains("L3"))
			{
				num5 = (ushort)(num5 | 0x40u);
			}
			if (hashSet.Contains("R3"))
			{
				num5 = (ushort)(num5 | 0x80u);
			}
			if (hashSet.Contains("LB"))
			{
				num5 = (ushort)(num5 | 0x100u);
			}
			if (hashSet.Contains("RB"))
			{
				num5 = (ushort)(num5 | 0x200u);
			}
			if (hashSet.Contains("GUIDE"))
			{
				num5 = (ushort)(num5 | 0x400u);
			}
			if (flag6)
			{
				num5 = (ushort)(num5 | 0x1000u);
			}
			if (flag7)
			{
				num5 = (ushort)(num5 | 0x2000u);
			}
			if (flag8)
			{
				num5 = (ushort)(num5 | 0x4000u);
			}
			if (flag9)
			{
				num5 = (ushort)(num5 | 0x8000u);
			}
			_virtualOutputReady = _gamepad.SubmitReport(new ViGEmXusbReport
			{
				Buttons = num5,
				LeftTrigger = (byte)(hashSet.Contains("LT") ? 255u : 0u),
				RightTrigger = (byte)(hashSet.Contains("RT") ? 255u : 0u),
				ThumbLX = (short)Math.Clamp((int)Math.Round(lx * 32767.0), -32768, 32767),
				ThumbLY = (short)Math.Clamp((int)Math.Round(ly * 32767.0), -32768, 32767),
				ThumbRX = (short)Math.Clamp((int)Math.Round(rx * 32767.0), -32768, 32767),
				ThumbRY = (short)Math.Clamp((int)Math.Round(ry * 32767.0), -32768, 32767)
			});
		}
		if (!_virtualOutputReady) ReleaseHidHideIfNeeded();
	}

	private void SendDesktopMouseStep(double lx, double ly, double ry, JoyConButtons b)
	{
		double num = (double)_mouseDeadzone / 100.0;
		double num2 = (double)_mouseSensitivity / 100.0 * 14.0;
		int num3 = ((Math.Abs(lx) > num) ? ((int)Math.Round(lx * num2)) : 0);
		int num4 = ((Math.Abs(ly) > num) ? ((int)Math.Round((0.0 - ly) * num2)) : 0);
		if (num3 != 0 || num4 != 0)
		{
			SendMouseInput(1u, num3, num4, 0u);
		}
		Dictionary<string, string> desktopBindings;
		lock (_gate)
		{
			desktopBindings = _desktopBindings;
		}
		bool flag = false;
		bool flag2 = false;
		bool flag3 = false;
		bool flag4 = false;
		bool flag5 = false;
		HashSet<ushort> hashSet = new HashSet<ushort>();
		JoyConButtons joyConButtons = b & ~_prevButtons;
		(string, JoyConButtons)[] physicalKeyFlags = PhysicalKeyFlags;
		for (int i = 0; i < physicalKeyFlags.Length; i++)
		{
			(string, JoyConButtons) tuple = physicalKeyFlags[i];
			string item = tuple.Item1;
			JoyConButtons item2 = tuple.Item2;
			bool flag6 = (b & item2) != 0;
			bool flag7 = (joyConButtons & item2) != 0;
			if ((!flag6 && !flag7) || !desktopBindings.TryGetValue(item, out var value) || string.IsNullOrWhiteSpace(value) || value == "none")
			{
				continue;
			}
			switch (value.ToLowerInvariant())
			{
			case "mouse_left":
				if (flag6)
				{
					flag = true;
				}
				break;
			case "mouse_right":
				if (flag6)
				{
					flag2 = true;
				}
				break;
			case "mouse_middle":
				if (flag6)
				{
					flag3 = true;
				}
				break;
			case "wheel_up":
				if (flag6)
				{
					flag4 = true;
				}
				break;
			case "wheel_down":
				if (flag6)
				{
					flag5 = true;
				}
				break;
			case "screenshot":
				if (flag7)
				{
					TriggerScreenshot();
				}
				break;
			case "combo:alt_tab":
				if (flag7)
				{
					SendKeyCombo(18, 9);
				}
				break;
			case "combo:win_d":
				if (flag7)
				{
					SendKeyCombo(91, 68);
				}
				break;
			default:
			{
				if (TryParseVkAction(value, out var vk) && flag6)
				{
					hashSet.Add(vk);
				}
				break;
			}
			}
		}
		lock (_gate)
		{
			if (flag != _mouseLeftDown)
			{
				SendMouseInput(flag ? 2u : 4u, 0, 0, 0u);
				_mouseLeftDown = flag;
			}
			if (flag2 != _mouseRightDown)
			{
				SendMouseInput(flag2 ? 8u : 16u, 0, 0, 0u);
				_mouseRightDown = flag2;
			}
			if (flag3 != _mouseMiddleDown)
			{
				SendMouseInput(flag3 ? 32u : 64u, 0, 0, 0u);
				_mouseMiddleDown = flag3;
			}
			SyncHeldVksLocked(hashSet);
		}
		long tickCount = Environment.TickCount64;
		if (Math.Abs(ry) > num && tickCount - _lastScrollTick >= _mouseScrollMs)
		{
			_lastScrollTick = tickCount;
			int data = ((ry > 0.0) ? 120 : (-120));
			SendMouseInput(2048u, 0, 0, (uint)data);
		}
		if ((flag4 || flag5) && tickCount - _lastButtonWheelTick >= _mouseScrollMs)
		{
			_lastButtonWheelTick = tickCount;
			int data2 = (flag4 ? 120 : (-120));
			SendMouseInput(2048u, 0, 0, (uint)data2);
		}
	}

	private void SyncHeldVksLocked(HashSet<ushort> wantVks)
	{
		HashSet<ushort> wantVks2 = wantVks;
		if (_heldVks.Count > 0)
		{
			foreach (ushort item in _heldVks.Where((ushort v) => !wantVks2.Contains(v)).ToList())
			{
				SendKeyInput(item, up: true);
				_heldVks.Remove(item);
			}
		}
		foreach (ushort item2 in wantVks2)
		{
			if (_heldVks.Add(item2))
			{
				SendKeyInput(item2, up: false);
			}
		}
	}

	private static void SendMouseInput(uint flags, int dx, int dy, uint data)
	{
		INPUT[] pInputs = new INPUT[1]
		{
			new INPUT
			{
				type = 0u,
				U = new INPUTUNION
				{
					mi = new MOUSEINPUT
					{
						dx = dx,
						dy = dy,
						mouseData = data,
						dwFlags = flags
					}
				}
			}
		};
		SendInput(1u, pInputs, Marshal.SizeOf<INPUT>());
	}

	private static void SendKeyInput(ushort vk, bool up)
	{
		INPUT[] pInputs = new INPUT[1]
		{
			new INPUT
			{
				type = 1u,
				U = new INPUTUNION
				{
					ki = new KEYBDINPUT
					{
						wVk = vk,
						dwFlags = (up ? 2u : 0u)
					}
				}
			}
		};
		SendInput(1u, pInputs, Marshal.SizeOf<INPUT>());
	}

	private static void SendKeyTap(ushort vk)
	{
		SendKeyInput(vk, up: false);
		SendKeyInput(vk, up: true);
	}

	private static void SendKeyCombo(ushort modVk, ushort keyVk)
	{
		SendKeyInput(modVk, up: false);
		SendKeyInput(keyVk, up: false);
		SendKeyInput(keyVk, up: true);
		SendKeyInput(modVk, up: true);
	}

	private void ReleaseSyntheticInputsLocked()
	{
		if (_mouseLeftDown)
		{
			SendMouseInput(4u, 0, 0, 0u);
			_mouseLeftDown = false;
		}
		if (_mouseRightDown)
		{
			SendMouseInput(16u, 0, 0, 0u);
			_mouseRightDown = false;
		}
		if (_mouseMiddleDown)
		{
			SendMouseInput(64u, 0, 0, 0u);
			_mouseMiddleDown = false;
		}
		if (_heldVks.Count <= 0)
		{
			return;
		}
		foreach (ushort heldVk in _heldVks)
		{
			SendKeyInput(heldVk, up: true);
		}
		_heldVks.Clear();
	}

	private void UpdateLiveSnapshot(JoyConButtons b, double lx, double ly, double rx, double ry)
	{
		List<string> list = new List<string>(12);
		(string, JoyConButtons)[] physicalKeyFlags = PhysicalKeyFlags;
		for (int i = 0; i < physicalKeyFlags.Length; i++)
		{
			var (item, joyConButtons) = physicalKeyFlags[i];
			if ((b & joyConButtons) != 0)
			{
				list.Add(item);
			}
		}
		lock (_gate)
		{
			_liveButtons = new JoyConLiveButtonsDto
			{
				Pressed = list,
				LeftStickX = Math.Round(lx, 3),
				LeftStickY = Math.Round(ly, 3),
				RightStickX = Math.Round(rx, 3),
				RightStickY = Math.Round(ry, 3)
			};
		}
	}

	private void OnRumbleReceived(byte largeMotor, byte smallMotor)
	{
		if (_rumbleEnabled)
		{
			byte[] rumble = JoyConHdRumbleEncoder.Encode(largeMotor, smallMotor);
			_leftDevice?.SendRumble(rumble);
			_rightDevice?.SendRumble(rumble);
		}
	}

	private void ReleaseHidHideIfNeeded()
	{
		lock (_gate)
		{
			if (!_hidHideCloaked && _lastCloakedPaths.Count == 0 && !_hidHide.HasTargetedLease) return;
			long now = Environment.TickCount64;
			if (now < _nextCloakReleaseRetryTick) return;
			if (!_hidHide.ReleaseTargetedDeviceCloak())
			{
				_nextCloakReleaseRetryTick = now + 1500;
				_errorText = "Joy-Con 实体手柄恢复未确认，保留本功能的恢复记录。";
				return;
			}
			_hidHideCloaked = false;
			_lastCloakedPaths.Clear();
			_nextCloakRetryTick = 0;
			_nextCloakReleaseRetryTick = 0;
		}
	}

	internal static JoyConButtons FilterHeldButtons(ref JoyConButtons held, JoyConButtons buttons)
	{
		held &= buttons;
		return buttons & ~held;
	}

	private void CloseHandlesLocked()
	{
		try
		{
			_leftDevice?.Dispose();
		}
		catch
		{
		}
		try
		{
			_rightDevice?.Dispose();
		}
		catch
		{
		}
		_leftDevice = null;
		_rightDevice = null;
		_lastLeft = null;
		_lastRight = null;
		_lastLeftReportTick = 0L;
		_lastRightReportTick = 0L;
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			_disposed = true;
		}
		StopWorker();
		_gamepad.RumbleReceived -= OnRumbleReceived;
		_gamepad.Dispose();
	}
}
