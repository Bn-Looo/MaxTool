using System;
using System.Collections.Generic;

namespace MaxTool.Core.Scheduling;

public sealed class CpuCluster
{
	public string Name { get; init; } = "";


	public IReadOnlyList<int> LogicalCpus { get; init; } = Array.Empty<int>();


	public IReadOnlyList<CpuPhysicalCore> Cores { get; init; } = Array.Empty<CpuPhysicalCore>();

}
