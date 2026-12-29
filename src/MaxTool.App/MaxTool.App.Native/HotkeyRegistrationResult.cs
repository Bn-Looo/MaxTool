namespace MaxTool.App.Native;

public sealed record HotkeyRegistrationResult(int Id, string Action, string Requested, string Effective, bool Ok, int ErrorCode, bool IsFallback, string SkipReason);
