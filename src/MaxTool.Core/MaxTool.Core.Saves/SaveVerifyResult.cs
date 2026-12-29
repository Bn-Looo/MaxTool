using System;
using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveVerifyResult
{
	public bool Ok { get; set; }

	public string Message { get; set; } = string.Empty;


	public string BackupId { get; set; } = string.Empty;


	public int Entries { get; set; }

	public long Bytes { get; set; }

	public List<string> BadEntries { get; set; } = new List<string>();


	public string? ManifestGameTitle { get; set; }

	public DateTimeOffset? ManifestCreatedAt { get; set; }
}
