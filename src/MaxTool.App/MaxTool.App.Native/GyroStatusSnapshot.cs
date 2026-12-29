namespace MaxTool.App.Native;

public sealed class GyroStatusSnapshot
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
}
