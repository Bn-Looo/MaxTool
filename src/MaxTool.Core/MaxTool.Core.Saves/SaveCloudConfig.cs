using System;
using System.Text.Json.Serialization;

namespace MaxTool.Core.Saves;

public sealed class SaveCloudConfig
{
	public string Endpoint { get; set; } = "https://dav.jianguoyun.com/dav/";


	public string User { get; set; } = string.Empty;


	public string Password { get; set; } = string.Empty;


	public string RemoteDir { get; set; } = "MaxTool存档";


	public DateTimeOffset? LastSyncAt { get; set; }

	[JsonIgnore]
	public bool SecretDecryptFailed { get; set; }

	[JsonIgnore]
	public bool IsConfigured
	{
		get
		{
			if (!string.IsNullOrWhiteSpace(User))
			{
				return !string.IsNullOrWhiteSpace(Password);
			}
			return false;
		}
	}
}
