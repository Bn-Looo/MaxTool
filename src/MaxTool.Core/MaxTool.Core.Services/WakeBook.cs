using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed record WakeBook(int Version, List<WakeEntry> Active, List<WakeLog> History)
{
	public long Generation { get; set; }

	public static WakeBook Empty()
	{
		return new WakeBook(2, new List<WakeEntry>(), new List<WakeLog>());
	}
}
