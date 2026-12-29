namespace MaxTool.Core.Services;

public sealed record Standby507Result(string Status, bool? ZeroDrips = null, bool? AudioPlaying = null, bool? MouseWake = null, decimal? DrainPctPerHour = null, bool? HighDrain = null, bool OsBudgetExit = false);
