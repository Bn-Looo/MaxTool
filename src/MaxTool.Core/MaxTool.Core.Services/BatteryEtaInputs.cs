namespace MaxTool.Core.Services;

public readonly record struct BatteryEtaInputs(bool HasBattery, bool IsAcOnline, bool IsCharging, bool IsBatteryDischarging, string? PowerRuntimeMode, int BatteryPercent, double RemainingWh, double FullWh, double DischargeWatts, double SystemDrawWatts, int DriverEtaSeconds);
