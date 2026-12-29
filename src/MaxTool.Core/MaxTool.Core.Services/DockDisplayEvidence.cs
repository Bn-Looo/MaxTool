namespace MaxTool.Core.Services;

public sealed record DockDisplayEvidence(string[]? WindowsDisplayPaths)
{
	public string WindowsState
	{
		get
		{
			string[]? windowsDisplayPaths = WindowsDisplayPaths;
			if (windowsDisplayPaths == null || windowsDisplayPaths.Length == 0)
			{
				return "unknown";
			}
			return "active-paths-observed";
		}
	}

	public string PhysicalTvSignal => "not-observed";
}
