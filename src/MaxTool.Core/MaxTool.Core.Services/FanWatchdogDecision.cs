namespace MaxTool.Core.Services;

public readonly record struct FanWatchdogDecision(FanWatchdogActionKind Action, string EffectiveMode, int EffectiveTempC, bool ForceWrite, bool ReinitEcBeforeWrite, string Reason);
