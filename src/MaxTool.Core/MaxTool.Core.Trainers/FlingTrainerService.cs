using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Components;
using MaxTool.Core.Config;
using MaxTool.Core.Models;
using SharpCompress.Archives;

namespace MaxTool.Core.Trainers;

public sealed class FlingTrainerService
{
	private sealed class ProgressThrottle
	{
		private readonly IProgress<TrainerProgressInfo>? _sink;

		private readonly object _gate = new object();

		private double _lastPercent = -1.0;

		private long _lastMs;

		private string _lastPhase = string.Empty;

		public ProgressThrottle(IProgress<TrainerProgressInfo>? sink)
		{
			_sink = sink;
		}

		public void Report(string phase, double percent, string message, long received = 0L, long total = 0L)
		{
			if (_sink == null)
			{
				return;
			}
			bool flag2;
			lock (_gate)
			{
				long tickCount = Environment.TickCount64;
				bool num = !string.Equals(phase, _lastPhase, StringComparison.Ordinal);
				bool flag = percent <= 0.01 || percent >= 99.99;
				flag2 = num || flag || Math.Abs(percent - _lastPercent) >= 1.0 || tickCount - _lastMs >= 120;
				if (flag2)
				{
					_lastPhase = phase;
					_lastPercent = percent;
					_lastMs = tickCount;
				}
			}
			if (flag2)
			{
				_sink.Report(new TrainerProgressInfo(phase, Math.Clamp(percent, 0.0, 100.0), message, received, total));
			}
		}
	}

	private const string SiteRoot = "https://flingtrainer.com";

