namespace MaxTool.App.Services;

public sealed class GovernanceLogEntryView
{
	public int Pid { get; init; }

	public string Name { get; init; } = "";


	public string Action { get; init; } = "";


	public string At { get; init; } = "";


	public string Reason { get; init; } = "";

}
