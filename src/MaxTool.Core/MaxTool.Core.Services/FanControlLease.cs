using System;

namespace MaxTool.Core.Services;

public sealed class FanControlLease
{
	public string Current { get; private set; } = Guid.NewGuid().ToString("N");


	public bool TryAccept(bool release, bool heartbeat, string? expected)
	{
		if ((release || heartbeat) && !string.Equals(Current, expected, StringComparison.Ordinal))
		{
			return false;
		}
		if (!heartbeat || release)
		{
			Current = Guid.NewGuid().ToString("N");
		}
		return true;
	}
}
