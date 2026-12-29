using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Components;

namespace MaxTool.Core.Config;

public sealed class OptiCommunityCompatCache
{
	private sealed class CompatMeta
	{
		public DateTimeOffset SyncedAtUtc { get; set; }

		public int Count { get; set; }
	}

	public const string SourceUrl = "https://raw.githubusercontent.com/wiki/optiscaler/OptiScaler/Compatibility-List.md";

	public const string WikiPageUrl = "https://github.com/optiscaler/OptiScaler/wiki/Compatibility-List";

	private static readonly TimeSpan StaleThreshold = TimeSpan.FromDays(7.0);

	private static readonly TimeSpan PerAttemptTimeout = TimeSpan.FromSeconds(12.0);

	private static readonly string[] DefaultMirrors = new string[4]
	{
		"https://gh-proxy.com/",
		"https://ghproxy.net/",
		"https://ghfast.top/",
		string.Empty
	};

	private static readonly Regex MarkdownLinkRegex = new Regex("^\\[([^\\]]+)\\]\\(([^)]+)\\)$", RegexOptions.Compiled);

	private static readonly Regex DxgiFalseRegex = new Regex("\\bdxgi\\s*=\\s*false\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex DxgiTrueRegex = new Regex("\\bdxgi\\s*=\\s*true\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex ProxyDllRegex = new Regex("(?:\\bas|\\buse)\\s+`?(winmm|d3d12|version|dxgi|dbghelp|wininet|winhttp)\\.dll`?", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex HudFixTrueRegex = new Regex("\\bhudfix\\s*=\\s*true\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex AllFgBrokenRegex = new Regex("\\bfg\\s+(?:doesn['’]t|does\\s+not)\\s+work\\b|\\bframe\\s*gen(?:eration)?\\b[^.]{0,40}\\b(?:doesn['’]t|does\\s+not)\\s+work\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex FsrFgCrashRegex = new Regex("\\bfsr\\s+fg\\b[^.]{0,50}\\bcrash", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex XboxOnlyRegex = new Regex("\\b(?:xbox|game\\s*pass|gamepass|ms\\s*store|microsoft\\s*store)\\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private readonly string _cacheDir;

	private readonly string _markdownPath;

	private readonly string _metaPath;

	private readonly object _gate = new object();

	private readonly SemaphoreSlim _syncLock = new SemaphoreSlim(1, 1);

	private Dictionary<string, OptiCommunityCompatEntry> _entries = new Dictionary<string, OptiCommunityCompatEntry>(StringComparer.Ordinal);

	private DateTimeOffset? _syncedAtUtc;

	public OptiCommunityCompatCache(string cacheDir)
	{
		_cacheDir = cacheDir;
		_markdownPath = Path.Combine(cacheDir, "op-compat-wiki.md");
		_metaPath = Path.Combine(cacheDir, "op-compat-meta.json");
	}

	public void LoadFromDisk()
	{
		try
		{
			if (!File.Exists(_markdownPath))
			{
				return;
			}
			Dictionary<string, OptiCommunityCompatEntry> dictionary = ParseMarkdown(File.ReadAllText(_markdownPath, Encoding.UTF8));
			if (dictionary.Count == 0)
			{
				return;
			}
			DateTimeOffset? syncedAtUtc = null;
			if (File.Exists(_metaPath))
			{
				try
				{
					CompatMeta? compatMeta = JsonSerializer.Deserialize<CompatMeta>(File.ReadAllText(_metaPath, Encoding.UTF8));
					if (compatMeta != null && compatMeta.SyncedAtUtc > DateTimeOffset.MinValue)
					{
						syncedAtUtc = compatMeta.SyncedAtUtc;
					}
				}
				catch
				{
				}
			}
			DateTimeOffset valueOrDefault = syncedAtUtc.GetValueOrDefault();
			if (!syncedAtUtc.HasValue)
			{
				valueOrDefault = new DateTimeOffset(File.GetLastWriteTimeUtc(_markdownPath), TimeSpan.Zero);
				syncedAtUtc = valueOrDefault;
			}
			lock (_gate)
			{
				_entries = dictionary;
				_syncedAtUtc = syncedAtUtc;
			}
		}
		catch
		{
		}
	}

	public OptiCommunityCompatEntry? Lookup(string? gameTitle)
	{
		string text = NormalizeTitle(gameTitle);
		if (text.Length == 0)
		{
			return null;
		}
		lock (_gate)
		{
			OptiCommunityCompatEntry? value;
			return _entries.TryGetValue(text, out value) ? value : null;
		}
	}

	public OptiCommunityCompatStatus GetStatus()
	{
		lock (_gate)
		{
			int count = _entries.Count;
			bool flag = count > 0;
			int num;
			DateTimeOffset? syncedAtUtc;
			if (flag)
			{
				syncedAtUtc = _syncedAtUtc;
				if (syncedAtUtc.HasValue)
				{
					num = ((DateTimeOffset.UtcNow - syncedAtUtc.Value > StaleThreshold) ? 1 : 0);
					goto IL_005f;
				}
			}
			num = 1;
			goto IL_005f;
			IL_005f:
			bool isStale = (byte)num != 0;
			syncedAtUtc = _syncedAtUtc;
			string syncedAtDisplay = ((!syncedAtUtc.HasValue) ? string.Empty : syncedAtUtc.GetValueOrDefault().ToLocalTime().ToString("MM-dd HH:mm"));
			return new OptiCommunityCompatStatus
			{
				Available = flag,
				Count = count,
				SyncedAtUtc = _syncedAtUtc,
				SyncedAtDisplay = syncedAtDisplay,
				IsStale = isStale
			};
		}
	}

	public async Task<(bool Ok, OptiCommunityCompatStatus Status, string Message)> SyncAsync(string? userMirrorPrefix, bool force, CancellationToken cancellationToken = default(CancellationToken))
	{
		OptiCommunityCompatStatus status = GetStatus();
		if (!force && !status.IsStale)
		{
			return (Ok: true, Status: status, Message: $"兼容表缓存仍有效（{status.Count} 款）");
		}
		if (!(await _syncLock.WaitAsync(0, cancellationToken).ConfigureAwait(continueOnCapturedContext: false)))
		{
			return (Ok: false, Status: GetStatus(), Message: "兼容表正在同步中，请稍候");
		}
		try
		{
			List<string> list = BuildMirrorCandidates(userMirrorPrefix);
			using HttpClient http = new HttpClient
			{
				Timeout = PerAttemptTimeout
			};
			http.DefaultRequestHeaders.UserAgent.ParseAdd("MaxTool-CompatSync/1.0");
			string? text = null;
			foreach (string item in list)
			{
				cancellationToken.ThrowIfCancellationRequested();
				string requestUri = (string.IsNullOrEmpty(item) ? "https://raw.githubusercontent.com/wiki/optiscaler/OptiScaler/Compatibility-List.md" : (item + "https://raw.githubusercontent.com/wiki/optiscaler/OptiScaler/Compatibility-List.md"));
				try
				{
					using HttpResponseMessage resp = await http.GetAsync(requestUri, cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
					if (!resp.IsSuccessStatusCode)
					{
						text = $"HTTP {resp.StatusCode}";
						continue;
					}
					string text2 = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(continueOnCapturedContext: false);
					if (!text2.Contains("| Game |", StringComparison.OrdinalIgnoreCase))
					{
						text = "内容缺少兼容表表头";
						continue;
					}
					Dictionary<string, OptiCommunityCompatEntry> dictionary = ParseMarkdown(text2);
					if (dictionary.Count < 50)
					{
						text = $"有效条目过少（{dictionary.Count}）";
						continue;
					}
					DateTimeOffset utcNow = DateTimeOffset.UtcNow;
					Directory.CreateDirectory(_cacheDir);
					WriteFileAtomic(_markdownPath, text2);
					WriteFileAtomic(_metaPath, JsonSerializer.Serialize(new CompatMeta
					{
						SyncedAtUtc = utcNow,
						Count = dictionary.Count
					}));
					lock (_gate)
					{
						_entries = dictionary;
						_syncedAtUtc = utcNow;
					}
					OptiCommunityCompatStatus status2 = GetStatus();
					return (Ok: true, Status: status2, Message: $"已同步 OP 社区兼容表（{status2.Count} 款）");
				}
				catch (Exception ex) when (((ex is HttpRequestException || ex is TaskCanceledException) ? 1 : 0) != 0)
				{
					text = ex.Message;
				}
			}
			return (Ok: false, Status: GetStatus(), Message: "兼容表同步失败：" + (text ?? "全部线路不可达"));
		}
		finally
		{
			_syncLock.Release();
		}
	}

	public static Dictionary<string, OptiCommunityCompatEntry> ParseMarkdown(string markdown)
	{
		Dictionary<string, OptiCommunityCompatEntry> dictionary = new Dictionary<string, OptiCommunityCompatEntry>(StringComparer.Ordinal);
		if (string.IsNullOrWhiteSpace(markdown))
		{
			return dictionary;
		}
		string[] array = markdown.Split('\n');
		for (int i = 0; i < array.Length; i++)
		{
			string text = array[i].Trim();
			if (!text.StartsWith('|') || text.Length < 10)
			{
				continue;
			}
			string[] array2 = text.Trim('|').Split('|');
			if (array2.Length < 5)
			{
				continue;
			}
			string text2 = array2[0].Trim();
			if (string.IsNullOrEmpty(text2) || text2.Equals("Game", StringComparison.OrdinalIgnoreCase) || text2.All((char c) => (c == ' ' || c == '-' || c == ':') ? true : false))
			{
				continue;
			}
			string text3 = array2[1].Trim();
			string inputsText = array2[2].Trim();
			string text4 = array2[3].Trim();
			string text5 = array2[4].Trim();
			string text6 = text2;
			string wikiSlug = string.Empty;
			Match match = MarkdownLinkRegex.Match(text2);
			if (match.Success)
			{
				text6 = match.Groups[1].Value.Trim();
				wikiSlug = match.Groups[2].Value.Trim();
			}
			string text7 = NormalizeTitle(text6);
			if (text7.Length != 0)
			{
				bool isWorking = text3.Contains('✅');
				bool isNotWorking = text3.Contains('❌');
				bool supportsOptiPatcher = text4.Contains('✨');
				bool num = DxgiFalseRegex.IsMatch(text5);
				bool flag = DxgiTrueRegex.IsMatch(text5);
				bool? forceDxgiSpoof = (num ? new bool?(false) : (flag ? new bool?(true) : null));
				string? preferredProxyDll = null;
				bool proxyOnlyForXbox = false;
				Match match2 = ProxyDllRegex.Match(text5);
				if (match2.Success)
				{
					preferredProxyDll = match2.Groups[1].Value.ToLowerInvariant() + ".dll";
					proxyOnlyForXbox = XboxOnlyRegex.IsMatch(text5);
				}
				bool forceHudFixTrue = HudFixTrueRegex.IsMatch(text5);
				bool allFgBroken = AllFgBrokenRegex.IsMatch(text5);
				bool fsrFgCrash = FsrFgCrashRegex.IsMatch(text5);
				dictionary[text7] = new OptiCommunityCompatEntry
				{
					RawTitle = text6,
					NormalizedTitle = text7,
					WikiSlug = wikiSlug,
					IsWorking = isWorking,
					IsNotWorking = isNotWorking,
					SupportsOptiPatcher = supportsOptiPatcher,
					InputsText = inputsText,
					ForceDxgiSpoof = forceDxgiSpoof,
					PreferredProxyDll = preferredProxyDll,
					ProxyOnlyForXbox = proxyOnlyForXbox,
					ForceHudFixTrue = forceHudFixTrue,
					AllFgBroken = allFgBroken,
					FsrFgCrash = fsrFgCrash,
					RawNotes = text5
				};
			}
		}
		return dictionary;
	}

	public static string NormalizeTitle(string? title)
	{
		if (string.IsNullOrWhiteSpace(title))
		{
			return string.Empty;
		}
		StringBuilder stringBuilder = new StringBuilder(title.Length);
		string text = title.Trim();
		foreach (char c in text)
		{
			if (c != '©' && c != '®' && c != '™' && 0 == 0 && char.IsLetterOrDigit(c))
			{
				stringBuilder.Append(char.ToLowerInvariant(c));
			}
		}
		return stringBuilder.ToString();
	}

	private static List<string> BuildMirrorCandidates(string? userMirrorPrefix)
	{
		List<string> list = new List<string>();
		string empty = string.Empty;
		try
		{
			empty = GitHubMirrorHelper.NormalizeMirrorPrefix(userMirrorPrefix);
		}
		catch
		{
			empty = string.Empty;
		}
		if (!string.IsNullOrEmpty(empty))
		{
			list.Add(empty);
		}
		string[] defaultMirrors = DefaultMirrors;
		foreach (string text in defaultMirrors)
		{
			if (!list.Contains<string>(text, StringComparer.OrdinalIgnoreCase))
			{
				list.Add(text);
			}
		}
		return list;
	}

	private static void WriteFileAtomic(string path, string content)
	{
		string text = path + ".tmp";
		File.WriteAllText(text, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		File.Move(text, path, overwrite: true);
	}
}
