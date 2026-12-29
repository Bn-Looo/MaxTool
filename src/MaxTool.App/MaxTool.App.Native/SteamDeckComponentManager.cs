using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.App.Native;

internal sealed class SteamDeckComponentManager
{
	public const string PinnedVersion = "v2.4.5";

	private const string PinnedAsset = "HIDMaestro-v2.4.5.zip";

	private const long PinnedBytes = 30504303L;

	private const string PinnedSha256 = "2841509473687f247d3b85dfd4664975562ac0a6cb7463d01d7ce66ebdb12d12";

	private const string PinnedGitHubUrl = "https://github.com/hifihedgehog/HIDMaestro/releases/download/v2.4.5/HIDMaestro-v2.4.5.zip";

	private static readonly string[] MirrorPrefixes = new string[4] { "https://gh-proxy.com/", "https://ghproxy.net/", "https://ghfast.top/", "" };

	private static readonly HttpClient Http = new HttpClient
	{
		Timeout = TimeSpan.FromMinutes(3.0)
	};

	private readonly object _gate = new object();

	private readonly Action? _onChanged;

	private bool _busy;

	private int _progress;

	private string _operationText = string.Empty;

	private string _lastError = string.Empty;

	private bool _rebootRecommended;

	private long _statusCacheTick;

	private SteamDeckComponentStatusDto? _cachedStatus;

	public string ComponentDir { get; }

	public string HostDllPath { get; }

	public string DotNetLocalDir => Path.Combine(ComponentDir, "dotnet");

	private string ManifestPath => Path.Combine(ComponentDir, "manifest.json");

	private string UninstallExePath => Path.Combine(ComponentDir, "HIDMaestroUninstall.exe");

	public bool IsHostAvailable => File.Exists(HostDllPath);

	public SteamDeckComponentManager(Action? onChanged = null)
	{
		_onChanged = onChanged;
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		ComponentDir = Path.Combine(folderPath, "MaxTool", "components", "SteamDeck");
		HostDllPath = Path.Combine(AppContext.BaseDirectory, "tools", "SteamDeckHost", "MaxTool.SteamDeckHost.dll");
	}

	public bool IsComponentInstalled()
	{
		if (File.Exists(Path.Combine(ComponentDir, "HIDMaestro.Core.dll")))
		{
			return File.Exists(UninstallExePath);
		}
		return false;
	}

