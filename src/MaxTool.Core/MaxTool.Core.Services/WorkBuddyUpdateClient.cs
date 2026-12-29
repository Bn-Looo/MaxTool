using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Config;

namespace MaxTool.Core.Services;

public static class WorkBuddyUpdateClient
{
	public const string DefaultUpdatePageUrl = "https://maxtool-download.app.workbuddy.host/?sharecode=57U63TDSH7";

	private const long MinValidInstallerBytes = 5L * 1024L * 1024L;

	private static readonly HttpClient SharedClient = CreateHttpClient();

	private static HttpClient CreateHttpClient()
	{
		HttpClientHandler handler = new HttpClientHandler
		{
			AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
			AllowAutoRedirect = true
		};
		HttpClient client = new HttpClient(handler)
		{
			Timeout = Timeout.InfiniteTimeSpan
		};
		client.DefaultRequestHeaders.UserAgent.ParseAdd("MaxTool-Updater/0.72");
		return client;
	}

	public static int NormalizeMaxToolVersionValue(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return 0;
		}
		string s = raw.Trim();
		if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
		{
			s = s.Substring(1);
		}
		int metaIdx = s.IndexOfAny(new[] { '+', '-' });
		if (metaIdx > 0)
		{
			s = s.Substring(0, metaIdx);
		}
		string[] parts = s.Split('.', StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length == 0)
		{
			return 0;
		}
		if (!int.TryParse(parts[0], out int major))
		{
			return 0;
		}
		if (parts.Length == 1)
		{
			return major * 10000;
		}
		if (!int.TryParse(parts[1], out int minor))
		{
			return major * 10000;
		}
		if (parts.Length >= 3 && int.TryParse(parts[2], out int patch) && major == 0 && minor < 10 && patch < 10)
		{
			// 0.6.4 == 0.64
			return minor * 1000 + patch * 100;
		}
		if (major == 0 && minor >= 10)
		{
			// 0.63 -> 6300, 0.64 -> 6400
			return minor * 100;
		}
		int patchVal = 0;
		if (parts.Length >= 3)
		{
			int.TryParse(parts[2], out patchVal);
		}
		return major * 10000 + minor * 100 + Math.Clamp(patchVal, 0, 99);
	}

	public static int CompareMaxToolVersions(string? a, string? b)
	{
		return NormalizeMaxToolVersionValue(a).CompareTo(NormalizeMaxToolVersionValue(b));
	}

	public static int CompareBuildStamps(string? remoteStamp, string? localStamp)
	{
		string r = (remoteStamp ?? string.Empty).Trim();
		string l = (localStamp ?? string.Empty).Trim();
		if (string.IsNullOrEmpty(r) || string.IsNullOrEmpty(l))
		{
			return 0;
		}
		if (string.Equals(r, l, StringComparison.Ordinal))
		{
			return 0;
		}
		// MMdd-HHmm 跨年处理：例如 0102-0900 应视作新于 1230-2300（月份差 > 6 视为跨年）
		if (r.Length == 9 && l.Length == 9 && r[4] == '-' && l[4] == '-'
			&& int.TryParse(r.Substring(0, 2), out int rm) && int.TryParse(l.Substring(0, 2), out int lm)
			&& rm >= 1 && rm <= 12 && lm >= 1 && lm <= 12)
		{
			int monthDiff = rm - lm;
			if (monthDiff <= -6) return 1;
			if (monthDiff >= 6) return -1;
		}
		return string.CompareOrdinal(r, l);
	}

	public static string ResolveAssetUrlWithSharecode(string pageUrl, string href)
	{
		Uri baseUri = new Uri(pageUrl);
		Uri resolved = new Uri(baseUri, href.Trim());
		string baseQuery = baseUri.Query;
		if (string.IsNullOrEmpty(baseQuery))
		{
			return resolved.AbsoluteUri;
		}
		string shareToken = ExtractQueryParam(baseQuery, "sharecode");
		if (string.IsNullOrEmpty(shareToken))
		{
			return resolved.AbsoluteUri;
		}
		if (!string.IsNullOrEmpty(ExtractQueryParam(resolved.Query, "sharecode")))
		{
			return resolved.AbsoluteUri;
		}
		UriBuilder builder = new UriBuilder(resolved);
		string existing = builder.Query.TrimStart('?');
		string appended = "sharecode=" + Uri.EscapeDataString(shareToken);
		builder.Query = string.IsNullOrEmpty(existing) ? appended : (existing + "&" + appended);
		return builder.Uri.AbsoluteUri;
	}

	private static string ExtractQueryParam(string query, string key)
	{
		string trimmed = query.TrimStart('?');
		if (string.IsNullOrEmpty(trimmed))
		{
			return string.Empty;
		}
		foreach (string pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			int eq = pair.IndexOf('=');
			if (eq <= 0)
			{
				continue;
			}
			string k = Uri.UnescapeDataString(pair.Substring(0, eq));
			if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
			{
				return Uri.UnescapeDataString(pair.Substring(eq + 1));
			}
		}
		return string.Empty;
	}

	public static AppUpdateInfo ParseUpdatePage(string html, string pageUrl, string currentVersion, string? currentBuildStamp = null)
	{
		AppUpdateInfo info = new AppUpdateInfo
		{
			CurrentVersion = currentVersion ?? string.Empty,
			HtmlUrl = pageUrl,
			CheckedAtUtc = DateTimeOffset.UtcNow
		};
		if (string.IsNullOrWhiteSpace(html))
		{
			return info;
		}

		// Strip inert and hidden markup before extracting any release fields, including size and SHA.
		html = Regex.Replace(html, @"<!--[\s\S]*?-->|<(?<tag>template|script|style|noscript)\b[^>]*>[\s\S]*?</\k<tag>\s*>", "",
			RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
		html = Regex.Replace(html, @"<(?<htag>[a-z][a-z0-9]*)\b[^>]*(?:\bhidden(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+))?|\bstyle\s*=\s*(?:""[^""]*(?:display\s*:\s*none|visibility\s*:\s*hidden)[^""]*""|'[^']*(?:display\s*:\s*none|visibility\s*:\s*hidden)[^']*'))[^>]*>[\s\S]*?</\k<htag>\s*>", "",
			RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(500));
		string href = string.Empty;
		Match mExe = Regex.Match(html, @"href\s*=\s*[""']([^""']*MaxTool[^""']*\.exe[^""']*)[""']", RegexOptions.IgnoreCase);
		if (!mExe.Success)
		{
			mExe = Regex.Match(html, @"href\s*=\s*[""']([^""']*\.exe[^""']*)[""']", RegexOptions.IgnoreCase);
		}
		if (mExe.Success)
		{
			href = WebUtility.HtmlDecode(mExe.Groups[1].Value.Trim());
			info.DownloadUrl = ResolveAssetUrlWithSharecode(pageUrl, href);
		}

		string latestVer = string.Empty;
		string remoteStamp = string.Empty;
		Match mSetup = Regex.Match(href, @"MaxTool-(\d+\.\d+(?:\.\d+)?)-Setup(?:-(\d{4}-\d{4}))?\.exe", RegexOptions.IgnoreCase);
		if (mSetup.Success)
		{
			latestVer = mSetup.Groups[1].Value;
			if (mSetup.Groups.Count >= 3 && mSetup.Groups[2].Success)
			{
				remoteStamp = mSetup.Groups[2].Value;
			}
		}
		if (string.IsNullOrEmpty(latestVer))
		{
			Match mH1 = Regex.Match(html, @"<h1[^>]*>\s*MaxTool\s+v?(\d+\.\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
			if (mH1.Success)
			{
				latestVer = mH1.Groups[1].Value;
			}
		}
		if (string.IsNullOrEmpty(latestVer))
		{
			Match mMeta = Regex.Match(html, @"版本\s*<b>\s*v?(\d+\.\d+(?:\.\d+)?)\s*</b>", RegexOptions.IgnoreCase);
			if (mMeta.Success)
			{
				latestVer = mMeta.Groups[1].Value;
			}
		}

		info.LatestVersion = latestVer;
		info.TagName = string.IsNullOrEmpty(remoteStamp) ? latestVer : remoteStamp;
		info.Title = string.IsNullOrEmpty(remoteStamp) ? $"MaxTool v{latestVer}" : $"MaxTool v{latestVer} ({remoteStamp})";

		Match mSize = Regex.Match(html, @"(?:大小|体积)\s*<b>\s*([\d.]+)\s*(MB|GB|KB)\s*</b>", RegexOptions.IgnoreCase);
		if (mSize.Success && double.TryParse(mSize.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double sz))
		{
			string unit = mSize.Groups[2].Value.ToUpperInvariant();
			double mult = unit == "GB" ? (1024.0 * 1024.0 * 1024.0) : (unit == "MB" ? (1024.0 * 1024.0) : 1024.0);
			info.AssetSizeBytes = (long)Math.Round(sz * mult);
			// 网页上的 MB 为四舍五入展示值，绝不可用于严格字节相等校验
			info.ExactSizeKnown = false;
		}

		Match mSha = Regex.Match(html, @"<code[^>]*id\s*=\s*[""']sha[""'][^>]*>\s*([0-9a-f]{64})\s*</code>", RegexOptions.IgnoreCase);
		if (!mSha.Success)
		{
			mSha = Regex.Match(html, @"SHA-256[\s\S]{0,80}?([0-9a-f]{64})", RegexOptions.IgnoreCase);
		}
		if (mSha.Success)
		{
			info.ExpectedSha256 = mSha.Groups[1].Value.Trim().ToLowerInvariant();
		}

		// 自动抓取下载站 #release 区块的构建时间、版本简介与 01-N 条更新亮点
		Match mRelSection = Regex.Match(html, @"<section[^>]*id\s*=\s*[""']release[""'][^>]*>([\s\S]*?)</section>", RegexOptions.IgnoreCase);
		if (!mRelSection.Success)
		{
			mRelSection = Regex.Match(html, @"<div[^>]*class\s*=\s*[""'][^""']*\brelease\b[^""']*[""'][^>]*>([\s\S]*)", RegexOptions.IgnoreCase);
		}
		if (mRelSection.Success)
		{
			string relHtml = mRelSection.Groups[1].Value;
			Match mTag = Regex.Match(relHtml, @"<span[^>]*class\s*=\s*[""'][^""']*\brelease-tag\b[^""']*[""'][^>]*>(?:\s*<span[^>]*>\s*</span>)?([\s\S]*?)</span>", RegexOptions.IgnoreCase);
			if (mTag.Success)
			{
				info.PublishedAt = StripHtmlText(mTag.Groups[1].Value);
			}
			Match mSub = Regex.Match(relHtml, @"<p[^>]*class\s*=\s*[""'][^""']*\bsub\b[^""']*[""'][^>]*>([\s\S]*?)</p>", RegexOptions.IgnoreCase);
			if (mSub.Success)
			{
				info.Summary = StripHtmlText(mSub.Groups[1].Value);
			}
			MatchCollection changeMatches = Regex.Matches(
				relHtml,
				@"<div[^>]*class\s*=\s*[""'][^""']*\bchange\b[^""']*[""'][^>]*>[\s\S]*?(?:<span[^>]*class\s*=\s*[""'][^""']*\bnum\b[^""']*[""'][^>]*>([\s\S]*?)</span>)?[\s\S]*?<h3[^>]*>([\s\S]*?)</h3>[\s\S]*?<p[^>]*>([\s\S]*?)</p>",
				RegexOptions.IgnoreCase);
			int seq = 0;
			foreach (Match cm in changeMatches)
			{
				if (seq >= 12) break;
				seq++;
				string num = StripHtmlText(cm.Groups[1].Value);
				string title = StripHtmlText(cm.Groups[2].Value);
				string detail = StripHtmlText(cm.Groups[3].Value);
				if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(detail)) continue;
				info.Changes.Add(new AppUpdateChangeItem
				{
					Num = string.IsNullOrEmpty(num) ? seq.ToString("00") : num,
					Title = title,
					Detail = detail
				});
			}
			StringBuilder notesSb = new StringBuilder();
			if (!string.IsNullOrEmpty(info.Summary))
			{
				notesSb.AppendLine(info.Summary);
			}
			foreach (AppUpdateChangeItem item in info.Changes)
			{
				notesSb.Append(item.Num).Append(". ").Append(item.Title);
				if (!string.IsNullOrEmpty(item.Detail))
				{
					notesSb.Append("：").Append(item.Detail);
				}
				notesSb.AppendLine();
			}
			info.ReleaseNotes = notesSb.ToString().Trim();
		}

		if (!string.IsNullOrEmpty(latestVer) && !string.IsNullOrEmpty(info.DownloadUrl))
		{
			int cmp = CompareMaxToolVersions(latestVer, currentVersion);
			if (cmp > 0)
			{
				info.HasUpdate = true;
			}
			else if (cmp == 0 && !string.IsNullOrEmpty(remoteStamp) && !string.IsNullOrEmpty(currentBuildStamp))
			{
				if (CompareBuildStamps(remoteStamp, currentBuildStamp) > 0)
				{
					info.HasUpdate = true;
				}
			}
		}

		if (!string.IsNullOrEmpty(info.DownloadUrl))
		{
			string partPath = GetInstallerFilePath(info.DownloadUrl) + ".part";
			if (File.Exists(partPath))
			{
				try
				{
					info.CachedPartialBytes = new FileInfo(partPath).Length;
				}
				catch
				{
				}
			}
		}

		return info;
	}

	private static string StripHtmlText(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return string.Empty;
		}
		string noTags = Regex.Replace(raw, @"<[^>]+>", " ");
		string decoded = WebUtility.HtmlDecode(noTags);
		return Regex.Replace(decoded, @"\s+", " ").Trim();
	}

	public static string GetInstallerFilePath(string downloadUrl, string? cacheDir = null)
	{
		string dir = UpdateCachePaths.ResolveUpdateCacheDirectory(cacheDir);
		Uri uri = new Uri(downloadUrl);
		string name = Path.GetFileName(uri.LocalPath);
		if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			name = "MaxTool-Setup-Update.exe";
		}
		foreach (char c in Path.GetInvalidFileNameChars())
		{
			name = name.Replace(c, '_');
		}
		return Path.Combine(dir, name);
	}

	public static async Task<AppUpdateInfo> CheckForUpdateAsync(
		string currentVersion,
		string? currentBuildStamp = null,
		string? pageUrl = null,
		CancellationToken ct = default)
	{
		string url = string.IsNullOrWhiteSpace(pageUrl) ? DefaultUpdatePageUrl : pageUrl.Trim();
		using CancellationTokenSource pageCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		pageCts.CancelAfter(TimeSpan.FromSeconds(15));
		byte[] htmlBytes = await SharedClient.GetByteArrayAsync(url, pageCts.Token).ConfigureAwait(false);
		string html = Encoding.UTF8.GetString(htmlBytes);

		AppUpdateInfo info = ParseUpdatePage(html, url, currentVersion, currentBuildStamp);
		RequireRecognizedUpdatePage(info, currentBuildStamp);
		if (!string.IsNullOrEmpty(info.DownloadUrl))
		{
			try
			{
				using CancellationTokenSource headCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
				headCts.CancelAfter(TimeSpan.FromSeconds(8));
				using HttpRequestMessage headReq = new HttpRequestMessage(HttpMethod.Head, info.DownloadUrl);
				using HttpResponseMessage headResp = await SharedClient.SendAsync(headReq, HttpCompletionOption.ResponseHeadersRead, headCts.Token).ConfigureAwait(false);
				if (headResp.IsSuccessStatusCode && headResp.Content.Headers.ContentLength.HasValue && headResp.Content.Headers.ContentLength.Value > MinValidInstallerBytes)
				{
					info.AssetSizeBytes = headResp.Content.Headers.ContentLength.Value;
					info.ExactSizeKnown = true;
				}
			}
			catch
			{
			}
		}
		return info;
	}

	public static void RequireRecognizedUpdatePage(AppUpdateInfo info, string? currentBuildStamp)
	{
		if (NormalizeMaxToolVersionValue(info.LatestVersion) <= 0 ||
			(NormalizeMaxToolVersionValue(info.LatestVersion) > NormalizeMaxToolVersionValue(info.CurrentVersion)
				&& string.IsNullOrWhiteSpace(info.DownloadUrl)) ||
			(NormalizeMaxToolVersionValue(info.LatestVersion) == NormalizeMaxToolVersionValue(info.CurrentVersion)
				&& !string.IsNullOrWhiteSpace(currentBuildStamp)
				&& (string.IsNullOrWhiteSpace(info.TagName) || info.TagName == info.LatestVersion)))
			throw new InvalidDataException("本次下载页无法确认最新版本，请稍后重试或手动查看下载页。");
	}

	// 每次有数据进展就重新计时；慢网连续传输不因固定短总时限而被误杀。
	public static async Task<int> ReadWithStallTimeoutAsync(Stream stream, Memory<byte> buffer, TimeSpan stallTimeout, CancellationToken ct)
	{
		using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
		stall.CancelAfter(stallTimeout);
		try { return await stream.ReadAsync(buffer, stall.Token).ConfigureAwait(false); }
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			throw new TimeoutException("下载长时间没有新数据，可重新点击更新继续下载。");
		}
	}

	private static async Task<HttpResponseMessage> SendInstallerRequestAsync(HttpRequestMessage request, CancellationToken ct)
	{
		using var headers = CancellationTokenSource.CreateLinkedTokenSource(ct);
		headers.CancelAfter(TimeSpan.FromSeconds(30));
		try { return await SharedClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headers.Token).ConfigureAwait(false); }
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			throw new TimeoutException("安装包服务器长时间未响应，请稍后重试。");
		}
	}

	public static bool HasValidPeHeader(string filePath)
	{
		try
		{
			using FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			if (fs.Length < MinValidInstallerBytes)
			{
				return false;
			}
			int b0 = fs.ReadByte();
			int b1 = fs.ReadByte();
			return b0 == 0x4D && b1 == 0x5A; // MZ
		}
		catch
		{
			return false;
		}
	}

	public static string ComputeFileSha256(string filePath)
	{
		using FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
		using SHA256 sha = SHA256.Create();
		byte[] hash = sha.ComputeHash(fs);
		return Convert.ToHexString(hash).ToLowerInvariant();
	}

	public static bool IsValidSha256Hex(string? sha256)
	{
		if (string.IsNullOrWhiteSpace(sha256)) return false;
		string s = sha256.Trim();
		if (s.Length != 64) return false;
		for (int i = 0; i < s.Length; i++)
		{
			char c = s[i];
			bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
			if (!hex) return false;
		}
		return true;
	}

	public static bool IsFileCompleteAndValid(string filePath, long totalBytes, bool exactTotalKnown, string? expectedSha256, out string? error, bool requireSha256 = true)
	{
		error = null;
		if (requireSha256 && !IsValidSha256Hex(expectedSha256))
		{
			error = "更新元数据缺少可信 SHA-256 校验指纹，已阻止自动启动；请点击「打开下载页」手动核验安装";
			return false;
		}
		if (!HasValidPeHeader(filePath))
		{
			error = "下载文件校验未通过（非有效 Windows 安装程序）";
			return false;
		}
		long fileLen = new FileInfo(filePath).Length;
		if (exactTotalKnown && totalBytes > MinValidInstallerBytes && fileLen != totalBytes)
		{
			error = $"下载文件大小不匹配（实收 {fileLen} B，预期 {totalBytes} B）";
			return false;
		}
		if (!string.IsNullOrWhiteSpace(expectedSha256))
		{
			string actualSha = ComputeFileSha256(filePath);
			if (!string.Equals(actualSha, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
			{
				error = "下载文件校验未通过（SHA-256 不一致）";
				return false;
			}
		}
		return true;
	}

	public static async Task<string> DownloadInstallerAsync(
		AppUpdateInfo info,
		Action<int, long, long>? onProgress = null,
		CancellationToken ct = default,
		string? cacheDir = null)
	{
		if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
		{
			throw new InvalidOperationException("缺少有效下载地址");
		}
		// C2-14: 缺少可信 64 位 SHA-256 摘要时，禁止复用缓存或自动下载启动，引导用户手动核验
		if (!IsValidSha256Hex(info.ExpectedSha256))
		{
			throw new InvalidDataException("更新元数据缺少可信 SHA-256 校验指纹，已阻止自动更新；请点击「打开下载页」手动下载安装");
		}
		string finalPath = GetInstallerFilePath(info.DownloadUrl, cacheDir);
		string partPath = finalPath + ".part";
		long expectedBytes = info.AssetSizeBytes;
		bool exactExpected = info.ExactSizeKnown;
		string expectedSha = info.ExpectedSha256;

		if (File.Exists(finalPath) && IsFileCompleteAndValid(finalPath, expectedBytes, exactExpected, expectedSha, out _))
		{
			long existingLen = new FileInfo(finalPath).Length;
			onProgress?.Invoke(100, existingLen, existingLen);
			AppendUpdateLog($"reuse cached installer: {finalPath} ({existingLen} B)");
			return finalPath;
		}

		// 若历史 .part 其实已经完整且 SHA-256 精确一致，直接秒级转正安装，免重下
		if (File.Exists(partPath) && !string.IsNullOrWhiteSpace(expectedSha) && IsFileCompleteAndValid(partPath, expectedBytes, exactExpected, expectedSha, out _))
		{
			if (File.Exists(finalPath))
			{
				File.Delete(finalPath);
			}
			File.Move(partPath, finalPath);
			long finalLenFast = new FileInfo(finalPath).Length;
			onProgress?.Invoke(100, finalLenFast, finalLenFast);
			AppendUpdateLog($"promoted verified partial installer: {finalPath} ({finalLenFast} B)");
			return finalPath;
		}

		long existingPart = File.Exists(partPath) ? new FileInfo(partPath).Length : 0L;
		if ((exactExpected && expectedBytes > 0 && existingPart > expectedBytes) || existingPart > 512L * 1024L * 1024L)
		{
			File.Delete(partPath);
			existingPart = 0L;
		}

		using var transferDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		transferDeadline.CancelAfter(TimeSpan.FromMinutes(30));
		CancellationToken downloadToken = transferDeadline.Token;
		bool resumed = false;
		HttpResponseMessage? response = null;
		try
		{
			using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, info.DownloadUrl);
			if (existingPart > 0)
			{
				req.Headers.Range = new RangeHeaderValue(existingPart, null);
			}
			response = await SendInstallerRequestAsync(req, downloadToken).ConfigureAwait(false);
			if (existingPart > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
			{
				response.Dispose();
				response = null;
				if (File.Exists(partPath))
				{
					File.Delete(partPath);
				}
				existingPart = 0L;
				using HttpRequestMessage retryReq = new HttpRequestMessage(HttpMethod.Get, info.DownloadUrl);
				response = await SendInstallerRequestAsync(retryReq, downloadToken).ConfigureAwait(false);
			}
			response.EnsureSuccessStatusCode();

			resumed = existingPart > 0 && response.StatusCode == HttpStatusCode.PartialContent;
			long totalBytes = expectedBytes;
			bool exactTotalKnown = exactExpected;
			if (response.Content.Headers.ContentRange?.Length is long crLen && crLen > 0)
			{
				totalBytes = crLen;
				exactTotalKnown = true;
			}
			else if (response.Content.Headers.ContentLength is long cl && cl > 0)
			{
				totalBytes = resumed ? (existingPart + cl) : cl;
				exactTotalKnown = true;
			}

			long downloaded = resumed ? existingPart : 0L;
			long lastReportTick = 0L;
			using (Stream netStream = await response.Content.ReadAsStreamAsync(downloadToken).ConfigureAwait(false))
			using (FileStream fs = new FileStream(partPath, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
			{
				byte[] buffer = new byte[81920];
				int read;
				while ((read = await ReadWithStallTimeoutAsync(netStream, buffer.AsMemory(0, buffer.Length), TimeSpan.FromSeconds(30), downloadToken).ConfigureAwait(false)) > 0)
				{
					await fs.WriteAsync(buffer.AsMemory(0, read), downloadToken).ConfigureAwait(false);
					downloaded += read;
					long nowTick = Environment.TickCount64;
					if (nowTick - lastReportTick >= 200)
					{
						lastReportTick = nowTick;
						int pct = totalBytes > 0 ? (int)Math.Clamp(downloaded * 100L / totalBytes, 0L, 99L) : 0;
						onProgress?.Invoke(pct, downloaded, totalBytes);
					}
				}
			}

			if (!IsFileCompleteAndValid(partPath, totalBytes, exactTotalKnown, expectedSha, out string? verifyError))
			{
				try
				{
					if (File.Exists(partPath))
					{
						File.Delete(partPath);
					}
				}
				catch
				{
				}
				throw new InvalidDataException(verifyError ?? "下载文件校验未通过");
			}
			long finalLen = new FileInfo(partPath).Length;

			if (File.Exists(finalPath))
			{
				File.Delete(finalPath);
			}
			File.Move(partPath, finalPath);
			onProgress?.Invoke(100, finalLen, finalLen);
			AppendUpdateLog($"downloaded ok: v{info.LatestVersion} -> {finalPath} ({finalLen} B)");
			return finalPath;
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested && downloadToken.IsCancellationRequested)
		{
			throw new TimeoutException("安装包下载超过总时限，可重试续传。");
		}
		catch (Exception ex)
		{
			AppendUpdateLog($"download error: {ex.Message}");
			throw;
		}
		finally
		{
			response?.Dispose();
		}
	}

	public static int CleanupOldUpdateInstallers(string? cacheDir = null)
	{
		int removed = 0;
		try
		{
			string dir = UpdateCachePaths.ResolveUpdateCacheDirectory(cacheDir);
			if (!Directory.Exists(dir))
			{
				return 0;
			}
			DateTime expireUtc = DateTime.UtcNow.AddHours(-24);
			foreach (string file in Directory.GetFiles(dir))
			{
				string name = Path.GetFileName(file);
				bool isOldMaxToolExe = name.StartsWith("MaxTool-", StringComparison.OrdinalIgnoreCase)
					&& name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
					&& (name.Contains("-Setup", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "MaxTool-Setup-Update.exe", StringComparison.OrdinalIgnoreCase));
				bool isStalePart = name.StartsWith("MaxTool-", StringComparison.OrdinalIgnoreCase)
					&& name.EndsWith(".exe.part", StringComparison.OrdinalIgnoreCase)
					&& File.GetLastWriteTimeUtc(file) < expireUtc;
				if (!isOldMaxToolExe && !isStalePart)
				{
					continue;
				}
				try
				{
					File.Delete(file);
					removed++;
				}
				catch
				{
				}
			}
			if (removed > 0 && string.IsNullOrWhiteSpace(cacheDir))
			{
				AppendUpdateLog($"cleaned {removed} old update installer file(s)");
			}
		}
		catch
		{
		}
		return removed;
	}

	public static void AppendUpdateLog(string message)
	{
		try
		{
			string logPath = MaxToolPaths.ResolveUpdateLogPath();
			string? dir = Path.GetDirectoryName(logPath);
			if (!string.IsNullOrEmpty(dir))
			{
				Directory.CreateDirectory(dir);
			}
			File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
		}
		catch
		{
		}
	}
}
