using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class SteadyEcoBackupDocument
{
	public Guid SchemeGuid { get; set; }

	// True after the first actual slot write is authorized; persisted before that write.
	public bool ActivationPending { get; set; }

	public bool HasOriginalOverlayScheme { get; set; }

	public Guid OriginalOverlaySchemeGuid { get; set; }

	public DateTime CapturedAtUtc { get; set; }

	public List<PowerSettingEntryBackup> Entries { get; set; } = new List<PowerSettingEntryBackup>();

}
