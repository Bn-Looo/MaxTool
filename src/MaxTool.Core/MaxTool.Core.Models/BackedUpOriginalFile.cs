namespace MaxTool.Core.Models;

public sealed class BackedUpOriginalFile
{
	public string RelativePath { get; set; } = string.Empty;


	public string BackupFileName { get; set; } = string.Empty;


	public string Sha256 { get; set; } = string.Empty;


	public string? InjectedSha256 { get; set; }
}
