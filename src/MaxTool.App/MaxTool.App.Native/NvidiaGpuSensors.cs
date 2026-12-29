namespace MaxTool.App.Native;

public sealed class NvidiaGpuSensors
{
	public bool TempValid;

	public bool UsageValid;

	public bool CoreValid;

	public bool MemClockValid;

	public bool PowerValid;

	public bool LimitValid;

	public bool MemoryValid;

	public int Index { get; set; }

	public string Name { get; set; } = string.Empty;


	public bool Ok { get; set; }

	public string AdapterIdentity { get; set; } = string.Empty;
	// Exact NVML PCI tuple; a failed or unsupported query leaves every field unknown.
	public uint? AdapterPciDomain { get; set; }
	public uint? AdapterPciBus { get; set; }
	public uint? AdapterPciDevice { get; set; }
	public uint? AdapterPciFunction { get; set; }


	public int TempC { get; set; }

	public int GpuUsagePercent { get; set; }

	public int MemUsagePercent { get; set; }

	public int CoreClockMhz { get; set; }

	public int MemClockMhz { get; set; }

	public double PowerW { get; set; }

	public double PowerLimitW { get; set; }

	public int MemUsedMb { get; set; }

	public int MemTotalMb { get; set; }
}
