using System;
using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveCloudIndex
{
	public int Version { get; set; } = 1;


	public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;


	public List<SaveCloudEntry> Backups { get; set; } = new List<SaveCloudEntry>();

}