	public bool IsDriverReady()
	{
		if (!IsComponentInstalled())
		{
			return false;
		}
		try
		{
			if (File.Exists(ManifestPath))
			{
				using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(ManifestPath));
				if (jsonDocument.RootElement.TryGetProperty("driverReady", out var value) && value.ValueKind == JsonValueKind.True)
				{
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	public string? FindDotNet10Exe()
	{
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
		string text = Path.Combine(folderPath, "dotnet", "dotnet.exe");
		string sharedDir = Path.Combine(folderPath, "dotnet", "shared", "Microsoft.NETCore.App");
		if (File.Exists(text) && HasMajorVersionDir(sharedDir, "10."))
		{
			return text;
		}
		string text2 = Path.Combine(DotNetLocalDir, "dotnet.exe");
		string sharedDir2 = Path.Combine(DotNetLocalDir, "shared", "Microsoft.NETCore.App");
		if (File.Exists(text2) && HasMajorVersionDir(sharedDir2, "10."))
		{
			return text2;
		}
		return null;
	}

	public string? FindDotNet10Version()
	{
		string? latestMajorVersionName = GetLatestMajorVersionName(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.NETCore.App"), "10.");
		if (latestMajorVersionName != null)
		{
			return latestMajorVersionName;
		}
		return GetLatestMajorVersionName(Path.Combine(DotNetLocalDir, "shared", "Microsoft.NETCore.App"), "10.");
	}

	private static bool HasMajorVersionDir(string sharedDir, string prefix)
	{
		return GetLatestMajorVersionName(sharedDir, prefix) != null;
	}

	private static string? GetLatestMajorVersionName(string sharedDir, string prefix)
	{
		if (!Directory.Exists(sharedDir))
		{
			return null;
		}
		try
		{
			return (from n in Directory.EnumerateDirectories(sharedDir, prefix + "*").Select(Path.GetFileName)
				where !string.IsNullOrWhiteSpace(n)
				orderby n descending
				select n).FirstOrDefault();
		}
		catch
		{
			return null;
		}
	}

	public SteamDeckComponentStatusDto GetStatus()
	{
		long tickCount = Environment.TickCount64;
		lock (_gate)
		{
			if (!_busy && _cachedStatus != null && tickCount - _statusCacheTick < 5000)
			{
				return new SteamDeckComponentStatusDto
				{
					Installed = _cachedStatus.Installed,
					DriverReady = _cachedStatus.DriverReady,
					DotNet10Ready = _cachedStatus.DotNet10Ready,
					Version = _cachedStatus.Version,
					InstallDir = _cachedStatus.InstallDir,
					Busy = _busy,
					Progress = _progress,
					OperationText = _operationText,
					LastError = _lastError,
					HostAvailable = _cachedStatus.HostAvailable,
					RebootRecommended = _rebootRecommended
				};
			}
		}
		bool flag = IsComponentInstalled();
		bool dotNet10Ready = FindDotNet10Exe() != null;
		string text = string.Empty;
		if (flag)
		{
			try
			{
				if (File.Exists(ManifestPath))
				{
					using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(ManifestPath));
					if (jsonDocument.RootElement.TryGetProperty("version", out var value))
					{
						text = value.GetString() ?? "v2.4.2";
					}
				}
			}
			catch
			{
				text = "v2.4.2";
			}
			if (string.IsNullOrEmpty(text))
			{
				text = "v2.4.2";
			}
		}
		bool driverReady = IsDriverReady();
		bool isHostAvailable = IsHostAvailable;
		lock (_gate)
		{
			SteamDeckComponentStatusDto steamDeckComponentStatusDto = new SteamDeckComponentStatusDto
			{
				Installed = flag,
				DriverReady = driverReady,
				DotNet10Ready = dotNet10Ready,
				Version = text,
				InstallDir = ComponentDir,
				Busy = _busy,
				Progress = _progress,
				OperationText = _operationText,
				LastError = _lastError,
				HostAvailable = isHostAvailable,
				RebootRecommended = _rebootRecommended
			};
			if (!_busy)
			{
				_cachedStatus = steamDeckComponentStatusDto;
				_statusCacheTick = tickCount;
			}
			return steamDeckComponentStatusDto;
		}
	}

	private void SetProgress(bool busy, int progress, string text, string? error = null)
	{
		lock (_gate)
		{
			_busy = busy;
			_progress = Math.Clamp(progress, 0, 100);
			_operationText = text;
			if (error != null)
			{
				_lastError = error;
			}
		}
		_onChanged?.Invoke();
	}

	public async Task<(bool Ok, string Message)> InstallAsync(CancellationToken ct = default(CancellationToken))
	{
		lock (_gate)
		{
			if (_busy)
			{
				return (Ok: false, Message: "组件操作正在进行中，请稍候");
			}
			_busy = true;
			_progress = 2;
			_operationText = "准备下载 Steam Deck 虚拟手柄组件…";
			_lastError = string.Empty;
			_rebootRecommended = false;
			_statusCacheTick = 0L;
			_cachedStatus = null;
		}
		_onChanged?.Invoke();
		try
		{
			if (!IsHostAvailable)
			{
				throw new FileNotFoundException("主程序缺少独立宿主工具 tools\\SteamDeckHost\\MaxTool.SteamDeckHost.dll");
			}
			Directory.CreateDirectory(ComponentDir);
			if (!IsComponentInstalled())
			{
				string tmpZip = Path.Combine(Path.GetTempPath(), "maxtool-" + PinnedAsset);
				try
				{
					await DownloadWithMirrorsAsync(PinnedGitHubUrl, PinnedBytes, PinnedSha256, tmpZip, ct).ConfigureAwait(continueOnCapturedContext: false);
					SetProgress(busy: true, 55, "校验通过，正在解压组件…");
					ExtractRequiredEntries(tmpZip, ComponentDir);
					WriteManifest(driverReady: false);
				}
				finally
				{
					try
					{
						if (File.Exists(tmpZip))
						{
							File.Delete(tmpZip);
						}
					}
					catch
					{
					}
				}
			}
			string? text = FindDotNet10Exe();
			if (text == null)
			{
				SetProgress(busy: true, 62, "未检测到 .NET 10 运行时，正在自动获取便携运行时…");
				await InstallPortableDotNet10Async(ct).ConfigureAwait(continueOnCapturedContext: false);
				text = FindDotNet10Exe() ?? throw new InvalidOperationException("便携 .NET 10 运行时解压后仍不可用");
			}
			SetProgress(busy: true, 80, "正在注册 Steam Deck 虚拟驱动（UMDF2 + USB/IP）…");
			var (num, stdout, text2) = await RunHostInstallAsync(text, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (num != 0)
			{
				string text3 = ExtractJsonError(stdout);
				if (string.IsNullOrWhiteSpace(text3))
				{
					text3 = (string.IsNullOrWhiteSpace(text2) ? $"驱动安装退出码 {num}" : text2.Trim());
				}
				throw new InvalidOperationException(text3);
			}
			WriteManifest(driverReady: true);
			SetProgress(busy: false, 100, "Steam Deck 虚拟手柄组件已就绪", string.Empty);
			return (Ok: true, Message: "Steam Deck 虚拟手柄驱动与组件已安装就绪，可切至「Steam Deck」身份使用。");
		}
		catch (Exception ex)
		{
			string message = ex.GetBaseException().Message;
			SetProgress(busy: false, 0, "安装未完成", message);
			return (Ok: false, Message: "安装 Steam Deck 组件失败：" + message);
		}
	}

	public async Task<(bool Ok, string Message, bool RebootRequired)> UninstallAsync(Action? stopBridgeFirst = null, CancellationToken ct = default(CancellationToken))
	{
		lock (_gate)
		{
			if (_busy)
			{
				return (Ok: false, Message: "组件操作正在进行中，请稍候", RebootRequired: false);
			}
			_busy = true;
			_progress = 10;
			_operationText = "正在断开虚拟手柄并清理驱动与证书…";
			_lastError = string.Empty;
			_statusCacheTick = 0L;
			_cachedStatus = null;
		}
		_onChanged?.Invoke();
		try
		{
			stopBridgeFirst?.Invoke();
			await Task.Delay(300, ct).ConfigureAwait(continueOnCapturedContext: false);
			bool rebootNeeded = false;
			bool uninstallerVerified = false;
			if (File.Exists(UninstallExePath))
			{
				ProcessStartInfo startInfo = new ProcessStartInfo
				{
					FileName = UninstallExePath,
					Arguments = "--yes --include-usbip --json",
					UseShellExecute = false,
					CreateNoWindow = true,
					RedirectStandardOutput = true,
					RedirectStandardError = true
				};
				using Process proc = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 HIDMaestroUninstall.exe");
				string outText = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				string errText = await proc.StandardError.ReadToEndAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				await proc.WaitForExitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				if (proc.ExitCode == 3)
				{
					rebootNeeded = true;
					uninstallerVerified = true;
				}
				else
				{
					if (proc.ExitCode == 2)
					{
						throw new InvalidOperationException("卸载被占用：电脑上仍有其他使用 HIDMaestro 的程序正在运行，请先关闭后再试。");
					}
					if (proc.ExitCode != 0)
					{
						string value = (string.IsNullOrWhiteSpace(errText) ? outText.Trim() : errText.Trim());
						throw new InvalidOperationException($"卸载器返回异常码 {proc.ExitCode}：{value}");
					}
					uninstallerVerified = true;
				}
			}
			SetProgress(busy: true, 85, "正在清理外部组件目录…");
			try
			{
				if (Directory.Exists(ComponentDir))
				{
					Directory.Delete(ComponentDir, recursive: true);
				}
			}
			catch
			{
				rebootNeeded = true;
			}
			lock (_gate)
			{
				_rebootRecommended = rebootNeeded;
			}
			string text = (!uninstallerVerified
				? "已清理本地外部组件目录；但未找到 HIDMaestroUninstall.exe，系统驱动与本地证书状态待核验，请确认设备管理器驱动状态。"
				: (rebootNeeded ? "已卸载 Steam Deck 虚拟驱动与本地证书，部分系统文件将在下次重启后彻底清除。" : "已彻底卸载 Steam Deck 虚拟驱动、本地自签证书与外部组件文件。"));
			SetProgress(busy: false, 100, text, string.Empty);
			return (Ok: uninstallerVerified, Message: text, RebootRequired: rebootNeeded);
		}
		catch (Exception ex)
		{
			string message = ex.GetBaseException().Message;
			SetProgress(busy: false, 0, "卸载失败", message);
			return (Ok: false, Message: message, RebootRequired: false);
		}
	}

	private async Task DownloadWithMirrorsAsync(string githubUrl, long expectedBytes, string expectedSha256, string destPath, CancellationToken ct)
	{
		List<string> errors = new List<string>();
		string[] mirrorPrefixes = MirrorPrefixes;
		string[] array = mirrorPrefixes;
		foreach (string text in array)
		{
			string requestUri = text + githubUrl;
			string sourceName = (string.IsNullOrEmpty(text) ? "GitHub 直连" : new Uri(text).Host);
			try
			{
				SetProgress(busy: true, 5, $"正在通过 {sourceName} 下载 {"HIDMaestro-v2.4.2.zip"}…");
				using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, requestUri);
				req.Headers.UserAgent.ParseAdd("MaxTool/0.7.2");
				using HttpResponseMessage resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
				if (!resp.IsSuccessStatusCode)
				{
					errors.Add($"{sourceName}: HTTP {resp.StatusCode}");
					continue;
				}
				long total = resp.Content.Headers.ContentLength.GetValueOrDefault(expectedBytes);
				Stream remote = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
				try
				{
					FileStream local = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
					try
					{
						byte[] buf = new byte[81920];
						long readTotal = 0L;
						int lastPct = 5;
						while (true)
						{
							int num;
							int i = (num = await remote.ReadAsync(buf, ct).ConfigureAwait(continueOnCapturedContext: false));
							if (num <= 0)
							{
								break;
							}
							await local.WriteAsync(buf.AsMemory(0, i), ct).ConfigureAwait(continueOnCapturedContext: false);
							readTotal += i;
							int num2 = ((total > 0) ? (5 + (int)Math.Min(48L, readTotal * 48 / total)) : 20);
							if (num2 >= lastPct + 4)
							{
								lastPct = num2;
								SetProgress(busy: true, num2, $"正在通过 {sourceName} 下载 ({(double)readTotal / 1048576.0:0.0}/{(double)Math.Max(1L, total) / 1048576.0:0.0} MB)…");
							}
						}
					}
					finally
					{
						if (local != null)
						{
							await local.DisposeAsync();
						}
					}
				}
				finally
				{
					if (remote != null)
					{
						await remote.DisposeAsync();
					}
				}
				if (!string.Equals(ComputeSha256(destPath), expectedSha256, StringComparison.OrdinalIgnoreCase))
				{
					errors.Add(sourceName + ": SHA-256 不匹配");
					try
					{
						File.Delete(destPath);
					}
					catch
					{
					}
					continue;
				}
				return;
			}
			catch (Exception ex) when (!(ex is OperationCanceledException) || !ct.IsCancellationRequested)
			{
				errors.Add(sourceName + ": " + ex.Message);
				try
				{
					if (File.Exists(destPath))
					{
						File.Delete(destPath);
					}
				}
				catch
				{
				}
			}
		}
		throw new InvalidOperationException("全部下载线路均失败：" + string.Join("；", errors));
	}

	private static void ExtractRequiredEntries(string zipPath, string targetDir)
	{
		using ZipArchive zipArchive = ZipFile.OpenRead(zipPath);
		Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["HIDMaestro.Core.dll"] = "HIDMaestro.Core.dll",
			["HIDMaestroTest/Microsoft.Windows.SDK.NET.dll"] = "Microsoft.Windows.SDK.NET.dll",
			["HIDMaestroTest/WinRT.Runtime.dll"] = "WinRT.Runtime.dll",
			["HIDMaestroUninstall/HIDMaestroUninstall.exe"] = "HIDMaestroUninstall.exe",
			["LICENSE"] = "LICENSE",
			["THIRD-PARTY-NOTICES.txt"] = "THIRD-PARTY-NOTICES.txt"
		};
		foreach (ZipArchiveEntry entry in zipArchive.Entries)
		{
			string key = entry.FullName.Replace('\\', '/');
			if (dictionary.TryGetValue(key, out var value))
			{
				string destinationFileName = Path.Combine(targetDir, value);
				entry.ExtractToFile(destinationFileName, overwrite: true);
			}
		}
		if (!File.Exists(Path.Combine(targetDir, "HIDMaestro.Core.dll")) || !File.Exists(Path.Combine(targetDir, "HIDMaestroUninstall.exe")))
		{
			throw new InvalidDataException("官方压缩包缺少必要文件（HIDMaestro.Core.dll 或 HIDMaestroUninstall.exe）");
		}
	}

	private async Task InstallPortableDotNet10Async(CancellationToken ct)
	{
		string tmpZip = Path.Combine(Path.GetTempPath(), $"maxtool-dotnet10-runtime-{Guid.NewGuid():N}.zip");
		string stageDir = DotNetLocalDir + ".staging-" + Guid.NewGuid().ToString("N");
		string oldDir = DotNetLocalDir + ".old-" + Guid.NewGuid().ToString("N");
		try
		{
			using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, "https://dotnetcli.azureedge.net/dotnet/Runtime/10.0/latest.version");
			string text = (await Http.SendAsync(req, ct).ConfigureAwait(continueOnCapturedContext: false)).Content.ReadAsStringAsync(ct).GetAwaiter().GetResult()
				.Trim();
			if (!System.Text.RegularExpressions.Regex.IsMatch(text, @"^10\.\d+\.\d+(?:-[A-Za-z0-9.-]+)?$"))
			{
				throw new InvalidOperationException("无法获取合法的 .NET 10 运行时版本号：" + text);
			}
			string requestUri = $"https://dotnetcli.azureedge.net/dotnet/Runtime/{text}/dotnet-runtime-{text}-win-x64.zip";
			using HttpRequestMessage dlReq = new HttpRequestMessage(HttpMethod.Get, requestUri);
			using HttpResponseMessage resp = await Http.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(continueOnCapturedContext: false);
			resp.EnsureSuccessStatusCode();
			long expectedLen = resp.Content.Headers.ContentLength ?? -1L;
			long received = 0L;
			await using (Stream s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(continueOnCapturedContext: false))
			await using (FileStream fs = new FileStream(tmpZip, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
			{
				byte[] buf = new byte[81920];
				using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
				while (true)
				{
					idle.CancelAfter(TimeSpan.FromSeconds(45));
					int n;
					try { n = await s.ReadAsync(buf, idle.Token).ConfigureAwait(continueOnCapturedContext: false); }
					catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(".NET 10 运行时下载长时间无进度"); }
					finally { idle.CancelAfter(Timeout.Infinite); }
					if (n <= 0) break;
					await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(continueOnCapturedContext: false);
					received += n;
				}
			}
			if (received <= 0 || (expectedLen > 0 && received != expectedLen))
			{
				throw new IOException(".NET 10 运行时下载不完整");
			}
			Directory.CreateDirectory(stageDir);
			string stageFull = Path.GetFullPath(stageDir) + Path.DirectorySeparatorChar;
			using (ZipArchive za = ZipFile.OpenRead(tmpZip))
			{
				foreach (ZipArchiveEntry entry in za.Entries)
				{
					string dest = Path.GetFullPath(Path.Combine(stageDir, entry.FullName));
					if (!dest.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase))
					{
						throw new InvalidDataException("压缩包存在越界路径：" + entry.FullName);
					}
					if (string.IsNullOrEmpty(entry.Name))
					{
						Directory.CreateDirectory(dest);
					}
					else
					{
						string? parent = Path.GetDirectoryName(dest);
						if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
						entry.ExtractToFile(dest, overwrite: true);
					}
				}
			}
			if (!File.Exists(Path.Combine(stageDir, "dotnet.exe")))
			{
				throw new InvalidDataException("解压后的便携 .NET 10 缺少 dotnet.exe");
			}
			bool hadOld = Directory.Exists(DotNetLocalDir);
			if (hadOld) Directory.Move(DotNetLocalDir, oldDir);
			try
			{
				Directory.Move(stageDir, DotNetLocalDir);
				if (hadOld) try { Directory.Delete(oldDir, recursive: true); } catch { }
			}
			catch
			{
				if (hadOld && Directory.Exists(oldDir) && !Directory.Exists(DotNetLocalDir))
				{
					try { Directory.Move(oldDir, DotNetLocalDir); } catch { }
				}
				throw;
			}
		}
		finally
		{
			try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
			try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, recursive: true); } catch { }
		}
	}

	private async Task<(int ExitCode, string StdOut, string StdErr)> RunHostInstallAsync(string dotnetExe, CancellationToken ct)
	{
		string value = FindDotNet10Version() ?? "10.0.0";
		ProcessStartInfo processStartInfo = new ProcessStartInfo
		{
			FileName = dotnetExe,
			Arguments = $"--fx-version {value} \"{HostDllPath}\" --install-driver --comp-dir \"{ComponentDir}\"",
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		processStartInfo.Environment["DOTNET_ROLL_FORWARD"] = "Major";
		using Process proc = Process.Start(processStartInfo) ?? throw new InvalidOperationException("无法启动外部 SteamDeckHost 进程");
		string stdout = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		string stderr = await proc.StandardError.ReadToEndAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		await proc.WaitForExitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		return (ExitCode: proc.ExitCode, StdOut: stdout, StdErr: stderr);
	}

	private void WriteManifest(bool driverReady)
	{
		var value = new
		{
			version = "v2.4.2",
			asset = "HIDMaestro-v2.4.2.zip",
			sha256 = "3ad70c8e93a8984eb340faab3cbc72549432971cb8677b9c5eae5faa51a15f36",
			driverReady = driverReady,
			updatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
		};
		File.WriteAllText(ManifestPath, JsonSerializer.Serialize(value, new JsonSerializerOptions
		{
			WriteIndented = true
		}));
	}

	private static string ExtractJsonError(string stdout)
	{
		if (string.IsNullOrWhiteSpace(stdout))
		{
			return string.Empty;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(stdout.Trim());
			if (jsonDocument.RootElement.TryGetProperty("error", out var value))
			{
				return value.GetString() ?? string.Empty;
			}
		}
		catch
		{
		}
		return stdout.Trim();
	}

	private static string ComputeSha256(string path)
	{
		using FileStream source = File.OpenRead(path);
		return Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();
	}
}
