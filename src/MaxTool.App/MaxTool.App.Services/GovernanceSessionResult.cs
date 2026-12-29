namespace MaxTool.App.Services;

public sealed class GovernanceSessionResult
{
	public bool Ok { get; init; }

	public int RestoredCount { get; init; }

	public string? Message { get; init; }
}
