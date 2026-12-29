namespace MaxTool.Core.Models;

public sealed class JoyConDeviceDto
{
	public string DeviceId { get; set; } = string.Empty;


	public string DevicePath { get; set; } = string.Empty;


	public string Serial { get; set; } = string.Empty;


	public string Side { get; set; } = "unknown";


	public bool Connected { get; set; }

	public int BatteryPercent { get; set; } = -1;


	public string BatteryLevelText { get; set; } = "未读到";


	public bool Charging { get; set; }

	public bool Calibrated { get; set; }

	public string PairedId { get; set; } = string.Empty;

}
