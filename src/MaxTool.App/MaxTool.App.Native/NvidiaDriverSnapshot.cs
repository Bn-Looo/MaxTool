namespace MaxTool.App.Native;

public sealed class NvidiaDriverSnapshot
{
	public bool EgpuPresent { get; set; }

	public string DeviceState { get; set; } = "unknown";


	public string DeviceId { get; set; } = string.Empty;


	public bool DisplayServiceRunning { get; set; }

	public bool ContainerServiceRunning { get; set; }

	public bool PausedFlagPresent { get; set; }

	public string PausedFlagDetail { get; set; } = string.Empty;


	public string LastAction { get; set; } = string.Empty;


	public string Debug { get; set; } = string.Empty;

}
