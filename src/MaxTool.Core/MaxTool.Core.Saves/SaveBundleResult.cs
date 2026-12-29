namespace MaxTool.Core.Saves;

public sealed class SaveBundleResult
{
	public bool Ok { get; set; }

	public string Message { get; set; } = string.Empty;


	public string? Path { get; set; }

	public string GameId { get; set; } = string.Empty;


	public string GameTitle { get; set; } = string.Empty;


	public int Backups { get; set; }

	public int Imported { get; set; }

	public int Skipped { get; set; }

	public int SkippedExisting { get; set; }

	public int SkippedMissing { get; set; }

	public int SkippedInvalid { get; set; }

	public long Bytes { get; set; }
}
