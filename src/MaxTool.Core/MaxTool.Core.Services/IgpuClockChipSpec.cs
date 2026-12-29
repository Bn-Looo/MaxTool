namespace MaxTool.Core.Services;

public sealed record IgpuClockChipSpec(string ChipId, string DisplayName, string Vendor, int MinMhz, int MaxMhz, int DefaultFloatMinMhz, int DefaultFloatMaxMhz, (int TdpWatts, int ClockMhz)[] TdpClockCurve);
