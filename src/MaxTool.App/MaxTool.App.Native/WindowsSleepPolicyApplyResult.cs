namespace MaxTool.App.Native;

public sealed record WindowsSleepPolicyApplyResult(bool Ok, bool Verified, string Message, WindowsSleepPolicySnapshot Policy);
