namespace MaxTool.Core.Services;

public sealed record DockPerformanceDelta(string Status, double? TemperatureC, double? Watts, double? LowFps);
