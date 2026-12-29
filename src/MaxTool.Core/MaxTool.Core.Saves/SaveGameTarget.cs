using System;
using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveGameTarget
{
	public string GameId { get; set; } = string.Empty;


	public string Title { get; set; } = string.Empty;


	public List<string> Paths { get; set; } = new List<string>();


	public bool Enabled { get; set; } = true;


	public bool AutoBackupOnExit { get; set; } = true;


	public DateTimeOffset? LastBackupAt { get; set; }

	public long LastBackupBytes { get; set; }

	public string? LastBackupId { get; set; }

	public bool AutoTimedBackup { get; set; }

	public bool AutoWatchBackup { get; set; }

	public DateTimeOffset? LastAutoBackupAt { get; set; }
}
