namespace MaxTool.App.Native;

public sealed class SteamDeckComponentStatusDto
{
	public bool Installed { get; set; }

	public bool DriverReady { get; set; }

	public bool DotNet10Ready { get; set; }

	public string Version { get; set; } = string.Empty;


	public string InstallDir { get; set; } = string.Empty;


	public bool Busy { get; set; }

	public int Progress { get; set; }

	public string OperationText { get; set; } = string.Empty;


	public string LastError { get; set; } = string.Empty;


	public bool HostAvailable { get; set; }

	public bool RebootRecommended { get; set; }
}
