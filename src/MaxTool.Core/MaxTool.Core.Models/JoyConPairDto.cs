namespace MaxTool.Core.Models;

public sealed class JoyConPairDto
{
	public string PairId { get; set; } = string.Empty;


	public string LeftDeviceId { get; set; } = string.Empty;


	public string RightDeviceId { get; set; } = string.Empty;


	public string Mode { get; set; } = "combined";


	public bool LeftConnected { get; set; }

	public bool RightConnected { get; set; }

	public int LeftBatteryPercent { get; set; } = -1;


	public int RightBatteryPercent { get; set; } = -1;

}
