namespace MaxTool.Core.Services;

public sealed record PowerRuntimeResult(double SystemDrawWatts, double? ChargerInputWatts, double ChargeWatts, double BatteryDischargeWatts, double NextEmaSystemDrawWatts, double NextSlowApuWatts, int? EstimatedStandbyMinutes, bool IsBypassPower, string RuntimeMode);
