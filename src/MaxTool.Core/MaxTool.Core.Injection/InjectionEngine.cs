using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Analysis;
using MaxTool.Core.Components;
using MaxTool.Core.Config;
using MaxTool.Core.Models;

namespace MaxTool.Core.Injection;

public sealed class InjectionEngine
{
	public sealed class OptiScalerLogSummary
	{
		public bool HasLog { get; init; }

		public string LoadedUpscaler { get; init; } = string.Empty;


		public string LoadedFrameGen { get; init; } = string.Empty;


		public string LastWriteTime { get; init; } = string.Empty;


		public string ErrorHint { get; init; } = string.Empty;


		public bool FgInitErrorDetected { get; init; }

		public string SummaryText { get; init; } = string.Empty;

	}

	public sealed class ExternalOptiScalerInfo
	{
		public string ProxyDllName { get; init; } = string.Empty;


		public string? OptiScalerVersion { get; init; }

		public bool HasOptiPatcher { get; init; }

		public bool HasFakenvapi { get; init; }

		public bool HasIni { get; init; }

		public List<string> DetectedProxyFiles { get; init; } = new List<string>();

	}

	internal sealed class FileRecoveryScope : IDisposable
	{
		private readonly string _root;

		private readonly string _folder;

		private readonly Dictionary<string, string?> _saved = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

		private readonly FileStream _lease;

		private bool _committed;

