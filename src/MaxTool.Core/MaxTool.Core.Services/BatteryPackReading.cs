namespace MaxTool.Core.Services;

public sealed record BatteryPackReading(double? DesignWh, double? FullWh, double? RemainingWh, int? CycleCount);
