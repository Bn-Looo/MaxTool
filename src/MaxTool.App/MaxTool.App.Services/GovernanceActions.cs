using System;

namespace MaxTool.App.Services;

[Flags]
public enum GovernanceActions
{
	None = 0,
	CpuPriorityIdle = 1,
	PowerThrottling = 2,
	TimerResolutionSuppressed = 4,
	IoPriorityLow = 8,
	MemoryPriorityLow = 0x10
}
