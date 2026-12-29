using System;

namespace MaxTool.Core.Services;

public sealed class PowerSettingEntryBackup
{
	public string Key { get; set; } = string.Empty;


	public Guid SubGroupGuid { get; set; }

	public Guid SettingGuid { get; set; }

	public uint OriginalAcValue { get; set; }

	public uint OriginalDcValue { get; set; }
}
