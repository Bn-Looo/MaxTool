namespace MaxTool.Core.Models;

public sealed class ComponentReleaseAsset
{
	public string Name { get; set; } = string.Empty;


	public string DownloadUrl { get; set; } = string.Empty;


	public string? Digest { get; set; }

	public long SizeBytes { get; set; }
}
