namespace MaxTool.App.Native;

internal sealed record FrameCaptureTarget(string GameId, long Generation, int Pid, long Birth, nint Window)
{
	public string Title { get; init; } = "";


	public bool SameWindow(FrameCaptureTarget? other)
	{
		if (other != null && Pid == other.Pid && Window == other.Window && Birth == other.Birth)
		{
			return Generation == other.Generation;
		}
		return false;
	}
}
