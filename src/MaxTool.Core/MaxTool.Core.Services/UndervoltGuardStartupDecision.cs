namespace MaxTool.Core.Services;

public sealed record UndervoltGuardStartupDecision(bool TrippedRollback, bool FingerprintChanged, bool CanAutoApply, string Notice, UndervoltGuardRecord Record);
