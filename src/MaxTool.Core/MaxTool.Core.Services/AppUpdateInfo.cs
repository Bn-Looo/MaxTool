using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class AppUpdateChangeItem
{
	public string Num { get; set; } = string.Empty;


	public string Title { get; set; } = string.Empty;


	public string Detail { get; set; } = string.Empty;

}

public sealed class AppUpdateInfo
{
	public string CurrentVersion { get; set; } = string.Empty;


	public string LatestVersion { get; set; } = string.Empty;


	public string TagName { get; set; } = string.Empty;


	public string Title { get; set; } = string.Empty;


	public string ReleaseNotes { get; set; } = string.Empty;


	public string Summary { get; set; } = string.Empty;


	public List<AppUpdateChangeItem> Changes { get; set; } = new List<AppUpdateChangeItem>();


	public string HtmlUrl { get; set; } = string.Empty;


	public string DownloadUrl { get; set; } = string.Empty;


	public string Sha256Url { get; set; } = string.Empty;


	public string ExpectedSha256 { get; set; } = string.Empty;


	public long AssetSizeBytes { get; set; }

	public bool ExactSizeKnown { get; set; }

	public long CachedPartialBytes { get; set; }

	public bool IsPrerelease { get; set; }

	public bool HasUpdate { get; set; }

	public string PublishedAt { get; set; } = string.Empty;


	public DateTimeOffset CheckedAtUtc { get; set; } = DateTimeOffset.UtcNow;

}
