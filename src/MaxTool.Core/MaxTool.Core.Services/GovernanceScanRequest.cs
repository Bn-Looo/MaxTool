using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class GovernanceScanRequest
{
	public int ForegroundPid { get; init; }

	public string? ForegroundProcessName { get; init; }

	public bool IsForegroundFullscreenGame { get; init; }

	public int ActiveGamePid { get; init; }

	public string? ActiveGameTitle { get; init; }

	public DateTime? ActiveGameStartTimeUtc { get; init; }

	public IReadOnlyList<string> ActiveGameDirectories { get; init; } = Array.Empty<string>();


	public IReadOnlyCollection<int>? WindowedProcessIds { get; init; }
}
