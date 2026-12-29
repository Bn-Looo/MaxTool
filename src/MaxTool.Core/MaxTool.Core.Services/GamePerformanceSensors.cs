namespace MaxTool.Core.Services;

public readonly record struct GamePerformanceSensors(double? ApuWatts, double? CpuTempC, double? AmdGpuTempC, double? NvidiaGpuTempC, double? NvidiaGpuWatts);
