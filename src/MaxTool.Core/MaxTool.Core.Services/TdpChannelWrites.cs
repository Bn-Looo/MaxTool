namespace MaxTool.Core.Services;

public sealed record TdpChannelWrites(bool? Sustained, bool? Slow, bool? Fast)
{
	public bool AllAccepted
	{
		get
		{
			if (Sustained.GetValueOrDefault() && Slow.GetValueOrDefault())
			{
				return Fast.GetValueOrDefault();
			}
			return false;
		}
	}

	public TdpChannelWrites WithSustainedFallback(bool accepted)
	{
		return this with
		{
			Sustained = (Sustained.GetValueOrDefault() || accepted)
		};
	}
}
