using System;
using System.Collections.Generic;

namespace MaxTool.App.Services;

public sealed class BackgroundGovernanceSnapshot
{
	public bool Enabled { get; init; }

	public GovernanceMode Mode { get; init; }

	public bool SessionActive { get; init; }

	public GovernanceEscalationLevel EscalationLevel { get; init; }

	public int GameProcessId { get; init; }

	public string? GameProcessName { get; init; }

	public int GovernedCount { get; init; }

	public IReadOnlyList<GovernedProcessInfo> Governed { get; init; } = Array.Empty<GovernedProcessInfo>();


	public int CpuLoadPercent { get; init; }

	public int MemoryLoadPercent { get; init; }

	public long TickCount { get; init; }

	public long TotalApplied { get; init; }

	public long TotalRestored { get; init; }

	public long TotalFailed { get; init; }

	public DateTime? LastTickUtc { get; init; }

	public string? LastError { get; init; }

	public bool RecoveryPending { get; init; }

	public string? RecoveryReport { get; init; }
}