	private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		WriteIndented = true
	};

	private static readonly HttpClient Http = CreateClient(followRedirects: true);

	private static readonly HttpClient NoRedirectHttp = CreateClient(followRedirects: false);

	private static readonly Regex TableRowRegex = new Regex("<tr[\\s\\S]{0,6000}?</tr>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex TableCellRegex = new Regex("<td[^>]*>([\\s\\S]*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex DownloadHrefRegex = new Regex("href=\"(https://flingtrainer\\.com/downloads/[^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex TagStripRegex = new Regex("<[^>]+>", RegexOptions.Compiled);

	private static readonly Regex UnsafeNameRegex = new Regex("[^A-Za-z0-9._-]+", RegexOptions.Compiled);

	private readonly object _gate = new object();

	private readonly string _registryPath;

	public string RootDirectory { get; }

	public string RegistryPath => _registryPath;

	public FlingTrainerService(string? appDataRoot = null)
	{
		RootDirectory = Path.Combine(MaxToolPaths.ResolveAppDataRoot(appDataRoot), "Trainers");
		_registryPath = Path.Combine(RootDirectory, "installed.json");
		try
		{
			Directory.CreateDirectory(RootDirectory);
		}
		catch
		{
		}
	}

	public async Task<List<TrainerSearchHit>> SearchAsync(string query, int limit = 5, CancellationToken ct = default(CancellationToken))
	{
		string text = (query ?? string.Empty).Trim();
		if (text.Length == 0)
		{
			return new List<TrainerSearchHit>();
		}
		int value = Math.Clamp(limit, 1, 20);
		string requestUri = $"{"https://flingtrainer.com"}/wp-json/wp/v2/posts?search={Uri.EscapeDataString(text)}&per_page={value}&orderby=relevance&_fields=id,slug,title,link,modified";
		using HttpResponseMessage resp = await Http.GetAsync(requestUri, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(continueOnCapturedContext: false);
		resp.EnsureSuccessStatusCode();
		string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		List<TrainerSearchHit> list = new List<TrainerSearchHit>();
		using JsonDocument jsonDocument = JsonDocument.Parse(json);
		if (jsonDocument.RootElement.ValueKind != JsonValueKind.Array)
		{
			return list;
		}
		foreach (JsonElement item in jsonDocument.RootElement.EnumerateArray())
		{
			JsonElement value2;
			JsonElement value3;
			string title = ((item.TryGetProperty("title", out value2) && value2.TryGetProperty("rendered", out value3)) ? CleanText(value3.GetString()) : string.Empty);
			JsonElement value4;
			string text2 = (item.TryGetProperty("link", out value4) ? (value4.GetString() ?? string.Empty) : string.Empty);
			JsonElement value5;
			string slug = (item.TryGetProperty("slug", out value5) ? (value5.GetString() ?? string.Empty) : string.Empty);
			JsonElement value6;
			string updated = (item.TryGetProperty("modified", out value6) ? (value6.GetString() ?? string.Empty) : string.Empty);
			if (!string.IsNullOrWhiteSpace(text2))
			{
				list.Add(new TrainerSearchHit
				{
					Title = title,
					Link = text2,
					Slug = slug,
					Updated = updated
				});
			}
		}
		return list;
	}

	private static string ApprovedUri(string url)
    {
        if (!Uri.TryCreate(url,UriKind.Absolute,out var u) || u.Scheme!="https" || !u.IsDefaultPort ||
            u.UserInfo.Length!=0 || !u.IdnHost.Equals("flingtrainer.com",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("文件来源未核实，未下载");
        return u.AbsoluteUri;
    }

    private static string Digest(System.IO.Stream stream) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));

    public async Task<List<TrainerVersionInfo>> GetVersionsAsync(string pageUrl, CancellationToken ct = default(CancellationToken))
	{
		if (string.IsNullOrWhiteSpace(pageUrl))
		{
			throw new ArgumentException("缺少修改器页面地址", "pageUrl");
		}
		string input = await NoRedirectHttp.GetStringAsync(ApprovedUri(pageUrl), ct).ConfigureAwait(continueOnCapturedContext: false);
		List<TrainerVersionInfo> list = new List<TrainerVersionInfo>();
		foreach (Match item in TableRowRegex.Matches(input))
		{
			Match match2 = DownloadHrefRegex.Match(item.Value);
			if (!match2.Success)
			{
				continue;
			}
			MatchCollection matchCollection = TableCellRegex.Matches(item.Value);
			if (matchCollection.Count >= 3)
			{
				string text = CleanText(matchCollection[0].Groups[1].Value);
				if (text.Length != 0)
				{
					list.Add(new TrainerVersionInfo
					{
						FileName = text,
						DateAdded = CleanText(matchCollection[1].Groups[1].Value),
						SizeText = CleanText(matchCollection[2].Groups[1].Value),
						DownloadUrl = WebUtility.HtmlDecode(match2.Groups[1].Value),
						VersionLabel = DeriveVersionLabel(text)
					});
				}
			}
		}
		return list;
	}

	public async Task<string> ResolveZipUrlAsync(string tokenUrl, CancellationToken ct = default(CancellationToken))
	{
		if (string.IsNullOrWhiteSpace(tokenUrl))
		{
			throw new ArgumentException("缺少下载链接", "tokenUrl");
		}
		using HttpResponseMessage httpResponseMessage = await NoRedirectHttp.GetAsync(ApprovedUri(tokenUrl), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
		Uri? location = httpResponseMessage.Headers.Location;
		if ((object?)location == null)
		{
			if (httpResponseMessage.IsSuccessStatusCode && tokenUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
			{
				return tokenUrl;
			}
			throw new InvalidOperationException($"官网未返回跳转地址（HTTP {httpResponseMessage.StatusCode}）");
		}
		string? text = ExtractQueryValue(new Uri(location.IsAbsoluteUri ? location.ToString() : new Uri(new Uri("https://flingtrainer.com"), location).ToString()).Query, "path");
		if (string.IsNullOrWhiteSpace(text))
		{
			throw new InvalidOperationException("官网跳转里没有 path 参数，可能站点结构已变化");
		}
		text = Uri.UnescapeDataString(text);
		if (!text.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("跳转目标不是 zip 包: " + text);
		}
		return text.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? text : ("https://flingtrainer.com" + (text.StartsWith('/') ? text : ("/" + text)));
	}

	public async Task<TrainerInstallInfo> InstallAsync(GameEntry game, TrainerVersionInfo version, string trainerTitle, string pageUrl, IProgress<TrainerProgressInfo>? progress, CancellationToken ct = default(CancellationToken))
	{
		ArgumentNullException.ThrowIfNull(game, "game");
		ArgumentNullException.ThrowIfNull(version, "version");
		ProgressThrottle throttled = new ProgressThrottle(progress);
		throttled.Report("resolve", 0.0, "正在解析下载地址", 0L, 0L);
		string zipUrl = await ResolveZipUrlAsync(version.DownloadUrl, ct).ConfigureAwait(continueOnCapturedContext: false);
		throttled.Report("resolve", 100.0, "下载地址已就绪", 0L, 0L);
		string gameDir = Path.Combine(RootDirectory, SafeName(game.Id));
		string tempZip = Path.Combine(Path.GetTempPath(), $"maxtool-trainer-{Guid.NewGuid():N}.zip");
		string stagingDir = Path.Combine(RootDirectory, SafeName(game.Id) + ".staging-" + Guid.NewGuid().ToString("N"));
		try
		{
			await DownloadAsync(zipUrl, tempZip, throttled, ct).ConfigureAwait(continueOnCapturedContext: false);
			throttled.Report("extract", 0.0, "正在校验并安全解压", 0L, 0L);
			bool flag = false;
			try
			{
				using IArchive archive = ArchiveFactory.OpenArchive(tempZip);
				flag = archive.Entries.Any((IArchiveEntry e) => !e.IsDirectory && !string.IsNullOrEmpty(e.Key) && e.Key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
			}
			catch (Exception ex)
			{
				throw new InvalidOperationException("下载的修改器压缩包已损坏或官网返回了异常页面，已保留原有文件：" + ex.Message, ex);
			}
			ArchiveExtractor.ExtractToCleanDirectory(tempZip, stagingDir);
			if (FindTrainerExecutable(stagingDir) == null)
			{
				if (flag)
				{
					throw new InvalidOperationException("压缩包里原本包含修改器程序，但解压后文件已消失或被系统安全策略拦截，未修改现有安装");
				}
				throw new InvalidOperationException("压缩包里没有找到可执行文件（可能官网改了打包结构）");
			}
			lock (_gate)
            {
                ct.ThrowIfCancellationRequested();
                if (Directory.Exists(RootDirectory) && (File.GetAttributes(RootDirectory) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("修改器根目录存在链接，已拒绝写入");
                string old=gameDir+".old-"+Guid.NewGuid().ToString("N");
                bool hadOld=Directory.Exists(gameDir);
                if(hadOld)
                {
                    if ((File.GetAttributes(gameDir)&FileAttributes.ReparsePoint)!=0 ||
                        !LoadInstalled().Any(item=>string.Equals(item.GameId,game.Id,StringComparison.OrdinalIgnoreCase)))
                        throw new IOException("目录归属未确认，已保留原目录");
                    Directory.Move(gameDir,old);
                }
                bool moved=false;
                try
                {
                    Directory.Move(stagingDir,gameDir);
                    moved=true;
                    string? text = FindTrainerExecutable(gameDir);
			if (text == null)
			{
				throw new InvalidOperationException("修改器文件移动就位后消失或被系统安全策略拦截，已回滚原有安装");
			}
			throttled.Report("extract", 100.0, "解压完成", 0L, 0L);
			TrainerInstallInfo trainerInstallInfo = new TrainerInstallInfo
			{
				GameId = game.Id,
				GameTitle = game.Title,
				TrainerTitle = (string.IsNullOrWhiteSpace(trainerTitle) ? version.FileName : trainerTitle),
				PageUrl = (pageUrl ?? string.Empty),
				VersionName = (string.IsNullOrWhiteSpace(version.VersionLabel) ? version.FileName : version.VersionLabel),
				ExePath = text,
				InstallDirectory = (Path.GetDirectoryName(text) ?? gameDir),
				InstalledAtUtc = DateTimeOffset.UtcNow.ToString("O")
			};
			using(var pinned=File.OpenRead(text)) trainerInstallInfo.InstalledSha256=Digest(pinned);
                    SaveInstalled(trainerInstallInfo);
                    return trainerInstallInfo;
                }
                catch
                {
                    if(moved) Directory.Move(gameDir,stagingDir);
                    if(hadOld) Directory.Move(old,gameDir);
                    throw;
                }
            }
		}
		finally
		{
			TryDelete(tempZip);
			try
			{
				if (Directory.Exists(stagingDir))
				{
					Directory.Delete(stagingDir, recursive: true);
				}
			}
			catch
			{
			}
		}
	}

	private async Task DownloadAsync(string zipUrl, string destFile, ProgressThrottle progress, CancellationToken ct)
	{
		using HttpResponseMessage resp = await NoRedirectHttp.GetAsync(ApprovedUri(zipUrl), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
		resp.EnsureSuccessStatusCode();
		long total = resp.Content.Headers.ContentLength.GetValueOrDefault(-1L);
		progress.Report("download", 0.0, "开始下载修改器", 0L, total);
		Stream source = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			FileStream target = new FileStream(destFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
			try
			{
				byte[] buffer = new byte[81920];
				long received = 0L;
				while (true)
				{
					int num;
					int read = (num = await source.ReadAsync(buffer, ct).ConfigureAwait(continueOnCapturedContext: false));
					if (num <= 0)
					{
						break;
					}
					await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(continueOnCapturedContext: false);
					received += read;
					double percent = ((total > 0) ? ((double)received * 100.0 / (double)total) : 0.0);
					progress.Report("download", percent, "正在下载修改器", received, total);
				}
				progress.Report("download", 100.0, "下载完成", received, total);
			}
			finally
			{
				if (target != null)
				{
					await target.DisposeAsync();
				}
			}
		}
		finally
		{
			if (source != null)
			{
				await source.DisposeAsync();
			}
		}
	}

	private static string? FindTrainerExecutable(string root)
	{
		string[] files = Directory.GetFiles(root, "*.exe", SearchOption.AllDirectories);
		if (files.Length == 0)
		{
			return null;
		}
		return files.Where((string p) => Path.GetFileName(p).Contains("trainer", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(p).Contains("fling", StringComparison.OrdinalIgnoreCase)).OrderByDescending(SafeLength).FirstOrDefault() ?? files.OrderByDescending(SafeLength).First();
	}

	private static long SafeLength(string path)
	{
		try
		{
			return new FileInfo(path).Length;
		}
		catch
		{
			return 0L;
		}
	}

	public Dictionary<string, TrainerInstallInfo> GetAllInstalled()
	{
		Dictionary<string, TrainerInstallInfo> dictionary = new Dictionary<string, TrainerInstallInfo>(StringComparer.OrdinalIgnoreCase);
		foreach (TrainerInstallInfo item in LoadInstalled())
		{
			if (!string.IsNullOrWhiteSpace(item.GameId) && !string.IsNullOrWhiteSpace(item.ExePath) && File.Exists(item.ExePath))
			{
				dictionary[item.GameId] = item;
			}
		}
		return dictionary;
	}

	public TrainerInstallInfo? GetInstalled(string gameId)
	{
		if (string.IsNullOrWhiteSpace(gameId))
		{
			return null;
		}
		if (!GetAllInstalled().TryGetValue(gameId, out TrainerInstallInfo? value))
		{
			return null;
		}
		return value;
	}

	public (bool Ok, string Message) Uninstall(string gameId)
	{
		string gameId2 = gameId;
		lock (_gate)
		{
			try
			{
				List<TrainerInstallInfo> list;
				try
				{
					list = JsonSerializer.Deserialize<List<TrainerInstallInfo>>(File.ReadAllText(_registryPath), JsonOptions) ?? throw new InvalidDataException("无效的本地登记。");
					if (list.Any((TrainerInstallInfo e) => e == null || string.IsNullOrWhiteSpace(e.GameId)))
					{
						throw new InvalidDataException("无效的本地条目。");
					}
				}
				catch (FileNotFoundException)
				{
					return (Ok: true, Message: "没有需要删除的本地条目");
				}
				catch (DirectoryNotFoundException)
				{
					return (Ok: true, Message: "没有需要删除的本地条目");
				}
				TrainerInstallInfo? trainerInstallInfo = list.FirstOrDefault((TrainerInstallInfo e) => string.Equals(e.GameId, gameId2, StringComparison.OrdinalIgnoreCase));
				if (trainerInstallInfo == null)
				{
					return (Ok: true, Message: "没有需要删除的本地条目");
				}
				string fullPath = Path.GetFullPath(RootDirectory);
				string fullPath2 = Path.GetFullPath(Path.Combine(fullPath, SafeName(gameId2)));
				if (!string.Equals(Path.GetDirectoryName(fullPath2), fullPath, StringComparison.OrdinalIgnoreCase) || (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
				{
					return (Ok: false, Message: "本地位置不安全，未删除文件，保留登记");
				}
				string? text = (string.IsNullOrWhiteSpace(trainerInstallInfo.ExePath) ? null : Path.GetFullPath(trainerInstallInfo.ExePath));
				if (text != null)
				{
					ReadOnlySpan<char> readOnlySpan = fullPath2;
					char reference = Path.DirectorySeparatorChar;
					if (text.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase))
					{
						try
						{
							Stack<string> stack = new Stack<string>();
							stack.Push(fullPath2);
							string? result;
							while (stack.TryPop(out result))
							{
								if ((File.GetAttributes(result) & FileAttributes.ReparsePoint) != 0)
								{
									return (Ok: false, Message: "发现指向其他目录的链接，未删除任何文件");
								}
								foreach (string item in Directory.EnumerateFileSystemEntries(result))
								{
									FileAttributes attributes = File.GetAttributes(item);
									if ((attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0)
									{
										return (Ok: false, Message: "本地文件受保护或有链接，未删除任何文件");
									}
									if ((attributes & FileAttributes.Directory) != 0)
									{
										stack.Push(item);
									}
									else
									{
										using (new FileStream(item, FileMode.Open, FileAccess.Read, FileShare.None))
										{
										}
									}
								}
							}
							Directory.Delete(fullPath2, recursive: true);
						}
						catch (FileNotFoundException) when (!Directory.Exists(fullPath2))
						{
						}
						catch (DirectoryNotFoundException) when (!Directory.Exists(fullPath2))
						{
						}
						list.RemoveAll((TrainerInstallInfo e) => string.Equals(e.GameId, gameId2, StringComparison.OrdinalIgnoreCase));
						if (!SaveAll(list))
						{
							return (Ok: false, Message: "文件已不在本地，但登记未能更新，请再点一次重试");
						}
						return (Ok: true, Message: "已删除本地修改器文件");
					}
				}
				return (Ok: false, Message: "本地登记与这个游戏的目录不一致，未删除文件");
			}
			catch (IOException)
			{
				return (Ok: false, Message: "文件可能正在使用，未完成删除。请关闭相关程序后重试，登记已保留");
			}
			catch (UnauthorizedAccessException)
			{
				return (Ok: false, Message: "没有权限完成删除，登记已保留");
			}
			catch (Exception)
			{
				return (Ok: false, Message: "无法核对本地登记或文件，未报告删除成功");
			}
		}
	}

	public bool Launch(TrainerInstallInfo info, out string? error)
	{
		error = null;
		if (info == null || string.IsNullOrWhiteSpace(info.ExePath) || !File.Exists(info.ExePath))
		{
			error = "修改器程序不存在，请重新下载";
			return false;
		}
		try
		{
			if (string.IsNullOrWhiteSpace(info.InstalledSha256))
			{
				error = "缺少安装文件校验凭据（未验证），已阻止启动，请重新核实并安装";
				return false;
			}
			string rootFull = Path.GetFullPath(RootDirectory);
			string gameRoot = Path.GetFullPath(Path.Combine(rootFull, SafeName(info.GameId)));
			string rootPrefix = gameRoot + Path.DirectorySeparatorChar;
			string path = Path.GetFullPath(info.ExePath);
			if (!path.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)
				|| !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
				|| HasReparsePointBetween(rootFull, path))
			{
				throw new IOException("程序路径归属未通过校验或存在目录链接");
			}
			using var pinned = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
			if (!string.Equals(Digest(pinned), info.InstalledSha256, StringComparison.OrdinalIgnoreCase))
			{
				throw new IOException("程序校验摘要与安装记录不一致，请重新核实安装包");
			}
			string workingDirectory = Path.GetDirectoryName(path)!;
			System.Diagnostics.Process.Start(new ProcessStartInfo
			{
				FileName = path,
				WorkingDirectory = workingDirectory,
				UseShellExecute = true
			});
			return true;
		}
		catch (Exception ex)
		{
			error = "启动修改器失败：" + ex.Message;
			return false;
		}
	}

	private static bool HasReparsePointBetween(string rootDir, string filePath)
	{
		string cur = Path.GetFullPath(filePath);
		string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir));
		while (!string.IsNullOrEmpty(cur))
		{
			if (File.Exists(cur) || Directory.Exists(cur))
			{
				if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0)
				{
					return true;
				}
			}
			if (string.Equals(Path.TrimEndingDirectorySeparator(cur), root, StringComparison.OrdinalIgnoreCase))
			{
				break;
			}
			string? parent = Path.GetDirectoryName(cur);
			if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase))
			{
				break;
			}
			cur = parent;
		}
		return false;
	}

	private void SaveInstalled(TrainerInstallInfo info)
	{
		TrainerInstallInfo info2 = info;
		lock (_gate)
		{
			List<TrainerInstallInfo> list = LoadInstalled();
			list.RemoveAll((TrainerInstallInfo e) => string.Equals(e.GameId, info2.GameId, StringComparison.OrdinalIgnoreCase));
			list.Add(info2);
            if(!SaveAll(list)) throw new IOException("保存安装记录失败");
		}
	}

	private List<TrainerInstallInfo> LoadInstalled()
	{
		try
		{
			if (!File.Exists(_registryPath))
			{
				return new List<TrainerInstallInfo>();
			}
			return JsonSerializer.Deserialize<List<TrainerInstallInfo>>(File.ReadAllText(_registryPath), JsonOptions) ?? new List<TrainerInstallInfo>();
		}
		catch
		{
			return new List<TrainerInstallInfo>();
		}
	}

	private bool SaveAll(List<TrainerInstallInfo> list)
	{
		try
		{
			Directory.CreateDirectory(RootDirectory);
			string text = _registryPath + ".tmp";
			File.WriteAllText(text, JsonSerializer.Serialize(list, JsonOptions));
			File.Move(text, _registryPath, overwrite: true);
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static HttpClient CreateClient(bool followRedirects)
	{
		HttpClient httpClient = new HttpClient(new HttpClientHandler
		{
			AllowAutoRedirect = followRedirects,
			AutomaticDecompression = (DecompressionMethods.GZip | DecompressionMethods.Deflate)
		});
		httpClient.Timeout = TimeSpan.FromMinutes(5.0);
		httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
		httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
		return httpClient;
	}

	private static string CleanText(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return string.Empty;
		}
		return Regex.Replace(WebUtility.HtmlDecode(TagStripRegex.Replace(raw, " ")), "\\s+", " ").Trim();
	}

	private static string DeriveVersionLabel(string fileName)
	{
		Match match = Regex.Match(fileName, "v\\d[0-9A-Za-z.\\-_ ]*?(?=\\.?(?:Plus|Trainer)\\b|$)", RegexOptions.IgnoreCase);
		if (match.Success)
		{
			string text = match.Value.TrimEnd('.', '-', '_', ' ');
			if (text.Length > 0)
			{
				return text;
			}
		}
		string input = Regex.Replace(fileName, "\\.(zip|rar|7z)$", string.Empty, RegexOptions.IgnoreCase);
		input = Regex.Replace(input, "[.-]?(Trainer|Plus)[-.]?FLiNG.*$", string.Empty, RegexOptions.IgnoreCase);
		if (input.Length > 48)
		{
			return input.Substring(0, 48);
		}
		return input;
	}

	private static string SafeName(string raw)
	{
		string text = UnsafeNameRegex.Replace(raw ?? string.Empty, "_").Trim('_');
		if (text.Length == 0)
		{
			text = "game";
		}
		if (text.Length > 64)
		{
			return text.Substring(0, 64);
		}
		return text;
	}

	private static string? ExtractQueryValue(string query, string key)
	{
		if (string.IsNullOrEmpty(query))
		{
			return null;
		}
		string[] array = query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
		foreach (string text in array)
		{
			int num = text.IndexOf('=');
			if (num > 0 && string.Equals(text.Substring(0, num), key, StringComparison.OrdinalIgnoreCase))
			{
				string text2 = text;
				int num2 = num + 1;
				return text2.Substring(num2, text2.Length - num2);
			}
		}
		return null;
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch
		{
		}
	}

	private static void TryDeleteDirectory(string path)
	{
		try
		{
			if (Directory.Exists(path))
			{
				Directory.Delete(path, recursive: true);
			}
		}
		catch
		{
		}
	}
}
