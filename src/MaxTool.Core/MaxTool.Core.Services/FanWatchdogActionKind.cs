namespace MaxTool.Core.Services;

public enum FanWatchdogActionKind
{
	None,
	SuspendedNoOp,
	ApplyDesiredMode,
	ReleaseToBiosAutoForSuspend,
	TemporaryThermalFallbackToAuto
}
