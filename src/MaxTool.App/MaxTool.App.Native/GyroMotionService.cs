#define TRACE
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Models;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed class GyroMotionService : IDisposable
{
	private sealed class ImuSession : IDisposable
	{
		private readonly ISensorManager _manager;

		private readonly ISensor _gyroSensor;

		private readonly ISensor? _accelSensor;

		private readonly MotionSink _gyroSink;

		private readonly MotionSink? _accelSink;

		private long _streamStart;

		public ISensor GyroSensor => _gyroSensor;

		public string GyroName { get; }

		public bool IsStreaming { get; private set; }

		public ImuSession(ISensorManager sensorManager, ISensor gyroDevice, ISensor? accelerometerDevice, string gyroLabel)
		{
			_manager = sensorManager;
			_gyroSensor = gyroDevice;
			_accelSensor = accelerometerDevice;
			GyroName = (string.IsNullOrWhiteSpace(gyroLabel) ? "BMI160 IMU" : gyroLabel);
			_gyroSink = new MotionSink(gyroMode: true);
			_accelSink = ((accelerometerDevice != null) ? new MotionSink(gyroMode: false) : null);
		}

		public void StartStreaming()
		{
			if (!IsStreaming)
			{
				AttachSink(_gyroSensor, _gyroSink);
				if (_accelSensor != null && _accelSink != null)
				{
					AttachSink(_accelSensor, _accelSink);
				}
				_streamStart = Stopwatch.GetTimestamp();
				IsStreaming = true;
			}
		}

		private static void AttachSink(ISensor sensorDevice, MotionSink eventSink)
		{
			SetReportPeriod(sensorDevice, 10u);
			SubscribeUpdates(sensorDevice);
			sensorDevice.SetEventSink(eventSink);
		}

		public void StopStreaming()
		{
			if (IsStreaming)
			{
				try
				{
					_gyroSensor.SetEventSink(null);
				}
				catch
				{
				}
				try
				{
					_accelSensor?.SetEventSink(null);
				}
				catch
				{
				}
				_gyroSink.Clear();
				_accelSink?.Clear();
				_streamStart = 0L;
				IsStreaming = false;
			}
		}

		public bool TryReadMotion(out double gx, out double gy, out double gz, out double ax, out double ay, out double az)
		{
			long elapsedSinceStartMs = ((_streamStart == 0L) ? 0 : ((Stopwatch.GetTimestamp() - _streamStart) * 1000 / Stopwatch.Frequency));
			long sampleAgeMs;
			switch (GyroSignalProcessor.SelectSampleSource(_gyroSink.TrySnapshot(out gx, out gy, out gz, out sampleAgeMs), sampleAgeMs, elapsedSinceStartMs, 120L, 150L))
			{
			case SensorSampleSource.WaitForCallback:
				ax = 0.0;
				ay = 0.0;
				az = -1.0;
				return false;
			case SensorSampleSource.PollGetData:
				if (!PollReport(_gyroSensor, SensorPropertyIds.GyroXKey, SensorPropertyIds.GyroYKey, SensorPropertyIds.GyroZKey, out gx, out gy, out gz))
				{
					ax = 0.0;
					ay = 0.0;
					az = -1.0;
					return false;
				}
				break;
			}
			if (_accelSensor != null && _accelSink != null)
			{
				long sampleAgeMs2;
				SensorSampleSource sensorSampleSource = GyroSignalProcessor.SelectSampleSource(_accelSink.TrySnapshot(out ax, out ay, out az, out sampleAgeMs2), sampleAgeMs2, elapsedSinceStartMs, 120L, 150L);
				if (sensorSampleSource == SensorSampleSource.PollGetData && PollReport(_accelSensor, SensorPropertyIds.AccelXKey, SensorPropertyIds.AccelYKey, SensorPropertyIds.AccelZKey, out var axisX, out var axisY, out var axisZ))
				{
					ax = axisX;
					ay = axisY;
					az = axisZ;
				}
				else if (sensorSampleSource != SensorSampleSource.UseCallbackCache)
				{
					ax = 0.0;
					ay = 0.0;
					az = -1.0;
				}
			}
			else
			{
				ax = 0.0;
				ay = 0.0;
				az = -1.0;
			}
			if (double.IsFinite(gx) && double.IsFinite(gy))
			{
				return double.IsFinite(gz);
			}
			return false;
		}

		private static bool PollReport(ISensor sensorDevice, PropertyKey axisKeyX, PropertyKey axisKeyY, PropertyKey axisKeyZ, out double axisX, out double axisY, out double axisZ)
		{
			axisX = double.NaN;
			axisY = double.NaN;
			axisZ = double.NaN;
			ISensorDataReport? ppDataReport = null;
			try
			{
				if (sensorDevice.GetData(out ppDataReport) != 0 || ppDataReport == null)
				{
					return false;
				}
				axisX = ExtractNumeric(ppDataReport, axisKeyX);
				axisY = ExtractNumeric(ppDataReport, axisKeyY);
				axisZ = ExtractNumeric(ppDataReport, axisKeyZ);
				return double.IsFinite(axisX) && double.IsFinite(axisY) && double.IsFinite(axisZ);
			}
			finally
			{
				if (ppDataReport != null && Marshal.IsComObject(ppDataReport))
				{
					Marshal.ReleaseComObject(ppDataReport);
				}
			}
		}

		private static void SubscribeUpdates(ISensor sensorDevice)
		{
			nint num = Marshal.AllocHGlobal(16);
			try
			{
				Marshal.Copy(SensorClassIds.DataUpdatedEventId.ToByteArray(), 0, num, 16);
				sensorDevice.SetEventInterest(num, 1u);
			}
			catch
			{
			}
			finally
			{
				Marshal.FreeHGlobal(num);
			}
		}

		private static void SetReportPeriod(ISensor sensorDevice, uint periodMs)
		{
			try
			{
				Type? typeFromCLSID = Type.GetTypeFromCLSID(SensorClassIds.ValuesClassId);
				if ((object?)typeFromCLSID == null || !(Activator.CreateInstance(typeFromCLSID) is IPortableDeviceValues portableDeviceValues))
				{
					return;
				}
				try
				{
					PropertyKey propKey = SensorPropertyIds.ReportPeriod;
					Variant variant = default(Variant);
					variant.variantKind = 19;
					variant.unsignedValue = periodMs;
					Variant pValue = variant;
					portableDeviceValues.SetValue(ref propKey, ref pValue);
					sensorDevice.SetProperties(portableDeviceValues, out IPortableDeviceValues? ppResults);
					if (ppResults != null)
					{
						Marshal.ReleaseComObject(ppResults);
					}
				}
				finally
				{
					Marshal.ReleaseComObject(portableDeviceValues);
				}
			}
			catch
			{
			}
		}

		public void Dispose()
		{
			StopStreaming();
			if (_accelSensor != null && Marshal.IsComObject(_accelSensor))
			{
				Marshal.ReleaseComObject(_accelSensor);
			}
			if (Marshal.IsComObject(_gyroSensor))
			{
				Marshal.ReleaseComObject(_gyroSensor);
			}
			if (Marshal.IsComObject(_manager))
			{
				Marshal.ReleaseComObject(_manager);
			}
		}
	}

	[ComVisible(true)]
	[ClassInterface(ClassInterfaceType.None)]
	private sealed class MotionSink : ISensorEvents
	{
		private readonly bool _isGyroSensor;

		private readonly object _syncRoot = new object();

		private double _sampleX;

		private double _sampleY;

		private double _sampleZ;

		private long _sampleTicks;

		private bool _hasSample;

		public MotionSink(bool gyroMode)
		{
			_isGyroSensor = gyroMode;
		}

		public void Clear()
		{
			lock (_syncRoot)
			{
				_hasSample = false;
				_sampleX = 0.0;
				_sampleY = 0.0;
				_sampleZ = 0.0;
			}
			Interlocked.Exchange(ref _sampleTicks, 0L);
		}

		public bool TrySnapshot(out double axisX, out double axisY, out double axisZ, out long sampleAgeMs)
		{
			long num = Interlocked.Read(ref _sampleTicks);
			sampleAgeMs = ((num == 0L) ? long.MaxValue : ((Stopwatch.GetTimestamp() - num) * 1000 / Stopwatch.Frequency));
			lock (_syncRoot)
			{
				axisX = _sampleX;
				axisY = _sampleY;
				axisZ = _sampleZ;
				return _hasSample;
			}
		}

		public int OnStateChanged(ISensor pSensor, int sensorState)
		{
			return 0;
		}

		public int OnEvent(ISensor pSensor, ref Guid eventID, IPortableDeviceValues pEventData)
		{
			return 0;
		}

		public int OnLeave(ref Guid id)
		{
			return 0;
		}

		public int OnDataUpdated(ISensor pSensor, ISensorDataReport pNewData)
		{
			if (pNewData == null)
			{
				return 0;
			}
			double num = ExtractNumeric(pNewData, _isGyroSensor ? SensorPropertyIds.GyroXKey : SensorPropertyIds.AccelXKey);
			double num2 = ExtractNumeric(pNewData, _isGyroSensor ? SensorPropertyIds.GyroYKey : SensorPropertyIds.AccelYKey);
			double num3 = ExtractNumeric(pNewData, _isGyroSensor ? SensorPropertyIds.GyroZKey : SensorPropertyIds.AccelZKey);
			if (!double.IsFinite(num) || !double.IsFinite(num2) || !double.IsFinite(num3))
			{
				return 0;
			}
			lock (_syncRoot)
			{
				_sampleX = num;
				_sampleY = num2;
				_sampleZ = num3;
				_hasSample = true;
			}
			Interlocked.Exchange(ref _sampleTicks, Stopwatch.GetTimestamp());
			return 0;
		}
	}

	private static class SensorClassIds
	{
		public static readonly Guid ManagerClassId = new Guid("77A1C827-FCD2-4689-8915-9D613CC5FA3E");

		public static readonly Guid ValuesClassId = new Guid("0c15d503-d017-47ce-9016-7b3f978721cc");

		public static readonly Guid GyrometerKind = new Guid("09485F5A-759E-42C2-BD4B-A349B75C8643");

		public static readonly Guid AccelerometerKind = new Guid("C2FB0F5F-E2D2-4C78-BCD0-352A9582819D");

		public static readonly Guid DataUpdatedEventId = new Guid("26D981EA-1E44-4E53-A3E4-66202299C9B6");
	}

	private static class SensorPropertyIds
	{
		private static readonly Guid CommonFormatId = new Guid("7F8383EC-D3EC-495C-A8CF-B8BBE85C2920");

		private static readonly Guid MotionFormatId = new Guid("3F8A69A2-07C5-4E48-A965-CD797AAB56D5");

		public static readonly PropertyKey ReportPeriod = new PropertyKey
		{
			formatId = CommonFormatId,
			propertyId = 13u
		};

		public static readonly PropertyKey AccelXKey = new PropertyKey
		{
			formatId = MotionFormatId,
			propertyId = 2u
		};

		public static readonly PropertyKey AccelYKey = new PropertyKey
		{
			formatId = MotionFormatId,
			propertyId = 3u
		};

		public static readonly PropertyKey AccelZKey = new PropertyKey
		{
			formatId = MotionFormatId,
			propertyId = 4u
		};

		public static readonly PropertyKey GyroXKey = new PropertyKey
		{
			formatId = MotionFormatId,
			propertyId = 10u
		};

		public static readonly PropertyKey GyroYKey = new PropertyKey
		{
			formatId = MotionFormatId,
			propertyId = 11u
		};

		public static readonly PropertyKey GyroZKey = new PropertyKey
		{
			formatId = MotionFormatId,
			propertyId = 12u
		};
	}

	private struct PropertyKey
	{
		public Guid formatId;

		public uint propertyId;
	}

	private struct SystemTime
	{
		public SystemTime() { }

		public ushort wYear = default;

		public ushort wMonth = default;

		public ushort wDayOfWeek = default;

		public ushort wDay = default;

		public ushort wHour = default;

		public ushort wMinute = default;

		public ushort wSecond = default;

		public ushort wMilliseconds = default;
	}

	[StructLayout(LayoutKind.Explicit, Size = 24)]
	private struct Variant
	{
		[FieldOffset(0)]
		public ushort variantKind;

		[FieldOffset(8)]
		public int signedValue;

		[FieldOffset(8)]
		public uint unsignedValue;

		[FieldOffset(8)]
		public float floatValue;

		[FieldOffset(8)]
		public double doubleValue;
	}

	[ComImport]
	[Guid("BD77DB67-45A8-42DC-8D00-6DCF15F8377A")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISensorManager
	{
		[PreserveSig]
		int GetSensorsByCategory(ref Guid sensorCategory, out ISensorCollection ppSensorsFound);

		[PreserveSig]
		int GetSensorsByType(ref Guid sensorType, out ISensorCollection ppSensorsFound);

		[PreserveSig]
		int GetSensorByID(ref Guid sensorID, out ISensor ppSensor);

		[PreserveSig]
		int SetEventSink([MarshalAs(UnmanagedType.Interface)] object? pEvents);

		[PreserveSig]
		int RequestPermissions(nint hParent, ISensorCollection pSensors, [MarshalAs(UnmanagedType.Bool)] bool fModal);
	}

	[ComImport]
	[Guid("23571E11-E545-4DD8-A337-B89BF44B10DF")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISensorCollection
	{
		[PreserveSig]
		int GetAt(uint ulIndex, out ISensor ppSensor);

		[PreserveSig]
		int GetCount(out uint pCount);

		[PreserveSig]
		int Add(ISensor pSensor);

		[PreserveSig]
		int Remove(ISensor pSensor);

		[PreserveSig]
		int RemoveByID(ref Guid sensorID);

		[PreserveSig]
		int Clear();
	}

	[ComImport]
	[Guid("5FA08F80-2657-458E-AF75-46F73FA6AC5C")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISensor
	{
		[PreserveSig]
		int GetID(out Guid pID);

		[PreserveSig]
		int GetCategory(out Guid pSensorCategory);

		[PreserveSig]
		int GetType(out Guid pSensorType);

		[PreserveSig]
		int GetFriendlyName([MarshalAs(UnmanagedType.BStr)] out string? pFriendlyName);

		[PreserveSig]
		int GetProperty(ref PropertyKey propKey, out Variant pProperty);

		[PreserveSig]
		int GetProperties(nint pKeys, out IPortableDeviceValues ppProperties);

		[PreserveSig]
		int GetSupportedDataFields(out nint ppDataFields);

		[PreserveSig]
		int SetProperties(IPortableDeviceValues pProperties, out IPortableDeviceValues? ppResults);

		[PreserveSig]
		int SupportsDataField(ref PropertyKey propKey, [MarshalAs(UnmanagedType.Bool)] out bool pIsSupported);

		[PreserveSig]
		int GetState(out int pState);

		[PreserveSig]
		int GetData(out ISensorDataReport? ppDataReport);

		[PreserveSig]
		int SupportsEvent(ref Guid eventGuid, [MarshalAs(UnmanagedType.Bool)] out bool pIsSupported);

		[PreserveSig]
		int GetEventInterest(out nint ppValues, out uint pCount);

		[PreserveSig]
		int SetEventInterest(nint pValues, uint count);

		[PreserveSig]
		int SetEventSink(ISensorEvents? pEvents);
	}

	[ComImport]
	[Guid("0AB9DF9B-C4B5-4796-8898-0470706A2E1D")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISensorDataReport
	{
		[PreserveSig]
		int GetTimestamp(out SystemTime pTimeStamp);

		[PreserveSig]
		int GetSensorValue(ref PropertyKey pKey, out Variant pValue);

		[PreserveSig]
		int GetSensorValues(nint pKeys, out IPortableDeviceValues ppValues);
	}

	[ComImport]
	[Guid("5D8DCC91-4641-47E7-B7C3-B74F48A6C391")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISensorEvents
	{
		[PreserveSig]
		int OnStateChanged(ISensor pSensor, int sensorState);

		[PreserveSig]
		int OnDataUpdated(ISensor pSensor, ISensorDataReport pNewData);

		[PreserveSig]
		int OnEvent(ISensor pSensor, ref Guid eventID, IPortableDeviceValues pEventData);

		[PreserveSig]
		int OnLeave(ref Guid id);
	}

	[ComImport]
	[Guid("6848f6f2-3155-4f86-b6f5-263eeeab3143")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IPortableDeviceValues
	{
		[PreserveSig]
		int GetCount(out uint pcelt);

		[PreserveSig]
		int GetAt(uint index, out PropertyKey pKey, out Variant pValue);

		[PreserveSig]
		int SetValue(ref PropertyKey propKey, ref Variant pValue);

		[PreserveSig]
		int GetValue(ref PropertyKey propKey, out Variant pValue);
	}

	private readonly InputHubService _input;

	private readonly bool _hardware;

	private readonly GyroSignalProcessor _processor = new GyroSignalProcessor();

	private readonly object _settingsGate = new object();

	private readonly object _liveGate = new object();

	private readonly AutoResetEvent _wake = new AutoResetEvent(initialState: false);

	private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();

	private readonly uint _instanceId = (uint)Random.Shared.Next(1, int.MaxValue);

	private GyroSettings _activeSettings = new GyroSettings();

	private bool _profileOverridden;

	private volatile bool _disposed;

	private volatile bool _reopenRequested;

	private volatile bool _sensorPresent;

	private string _sensorLabel = string.Empty;

	private int _rateHz;

	private DateTime _previewDeadlineUtc = DateTime.MinValue;

	private double _liveYaw;

	private double _livePitch;

	private double _liveRoll;

	private double _liveAx;

	private double _liveAy;

	private double _liveAz = -1.0;

	private double _rawPitch;

	private double _rawYaw;

	private double _rawRoll;

	private double _rawAx;

	private double _rawAy;

	private double _rawAz = -1.0;

	private short _liveStickX;

	private short _liveStickY;

	private bool _liveMouseActive;

	private bool _liveActivation;

	private bool _liveUiPaused;

	private volatile bool _externalImuPassthrough;

	private volatile bool _suppressedByProtocolController;

	private readonly ViGEmVirtualGamepad _pad = new ViGEmVirtualGamepad();

	private volatile bool _vigemReady;

	private volatile bool _hidHideReady;

	private long _lastDriverScan;

	private long _lastPadConnect;

	private string _padError = string.Empty;

	private bool _overlayDirty;

	private TaskCompletionSource<GyroCalibrationResult>? _calCompletion;

	private Thread? _pump;

	private int _pumpStarted;

	private readonly object _dsuGate = new object();

	private UdpClient? _dsuSocket;

	private CancellationTokenSource? _dsuRxCancel;

	private int _dsuPort;

	private string _dsuFault = string.Empty;

	private uint _dsuSequence;

	private readonly ConcurrentDictionary<IPEndPoint, DateTime> _dsuPeers = new ConcurrentDictionary<IPEndPoint, DateTime>();

	private readonly byte[] _dsuFrame = new byte[100];

	internal OverlayOutputIsolation OverlayOutput { get; } = new OverlayOutputIsolation();


	public void SetOverlayInputMuted(bool muted)
	{
		OverlayOutput.SetMuted(muted, () => XInputInterop.TryGetCombinedGamepadState(out var combined, out var _) ? new ushort?(combined.wButtons) : null);
	}

	public GyroMotionService(InputHubService inputHub, bool enableHardware = true)
	{
		_input = inputHub;
		_hardware = enableHardware;
		GyroSignalProcessor.NormalizeSettings(_activeSettings);
		if (_hardware)
		{
			RefreshVirtualGamepadDriverStatus();
			SystemEvents.PowerModeChanged += OnPowerModeChanged;
		}
	}

	public void RefreshVirtualGamepadDriverStatus()
	{
		if (_hardware)
		{
			_lastDriverScan = Environment.TickCount64;
			_vigemReady = ViGEmVirtualGamepad.IsDriverInstalled();
			_hidHideReady = ViGEmVirtualGamepad.IsHidHideInstalled();
			if (_vigemReady)
			{
				_padError = string.Empty;
				_lastPadConnect = 0L;
			}
			_wake.Set();
		}
	}

	public void InitializeProbe()
	{
		if (_hardware && !_disposed)
		{
			StartPump();
			_reopenRequested = true;
			_wake.Set();
		}
	}

	public void UpdateEffectiveSettings(GyroSettings effectiveSettings, bool hasGameProfileOverride)
	{
		ArgumentNullException.ThrowIfNull(effectiveSettings, "effectiveSettings");
		GyroSettings gyroSettings = CloneSettings(effectiveSettings);
		GyroSignalProcessor.NormalizeSettings(gyroSettings);
		bool flag;
		bool flag2;
		lock (_settingsGate)
		{
			flag = _activeSettings.Mode != gyroSettings.Mode || _activeSettings.AimOutputTarget != gyroSettings.AimOutputTarget || _activeSettings.UseOneEuroFilter != gyroSettings.UseOneEuroFilter;
			flag2 = flag || _activeSettings.Activation != gyroSettings.Activation || _activeSettings.TriggerBehavior != gyroSettings.TriggerBehavior;
			_activeSettings = gyroSettings;
			_profileOverridden = hasGameProfileOverride;
		}
		if (flag)
		{
			_processor.ResetFilterState();
		}
		if (flag2)
		{
			_processor.ResetTriggerState();
		}
		if (!gyroSettings.VirtualPadEnabled || _suppressedByProtocolController)
		{
			_pad.Disconnect();
			_overlayDirty = false;
			_padError = string.Empty;
		}
		else if (_hardware)
		{
			_vigemReady = ViGEmVirtualGamepad.IsDriverInstalled();
			_hidHideReady = ViGEmVirtualGamepad.IsHidHideInstalled();
			_lastPadConnect = 0L;
		}
		if (_hardware && !_disposed)
		{
			StartPump();
		}
		ConfigureDsuEndpoint(gyroSettings.Mode, gyroSettings.DsuPort);
		if (_hardware && !_disposed)
		{
			_wake.Set();
		}
	}

	public async Task<GyroCalibrationResult> CalibrateAsync(CancellationToken ct = default(CancellationToken))
	{
		if (_disposed)
		{
			throw new ObjectDisposedException("GyroMotionService");
		}
		if (!_hardware)
		{
			throw new InvalidOperationException("当前验证模式未启用真实陀螺仪硬件。");
		}
		StartPump();
		if (!_sensorPresent)
		{
			_reopenRequested = true;
			_wake.Set();
			await Task.Delay(250, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		if (!_sensorPresent)
		{
			throw new InvalidOperationException("未检测到内置陀螺仪传感器 (BMI160 / BMI260)。");
		}
		TaskCompletionSource<GyroCalibrationResult> pending;
		lock (_settingsGate)
		{
			_calCompletion?.TrySetCanceled();
			pending = new TaskCompletionSource<GyroCalibrationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
			_calCompletion = pending;
			_processor.StartCalibration();
		}
		_wake.Set();
		using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		deadline.CancelAfter(TimeSpan.FromSeconds(6.0));
		using (deadline.Token.Register(delegate
		{
			lock (_settingsGate)
			{
				if (_calCompletion != pending)
				{
					return;
				}
				_processor.CancelCalibration();
				_calCompletion = null;
			}
			pending.TrySetException(new TimeoutException("陀螺仪静止校准超时，请确保设备平放后重试。"));
		}))
		{
			return await pending.Task.ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	public void SetExternalImuDemand(bool needed, bool suppressOwnVirtualPad)
	{
		_externalImuPassthrough = needed;
		_suppressedByProtocolController = suppressOwnVirtualPad;
		if (suppressOwnVirtualPad && _pad.IsConnected)
		{
			_pad.Disconnect();
			_overlayDirty = false;
			_padError = string.Empty;
		}
		if (_hardware && !_disposed)
		{
			if (needed)
			{
				StartPump();
			}
			_wake.Set();
		}
	}

	public bool TryGetRawCalibratedImu(out double pitchDegPerSec, out double yawDegPerSec, out double rollDegPerSec, out double accelXG, out double accelYG, out double accelZG)
	{
		lock (_liveGate)
		{
			pitchDegPerSec = _rawPitch;
			yawDegPerSec = _rawYaw;
			rollDegPerSec = _rawRoll;
			accelXG = _rawAx;
			accelYG = _rawAy;
			accelZG = _rawAz;
		}
		return _sensorPresent;
	}

	public (bool Active, bool LeftStick, short StickX, short StickY) GetComputedStickOffset()
	{
		GyroSettings activeSettings;
		lock (_settingsGate)
		{
			activeSettings = _activeSettings;
		}
		if (!activeSettings.StickEnabled)
		{
			return (Active: false, LeftStick: false, StickX: 0, StickY: 0);
		}
		bool item = string.Equals(activeSettings.AimOutputTarget, "left_stick", StringComparison.Ordinal);
		lock (_liveGate)
		{
			return (Active: _liveStickX != 0 || _liveStickY != 0, LeftStick: item, StickX: _liveStickX, StickY: _liveStickY);
		}
	}

	public GyroStatusSnapshot GetStatus()
	{
		GyroSettings activeSettings;
		bool profileOverridden;
		lock (_settingsGate)
		{
			activeSettings = _activeSettings;
			profileOverridden = _profileOverridden;
		}
		TrimDsuSubscribers();
		bool flag;
		int dsuPort;
		string dsuFault;
		lock (_dsuGate)
		{
			flag = _dsuSocket != null;
			dsuPort = (flag ? _dsuPort : activeSettings.DsuPort);
			dsuFault = _dsuFault;
		}
		if (_hardware && Environment.TickCount64 - _lastDriverScan >= 5000 && !_pad.IsConnected)
		{
			_lastDriverScan = Environment.TickCount64;
			_vigemReady = ViGEmVirtualGamepad.IsDriverInstalled();
			_hidHideReady = ViGEmVirtualGamepad.IsHidHideInstalled();
		}
		return new GyroStatusSnapshot
		{
			SensorAvailable = _sensorPresent,
			SensorName = _sensorLabel,
			SampleRateHz = _rateHz,
			EffectiveMode = activeSettings.Mode,
			AimOutputTarget = activeSettings.AimOutputTarget,
			MouseEnabled = activeSettings.MouseEnabled,
			StickEnabled = activeSettings.StickEnabled,
			DsuEnabled = activeSettings.DsuEnabled,
			ToggleLatched = _processor.IsToggleLatched,
			HasGameProfileOverride = profileOverridden,
			IsCalibrating = _processor.IsCalibrating,
			CalibrationProgress = Math.Round(_processor.CalibrationProgress, 2),
			DsuListening = flag,
			DsuPort = dsuPort,
			DsuClientCount = _dsuPeers.Count,
			DsuError = dsuFault,
			ViGEmInstalled = _vigemReady,
			ViGEmConnected = _pad.IsConnected,
			ViGEmUserIndex = _pad.AssignedUserIndex,
			ViGEmError = (string.IsNullOrEmpty(_padError) ? _pad.LastError : _padError),
			HidHideInstalled = _hidHideReady
		};
	}

	public GyroLiveReadingSnapshot GetLiveReading()
	{
		_previewDeadlineUtc = DateTime.UtcNow.AddSeconds(3.0);
		if (_hardware && !_disposed)
		{
			StartPump();
			_wake.Set();
		}
		GyroStatusSnapshot status = GetStatus();
		lock (_liveGate)
		{
			GyroLiveReadingSnapshot gyroLiveReadingSnapshot = new GyroLiveReadingSnapshot();
			gyroLiveReadingSnapshot.AdoptStatus(status);
			gyroLiveReadingSnapshot.YawDegPerSec = Math.Round(_liveYaw, 2);
			gyroLiveReadingSnapshot.PitchDegPerSec = Math.Round(_livePitch, 2);
			gyroLiveReadingSnapshot.RollDegPerSec = Math.Round(_liveRoll, 2);
			gyroLiveReadingSnapshot.AccelX = Math.Round(_liveAx, 3);
			gyroLiveReadingSnapshot.AccelY = Math.Round(_liveAy, 3);
			gyroLiveReadingSnapshot.AccelZ = Math.Round(_liveAz, 3);
			gyroLiveReadingSnapshot.StickX = _liveStickX;
			gyroLiveReadingSnapshot.StickY = _liveStickY;
			gyroLiveReadingSnapshot.MouseOutputActive = _liveMouseActive;
			gyroLiveReadingSnapshot.ActivationHeld = _liveActivation;
			gyroLiveReadingSnapshot.PausedByUiFocus = _liveUiPaused;
			return gyroLiveReadingSnapshot;
		}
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

	public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			if (_hardware)
			{
				SystemEvents.PowerModeChanged -= OnPowerModeChanged;
			}
			lock (_settingsGate)
			{
				_processor.CancelCalibration();
				_calCompletion?.TrySetCanceled();
				_calCompletion = null;
			}
			lock (_dsuGate)
			{
				CloseDsuLocked();
			}
			_pad.Dispose();
			try
			{
				_shutdown.Cancel();
			}
			catch
			{
			}
			_wake.Set();
			if (_pump != null && _pump.IsAlive)
			{
				_pump.Join(500);
			}
			_wake.Dispose();
			_shutdown.Dispose();
		}
	}

	private void ConfigureDsuEndpoint(string mode, int requestedPort)
	{
		bool flag = !_disposed;
		if (flag)
		{
			flag = ((mode == "dsu" || mode == "both") ? true : false);
		}
		bool flag2 = flag;
		int num = Math.Clamp((requestedPort <= 0) ? 26760 : requestedPort, 1024, 65535);
		lock (_dsuGate)
		{
			if (!flag2)
			{
				CloseDsuLocked();
				_dsuFault = string.Empty;
			}
			else
			{
				if (_dsuSocket != null && _dsuPort == num)
				{
					return;
				}
				CloseDsuLocked();
				try
				{
					UdpClient socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, num));
					socket.Client.SendTimeout = 40;
					CancellationTokenSource cancel = new CancellationTokenSource();
					_dsuSocket = socket;
					_dsuRxCancel = cancel;
					_dsuPort = num;
					_dsuFault = string.Empty;
					Task.Run(() => DsuReceiveLoopAsync(socket, cancel.Token), cancel.Token);
					return;
				}
				catch (Exception ex)
				{
					_dsuFault = $"UDP {num} 监听失败: {ex.Message}";
					_dsuSocket = null;
					_dsuPort = 0;
					return;
				}
			}
		}
	}

	private void CloseDsuLocked()
	{
		try
		{
			_dsuRxCancel?.Cancel();
		}
		catch
		{
		}
		_dsuRxCancel?.Dispose();
		_dsuRxCancel = null;
		try
		{
			_dsuSocket?.Close();
		}
		catch
		{
		}
		_dsuSocket?.Dispose();
		_dsuSocket = null;
		_dsuPort = 0;
		_dsuPeers.Clear();
	}

	private async Task DsuReceiveLoopAsync(UdpClient socket, CancellationToken ct)
	{
		while (!ct.IsCancellationRequested)
		{
			try
			{
				UdpReceiveResult received = await socket.ReceiveAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				if (!DsuProtocolCodec.TryParseClientPacket(received.Buffer, out var parsed))
				{
					continue;
				}
				if (parsed.MessageType == 1048576)
				{
					byte[] array = DsuProtocolCodec.BuildVersionResponse(_instanceId);
					await socket.SendAsync(array, array.Length, received.RemoteEndPoint).ConfigureAwait(continueOnCapturedContext: false);
				}
				else if (parsed.MessageType == 1048577)
				{
					byte[] requestedSlots = parsed.RequestedSlots;
					byte[] array2 = requestedSlots;
					foreach (byte b in array2)
					{
						byte[] array3 = DsuProtocolCodec.BuildControllerInfoResponse(_instanceId, b, b == 0 && _sensorPresent, 5);
						await socket.SendAsync(array3, array3.Length, received.RemoteEndPoint).ConfigureAwait(continueOnCapturedContext: false);
					}
				}
				else if (parsed.MessageType == 1048578 && (parsed.DataRequestFlags == 0 || (((uint)parsed.DataRequestFlags & (true ? 1u : 0u)) != 0 && parsed.DataRequestSlot == 0)))
				{
					_dsuPeers[received.RemoteEndPoint] = DateTime.UtcNow.AddSeconds(5.0);
				}
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch (ObjectDisposedException)
			{
				break;
			}
			catch
			{
			}
		}
	}

	private void BroadcastDsuMotionFrame(long ticket, bool valid, long sampleTick, in DsuMotionSample motion, in DsuPadState pad)
	{
		if (_dsuPeers.IsEmpty)
		{
			return;
		}
		UdpClient? dsuSocket;
		lock (_dsuGate)
		{
			dsuSocket = _dsuSocket;
		}
		if (dsuSocket == null)
		{
			return;
		}
		DateTime utcNow = DateTime.UtcNow;
		lock (OverlayOutput.StreamLock(OverlayOutputChannel.Dsu))
		{
			XInputGamepad xInputGamepad = default(XInputGamepad);
			xInputGamepad.wButtons = pad.ButtonsMask;
			XInputGamepad pad2 = xInputGamepad;
			bool num = OverlayOutput.Filter(ticket, OverlayOutputChannel.Dsu, valid, ref pad2, sampleTick);
			DsuMotionSample motion2 = (OverlayOutput.Neutralize(ticket) ? new DsuMotionSample(motion.TimestampMicroseconds, 0f, 0f, 0f, 0f, 0f, 0f) : motion);
			DsuPadState pad3 = ((!num) ? default(DsuPadState) : pad with
			{
				ButtonsMask = pad2.wButtons
			});
			uint packetNumber = ++_dsuSequence;
			DsuProtocolCodec.WriteControllerDataPacket(_dsuFrame, _instanceId, 0, packetNumber, in motion2, in pad3, _sensorPresent, 5);
		}
		foreach (KeyValuePair<IPEndPoint, DateTime> dsuPeer in _dsuPeers)
		{
			DateTime value;
			if (dsuPeer.Value < utcNow)
			{
				_dsuPeers.TryRemove(dsuPeer.Key, out value);
				continue;
			}
			try
			{
				lock (OverlayOutput.StreamLock(OverlayOutputChannel.Dsu))
				{
					if (!OverlayOutput.Admit(ticket))
					{
						break;
					}
					dsuSocket.Send(_dsuFrame, 100, dsuPeer.Key);
				}
			}
			catch (Exception ex)
			{
				Trace.WriteLine("[Gyro] udp.Send failed: " + ex.Message);
				_dsuPeers.TryRemove(dsuPeer.Key, out value);
			}
		}
	}

	private void TrimDsuSubscribers()
	{
		if (_dsuPeers.IsEmpty)
		{
			return;
		}
		DateTime utcNow = DateTime.UtcNow;
		foreach (KeyValuePair<IPEndPoint, DateTime> dsuPeer in _dsuPeers)
		{
			if (dsuPeer.Value < utcNow)
			{
				_dsuPeers.TryRemove(dsuPeer.Key, out var _);
			}
		}
	}

	private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
	{
		if (e.Mode == PowerModes.Resume && !_disposed)
		{
			_reopenRequested = true;
			_processor.ResetFilterState();
			_wake.Set();
		}
	}

	private void StartPump()
	{
		if (!_disposed && _hardware && Interlocked.CompareExchange(ref _pumpStarted, 1, 0) == 0)
		{
			_pump = new Thread(PumpLoop)
			{
				Name = "MaxTool.GyroImuWorker",
				IsBackground = true,
				Priority = ThreadPriority.AboveNormal
			};
			_pump.SetApartmentState(ApartmentState.MTA);
			_pump.Start();
		}
	}

	private void PumpLoop()
	{
		ImuSession? imuSession = null;
		bool flag = false;
		long num = Stopwatch.GetTimestamp();
		long num2 = num;
		int num3 = 0;
		int num4 = 0;
		try
		{
			while (!_shutdown.IsCancellationRequested)
			{
				try
				{
					if (!flag || _reopenRequested)
					{
						_reopenRequested = false;
						flag = true;
						imuSession?.Dispose();
						imuSession = OpenImuSession();
						_sensorPresent = imuSession?.GyroSensor != null;
						_sensorLabel = imuSession?.GyroName ?? string.Empty;
						num4 = 0;
					}
					GyroSettings activeSettings;
					lock (_settingsGate)
					{
						activeSettings = _activeSettings;
					}
					if (_disposed || imuSession?.GyroSensor == null || (!(activeSettings.Mode != "off") && !_externalImuPassthrough && !_processor.IsCalibrating && !(DateTime.UtcNow <= _previewDeadlineUtc)))
					{
						if (imuSession != null && imuSession.IsStreaming)
						{
							imuSession.StopStreaming();
						}
						if (_pad.IsConnected)
						{
							_pad.Disconnect();
							_overlayDirty = false;
						}
						_rateHz = 0;
						_processor.ResetFilterState();
						_processor.ResetTriggerState();
						lock (_liveGate)
						{
							ResetLiveReadings();
						}
						num3 = 0;
						_wake.WaitOne(500);
						num = Stopwatch.GetTimestamp();
						num2 = num;
						continue;
					}
					if (!imuSession.IsStreaming)
					{
						imuSession.StartStreaming();
						num = Stopwatch.GetTimestamp();
						num2 = num;
						num3 = 0;
					}
					Thread.Sleep(9);
					long timestamp = Stopwatch.GetTimestamp();
					double num5 = (double)(timestamp - num) / (double)Stopwatch.Frequency;
					num = timestamp;
					long ticket = OverlayOutput.Ticket;
					if (!imuSession.TryReadMotion(out var gx, out var gy, out var gz, out var ax, out var ay, out var az))
					{
						num4++;
						if (num4 == 1 || num4 % 50 == 0)
						{
							Trace.WriteLine($"[Gyro] TryReadMotion returned false (#{num4})");
						}
						if (num4 >= 300)
						{
							_reopenRequested = true;
						}
						continue;
					}
					num4 = 0;
					num3++;
					double num6 = (double)(timestamp - num2) / (double)Stopwatch.Frequency;
					if (num6 >= 1.0)
					{
						_rateHz = Math.Clamp((int)Math.Round((double)num3 / num6), 1, 500);
						num3 = 0;
						num2 = timestamp;
					}
					if (_processor.IsCalibrating)
					{
						GyroCalibrationUpdate gyroCalibrationUpdate = _processor.FeedCalibrationSample(gx, gy, gz, num5);
						lock (_liveGate)
						{
							PublishCalibrationPreview(activeSettings, gx, gy, gz, ax, ay, az);
						}
						if (gyroCalibrationUpdate.Completed)
						{
							TaskCompletionSource<GyroCalibrationResult>? calCompletion;
							lock (_settingsGate)
							{
								calCompletion = _calCompletion;
								_calCompletion = null;
							}
							calCompletion?.TrySetResult(new GyroCalibrationResult(gyroCalibrationUpdate.BiasX, gyroCalibrationUpdate.BiasY, gyroCalibrationUpdate.BiasZ, gyroCalibrationUpdate.SampleCount));
						}
					}
					else
					{
						ProcessFrame(activeSettings, gx, gy, gz, ax, ay, az, num5, timestamp, ticket);
					}
				}
				catch (Exception value)
				{
					Trace.WriteLine($"[GyroMotionService] Worker tick error: {value}");
					_reopenRequested = true;
					Thread.Sleep(50);
				}
			}
		}
		finally
		{
			imuSession?.Dispose();
		}
	}

	private void ProcessFrame(GyroSettings cfg, double gx, double gy, double gz, double ax, double ay, double az, double dt, long nowStamp, long outputTicket)
	{
		double num = gx - cfg.BiasX;
		double num2 = gy - cfg.BiasY;
		double num3 = gz - cfg.BiasZ;
		double num4 = (cfg.SwapXY ? num2 : num);
		double num5 = (cfg.SwapXY ? num : num2);
		double num6 = num3;
		double num7 = (cfg.SwapXY ? ay : ax);
		double num8 = (cfg.SwapXY ? ax : ay);
		if (cfg.Mode == "off")
		{
			if (_pad.IsConnected)
			{
				_pad.Disconnect();
				_overlayDirty = false;
			}
			lock (_liveGate)
			{
				_rawPitch = num4;
				_rawYaw = num5;
				_rawRoll = num6;
				_rawAx = num7;
				_rawAy = num8;
				_rawAz = az;
				_livePitch = num4;
				_liveYaw = num5;
				_liveRoll = num6;
				_liveAx = num7;
				_liveAy = num8;
				_liveAz = az;
				_liveStickX = 0;
				_liveStickY = 0;
				_liveMouseActive = false;
				_liveActivation = false;
				return;
			}
		}
		GamepadInputSnapshot latestGamepadSnapshot = _input.LatestGamepadSnapshot;
		bool rawKeyPressed = GyroSignalProcessor.EvaluateRawTriggerPressed(cfg.Activation, latestGamepadSnapshot.Buttons, latestGamepadSnapshot.LeftTrigger, latestGamepadSnapshot.RightTrigger, (int vk) => (Win32Interop.NativeGetAsyncKeyState(vk) & 0x8000) != 0, 40);
		bool flag = _processor.EvaluateTriggerOutput(cfg.Activation, cfg.TriggerBehavior, rawKeyPressed);
		GyroMouseGateResult gyroMouseGateResult = GyroSignalProcessor.EvaluateMouseOutputGate(cfg.MouseEnabled, flag, _input.IsUiActive, _input.IsRecordingGyroTrigger, cfg.Activation, cfg.TriggerBehavior);
		bool outputMouse = gyroMouseGateResult.OutputMouse;
		double num9 = (GyroSignalProcessor.EvaluateOptionalButtonPressed(cfg.GainButton, latestGamepadSnapshot.Buttons, latestGamepadSnapshot.LeftTrigger, latestGamepadSnapshot.RightTrigger, (int vk) => (Win32Interop.NativeGetAsyncKeyState(vk) & 0x8000) != 0, 40) ? cfg.GainMultiplier : 1.0);
		GyroMouseOutput aim = _processor.ProcessSample(gx, gy, gz, dt, cfg, outputMouse && !cfg.VirtualPadEnabled, num9);
		GyroStickOutput gyroStickOutput = default(GyroStickOutput);
		if (cfg.VirtualPadEnabled)
		{
			if (_suppressedByProtocolController)
			{
				if (_pad.IsConnected)
				{
					_pad.Disconnect();
					_overlayDirty = false;
				}
				gyroStickOutput = (cfg.StickEnabled ? _processor.ComputeStickOutput(cfg, outputMouse, num9) : default(GyroStickOutput));
			}
			else
			{
				gyroStickOutput = DriveVirtualPad(cfg, outputMouse, num9, aim, ax, ay, az, nowStamp, outputTicket);
			}
		}
		else
		{
			if (_pad.IsConnected)
			{
				_pad.Disconnect();
				_overlayDirty = false;
			}
			if (outputMouse && (aim.Dx != 0 || aim.Dy != 0))
			{
				lock (OverlayOutput.StreamLock(OverlayOutputChannel.MotionPad))
				{
					if (!OverlayOutput.Neutralize(outputTicket) && OverlayOutput.Admit(outputTicket))
					{
						Win32Interop.SendMouseMove(aim.Dx, aim.Dy);
					}
				}
			}
		}
		lock (_liveGate)
		{
			_rawPitch = num4;
			_rawYaw = num5;
			_rawRoll = num6;
			_rawAx = num7;
			_rawAy = num8;
			_rawAz = az;
			_liveYaw = aim.FilteredYawDegPerSec;
			_livePitch = aim.FilteredPitchDegPerSec;
			_liveRoll = aim.FilteredRollDegPerSec;
			_liveAx = (cfg.SwapXY ? ay : ax);
			_liveAy = (cfg.SwapXY ? ax : ay);
			_liveAz = az;
			_liveStickX = gyroStickOutput.StickX;
			_liveStickY = gyroStickOutput.StickY;
			_liveMouseActive = outputMouse;
			_liveActivation = flag;
			_liveUiPaused = gyroMouseGateResult.PausedByUiFocus;
		}
		string mode = cfg.Mode;
		if (mode == "dsu" || mode == "both")
		{
			ulong timestampMicroseconds = (ulong)Math.Max(1.0, (double)nowStamp * 1000000.0 / (double)Stopwatch.Frequency);
			double num10 = gx - cfg.BiasX;
			double num11 = gy - cfg.BiasY;
			double num12 = gz - cfg.BiasZ;
			DsuMotionSample motion = new DsuMotionSample(timestampMicroseconds, (float)(cfg.SwapXY ? ay : ax), (float)(cfg.SwapXY ? ax : ay), (float)az, (float)(cfg.SwapXY ? num11 : num10), (float)(cfg.SwapXY ? num10 : num11), (float)num12);
			DsuPadState pad = new DsuPadState(latestGamepadSnapshot.Buttons, latestGamepadSnapshot.LeftTrigger, latestGamepadSnapshot.RightTrigger, latestGamepadSnapshot.ThumbLX, latestGamepadSnapshot.ThumbLY, latestGamepadSnapshot.ThumbRX, latestGamepadSnapshot.ThumbRY);
			BroadcastDsuMotionFrame(outputTicket, latestGamepadSnapshot.Connected, latestGamepadSnapshot.SampleTick, in motion, in pad);
		}
	}

	private GyroStickOutput DriveVirtualPad(GyroSettings cfg, bool mouseActive, double gain, GyroMouseOutput aim, double ax, double ay, double az, long nowStamp, long outputTicket)
	{
		bool ps4Ds4Enabled = cfg.Ps4Ds4Enabled;
		if (!_pad.IsConnected || _pad.IsDualShock4Mode != ps4Ds4Enabled)
		{
			long tickCount = Environment.TickCount64;
			if (_pad.IsConnected && _pad.IsDualShock4Mode != ps4Ds4Enabled)
			{
				_pad.Disconnect();
				_lastPadConnect = 0L;
			}
			if (tickCount - _lastPadConnect >= 3000)
			{
				_lastPadConnect = tickCount;
				_vigemReady = ViGEmVirtualGamepad.IsDriverInstalled();
				_hidHideReady = ViGEmVirtualGamepad.IsHidHideInstalled();
				if (_vigemReady)
				{
					_padError = (_pad.TryConnect(ps4Ds4Enabled, out string failure) ? string.Empty : failure);
				}
				else
				{
					_padError = "未检测到 ViGEmBus 虚拟手柄驱动";
				}
			}
		}
		lock (OverlayOutput.StreamLock(OverlayOutputChannel.MotionPad))
		{
			if (OverlayOutput.Neutralize(outputTicket))
			{
				if (_pad.IsConnected)
				{
					if (_pad.IsDualShock4Mode)
					{
						if (!OverlayOutput.Admit(outputTicket))
						{
							return default(GyroStickOutput);
						}
						_pad.SubmitDs4ReportEx(ViGEmVirtualGamepad.BuildDs4ReportFromXInput(default(XInputGamepad), passthroughButtons: false, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, (ushort)(nowStamp * 187500 / Stopwatch.Frequency)));
					}
					else
					{
						if (!OverlayOutput.Admit(outputTicket))
						{
							return default(GyroStickOutput);
						}
						_pad.SubmitReport(default(ViGEmXusbReport));
					}
					_overlayDirty = false;
				}
				return default(GyroStickOutput);
			}
			int connectedCount;
			if (ps4Ds4Enabled)
			{
				if (_pad.IsConnected)
				{
					XInputGamepad combined = default(XInputGamepad);
					bool valid = cfg.StickPassthrough && XInputInterop.TryGetCombinedGamepadState(out combined, out connectedCount);
					OverlayOutput.Filter(outputTicket, OverlayOutputChannel.MotionPad, valid, ref combined);
					double num = (mouseActive ? (aim.FilteredPitchDegPerSec * cfg.SensitivityY * gain) : 0.0);
					double num2 = (mouseActive ? (aim.FilteredYawDegPerSec * cfg.SensitivityX * gain) : 0.0);
					double gyroRollDegPerSec = (mouseActive ? (aim.FilteredRollDegPerSec * cfg.SensitivityX * gain) : 0.0);
					if (cfg.InvertX)
					{
						num2 = 0.0 - num2;
					}
					if (cfg.InvertY)
					{
						num = 0.0 - num;
					}
					ushort timestamp = (ushort)(nowStamp * 187500 / Stopwatch.Frequency);
					ViGEmDs4ReportEx report = ViGEmVirtualGamepad.BuildDs4ReportFromXInput(combined, cfg.StickPassthrough, num, num2, gyroRollDegPerSec, cfg.SwapXY ? ay : ax, cfg.SwapXY ? ax : ay, az, timestamp);
					if (!OverlayOutput.Admit(outputTicket))
					{
						return default(GyroStickOutput);
					}
					_pad.SubmitDs4ReportEx(report);
					_overlayDirty = true;
				}
				return default(GyroStickOutput);
			}
			GyroStickOutput result = _processor.ComputeStickOutput(cfg, mouseActive, gain);
			if (_pad.IsConnected)
			{
				bool flag = string.Equals(cfg.AimOutputTarget, "left_stick", StringComparison.Ordinal);
				if (cfg.StickPassthrough)
				{
					XInputGamepad combined2;
					bool valid2 = XInputInterop.TryGetCombinedGamepadState(out combined2, out connectedCount);
					OverlayOutput.Filter(outputTicket, OverlayOutputChannel.MotionPad, valid2, ref combined2);
					ViGEmXusbReport viGEmXusbReport = default(ViGEmXusbReport);
					viGEmXusbReport.Buttons = combined2.wButtons;
					viGEmXusbReport.LeftTrigger = combined2.bLeftTrigger;
					viGEmXusbReport.RightTrigger = combined2.bRightTrigger;
					viGEmXusbReport.ThumbLX = (flag ? GyroSignalProcessor.MergeStickAxis(combined2.sThumbLX, result.StickX) : combined2.sThumbLX);
					viGEmXusbReport.ThumbLY = (flag ? GyroSignalProcessor.MergeStickAxis(combined2.sThumbLY, result.StickY) : combined2.sThumbLY);
					viGEmXusbReport.ThumbRX = ((!flag) ? GyroSignalProcessor.MergeStickAxis(combined2.sThumbRX, result.StickX) : combined2.sThumbRX);
					viGEmXusbReport.ThumbRY = ((!flag) ? GyroSignalProcessor.MergeStickAxis(combined2.sThumbRY, result.StickY) : combined2.sThumbRY);
					ViGEmXusbReport report2 = viGEmXusbReport;
					if (!OverlayOutput.Admit(outputTicket))
					{
						return default(GyroStickOutput);
					}
					_pad.SubmitReport(report2);
					_overlayDirty = true;
				}
				else if (mouseActive || _overlayDirty)
				{
					ViGEmXusbReport viGEmXusbReport = default(ViGEmXusbReport);
					viGEmXusbReport.ThumbLX = (short)(flag ? result.StickX : 0);
					viGEmXusbReport.ThumbLY = (short)(flag ? result.StickY : 0);
					viGEmXusbReport.ThumbRX = (short)((!flag) ? result.StickX : 0);
					viGEmXusbReport.ThumbRY = (short)((!flag) ? result.StickY : 0);
					ViGEmXusbReport report3 = viGEmXusbReport;
					if (!OverlayOutput.Admit(outputTicket))
					{
						return default(GyroStickOutput);
					}
					_pad.SubmitReport(report3);
					_overlayDirty = result.StickX != 0 || result.StickY != 0;
				}
			}
			return result;
		}
	}

	private void ResetLiveReadings()
	{
		_liveYaw = 0.0;
		_livePitch = 0.0;
		_liveRoll = 0.0;
		_liveStickX = 0;
		_liveStickY = 0;
		_liveMouseActive = false;
		_liveActivation = false;
		_liveUiPaused = false;
	}

	private void PublishCalibrationPreview(GyroSettings cfg, double gx, double gy, double gz, double ax, double ay, double az)
	{
		double num = gx - cfg.BiasX;
		double num2 = gy - cfg.BiasY;
		double num3 = gz - cfg.BiasZ;
		_liveYaw = (cfg.SwapXY ? (0.0 - num) : (0.0 - num2));
		_livePitch = (cfg.SwapXY ? num2 : num);
		_liveRoll = 0.0 - num3;
		_liveAx = (cfg.SwapXY ? ay : ax);
		_liveAy = (cfg.SwapXY ? ax : ay);
		_liveAz = az;
		_liveMouseActive = false;
		_liveActivation = false;
		_liveUiPaused = false;
	}

	private static ImuSession? OpenImuSession()
	{
		try
		{
			Type? typeFromCLSID = Type.GetTypeFromCLSID(SensorClassIds.ManagerClassId);
			if ((object?)typeFromCLSID == null)
			{
				return null;
			}
			if (!(Activator.CreateInstance(typeFromCLSID) is ISensorManager sensorManager))
			{
				return null;
			}
			string friendlyOut;
			ISensor? sensor = SelectActiveSensor(sensorManager, SensorClassIds.GyrometerKind, out friendlyOut);
			if (sensor == null)
			{
				Marshal.ReleaseComObject(sensorManager);
				return null;
			}
			string friendlyOut2;
			ISensor? accelerometerDevice = SelectActiveSensor(sensorManager, SensorClassIds.AccelerometerKind, out friendlyOut2);
			return new ImuSession(sensorManager, sensor, accelerometerDevice, friendlyOut);
		}
		catch
		{
			return null;
		}
	}

	private static ISensor? SelectActiveSensor(ISensorManager sensorManager, Guid sensorType, out string friendlyOut)
	{
		friendlyOut = string.Empty;
		if (sensorManager.GetSensorsByType(ref sensorType, out ISensorCollection ppSensorsFound) != 0 || ppSensorsFound == null)
		{
			return null;
		}
		try
		{
			if (ppSensorsFound.GetCount(out var pCount) != 0 || pCount == 0)
			{
				return null;
			}
			ISensor? sensor = null;
			string text = string.Empty;
			for (uint num = 0u; num < pCount; num++)
			{
				if (ppSensorsFound.GetAt(num, out ISensor ppSensor) != 0 || ppSensor == null)
				{
					continue;
				}
				ppSensor.GetFriendlyName(out string? pFriendlyName);
				if (pFriendlyName == null)
				{
					pFriendlyName = "IMU Sensor";
				}
				if (ppSensor.GetState(out var pState) == 0 && pState == 0)
				{
					friendlyOut = pFriendlyName;
					if (sensor != null)
					{
						Marshal.ReleaseComObject(sensor);
					}
					return ppSensor;
				}
				if (sensor == null)
				{
					sensor = ppSensor;
					text = pFriendlyName;
				}
				else
				{
					Marshal.ReleaseComObject(ppSensor);
				}
			}
			friendlyOut = text;
			return sensor;
		}
		finally
		{
			Marshal.ReleaseComObject(ppSensorsFound);
		}
	}

	private static double ExtractNumeric(ISensorDataReport dataReport, PropertyKey propKey)
	{
		Variant pValue = default(Variant);
		try
		{
			if (dataReport.GetSensorValue(ref propKey, out pValue) != 0)
			{
				return double.NaN;
			}
			return pValue.variantKind switch
			{
				5 => pValue.doubleValue, 
				4 => pValue.floatValue, 
				3 => pValue.signedValue, 
				19 => pValue.unsignedValue, 
				_ => double.NaN, 
			};
		}
		finally
		{
			NativeVariantClear(ref pValue);
		}
	}

	[DllImport("ole32.dll", EntryPoint = "VariantClear")]
	private static extern int NativeVariantClear(ref Variant variantData);
}
