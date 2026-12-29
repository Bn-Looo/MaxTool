namespace MaxTool.App.Services;

public sealed class GovernanceBlacklistResult
{
	public bool Ok { get; init; } = true;


	public string Pattern { get; init; } = "";


	public bool Added { get; init; }

	public bool Skipped { get; init; }

	public string? Reason { get; init; }
}
