using System;

namespace MaxTool.Core.Saves;

public sealed class AutoBackupEvent
{
	public DateTimeOffset At { get; set; }

	public string GameId { get; set; } = string.Empty;


	public string Kind { get; set; } = string.Empty;


	public bool Ok { get; set; }

	public string Message { get; set; } = string.Empty;

}
