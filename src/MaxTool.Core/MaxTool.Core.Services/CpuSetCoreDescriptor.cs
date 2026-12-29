namespace MaxTool.Core.Services;

public sealed record CpuSetCoreDescriptor(uint CpuSetId, ushort Group, byte LogicalProcessorIndex, byte CoreIndex, byte LastLevelCacheIndex, byte EfficiencyClass);
