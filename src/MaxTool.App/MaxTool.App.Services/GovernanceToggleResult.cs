namespace MaxTool.App.Services;

public sealed class GovernanceToggleResult
{
	public bool Ok { get; init; }

	public bool Enabled { get; init; }

	public string Level { get; init; } = "narrow";


	public int AffectedCount { get; init; }

	public string? Message { get; init; }
}
