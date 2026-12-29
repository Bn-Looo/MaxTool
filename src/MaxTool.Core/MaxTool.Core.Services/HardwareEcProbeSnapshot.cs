namespace MaxTool.Core.Services;

public sealed class HardwareEcProbeSnapshot
{
	public bool Attempted { get; set; }

	public bool ReadSucceeded { get; set; }

	public bool ZeroWriteGuaranteed { get; set; } = true;


	public string ControlLevel { get; set; } = "Unsupported";


	public string MatchedModelId { get; set; } = "";


	public string MatchedModelName { get; set; } = "";


	public string EcFamily { get; set; } = "Unknown";


	public int LpcIoSlot { get; set; } = -1;


	public string Ports { get; set; } = "";


	public string SuperIoChipIdHex { get; set; } = "";


	public int ObservedRpm { get; set; }

	public string RpmRawHex { get; set; } = "";


	public string ManualEnableRegHex { get; set; } = "";


	public string ManualEnableValHex { get; set; } = "";


	public string PwmWriteRegHex { get; set; } = "";


	public string PwmWriteValHex { get; set; } = "";


	public string PwmWrite2ValHex { get; set; } = "";


	public string Wm2PwmCtrHex { get; set; } = "";


	public int PwmMax { get; set; }

	public string Note { get; set; } = "";

}
