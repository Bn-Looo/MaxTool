namespace MaxTool.Core.Services;

public sealed class GpdHidProbeEntry
{
	public string VidHex { get; set; } = "";


	public string PidHex { get; set; } = "";


	public string ControllerGeneration { get; set; } = "Unknown";


	public string UsagePageHex { get; set; } = "";


	public string UsageHex { get; set; } = "";


	public int InputReportLength { get; set; }

	public int OutputReportLength { get; set; }
}
