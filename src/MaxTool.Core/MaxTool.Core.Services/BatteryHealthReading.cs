namespace MaxTool.Core.Services;

public sealed record BatteryHealthReading(double? DesignWh, double? FullWh, double? RemainingWh, double? HealthPercent, int? CycleCount, bool? AcOnline, string Source);
