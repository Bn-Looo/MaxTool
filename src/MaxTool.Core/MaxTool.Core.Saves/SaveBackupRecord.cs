using System;
using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveBackupRecord
{
	public string Id { get; set; } = string.Empty;


	public string GameId { get; set; } = string.Empty;


	public string GameTitle { get; set; } = string.Empty;


	public DateTimeOffset CreatedAt { get; set; }

	public long SizeBytes { get; set; }

	public int FileCount { get; set; }

	public string Kind { get; set; } = "manual";


	public string? Label { get; set; }

	public string ZipPath { get; set; } = string.Empty;


	public List<string> SourcePaths { get; set; } = new List<string>();

}
