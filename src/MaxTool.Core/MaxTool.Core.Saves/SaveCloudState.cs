using System;
using System.Collections.Generic;

namespace MaxTool.Core.Saves;

public sealed class SaveCloudState
{
	public bool Ok { get; set; }

	public string Message { get; set; } = string.Empty;


	public bool Configured { get; set; }

	public string User { get; set; } = string.Empty;


	public string Endpoint { get; set; } = "https://dav.jianguoyun.com/dav/";


	public string RemoteDir { get; set; } = string.Empty;


	public DateTimeOffset? LastSyncAt { get; set; }

	public List<SaveCloudItem> Remote { get; set; } = new List<SaveCloudItem>();


	public List<SaveCloudItem> Pending { get; set; } = new List<SaveCloudItem>();

}
