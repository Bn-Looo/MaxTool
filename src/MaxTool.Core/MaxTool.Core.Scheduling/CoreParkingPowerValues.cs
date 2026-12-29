namespace MaxTool.Core.Scheduling;

public sealed class CoreParkingPowerValues
{
	public int MinCoresPct { get; set; }

	public int MaxCoresPct { get; set; } = 100;


	public int MinPCoresPct { get; set; }

	public int MaxPCoresPct { get; set; } = 100;


	public int MaxCores { get; set; }

	public int MaxPCores { get; set; }

	public int MaxECores { get; set; }
}
