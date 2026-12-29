namespace MaxTool.Core.Services;

public readonly record struct SleepInterruptClock(ulong IncludingSleep100ns, ulong AwakeOnly100ns);
