using System;
using System.Collections.Generic;
using System.Globalization;
using MaxTool.Core.Models;

namespace MaxTool.Core.Services;

public sealed class GyroSignalProcessor
{
	public const double BasePixelsPerDegree = 14.0;

	public const double BaseStickFullScaleDegPerSec = 120.0;

	public const double MinSensitivity = 0.1;

	public const double MaxSensitivity = 15.0;

	private double _outPitch;

	private double _outYaw;

	private double _outRoll;

	private double _residualX;

	private double _residualY;

	private readonly OneEuroFilter _euroPitch = new OneEuroFilter();

	private readonly OneEuroFilter _euroYaw = new OneEuroFilter();

	private readonly OneEuroFilter _euroRoll = new OneEuroFilter();

	private bool _triggerWasDown;

	private bool _toggleEnabled;

	private bool _biasWindowOpen;

	private double _biasWindowLength = 1.8;

	private double _biasWindowElapsed;

	private double _biasAccumX;

	private double _biasAccumY;

	private double _biasAccumZ;

	private int _biasCount;

	private const ushort BitDpadUp = 1;

	private const ushort BitDpadDown = 2;

	private const ushort BitDpadLeft = 4;

	private const ushort BitDpadRight = 8;

	private const ushort BitStart = 16;

	private const ushort BitBack = 32;

	private const ushort BitLeftThumb = 64;

	private const ushort BitRightThumb = 128;

	private const ushort BitLeftShoulder = 256;

	private const ushort BitRightShoulder = 512;

	private const ushort BitA = 4096;

	private const ushort BitB = 8192;

	private const ushort BitX = 16384;

	private const ushort BitY = 32768;

	private static readonly Dictionary<string, ushort> PadButtonBits = new Dictionary<string, ushort>(StringComparer.Ordinal)
	{
		["dpad_up"] = 1,
		["dpad_down"] = 2,
		["dpad_left"] = 4,
		["dpad_right"] = 8,
		["start"] = 16,
		["back"] = 32,
		["ls"] = 64,
		["rs"] = 128,
		["lb"] = 256,
		["rb"] = 512,
		["a"] = 4096,
		["b"] = 8192,
		["x"] = 16384,
		["y"] = 32768
	};

	private static readonly string[] ActivationNames = new string[18]
	{
		"always", "lt", "rt", "lb", "rb", "ls", "rs", "a", "b", "x",
		"y", "start", "back", "dpad_up", "dpad_down", "dpad_left", "dpad_right", "lt_pause"
	};

	private static readonly HashSet<string> ActivationTokens = new HashSet<string>(ActivationNames, StringComparer.Ordinal);

