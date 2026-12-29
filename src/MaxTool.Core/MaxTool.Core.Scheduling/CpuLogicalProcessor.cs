namespace MaxTool.Core.Scheduling;

public sealed record CpuLogicalProcessor(int Group, int LogicalIndex, int CoreIndex, uint SetId, int CacheIndex = 0, int EfficiencyClass = 0, bool Available = true)
{
	public int Number => checked(Group * 64 + LogicalIndex);
}
