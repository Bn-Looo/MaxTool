namespace MaxTool.Core.Models;

public sealed class TrainerInstallInfo
{
	public string GameId { get; set; } = string.Empty;


	public string GameTitle { get; set; } = string.Empty;


	public string TrainerTitle { get; set; } = string.Empty;


	public string PageUrl { get; set; } = string.Empty;


	public string VersionName { get; set; } = string.Empty;


	public string InstalledSha256 { get; set; } = string.Empty;

    public string ExePath { get; set; } = string.Empty;


	public string InstallDirectory { get; set; } = string.Empty;


	public string InstalledAtUtc { get; set; } = string.Empty;

}
