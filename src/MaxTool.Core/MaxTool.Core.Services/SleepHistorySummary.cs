namespace MaxTool.Core.Services;

public sealed record SleepHistorySummary(string Status, int Days, bool Truncated, int KernelSleepNotices, int KernelWakeNotices, int StandbyPaired, int EnteredLowPower, int DidNotEnterLowPower, int LowPowerUnknown, double? StandbyMedianSeconds, double? LowPowerMedianSeconds);
