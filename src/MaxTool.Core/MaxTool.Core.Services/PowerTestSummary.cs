namespace MaxTool.Core.Services;

public sealed record PowerTestSummary(int LimitWatts, int Samples, double Fps, double ApuWatts, double FpsPerWatt, double? LowFps = null, int? PeakTempC = null);
