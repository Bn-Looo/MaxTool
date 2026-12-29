namespace MaxTool.Core.Diagnostics;

public sealed class DiagnosticBundleLog
{
	public required string EntryName { get; init; }

	public required string FilePath { get; init; }

	public int MaxBytes { get; init; } = 204800;

}
