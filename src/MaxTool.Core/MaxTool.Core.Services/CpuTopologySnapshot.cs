using System;

namespace MaxTool.Core.Services;

public sealed class CpuTopologySnapshot
{
	public CpuTopologyKind Kind { get; init; }

	public int PhysicalCoreCount { get; init; }

	public int LogicalProcessorCount { get; init; }

	public int PerformanceCoreCount { get; init; }

	public int EfficiencyCoreCount { get; init; }

	public int L3ClusterCount { get; init; } = 1;


	public int TotalL3SizeMb { get; init; }

	public string SummaryBadge { get; init; } = string.Empty;


	public string StrategyHint { get; init; } = string.Empty;


	public uint[] AllCpuSetIds { get; init; } = Array.Empty<uint>();


	public uint[] BackgroundCpuSetIds { get; init; } = Array.Empty<uint>();


	public uint[] PrimaryGameCpuSetIds { get; init; } = Array.Empty<uint>();

}
