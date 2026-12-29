namespace MaxTool.App.Bridge;

internal sealed record GamePerformanceSource(string Source, int Pid, int Samples, double AverageFps, double? OnePercentLow, long CapturedIntervals = 0L, int? OffsetSeconds = null, int? ThroughSeconds = null, long? FramesAtLeast50Ms = null, long? FramesAtLeast100Ms = null);
