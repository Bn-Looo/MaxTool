using System;

namespace MaxTool.Core.Config;

public sealed class OptiCommunityCompatStatus
{
	public bool Available { get; init; }

	public int Count { get; init; }

	public DateTimeOffset? SyncedAtUtc { get; init; }

	public string SyncedAtDisplay { get; init; } = string.Empty;


	public bool IsStale { get; init; }
}
