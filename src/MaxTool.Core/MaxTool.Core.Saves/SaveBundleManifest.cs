using System;
using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveBundleManifest
{
	public int Format { get; set; } = 1;


	public string App { get; set; } = "MaxTool";


	public string GameId { get; set; } = string.Empty;


	public string Title { get; set; } = string.Empty;


	public DateTimeOffset ExportedAt { get; set; }

	public List<string> Paths { get; set; } = new List<string>();


	public bool AutoBackupOnExit { get; set; }

	public bool AutoTimedBackup { get; set; }

	public bool AutoWatchBackup { get; set; }

	public List<SaveBackupRecord> Backups { get; set; } = new List<SaveBackupRecord>();

}
