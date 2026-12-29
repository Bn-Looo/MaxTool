namespace MaxTool.App.Native;

public sealed class AmdTelemetrySnapshot
{
	public bool Available { get; set; }

	public string AdapterLabel { get; set; } = "AMD Radeon 8060S";


	public int GpuUsagePercent { get; set; }

	public int GfxClockMhz { get; set; }

	// Only populated by a successful, unambiguous integrated GPU PMLog read.
	public bool IgpuUsageValid { get; set; }

	public bool IgpuClockValid { get; set; }

	public long IgpuTelemetryCapturedTickMs { get; set; }

	public int MemClockMhz { get; set; }

	public int SocClockMhz { get; set; }

	public int CpuClockMhz { get; set; }

	public int ApuPowerWatts { get; set; }

	public bool ApuPowerValid { get; set; }

	public int GpuTempC { get; set; }

	public int SocTempC { get; set; }

	public int CpuTempC { get; set; }

	public bool CpuTempDirect { get; set; }

	public int VramUsedMb { get; set; }

	public int VramTotalMb { get; set; }

	public int SharedVramUsedMb { get; set; }

	public int SharedVramTotalMb { get; set; }
}
