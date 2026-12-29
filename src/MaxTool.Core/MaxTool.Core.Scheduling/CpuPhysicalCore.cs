using System;
using System.Collections.Generic;

namespace MaxTool.Core.Scheduling;

public sealed class CpuPhysicalCore
{
	public int Group { get; init; }

	public int Index { get; init; }

	public int FirstLogicalCpu { get; init; }

	public IReadOnlyList<int> LogicalCpus { get; init; } = Array.Empty<int>();


	public long Mask { get; init; }
}
