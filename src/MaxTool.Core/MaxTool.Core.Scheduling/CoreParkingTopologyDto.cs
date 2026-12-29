using System.Collections.Generic;

namespace MaxTool.Core.Scheduling;

public sealed class CoreParkingTopologyDto
{
	public string CpuName { get; set; } = string.Empty;

	public bool TopologyValid { get; set; } = true;

	public int TotalPhysicalCores { get; set; }

	public int TotalLogicalProcessors { get; set; }

	public int ClusterCount { get; set; } = 1;


	public bool IsHybrid { get; set; }

	public int PCoreCount { get; set; }

	public int ECoreCount { get; set; }

	public bool SmtEnabled { get; set; }

	public int ActiveLogicalCount { get; set; }

	public int ParkedLogicalCount { get; set; }

	public List<bool> LogicalParkedFlags { get; set; } = new List<bool>();

}
