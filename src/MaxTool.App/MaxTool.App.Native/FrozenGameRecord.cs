using System;

namespace MaxTool.App.Native;

public sealed class FrozenGameRecord
{
	public int Pid { get; set; }

	public string GameName { get; set; } = string.Empty;


	public string ProcessName { get; set; } = string.Empty;


	public DateTime FrozenAtUtc { get; set; }

	public long ProcessStartTicksUtc { get; set; }
}
