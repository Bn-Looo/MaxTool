namespace MaxTool.Core.Models;

public sealed class GamePerformanceProfile
{
	public string GameId { get; set; } = "";


	public string GameName { get; set; } = "";


	public bool Enabled { get; set; }

	public int TdpWatts { get; set; }

	public int RefreshRateHz { get; set; }

	public int CpuMaxFreqMhz { get; set; }

	public string GyroModeOverride { get; set; } = "";


	public double GyroSensitivityScale { get; set; } = 1.0;

}
