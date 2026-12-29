using System;
using System.Collections.Generic;

namespace MaxTool.App.Services;

public sealed class GovernanceStateView
{
	public bool Enabled { get; init; }

	public string Level { get; init; } = "narrow";


	public string Mode { get; init; } = "smart";


	public string Phase { get; init; } = "disabled";


	public string? LastScanAt { get; init; }

	public int AffectedCount { get; init; }

	public int RestoredCount { get; init; }

	public int SkippedCount { get; init; }

	public int ProtectedCount { get; init; }

	public bool ActionsEnabled { get; init; }

	public bool SessionSuspended { get; init; }

	public bool CpuPriorityEnabled { get; init; } = true;


	public bool EcoQosEnabled { get; init; } = true;


	public bool TimerSuppressionEnabled { get; init; } = true;


	public bool IoPriorityEnabled { get; init; } = true;


	public bool MemoryPriorityEnabled { get; init; } = true;


	public int GameFamilyProtectedCount { get; init; }

	public IReadOnlyList<string> Whitelist { get; init; } = Array.Empty<string>();


	public IReadOnlyList<GovernanceLogEntryView> Log { get; init; } = Array.Empty<GovernanceLogEntryView>();

}
