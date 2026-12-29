namespace MaxTool.App.Native;

public sealed class ArtworkCandidate
{
	public int AppId { get; set; }

	public string Title { get; set; } = string.Empty;


	public string CoverUrl { get; set; } = string.Empty;


	public string? ThumbUrl { get; set; }
}
