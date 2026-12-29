using System;

namespace MaxTool.App.Services;

public sealed record GovernedProcessInfo(int ProcessId, string ProcessName, string? ExecutablePath, GovernanceActions AppliedActions, GovernanceEscalationLevel LevelApplied, DateTime AppliedUtc);
