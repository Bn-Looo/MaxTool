using System;

namespace MaxTool.Core.Saves;

public sealed class SavePathCandidate
{
	public string Path { get; set; } = string.Empty;


	public string Reason { get; set; } = string.Empty;


	public bool Exists { get; set; }

	public string ProbeState { get; set; } = "unknown";


	public long SizeBytes { get; set; }

	public int FileCount { get; set; }

	public DateTimeOffset? LastWriteAt { get; set; }

	public bool Selected { get; set; }

	public string Source { get; set; } = string.Empty;


	public int Score { get; set; }
}
