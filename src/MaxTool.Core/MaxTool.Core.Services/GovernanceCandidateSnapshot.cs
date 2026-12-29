using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MaxTool.Core.Services;

public sealed class GovernanceCandidateSnapshot
{
	[JsonPropertyName("ok")]
	public bool Ok { get; init; } = true;


	[JsonPropertyName("phase")]
	public string Phase { get; init; } = "P0-readonly";


	[JsonPropertyName("readOnly")]
	public bool ReadOnly { get; init; } = true;


	[JsonPropertyName("actionsEnabled")]
	public bool ActionsEnabled { get; init; }

	[JsonPropertyName("plannedActions")]
	public IReadOnlyList<string> PlannedActions { get; init; } = Array.Empty<string>();


	[JsonPropertyName("scannedAt")]
	public DateTimeOffset ScannedAt { get; init; }

	[JsonPropertyName("scanDurationMs")]
	public int ScanDurationMs { get; init; }

	[JsonPropertyName("cpuSampleWindowMs")]
	public int CpuSampleWindowMs { get; init; }

	[JsonPropertyName("cpuCount")]
	public int CpuCount { get; init; }

	[JsonPropertyName("totalProcessCount")]
	public int TotalProcessCount { get; init; }

	[JsonPropertyName("candidateCount")]
	public int CandidateCount { get; init; }

	[JsonPropertyName("protectedCount")]
	public int ProtectedCount { get; init; }

	[JsonPropertyName("excludedCount")]
	public int ExcludedCount { get; init; }

	[JsonPropertyName("candidateMemoryBytes")]
	public long CandidateMemoryBytes { get; init; }

	[JsonPropertyName("foregroundPid")]
	public int ForegroundPid { get; init; }

	[JsonPropertyName("foregroundName")]
	public string? ForegroundName { get; init; }

	[JsonPropertyName("isForegroundFullscreenGame")]
	public bool IsForegroundFullscreenGame { get; init; }

	[JsonPropertyName("activeGamePid")]
	public int ActiveGamePid { get; init; }

	[JsonPropertyName("activeGameTitle")]
	public string? ActiveGameTitle { get; init; }

	[JsonPropertyName("activeGameStartTimeUtc")]
	public DateTime? ActiveGameStartTimeUtc { get; init; }

	[JsonPropertyName("gameFamilyProtectedCount")]
	public int GameFamilyProtectedCount { get; init; }

	[JsonPropertyName("candidates")]
	public IReadOnlyList<GovernanceProcessEntry> Candidates { get; init; } = Array.Empty<GovernanceProcessEntry>();


	[JsonPropertyName("protected")]
	public IReadOnlyList<GovernanceProcessEntry> ProtectedEntries { get; init; } = Array.Empty<GovernanceProcessEntry>();


	[JsonPropertyName("excluded")]
	public IReadOnlyList<GovernanceProcessEntry> Excluded { get; init; } = Array.Empty<GovernanceProcessEntry>();

}
