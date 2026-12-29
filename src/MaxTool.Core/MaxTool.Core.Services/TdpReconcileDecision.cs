namespace MaxTool.Core.Services;

public readonly record struct TdpReconcileDecision(bool ShouldApply, TdpReapplyReason Reason, string Diagnostic);
