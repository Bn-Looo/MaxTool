namespace MaxTool.Core.Services;

public readonly record struct ThermalProtectionResult(int TargetPct, bool ProtectionActive, bool BypassSmoothing);
