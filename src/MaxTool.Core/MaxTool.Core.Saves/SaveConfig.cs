using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveConfig
{
	public List<SaveGameTarget> Games { get; set; } = new List<SaveGameTarget>();


	public int MaxBackupsPerGame { get; set; } = 20;


	public double MaxTotalSizeGbPerGame { get; set; } = 4.0;


	public string? CustomBackupRoot { get; set; }

	public SaveCloudConfig Cloud { get; set; } = new SaveCloudConfig();


	public bool AutoOnExitEnabled { get; set; }

	public int AutoOnExitDelaySeconds { get; set; } = 6;


	public bool AutoTimedEnabled { get; set; }

	public int AutoTimedIntervalMinutes { get; set; } = 30;


	public bool AutoWatchEnabled { get; set; }

	public int AutoWatchDebounceSeconds { get; set; } = 45;

}
