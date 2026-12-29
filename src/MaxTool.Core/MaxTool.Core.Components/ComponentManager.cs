#define TRACE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using MaxTool.Core.Config;
using MaxTool.Core.Models;

namespace MaxTool.Core.Components;

public sealed class ComponentManager
{
	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		WriteIndented = true
	};

	private const int BufferBytes = 81920;

	private const double DownloadPercentCeiling = 85.0;

	private readonly string _snapshotPath;

	private readonly string _storeRoot;

	private AuthenticationHeaderValue? _apiAuth;

	private readonly HttpClient _client;

	private readonly Dictionary<ComponentSlot, ComponentInfo> _entries;

	private readonly object _installGate = new object();

	private static readonly Regex ReleaseLinkTagPattern = new Regex("/releases/tag/(?<tag>[^/?#]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly Regex DownloadAnchorPattern = new Regex("href\\s*=\\s*[\"'](?<href>/[^\"']+/releases/download/[^\"']+)[\"']", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public string ComponentsRoot => _storeRoot;

	private static Dictionary<ComponentSlot, ComponentInfo> CreateDefaultCatalog()
	{
		return new Dictionary<ComponentSlot, ComponentInfo>
		{
			[ComponentSlot.OptiScalerStable] = Item(ComponentSlot.OptiScalerStable, "OptiScaler (Stable)", "optiscaler/OptiScaler", "OptiScaler Team", "GPL-3.0", "https://github.com/optiscaler/OptiScaler", "官方稳定版超分与帧生成中间件，支持 DLSS / XeSS / FSR / OptiFG 转换（外置按需下载，未编入主程序）。"),
			[ComponentSlot.OptiScalerNightly] = Item(ComponentSlot.OptiScalerNightly, "OptiScaler (Nightly)", "optiscaler/OptiScaler-nightly", "OptiScaler Team", "GPL-3.0", "https://github.com/optiscaler/OptiScaler", "官方每日测试构建，包含最新 FSR4 / OptiFG / 游戏兼容性修复（外置按需下载，未编入主程序）。"),
			[ComponentSlot.OptiPatcher] = Item(ComponentSlot.OptiPatcher, "OptiPatcher (ASI 插件)", "optiscaler/OptiPatcher", "OptiScaler Team", "MIT", "https://github.com/optiscaler/OptiPatcher", "免 DXGI 显卡伪装直接解锁游戏内置 DLSS & DLSS-G 菜单选项，强烈建议搭配 AMD Strix Halo 使用。"),
			[ComponentSlot.Fakenvapi] = Item(ComponentSlot.Fakenvapi, "Fakenvapi (Anti-Lag 2 桥接)", "optiscaler/fakenvapi", "FakeMichau", "MIT", "https://github.com/optiscaler/fakenvapi", "在 AMD 8060S/8050S 等非 N 卡上将 NVIDIA Reflex 转换为 AMD Anti-Lag 2，并辅助开启 DLSS-G 桥接。"),
			[ComponentSlot.MfgUnlocker] = Item(ComponentSlot.MfgUnlocker, "MFG Unlocker (XeMFG 多帧解锁 · by dashdogy)", "dashdogy/MFG-Unlocker", "dashdogy", "MIT", "https://github.com/dashdogy/MFG-Unlocker", "MIT 开源插件（github.com/dashdogy/MFG-Unlocker），解除 AMD/NVIDIA 上 Intel XeFG 2X 限制以解锁 3X/4X 多帧生成与 DMFG（单机游戏专用，按需自动部署为 .asi 插件）。")
		};
	}

	private static ComponentInfo Item(ComponentSlot slot, string displayName, string repoSlug, string author, string license, string homepage, string description)
	{
		return new ComponentInfo
		{
			Slot = slot,
			DisplayName = displayName,
			RepoSlug = repoSlug,
			Author = author,
			License = license,
			HomepageUrl = homepage,
			Description = description
		};
	}

	private static string? Truncate(string? text, int maxLen)
	{
		if (string.IsNullOrEmpty(text) || text.Length <= maxLen)
		{
			return text;
		}
		return text.Substring(0, maxLen) + "...";
	}

	public ComponentManager(string? appDataRoot = null, HttpMessageHandler? httpHandler = null)
	{
		string path = MaxToolPaths.ResolveAppDataRoot(appDataRoot);
		_storeRoot = Path.Combine(path, "components");
		_snapshotPath = Path.Combine(_storeRoot, "components_state.json");
		Directory.CreateDirectory(_storeRoot);
		_client = CreateClient(httpHandler);
		_entries = CreateDefaultCatalog();
		LoadPersistedState();
		SyncFolderPresence();
	}

	private static HttpClient CreateClient(HttpMessageHandler? handler)
	{
		HttpClient obj = ((handler == null) ? new HttpClient() : new HttpClient(handler));
		obj.Timeout = TimeSpan.FromSeconds(75.0);
		obj.DefaultRequestHeaders.UserAgent.ParseAdd("MaxTool/0.1.3");
		obj.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
		return obj;
	}

	public IReadOnlyList<ComponentInfo> GetComponents()
	{
		return _entries.Values.OrderBy((ComponentInfo item) => (int)item.Slot).ToList();
	}

	public ComponentInfo GetComponent(ComponentSlot slot)
	{
		return _entries[slot];
	}

	public Task<IReadOnlyList<ComponentInfo>> RefreshCatalogAsync(CancellationToken ct = default(CancellationToken))
	{
		return RefreshCatalogAsync(null, ct);
	}

	public async Task<IReadOnlyList<ComponentInfo>> RefreshCatalogAsync(string? mirrorPrefix, CancellationToken ct = default(CancellationToken))
	{
		EnsureGitHubCredential();
		ComponentInfo[] array = _entries.Values.ToArray();
		ComponentInfo[] array2 = array;
		foreach (ComponentInfo info in array2)
		{
			try
			{
				await FetchLatestReleaseAsync(info, mirrorPrefix, ct).ConfigureAwait(continueOnCapturedContext: false);
			}
			catch
			{
			}
		}
		FlushState();
		return GetComponents();
	}

	public Task<ComponentInfo> InstallOrUpdateAsync(ComponentSlot slot, IProgress<double>? progress = null, CancellationToken ct = default(CancellationToken))
	{
		return InstallOrUpdateAsync(slot, progress, null, ct);
	}

	public async Task<ComponentInfo> InstallOrUpdateAsync(ComponentSlot slot, IProgress<double>? progress, string? mirrorPrefix, CancellationToken ct = default(CancellationToken))
	{
		ComponentInfo item = _entries[slot];
		ComponentReleaseAsset? componentReleaseAsset = await FindAssetAsync(item, mirrorPrefix, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (componentReleaseAsset == null || string.IsNullOrWhiteSpace(componentReleaseAsset.DownloadUrl))
		{
			throw new InvalidOperationException("未能获取 " + item.DisplayName + " 的可用发布文件，请检查网络或手动导入离线压缩包。");
		}
		string text = Path.Combine(_storeRoot, "_downloads");
		Directory.CreateDirectory(text);
		string name = componentReleaseAsset.Name;
		if ((((name != null && name.Length == 0) || name == "." || name == "..") ? true : false) || Path.GetFileName(componentReleaseAsset.Name) != componentReleaseAsset.Name || componentReleaseAsset.Name.Contains(':'))
		{
			throw new InvalidDataException("组件文件名异常。");
		}
		string target = Path.Combine(text, Guid.NewGuid().ToString("N"), componentReleaseAsset.Name);
		Directory.CreateDirectory(Path.GetDirectoryName(target) ?? throw new IOException("Missing parent directory."));
		try
		{
			Exception? ex = await DownloadWithFallbackAsync(componentReleaseAsset, target, progress, mirrorPrefix, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (ex != null)
			{
				throw new InvalidOperationException("下载 " + item.DisplayName + " 失败，请检查网络、配置 GitHub 镜像或使用「导入离线包」：" + ex.Message, ex);
			}
			progress?.Report(90.0);
			InstallFromLocalFileInternal(slot, target, item.LatestVersion ?? "downloaded");
			progress?.Report(100.0);
			return _entries[slot];
		}
		finally
		{
			try
			{
				File.Delete(target);
				Directory.Delete(Path.GetDirectoryName(target) ?? throw new IOException("Missing parent directory."));
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
	}

	public ComponentInfo ImportLocalPackage(ComponentSlot slot, string localFilePath, string? versionLabel = null)
	{
		if (!File.Exists(localFilePath))
		{
			throw new FileNotFoundException("找不到导入文件", localFilePath);
		}
		string versionLabel2 = versionLabel ?? ("local-" + Path.GetFileNameWithoutExtension(localFilePath));
		InstallFromLocalFileInternal(slot, localFilePath, versionLabel2);
		return _entries[slot];
	}

	private async Task<ComponentReleaseAsset?> FindAssetAsync(ComponentInfo item, string? mirrorPrefix, CancellationToken ct)
	{
		if (item.LatestAsset == null)
		{
			EnsureGitHubCredential();
			await FetchLatestReleaseAsync(item, mirrorPrefix, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		return item.LatestAsset;
	}

	private static string TrustedDigest(ComponentReleaseAsset asset)
	{
		// 只接受现有允许的官方项目、HTTPS 资产；目录镜像不作为摘要信任根。
		if (!Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out Uri? uri) ||
			uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
			(!uri.AbsolutePath.StartsWith("/optiscaler/", StringComparison.OrdinalIgnoreCase) &&
			 !uri.AbsolutePath.StartsWith("/dashdogy/MFG-Unlocker/", StringComparison.OrdinalIgnoreCase)))
			throw new InvalidDataException("组件资产来源无法核实，请选择已核实离线包。");

		string? digest = asset.Digest;
		if (digest != null && digest.Length == 71 && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
			&& digest.Substring(7).All(Uri.IsHexDigit)) return digest.Substring(7);
		using Stream? pins = typeof(ComponentManager).Assembly.GetManifestResourceStream("MaxTool.ComponentPins");
		if (pins != null && !asset.DownloadUrl.Contains("/releases/download/rolling/", StringComparison.OrdinalIgnoreCase))
		{
			using JsonDocument doc = JsonDocument.Parse(pins);
			foreach (JsonElement item in doc.RootElement.GetProperty("components").EnumerateArray())
			{
				if (item.GetProperty("url").GetString() != asset.DownloadUrl) continue;
				string? pin = item.GetProperty("sha256").GetString();
				if (pin != null && pin.Length == 64 && pin.All(Uri.IsHexDigit)) return pin;
			}
		}
		// API限流后HTML回退也可能没有digest/size；既不能信任镜像长度，也不能安装未验证内容。
		throw new InvalidDataException("当前组件没有可信 SHA-256，已停止自动安装。请刷新组件列表，或从官方核验后手动导入离线包。");
	}

	private async Task<Exception?> DownloadWithFallbackAsync(ComponentReleaseAsset asset, string target, IProgress<double>? progress, string? mirrorPrefix, CancellationToken ct)
	{
		Exception? result2 = null;
		string expected = TrustedDigest(asset);
		IReadOnlyList<string> readOnlyList = GitHubMirrorHelper.BuildDownloadCandidateUrls(asset.DownloadUrl, mirrorPrefix);
		foreach (string item in readOnlyList)
		{
			try
			{
				await StreamToFileAsync(item, asset.SizeBytes, target, progress, ct).ConfigureAwait(continueOnCapturedContext: false);
				FileStream stream = File.OpenRead(target);
				Exception? result;
				try
				{
					if (stream.Length <= 0 || (asset.SizeBytes > 0 && stream.Length != asset.SizeBytes))
					{
						throw new InvalidDataException("下载的组件大小校验失败");
					}
					if (!Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).Equals(expected, StringComparison.OrdinalIgnoreCase))
					{
						throw new InvalidDataException("下载的组件校验失败");
					}
					result = null;
				}
				finally
				{
					if (stream != null)
					{
						await stream.DisposeAsync();
					}
				}
				return result;
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex2)
			{
				result2 = ex2;
			}
		}
		return result2;
	}

	private async Task StreamToFileAsync(string address, long reportedSize, string target, IProgress<double>? progress, CancellationToken ct)
	{
		using HttpResponseMessage reply = await _client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
		reply.EnsureSuccessStatusCode();
		long totalBytes = reply.Content.Headers.ContentLength.GetValueOrDefault(reportedSize);
		Stream source = await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			FileStream sink = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
			try
			{
				byte[] chunk = new byte[81920];
				long written = 0L;
				using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
				while (true)
				{
					idle.CancelAfter(TimeSpan.FromSeconds(45));
					int read;
					try
					{
						read = await source.ReadAsync(chunk, idle.Token).ConfigureAwait(continueOnCapturedContext: false);
					}
					catch (OperationCanceledException) when (!ct.IsCancellationRequested)
					{
						throw new TimeoutException("组件下载长时间无进度");
					}
					finally
					{
						idle.CancelAfter(Timeout.Infinite);
					}
					if (read <= 0)
					{
						break;
					}
					await sink.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(continueOnCapturedContext: false);
					written += read;
					if (totalBytes > 0)
					{
						double value = (double)written / (double)totalBytes * 85.0;
						progress?.Report(Math.Clamp(value, 0.0, 85.0));
					}
				}
			}
			finally
			{
				if (sink != null)
				{
					await sink.DisposeAsync();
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

	private void LoadPersistedState()
	{
		if (!File.Exists(_snapshotPath))
		{
			return;
		}
		try
		{
			List<ComponentInfo>? list = JsonSerializer.Deserialize<List<ComponentInfo>>(File.ReadAllText(_snapshotPath), JsonOptions);
			if (list == null)
			{
				return;
			}
			foreach (ComponentInfo item in list)
			{
				if (_entries.TryGetValue(item.Slot, out ComponentInfo? value))
				{
					CopyMutableState(value, item);
				}
			}
		}
		catch
		{
		}
	}

	private static void CopyMutableState(ComponentInfo target, ComponentInfo source)
	{
		target.IsInstalled = source.IsInstalled;
		target.InstalledVersion = source.InstalledVersion;
		target.InstalledDirectory = source.InstalledDirectory;
		target.InstalledAtUtc = source.InstalledAtUtc;
		target.LatestVersion = source.LatestVersion;
		target.ReleaseUrl = source.ReleaseUrl;
		target.ReleaseNotes = source.ReleaseNotes;
		target.LatestAsset = null;
	}

	private void FlushState()
	{
		try
		{
			Directory.CreateDirectory(_storeRoot);
			string contents = JsonSerializer.Serialize(_entries.Values.ToList(), JsonOptions);
			File.WriteAllText(_snapshotPath, contents);
		}
		catch
		{
		}
	}

	private void SyncFolderPresence()
	{
		foreach (ComponentInfo value in _entries.Values)
		{
			string text = Path.Combine(_storeRoot, value.Slot.ToString());
			RecoverSwap(text);
			bool flag2 = (value.IsInstalled = HasPayload(value.Slot, text));
			bool flag3 = flag2;
			value.InstalledDirectory = (flag3 ? text : null);
			if (flag3)
			{
				ComponentInfo componentInfo = value;
				if (string.IsNullOrWhiteSpace(componentInfo.InstalledVersion))
				{
					componentInfo.InstalledVersion = "local";
				}
				else if (componentInfo.InstalledAtUtc.HasValue)
				{
					try
					{
						DateTime dirWriteUtc = Directory.GetLastWriteTimeUtc(text);
						if (dirWriteUtc > componentInfo.InstalledAtUtc.Value.AddMinutes(2) && !componentInfo.InstalledVersion.EndsWith(" (待核验)", StringComparison.Ordinal))
						{
							componentInfo.InstalledVersion += " (待核验)";
						}
					}
					catch
					{
					}
				}
			}
		}
	}

	private void EnsureGitHubCredential()
	{
		if (_apiAuth != null)
		{
			return;
		}
		string? text = Environment.GetEnvironmentVariable("GITHUB_TOKEN") ?? Environment.GetEnvironmentVariable("GH_TOKEN");
		if (!string.IsNullOrWhiteSpace(text))
		{
			SetBearerToken(text);
		}
		else
		{
			if (!File.Exists("C:\\Program Files\\GitHub CLI\\gh.exe"))
			{
				return;
			}
			try
			{
				using System.Diagnostics.Process? process = System.Diagnostics.Process.Start(new ProcessStartInfo
				{
					FileName = "C:\\Program Files\\GitHub CLI\\gh.exe",
					Arguments = "auth token",
					RedirectStandardOutput = true,
					RedirectStandardError = true,
					UseShellExecute = false,
					CreateNoWindow = true
				});
				if (process != null && process.WaitForExit(1500) && process.ExitCode == 0)
				{
					string text2 = process.StandardOutput.ReadToEnd().Trim();
					if (text2.Length > 0)
					{
						SetBearerToken(text2);
					}
				}
			}
			catch
			{
			}
		}
	}

	private void SetBearerToken(string token)
	{
		_apiAuth = new AuthenticationHeaderValue("Bearer", token.Trim());
	}

	public string? ResolveActiveOptiScalerRoot(string activeSlotName)
	{
		if (Enum.TryParse<ComponentSlot>(activeSlotName, out var result) && (result == ComponentSlot.OptiScalerStable || result == ComponentSlot.OptiScalerNightly) && TryResolvePayloadRoot(result, out string root))
		{
			return root;
		}
		ComponentSlot[] array = new ComponentSlot[2]
		{
			ComponentSlot.OptiScalerStable,
			ComponentSlot.OptiScalerNightly
		};
		foreach (ComponentSlot slot in array)
		{
			if (TryResolvePayloadRoot(slot, out string root2))
			{
				return root2;
			}
		}
		return null;
	}

	public string? ResolveOptiPatcherAsiPath()
	{
		if (!TryGetReadyDirectory(ComponentSlot.OptiPatcher, out string directory))
		{
			return null;
		}
		return (from f in Directory.EnumerateFiles(directory, "*.asi", SearchOption.AllDirectories)
			orderby Path.GetFileName(f).Contains("OptiPatcher", StringComparison.OrdinalIgnoreCase) descending
			select f).FirstOrDefault();
	}

	public string? ResolveFakenvapiRoot()
	{
		if (!TryResolvePayloadRoot(ComponentSlot.Fakenvapi, out string root))
		{
			return null;
		}
		return root;
	}

	public string? ResolveMfgUnlockerBinaryPath()
	{
		if (!TryGetReadyDirectory(ComponentSlot.MfgUnlocker, out string directory))
		{
			return null;
		}
		return (from f in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Where(delegate(string f)
			{
				string text = Path.GetExtension(f).ToLowerInvariant();
				return (text == ".asi" || text == ".dll") ? true : false;
			})
			orderby Path.GetFileName(f).Contains("MFGUnlocker", StringComparison.OrdinalIgnoreCase) descending, Path.GetExtension(f).Equals(".asi", StringComparison.OrdinalIgnoreCase) descending
			select f).FirstOrDefault();
	}

	private bool TryGetReadyDirectory(ComponentSlot slot, out string directory)
	{
		ComponentInfo componentInfo = _entries[slot];
		if (componentInfo.IsInstalled && !string.IsNullOrWhiteSpace(componentInfo.InstalledDirectory) && Directory.Exists(componentInfo.InstalledDirectory))
		{
			directory = componentInfo.InstalledDirectory;
			return true;
		}
		directory = string.Empty;
		return false;
	}

	private bool TryResolvePayloadRoot(ComponentSlot slot, out string root)
	{
		if (TryGetReadyDirectory(slot, out string directory))
		{
			root = ArchiveExtractor.ResolvePayloadRoot(directory);
			return true;
		}
		root = string.Empty;
		return false;
	}

	private static bool HasPayload(ComponentSlot slot, string folder)
	{
		if (!Directory.Exists(folder))
		{
			return false;
		}
		return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(delegate(string path)
		{
			string text = Path.GetFileName(path).ToLowerInvariant();
			bool flag = new FileInfo(path).Length > 0;
			if (flag)
			{
				bool flag2;
				switch (slot)
				{
				case ComponentSlot.OptiPatcher:
					flag2 = text.Contains("optipatcher") && text.EndsWith(".asi");
					break;
				case ComponentSlot.Fakenvapi:
					flag2 = ((text == "fakenvapi.dll" || text == "nvapi64.dll") ? true : false);
					break;
				case ComponentSlot.MfgUnlocker:
				{
					bool flag3 = text.Contains("mfgunlocker");
					if (flag3)
					{
						string extension = Path.GetExtension(text);
						flag3 = ((extension == ".asi" || extension == ".dll") ? true : false);
					}
					flag2 = flag3;
					break;
				}
				default:
					flag2 = ((text == "optiscaler.dll" || text == "nvngx.dll") ? true : false);
					break;
				}
				flag = flag2;
			}
			return flag;
		});
	}

	private static void RecoverSwap(string target)
	{
		if (!Directory.Exists(target) && Directory.Exists(target + ".previous"))
		{
			Directory.Move(target + ".previous", target);
		}
	}

	private string InstallFromLocalFileInternal(ComponentSlot slot, string localFilePath, string versionLabel)
	{
		lock (_installGate)
		{
			return SwapPackage(slot, localFilePath, versionLabel);
		}
	}

	private string SwapPackage(ComponentSlot slot, string source, string versionLabel)
	{
		string text = Path.Combine(_storeRoot, slot.ToString());
		string text2 = text + ".previous";
		string text3 = text + ".staging-" + Guid.NewGuid().ToString("N");
		RecoverSwap(text);
		try
		{
			string text4 = Path.GetExtension(source).ToLowerInvariant();
			if (text4 == ".7z" || text4 == ".zip")
			{
				ArchiveExtractor.ExtractToCleanDirectory(source, text3);
			}
			else
			{
				bool flag;
				switch (text4)
				{
				case ".dll":
				case ".asi":
				case ".ini":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				if (!flag)
				{
					throw new NotSupportedException("不支持的组件格式: " + text4);
				}
				Directory.CreateDirectory(text3);
				File.Copy(source, Path.Combine(text3, Path.GetFileName(source)));
			}
			if (!HasPayload(slot, text3))
			{
				throw new InvalidDataException("组件缺少对应主文件，原版本未变更。");
			}
			if (Directory.Exists(text2))
			{
				Directory.Delete(text2, recursive: true);
			}
			if (Directory.Exists(text))
			{
				Directory.Move(text, text2);
			}
			try
			{
				Directory.Move(text3, text);
			}
			catch
			{
				RecoverSwap(text);
				throw;
			}
		}
		finally
		{
			try
			{
				if (Directory.Exists(text3))
				{
					Directory.Delete(text3, recursive: true);
				}
			}
			catch (Exception value)
			{
				Trace.WriteLine(value);
			}
		}
		ComponentInfo componentInfo = _entries[slot];
		componentInfo.IsInstalled = true;
		componentInfo.InstalledVersion = versionLabel;
		componentInfo.InstalledDirectory = text;
		componentInfo.InstalledAtUtc = DateTimeOffset.UtcNow;
		FlushState();
		return text;
	}

	private async Task FetchLatestReleaseAsync(ComponentInfo info, string? mirrorPrefix, CancellationToken ct)
	{
		JsonElement? jsonElement = (await TryReadLatestReleaseJsonAsync(info.RepoSlug, ct).ConfigureAwait(continueOnCapturedContext: false)) ?? (await TryReadReleaseListJsonAsync(info.RepoSlug, ct).ConfigureAwait(continueOnCapturedContext: false));
		JsonElement? jsonElement2 = jsonElement;
		if (jsonElement2.HasValue)
		{
			JsonElement valueOrDefault = jsonElement2.GetValueOrDefault();
			FillReleaseMetadata(info, valueOrDefault);
			if (info.LatestAsset != null)
			{
				return;
			}
		}
		await FetchLatestReleaseZeroRateLimitAsync(info, mirrorPrefix, ct).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<JsonElement?> TryReadLatestReleaseJsonAsync(string repoSlug, CancellationToken ct)
	{
		string endpoint = "https://api.github.com/repos/" + repoSlug + "/releases/latest";
		return await ReadReleasePayloadAsync(endpoint, (JsonElement root) => root, ct).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<JsonElement?> TryReadReleaseListJsonAsync(string repoSlug, CancellationToken ct)
	{
		string endpoint = "https://api.github.com/repos/" + repoSlug + "/releases?per_page=5";
		return await ReadReleasePayloadAsync(endpoint, (JsonElement root) => (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) ? new JsonElement?(root[0]) : null, ct).ConfigureAwait(continueOnCapturedContext: false);
	}

	private async Task<JsonElement?> ReadReleasePayloadAsync(string endpoint, Func<JsonElement, JsonElement?> selector, CancellationToken ct)
	{
		_ = 1;
		try
		{
			using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, endpoint);
			Uri? requestUri = request.RequestUri;
			if ((object?)requestUri != null && requestUri.Scheme == "https" && requestUri.Host == "api.github.com" && requestUri.IsDefaultPort)
			{
				request.Headers.Authorization = _apiAuth;
			}
			using HttpResponseMessage response = await _client.SendAsync(request, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!response.IsSuccessStatusCode)
			{
				return null;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(continueOnCapturedContext: false));
			return selector(jsonDocument.RootElement)?.Clone();
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch
		{
			return null;
		}
	}

	private static void FillReleaseMetadata(ComponentInfo info, JsonElement payload)
	{
		info.LatestVersion = ReadTextProperty(payload, "tag_name");
		info.ReleaseUrl = ReadTextProperty(payload, "html_url");
		info.ReleaseNotes = Truncate(ReadTextProperty(payload, "body"), 600);
		if (payload.TryGetProperty("assets", out var value) && value.ValueKind == JsonValueKind.Array)
		{
			info.LatestAsset = PickAssetFromJson(info.Slot, value);
		}
	}

	private static string? ReadTextProperty(JsonElement element, string propertyName)
	{
		if (!element.TryGetProperty(propertyName, out var value))
		{
			return null;
		}
		return value.GetString();
	}

	private async Task FetchLatestReleaseZeroRateLimitAsync(ComponentInfo info, string? mirrorPrefix, CancellationToken ct)
	{
		string? tag = await ResolveTagFromAtomAsync(info.RepoSlug, mirrorPrefix, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (string.IsNullOrWhiteSpace(tag))
		{
			tag = info.LatestVersion;
		}
		if (string.IsNullOrWhiteSpace(tag))
		{
			tag = await ResolveTagFromLatestPageAsync(info.RepoSlug, mirrorPrefix, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		if (!string.IsNullOrWhiteSpace(tag))
		{
			info.LatestVersion = tag;
			info.ReleaseUrl = "https://github.com/" + info.RepoSlug + "/releases/tag/" + Uri.EscapeDataString(tag);
			ComponentReleaseAsset? componentReleaseAsset = await ResolveAssetFromExpandedPageAsync(info.RepoSlug, tag, info.Slot, mirrorPrefix, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (componentReleaseAsset != null)
			{
				info.LatestAsset = componentReleaseAsset;
			}
			else if (info.Slot == ComponentSlot.MfgUnlocker)
			{
				string text = "MFGUnlocker-" + tag + ".zip";
				info.LatestAsset = new ComponentReleaseAsset
				{
					Name = text,
					DownloadUrl = $"https://github.com/{info.RepoSlug}/releases/download/{Uri.EscapeDataString(tag)}/{text}",
					SizeBytes = 0L
				};
			}
		}
	}

	private async Task<string?> ResolveTagFromAtomAsync(string repoSlug, string? mirrorPrefix, CancellationToken ct)
	{
		string targetUrl = "https://github.com/" + repoSlug + "/releases.atom";
		foreach (string item in GitHubMirrorHelper.BuildDownloadCandidateUrls(targetUrl, mirrorPrefix))
		{
			try
			{
				string? text = ParseAtomLatestTag(await _client.GetStringAsync(item, ct).ConfigureAwait(continueOnCapturedContext: false));
				if (!string.IsNullOrWhiteSpace(text))
				{
					return text;
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch
			{
			}
		}
		return null;
	}

	private async Task<string?> ResolveTagFromLatestPageAsync(string repoSlug, string? mirrorPrefix, CancellationToken ct)
	{
		string targetUrl = "https://github.com/" + repoSlug + "/releases/latest";
		foreach (string item in GitHubMirrorHelper.BuildDownloadCandidateUrls(targetUrl, mirrorPrefix))
		{
			try
			{
				using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, item);
				using HttpResponseMessage httpResponseMessage = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (httpResponseMessage.IsSuccessStatusCode)
				{
					string input = httpResponseMessage.RequestMessage?.RequestUri?.AbsoluteUri ?? string.Empty;
					Match match = ReleaseLinkTagPattern.Match(input);
					if (match.Success)
					{
						return Uri.UnescapeDataString(match.Groups["tag"].Value);
					}
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch
			{
			}
		}
		return null;
	}

	private async Task<ComponentReleaseAsset?> ResolveAssetFromExpandedPageAsync(string repoSlug, string tag, ComponentSlot slot, string? mirrorPrefix, CancellationToken ct)
	{
		string targetUrl = "https://github.com/" + repoSlug + "/releases/expanded_assets/" + Uri.EscapeDataString(tag);
		foreach (string item in GitHubMirrorHelper.BuildDownloadCandidateUrls(targetUrl, mirrorPrefix))
		{
			try
			{
				ComponentReleaseAsset? componentReleaseAsset = PickPreferredAsset(slot, ParseExpandedAssetsHtml(await _client.GetStringAsync(item, ct).ConfigureAwait(continueOnCapturedContext: false), repoSlug));
				if (componentReleaseAsset != null)
				{
					return componentReleaseAsset;
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch
			{
			}
		}
		return null;
	}

	public static string? ParseAtomLatestTag(string atomXml)
	{
		if (string.IsNullOrWhiteSpace(atomXml))
		{
			return null;
		}
		XDocument xDocument = XDocument.Parse(atomXml);
		XNamespace xNamespace = xDocument.Root?.GetDefaultNamespace() ?? XNamespace.None;
		foreach (XElement item in xDocument.Descendants(xNamespace + "entry"))
		{
			string? text = (from link in item.Elements(xNamespace + "link")
				select ((string?)link.Attribute("href")) ?? string.Empty).FirstOrDefault((string href) => href.Contains("/releases/tag/", StringComparison.OrdinalIgnoreCase));
			if (text != null)
			{
				Match match = ReleaseLinkTagPattern.Match(text);
				if (match.Success)
				{
					return Uri.UnescapeDataString(match.Groups["tag"].Value);
				}
			}
		}
		return null;
	}

	public static List<ComponentReleaseAsset> ParseExpandedAssetsHtml(string html, string repoSlug)
	{
		List<ComponentReleaseAsset> list = new List<ComponentReleaseAsset>();
		if (string.IsNullOrWhiteSpace(html) || string.IsNullOrWhiteSpace(repoSlug))
		{
			return list;
		}
		string value = "/" + repoSlug.Trim('/') + "/releases/download/";
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (Match item in DownloadAnchorPattern.Matches(html))
		{
			string value2 = item.Groups["href"].Value;
			if (!value2.StartsWith(value, StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			string text = Uri.UnescapeDataString(Path.GetFileName(value2.Split('?')[0]));
			if (!string.IsNullOrWhiteSpace(text) && !ShouldSkipAsset(text))
			{
				string text2 = "https://github.com" + value2;
				if (hashSet.Add(text2))
				{
					list.Add(new ComponentReleaseAsset
					{
						Name = text,
						DownloadUrl = text2,
						SizeBytes = 0L
					});
				}
			}
		}
		return list;
	}

	private static bool ShouldSkipAsset(string name)
	{
		if (!name.Contains("source", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase))
		{
			return name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static ComponentReleaseAsset? PickAssetFromJson(ComponentSlot slot, JsonElement assets)
	{
		List<ComponentReleaseAsset> list = new List<ComponentReleaseAsset>();
		foreach (JsonElement item in assets.EnumerateArray())
		{
			string text = ReadTextProperty(item, "name") ?? string.Empty;
			string text2 = ReadTextProperty(item, "browser_download_url") ?? string.Empty;
			JsonElement value;
			long sizeBytes = (item.TryGetProperty("size", out value) ? value.GetInt64() : 0);
			if (!string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(text2) && !ShouldSkipAsset(text))
			{
				list.Add(new ComponentReleaseAsset
				{
					Name = text,
					DownloadUrl = text2,
					SizeBytes = sizeBytes,
					Digest = ReadTextProperty(item, "digest")
				});
			}
		}
		return PickPreferredAsset(slot, list);
	}

	private static ComponentReleaseAsset? PickPreferredAsset(ComponentSlot slot, List<ComponentReleaseAsset> candidates)
	{
		if (candidates.Count == 0)
		{
			return null;
		}
		return slot switch
		{
			ComponentSlot.OptiPatcher => FirstAssetWithSuffix(candidates, ".7z") ?? FirstAssetWithSuffix(candidates, ".zip") ?? FirstAssetWithSuffix(candidates, ".asi") ?? candidates[0], 
			ComponentSlot.MfgUnlocker => FirstAssetWithSuffix(candidates, ".zip", skipDebug: true) ?? FirstAssetWithSuffix(candidates, ".7z", skipDebug: true) ?? FirstAssetWithSuffix(candidates, ".asi") ?? FirstAssetWithSuffix(candidates, ".dll") ?? candidates[0], 
			_ => FirstAssetWithSuffix(candidates, ".7z", skipDebug: true) ?? FirstAssetWithSuffix(candidates, ".zip", skipDebug: true) ?? candidates[0], 
		};
	}

	private static ComponentReleaseAsset? FirstAssetWithSuffix(IEnumerable<ComponentReleaseAsset> candidates, string suffix, bool skipDebug = false)
	{
		string suffix2 = suffix;
		return candidates.FirstOrDefault((ComponentReleaseAsset asset) => asset.Name.EndsWith(suffix2, StringComparison.OrdinalIgnoreCase) && (!skipDebug || !asset.Name.Contains("debug", StringComparison.OrdinalIgnoreCase)));
	}
}
