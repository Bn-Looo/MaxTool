namespace MaxTool.Core.Services;

public sealed record GamePerformanceBucket(int OffsetSeconds, GamePerformanceMetric? EtwFps, GamePerformanceMetric? RtssFps, GamePerformanceMetric? ApuWatts, GamePerformanceMetric? CpuTempC, GamePerformanceMetric? AmdGpuTempC, GamePerformanceMetric? NvidiaGpuTempC, GamePerformanceMetric? NvidiaGpuWatts);