		public FileRecoveryScope(string root)
		{
			ReadOnlySpan<char> readOnlySpan = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
			char reference = Path.DirectorySeparatorChar;
			_root = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
			_folder = Path.Combine(_root, ".maxtool_backup", "recovery");
			Directory.CreateDirectory(_folder);
			_lease = new FileStream(Path.Combine(_folder, "busy"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
			if (File.Exists(Path.Combine(_folder, "files.json")))
			{
				_lease.Dispose();
				throw new IOException("上次操作中断，请先核对恢复记录：" + _folder);
			}
		}

		public void Remember(string path)
		{
			path = Path.GetFullPath(path);
			if (!path.StartsWith(_root, StringComparison.OrdinalIgnoreCase))
			{
				throw new IOException("文件不在游戏目录内，已停止。");
			}
			if (!_saved.ContainsKey(path))
			{
				string? text = null;
				if (File.Exists(path))
				{
					text = Path.Combine(_folder, Guid.NewGuid().ToString("N"));
					File.Copy(path, text);
				}
				_saved.Add(path, text);
				AtomicRecord(Path.Combine(_folder, "files.json"), JsonSerializer.Serialize(_saved));
			}
		}

		public void Commit()
		{
			File.Delete(Path.Combine(_folder, "files.json"));
			_committed = true;
		}

		public void Dispose()
		{
			try
			{
				if (!_committed)
				{
					List<Exception> list = new List<Exception>();
					foreach (var (text3, text4) in _saved.Reverse())
					{
						try
						{
							if (text4 == null)
							{
								File.Delete(text3);
							}
							else if (!File.Exists(text3) || ComputeSha256(text4) != ComputeSha256(text3))
							{
								File.Copy(text4, text3, overwrite: true);
							}
						}
						catch (Exception item)
						{
							list.Add(item);
						}
					}
					if (list.Count != 0)
					{
						throw new AggregateException("有文件未恢复，备份保留在 " + _folder, list);
					}
					Commit();
				}
				foreach (string? value in _saved.Values)
				{
					if (value != null)
					{
						EraseQuietly(value);
					}
				}
			}
			finally
			{
				_lease.Dispose();
			}
		}
	}

	private sealed class RestoreComponentChange
	{
		public string Target { get; }

		public string? Before { get; }

		public string? Backup { get; }

		public string? After { get; }

		public string? Stage { get; set; }

		public string? Undo { get; set; }

		public bool OriginalMoved { get; set; }

		public bool WroteReplacement { get; set; }

		public RestoreComponentChange(string target, string? before, string? backup, string? after)
		{
			Target = target;
			Before = before;
			Backup = backup;
			After = after;
		}
	}

	public static readonly string[] AutoProxyPriority = new string[5] { "dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "winhttp.dll" };

	public static readonly string[] SupportedProxyNames = new string[8] { "auto", "dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "d3d12.dll", "wininet.dll", "winhttp.dll" };

	private const string BackupFolderName = ".maxtool_backup";

	private const string OldBackupFolderName = ".handheldopti_backup";

	private const string ManifestFileName = "pendingManifest.json";

	private const string MainIniName = "OptiScaler.ini";

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		WriteIndented = true
	};

	private static readonly HashSet<string> SkipCompanionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OptiScaler.dll", "nvngx.dll", "OptiScaler.ini", "fakenvapi.dll", "fakenvapi.ini" };

	private static readonly string[] StalePatcherPaths = new string[2]
	{
		Path.Combine("plugins", "OptiPatcher.asi"),
		Path.Combine("OptiScaler", "plugins", "OptiPatcher.asi")
	};

	private static readonly string[] StaleMfgLocations = new string[2]
	{
		Path.Combine("plugins", "MFGUnlocker.asi"),
		Path.Combine("OptiScaler", "plugins", "MFGUnlocker.asi")
	};

	private static readonly string[] StaleFakeNvapiFiles = new string[2] { "fakenvapi.dll", "fakenvapi.ini" };

	private readonly ComponentManager _components;

	private readonly string _indexPath;

	private readonly object _indexGate = new object();

	private readonly Func<int> _vramProbe;

	private static readonly string[] ExternalProxyCandidates = new string[9] { "dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "d3d12.dll", "wininet.dll", "winhttp.dll", "OptiScaler.dll", "nvngx.dll" };

	private static readonly HashSet<string> MutableOpConfigFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "OptiScaler.ini", "fakenvapi.ini", "OptiScaler.log", "fakenvapi.log", "dlssg_to_fsr3.log" };

	private static readonly HashSet<string> KnownOpCompanionFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "fakenvapi.dll", "OptiPatcher.asi", "MFGUnlocker.asi", "MFGUnlocker.dll" };



	private readonly object _restoreComponentsGate = new object();

	public InjectionEngine(ComponentManager components, string? appDataRoot = null, Func<int>? dedicatedVramMbProvider = null)
	{
		_components = components;
		string path = MaxToolPaths.ResolveAppDataRoot(appDataRoot);
		_indexPath = Path.Combine(path, "injected_index.json");
		_vramProbe = dedicatedVramMbProvider ?? new Func<int>(DxgiVramDetector.TryDetectDedicatedVramMb);
	}

	public Task<InjectionResult> InjectAsync(GameEntry game, OptiScalerConfig config, string activeOptiScalerSlot, string presetId, bool allowAntiCheatOverride = false, CancellationToken ct = default(CancellationToken))
	{
		GameEntry game2 = game;
		OptiScalerConfig config2 = config;
		string activeOptiScalerSlot2 = activeOptiScalerSlot;
		string presetId2 = presetId;
		return Task.Run(() => RunInjectionPass(game2, config2, activeOptiScalerSlot2, presetId2, allowAntiCheatOverride, ct), ct);
	}

	private InjectionResult RunInjectionPass(GameEntry game, OptiScalerConfig config, string activeOptiScalerSlot, string presetId, bool allowAntiCheatOverride, CancellationToken ct)
	{
		ct.ThrowIfCancellationRequested();
		string gameDir = (string.IsNullOrWhiteSpace(game.TargetRenderDirectory) ? game.InstallDirectory : game.TargetRenderDirectory);
		if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
		{
			return Fail("目标游戏渲染目录不存在: " + gameDir);
		}
		if (!string.IsNullOrWhiteSpace(game.InstallDirectory) && !ExecutableResolver.IsPathSafelyInsideRoot(game.InstallDirectory, gameDir))
		{
			return Fail("目标渲染目录不属于当前游戏安装目录或包含链接，已拒绝注入，请重新核实游戏目录。");
		}
		if (!game.IsWritable)
		{
			return Fail("目标目录没有写入权限（可能是受保护的 Xbox/WindowsApps 目录），请尝试将其设为非受保护盘符目录。");
		}
		if (game.AntiCheat.HasAntiCheat && !allowAntiCheatOverride)
		{
			return Fail($"安全拦截：{game.Title} 检测到反作弊系统（{string.Join(", ", game.AntiCheat.DetectedSystems)}），为防止封号已阻止注入。");
		}
		if (game.Architecture == PeArchitecture.X86)
		{
			return Fail(game.Title + " 为 32 位 (x86) 程序，OptiScaler 仅支持 64 位 (x64) 游戏。");
		}
		string? text17 = _components.ResolveActiveOptiScalerRoot(activeOptiScalerSlot);
		if (text17 == null)
		{
			return Fail("尚未下载或导入 OptiScaler 核心组件，请先前往「设置 → 组件与许可」安装 OptiScaler。");
		}
		string? text18 = LocateCoreBinary(text17);
		if (text18 == null)
		{
			return Fail("组件目录 " + text17 + " 中未找到 OptiScaler.dll 或 nvngx.dll，请重新下载或导入完整组件包。");
		}
		string selectedBackup = PickBackupFolder(gameDir);
		InjectionManifest? injectionManifest = ReadManifest(gameDir);
		if ((File.Exists(Path.Combine(selectedBackup, ManifestFileName)) || (Directory.Exists(Path.Combine(gameDir, OldBackupFolderName)) && !LegacyMigrationRecorded(gameDir))) &&
			(injectionManifest == null || !string.Equals(injectionManifest.GameId, game.Id, StringComparison.OrdinalIgnoreCase)))
			return Fail("备份清单无法确认属于当前游戏，未修改文件。");
		bool takingOverExternalOp = injectionManifest == null && DetectExternalOptiScaler(gameDir) != null;
		HashSet<string> hashSet = injectionManifest?.CreatedFiles.ToHashSet<string>(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<string> list = new List<string>();
		var (text19, flag, text20) = ChooseProxyDll(gameDir, config.ProxyDllName, injectionManifest?.ProxyDllName, hashSet);
		if (!string.IsNullOrWhiteSpace(text20))
		{
			list.Add(text20);
		}
		FileRecoveryScope changes = new FileRecoveryScope(gameDir);
		string originalsDir;
		InjectionManifest pendingManifest;
		HashSet<string> trackedCreated;
		HashSet<string> backedUpPaths;
		try
		{
			if (injectionManifest != null && !string.Equals(injectionManifest.ProxyDllName, text19, StringComparison.OrdinalIgnoreCase) && hashSet.Contains(injectionManifest.ProxyDllName))
			{
				changes.Remember(Path.Combine(gameDir, injectionManifest.ProxyDllName));
				File.Delete(Path.Combine(gameDir, injectionManifest.ProxyDllName));
				hashSet.Remove(injectionManifest.ProxyDllName);
			}
			string text21 = Path.Combine(gameDir, ".maxtool_backup");
			originalsDir = Path.Combine(text21, "originals");
			Directory.CreateDirectory(originalsDir);
			if (injectionManifest != null && !string.Equals(selectedBackup, text21, StringComparison.OrdinalIgnoreCase))
				{
				CopyOwnedLegacyOriginals(gameDir, game.Id, selectedBackup, originalsDir, injectionManifest, changes.Remember);
				string receipt = Path.Combine(text21, "legacy-migrated.sha256");
				changes.Remember(receipt);
				AtomicRecord(receipt, ComputeSha256(Path.Combine(selectedBackup, ManifestFileName)));
			}
			pendingManifest = new InjectionManifest
			{
				GameId = game.Id,
				GameTitle = game.Title,
				TargetRenderDirectory = gameDir,
				ProxyDllName = text19,
				PresetId = presetId,
				OptiScalerVersion = ReadSlotVersion(activeOptiScalerSlot),
				InjectedAtUtc = DateTimeOffset.UtcNow,
				AppliedConfig = config.Clone(),
				BackedUpFiles = (injectionManifest?.BackedUpFiles.ToList() ?? new List<BackedUpOriginalFile>()),
				CreatedFileSha256 = new Dictionary<string, string>(injectionManifest?.CreatedFileSha256 ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase)
			};
			trackedCreated = new HashSet<string>(hashSet, StringComparer.OrdinalIgnoreCase);
			backedUpPaths = new HashSet<string>(pendingManifest.BackedUpFiles.Select((BackedUpOriginalFile b) => b.RelativePath), StringComparer.OrdinalIgnoreCase);
			StagePayloadFile(text18, text19);
			foreach (string item3 in Directory.EnumerateFiles(text17, "*", SearchOption.AllDirectories))
			{
				ct.ThrowIfCancellationRequested();
				string relativePath = Path.GetRelativePath(text17, item3);
				string fileName = Path.GetFileName(item3);
				bool flag2;
				switch (Path.GetExtension(fileName).ToLowerInvariant())
				{
				case ".bat":
				case ".sh":
				case ".md":
				case ".txt":
				case ".ps1":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				if (!flag2)
				{
					ReadOnlySpan<char> readOnlySpan = "Licenses";
					char reference = Path.DirectorySeparatorChar;
					if (!relativePath.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase) && !relativePath.StartsWith("Licenses/", StringComparison.OrdinalIgnoreCase) && !fileName.StartsWith("!! README", StringComparison.OrdinalIgnoreCase) && !string.Equals(item3, text18, StringComparison.OrdinalIgnoreCase) && !SkipCompanionNames.Contains(fileName))
					{
						StagePayloadFile(item3, relativePath);
					}
				}
			}
			bool num = Directory.Exists(Path.Combine(text17, "OptiScaler"));
			string path2 = (num ? Path.Combine("OptiScaler", "plugins") : "plugins");
			string path3 = (num ? "plugins" : Path.Combine("OptiScaler", "plugins"));
			OptiScalerConfig optiScalerConfig = config.Clone();
			if (optiScalerConfig.EnableOptiPatcher)
			{
				string? text23 = _components.ResolveOptiPatcherAsiPath();
				if (text23 != null)
				{
					string fileName2 = Path.GetFileName(text23);
					StagePayloadFile(text23, Path.Combine(path2, fileName2));
					RetractManagedFile(Path.Combine(path3, fileName2));
					pendingManifest.HasOptiPatcher = true;
				}
				else
				{
					list.Add("未安装 OptiPatcher 组件，已跳过部署 OptiPatcher.asi。");
				}
			}
			else
			{
				string[] stalePatcherPaths = StalePatcherPaths;
				foreach (string text24 in stalePatcherPaths)
				{
					RetractManagedFile(text24);
				}
			}
			bool num2 = string.Equals(optiScalerConfig.FgType, "xefg", StringComparison.OrdinalIgnoreCase) && (PresetCatalog.NormalizeXeFgMultiplier(optiScalerConfig.XeFgMultiplier) > 2 || optiScalerConfig.XeFgDynamicMfg);
			bool flag3 = false;
			if (num2)
			{
				string? text25 = _components.ResolveMfgUnlockerBinaryPath();
				if (text25 != null)
				{
					StagePayloadFile(text25, Path.Combine(path2, "MFGUnlocker.asi"));
					RetractManagedFile(Path.Combine(path3, "MFGUnlocker.asi"));
					pendingManifest.HasMfgUnlocker = true;
					flag3 = true;
				}
				else
				{
					list.Add("未安装 MFG Unlocker (by dashdogy) 组件：AMD 显卡原版 libxess_fg.dll 最高仅支持 2X；请前往「设置 → 组件与许可」一键下载 MFG Unlocker 以解锁 3X/4X 多帧生成。");
				}
			}
			else
			{
				string[] stalePatcherPaths = StaleMfgLocations;
				foreach (string text26 in stalePatcherPaths)
				{
					RetractManagedFile(text26);
				}
			}
			if (optiScalerConfig.EnableFakenvapi)
			{
				string? text27 = _components.ResolveFakenvapiRoot();
				if (text27 != null)
				{
					foreach (string item4 in Directory.EnumerateFiles(text27, "*", SearchOption.TopDirectoryOnly))
					{
						string text28 = Path.GetExtension(item4).ToLowerInvariant();
						if (text28 == ".dll" || text28 == ".ini")
						{
							StagePayloadFile(item4, Path.GetFileName(item4));
						}
					}
					pendingManifest.HasFakenvapi = true;
				}
				else
				{
					string text29 = Path.Combine(text17, "fakenvapi.dll");
					if (File.Exists(text29))
					{
						StagePayloadFile(text29, "fakenvapi.dll");
						string text30 = Path.Combine(text17, "fakenvapi.ini");
						if (File.Exists(text30))
						{
							StagePayloadFile(text30, "fakenvapi.ini");
						}
						pendingManifest.HasFakenvapi = true;
					}
					else
					{
						list.Add("未安装 Fakenvapi 组件，已跳过部署 nvapi 转换层。");
					}
				}
			}
			else
			{
				string[] stalePatcherPaths = StaleFakeNvapiFiles;
				foreach (string text31 in stalePatcherPaths)
				{
					RetractManagedFile(text31);
				}
			}
			string text32 = Path.Combine(gameDir, "OptiScaler.ini");
			string path4 = Path.Combine(text17, "OptiScaler.ini");
			IniDocument iniDocument;
			if (File.Exists(text32))
			{
				if (!trackedCreated.Contains("OptiScaler.ini") && !backedUpPaths.Contains("OptiScaler.ini"))
				{
					string text33 = $"{Guid.NewGuid():N}_{"OptiScaler.ini"}";
					File.Copy(text32, Path.Combine(originalsDir, text33), overwrite: true);
					pendingManifest.BackedUpFiles.Add(new BackedUpOriginalFile
					{
						RelativePath = "OptiScaler.ini",
						BackupFileName = text33,
						Sha256 = ComputeSha256(text32)
					});
					backedUpPaths.Add("OptiScaler.ini");
				}
				iniDocument = IniDocument.Load(text32);
			}
			else if (File.Exists(path4))
			{
				iniDocument = IniDocument.Load(path4);
				trackedCreated.Add("OptiScaler.ini");
			}
			else
			{
				iniDocument = new IniDocument();
				trackedCreated.Add("OptiScaler.ini");
			}
			if (optiScalerConfig.SpoofDxgi && optiScalerConfig.DxgiVramGb > 0)
			{
				int num3 = _vramProbe();
				if (num3 >= 2048 && (long)optiScalerConfig.DxgiVramGb * 1024L > num3)
				{
					int dxgiVramGb = optiScalerConfig.DxgiVramGb;
					optiScalerConfig.DxgiVramGb = 0;
					pendingManifest.AppliedConfig.DxgiVramGb = 0;
					list.Add($"检测到本机物理专用显存约 {(double)num3 / 1024.0:F1} GB，已将配置中的 DxgiVRAM={dxgiVramGb} GB 自动重置为 auto（直通本机真实显存），避免虚报显存导致换页卡顿。");
				}
			}
			PresetCatalog.ApplyToIni(iniDocument, optiScalerConfig, game.NativeUpscalers.HasDlssG);
			if (flag3)
			{
				iniDocument.Set("Plugins", "LoadAsiPlugins", "true");
			}
			changes.Remember(text32);
			iniDocument.Save(text32);
			string text34 = ComputeSha256(text32);
			if (trackedCreated.Contains("OptiScaler.ini"))
			{
				pendingManifest.CreatedFileSha256["OptiScaler.ini"] = text34;
			}
			else
			{
				BackedUpOriginalFile? backedUpOriginalFile = pendingManifest.BackedUpFiles.FirstOrDefault((BackedUpOriginalFile row) => string.Equals(row.RelativePath, "OptiScaler.ini", StringComparison.OrdinalIgnoreCase));
				if (backedUpOriginalFile != null)
				{
					backedUpOriginalFile.InjectedSha256 = text34;
				}
			}
			foreach (string item5 in pendingManifest.CreatedFileSha256.Keys.Where((string key) => !trackedCreated.Contains(key)).ToList())
			{
				pendingManifest.CreatedFileSha256.Remove(item5);
			}
			pendingManifest.CreatedFiles = trackedCreated.OrderBy<string, string>((string x) => x, StringComparer.OrdinalIgnoreCase).ToList();
			changes.Remember(Path.Combine(text21, "pendingManifest.json"));
			SaveManifestFile(gameDir, pendingManifest);
			StoreIndexEntry(pendingManifest);
			changes.Commit();
			return new InjectionResult
			{
				Success = true,
				SelectedProxyDll = text19,
				ConflictAvoided = flag,
				ConflictNote = text20,
				Manifest = pendingManifest,
				Warnings = list,
				Message = (flag ? ("已自动避让冲突文件并通过 " + text19 + " 成功注入 " + game.Title) : ("已通过 " + text19 + " 成功注入 " + game.Title))
			};
		}
		finally
		{
			if (changes != null)
			{
				((IDisposable)changes).Dispose();
			}
		}
		void RetractManagedFile(string text16)
		{
			if (trackedCreated.Remove(text16))
			{
				changes.Remember(Path.Combine(gameDir, text16));
				File.Delete(Path.Combine(gameDir, text16));
			}
		}
		void StagePayloadFile(string originalPath, string relDestination)
		{
			string relDestination2 = relDestination;
			string text35 = Path.Combine(gameDir, relDestination2);
			string? directoryName = Path.GetDirectoryName(text35);
			if (!string.IsNullOrWhiteSpace(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			if (takingOverExternalOp && (KnownOpCompanionFiles.Contains(Path.GetFileName(text35)) || MutableOpConfigFiles.Contains(Path.GetFileName(text35)) || LooksLikeOptiScaler(text35)))
			{
				trackedCreated.Add(relDestination2);
			}
			if (File.Exists(text35) && !trackedCreated.Contains(relDestination2) && !backedUpPaths.Contains(relDestination2))
			{
				string text36 = $"{Guid.NewGuid():N}_{Path.GetFileName(relDestination2)}";
				string destFileName = Path.Combine(originalsDir, text36);
				File.Copy(text35, destFileName, overwrite: true);
				pendingManifest.BackedUpFiles.Add(new BackedUpOriginalFile
				{
					RelativePath = relDestination2,
					BackupFileName = text36,
					Sha256 = ComputeSha256(text35)
				});
				backedUpPaths.Add(relDestination2);
			}
			changes.Remember(text35);
			File.Copy(originalPath, text35, overwrite: true);
			string text37 = ComputeSha256(text35);
			if (!backedUpPaths.Contains(relDestination2))
			{
				trackedCreated.Add(relDestination2);
				pendingManifest.CreatedFileSha256[relDestination2] = text37;
			}
			else
			{
				BackedUpOriginalFile? backedUpOriginalFile2 = pendingManifest.BackedUpFiles.FirstOrDefault((BackedUpOriginalFile b) => string.Equals(b.RelativePath, relDestination2, StringComparison.OrdinalIgnoreCase));
				if (backedUpOriginalFile2 != null)
				{
					backedUpOriginalFile2.InjectedSha256 = text37;
				}
			}
		}
	}

	public Task<InjectionResult> RestoreCleanAsync(GameEntry game, CancellationToken ct = default(CancellationToken))
	{
		GameEntry game2 = game;
		return Task.Run(() => RestoreOwnedFilesSafely(game2, ct), ct);
	}

	public InjectionManifest? ReadManifest(string gameDir)
	{
		if (string.IsNullOrWhiteSpace(gameDir))
		{
			return null;
		}
		string path = Path.Combine(PickBackupFolder(gameDir), "pendingManifest.json");
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			CheckPlainRestoreDirectory(Path.GetDirectoryName(path) ?? throw new IOException("Missing parent directory."));
			if (!IsRestorableOrdinaryFile(path)) return null;
			var m = JsonSerializer.Deserialize<InjectionManifest>(File.ReadAllText(path), JsonOptions);
			if (m == null || string.IsNullOrWhiteSpace(m.GameId) || !Path.IsPathFullyQualified(m.TargetRenderDirectory ?? "") ||
				!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(m.TargetRenderDirectory!)),Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameDir)), StringComparison.OrdinalIgnoreCase)) return null;
			return m;
		}
		catch
		{
			return null;
		}
	}

