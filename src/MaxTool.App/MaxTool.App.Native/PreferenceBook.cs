using System.Collections.Generic;

namespace MaxTool.App.Native;

internal sealed class PreferenceBook
{
	internal string Account { get; }

	internal Dictionary<string, PreferenceReceipt> Claims { get; }

	internal string? Digest { get; set; }

	public PreferenceBook(string account, Dictionary<string, PreferenceReceipt> claims, string? digest)
	{
		Account = account;
		Claims = claims;
		Digest = digest;
	}
}
