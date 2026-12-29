using System;
using System.Text.Json.Serialization;

namespace MaxTool.Core.Services;

public sealed class GovernanceProcessEntry
{
	[JsonPropertyName("pid")]
	public int Pid { get; init; }

	[JsonPropertyName("name")]
	public string Name { get; init; } = "";


	[JsonPropertyName("exePath")]
	public string? ExePath { get; init; }

	[JsonPropertyName("sessionId")]
	public int SessionId { get; init; }

	[JsonPropertyName("workingSetBytes")]
	public long WorkingSetBytes { get; init; }

	[JsonPropertyName("privateBytes")]
	public long PrivateBytes { get; init; }

	[JsonPropertyName("cpuPercent")]
	public double? CpuPercent { get; init; }

	[JsonPropertyName("startTimeUtc")]
	public DateTimeOffset? StartTimeUtc { get; init; }

	[JsonPropertyName("isForeground")]
	public bool IsForeground { get; init; }

	[JsonPropertyName("isGame")]
	public bool IsGame { get; init; }

	[JsonPropertyName("isProtected")]
	public bool IsProtected { get; init; }

	[JsonPropertyName("isSelf")]
	public bool IsSelf { get; init; }

	[JsonPropertyName("isAntiCheat")]
	public bool IsAntiCheat { get; init; }

	[JsonPropertyName("hasVisibleWindow")]
	public bool HasVisibleWindow { get; init; }

	[JsonPropertyName("protectedKind")]
	public string? ProtectedKind { get; init; }

	[JsonPropertyName("protectedReason")]
	public string? ProtectedReason { get; init; }

	[JsonPropertyName("skipReason")]
	public string? SkipReason { get; init; }

	[JsonPropertyName("source")]
	public string? Source { get; init; }

	[JsonPropertyName("candidateEligible")]
	public bool CandidateEligible { get; init; }
}