	private static readonly Dictionary<string, string> ActivationCaptions = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["always"] = "常开",
		["lt"] = "LT",
		["rt"] = "RT",
		["lb"] = "LB",
		["rb"] = "RB",
		["ls"] = "L3",
		["rs"] = "R3",
		["dpad_up"] = "十字 ↑",
		["dpad_down"] = "十字 ↓",
		["dpad_left"] = "十字 ←",
		["dpad_right"] = "十字 →",
		["start"] = "Start",
		["back"] = "Back",
		["a"] = "手柄 A",
		["b"] = "手柄 B",
		["x"] = "手柄 X",
		["y"] = "手柄 Y",
		["lt_pause"] = "LT"
	};

	private static readonly (int Code, string Caption)[] NamedVirtualKeys = new(int, string)[37]
	{
		(8, "Backspace"),
		(9, "Tab"),
		(13, "Enter"),
		(20, "CapsLock"),
		(27, "Esc"),
		(32, "Space"),
		(33, "PgUp"),
		(34, "PgDn"),
		(35, "End"),
		(36, "Home"),
		(37, "←"),
		(38, "↑"),
		(39, "→"),
		(40, "↓"),
		(44, "PrtSc"),
		(45, "Insert"),
		(46, "Delete"),
		(91, "LWin"),
		(92, "RWin"),
		(128, "F17 (背键)"),
		(160, "LShift"),
		(161, "RShift"),
		(162, "LCtrl"),
		(163, "RCtrl"),
		(164, "LAlt"),
		(165, "RAlt"),
		(186, ";"),
		(187, "="),
		(188, ","),
		(189, "-"),
		(190, "."),
		(191, "/"),
		(192, "`"),
		(219, "["),
		(220, "\\"),
		(221, "]"),
		(222, "'")
	};

	private static readonly Dictionary<int, string> VirtualKeyCaptions = BuildVirtualKeyCaptions();

	public bool IsCalibrating => _biasWindowOpen;

	public bool IsToggleLatched => _toggleEnabled;

	public double CalibrationProgress
	{
		get
		{
			if (!_biasWindowOpen)
			{
				return 0.0;
			}
			return Math.Clamp(_biasWindowElapsed / Math.Max(0.1, _biasWindowLength), 0.0, 1.0);
		}
	}

	public bool EvaluateTriggerOutput(string? activation, string? triggerBehavior, bool rawKeyPressed)
	{
		string text = NormalizeActivation(activation);
		if (text == "always")
		{
			_triggerWasDown = false;
			return true;
		}
		if (text == "lt_pause")
		{
			_triggerWasDown = rawKeyPressed;
			return !rawKeyPressed;
		}
		string text2 = NormalizeTriggerBehavior(triggerBehavior);
		if (!(text2 == "hold_pause"))
		{
			if (text2 == "toggle")
			{
				if (rawKeyPressed && !_triggerWasDown)
				{
					_toggleEnabled = !_toggleEnabled;
				}
				_triggerWasDown = rawKeyPressed;
				return _toggleEnabled;
			}
			_triggerWasDown = rawKeyPressed;
			return rawKeyPressed;
		}
		_triggerWasDown = rawKeyPressed;
		return !rawKeyPressed;
	}

	public void ResetTriggerState()
	{
		_triggerWasDown = false;
		_toggleEnabled = false;
	}

	public void StartCalibration(double durationSeconds = 1.8)
	{
		_biasWindowOpen = true;
		_biasWindowLength = Math.Clamp(durationSeconds, 0.2, 10.0);
		_biasWindowElapsed = 0.0;
		_biasAccumX = 0.0;
		_biasAccumY = 0.0;
		_biasAccumZ = 0.0;
		_biasCount = 0;
		ResetFilterState();
	}

	public void CancelCalibration()
	{
		_biasWindowOpen = false;
		_biasWindowElapsed = 0.0;
		_biasAccumX = 0.0;
		_biasAccumY = 0.0;
		_biasAccumZ = 0.0;
		_biasCount = 0;
	}

	public GyroCalibrationUpdate FeedCalibrationSample(double rawX, double rawY, double rawZ, double dtSeconds)
	{
		if (!_biasWindowOpen)
		{
			return new GyroCalibrationUpdate(IsCalibrating: false, Completed: false, 0.0, 0.0, 0.0, 0.0, 0);
		}
		double num = (double.IsFinite(dtSeconds) ? Math.Clamp(dtSeconds, 0.001, 0.1) : 0.01);
		if (double.IsFinite(rawX) && double.IsFinite(rawY) && double.IsFinite(rawZ))
		{
			_biasAccumX += rawX;
			_biasAccumY += rawY;
			_biasAccumZ += rawZ;
			_biasCount++;
		}
		_biasWindowElapsed += num;
		if (((_biasWindowElapsed >= _biasWindowLength && _biasCount >= 10) || _biasCount >= 200) && _biasCount > 0)
		{
			double biasX = Math.Clamp(_biasAccumX / (double)_biasCount, -50.0, 50.0);
			double biasY = Math.Clamp(_biasAccumY / (double)_biasCount, -50.0, 50.0);
			double biasZ = Math.Clamp(_biasAccumZ / (double)_biasCount, -50.0, 50.0);
			int biasCount = _biasCount;
			_biasWindowOpen = false;
			return new GyroCalibrationUpdate(IsCalibrating: false, Completed: true, 1.0, biasX, biasY, biasZ, biasCount);
		}
		return new GyroCalibrationUpdate(IsCalibrating: true, Completed: false, CalibrationProgress, 0.0, 0.0, 0.0, _biasCount);
	}

	public void ResetFilterState()
	{
		_outYaw = 0.0;
		_outPitch = 0.0;
		_outRoll = 0.0;
		_residualX = 0.0;
		_residualY = 0.0;
		_euroPitch.Reset();
		_euroYaw.Reset();
		_euroRoll.Reset();
	}

	public GyroMouseOutput ProcessSample(double rawGyroX, double rawGyroY, double rawGyroZ, double dtSeconds, GyroSettings settings, bool mouseOutputActive, double sensitivityGainMultiplier = 1.0)
	{
		ArgumentNullException.ThrowIfNull(settings, "settings");
		double num = (double.IsFinite(dtSeconds) ? Math.Clamp(dtSeconds, 0.001, 0.05) : 0.01);
		double num2 = (double.IsFinite(rawGyroX) ? rawGyroX : 0.0);
		double num3 = (double.IsFinite(rawGyroY) ? rawGyroY : 0.0);
		double num4 = (double.IsFinite(rawGyroZ) ? rawGyroZ : 0.0);
		double num5 = num2 - settings.BiasX;
		double num6 = num3 - settings.BiasY;
		double num7 = num4 - settings.BiasZ;
		double value = (settings.SwapXY ? num6 : num5);
		double value2 = (settings.SwapXY ? (0.0 - num5) : (0.0 - num6));
		double value3 = 0.0 - num7;
		double deadzone = Math.Clamp(settings.DeadzoneDegPerSec, 0.0, 5.0);
		value = RemoveDeadband(value, deadzone);
		value2 = RemoveDeadband(value2, deadzone);
		value3 = RemoveDeadband(value3, deadzone);
		if (settings.UseOneEuroFilter)
		{
			double minCutoff = Math.Clamp((settings.OneEuroMinCutoff <= 0.0) ? 0.07 : settings.OneEuroMinCutoff, 0.01, 2.0);
			double beta = Math.Clamp((settings.OneEuroBeta < 0.0) ? 0.07 : settings.OneEuroBeta, 0.0, 2.0);
			_euroPitch.MinCutoff = minCutoff;
			_euroPitch.Beta = beta;
			_euroYaw.MinCutoff = minCutoff;
			_euroYaw.Beta = beta;
			_euroRoll.MinCutoff = minCutoff;
			_euroRoll.Beta = beta;
			_outPitch = _euroPitch.Filter(value, num);
			_outYaw = _euroYaw.Filter(value2, num);
			_outRoll = _euroRoll.Filter(value3, num);
		}
		else
		{
			double num8 = Math.Clamp(settings.Smoothing, 0.0, 0.85);
			double num9 = ((num8 <= 0.0001) ? 1.0 : (1.0 - Math.Pow(num8, num / 0.01)));
			_outPitch += (value - _outPitch) * num9;
			_outYaw += (value2 - _outYaw) * num9;
			_outRoll += (value3 - _outRoll) * num9;
		}
		string text = NormalizeHorizontalAxis(settings.HorizontalAxis);
		double num10 = ((text == "roll") ? _outRoll : ((!(text == "combined")) ? _outYaw : (_outYaw + _outRoll * 0.75)));
		double num11 = _outPitch;
		if (settings.InvertX)
		{
			num10 = 0.0 - num10;
		}
		if (settings.InvertY)
		{
			num11 = 0.0 - num11;
		}
		if (!mouseOutputActive)
		{
			_residualX = 0.0;
			_residualY = 0.0;
			return new GyroMouseOutput(0, 0, _outYaw, _outPitch, _outRoll);
		}
		double num12 = (double.IsFinite(sensitivityGainMultiplier) ? Math.Clamp(sensitivityGainMultiplier, 0.2, 3.0) : 1.0);
		double num13 = Math.Clamp(settings.SensitivityX * num12, 0.1, 45.0);
		double num14 = Math.Clamp(settings.SensitivityY * num12, 0.1, 45.0);
		_residualX += num10 * num * 14.0 * num13;
		_residualY += num11 * num * 14.0 * num14;
		int num15 = (int)Math.Truncate(_residualX);
		int num16 = (int)Math.Truncate(_residualY);
		_residualX -= num15;
		_residualY -= num16;
		return new GyroMouseOutput(num15, num16, _outYaw, _outPitch, _outRoll);
	}

	public GyroStickOutput ComputeStickOutput(GyroSettings settings, bool stickOutputActive, double sensitivityGainMultiplier = 1.0)
	{
		ArgumentNullException.ThrowIfNull(settings, "settings");
		if (!stickOutputActive)
		{
			return new GyroStickOutput(0, 0, 0.0, 0.0);
		}
		string text = NormalizeHorizontalAxis(settings.HorizontalAxis);
		double num = ((text == "roll") ? _outRoll : ((!(text == "combined")) ? _outYaw : (_outYaw + _outRoll * 0.75)));
		double num2 = _outPitch;
		if (settings.InvertX)
		{
			num = 0.0 - num;
		}
		if (settings.InvertY)
		{
			num2 = 0.0 - num2;
		}
		double num3 = (double.IsFinite(sensitivityGainMultiplier) ? Math.Clamp(sensitivityGainMultiplier, 0.2, 3.0) : 1.0);
		double num4 = Math.Clamp(settings.SensitivityX * num3, 0.1, 45.0);
		double num5 = Math.Clamp(settings.SensitivityY * num3, 0.1, 45.0);
		double num6 = num * num4 / 120.0;
		double num7 = (0.0 - num2) * num5 / 120.0;
		double num8 = Math.Sqrt(num6 * num6 + num7 * num7);
		if (num8 <= 1E-06 || !double.IsFinite(num8))
		{
			return new GyroStickOutput(0, 0, 0.0, 0.0);
		}
		double num9 = Math.Clamp(settings.StickAntiDeadzone, 0.0, 0.45) * Math.Min(1.0, num8 / 0.04);
		double num10 = Math.Clamp(num9 + (1.0 - num9) * Math.Min(1.0, num8), 0.0, 1.0);
		double num11 = num6 / num8 * num10;
		double num12 = num7 / num8 * num10;
		short stickX = (short)Math.Clamp((int)Math.Round(num11 * 32767.0), -32767, 32767);
		short stickY = (short)Math.Clamp((int)Math.Round(num12 * 32767.0), -32767, 32767);
		return new GyroStickOutput(stickX, stickY, num11, num12);
	}

	public static short MergeStickAxis(short physical, short gyroDelta)
	{
		return (short)Math.Clamp(physical + gyroDelta, -32767, 32767);
	}

	private static double RemoveDeadband(double value, double deadzone)
	{
		double num = Math.Abs(value);
		if (!(num <= deadzone))
		{
			return Math.CopySign(num - deadzone, value);
		}
		return 0.0;
	}

	private static double FiniteClamped(double value, double fallback, double min, double max)
	{
		if (!double.IsFinite(value))
		{
			return fallback;
		}
		return Math.Clamp(value, min, max);
	}

	public static bool EvaluateRawTriggerPressed(string? activation, ushort buttonsMask, byte leftTrigger, byte rightTrigger, Func<int, bool>? isVkPressed = null, byte triggerThreshold = 40)
	{
		string text = NormalizeActivation(activation);
		if (TryParseVirtualKey(text, out var vk))
		{
			return isVkPressed?.Invoke(vk) ?? false;
		}
		bool flag;
		switch (text)
		{
		case "always":
			return true;
		case "lt":
		case "lt_pause":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			return leftTrigger > triggerThreshold;
		}
		if (text == "rt")
		{
			return rightTrigger > triggerThreshold;
		}
		if (PadButtonBits.TryGetValue(text, out var value))
		{
			return (buttonsMask & value) != 0;
		}
		return false;
	}

	public static bool EvaluateActivation(string? activation, ushort buttonsMask, byte leftTrigger, byte rightTrigger, byte triggerThreshold = 40)
	{
		string text = NormalizeActivation(activation);
		bool flag = EvaluateRawTriggerPressed(text, buttonsMask, leftTrigger, rightTrigger, null, triggerThreshold);
		if (!(text == "lt_pause"))
		{
			return flag;
		}
		return !flag;
	}

	public static SensorSampleSource SelectSampleSource(bool hasRealCallbackSample, long callbackAgeMs, long elapsedSinceStartMs, long freshCallbackThresholdMs = 120L, long initialCallbackGraceMs = 150L)
	{
		if (hasRealCallbackSample && callbackAgeMs >= 0 && callbackAgeMs < freshCallbackThresholdMs)
		{
			return SensorSampleSource.UseCallbackCache;
		}
		if (!hasRealCallbackSample && elapsedSinceStartMs < initialCallbackGraceMs)
		{
			return SensorSampleSource.WaitForCallback;
		}
		return SensorSampleSource.PollGetData;
	}

	public static GyroMouseGateResult EvaluateMouseOutputGate(bool mouseModeEnabled, bool activationHeld, bool isUiActive, bool isRecordingTrigger, string? activation, string? triggerBehavior)
	{
		if (!mouseModeEnabled || !activationHeld || isRecordingTrigger)
		{
			return new GyroMouseGateResult(OutputMouse: false, PausedByUiFocus: false);
		}
		string text = NormalizeActivation(activation);
		bool flag = NormalizeTriggerBehavior(triggerBehavior) == "hold" && text != "always" && text != "lt_pause";
		if (isUiActive && !flag)
		{
			return new GyroMouseGateResult(OutputMouse: false, PausedByUiFocus: true);
		}
		return new GyroMouseGateResult(OutputMouse: true, PausedByUiFocus: false);
	}

	private static Dictionary<int, string> BuildVirtualKeyCaptions()
	{
		Dictionary<int, string> dictionary = new Dictionary<int, string>(NamedVirtualKeys.Length + 70);
		(int, string)[] namedVirtualKeys = NamedVirtualKeys;
		for (int i = 0; i < namedVirtualKeys.Length; i++)
		{
			(int, string) tuple = namedVirtualKeys[i];
			int item = tuple.Item1;
			string item2 = tuple.Item2;
			dictionary[item] = item2;
		}
		string text = "0123456789";
		for (int j = 0; j < text.Length; j++)
		{
			char key = text[j];
			dictionary.TryAdd(key, key.ToString());
		}
		text = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
		for (int k = 0; k < text.Length; k++)
		{
			char key2 = text[k];
			dictionary.TryAdd(key2, key2.ToString());
		}
		for (int l = 1; l <= 24; l++)
		{
			dictionary.TryAdd(111 + l, "F" + l);
		}
		return dictionary;
	}

	private static string LowerKey(string? value)
	{
		return (value ?? string.Empty).Trim().ToLowerInvariant();
	}

	public static string NormalizeMode(string? mode)
	{
		string text = LowerKey(mode);
		bool flag = true;
		if (flag)
		{
			bool flag2;
			switch (text)
			{
			case "mouse":
			case "dsu":
			case "both":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		if (!flag)
		{
			return "off";
		}
		return text;
	}

	public static string ComposeMode(bool mouseEnabled, bool dsuEnabled)
	{
		if (mouseEnabled)
		{
			if (dsuEnabled)
			{
				return "both";
			}
			return "mouse";
		}
		if (dsuEnabled)
		{
			return "dsu";
		}
		return "off";
	}

	public static (bool MouseEnabled, bool DsuEnabled) SplitMode(string? mode)
	{
		string text = NormalizeMode(mode);
		int item = ((text == "mouse" || text == "both") ? 1 : 0);
		bool item2 = ((text == "dsu" || text == "both") ? true : false);
		return (MouseEnabled: (byte)item != 0, DsuEnabled: item2);
	}

	public static string NormalizeTriggerBehavior(string? behavior)
	{
		string text = LowerKey(behavior);
		if (!(text == "hold_pause") && !(text == "toggle"))
		{
			return "hold";
		}
		return LowerKey(behavior);
	}

	public static string NormalizeModeOverride(string? mode)
	{
		string text = LowerKey(mode);
		switch (text)
		{
		case "dsu":
		case "off":
		case "mouse":
		case "right_stick":
		case "left_stick":
		case "both":
			return text;
		case "ds4":
		case "ps4":
		case "ps4_ds4":
			return "ps4_ds4";
		default:
			return string.Empty;
		}
	}

	public static string NormalizeAimOutputTarget(string? target)
	{
		switch (LowerKey(target))
		{
		case "ds4":
		case "ps4":
		case "ps4_ds4":
			return "ps4_ds4";
		case "rstick":
		case "rs":
		case "right_stick":
			return "right_stick";
		case "lstick":
		case "ls":
		case "left_stick":
			return "left_stick";
		default:
			return "mouse";
		}
	}

	public static bool TryParseVirtualKey(string? activation, out int vk)
	{
		vk = 0;
		string text = (activation ?? string.Empty).Trim();
		if (text.Length <= 3 || !text.StartsWith("vk:", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		string text2 = text;
		string text3 = text2.Substring(3, text2.Length - 3).Trim();
		if (text3.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
		{
			text2 = text3;
			text3 = text2.Substring(2, text2.Length - 2);
		}
		if (text3.Length == 0 || !int.TryParse(text3, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result))
		{
			return false;
		}
		if (result < 8 || result > 254)
		{
			return false;
		}
		vk = result;
		return true;
	}

	public static string NormalizeActivation(string? activation)
	{
		if (TryParseVirtualKey(activation, out var vk))
		{
			return FormatVirtualKeyToken(vk);
		}
		string text = LowerKey(activation);
		if (!ActivationTokens.Contains(text))
		{
			return "lt";
		}
		return text;
	}

	private static string FormatVirtualKeyToken(int vk)
	{
		return $"vk:0x{vk:X2}";
	}

	public static string FormatActivationLabel(string? activation)
	{
		string text = NormalizeActivation(activation);
		if (TryParseVirtualKey(text, out var vk))
		{
			return FormatVirtualKeyLabel(vk);
		}
		if (!ActivationCaptions.TryGetValue(text, out string? value))
		{
			return "LT";
		}
		return value;
	}

	public static string FormatVirtualKeyLabel(int vk)
	{
		if (!VirtualKeyCaptions.TryGetValue(vk, out string? value))
		{
			return $"VK 0x{vk:X2}";
		}
		return value;
	}

	public static string NormalizeHorizontalAxis(string? axis)
	{
		string text = LowerKey(axis);
		if (!(text == "roll") && !(text == "combined"))
		{
			return "yaw";
		}
		return LowerKey(axis);
	}

	public static void NormalizeSettings(GyroSettings settings)
	{
		ArgumentNullException.ThrowIfNull(settings, "settings");
		settings.Mode = NormalizeMode(settings.Mode);
		settings.AimOutputTarget = NormalizeAimOutputTarget(settings.AimOutputTarget);
		settings.TriggerBehavior = NormalizeTriggerBehavior(settings.TriggerBehavior);
		if (string.Equals(settings.Activation?.Trim(), "lt_pause", StringComparison.OrdinalIgnoreCase))
		{
			settings.Activation = "lt";
			settings.TriggerBehavior = "hold_pause";
		}
		else
		{
			settings.Activation = NormalizeActivation(settings.Activation);
		}
		settings.HorizontalAxis = NormalizeHorizontalAxis(settings.HorizontalAxis);
		settings.SensitivityX = FiniteClamped(settings.SensitivityX, 1.0, 0.1, 15.0);
		settings.SensitivityY = FiniteClamped(settings.SensitivityY, 1.0, 0.1, 15.0);
		settings.DeadzoneDegPerSec = FiniteClamped(settings.DeadzoneDegPerSec, 0.8, 0.0, 5.0);
		settings.StickAntiDeadzone = FiniteClamped(settings.StickAntiDeadzone, 0.15, 0.0, 0.45);
		settings.Smoothing = FiniteClamped(settings.Smoothing, 0.25, 0.0, 0.85);
		settings.DsuPort = Math.Clamp((settings.DsuPort <= 0) ? 26760 : settings.DsuPort, 1024, 65535);
		settings.BiasX = FiniteClamped(settings.BiasX, 0.0, -50.0, 50.0);
		settings.BiasY = FiniteClamped(settings.BiasY, 0.0, -50.0, 50.0);
		settings.BiasZ = FiniteClamped(settings.BiasZ, 0.0, -50.0, 50.0);
		settings.OneEuroMinCutoff = FiniteClamped((settings.OneEuroMinCutoff <= 0.0) ? 0.07 : settings.OneEuroMinCutoff, 0.07, 0.01, 2.0);
		settings.OneEuroBeta = FiniteClamped((settings.OneEuroBeta < 0.0) ? 0.07 : settings.OneEuroBeta, 0.07, 0.0, 2.0);
		settings.GainButton = NormalizeOptionalButton(settings.GainButton);
		settings.GainMultiplier = FiniteClamped((settings.GainMultiplier <= 0.0) ? 1.5 : settings.GainMultiplier, 1.5, 0.2, 3.0);
	}

	public static string NormalizeOptionalButton(string? token)
	{
		if (string.IsNullOrWhiteSpace(token))
		{
			return string.Empty;
		}
		string text = LowerKey(token);
		bool flag;
		switch (text)
		{
		case "none":
		case "off":
		case "always":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			return string.Empty;
		}
		if (TryParseVirtualKey(text, out var vk))
		{
			return FormatVirtualKeyToken(vk);
		}
		if (text == "l3")
		{
			return "ls";
		}
		if (text == "r3")
		{
			return "rs";
		}
		flag = PadButtonBits.ContainsKey(text);
		if (!flag)
		{
			flag = ((text == "lt" || text == "rt") ? true : false);
		}
		if (!flag)
		{
			return string.Empty;
		}
		return text;
	}

	public static bool EvaluateOptionalButtonPressed(string? buttonToken, ushort buttonsMask, byte leftTrigger, byte rightTrigger, Func<int, bool>? isVkPressed = null, byte triggerThreshold = 40)
	{
		string text = NormalizeOptionalButton(buttonToken);
		if (text.Length == 0)
		{
			return false;
		}
		return EvaluateRawTriggerPressed(text, buttonsMask, leftTrigger, rightTrigger, isVkPressed, triggerThreshold);
	}

	public static GyroSettings ResolveEffectiveSettings(GyroSettings global, GamePerformanceProfile? activeProfile)
	{
		ArgumentNullException.ThrowIfNull(global, "global");
		GyroSettings gyroSettings = CloneSettings(global);
		NormalizeSettings(gyroSettings);
		if (activeProfile == null || !activeProfile.Enabled)
		{
			return gyroSettings;
		}
		string text = NormalizeModeOverride(activeProfile.GyroModeOverride);
		if (text.Length > 0)
		{
			bool flag;
			switch (text)
			{
			case "right_stick":
			case "left_stick":
			case "ps4_ds4":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag)
			{
				gyroSettings.Mode = ComposeMode(mouseEnabled: true, gyroSettings.DsuEnabled);
				gyroSettings.AimOutputTarget = text;
			}
			else
			{
				gyroSettings.Mode = text;
				if (text == "mouse")
				{
					gyroSettings.AimOutputTarget = "mouse";
				}
			}
		}
		double gyroSensitivityScale = activeProfile.GyroSensitivityScale;
		double num = ((double.IsFinite(gyroSensitivityScale) && gyroSensitivityScale > 0.0) ? Math.Clamp(gyroSensitivityScale, 0.3, 3.0) : 1.0);
		gyroSettings.SensitivityX = Math.Clamp(gyroSettings.SensitivityX * num, 0.1, 15.0);
		gyroSettings.SensitivityY = Math.Clamp(gyroSettings.SensitivityY * num, 0.1, 15.0);
		return gyroSettings;
	}

	private static GyroSettings CloneSettings(GyroSettings source)
	{
		return new GyroSettings
		{
			Mode = source.Mode,
			AimOutputTarget = source.AimOutputTarget,
			TriggerBehavior = source.TriggerBehavior,
			Activation = source.Activation,
			HorizontalAxis = source.HorizontalAxis,
			SensitivityX = source.SensitivityX,
			SensitivityY = source.SensitivityY,
			DeadzoneDegPerSec = source.DeadzoneDegPerSec,
			StickAntiDeadzone = source.StickAntiDeadzone,
			StickPassthrough = source.StickPassthrough,
			Smoothing = source.Smoothing,
			InvertX = source.InvertX,
			InvertY = source.InvertY,
			SwapXY = source.SwapXY,
			DsuPort = source.DsuPort,
			BiasX = source.BiasX,
			BiasY = source.BiasY,
			BiasZ = source.BiasZ,
			UseOneEuroFilter = source.UseOneEuroFilter,
			OneEuroMinCutoff = source.OneEuroMinCutoff,
			OneEuroBeta = source.OneEuroBeta,
			GainButton = source.GainButton,
			GainMultiplier = source.GainMultiplier
		};
	}
}
