namespace MaxTool.App.Native;

public sealed class GyroLiveReadingSnapshot
{
	public bool SensorAvailable { get; set; }

	public string SensorName { get; set; } = string.Empty;


	public int SampleRateHz { get; set; }

	public string EffectiveMode { get; set; } = "off";


	public string AimOutputTarget { get; set; } = "mouse";


	public bool MouseEnabled { get; set; }

	public bool StickEnabled { get; set; }

	public bool DsuEnabled { get; set; }

	public bool ToggleLatched { get; set; }

	public bool HasGameProfileOverride { get; set; }

	public bool IsCalibrating { get; set; }

	public double CalibrationProgress { get; set; }

	public bool DsuListening { get; set; }

	public int DsuPort { get; set; } = 26760;


	public int DsuClientCount { get; set; }

	public string DsuError { get; set; } = string.Empty;


	public bool ViGEmInstalled { get; set; }

	public bool ViGEmConnected { get; set; }

	public int? ViGEmUserIndex { get; set; }

	public string ViGEmError { get; set; } = string.Empty;


	public bool HidHideInstalled { get; set; }

	public double YawDegPerSec { get; set; }

	public double PitchDegPerSec { get; set; }

	public double RollDegPerSec { get; set; }

	public double AccelX { get; set; }

	public double AccelY { get; set; }

	public double AccelZ { get; set; }

	public short StickX { get; set; }

	public short StickY { get; set; }

	public bool MouseOutputActive { get; set; }

	public bool ActivationHeld { get; set; }

	public bool PausedByUiFocus { get; set; }

	internal void AdoptStatus(GyroStatusSnapshot status)
	{
		SensorAvailable = status.SensorAvailable;
		SensorName = status.SensorName;
		SampleRateHz = status.SampleRateHz;
		EffectiveMode = status.EffectiveMode;
		AimOutputTarget = status.AimOutputTarget;
		MouseEnabled = status.MouseEnabled;
		StickEnabled = status.StickEnabled;
		DsuEnabled = status.DsuEnabled;
		ToggleLatched = status.ToggleLatched;
		HasGameProfileOverride = status.HasGameProfileOverride;
		IsCalibrating = status.IsCalibrating;
		CalibrationProgress = status.CalibrationProgress;
		DsuListening = status.DsuListening;
		DsuPort = status.DsuPort;
		DsuClientCount = status.DsuClientCount;
		DsuError = status.DsuError;
		ViGEmInstalled = status.ViGEmInstalled;
		ViGEmConnected = status.ViGEmConnected;
		ViGEmUserIndex = status.ViGEmUserIndex;
		ViGEmError = status.ViGEmError;
		HidHideInstalled = status.HidHideInstalled;
	}
}