	private static string PickBackupFolder(string gameDir)
	{
		string text = Path.Combine(gameDir, ".maxtool_backup");
		if (File.Exists(Path.Combine(text, "pendingManifest.json")))
		{
			return text;
		}
		string legacy = Path.Combine(gameDir, OldBackupFolderName);
		return File.Exists(Path.Combine(legacy, ManifestFileName)) && !LegacyMigrationRecorded(gameDir) ? legacy : text;
	}

	// Once restored, the canonical active manifest is gone. Retaining old originals must not resurrect old active state.
	private static bool LegacyMigrationRecorded(string gameDir)
	{
		try
		{
			string old = Path.Combine(gameDir, OldBackupFolderName, ManifestFileName);
			string receipt = Path.Combine(gameDir, BackupFolderName, "legacy-migrated.sha256");
			CheckPlainRestoreDirectory(Path.GetDirectoryName(old) ?? throw new IOException("Missing parent directory."));
			CheckPlainRestoreDirectory(Path.GetDirectoryName(receipt) ?? throw new IOException("Missing parent directory."));
			return IsRestorableOrdinaryFile(old) && IsRestorableOrdinaryFile(receipt) &&
				new FileInfo(receipt).Length <= 128 && string.Equals(File.ReadAllText(receipt).Trim(), ComputeSha256(old), StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception) { return false; }
	}

	private static void CopyOwnedLegacyOriginals(string gameDir, string gameId, string backup, string dest, InjectionManifest m, Action<string> remember)
	{
		static bool Same(string x,string y) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(x)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(y)), StringComparison.OrdinalIgnoreCase);
		if (!Same(backup, Path.Combine(gameDir, ".handheldopti_backup")) || !Same(dest, Path.Combine(gameDir, ".maxtool_backup","originals")) ||
			!Same(m.TargetRenderDirectory,gameDir) || !string.Equals(m.GameId, gameId, StringComparison.OrdinalIgnoreCase))
			throw new IOException("旧备份归属不匹配。");
		string source = Path.Combine(backup,"originals");
		var plan = new List<(string Src,string Dst,string Sha)>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var row in m.BackedUpFiles ?? throw new IOException("旧备份清单缺少原件记录。"))
		{
			_ = ResolveRestoreChild(gameDir,row.RelativePath);
			string src=ResolveRestoreChild(source,row.BackupFileName), dst=ResolveRestoreChild(dest,row.BackupFileName);
			if (!seen.Add(dst) || !IsRestorableOrdinaryFile(src) || row.Sha256?.Length != 64 || !string.Equals(ComputeSha256(src),row.Sha256,StringComparison.OrdinalIgnoreCase))
				throw new IOException("旧备份原件校验失败，旧目录保持不变。");
			if (Directory.Exists(dst) || File.Exists(dst))
			{
				if (!IsRestorableOrdinaryFile(dst) || !string.Equals(ComputeSha256(dst),row.Sha256,StringComparison.OrdinalIgnoreCase))
					throw new IOException("新旧备份原件内容冲突，没有覆盖。");
				continue;
			}
			plan.Add((src,dst,row.Sha256));
		}
		foreach (var (src,dst,sha) in plan)
		{
			CheckPlainRestoreDirectory(Path.GetDirectoryName(dst) ?? throw new IOException("Missing parent directory."));
			Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
			remember(dst);
			File.Copy(src,dst,overwrite:false);
			if (!string.Equals(ComputeSha256(dst),sha,StringComparison.OrdinalIgnoreCase))
				throw new IOException("复制后的旧备份校验失败。");
		}
		// Keep the legacy directory intact for explicit user review, including unrelated neighbors.
	}

	public IReadOnlyList<InjectionManifest> GetAllTrackedInjections()
	{
		lock (_indexGate)
		{
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			List<InjectionManifest> list = new List<InjectionManifest>();
			foreach (string value in ReadIndexMap().Values)
			{
				if (hashSet.Add(value))
				{
					InjectionManifest? injectionManifest = ReadManifest(value);
					if (injectionManifest != null)
					{
						list.Add(injectionManifest);
					}
				}
			}
			return list;
		}
	}

	public static OptiScalerLogSummary ParseOptiScalerLogSummary(string gameDir)
	{
		if (string.IsNullOrWhiteSpace(gameDir))
		{
			return new OptiScalerLogSummary
			{
				SummaryText = "未指定游戏目录"
			};
		}
		string text = Path.Combine(gameDir, "OptiScaler.log");
		if (!File.Exists(text))
		{
			return new OptiScalerLogSummary
			{
				HasLog = false,
				SummaryText = "尚未运行过游戏（暂无运行日志）"
			};
		}
		try
		{
			string text2 = new FileInfo(text).LastWriteTime.ToString("MM-dd HH:mm");
			string text3 = ReadFileHeadBounded(text, 65536);
			string text4 = ReadOptiScalerLogSnippet(gameDir, 40) ?? string.Empty;
			string text5 = text3 + "\n" + text4;
			string text6 = string.Empty;
			if (text5.Contains("FSR 4", StringComparison.OrdinalIgnoreCase) || text5.Contains("ffx_fsr4", StringComparison.OrdinalIgnoreCase) || text5.Contains("fsr4", StringComparison.OrdinalIgnoreCase))
			{
				text6 = "FSR 4";
			}
			else if (text5.Contains("XeSS", StringComparison.OrdinalIgnoreCase))
			{
				text6 = "XeSS";
			}
			else if (text5.Contains("FSR 3", StringComparison.OrdinalIgnoreCase) || text5.Contains("ffx", StringComparison.OrdinalIgnoreCase))
			{
				text6 = "FSR 3.1";
			}
			else if (text5.Contains("DLSS", StringComparison.OrdinalIgnoreCase))
			{
				text6 = "DLSS";
			}
			string text7 = string.Empty;
			if (text5.Contains("XeFG", StringComparison.OrdinalIgnoreCase) || text5.Contains("libxess_fg", StringComparison.OrdinalIgnoreCase))
			{
				text7 = "XeFG";
			}
			else if (text5.Contains("FSRFG", StringComparison.OrdinalIgnoreCase) || text5.Contains("OptiFG", StringComparison.OrdinalIgnoreCase))
			{
				text7 = "OptiFG";
			}
			else if (text5.Contains("flipmeter", StringComparison.OrdinalIgnoreCase))
			{
				text7 = "FlipMeter";
			}
			else if (text5.Contains("dlssg", StringComparison.OrdinalIgnoreCase))
			{
				text7 = "DLSS-G";
			}
			string text8 = string.Empty;
			bool fgInitErrorDetected = false;
			string[] array = text5.Split('\n');
			for (int i = 0; i < array.Length; i++)
			{
				string text9 = array[i].Trim();
				if (text9.Length == 0)
				{
					continue;
				}
				bool num = text9.Contains("XeFG", StringComparison.OrdinalIgnoreCase) || text9.Contains("DLSSG", StringComparison.OrdinalIgnoreCase) || text9.Contains("OptiFG", StringComparison.OrdinalIgnoreCase) || text9.Contains("FSRFG", StringComparison.OrdinalIgnoreCase) || text9.Contains("libxess_fg", StringComparison.OrdinalIgnoreCase) || text9.Contains("nvngx_dlssg", StringComparison.OrdinalIgnoreCase) || text9.Contains("FrameGen", StringComparison.OrdinalIgnoreCase);
				bool flag = text9.Contains("failed to create", StringComparison.OrdinalIgnoreCase) || text9.Contains("failed to initialize", StringComparison.OrdinalIgnoreCase) || text9.Contains("failed to load", StringComparison.OrdinalIgnoreCase) || text9.Contains("not available", StringComparison.OrdinalIgnoreCase) || text9.Contains("error", StringComparison.OrdinalIgnoreCase);
				if (num && flag)
				{
					fgInitErrorDetected = true;
					if (string.IsNullOrEmpty(text8))
					{
						text8 = ((text9.Length > 80) ? (text9.Substring(0, 80) + "...") : text9);
					}
				}
			}
			if (string.IsNullOrEmpty(text8))
			{
				array = text4.Split('\n');
				string[] array2 = array;
				foreach (string text10 in array2)
				{
					if (text10.Contains("failed to load", StringComparison.OrdinalIgnoreCase) || text10.Contains("error", StringComparison.OrdinalIgnoreCase))
					{
						text8 = text10.Trim();
						if (text8.Length > 80)
						{
							text8 = text8.Substring(0, 80) + "...";
						}
						break;
					}
				}
			}
			string summaryText;
			if (string.IsNullOrEmpty(text6) && string.IsNullOrEmpty(text7))
			{
				summaryText = (string.IsNullOrEmpty(text8) ? ("已检测到运行日志（" + text2 + "），未识别出明确后端") : ("上次运行存在异常（" + text2 + "）：" + text8));
			}
			else
			{
				string value = string.Join(" + ", new string[2] { text6, text7 }.Where((string s) => !string.IsNullOrEmpty(s)));
				summaryText = $"上次运行已加载：{value}（{text2}）";
			}
			return new OptiScalerLogSummary
			{
				HasLog = true,
				LoadedUpscaler = text6,
				LoadedFrameGen = text7,
				LastWriteTime = text2,
				ErrorHint = text8,
				FgInitErrorDetected = fgInitErrorDetected,
				SummaryText = summaryText
			};
		}
		catch (Exception ex)
		{
			return new OptiScalerLogSummary
			{
				HasLog = false,
				SummaryText = "读取日志失败：" + ex.Message
			};
		}
	}

	private static string ReadFileHeadBounded(string path, int maxBytes)
	{
		try
		{
			using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			int num = (int)Math.Min(fileStream.Length, maxBytes);
			if (num <= 0)
			{
				return string.Empty;
			}
			byte[] array = new byte[num];
			int count = fileStream.Read(array, 0, num);
			return Encoding.UTF8.GetString(array, 0, count);
		}
		catch
		{
			return string.Empty;
		}
	}

	public ExternalOptiScalerInfo? DetectExternalOptiScaler(string? gameDir)
	{
		string? gameDir2 = gameDir;
		if (string.IsNullOrWhiteSpace(gameDir2) || !Directory.Exists(gameDir2))
		{
			return null;
		}
		if (ReadManifest(gameDir2) != null)
		{
			return null;
		}
		List<string> list = new List<string>();
		string? text = null;
		string[] externalProxyCandidates = ExternalProxyCandidates;
		foreach (string text2 in externalProxyCandidates)
		{
			string text3 = Path.Combine(gameDir2, text2);
			if (!File.Exists(text3) || !LooksLikeOptiScaler(text3))
			{
				continue;
			}
			list.Add(text2);
			if (string.IsNullOrWhiteSpace(text))
			{
				try
				{
					FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(text3);
					text = ((!string.IsNullOrWhiteSpace(versionInfo.ProductVersion)) ? versionInfo.ProductVersion.Trim() : ((!string.IsNullOrWhiteSpace(versionInfo.FileVersion)) ? versionInfo.FileVersion.Trim() : null));
				}
				catch
				{
				}
			}
		}
		if (list.Count == 0)
		{
			return null;
		}
		bool hasIni = File.Exists(Path.Combine(gameDir2, "OptiScaler.ini"));
		bool hasFakenvapi = File.Exists(Path.Combine(gameDir2, "fakenvapi.dll"));
		bool hasOptiPatcher = StalePatcherPaths.Any((string rel) => File.Exists(Path.Combine(gameDir2, rel)));
		return new ExternalOptiScalerInfo
		{
			ProxyDllName = list[0],
			OptiScalerVersion = text,
			HasOptiPatcher = hasOptiPatcher,
			HasFakenvapi = hasFakenvapi,
			HasIni = hasIni,
			DetectedProxyFiles = list
		};
	}

	public InjectionResult SaveIniOnly(GameEntry game, OptiScalerConfig config)
	{
		string gameDir = game.TargetRenderDirectory;
		if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
		{
			return Fail("未找到游戏渲染目录。");
		}
		if (!string.IsNullOrWhiteSpace(game.InstallDirectory) && !ExecutableResolver.IsPathSafelyInsideRoot(game.InstallDirectory, gameDir))
		{
			return Fail("目标渲染目录不属于当前游戏安装目录或包含链接，已拒绝写入配置。");
		}
		string text = Path.Combine(gameDir, "OptiScaler.ini");
		if (!File.Exists(text) && DetectExternalOptiScaler(gameDir) == null)
		{
			return Fail("游戏尚未注入 OptiScaler，请先点击「一键注入推荐超分」。");
		}
		try
		{
			IniDocument iniDocument = (File.Exists(text) ? IniDocument.Load(text) : new IniDocument());
			PresetCatalog.ApplyToIni(iniDocument, config, game.NativeUpscalers?.HasDlssG ?? false);
			if (StaleMfgLocations.Any((string rel) => File.Exists(Path.Combine(gameDir, rel))))
			{
				iniDocument.Set("Plugins", "LoadAsiPlugins", "true");
			}
			iniDocument.Save(text);
			string path = Path.Combine(PickBackupFolder(gameDir), "pendingManifest.json");
			if (File.Exists(path))
			{
				InjectionManifest? injectionManifest = JsonSerializer.Deserialize<InjectionManifest>(File.ReadAllText(path), JsonOptions);
				if (injectionManifest != null)
				{
					injectionManifest.AppliedConfig = config.Clone();
					injectionManifest.PresetId = PresetCatalog.MatchPresetId(config);
					string text2 = ComputeSha256(text);
					InjectionManifest injectionManifest2 = injectionManifest;
					if (injectionManifest2.CreatedFileSha256 == null)
					{
						Dictionary<string, string> dictionary2 = (injectionManifest2.CreatedFileSha256 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
					}
					List<string> createdFiles = injectionManifest.CreatedFiles;
					if (createdFiles != null && createdFiles.Any((string f) => string.Equals(f, "OptiScaler.ini", StringComparison.OrdinalIgnoreCase)))
					{
						injectionManifest.CreatedFileSha256["OptiScaler.ini"] = text2;
					}
					else
					{
						BackedUpOriginalFile? backedUpOriginalFile = injectionManifest.BackedUpFiles?.FirstOrDefault((BackedUpOriginalFile row) => string.Equals(row.RelativePath, "OptiScaler.ini", StringComparison.OrdinalIgnoreCase));
						if (backedUpOriginalFile != null)
						{
							backedUpOriginalFile.InjectedSha256 = text2;
						}
					}
					AtomicRecord(path, JsonSerializer.Serialize(injectionManifest, JsonOptions));
				}
			}
			return new InjectionResult
			{
				Success = true,
				Message = "已热写 OptiScaler.ini（免重注入，下次切回/重开游戏生效）"
			};
		}
		catch (Exception ex)
		{
			return Fail("写入 OptiScaler.ini 失败：" + ex.Message);
		}
	}

	public static string? ReadOptiScalerLogSnippet(string gameDir, int maxLines = 25)
	{
		if (string.IsNullOrWhiteSpace(gameDir))
		{
			return null;
		}
		string path = Path.Combine(gameDir, "OptiScaler.log");
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			List<string> list = new List<string>(maxLines);
			using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			using StreamReader streamReader = new StreamReader(stream);
			while (true)
			{
				string? text = streamReader.ReadLine();
				if (text == null)
				{
					break;
				}
				if (list.Count == maxLines)
				{
					list.RemoveAt(0);
				}
				list.Add(text);
			}
			return string.Join(Environment.NewLine, list);
		}
		catch
		{
			return null;
		}
	}

	private (string SelectedProxy, bool ConflictAvoided, string? ConflictNote) ChooseProxyDll(string gameDir, string requested, string? managedName, HashSet<string> createdNames)
	{
		HashSet<string> createdNames2 = createdNames;
		string? managedName2 = managedName;
		if (!string.IsNullOrWhiteSpace(requested) && !requested.Equals("auto", StringComparison.OrdinalIgnoreCase))
		{
			string text3 = Path.Combine(gameDir, requested);
			bool flag = !CanUse(requested, text3);
			return (SelectedProxy: requested, ConflictAvoided: flag, ConflictNote: flag ? $"目标目录原有 {requested} 已自动备份至 {".maxtool_backup"}/originals。" : null);
		}
		List<string> list = new List<string>();
		string[] autoProxyPriority = AutoProxyPriority;
		foreach (string text4 in autoProxyPriority)
		{
			string text5 = Path.Combine(gameDir, text4);
			if (CanUse(text4, text5))
			{
				bool flag2 = list.Count > 0;
				string? item = (flag2 ? $"检测到第三方 {string.Join(", ", list)}（如 ReShade / Special K），已自动避让并选用 {text4}。" : null);
				return (SelectedProxy: text4, ConflictAvoided: flag2, ConflictNote: item);
			}
			list.Add(text4);
		}
		return (SelectedProxy: "winmm.dll", ConflictAvoided: true, ConflictNote: "常见代理文件名均已存在，已回退至 winmm.dll 并自动备份原文件。");
		bool CanUse(string candidate, string text2)
		{
			if (File.Exists(text2) && !createdNames2.Contains(candidate) && !string.Equals(managedName2, candidate, StringComparison.OrdinalIgnoreCase))
			{
				return LooksLikeOptiScaler(text2);
			}
			return true;
		}
	}

	private static bool LooksLikeOptiScaler(string filePath)
	{
		try
		{
			FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(filePath);
			string? productName = versionInfo.ProductName;
			int num;
			if (productName == null || !productName.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase))
			{
				string? fileDescription = versionInfo.FileDescription;
				if (fileDescription == null || !fileDescription.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase))
				{
					num = ((versionInfo.OriginalFilename?.Contains("OptiScaler", StringComparison.OrdinalIgnoreCase) ?? false) ? 1 : 0);
					goto IL_0057;
				}
			}
			num = 1;
			goto IL_0057;
			IL_0057:
			return (byte)num != 0;
		}
		catch
		{
			return false;
		}
	}

	private static string? LocateCoreBinary(string optiBase)
	{
		string text = Path.Combine(optiBase, "OptiScaler.dll");
		if (File.Exists(text))
		{
			return text;
		}
		string text2 = Path.Combine(optiBase, "nvngx.dll");
		if (File.Exists(text2))
		{
			return text2;
		}
		return Directory.EnumerateFiles(optiBase, "OptiScaler.dll", SearchOption.AllDirectories).FirstOrDefault() ?? Directory.EnumerateFiles(optiBase, "nvngx.dll", SearchOption.AllDirectories).FirstOrDefault();
	}

	private string? ReadSlotVersion(string slotLabel)
	{
		if (Enum.TryParse<ComponentSlot>(slotLabel, out var result))
		{
			return _components.GetComponent(result).InstalledVersion;
		}
		return _components.GetComponent(ComponentSlot.OptiScalerStable).InstalledVersion;
	}

	private static void AtomicRecord(string path, string text)
	{
		string text2 = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			File.WriteAllText(text2, text);
			File.Move(text2, path, overwrite: true);
		}
		finally
		{
			EraseQuietly(text2);
		}
	}

	private static void SaveManifestFile(string gameDir, InjectionManifest pendingManifest)
	{
		string text = Path.Combine(gameDir, ".maxtool_backup");
		Directory.CreateDirectory(text);
		AtomicRecord(Path.Combine(text, "pendingManifest.json"), JsonSerializer.Serialize(pendingManifest, JsonOptions));
	}

	private Dictionary<string, string> ReadIndexMap()
	{
		Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (!File.Exists(_indexPath))
		{
			return dictionary;
		}
		try
		{
			return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_indexPath), JsonOptions) ?? dictionary;
		}
		catch
		{
			return dictionary;
		}
	}

	private void StoreIndexEntry(InjectionManifest pendingManifest)
	{
		lock (_indexGate)
		{
			Dictionary<string, string> dictionary = ReadIndexMap();
			dictionary[pendingManifest.GameId] = pendingManifest.TargetRenderDirectory;
			AtomicRecord(_indexPath, JsonSerializer.Serialize(dictionary, JsonOptions));
		}
	}

	private void RemoveFromIndex(string gameId, string gameDir)
	{
		string gameDir2 = gameDir;
		lock (_indexGate)
		{
			Dictionary<string, string> dictionary = ReadIndexMap();
			dictionary.Remove(gameId);
			string[] array = dictionary.Where(delegate(KeyValuePair<string, string> pair)
			{
				KeyValuePair<string, string> keyValuePair2 = pair;
				return string.Equals(keyValuePair2.Value, gameDir2, StringComparison.OrdinalIgnoreCase);
			}).Select(delegate(KeyValuePair<string, string> pair)
			{
				KeyValuePair<string, string> keyValuePair = pair;
				return keyValuePair.Key;
			}).ToArray();
			foreach (string key in array)
			{
				dictionary.Remove(key);
			}
			AtomicRecord(_indexPath, JsonSerializer.Serialize(dictionary, JsonOptions));
		}
	}

	private static void EraseQuietly(string path)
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

	public static string ComputeSha256(string filePath)
	{
		using FileStream source = File.OpenRead(filePath);
		return Convert.ToHexString(SHA256.HashData(source));
	}

	private static InjectionResult Fail(string message)
	{
		return new InjectionResult
		{
			Success = false,
			Message = message
		};
	}

	private InjectionResult RestoreOwnedFilesSafely(GameEntry game, CancellationToken ct)
	{
		lock (_restoreComponentsGate)
		{
			string fullPath = Path.GetFullPath(string.IsNullOrWhiteSpace(game.TargetRenderDirectory) ? game.InstallDirectory : game.TargetRenderDirectory);
			if (!string.IsNullOrWhiteSpace(game.InstallDirectory) && !ExecutableResolver.IsPathSafelyInsideRoot(game.InstallDirectory, fullPath))
			{
				return Fail("目标渲染目录不属于当前游戏安装目录或包含链接，已拒绝还原操作。");
			}
			string text = PickBackupFolder(fullPath);
			string text2 = Path.Combine(text, "pendingManifest.json");
			List<RestoreComponentChange> list = new List<RestoreComponentChange>();
			List<string> list2 = new List<string>();
			bool flag = false;
			bool flag2 = true;
			try
			{
				ct.ThrowIfCancellationRequested();
				CheckPlainRestoreDirectory(fullPath);
				if (IsGameRunningInDirectory(game, fullPath))
				{
					return Fail("检测到游戏正在运行或文件被占用，请先关闭游戏后再点「还原纯净原版」。");
				}
				CheckPlainRestoreDirectory(text);
				if (!File.Exists(text2) || !IsRestorableOrdinaryFile(text2))
				{
					ExternalOptiScalerInfo? externalOptiScalerInfo = DetectExternalOptiScaler(fullPath);
					if (externalOptiScalerInfo != null)
					{
						return RestoreExternalOptiScalerSafely(game, fullPath, externalOptiScalerInfo, ct);
					}
					return Fail("未找到可用的卸载清单，没有改游戏文件。");
				}
				InjectionManifest? injectionManifest = ReadManifest(fullPath);
				if (injectionManifest == null || (!string.IsNullOrWhiteSpace(injectionManifest.GameId) && !string.Equals(injectionManifest.GameId, game.Id, StringComparison.OrdinalIgnoreCase)))
				{
					return Fail("卸载清单与当前游戏对不上，没有改游戏文件。");
				}
				Dictionary<string, string> dictionary = new Dictionary<string, string>(injectionManifest.CreatedFileSha256 ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
				HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				List<string> list3 = new List<string>();
				string root = Path.Combine(text, "originals");
				foreach (string item in injectionManifest.CreatedFiles ?? new List<string>())
				{
					string text3 = ResolveRestoreChild(fullPath, item);
					if (!hashSet.Add(text3))
					{
						throw new IOException("卸载清单有重复项。");
					}
					if (!File.Exists(text3) && !Directory.Exists(text3))
					{
						continue;
					}
					if (!IsRestorableOrdinaryFile(text3))
					{
						throw new IOException("不能安全处理 " + Path.GetFileName(text3) + "。");
					}
					string fileName = Path.GetFileName(text3);
					bool num = MutableOpConfigFiles.Contains(fileName);
					bool flag3 = KnownOpCompanionFiles.Contains(fileName) || LooksLikeOptiScaler(text3);
					string text4 = ComputeSha256(text3);
					if (!num)
					{
						if (!dictionary.TryGetValue(item, out var value) || string.IsNullOrWhiteSpace(value))
						{
							if (!flag3)
							{
								list3.Add(fileName + "：旧版未记录来源且无法确认归属 OP，文件原样保留。");
								continue;
							}
						}
						else if (!string.Equals(text4, value, StringComparison.OrdinalIgnoreCase) && !flag3)
						{
							list3.Add(fileName + "：文件已变化且无法确认归属 OP，保留当前版本。");
							continue;
						}
					}
					list.Add(new RestoreComponentChange(text3, text4, null, null));
				}
				foreach (BackedUpOriginalFile item2 in injectionManifest.BackedUpFiles ?? new List<BackedUpOriginalFile>())
				{
					string text5 = ResolveRestoreChild(fullPath, item2.RelativePath);
					if (!hashSet.Add(text5))
					{
						throw new IOException("卸载清单有重复项。");
					}
					string text6 = ResolveRestoreChild(root, item2.BackupFileName);
					if (!IsRestorableOrdinaryFile(text6) || !string.Equals(item2.Sha256, ComputeSha256(text6), StringComparison.OrdinalIgnoreCase))
					{
						throw new IOException("找不到可校验的原文件备份：" + Path.GetFileName(text5) + "。");
					}
					string? text7 = null;
					if (File.Exists(text5) || Directory.Exists(text5))
					{
						if (!IsRestorableOrdinaryFile(text5))
						{
							throw new IOException("不能安全处理 " + Path.GetFileName(text5) + "。");
						}
						text7 = ComputeSha256(text5);
						if (string.Equals(text7, item2.Sha256, StringComparison.OrdinalIgnoreCase))
						{
							continue;
						}
						if (!MutableOpConfigFiles.Contains(Path.GetFileName(text5)) && !string.Equals(text7, item2.InjectedSha256, StringComparison.OrdinalIgnoreCase))
						{
							list3.Add(Path.GetFileName(text5) + "：现有版本不属于已记录的文件，保留。");
							continue;
						}
					}
					list.Add(new RestoreComponentChange(text5, text7, text6, item2.Sha256));
				}
				if (list3.Count != 0)
				{
					return new InjectionResult
					{
						Success = false,
						Message = "部分文件已更新或属于旧版，无法安全确认。没有改任何游戏文件。请先保留现状，再用游戏平台核对游戏文件。",
						Warnings = list3
					};
				}
				foreach (RestoreComponentChange item3 in list)
				{
					CheckPlainRestoreDirectory(Path.GetDirectoryName(item3.Target) ?? throw new IOException("Missing parent directory."));
					if (item3.Before == null)
					{
						continue;
					}
					if ((File.GetAttributes(item3.Target) & FileAttributes.ReadOnly) != 0)
					{
						throw new IOException("文件为只读：" + Path.GetFileName(item3.Target) + "。");
					}
					try
					{
						using (new FileStream(item3.Target, FileMode.Open, FileAccess.Read, FileShare.None))
						{
						}
					}
					catch (IOException)
					{
						throw new IOException("检测到游戏正在运行或文件被占用，请先关闭游戏后再点「还原纯净原版」。");
					}
				}
				foreach (RestoreComponentChange item4 in list)
				{
					ct.ThrowIfCancellationRequested();
					string? directoryName = Path.GetDirectoryName(item4.Target);
					if (item4.Backup != null)
					{
						Stack<string> stack = new Stack<string>();
						string? text8 = directoryName;
						while (!string.IsNullOrEmpty(text8) && !Directory.Exists(text8))
						{
							stack.Push(text8);
							text8 = Path.GetDirectoryName(text8);
						}
						string? result;
						while (stack.TryPop(out result))
						{
							Directory.CreateDirectory(result);
							list2.Add(result);
						}
						item4.Stage = Path.Combine(directoryName ?? throw new IOException("Missing parent directory."), ".maxtool-uninstall-" + Guid.NewGuid().ToString("N") + ".pending");
						File.Copy(item4.Backup, item4.Stage, overwrite: false);
						if (!string.Equals(ComputeSha256(item4.Stage), item4.After, StringComparison.OrdinalIgnoreCase))
						{
							throw new IOException("原文件备份在写入前校验失败。");
						}
					}
					if (item4.Before != null)
					{
						item4.Undo = Path.Combine(directoryName ?? throw new IOException("Missing parent directory."), ".maxtool-uninstall-" + Guid.NewGuid().ToString("N") + ".undo");
					}
				}
				foreach (RestoreComponentChange item5 in list)
				{
					ct.ThrowIfCancellationRequested();
					CheckPlainRestoreDirectory(Path.GetDirectoryName(item5.Target) ?? throw new IOException("Missing parent directory."));
					if (item5.Before != null)
					{
						if (!IsRestorableOrdinaryFile(item5.Target) || !string.Equals(item5.Before, ComputeSha256(item5.Target), StringComparison.OrdinalIgnoreCase))
						{
							throw new IOException("确认之后游戏文件又变了，已停止。");
						}
						if (item5.Stage != null)
						{
							try
							{
								File.Replace(item5.Stage, item5.Target, item5.Undo, ignoreMetadataErrors: false);
							}
							catch
							{
								item5.OriginalMoved = File.Exists(item5.Undo);
								item5.WroteReplacement = !File.Exists(item5.Stage) && File.Exists(item5.Target);
								throw;
							}
							item5.OriginalMoved = true;
							item5.WroteReplacement = true;
						}
						else
						{
							File.Move(item5.Target, item5.Undo ?? throw new IOException("Missing rollback path."), overwrite: false);
							item5.OriginalMoved = true;
						}
					}
					else if (item5.Stage != null)
					{
						File.Move(item5.Stage, item5.Target, overwrite: false);
						item5.WroteReplacement = true;
					}
					if (item5.WroteReplacement && !string.Equals(ComputeSha256(item5.Target), item5.After, StringComparison.OrdinalIgnoreCase))
					{
						throw new IOException("还原后核对失败。");
					}
				}
				string destFileName = Path.Combine(text, "manifest-restored-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
				File.Move(text2, destFileName, overwrite: false);
				flag = true;
				EraseQuietly(Path.Combine(fullPath, "OptiScaler.log"));
				EraseQuietly(Path.Combine(fullPath, "fakenvapi.log"));
				try
				{
					RemoveFromIndex(game.Id, fullPath);
				}
				catch
				{
					list3.Add("文件已处理，游戏列表暂未刷新，可以稍后刷新一次。");
				}
				return new InjectionResult
				{
					Success = true,
					Message = "已替「" + game.Title + "」核对并卸载确认属于 MaxTool 的文件。原备份和卸载记录已保留。",
					Warnings = list3
				};
			}
			catch (Exception ex2)
			{
				if (!flag)
				{
					foreach (RestoreComponentChange item6 in list.AsEnumerable().Reverse())
					{
						try
						{
							if (!item6.WroteReplacement)
							{
								goto IL_08b5;
							}
							if (!IsRestorableOrdinaryFile(item6.Target) || !string.Equals(ComputeSha256(item6.Target), item6.After, StringComparison.OrdinalIgnoreCase))
							{
								flag2 = false;
								continue;
							}
							File.Delete(item6.Target);
							goto IL_08b5;
							IL_08b5:
							if (item6.OriginalMoved)
							{
								File.Move(item6.Undo ?? throw new IOException("Missing rollback path."), item6.Target, overwrite: false);
							}
						}
						catch
						{
							flag2 = false;
						}
					}
				}
				return Fail("没有完成卸载：" + ex2.Message + (flag2 ? "。没有留下部分替换，原备份仍在。" : "。有文件无法安全复原，已保留恢复文件和清单。"));
			}
			finally
			{
				foreach (RestoreComponentChange item7 in list)
				{
					if (item7.Stage != null)
					{
						try
						{
							File.Delete(item7.Stage);
						}
						catch
						{
						}
					}
					if (flag && item7.Undo != null)
					{
						try
						{
							File.Delete(item7.Undo);
						}
						catch
						{
						}
					}
				}
				if (!flag)
				{
					foreach (string item8 in list2.AsEnumerable().Reverse())
					{
						try
						{
							Directory.Delete(item8, recursive: false);
						}
						catch
						{
						}
					}
				}
			}
		}
	}

	private static string ResolveRestoreChild(string root, string relative)
	{
		if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':'))
		{
			throw new IOException("卸载清单的路径格式不对。");
		}
		ReadOnlySpan<char> readOnlySpan = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
		char reference = Path.DirectorySeparatorChar;
		string text = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
		string fullPath = Path.GetFullPath(Path.Combine(text, relative));
		if (!fullPath.StartsWith(text, StringComparison.OrdinalIgnoreCase) || fullPath.Length <= text.Length)
		{
			throw new IOException("卸载清单的路径不在原目录。");
		}
		CheckPlainRestoreDirectory(Path.GetDirectoryName(fullPath) ?? throw new IOException("Missing parent directory."));
		return fullPath;
	}

	private static void CheckPlainRestoreDirectory(string dir)
	{
		string? text = dir;
		while (!string.IsNullOrEmpty(text))
		{
			try
			{
				FileAttributes attributes = File.GetAttributes(text);
				if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
				{
					throw new IOException("卸载目录不是可安全访问的普通目录。");
				}
			}
			catch (FileNotFoundException)
			{
			}
			catch (DirectoryNotFoundException)
			{
			}
			text = Path.GetDirectoryName(text);
		}
	}

	private static bool IsRestorableOrdinaryFile(string path)
	{
		try
		{
			return (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
		}
		catch
		{
			return false;
		}
	}

	private static bool IsGameRunningInDirectory(GameEntry game, string targetDir)
	{
		ReadOnlySpan<char> readOnlySpan = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetDir));
		char reference = Path.DirectorySeparatorChar;
		string value = string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference));
		object? obj;
		if (!string.IsNullOrWhiteSpace(game.InstallDirectory))
		{
			ReadOnlySpan<char> readOnlySpan2 = Path.TrimEndingDirectorySeparator(Path.GetFullPath(game.InstallDirectory));
			reference = Path.DirectorySeparatorChar;
			obj = string.Concat(readOnlySpan2, new ReadOnlySpan<char>(ref reference));
		}
		else
		{
			obj = null;
		}
		string? text = (string?)obj;
		string? text2 = ((!string.IsNullOrWhiteSpace(game.MainExecutablePath)) ? Path.GetFileNameWithoutExtension(game.MainExecutablePath) : null);
		try
		{
			System.Diagnostics.Process[] processes = System.Diagnostics.Process.GetProcesses();
			foreach (System.Diagnostics.Process process in processes)
			{
				using (process)
				{
					if (process.Id == Environment.ProcessId)
					{
						continue;
					}
					string? text3 = null;
					try
					{
						text3 = process.MainModule?.FileName;
					}
					catch
					{
					}
					if (!string.IsNullOrWhiteSpace(text3))
					{
						if (text3.StartsWith(value, StringComparison.OrdinalIgnoreCase))
						{
							return true;
						}
						if (text != null && text3.StartsWith(text, StringComparison.OrdinalIgnoreCase))
						{
							return true;
						}
					}
					else if (!string.IsNullOrWhiteSpace(text2) && string.Equals(process.ProcessName, text2, StringComparison.OrdinalIgnoreCase))
					{
						return true;
					}
				}
			}
		}
		catch
		{
		}
		return false;
	}

	private static InjectionResult RestoreExternalOptiScalerSafely(GameEntry game, string target, ExternalOptiScalerInfo external, CancellationToken ct)
	{
		List<string> list = new List<string>();
		foreach (string detectedProxyFile in external.DetectedProxyFiles)
		{
			string text = Path.Combine(target, detectedProxyFile);
			if (File.Exists(text) && IsRestorableOrdinaryFile(text) && LooksLikeOptiScaler(text))
			{
				list.Add(text);
			}
		}
		// No ownership proof for adjacent INIs, libraries or plugins.
        if (list.Count == 0)
		{
			return Fail("未找到可确认属于外部 OptiScaler 的文件，没有改动游戏目录。");
		}
		foreach (string item in list)
		{
			ct.ThrowIfCancellationRequested();
			if ((File.GetAttributes(item) & FileAttributes.ReadOnly) != 0)
			{
				return Fail("文件为只读，无法卸载：" + Path.GetFileName(item) + "。");
			}
			try
			{
				using (new FileStream(item, FileMode.Open, FileAccess.Read, FileShare.None))
				{
				}
			}
			catch (IOException)
			{
				return Fail("检测到游戏正在运行或文件被占用，请先关闭游戏后再点「还原纯净原版」。");
			}
		}
		var moved = new List<(string Original,string Backup)>();
        string quarantine = Path.Combine(target,".maxtool-restore-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(quarantine);
            CheckPlainRestoreDirectory(quarantine);
            foreach(var path in list)
            {
                ct.ThrowIfCancellationRequested();
                if (!IsRestorableOrdinaryFile(path) || !LooksLikeOptiScaler(path)) throw new IOException("文件身份发生变化");
                var backup=Path.Combine(quarantine, Path.GetFileName(path));
                File.Move(path,backup);
                moved.Add((path,backup));
            }
            return new InjectionResult {Success=true, Message=$"已移出 {moved.Count} 个已确认的外部 OP 主文件，其他附件不变，备份：{quarantine}"};
        }
        catch(Exception ex)
        {
            bool complete=true;
            foreach(var pair in moved.AsEnumerable().Reverse())
            {
                try { File.Move(pair.Backup,pair.Original); }
                catch { complete=false; }
            }
            return Fail("卸载未完成："+ex.Message+(complete?"，已撤销本次改动":"，请手动恢复："+quarantine));
        }
    }

    private static void TryDeleteEmptyDir(string dir)
	{
		try
		{
			if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
			{
				Directory.Delete(dir, recursive: false);
			}
		}
		catch
		{
		}
	}
}
