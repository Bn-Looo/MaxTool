using System;
using System.Collections.Generic;

namespace MaxTool.Core.Components;

public static class GitHubMirrorHelper
{
	public static string NormalizeMirrorPrefix(string? rawOrPreset)
	{
		string text = (rawOrPreset ?? string.Empty).Trim();
		if (string.IsNullOrEmpty(text) || string.Equals(text, "direct", StringComparison.OrdinalIgnoreCase))
		{
			return string.Empty;
		}
		if (string.Equals(text, "ghproxy", StringComparison.OrdinalIgnoreCase))
		{
			return "https://gh-proxy.com/";
		}
		if (string.Equals(text, "ghfast", StringComparison.OrdinalIgnoreCase))
		{
			return "https://ghfast.top/";
		}
		if (!IsAllowedHttpsUrl(text))
		{
			throw new ArgumentException("下载加速镜像前缀必须留空或为合法的 https:// 地址");
		}
		if (!text.EndsWith('/'))
		{
			return text + "/";
		}
		return text;
	}

	public static IReadOnlyList<string> BuildDownloadCandidateUrls(string targetUrl, string? mirrorPrefix)
	{
		List<string> list = new List<string>(2);
		string text = (mirrorPrefix ?? string.Empty).Trim();
		if (!string.IsNullOrWhiteSpace(text) && IsAllowedHttpsUrl(text) && targetUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
		{
			string text2 = (text.EndsWith('/') ? text : (text + "/")) + targetUrl;
			if (IsAllowedHttpsUrl(text2))
			{
				list.Add(text2);
			}
		}
		list.Add(targetUrl);
		return list;
	}

	public static bool IsAllowedHttpsUrl(string url)
	{
		if (Uri.TryCreate(url, UriKind.Absolute, out Uri? result) && string.Equals(result.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
		{
			return !string.IsNullOrWhiteSpace(result.Host);
		}
		return false;
	}
}
