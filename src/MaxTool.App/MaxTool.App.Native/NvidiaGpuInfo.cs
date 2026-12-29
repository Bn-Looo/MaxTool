namespace MaxTool.App.Native;

public sealed class NvidiaGpuInfo
{
	public int Index { get; set; }

	public string Name { get; set; } = string.Empty;


	public string BusId { get; set; } = string.Empty;


	public int PcieGen { get; set; }

	public int PcieWidth { get; set; }

	public int MemoryTotalMb { get; set; }

	public string DriverVersion { get; set; } = string.Empty;


	public bool ExternalGuess { get; set; }

	public string LinkText { get; set; } = string.Empty;

}
