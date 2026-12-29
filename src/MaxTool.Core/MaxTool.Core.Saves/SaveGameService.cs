using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaxTool.Core.Config;
using MaxTool.Core.Models;
using Microsoft.Win32;

namespace MaxTool.Core.Saves;

public sealed class SaveGameService
{
	private sealed record BackupInput(string FullPath, string EntryName, long Length, DateTime ModifiedUtc);

	private sealed record RestoreItem(int Scope, string Target, string? Extracted, DateTime? ModifiedUtc)
	{
		public FileAttributes? Attributes { get; set; }

		public string? OriginalHash { get; set; }

		public string? BackupHash { get; init; }

		public DateTime? OriginalModifiedUtc { get; set; }
	}

	private sealed record RestoreRecoveryNotice(string State, string Message, bool CanRetry);

	private sealed class RestoreJournal
	{
		public int Version { get; init; } = 1;


		public string Id { get; init; } = "";


		public string GameId { get; init; } = "";


		public string? SnapshotId { get; init; }

		public string[] Roots { get; init; } = Array.Empty<string>();


		public RestoreJournalItem[] Items { get; init; } = Array.Empty<RestoreJournalItem>();

	}

	private sealed class RestoreJournalItem
	{
		public int Scope { get; init; }

		public string Relative { get; init; } = "";


		public string Nonce { get; init; } = "";


		public string? OldHash { get; init; }

		public string? NewHash { get; init; }

		public FileAttributes? OldAttributes { get; init; }
	}

	private sealed record RestoreJournalPath(RestoreJournalItem Item, string Target, string Pending, string Undo);

	private sealed record RestoreFacts(string? Current, string? Pending, string? Undo);

	private const int MaxFilesPerBackup = 20000;

	private const int MaxScanFilesPerPath = 20000;

	private const string ManifestName = "_manifest.json";

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = true,
		WriteIndented = true
	};

	private static readonly string[] ForbiddenRoots = new string[5] { "C:\\Windows", "C:\\Program Files", "C:\\Program Files (x86)", "C:\\ProgramData", "C:\\Windows\\System32" };

	private readonly object _gate = new object();

	private readonly string _configPath;

	private SaveConfig _config;

	private volatile SaveConfig _persistedConfig; // immutable after publication; do not mutate this graph

	private static readonly (Environment.SpecialFolder Folder, string Sub, string Label)[] ReverseRoots = new(Environment.SpecialFolder, string, string)[5]
	{
		(Environment.SpecialFolder.ApplicationData, string.Empty, "AppData\\Roaming"),
		(Environment.SpecialFolder.LocalApplicationData, string.Empty, "AppData\\Local"),
		(Environment.SpecialFolder.Personal, "My Games", "Documents\\My Games"),
		(Environment.SpecialFolder.UserProfile, "Saved Games", "Saved Games"),
		(Environment.SpecialFolder.Personal, string.Empty, "Documents")
	};

	private static readonly (string Sub, string Reason)[] EngineTemplates = new(string, string)[4]
	{
		("{name}\\Saved\\SaveGames", "UE 存档模板"),
		("{name}\\Saved\\Saves", "UE 存档模板"),
		("{name}\\Saves", "通用存档子目录"),
		("{name}\\savegames", "通用存档子目录")
	};

	private const string BundleManifestName = "maxsave.json";

	private const long MaxBundleBytes = 8589934592L;

	private const string DpapiPrefix = "dpapi:";

	private const string RestoreIdleMessage = "无法确认游戏已退出，未覆盖存档。请手动退出该游戏后重试。";

	private const string PlanLeaf = "plan.json";

	private const string ApplyingLeaf = "applying";

	private const string CommittedLeaf = "committed";

	private const string RevertedLeaf = "reverted";

	private const long MaxRecoveryPlanBytes = 67108864L;

	private RestoreRecoveryNotice? _restoreRecoveryNotice;

	private string? _lastRecoveryFailure;

	private DateTimeOffset _lastRecoveryLog;

	private static readonly string RecoveryNeededText = "发现未结束的存档还原。请先退出对应游戏，接回原存档目录，再到存档管理重试。为保护旧档，暂不进行备份、还原或清理。";

	public string RootDirectory { get; }

	public string BackupRoot { get; private set; }

	public bool IsBackupRootCustom => !string.IsNullOrWhiteSpace(_config.CustomBackupRoot);

	public string ConfigPath => _configPath;

	private string RestoreJournalRoot => Path.Combine(RootDirectory, "restore-transactions");

	internal static bool IsRestoreTransactionSidecar(string name)
	{
		if (!name.StartsWith(".maxtool-restore-", StringComparison.Ordinal) || ((name.Length != ".maxtool-restore-".Length + 32 + 5 || !name.EndsWith(".undo", StringComparison.Ordinal)) && (name.Length != ".maxtool-restore-".Length + 32 + 8 || !name.EndsWith(".pending", StringComparison.Ordinal))))
		{
			return false;
		}
		return IsRestoreNonce(name.AsSpan(".maxtool-restore-".Length, 32));
	}

	private static bool IsRestoreNonce(ReadOnlySpan<char> text)
	{
		if (text.Length != 32)
		{
			return false;
		}
		ReadOnlySpan<char> readOnlySpan = text;
		for (int i = 0; i < readOnlySpan.Length; i++)
		{
			bool flag;
			switch (readOnlySpan[i])
			{
			case '0':
			case '1':
			case '2':
			case '3':
			case '4':
			case '5':
			case '6':
			case '7':
			case '8':
			case '9':
			case 'a':
			case 'b':
			case 'c':
			case 'd':
			case 'e':
			case 'f':
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag)
			{
				return false;
			}
		}
		return true;
	}

	private static void RequireAvailableSaveRoot(string root)
	{
		CheckPlainParents(root, includeLeaf: true);
		if (!Directory.Exists(root))
		{
			throw new DirectoryNotFoundException("至少一个已配置的存档目录当前不可用，请重新连接或核对路径");
		}
	}

	private static List<BackupInput> CaptureBackupInventory(IReadOnlyList<string> roots, out bool sawRestoreSidecars)
	{
		List<BackupInput> list = new List<BackupInput>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		sawRestoreSidecars = false;
		for (int i = 0; i < roots.Count; i++)
		{
			string text = roots[i];
			RequireAvailableSaveRoot(text);
			Stack<string> stack = new Stack<string>();
			stack.Push(text);
			string? result;
			while (stack.TryPop(out result))
			{
				FileAttributes attributes = File.GetAttributes(result);
				if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
				{
					throw new IOException("存档子目录在读写期间发生变化");
				}
				foreach (string item in Directory.EnumerateFileSystemEntries(result))
				{
					FileAttributes attributes2 = File.GetAttributes(item);
					if ((attributes2 & FileAttributes.ReparsePoint) != 0)
					{
						continue;
					}
					if ((attributes2 & FileAttributes.Directory) != 0)
					{
						stack.Push(item);
						continue;
					}
					if (IsRestoreTransactionSidecar(Path.GetFileName(item)))
					{
						sawRestoreSidecars = true;
						continue;
					}
					if (list.Count >= 20000)
					{
						throw new IOException($"存档文件超过 {20000} 个上限，不能生成只备份一部分的包");
					}
					if (!hashSet.Add(item))
					{
						throw new IOException("配置的存档目录有重叠，同一文件不能重复备份");
					}
					FileInfo fileInfo = new FileInfo(item);
					string value = Path.GetRelativePath(text, item).Replace('\\', '/');
					list.Add(new BackupInput(item, $"p{i}/{value}", fileInfo.Length, fileInfo.LastWriteTimeUtc));
				}
			}
			RequireAvailableSaveRoot(text);
		}
		return list;
	}

	private static void EnsureUnchangedBackupInventory(IReadOnlyList<string> roots, IReadOnlyCollection<BackupInput> before, out bool sawRestoreSidecars)
	{
		List<BackupInput> list = CaptureBackupInventory(roots, out sawRestoreSidecars);
		Dictionary<string, BackupInput> byEntry = before.ToDictionary<BackupInput, string>((BackupInput x) => x.EntryName, StringComparer.OrdinalIgnoreCase);
		if (list.Count != before.Count || list.Any((BackupInput x) => !byEntry.TryGetValue(x.EntryName, out BackupInput? value) || x.Length != value.Length || x.ModifiedUtc != value.ModifiedUtc || !SamePath(x.FullPath, value.FullPath)))
		{
			throw new IOException("打包期间存档清单变了，未发布不完整备份");
		}
	}

	private static void AddBackupEntry(ZipArchive zip, BackupInput item)
	{
		CheckPlainParents(item.FullPath, includeLeaf: false);
		FileInfo fileInfo = new FileInfo(item.FullPath);
		if (!IsOrdinaryFile(item.FullPath) || fileInfo.Length != item.Length || fileInfo.LastWriteTimeUtc != item.ModifiedUtc)
		{
			throw new IOException("存档仍在写入：" + fileInfo.Name);
		}
		ZipArchiveEntry zipArchiveEntry = zip.CreateEntry(item.EntryName, CompressionLevel.Optimal);
		DateTime dateTime = item.ModifiedUtc.ToLocalTime();
		int year = dateTime.Year;
		if (year >= 1980 && year <= 2107)
		{
			zipArchiveEntry.LastWriteTime = dateTime;
		}
		using Stream destination = zipArchiveEntry.Open();
		using FileStream fileStream = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
		fileStream.CopyTo(destination);
		fileInfo.Refresh();
		if (!fileInfo.Exists || fileStream.Position != item.Length || fileInfo.Length != item.Length || fileInfo.LastWriteTimeUtc != item.ModifiedUtc)
		{
			throw new IOException("存档仍在写入：" + fileInfo.Name);
		}
	}

	public SaveGameService(string? appDataRoot = null)
	{
		RootDirectory = Path.Combine(MaxToolPaths.ResolveAppDataRoot(appDataRoot), "Saves");
		BackupRoot = Path.Combine(RootDirectory, "backups");
		_configPath = Path.Combine(RootDirectory, "config.json");
		try
		{
			Directory.CreateDirectory(RootDirectory);
			Directory.CreateDirectory(BackupRoot);
		}
		catch
		{
		}
		_config = LoadConfig();
		_persistedConfig = CloneConfig(_config);
		if (!string.IsNullOrWhiteSpace(_config.CustomBackupRoot))
		{
			// A disconnected custom drive is still the selected library, never redirect to the default.
			BackupRoot = _config.CustomBackupRoot.Trim();
		}
		NoticePendingAtStartup();
	}

	private bool _configUnreadable;

	private SaveConfig LoadConfig()
	{
		if (TryReadConfiguration(_configPath, out SaveConfig config))
		{
			return config;
		}
		if (TryReadConfiguration(_configPath + ".bak", out SaveConfig config2))
		{
			return config2;
		}
		_configUnreadable = File.Exists(_configPath) || File.Exists(_configPath + ".bak");
		return new SaveConfig();
	}

	private static bool TryReadConfiguration(string path, out SaveConfig config)
	{
		config = new SaveConfig();
		try
		{
			if (!File.Exists(path))
			{
				return false;
			}
			SaveConfig? saveConfig = JsonSerializer.Deserialize<SaveConfig>(File.ReadAllText(path), JsonOptions);
			if (saveConfig == null)
			{
				return false;
			}
			Normalize(saveConfig);
			config = saveConfig;
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static SaveConfig CloneConfig(SaveConfig value)
	{
		return JsonSerializer.Deserialize<SaveConfig>(JsonSerializer.Serialize(value, JsonOptions), JsonOptions) ?? throw new InvalidOperationException("无法复制存档设置");
	}

	private static void Normalize(SaveConfig cfg)
	{
		SaveConfig saveConfig = cfg;
		if (saveConfig.Games == null)
		{
			List<SaveGameTarget> list2 = (saveConfig.Games = new List<SaveGameTarget>());
		}
		saveConfig = cfg;
		if (saveConfig.Cloud == null)
		{
			SaveCloudConfig saveCloudConfig2 = (saveConfig.Cloud = new SaveCloudConfig());
		}
		cfg.MaxBackupsPerGame = Math.Clamp(cfg.MaxBackupsPerGame, 1, 200);
		if (!double.IsFinite(cfg.MaxTotalSizeGbPerGame) || cfg.MaxTotalSizeGbPerGame <= 0.0)
		{
			cfg.MaxTotalSizeGbPerGame = 4.0;
		}
		cfg.MaxTotalSizeGbPerGame = Math.Clamp(cfg.MaxTotalSizeGbPerGame, 0.1, 200.0);
		cfg.AutoOnExitDelaySeconds = Math.Clamp(cfg.AutoOnExitDelaySeconds, 0, 300);
		cfg.AutoTimedIntervalMinutes = Math.Clamp(cfg.AutoTimedIntervalMinutes, 5, 1440);
		cfg.AutoWatchDebounceSeconds = Math.Clamp(cfg.AutoWatchDebounceSeconds, 10, 3600);
		foreach (SaveGameTarget game in cfg.Games)
		{
			game.Paths = (from p in game.Paths ?? new List<string>()
				where !string.IsNullOrWhiteSpace(p)
				select p.Trim()).Distinct<string>(StringComparer.OrdinalIgnoreCase).ToList();
		}
	}

	private bool PersistLocked(out string? error, bool disconnecting = false)
	{
		string text = _configPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
		string text2 = _configPath + "." + Guid.NewGuid().ToString("N") + ".backup-tmp";
		try
		{
			Directory.CreateDirectory(RootDirectory);
			if (_configUnreadable)
				throw new IOException("存档规则读取失败，已保留原文件，请修复后重启");
			SaveConfig saveConfig = CloneConfig(_config);
			WriteDurableText(text, JsonSerializer.Serialize(saveConfig, JsonOptions));
			if (!TryReadConfiguration(text, out SaveConfig config))
			{
				throw new IOException("写好的设置无法读回");
			}
			if (disconnecting || TryReadConfiguration(_configPath, out config))
			{
				SaveConfig saveConfig2 = CloneConfig(disconnecting ? saveConfig : _persistedConfig);
				saveConfig2.Cloud.User = string.Empty;
				saveConfig2.Cloud.Password = string.Empty;
				WriteDurableText(text2, JsonSerializer.Serialize(saveConfig2, JsonOptions));
				File.Move(text2, _configPath + ".bak", overwrite: true);
			}
			File.Move(text, _configPath, overwrite: true);
			_persistedConfig = saveConfig;
			error = null;
			return true;
		}
		catch (Exception ex)
		{
			_config = CloneConfig(_persistedConfig);
			error = "保存配置失败（保留上次已保存设置）：" + ex.Message;
			return false;
		}
		finally
		{
			TryDeleteFile(text);
			TryDeleteFile(text2);
		}
	}

	private static void WriteDurableText(string path, string text)
	{
		using FileStream fileStream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
		fileStream.Write(Encoding.UTF8.GetBytes(text));
		fileStream.Flush(flushToDisk: true);
	}

	public SaveConfig Snapshot()
	{
		lock (_gate)
		{
			return CloneConfig(_config);
		}
	}

	public object GetConfigPayload()
	{
		lock (_gate)
		{
			var games = _config.Games.Select(delegate(SaveGameTarget g)
			{
				List<SaveBackupRecord> list = ListBackupsLocked(g.GameId);
				return new
				{
					gameId = g.GameId,
					title = g.Title,
					paths = g.Paths,
					enabled = g.Enabled,
					autoBackupOnExit = g.AutoBackupOnExit,
					autoTimedBackup = g.AutoTimedBackup,
					autoWatchBackup = g.AutoWatchBackup,
					lastAutoBackupAt = g.LastAutoBackupAt,
					lastBackupAt = g.LastBackupAt,
					lastBackupBytes = g.LastBackupBytes,
					lastBackupId = g.LastBackupId,
					backupCount = list.Count,
					backupBytes = list.Sum((SaveBackupRecord r) => r.SizeBytes)
				};
			}).ToList();
			return new
			{
				ok = true,
				root = RootDirectory,
				backupRoot = BackupRoot,
				backupRootIsCustom = IsBackupRootCustom,
				backupRootAvailable = !IsBackupRootCustom || (Path.IsPathFullyQualified(BackupRoot) && Directory.Exists(BackupRoot)),
				maxBackupsPerGame = _config.MaxBackupsPerGame,
				maxTotalSizeGbPerGame = _config.MaxTotalSizeGbPerGame,
				autoOnExitEnabled = _config.AutoOnExitEnabled,
				autoOnExitDelaySeconds = _config.AutoOnExitDelaySeconds,
				autoTimedEnabled = _config.AutoTimedEnabled,
				autoTimedIntervalMinutes = _config.AutoTimedIntervalMinutes,
				autoWatchEnabled = _config.AutoWatchEnabled,
				autoWatchDebounceSeconds = _config.AutoWatchDebounceSeconds,
				configUnreadable = _configUnreadable,
				restoreRecoveryNotice = _restoreRecoveryNotice,
				games = games
			};
		}
	}

	public SaveOperationResult SetTarget(string gameId, string title, IEnumerable<string>? paths, bool? enabled, bool? autoBackupOnExit, bool? autoTimedBackup = null, bool? autoWatchBackup = null, bool mergeScan = false)
	{
		string id = (gameId ?? string.Empty).Trim();
		if (id.Length == 0)
		{
			return Fail("缺少游戏 ID");
		}
		List<string> list = new List<string>();
		foreach (string item in paths ?? Enumerable.Empty<string>())
		{
			if (!string.IsNullOrWhiteSpace(item))
			{
				string? error;
				string? text = TryNormalizePath(item, out error);
				if (text == null)
				{
					return Fail(error ?? ("路径不可用：" + item));
				}
				if (!list.Contains<string>(text, StringComparer.OrdinalIgnoreCase))
				{
					list.Add(text);
				}
			}
		}
		lock (_gate)
		{
			string? why;
			using FileStream? fileStream = TryEnterSaveMutation(out why);
			if (fileStream == null)
			{
				return Fail(why);
			}
			if (list.Any(path => SaveLibraryOverlaps(path, BackupRoot)))
				return Fail("存档目录不能与备份库相同或互相包含，请另选目录。已有备份未动。");
			SaveGameTarget? saveGameTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, id, StringComparison.OrdinalIgnoreCase));
			if (saveGameTarget == null)
			{
				saveGameTarget = new SaveGameTarget
				{
					GameId = id
				};
				_config.Games.Add(saveGameTarget);
			}
			else if (mergeScan)
			{
				list = saveGameTarget.Paths.Concat(list).Distinct<string>(StringComparer.OrdinalIgnoreCase).ToList();
				title = saveGameTarget.Title;
				autoWatchBackup = null;
				enabled = (autoBackupOnExit = (autoTimedBackup = autoWatchBackup));
			}
			saveGameTarget.Title = (title ?? saveGameTarget.Title ?? string.Empty).Trim();
			saveGameTarget.Paths = list;
			if (enabled.HasValue)
			{
				saveGameTarget.Enabled = enabled.Value;
			}
			if (autoBackupOnExit.HasValue)
			{
				saveGameTarget.AutoBackupOnExit = autoBackupOnExit.Value;
			}
			if (autoTimedBackup.HasValue)
			{
				saveGameTarget.AutoTimedBackup = autoTimedBackup.Value;
			}
			if (autoWatchBackup.HasValue)
			{
				saveGameTarget.AutoWatchBackup = autoWatchBackup.Value;
			}
			if (!PersistLocked(out string? error2))
			{
				return Fail(error2);
			}
			return new SaveOperationResult
			{
				Ok = true,
				Message = ((list.Count == 0) ? "已保存，但还没有选存档目录" : $"已保存 {list.Count} 个存档目录")
			};
		}
	}

	public SaveOperationResult RemoveTarget(string gameId)
	{
		string gameId2 = gameId;
		lock (_gate)
		{
			string? why;
			using FileStream? fileStream = TryEnterSaveMutation(out why);
			if (fileStream == null)
			{
				return Fail(why);
			}
			int num = _config.Games.RemoveAll((SaveGameTarget g) => string.Equals(g.GameId, gameId2, StringComparison.OrdinalIgnoreCase));
			if (num > 0 && !PersistLocked(out string? error))
			{
				return Fail(error);
			}
			return new SaveOperationResult
			{
				Ok = (num > 0),
				Message = ((num > 0) ? "已移除存档配置" : "没有这个配置")
			};
		}
	}

	public SaveOperationResult SetGlobalLimits(int maxBackupsPerGame, double maxTotalSizeGbPerGame)
	{
		lock (_gate)
		{
			_config.MaxBackupsPerGame = Math.Clamp(maxBackupsPerGame, 1, 200);
			_config.MaxTotalSizeGbPerGame = Math.Clamp((double.IsFinite(maxTotalSizeGbPerGame) && maxTotalSizeGbPerGame > 0.0) ? maxTotalSizeGbPerGame : 4.0, 0.1, 200.0);
			if (!PersistLocked(out string? error))
			{
				return Fail(error);
			}
			return new SaveOperationResult
			{
				Ok = true,
				Message = $"已保存：每游戏最多 {_config.MaxBackupsPerGame} 份 / {_config.MaxTotalSizeGbPerGame:0.#} GB"
			};
		}
	}

	public SaveOperationResult SetAutoSettings(bool? onExit, int? onExitDelaySeconds, bool? timed, int? timedIntervalMinutes, bool? watch, int? watchDebounceSeconds)
	{
		lock (_gate)
		{
			if (onExit.HasValue)
			{
				_config.AutoOnExitEnabled = onExit.Value;
			}
			if (onExitDelaySeconds.HasValue)
			{
				_config.AutoOnExitDelaySeconds = Math.Clamp(onExitDelaySeconds.Value, 0, 300);
			}
			if (timed.HasValue)
			{
				_config.AutoTimedEnabled = timed.Value;
			}
			if (timedIntervalMinutes.HasValue)
			{
				_config.AutoTimedIntervalMinutes = Math.Clamp(timedIntervalMinutes.Value, 5, 1440);
			}
			if (watch.HasValue)
			{
				_config.AutoWatchEnabled = watch.Value;
			}
			if (watchDebounceSeconds.HasValue)
			{
				_config.AutoWatchDebounceSeconds = Math.Clamp(watchDebounceSeconds.Value, 10, 3600);
			}
			if (!PersistLocked(out string? error))
			{
				return Fail(error);
			}
			return new SaveOperationResult
			{
				Ok = true,
				Message = $"自动备份：退出后 {(_config.AutoOnExitEnabled ? "开" : "关")} / 定时 {(_config.AutoTimedEnabled ? (_config.AutoTimedIntervalMinutes + " 分") : "关")} / 变动 {(_config.AutoWatchEnabled ? (_config.AutoWatchDebounceSeconds + " 秒去抖") : "关")}"
			};
		}
	}

	public SaveOperationResult SetBackupRoot(string? custom)
	{
		lock (_gate)
		{
			string? why;
			using FileStream? fileStream = TryEnterSaveMutation(out why);
			return (fileStream == null) ? Fail(why) : MoveBackupLibrarySafely(custom);
		}
	}

	public (bool OnExitEnabled, int OnExitDelaySeconds, bool TimedEnabled, int TimedIntervalMinutes, bool WatchEnabled, int WatchDebounceSeconds, List<SaveGameTarget> Games) GetAutoState()
	{
		// Saving publishes a detached snapshot. Compression/rotation keeps exclusive mutation ownership.
		SaveConfig state = _persistedConfig;
		return (OnExitEnabled: state.AutoOnExitEnabled, OnExitDelaySeconds: state.AutoOnExitDelaySeconds, TimedEnabled: state.AutoTimedEnabled, TimedIntervalMinutes: state.AutoTimedIntervalMinutes, WatchEnabled: state.AutoWatchEnabled, WatchDebounceSeconds: state.AutoWatchDebounceSeconds, Games: state.Games.Select(CloneTarget).ToList());
	}

	private static SaveGameTarget CloneTarget(SaveGameTarget g)
	{
		return new SaveGameTarget
		{
			GameId = g.GameId,
			Title = g.Title,
			Paths = g.Paths.ToList(),
			Enabled = g.Enabled,
			AutoBackupOnExit = g.AutoBackupOnExit,
			AutoTimedBackup = g.AutoTimedBackup,
			AutoWatchBackup = g.AutoWatchBackup,
			LastBackupAt = g.LastBackupAt,
			LastBackupBytes = g.LastBackupBytes,
			LastBackupId = g.LastBackupId,
			LastAutoBackupAt = g.LastAutoBackupAt
		};
	}

	public void TouchAutoBackup(string gameId, DateTimeOffset at)
	{
		string gameId2 = gameId;
		lock (_gate)
		{
			SaveGameTarget? saveGameTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, gameId2, StringComparison.OrdinalIgnoreCase));
			if (saveGameTarget != null)
			{
				saveGameTarget.LastAutoBackupAt = at;
				PersistLocked(out string? _);
			}
		}
	}

	private static string? TryNormalizePath(string raw, out string? error)
	{
		error = null;
		string fullPath;
		try
		{
			fullPath = Path.GetFullPath(raw.Trim());
		}
		catch
		{
			error = "路径不合法：" + raw;
			return null;
		}
		if (fullPath.Length <= 3)
		{
			error = "不允许把盘符根目录当作存档目录";
			return null;
		}
		string[] forbiddenRoots = ForbiddenRoots;
		foreach (string text in forbiddenRoots)
		{
			ReadOnlySpan<char> readOnlySpan = text;
			char reference = Path.DirectorySeparatorChar;
			if ((fullPath.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase) || string.Equals(fullPath, text, StringComparison.OrdinalIgnoreCase)) && !fullPath.Contains("\\steam\\userdata\\", StringComparison.OrdinalIgnoreCase))
			{
				error = "系统目录不能当存档目录：" + fullPath;
				return null;
			}
		}
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
		string folderPath2 = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		forbiddenRoots = new string[4]
		{
			folderPath2,
			folderPath,
			Path.Combine(folderPath2, "Desktop"),
			Path.Combine(folderPath2, "Downloads")
		};
		foreach (string text2 in forbiddenRoots)
		{
			if (!string.IsNullOrWhiteSpace(text2) && string.Equals(fullPath.TrimEnd(Path.DirectorySeparatorChar), text2.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
			{
				error = "这个目录范围太大（整个用户目录/文档根），请选具体的游戏存档子目录";
				return null;
			}
		}
		if (!Directory.Exists(fullPath))
		{
			error = "目录不存在：" + fullPath;
			return null;
		}
		return fullPath.TrimEnd(Path.DirectorySeparatorChar);
	}

	public List<SavePathCandidate> DetectCandidates(GameEntry? game, string? titleOverride = null, string? installDirOverride = null, string? configuredGameId = null)
	{
		List<SavePathCandidate> list = new List<SavePathCandidate>();
		string text = (titleOverride ?? game?.Title ?? string.Empty).Trim();
		string text2 = (installDirOverride ?? game?.InstallDirectory ?? string.Empty).Trim();
		List<string> list2 = new List<string>();
		if (text.Length > 0)
		{
			list2.Add(text);
			list2.Add(text.Replace(" ", string.Empty));
			list2.Add(text.Replace(" ", "_"));
			list2.Add(text.Replace(" ", string.Empty).Replace(":", string.Empty).Replace("'", string.Empty));
		}
		if (text2.Length > 0)
		{
			try
			{
				string name = new DirectoryInfo(text2).Name;
				if (name.Length > 0)
				{
					list2.Add(name);
				}
			}
			catch
			{
			}
		}
		List<(string Base, string Reason)> bases = new List<(string, string)>();
		AddBase(Environment.SpecialFolder.ApplicationData, string.Empty, "AppData\\Roaming");
		AddBase(Environment.SpecialFolder.LocalApplicationData, string.Empty, "AppData\\Local");
		AddBase(Environment.SpecialFolder.Personal, "My Games", "Documents\\My Games");
		AddBase(Environment.SpecialFolder.UserProfile, "Saved Games", "Saved Games");
		AddBase(Environment.SpecialFolder.Personal, string.Empty, "Documents");
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<string> list3 = new List<string>();
		lock (_gate)
		{
			string? id = game?.Id ?? configuredGameId;
			SaveGameTarget? saveGameTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => !string.IsNullOrWhiteSpace(id) && string.Equals(g.GameId, id, StringComparison.OrdinalIgnoreCase));
			if (saveGameTarget != null)
			{
				list3.AddRange(saveGameTarget.Paths);
			}
		}
		foreach (string item4 in list2.Where((string n) => n.Length > 0).Distinct<string>(StringComparer.OrdinalIgnoreCase))
		{
			foreach (var (path, reason) in bases)
			{
				TryAddCandidate(Path.Combine(path, item4), reason, "通用路径", hashSet, list3, list);
				(string, string)[] engineTemplates = EngineTemplates;
				for (int i = 0; i < engineTemplates.Length; i++)
				{
					var (text3, reason2) = engineTemplates[i];
					TryAddCandidate(Path.Combine(path, text3.Replace("{name}", item4)), reason2, "引擎模板", hashSet, list3, list);
				}
			}
			if (text2.Length > 0)
			{
				string[] array = new string[7] { "save", "saves", "SaveData", "Save Games", "userdata", "UserData", "profile" };
				foreach (string path2 in array)
				{
					TryAddCandidate(Path.Combine(text2, path2), "游戏安装目录", "安装目录", hashSet, list3, list);
				}
			}
		}
		foreach (string item5 in EnumerateSteamUserDataPaths(game?.Id))
		{
			TryAddCandidate(item5, "Steam userdata", "steam-userdata", hashSet, list3, list);
		}
		foreach (string item6 in list3)
		{
			if (!hashSet.Contains(item6))
			{
				SavePathCandidate item3 = MeasurePath(item6, "已配置", selected: true, "已配置");
				list.Add(item3);
				hashSet.Add(item6);
			}
		}
		return (from c in list
			orderby c.Selected descending, c.Score descending, c.LastWriteAt ?? DateTimeOffset.MinValue descending
			select c).ToList();
		void AddBase(Environment.SpecialFolder folder, string sub, string item2)
		{
			string folderPath = Environment.GetFolderPath(folder);
			if (!string.IsNullOrWhiteSpace(folderPath))
			{
				bases.Add((Path.Combine(folderPath, sub), item2));
			}
		}
	}

	public SaveScanAllResult ScanAllGames(IReadOnlyList<GameEntry>? games, int maxPerGame = 4, int minScore = 35)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();
		SaveScanAllResult saveScanAllResult = new SaveScanAllResult();
		if (games == null || games.Count == 0)
		{
			saveScanAllResult.Message = "游戏库是空的，先去「游戏海报库」点右上角「重扫目录」把游戏扫出来。";
			return saveScanAllResult;
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		lock (_gate)
		{
			foreach (SaveGameTarget game in _config.Games)
			{
				if (!string.IsNullOrWhiteSpace(game.GameId))
				{
					hashSet.Add(game.GameId);
				}
				foreach (string path in game.Paths)
				{
					string text = PathKey(path);
					if (text.Length > 0)
					{
						hashSet2.Add(text);
					}
				}
			}
		}
		List<SaveScanGameHit> list = new List<SaveScanGameHit>();
		List<GameEntry> list2 = new List<GameEntry>();
		foreach (GameEntry game2 in games)
		{
			if (game2 == null || string.IsNullOrWhiteSpace(game2.Id))
			{
				continue;
			}
			saveScanAllResult.ScannedGames++;
			if (hashSet.Contains(game2.Id))
			{
				saveScanAllResult.AlreadyConfigured++;
				continue;
			}
			List<SavePathCandidate> list3;
			try
			{
				list3 = (from c in DetectCandidates(game2)
					where c.Exists && !c.Selected && c.Score >= minScore
					orderby c.Score descending, c.LastWriteAt ?? DateTimeOffset.MinValue descending
					select c).Take(maxPerGame).ToList();
			}
			catch
			{
				list3 = new List<SavePathCandidate>();
			}
			if (list3.Count > 0)
			{
				list.Add(new SaveScanGameHit
				{
					GameId = game2.Id,
					Title = (string.IsNullOrWhiteSpace(game2.Title) ? game2.Id : game2.Title),
					InstallDirectory = (game2.InstallDirectory ?? string.Empty),
					Candidates = list3,
					BestSource = list3[0].Source
				});
			}
			else
			{
				list2.Add(game2);
			}
		}
		if (list2.Count > 0)
		{
			Dictionary<string, List<string>> index;
			try
			{
				index = BuildReverseIndex();
			}
			catch
			{
				index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
			}
			foreach (GameEntry item in list2)
			{
				List<SavePathCandidate> list4;
				try
				{
					list4 = MatchReverse(index, item, hashSet2, maxPerGame);
				}
				catch
				{
					list4 = new List<SavePathCandidate>();
				}
				if (list4.Count != 0)
				{
					saveScanAllResult.ReverseHits += list4.Count;
					list.Add(new SaveScanGameHit
					{
						GameId = item.Id,
						Title = (string.IsNullOrWhiteSpace(item.Title) ? item.Id : item.Title),
						InstallDirectory = (item.InstallDirectory ?? string.Empty),
						Candidates = list4,
						BestSource = "反向匹配"
					});
				}
			}
		}
		saveScanAllResult.Games = list.OrderByDescending((SaveScanGameHit h) => (h.Candidates.Count > 0) ? h.Candidates[0].Score : 0).ThenBy<SaveScanGameHit, string>((SaveScanGameHit h) => h.Title, StringComparer.OrdinalIgnoreCase).ToList();
		saveScanAllResult.HitGames = saveScanAllResult.Games.Count;
		saveScanAllResult.HitPaths = saveScanAllResult.Games.Sum((SaveScanGameHit h) => h.Candidates.Count);
		saveScanAllResult.Ok = true;
		saveScanAllResult.ElapsedMs = stopwatch.ElapsedMilliseconds;
		saveScanAllResult.Message = ((saveScanAllResult.HitPaths == 0) ? $"扫了 {saveScanAllResult.ScannedGames} 个游戏，没找到新的候选存档目录。可以到某个游戏的「配置」里手动添加路径。" : $"扫了 {saveScanAllResult.ScannedGames} 个游戏，{saveScanAllResult.HitGames} 个有候选目录，共 {saveScanAllResult.HitPaths} 条。勾选后点卡片上的「加入」保存。");
		return saveScanAllResult;
	}

	private static Dictionary<string, List<string>> BuildReverseIndex()
	{
		Dictionary<string, List<string>> index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
		int num = 6000;
		(Environment.SpecialFolder, string, string)[] reverseRoots = ReverseRoots;
		for (int i = 0; i < reverseRoots.Length; i++)
		{
			(Environment.SpecialFolder, string, string) tuple = reverseRoots[i];
			Environment.SpecialFolder item = tuple.Item1;
			string item2 = tuple.Item2;
			string folderPath = Environment.GetFolderPath(item);
			if (string.IsNullOrWhiteSpace(folderPath))
			{
				continue;
			}
			string path = (string.IsNullOrWhiteSpace(item2) ? folderPath : Path.Combine(folderPath, item2));
			if (!Directory.Exists(path))
			{
				continue;
			}
			string[] directories;
			try
			{
				directories = Directory.GetDirectories(path);
			}
			catch
			{
				continue;
			}
			string[] array = directories;
			foreach (string text in array)
			{
				if (--num <= 0)
				{
					break;
				}
				Put(text);
				if (!string.Equals(item2, "My Games", StringComparison.Ordinal))
				{
					continue;
				}
				string[] directories2;
				try
				{
					directories2 = Directory.GetDirectories(text);
				}
				catch
				{
					continue;
				}
				string[] array2 = directories2;
				foreach (string text2 in array2)
				{
					if (--num <= 0)
					{
						break;
					}
					string fileName = Path.GetFileName(text2);
					if (fileName.Equals("Saved", StringComparison.OrdinalIgnoreCase) || fileName.Equals("Saves", StringComparison.OrdinalIgnoreCase) || fileName.Equals("SaveGames", StringComparison.OrdinalIgnoreCase) || fileName.Equals("savegames", StringComparison.OrdinalIgnoreCase))
					{
						Put(text2);
					}
				}
			}
		}
		return index;
		void Put(string dir)
		{
			string text3 = NameKey(Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar)));
			if (text3.Length >= 3)
			{
				if (!index.TryGetValue(text3, out List<string>? value))
				{
					value = new List<string>();
					index[text3] = value;
				}
				if (!value.Contains<string>(dir, StringComparer.OrdinalIgnoreCase))
				{
					value.Add(dir);
				}
			}
		}
	}

	private static List<SavePathCandidate> MatchReverse(Dictionary<string, List<string>> index, GameEntry game, HashSet<string> configuredPaths, int maxPerGame)
	{
		List<SavePathCandidate> list = new List<SavePathCandidate>();
		if (index.Count == 0)
		{
			return list;
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string item in NameVariants(game))
		{
			string text = NameKey(item);
			if (text.Length < 3)
			{
				continue;
			}
			foreach (KeyValuePair<string, List<string>> item2 in index)
			{
				int val;
				if (string.Equals(item2.Key, text, StringComparison.OrdinalIgnoreCase))
				{
					val = 62;
				}
				else if (text.Length >= 5 && item2.Key.Contains(text, StringComparison.OrdinalIgnoreCase))
				{
					val = 48;
				}
				else
				{
					if (item2.Key.Length < 5 || !text.Contains(item2.Key, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					val = 44;
				}
				foreach (string item3 in item2.Value)
				{
					if (hashSet.Add(item3) && !configuredPaths.Contains(PathKey(item3)))
					{
						string fileName = Path.GetFileName(item3.TrimEnd(Path.DirectorySeparatorChar));
						SavePathCandidate savePathCandidate = MeasurePath(item3, "同名目录 · " + fileName, selected: false, "反向匹配");
						savePathCandidate.Score = Math.Max(savePathCandidate.Score, val);
						if (savePathCandidate.Exists)
						{
							list.Add(savePathCandidate);
						}
					}
				}
			}
		}
		return (from c in list
			orderby c.Score descending, c.FileCount descending
			select c).ThenBy<SavePathCandidate, string>((SavePathCandidate c) => c.Path, StringComparer.OrdinalIgnoreCase).Take(maxPerGame).ToList();
	}

	private static IEnumerable<string> NameVariants(GameEntry game)
	{
		HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string obj = game.Title ?? string.Empty;
		Add(obj);
		Add(obj.Replace(" ", string.Empty));
		Add(obj.Replace(" ", "_"));
		Add(obj.Replace(":", string.Empty).Replace("'", string.Empty).Replace(" ", string.Empty));
		string text = game.InstallDirectory ?? string.Empty;
		if (text.Length > 0)
		{
			try
			{
				Add(new DirectoryInfo(text).Name);
			}
			catch
			{
			}
		}
		return set;
		void Add(string? raw)
		{
			if (!string.IsNullOrWhiteSpace(raw))
			{
				string text2 = raw.Trim();
				if (text2.Length >= 3)
				{
					set.Add(text2);
				}
			}
		}
	}

	private static string NameKey(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return string.Empty;
		}
		StringBuilder stringBuilder = new StringBuilder(raw.Length);
		foreach (char c in raw)
		{
			if (char.IsLetterOrDigit(c))
			{
				stringBuilder.Append(char.ToLowerInvariant(c));
			}
		}
		return stringBuilder.ToString();
	}

	private static string PathKey(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return string.Empty;
		}
		try
		{
			return Path.GetFullPath(raw.Trim()).TrimEnd(Path.DirectorySeparatorChar).ToLowerInvariant();
		}
		catch
		{
			return raw.Trim().ToLowerInvariant();
		}
	}

	private static IEnumerable<string> EnumerateSteamUserDataPaths(string? gameId)
	{
		if (string.IsNullOrWhiteSpace(gameId))
		{
			yield break;
		}
		string text = gameId.Trim();
		if (!text.StartsWith("steam:", StringComparison.OrdinalIgnoreCase))
		{
			yield break;
		}
		string text2 = text;
		string appId = text2.Substring(6, text2.Length - 6).Trim();
		if (appId.Length == 0 || !appId.All(char.IsDigit))
		{
			yield break;
		}
		foreach (string item in EnumerateSteamRoots())
		{
			string path = Path.Combine(item, "userdata");
			if (!Directory.Exists(path))
			{
				continue;
			}
			string[] directories;
			try
			{
				directories = Directory.GetDirectories(path);
			}
			catch
			{
				continue;
			}
			string[] array = directories;
			for (int i = 0; i < array.Length; i++)
			{
				string text3 = Path.Combine(array[i], appId);
				if (Directory.Exists(text3))
				{
					yield return text3;
				}
			}
		}
	}

	private static IEnumerable<string> EnumerateSteamRoots()
	{
		List<string> list = new List<string>();
		foreach (string? item in ReadSteamRootsFromRegistry())
		{
			if (!string.IsNullOrWhiteSpace(item))
			{
				list.Add(item);
			}
		}
		foreach (string item2 in list.ToList())
		{
			string path = Path.Combine(item2, "steamapps", "libraryfolders.vdf");
			try
			{
				if (!File.Exists(path))
				{
					continue;
				}
				foreach (string item3 in File.ReadLines(path))
				{
					if (item3.IndexOf("\"path\"", StringComparison.OrdinalIgnoreCase) < 0)
					{
						continue;
					}
					string[] array = item3.Split('"', StringSplitOptions.RemoveEmptyEntries);
					if (array.Length >= 2)
					{
						string text = array[^1].Replace("\\\\", "\\").Trim();
						if (text.Length > 0)
						{
							list.Add(text);
						}
					}
				}
			}
			catch
			{
			}
		}
		return (from r in list
			select r.Trim().TrimEnd(Path.DirectorySeparatorChar) into r
			where r.Length > 0 && Directory.Exists(r)
			select r).Distinct<string>(StringComparer.OrdinalIgnoreCase);
	}

	private static IEnumerable<string?> ReadSteamRootsFromRegistry()
	{
		yield return TryReadRegistryValue("Software\\Valve\\Steam", "SteamPath", RegistryHive.CurrentUser) ?? TryReadRegistryValue("SOFTWARE\\WOW6432Node\\Valve\\Steam", "InstallPath", RegistryHive.LocalMachine) ?? TryReadRegistryValue("SOFTWARE\\Valve\\Steam", "InstallPath", RegistryHive.LocalMachine);
	}

	private static string? TryReadRegistryValue(string subKey, string valueName, RegistryHive hive)
	{
		try
		{
			using RegistryKey registryKey = RegistryKey.OpenBaseKey(hive, RegistryView.Default);
			using RegistryKey? registryKey2 = registryKey.OpenSubKey(subKey);
			if (registryKey2?.GetValue(valueName) is string { Length: >0 } text)
			{
				return text.Replace('/', '\\').TrimEnd('\\');
			}
		}
		catch
		{
		}
		return null;
	}

	private void TryAddCandidate(string path, string reason, string source, HashSet<string> seen, List<string> configured, List<SavePathCandidate> results)
	{
		string text;
		try
		{
			text = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
		}
		catch
		{
			return;
		}
		if (Directory.Exists(text) && seen.Add(text))
		{
			results.Add(MeasurePath(text, reason, configured.Contains<string>(text, StringComparer.OrdinalIgnoreCase), source));
		}
	}

	private static SavePathCandidate MeasurePath(string path, string reason, bool selected, string source)
	{
		SavePathCandidate candidate = new SavePathCandidate
		{
			Path = path,
			Reason = reason,
			Selected = selected,
			Source = source
		};
		try
		{
			FileAttributes attributes = File.GetAttributes(path);
			candidate.Exists = (attributes & FileAttributes.Directory) != 0;
			candidate.ProbeState = (candidate.Exists ? "present" : "missing");
			if (!candidate.Exists)
			{
				return candidate;
			}
			if ((attributes & FileAttributes.ReparsePoint) != 0)
			{
				candidate.ProbeState = "partial";
				return candidate;
			}
		}
		catch (FileNotFoundException)
		{
			candidate.ProbeState = "missing";
			return candidate;
		}
		catch (DirectoryNotFoundException)
		{
			candidate.ProbeState = "missing";
			return candidate;
		}
		catch (Exception ex3) when (((ex3 is IOException || ex3 is UnauthorizedAccessException || ex3 is ArgumentException || ex3 is NotSupportedException || ex3 is SecurityException) ? 1 : 0) != 0)
		{
			return candidate;
		}
		try
		{
			DirectoryInfo directoryInfo = new DirectoryInfo(path);
			candidate.LastWriteAt = ((directoryInfo.LastWriteTimeUtc == DateTime.MinValue) ? null : new DateTimeOffset?(new DateTimeOffset(directoryInfo.LastWriteTimeUtc, TimeSpan.Zero)));
		}
		catch
		{
		}
		long num = 0L;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		bool flag = false;
		try
		{
			foreach (FileInfo item in EnumerateFilesSafe(path, 20000, delegate
			{
				candidate.ProbeState = "partial";
			}))
			{
				num += item.Length;
				num2++;
				if (num2 <= 200 && IsLikelySaveExtension(item.Extension))
				{
					num3++;
				}
				if (IsCloudSyncMetadata(item.Name))
				{
					num4++;
				}
				else
				{
					flag = true;
				}
				if (num2 >= 20000)
				{
					candidate.ProbeState = "partial";
					break;
				}
			}
		}
		catch
		{
			candidate.ProbeState = "partial";
		}
		candidate.SizeBytes = num;
		candidate.FileCount = num2;
		bool cloudCacheOnly = num2 > 0 && !flag && num4 == num2 && num2 <= 8;
		candidate.Score = ScoreCandidate(source, selected, num2, num, num3, candidate.LastWriteAt, path, cloudCacheOnly);
		return candidate;
	}

	private static bool IsCloudSyncMetadata(string fileName)
	{
		if (string.IsNullOrEmpty(fileName))
		{
			return false;
		}
		if (fileName.Equals("remotecache.vdf", StringComparison.OrdinalIgnoreCase) || fileName.Equals("steam_autocloud.vdf", StringComparison.OrdinalIgnoreCase) || fileName.Equals("appinfo.vdf", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		string extension = Path.GetExtension(fileName);
		if (!extension.Equals(".vdf", StringComparison.OrdinalIgnoreCase))
		{
			return extension.Equals(".url", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static bool IsLikelySaveExtension(string ext)
	{
		if (string.IsNullOrEmpty(ext))
		{
			return false;
		}
		if (!ext.Equals(".sav", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".sl2", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".es3", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".dat", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".db", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".json", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".xml", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".profile", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".ini", StringComparison.OrdinalIgnoreCase))
		{
			return ext.Equals(".slot", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	private static int ScoreCandidate(string source, bool selected, int fileCount, long size, int saveExtHits, DateTimeOffset? lastWrite, string path, bool cloudCacheOnly = false)
	{
		int num = 20;
		if (selected)
		{
			num = 100;
		}
		else if (source.StartsWith("steam-userdata", StringComparison.OrdinalIgnoreCase))
		{
			num += ((saveExtHits > 0) ? 45 : 5);
		}
		else if (source.StartsWith("引擎模板", StringComparison.OrdinalIgnoreCase))
		{
			num += 20;
		}
		else if (source.StartsWith("安装目录", StringComparison.OrdinalIgnoreCase))
		{
			num -= 20;
		}
		if (fileCount > 0)
		{
			num += 10;
		}
		if (fileCount > 0 && fileCount <= 3000)
		{
			num += 5;
		}
		if (fileCount > 20000)
		{
			num -= 25;
		}
		if (saveExtHits > 0)
		{
			num += Math.Min(20, saveExtHits);
		}
		if (size > 0 && size <= 4294967296L)
		{
			num += 5;
		}
		if (lastWrite.HasValue && DateTimeOffset.UtcNow - lastWrite.Value < TimeSpan.FromDays(30.0))
		{
			num += 10;
		}
		string[] array = new string[3] { "\\steamapps\\", "\\Windows\\", "\\Program Files" };
		foreach (string value in array)
		{
			if (path.Contains(value, StringComparison.OrdinalIgnoreCase))
			{
				num -= 30;
			}
		}
		if (cloudCacheOnly)
		{
			num -= 35;
		}
		return Math.Clamp(num, 0, 100);
	}

	internal SaveOperationResult? TryAutoBackup(SaveGameTarget snapshot, SaveAutoBackupService.TriggerSource source, string reason)
	{
		lock (_gate)
		{
			var game = _config.Games.FirstOrDefault(g => string.Equals(g.GameId, snapshot.GameId, StringComparison.OrdinalIgnoreCase));
			if (game == null || !game.Enabled || !game.Paths.SequenceEqual(snapshot.Paths, StringComparer.OrdinalIgnoreCase)) return null;
			bool enabled = source switch
			{
				SaveAutoBackupService.TriggerSource.Exit => _config.AutoOnExitEnabled && game.AutoBackupOnExit,
				SaveAutoBackupService.TriggerSource.Timed => _config.AutoTimedEnabled && game.AutoTimedBackup,
				SaveAutoBackupService.TriggerSource.Watch => _config.AutoWatchEnabled && game.AutoWatchBackup,
				_ => false
			};
			return enabled ? CreateBackup(game.GameId, "auto", reason, allowSuspicious: false) : null;
		}
	}

	public SaveOperationResult CreateBackup(string gameId, string kind = "manual", string? label = null, bool allowSuspicious = true)
	{
		lock (_gate)
		{
			string? why;
			using FileStream? fileStream = TryEnterSaveMutation(out why);
			return (fileStream == null) ? Fail(why) : CreateBackupCore(gameId, kind, label, allowSuspicious, enforceRetention: true);
		}
	}

	private SaveOperationResult CreateBackupCore(string gameId, string kind, string? label, bool allowSuspicious, bool enforceRetention)
	{
		string gameId2 = gameId;
		SaveGameTarget? target;
		int maxBackupsPerGame;
		double maxTotalSizeGbPerGame;
		string backupRoot;
		lock (_gate)
		{
			target = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, gameId2, StringComparison.OrdinalIgnoreCase));
			maxBackupsPerGame = _config.MaxBackupsPerGame;
			maxTotalSizeGbPerGame = _config.MaxTotalSizeGbPerGame;
			backupRoot = BackupRoot;
		}
		if (target == null)
		{
			return Fail("这个游戏还没有配置存档目录");
		}
		if (target.Paths.Count == 0)
		{
			return Fail("没有选存档目录，先探测或手动添加一个");
		}
		List<string> list;
		List<BackupInput> list2;
		bool sawRestoreSidecars;
		try
		{
			list = target.Paths.Select(CanonicalDirectory).ToList();
			if (list.Any(root => SaveLibraryOverlaps(root, backupRoot)))
				return Fail("存档目录与备份库重叠，请先移动备份库或修改存档目录。已有备份未动。");
			list2 = CaptureBackupInventory(list, out sawRestoreSidecars);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) ? 1 : 0) != 0)
		{
			return Fail("存档备份不完整，未发布新包、未清理旧备份：" + ex.Message);
		}
		bool flag = string.Equals(kind?.Trim(), "auto", StringComparison.OrdinalIgnoreCase);
		if (flag && sawRestoreSidecars)
		{
			return Fail("自动备份已暂停：发现没有对应活动还原记录的历史恢复旁件。未生成新包，已有备份及旁件未动。");
		}
		if (list2.Count == 0)
		{
			return Fail("存档目录是空的，没东西可备份");
		}
		long num = list2.Sum((BackupInput f) => f.Length);
		if (num > (long)(maxTotalSizeGbPerGame * 1024.0 * 1024.0 * 1024.0))
		{
			return Fail($"存档体积 {(double)num / 1024.0 / 1024.0:0} MB 超过单游戏上限 {maxTotalSizeGbPerGame:0.#} GB，先在设置里调大");
		}
		int num2;
		object? obj;
		if (list2.Count <= 8)
		{
			num2 = (list2.All((BackupInput f) => IsCloudSyncMetadata(Path.GetFileName(f.FullPath))) ? 1 : 0);
			if (num2 != 0)
			{
				obj = "这些文件全是 Steam 云同步元数据（vdf），不是游戏存档。多半是探测选错了目录，请点「配置」手动指定真实存档路径后重新备份。";
				goto IL_027a;
			}
		}
		else
		{
			num2 = 0;
		}
		obj = null;
		goto IL_027a;
		IL_027a:
		string? text = (string?)obj;
		if (num2 != 0 && !allowSuspicious)
		{
			return Fail("这些目录里只有 Steam 云同步元数据，没有真存档，本次自动备份已跳过。请到「存档管理 → 配置」里手动指定真实存档路径。");
		}
		string path = SanitizeSegment(target.GameId);
		string text2 = Path.Combine(backupRoot, path);
		string text3 = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 10);
		string text4 = Path.Combine(text2, text3 + ".zip");
		string text5 = text4 + ".partial";
		bool flag2 = false;
		int num3 = 0;
		try
		{
			Directory.CreateDirectory(text2);
			using (ZipArchive zipArchive = ZipFile.Open(text5, ZipArchiveMode.Create))
			{
				foreach (BackupInput item in list2)
				{
					AddBackupEntry(zipArchive, item);
					num3++;
				}
				var value = new
				{
					version = 1,
					gameId = target.GameId,
					title = target.Title,
					createdAt = DateTimeOffset.Now,
					sourcePaths = list,
					totalBytes = num,
					fileCount = num3,
					kind = (string.IsNullOrWhiteSpace(kind) ? "manual" : kind),
					label = label
				};
				using Stream stream = zipArchive.CreateEntry("_manifest.json", CompressionLevel.Optimal).Open();
				using StreamWriter streamWriter = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
				streamWriter.Write(JsonSerializer.Serialize(value, JsonOptions));
			}
			if (num3 == 0 || num3 != list2.Count)
			{
				throw new IOException("存档清单有变化或为空，未发布不完整的备份");
			}
			using (ZipArchive zipArchive2 = ZipFile.OpenRead(text5))
			{
				int num4 = 0;
				Dictionary<string, BackupInput> dictionary = list2.ToDictionary<BackupInput, string>((BackupInput x) => x.EntryName, StringComparer.OrdinalIgnoreCase);
				long num5 = 0L;
				byte[] array = new byte[81920];
				foreach (ZipArchiveEntry entry in zipArchive2.Entries)
				{
					bool flag3 = string.Equals(entry.FullName, "_manifest.json", StringComparison.OrdinalIgnoreCase);
					using Stream stream2 = entry.Open();
					uint num6 = uint.MaxValue;
					long num7 = 0L;
					int num8;
					while ((num8 = stream2.Read(array, 0, array.Length)) != 0)
					{
						num7 += num8;
						if (!flag3 && (num5 += num8) > (long)(maxTotalSizeGbPerGame * 1024.0 * 1024.0 * 1024.0))
						{
							throw new IOException("备份读回体积超过已设置上限");
						}
						num6 = Crc32Update(num6, array, num8);
					}
					if ((num6 ^ 0xFFFFFFFFu) != entry.Crc32 || num7 != entry.Length)
					{
						throw new IOException("备份压缩内容校验失败");
					}
					if (!flag3)
					{
						if (!dictionary.Remove(entry.FullName, out var value2) || value2.Length != num7)
						{
							throw new IOException("备份来源清单与压缩内容不一致");
						}
						num4++;
					}
				}
				if (num4 != num3 || dictionary.Count != 0 || num5 != num || zipArchive2.GetEntry("_manifest.json") == null)
				{
					throw new IOException("备份文件清单与压缩内容不一致");
				}
			}
			using (FileStream fileStream = new FileStream(text5, FileMode.Open, FileAccess.Write, FileShare.None))
			{
				fileStream.Flush(flushToDisk: true);
			}
			EnsureUnchangedBackupInventory(list, list2, out var sawRestoreSidecars2);
			sawRestoreSidecars = sawRestoreSidecars || sawRestoreSidecars2;
			if (flag && sawRestoreSidecars)
			{
				return Fail("自动备份已暂停：发现没有对应活动还原记录的历史恢复旁件。未生成新包，已有备份及旁件未动。");
			}
			File.Move(text5, text4, overwrite: false);
			flag2 = true;
		}
		catch (Exception ex2)
		{
			if (flag2)
			{
				TryDeleteFile(text4);
			}
			return Fail("打包失败，未清理旧备份：" + ex2.Message);
		}
		finally
		{
			TryDeleteFile(text5);
		}
		long length = new FileInfo(text4).Length;
		SaveBackupRecord record = new SaveBackupRecord
		{
			Id = text3,
			GameId = target.GameId,
			GameTitle = target.Title,
			CreatedAt = DateTimeOffset.Now,
			SizeBytes = length,
			FileCount = list2.Count,
			Kind = (string.IsNullOrWhiteSpace(kind) ? "manual" : kind),
			Label = label,
			ZipPath = text4,
			SourcePaths = list
		};
		int num9 = 0;
		string? text6 = null;
		lock (_gate)
		{
			List<SaveBackupRecord> list3 = ListBackupsLocked(target.GameId);
			list3.RemoveAll((SaveBackupRecord r) => string.Equals(r.Id, record.Id, StringComparison.OrdinalIgnoreCase));
			list3.Insert(0, record);
			if (!WriteIndexLocked(target.GameId, list3))
			{
				text6 = "（有效备份包已写好，但清单未更新；未清理旧包，稍后可由本地扫描找回）";
			}
			else if (enforceRetention && sawRestoreSidecars)
			{
				text6 = "（发现历史恢复旁件，仅备份本次且已排除旁件，未轮转旧包。）";
			}
			else if (enforceRetention && list.Any((string root) => !Directory.Exists(root)))
			{
				text6 = "（有存档目录刚刚离线，本次未轮转旧包）";
			}
			else if (enforceRetention)
			{
				num9 = RotateLocked(list3, maxBackupsPerGame, (long)(maxTotalSizeGbPerGame * 1024.0 * 1024.0 * 1024.0), record.Id);
				if (num9 > 0 && !WriteIndexLocked(target.GameId, list3))
				{
					text6 = "（清理后的清单未写成，下次读取会按实际文件核对）";
				}
				if (list3.Count > maxBackupsPerGame || list3.Sum((SaveBackupRecord r) => r.SizeBytes) > (long)(maxTotalSizeGbPerGame * 1024.0 * 1024.0 * 1024.0))
				{
					text6 += "（保留了新包及未能安全清理的旧包）";
				}
			}
			SaveGameTarget? saveGameTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, target.GameId, StringComparison.OrdinalIgnoreCase));
			if (saveGameTarget != null)
			{
				saveGameTarget.LastBackupAt = record.CreatedAt;
				saveGameTarget.LastBackupBytes = record.SizeBytes;
				saveGameTarget.LastBackupId = record.Id;
				if (!PersistLocked(out string? error))
				{
					text6 = (text6 ?? string.Empty) + "（配置落盘失败：" + error + "）";
				}
			}
		}
		return new SaveOperationResult
		{
			Ok = true,
			Message = $"已备份 {record.FileCount} 个文件，{FormatBytes(record.SizeBytes)}" + ((num9 > 0) ? $"，轮转删掉 {num9} 份旧备份" : string.Empty) + (text6 ?? string.Empty),
			Backup = record,
			RemovedOld = num9,
			Warning = (text != null || sawRestoreSidecars),
			WarningMessage = ((!sawRestoreSidecars) ? text : ((text == null) ? "发现历史恢复旁件，仅备份本次且已排除旁件，未轮转旧包。" : (text + " 发现历史恢复旁件，仅备份本次且已排除旁件，未轮转旧包。")))
		};
	}

	public List<SaveBackupRecord> ListBackups(string? gameId)
	{
		lock (_gate)
		{
			if (!string.IsNullOrWhiteSpace(gameId))
			{
				return ListBackupsLocked(gameId);
			}
			List<SaveBackupRecord> list = new List<SaveBackupRecord>();
			foreach (SaveGameTarget game in _config.Games)
			{
				list.AddRange(ListBackupsLocked(game.GameId));
			}
			return list.OrderByDescending((SaveBackupRecord r) => r.CreatedAt).ToList();
		}
	}

	private List<SaveBackupRecord> ListBackupsLocked(string gameId)
	{
		if (IsBackupRootCustom && (!Path.IsPathFullyQualified(BackupRoot) || !Directory.Exists(BackupRoot))) return new();
		string dir = Path.Combine(BackupRoot, SanitizeSegment(gameId));
		return (from r in ReadFolderBackups(gameId, dir)
			orderby r.CreatedAt descending
			select r).ToList();
	}

	private static List<SaveBackupRecord> ReadFolderBackups(string gameId, string dir)
	{
		Dictionary<string, SaveBackupRecord> dictionary = new Dictionary<string, SaveBackupRecord>(StringComparer.OrdinalIgnoreCase);
		if (!Directory.Exists(dir))
		{
			return new List<SaveBackupRecord>();
		}
		string path = Path.Combine(dir, "index.json");
		try
		{
			if (File.Exists(path))
			{
				foreach (SaveBackupRecord item in JsonSerializer.Deserialize<List<SaveBackupRecord>>(File.ReadAllText(path), JsonOptions) ?? new List<SaveBackupRecord>())
				{
					if (item == null || !IsBackupFileId(item.Id))
					{
						continue;
					}
					string text = Path.Combine(dir, item.Id + ".zip");
					if (IsOrdinaryFile(text) && !dictionary.ContainsKey(item.Id))
					{
						item.GameId = gameId;
						item.ZipPath = text;
						item.SizeBytes = new FileInfo(text).Length;
						SaveBackupRecord saveBackupRecord = item;
						if (saveBackupRecord.SourcePaths == null)
						{
							List<string> list2 = (saveBackupRecord.SourcePaths = new List<string>());
						}
						dictionary.Add(item.Id, item);
					}
				}
			}
		}
		catch
		{
		}
		foreach (string item2 in Directory.EnumerateFiles(dir, "*.zip", SearchOption.TopDirectoryOnly))
		{
			string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(item2);
			if (IsBackupFileId(fileNameWithoutExtension) && !dictionary.ContainsKey(fileNameWithoutExtension) && IsOrdinaryFile(item2))
			{
				SaveBackupRecord? saveBackupRecord2 = ReadBackupManifest(gameId, item2);
				if (saveBackupRecord2 != null)
				{
					dictionary.Add(fileNameWithoutExtension, saveBackupRecord2);
				}
			}
		}
		return dictionary.Values.ToList();
	}

	private static SaveBackupRecord? ReadBackupManifest(string gameId, string zipPath)
	{
		try
		{
			using ZipArchive zipArchive = ZipFile.OpenRead(zipPath);
			ZipArchiveEntry? entry = zipArchive.GetEntry("_manifest.json");
			if (entry == null || entry.Length > 1048576)
			{
				return null;
			}
			using Stream utf8Json = entry.Open();
			using JsonDocument jsonDocument = JsonDocument.Parse(utf8Json);
			JsonElement rootElement = jsonDocument.RootElement;
			List<string> list = new List<string>();
			if (TryGetJsonProp(rootElement, "sourcePaths", out var value) && value.ValueKind == JsonValueKind.Array)
			{
				foreach (JsonElement item in value.EnumerateArray())
				{
					if (item.ValueKind == JsonValueKind.String)
					{
						string? @string = item.GetString();
						if (@string != null && @string.Length > 0)
						{
							list.Add(@string);
						}
					}
				}
			}
			if (list.Count == 0)
			{
				return null;
			}
			return new SaveBackupRecord
			{
				Id = Path.GetFileNameWithoutExtension(zipPath),
				GameId = gameId,
				GameTitle = (JsonString(rootElement, "title") ?? string.Empty),
				CreatedAt = (JsonDate(rootElement, "createdAt") ?? new DateTimeOffset(File.GetLastWriteTime(zipPath))),
				SizeBytes = new FileInfo(zipPath).Length,
				FileCount = JsonInt(rootElement, "fileCount").GetValueOrDefault(),
				Kind = (JsonString(rootElement, "kind") ?? "manual"),
				Label = JsonString(rootElement, "label"),
				ZipPath = zipPath,
				SourcePaths = list
			};
		}
		catch
		{
			return null;
		}
	}

	private static bool IsBackupFileId(string? id)
	{
		if (!string.IsNullOrWhiteSpace(id) && id.Length <= 128 && id != "." && id != ".." && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
		{
			return string.Equals(Path.GetFileName(id), id, StringComparison.Ordinal);
		}
		return false;
	}

	private static bool IsOrdinaryFile(string path)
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

	private static bool TryGetJsonProp(JsonElement el, string name, out JsonElement value)
	{
		foreach (JsonProperty item in el.EnumerateObject())
		{
			if (string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
			{
				value = item.Value;
				return true;
			}
		}
		value = default(JsonElement);
		return false;
	}

	private static string? JsonString(JsonElement el, string name)
	{
		if (!TryGetJsonProp(el, name, out var value) || value.ValueKind != JsonValueKind.String)
		{
			return null;
		}
		return value.GetString();
	}

	private static int? JsonInt(JsonElement el, string name)
	{
		if (!TryGetJsonProp(el, name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var value2))
		{
			return null;
		}
		return value2;
	}

	private static DateTimeOffset? JsonDate(JsonElement el, string name)
	{
		if (!TryGetJsonProp(el, name, out var value) || value.ValueKind != JsonValueKind.String || !value.TryGetDateTimeOffset(out var value2))
		{
			return null;
		}
		return value2;
	}

	private bool WriteIndexLocked(string gameId, List<SaveBackupRecord> list)
	{
		try
		{
			WriteFolderIndex(Path.Combine(BackupRoot, SanitizeSegment(gameId)), list);
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static void WriteFolderIndex(string directory, List<SaveBackupRecord> list)
	{
		Directory.CreateDirectory(directory);
		string text = Path.Combine(directory, "index.json");
		string text2 = text + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			WriteDurableText(text2, JsonSerializer.Serialize(list, JsonOptions));
			File.Move(text2, text, overwrite: true);
		}
		finally
		{
			TryDeleteFile(text2);
		}
	}

	private static int RotateLocked(List<SaveBackupRecord> ordered, int maxBackups, long maxTotalBytes, string keepId)
	{
		long num = ordered.Sum((SaveBackupRecord row) => row.SizeBytes);
		int num2 = 0;
		int num3 = ordered.Count - 1;
		while (num3 >= 0 && ordered.Count > 1 && (ordered.Count > maxBackups || num > maxTotalBytes))
		{
			SaveBackupRecord saveBackupRecord = ordered[num3];
			if (!string.Equals(saveBackupRecord.Id, keepId, StringComparison.OrdinalIgnoreCase) && IsOrdinaryFile(saveBackupRecord.ZipPath) && TryDeleteFile(saveBackupRecord.ZipPath))
			{
				num -= saveBackupRecord.SizeBytes;
				ordered.RemoveAt(num3);
				num2++;
			}
			num3--;
		}
		return num2;
	}

	public SaveOperationResult PreviewRestore(string gameId, string backupId)
	{
		lock (_gate)
		{
			return RestoreFilesSafely(gameId, backupId, previewOnly: true);
		}
	}

	public SaveOperationResult RestoreBackup(string gameId, string backupId, string previewToken, Func<string, bool> gameConfirmedIdle)
	{
		ArgumentNullException.ThrowIfNull(gameConfirmedIdle, "gameConfirmedIdle");
		lock (_gate)
		{
			if (string.IsNullOrWhiteSpace(previewToken))
			{
				return Fail("请先打开恢复预演，再决定是否覆盖");
			}
			if (!gameConfirmedIdle(gameId))
			{
				return Fail("无法确认游戏已退出，未覆盖存档。请手动退出该游戏后重试。");
			}
			string? why;
			using FileStream? fileStream = TryEnterSaveMutation(out why);
			return (fileStream == null) ? Fail(why) : RestoreFilesSafely(gameId, backupId, previewOnly: false, previewToken, gameConfirmedIdle);
		}
	}

	public SaveOperationResult DeleteBackup(string gameId, string backupId)
	{
		string backupId2 = backupId;
		lock (_gate)
		{
			string? why;
			using FileStream? fileStream = TryEnterSaveMutation(out why);
			if (fileStream == null)
			{
				return Fail(why);
			}
			List<SaveBackupRecord> list = ListBackupsLocked(gameId);
			SaveBackupRecord? saveBackupRecord = list.FirstOrDefault((SaveBackupRecord r) => string.Equals(r.Id, backupId2, StringComparison.OrdinalIgnoreCase));
			if (saveBackupRecord == null)
			{
				return Fail("找不到这条备份");
			}
			if (!TryDeleteFile(saveBackupRecord.ZipPath))
			{
				return Fail("删除失败，文件可能被占用");
			}
			list.Remove(saveBackupRecord);
			WriteIndexLocked(gameId, list);
			return new SaveOperationResult
			{
				Ok = true,
				Message = "已删除这份备份"
			};
		}
	}

	public SaveVerifyResult VerifyBackup(string gameId, string backupId)
	{
		string backupId2 = backupId;
		SaveBackupRecord? saveBackupRecord;
		long val;
		lock (_gate)
		{
			saveBackupRecord = ListBackupsLocked(gameId).FirstOrDefault((SaveBackupRecord r) => string.Equals(r.Id, backupId2, StringComparison.OrdinalIgnoreCase));
			val = (long)(_config.MaxTotalSizeGbPerGame * 1024.0 * 1024.0 * 1024.0);
		}
		SaveVerifyResult saveVerifyResult = new SaveVerifyResult
		{
			BackupId = (backupId2 ?? string.Empty)
		};
		if (saveBackupRecord == null)
		{
			saveVerifyResult.Ok = false;
			saveVerifyResult.Message = "找不到这条备份记录（可能已被轮转删除）";
			return saveVerifyResult;
		}
		if (!File.Exists(saveBackupRecord.ZipPath))
		{
			saveVerifyResult.Ok = false;
			saveVerifyResult.Message = "备份文件已不存在";
			return saveVerifyResult;
		}
		try
		{
			InspectArchive(saveBackupRecord.ZipPath, gameId, saveBackupRecord.SourcePaths, Math.Max(val, 8589934592L), saveVerifyResult, fingerprint: false);
			saveVerifyResult.Ok = true;
			saveVerifyResult.Message = $"备份完好：{saveVerifyResult.Entries} 个条目，{FormatBytes(saveVerifyResult.Bytes)}";
		}
		catch (Exception ex)
		{
			saveVerifyResult.Ok = false;
			saveVerifyResult.BadEntries.Add(ex.Message);
			saveVerifyResult.Message = "备份未通过完整性校验：" + ex.Message;
		}
		return saveVerifyResult;
	}

	// Verify structure as well as bytes. Original releases may omit optional count/size fields.
	// The optional equality key describes the validated, mapped data, not ZIP order, timestamps or compression.
	private static string InspectArchive(string zip, string gameId, List<string>? expectedRoots, long maxBytes, SaveVerifyResult result, bool fingerprint)
	{
		using var archive = ZipFile.OpenRead(zip);
		var manifest = archive.GetEntry("_manifest.json") ?? throw new IOException("缺少备份清单");
		if (manifest.Length > 1048576 || archive.Entries.Count > 40001) throw new IOException("清单或条目数量超过界限");
		byte[] manifestBytes = new byte[checked((int)manifest.Length)];
		using (var stream = manifest.Open())
		{
			stream.ReadExactly(manifestBytes);
			if (stream.ReadByte() != -1 || (Crc32Update(uint.MaxValue, manifestBytes, manifestBytes.Length) ^ uint.MaxValue) != manifest.Crc32)
				throw new IOException("清单长度或CRC不符");
		}
		using var doc = JsonDocument.Parse(manifestBytes);
		var el = doc.RootElement;
		string? declaredGame = JsonString(el, "gameId");
		if (!string.IsNullOrWhiteSpace(declaredGame) && !string.Equals(declaredGame, gameId, StringComparison.OrdinalIgnoreCase))
			throw new IOException("游戏标识与备份记录不符");
		if (!TryGetJsonProp(el, "sourcePaths", out var paths) || paths.ValueKind != JsonValueKind.Array || paths.GetArrayLength() == 0)
			throw new IOException("缺少存档目录表");
		var roots = paths.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
		if (roots.Any(x => !Path.IsPathFullyQualified(x))) throw new IOException("存档目录无效");
		roots = roots.Select(CanonicalDirectory).ToArray();
		if (roots.Distinct(StringComparer.OrdinalIgnoreCase).Count() != roots.Length ||
			(expectedRoots is { Count: > 0 } && (expectedRoots.Count != roots.Length ||
			expectedRoots.Where((x, i) => !SamePath(CanonicalDirectory(x), roots[i]) && !SamePath(CanonicalDirectory(AdaptPathToCurrentUserIfNeeded(roots[i])), CanonicalDirectory(x))).Any())))
			throw new IOException("存档目录与索引不一致");
		var files = new SortedDictionary<string,string>(StringComparer.OrdinalIgnoreCase);
		byte[] buf = new byte[81920]; long total = 0;
		foreach (var entry in archive.Entries)
		{
			if (entry == manifest || entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
			string name = entry.FullName.Replace('\\','/');
			string[] parts = name.Split('/');
			if (files.Count >= 20000 || parts.Length < 2 || parts[0].Length < 2 || parts[0][0] != 'p' ||
				!int.TryParse(parts[0].Substring(1), out var scope) || scope < 0 || scope >= roots.Length ||
				parts[0] != "p" + scope || parts.Skip(1).Any(x => !ValidSaveSegment(x)) || IsRestoreTransactionSidecar(parts[^1]) || files.ContainsKey(name))
				throw new IOException("无效或重复的存档条目：" + name);
			uint crc = uint.MaxValue; long len = 0;
			using var hash = fingerprint ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
			using var stream = entry.Open(); int n;
			while ((n = stream.Read(buf,0,buf.Length)) > 0)
			{
				if ((total += n) > maxBytes) throw new IOException("还原后数据超过安全上限");
				len += n; crc = Crc32Update(crc,buf,n); hash?.AppendData(buf,0,n);
			}
			if (len != entry.Length || (crc ^ uint.MaxValue) != entry.Crc32) throw new IOException("条目长度或CRC不符：" + name);
			files.Add(name.ToUpperInvariant(), hash == null ? "" : Convert.ToHexString(hash.GetHashAndReset()));
		}
		if (files.Count == 0 ||
			(TryGetJsonProp(el,"fileCount",out var fc) && (!fc.TryGetInt32(out int count) || count != files.Count)) ||
			(TryGetJsonProp(el,"totalBytes",out var tb) && (!tb.TryGetInt64(out long size) || size != total)))
			throw new IOException("数据为空或清单数量/体积不匹配");
		result.Entries = files.Count + 1; result.Bytes = total;
		result.ManifestGameTitle = JsonString(el,"title"); result.ManifestCreatedAt = JsonDate(el,"createdAt");
		return fingerprint ? Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { gameId = gameId.ToUpperInvariant(), roots=roots.Select(x=>x.ToUpperInvariant()), files }))) : "";
	}

	private static string ConflictImportId(string id, string key, int attempt) => (id.Length > 75 ? id.Substring(0,75) : id) + "-imp-" + key.Substring(0,24).ToLowerInvariant() + (attempt==0 ? "" : "-" + attempt);

	private static uint Crc32Update(uint crc, byte[] data, int count)
	{
		for (int i = 0; i < count; i++)
		{
			crc ^= data[i];
			for (int j = 0; j < 8; j++)
			{
				crc = (((crc & (true ? 1u : 0u)) != 0) ? ((crc >> 1) ^ 0xEDB88320u) : (crc >> 1));
			}
		}
		return crc;
	}

	private static IEnumerable<FileInfo> EnumerateFilesSafe(string root, int limit, Action onIncomplete)
	{
		Stack<string> stack = new Stack<string>();
		stack.Push(root);
		int yielded = 0;
		while (stack.Count > 0)
		{
			string dir = stack.Pop();
			FileInfo[] files;
			try
			{
				files = new DirectoryInfo(dir).GetFiles("*", SearchOption.TopDirectoryOnly);
			}
			catch
			{
				onIncomplete();
				continue;
			}
			FileInfo[] array = files;
			FileInfo[] array2 = array;
			foreach (FileInfo fileInfo in array2)
			{
				if ((fileInfo.Attributes & FileAttributes.ReparsePoint) == 0)
				{
					yield return fileInfo;
					int num = yielded + 1;
					yielded = num;
					if (num >= limit)
					{
						yield break;
					}
				}
			}
			string[] directories;
			try
			{
				directories = Directory.GetDirectories(dir);
			}
			catch
			{
				onIncomplete();
				continue;
			}
			string[] array3 = directories;
			foreach (string text in array3)
			{
				try
				{
					if ((File.GetAttributes(text) & FileAttributes.ReparsePoint) != 0)
					{
						continue;
					}
				}
				catch
				{
					onIncomplete();
					continue;
				}
				stack.Push(text);
			}
		}
	}

	private static string SanitizeSegment(string raw)
	{
		StringBuilder stringBuilder = new StringBuilder();
		string text = raw ?? string.Empty;
		foreach (char c in text)
		{
			stringBuilder.Append((char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-') ? c : '_');
		}
		string text2 = stringBuilder.ToString().Trim('.');
		if (text2.Length != 0)
		{
			return text2;
		}
		return "unknown";
	}

	private static bool TryDeleteFile(string path)
	{
		try
		{
			if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
			{
				File.Delete(path);
			}
			return true;
		}
		catch
		{
			return false;
		}
	}

	public SaveBundleResult ExportBundle(string gameId, string destPath)
	{
		string gameId2 = gameId;
        string? ownedTemp = null;
		try
		{
			lock (_gate)
			{
				SaveGameTarget? saveGameTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, gameId2, StringComparison.OrdinalIgnoreCase));
				List<SaveBackupRecord> list = ListBackupsLocked(gameId2);
				if (list.Count == 0)
				{
					return FailBundle("这个游戏还没有备份，先备份一次再导出。");
				}
				string? directoryName = Path.GetDirectoryName(destPath);
				if (string.IsNullOrWhiteSpace(directoryName))
				{
					return FailBundle("目标路径不合法。");
				}
				Directory.CreateDirectory(directoryName);
				SaveBundleManifest saveBundleManifest = new SaveBundleManifest
				{
					GameId = gameId2,
					Title = (saveGameTarget?.Title ?? (string.IsNullOrWhiteSpace(list[0].GameTitle) ? gameId2 : list[0].GameTitle)),
					ExportedAt = DateTimeOffset.Now,
					Paths = (saveGameTarget?.Paths.ToList() ?? new List<string>()),
					AutoBackupOnExit = (saveGameTarget?.AutoBackupOnExit ?? false),
					AutoTimedBackup = (saveGameTarget?.AutoTimedBackup ?? false),
					AutoWatchBackup = (saveGameTarget?.AutoWatchBackup ?? false),
					Backups = list.ToList()
				};
				string text = Path.Combine(directoryName, Guid.NewGuid().ToString("N") + ".tmp");
				long num = 0L;
				int num2 = 0;
				using (FileStream stream = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				{
					ownedTemp = text;
                    using ZipArchive zipArchive = new ZipArchive(stream, ZipArchiveMode.Create);
					using (StreamWriter streamWriter = new StreamWriter(zipArchive.CreateEntry("maxsave.json", CompressionLevel.Optimal).Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
					{
						streamWriter.Write(JsonSerializer.Serialize(saveBundleManifest, JsonOptions));
					}
					foreach (SaveBackupRecord item in list)
					{
						if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.ZipPath) || !File.Exists(item.ZipPath))
						{
							continue;
						}
						long length = new FileInfo(item.ZipPath).Length;
						ZipArchiveEntry zipArchiveEntry = zipArchive.CreateEntry("backups/" + SanitizeSegment(item.Id) + ".zip", CompressionLevel.NoCompression);
						using (FileStream fileStream = File.OpenRead(item.ZipPath))
						{
							using Stream destination = zipArchiveEntry.Open();
							fileStream.CopyTo(destination);
						}
						num += length;
						num2++;
					}
				}
				if (num2 == 0)
				{
					TryDeleteFile(text);
					return FailBundle("备份文件都不在了，没法导出。");
				}
				File.Move(text, destPath, true);
                ownedTemp = null;
				return new SaveBundleResult
				{
					Ok = true,
					Message = $"已导出 {num2} 份备份（{FormatBytes(num)}）",
					Path = destPath,
					GameId = gameId2,
					GameTitle = saveBundleManifest.Title,
					Backups = num2,
					Bytes = num
				};
			}
		}
		catch (Exception ex)
		{
			return FailBundle("导出失败：" + ex.Message);
        }
        finally { if (ownedTemp != null) TryDeleteFile(ownedTemp); }
	}

	public SaveBundleResult ImportBundle(string bundlePath)
	{
		return ImportBundle(bundlePath, null);
	}

	private static string? ExtractUserRelativeSuffix(string? path)
	{
		if (string.IsNullOrWhiteSpace(path)) return null;
		string norm = path.Trim().Replace('/', '\\').TrimEnd('\\');
		int idx = norm.IndexOf("\\Users\\", StringComparison.OrdinalIgnoreCase);
		if (idx < 0) return null;
		int afterUsers = idx + "\\Users\\".Length;
		int nextSlash = norm.IndexOf('\\', afterUsers);
		if (nextSlash < 0 || nextSlash + 1 >= norm.Length) return null;
		return norm.Substring(nextSlash + 1);
	}

	public static string AdaptPathToCurrentUserIfNeeded(string rawPath)
	{
		if (string.IsNullOrWhiteSpace(rawPath)) return rawPath;
		try
		{
			if (Directory.Exists(rawPath)) return rawPath;
			string? suffix = ExtractUserRelativeSuffix(rawPath);
			if (!string.IsNullOrWhiteSpace(suffix))
			{
				string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
				if (!string.IsNullOrWhiteSpace(userProfile) && Directory.Exists(userProfile))
				{
					return Path.Combine(userProfile, suffix);
				}
			}
		}
		catch
		{
		}
		return rawPath;
	}

	private static string[]? TryMapCrossPcRoots(string[] sourceRoots, string[] configuredRoots)
	{
		if (sourceRoots.Length == 0 || configuredRoots.Length == 0) return null;
		string[] mapped = new string[sourceRoots.Length];
		HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		for (int i = 0; i < sourceRoots.Length; i++)
		{
			string src = sourceRoots[i];
			string? hit = configuredRoots.FirstOrDefault((string c) => SamePath(c, src) && !used.Contains(c));
			if (hit == null)
			{
				string? srcSuffix = ExtractUserRelativeSuffix(src);
				if (!string.IsNullOrWhiteSpace(srcSuffix))
				{
					hit = configuredRoots.FirstOrDefault((string c) =>
					{
						if (used.Contains(c)) return false;
						string? cSuffix = ExtractUserRelativeSuffix(c);
						return !string.IsNullOrWhiteSpace(cSuffix) && string.Equals(cSuffix, srcSuffix, StringComparison.OrdinalIgnoreCase);
					});
				}
			}
			if (hit == null && sourceRoots.Length == 1 && configuredRoots.Length == 1 && !used.Contains(configuredRoots[0]))
			{
				hit = configuredRoots[0];
			}
			if (hit == null)
			{
				string srcLeaf = Path.GetFileName(src.TrimEnd('\\', '/'));
				if (!string.IsNullOrWhiteSpace(srcLeaf))
				{
					string[] leafHits = configuredRoots.Where((string c) => !used.Contains(c) && string.Equals(Path.GetFileName(c.TrimEnd('\\', '/')), srcLeaf, StringComparison.OrdinalIgnoreCase)).ToArray();
					if (leafHits.Length == 1) hit = leafHits[0];
				}
			}
			if (hit == null) return null;
			mapped[i] = hit;
			used.Add(hit);
		}
		return mapped;
	}

	private SaveGameTarget? FindExistingGameForImportLocked(string? explicitTargetGameId, string? manifestGameId, string? title, List<string>? sourcePaths)
	{
		if (!string.IsNullOrWhiteSpace(explicitTargetGameId))
		{
			SaveGameTarget? byExplicit = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, explicitTargetGameId.Trim(), StringComparison.OrdinalIgnoreCase));
			if (byExplicit != null) return byExplicit;
		}
		if (!string.IsNullOrWhiteSpace(manifestGameId))
		{
			SaveGameTarget? byId = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, manifestGameId.Trim(), StringComparison.OrdinalIgnoreCase));
			if (byId != null) return byId;
		}
		if (!string.IsNullOrWhiteSpace(title))
		{
			string normTitle = title.Trim();
			SaveGameTarget[] byTitle = _config.Games.Where((SaveGameTarget g) => string.Equals((g.Title ?? "").Trim(), normTitle, StringComparison.OrdinalIgnoreCase)).ToArray();
			if (byTitle.Length == 1) return byTitle[0];
		}
		if (sourcePaths != null && sourcePaths.Count > 0)
		{
			HashSet<string> suffixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string sp in sourcePaths)
			{
				string? sfx = ExtractUserRelativeSuffix(sp);
				if (!string.IsNullOrWhiteSpace(sfx)) suffixes.Add(sfx);
			}
			if (suffixes.Count > 0)
			{
				SaveGameTarget[] bySuffix = _config.Games.Where((SaveGameTarget g) => (g.Paths ?? new List<string>()).Any((string gp) =>
				{
					string? gs = ExtractUserRelativeSuffix(gp);
					return !string.IsNullOrWhiteSpace(gs) && suffixes.Contains(gs);
				})).ToArray();
				if (bySuffix.Length == 1) return bySuffix[0];
			}
		}
		return null;
	}

	/// <summary>
	/// 跨电脑导入或还原时，若备份源目录与本机目标目录存在父子层级差（如 ...\Yinmi vs ...\Yinmi\SteamSaves），
	/// 自动计算需要剥离的多余外层前缀（防 SteamSaves\SteamSaves 套娃）或需要补齐的相对子目录前缀。
	/// </summary>
	public static void ResolveEntryPrefixAdjustment(string srcRoot, string dstRoot, IReadOnlyList<string> entryRelPaths, out string? stripPrefix, out string? prependPrefix)
	{
		stripPrefix = null;
		prependPrefix = null;
		if (entryRelPaths == null || entryRelPaths.Count == 0 || string.IsNullOrWhiteSpace(dstRoot))
		{
			return;
		}
		string srcNorm = string.IsNullOrWhiteSpace(srcRoot) ? string.Empty : CanonicalDirectory(srcRoot);
		string dstNorm = CanonicalDirectory(dstRoot);
		string? srcSfx = ExtractUserRelativeSuffix(srcNorm);
		string? dstSfx = ExtractUserRelativeSuffix(dstNorm);

		// MT2106-001 (P0): 同根或跨机同相对根目录还原时，严禁剥离与目标末级同名的合法子目录（如 slot\slot\state.sav）
		if (!string.IsNullOrWhiteSpace(srcNorm)
			&& string.Equals(srcNorm, dstNorm, StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		if (!string.IsNullOrWhiteSpace(srcSfx) && !string.IsNullOrWhiteSpace(dstSfx)
			&& string.Equals(srcSfx, dstSfx, StringComparison.OrdinalIgnoreCase))
		{
			return;
		}

		// 仅在规范根或跨用户的完整相对根确有父子关系时调整层级。
		// 不根据末级文件夹名猜测：改名迁移与旧包里同名子目录完全合法。
		if (string.IsNullOrWhiteSpace(srcNorm)) return;
		string source = srcNorm, destination = dstNorm;
		if (!string.IsNullOrWhiteSpace(srcSfx) && !string.IsNullOrWhiteSpace(dstSfx))
		{
			source = srcSfx;
			destination = dstSfx;
		}
		if (destination.StartsWith(source + "\\", StringComparison.OrdinalIgnoreCase))
		{
			string child = destination.Substring(source.Length + 1).Replace('\\', '/') + "/";
			if (!entryRelPaths.All(p => p.StartsWith(child, StringComparison.OrdinalIgnoreCase) && p.Length > child.Length))
				throw new IOException("目标目录只覆盖备份原目录的一部分，请选回对应父目录，未还原任何文件。");
			stripPrefix = child;
		}
		else if (source.StartsWith(destination + "\\", StringComparison.OrdinalIgnoreCase))
		{
			// 清单中的条目相对于源根，合法同名子目录也必须保留。
			prependPrefix = source.Substring(destination.Length + 1).Replace('\\', '/') + "/";
		}
	}

	public static string AdjustRelativePathWithPrefix(string relPath, string? stripPrefix, string? prependPrefix)
	{
		string norm = relPath.Replace('\\', '/').TrimStart('/');
		if (!string.IsNullOrEmpty(stripPrefix) && norm.StartsWith(stripPrefix, StringComparison.OrdinalIgnoreCase) && norm.Length > stripPrefix.Length)
		{
			norm = norm.Substring(stripPrefix.Length);
		}
		else if (!string.IsNullOrEmpty(prependPrefix))
		{
			norm = prependPrefix + norm;
		}
		return norm;
	}

	private bool RewriteAndValidateSingleBackupZip(string sourceZipPath, string destZipPath, string targetGameId, string targetTitle, List<string> configuredPaths, out List<string> effectivePaths, out int fileCount, out DateTimeOffset createdAt, out string kind, out string? label, out string? error)
	{
		effectivePaths = new List<string>();
		fileCount = 0;
		createdAt = DateTimeOffset.Now;
		kind = "import";
		label = null;
		error = null;
		string tempOut = destZipPath + ".import-" + Guid.NewGuid().ToString("N");
		try
		{
			long maxBytes = Math.Max(8589934592L, (long)(Math.Clamp(_config.MaxTotalSizeGbPerGame, 1.0, 8.0) * 1024.0 * 1024.0 * 1024.0));
			using ZipArchive srcZip = ZipFile.OpenRead(sourceZipPath);
			ZipArchiveEntry? manifestEntry = srcZip.GetEntry("_manifest.json");
			if (manifestEntry == null || manifestEntry.Length > 1048576)
			{
				error = "备份缺少有效清单文件。";
				return false;
			}
			List<string> srcPaths = new List<string>();
			string? origGameId = null;
			using (Stream ms = manifestEntry.Open())
			using (JsonDocument doc = JsonDocument.Parse(ms))
			{
				JsonElement rootEl = doc.RootElement;
				origGameId = JsonString(rootEl, "gameId");
				createdAt = JsonDate(rootEl, "createdAt") ?? DateTimeOffset.Now;
				kind = JsonString(rootEl, "kind") ?? "import";
				label = JsonString(rootEl, "label");
				if (TryGetJsonProp(rootEl, "sourcePaths", out var spEl) && spEl.ValueKind == JsonValueKind.Array)
				{
					foreach (JsonElement item in spEl.EnumerateArray())
					{
						if (item.ValueKind == JsonValueKind.String)
						{
							string? s = item.GetString();
							if (!string.IsNullOrWhiteSpace(s)) srcPaths.Add(s.Trim());
						}
					}
				}
			}
			if (srcPaths.Count == 0)
			{
				error = "备份清单里没有记录源目录。";
				return false;
			}
			string[] canonicalSrc = srcPaths.Select(CanonicalDirectory).ToArray();
			string[] canonicalCfg = configuredPaths.Where((string p) => !string.IsNullOrWhiteSpace(p)).Select(CanonicalDirectory).ToArray();
			string[]? mapped = TryMapCrossPcRoots(canonicalSrc, canonicalCfg);
			effectivePaths = (mapped != null ? mapped.ToList() : srcPaths.Select(AdaptPathToCurrentUserIfNeeded).ToList());

			// 先统计每个 scope 的相对路径列表，判断是否存在跨机父子目录套娃或错层
			List<string>[] relByScope = new List<string>[effectivePaths.Count];
			for (int si = 0; si < effectivePaths.Count; si++) relByScope[si] = new List<string>();
			foreach (ZipArchiveEntry entry in srcZip.Entries)
			{
				if (entry == manifestEntry || entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
				string normName = entry.FullName.Replace('\\', '/');
				int slash = normName.IndexOf('/');
				if (slash > 1 && normName[0] == 'p' && int.TryParse(normName.Substring(1, slash - 1), out var sIdx) && sIdx >= 0 && sIdx < effectivePaths.Count)
				{
					relByScope[sIdx].Add(normName.Substring(slash + 1));
				}
			}
			string?[] stripByScope = new string?[effectivePaths.Count];
			string?[] prependByScope = new string?[effectivePaths.Count];
			bool anyPrefixAdjusted = false;
			for (int si = 0; si < effectivePaths.Count; si++)
			{
				ResolveEntryPrefixAdjustment(si < canonicalSrc.Length ? canonicalSrc[si] : string.Empty, effectivePaths[si], relByScope[si], out stripByScope[si], out prependByScope[si]);
				if (!string.IsNullOrEmpty(stripByScope[si]) || !string.IsNullOrEmpty(prependByScope[si]))
				{
					anyPrefixAdjusted = true;
				}
			}

			bool needsRewrite = anyPrefixAdjusted
				|| !string.Equals(origGameId ?? "", targetGameId, StringComparison.OrdinalIgnoreCase)
				|| effectivePaths.Count != srcPaths.Count
				|| effectivePaths.Where((string p, int idx) => !SamePath(p, srcPaths[idx])).Any();

			byte[] buf = new byte[81920];
			long totalBytes = 0L;
			int entriesCount = 0;
			foreach (ZipArchiveEntry entry in srcZip.Entries)
			{
				if (entry == manifestEntry || entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
				if (++entriesCount > 20000)
				{
					error = "备份文件数超过安全上限（20000）。";
					return false;
				}
				string normName = entry.FullName.Replace('\\', '/');
				int slash = normName.IndexOf('/');
				if (slash <= 1 || normName[0] != 'p' || !int.TryParse(normName.Substring(1, slash - 1), out var scopeIdx) || scopeIdx < 0 || scopeIdx >= effectivePaths.Count)
				{
					error = "备份条目格式不受支持。";
					return false;
				}
				string[] segs = normName.Substring(slash + 1).Split('/');
				if (segs.Any((string seg) => !ValidSaveSegment(seg)) || IsRestoreTransactionSidecar(segs[^1]))
				{
					error = "备份包含不安全的文件名或还原临时文件。";
					return false;
				}
				using Stream es = entry.Open();
				uint crc = uint.MaxValue;
				long len = 0L;
				int n;
				while ((n = es.Read(buf, 0, buf.Length)) != 0)
				{
					len += n;
					totalBytes += n;
					if (totalBytes > maxBytes)
					{
						error = "备份解压总大小超过上限。";
						return false;
					}
					crc = Crc32Update(crc, buf, n);
				}
				if ((crc ^ 0xFFFFFFFFu) != entry.Crc32 || len != entry.Length)
				{
					error = "备份文件已损坏（CRC 校验失败）。";
					return false;
				}
			}
			if (entriesCount == 0)
			{
				error = "备份包内没有任何存档文件。";
				return false;
			}
			fileCount = entriesCount;

			if (!needsRewrite)
			{
				File.Copy(sourceZipPath, tempOut, overwrite: true);
			}
			else
			{
				using (ZipArchive dstZip = ZipFile.Open(tempOut, ZipArchiveMode.Create))
				{
					foreach (ZipArchiveEntry entry in srcZip.Entries)
					{
						if (entry == manifestEntry || entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
						string normEntry = entry.FullName.Replace('\\', '/');
						int sPos = normEntry.IndexOf('/');
						string targetEntryName = normEntry;
						if (sPos > 1 && normEntry[0] == 'p' && int.TryParse(normEntry.Substring(1, sPos - 1), out var sIdx) && sIdx >= 0 && sIdx < effectivePaths.Count)
						{
							string adjustedRel = AdjustRelativePathWithPrefix(normEntry.Substring(sPos + 1), stripByScope[sIdx], prependByScope[sIdx]);
							targetEntryName = $"p{sIdx}/{adjustedRel}";
						}
						ZipArchiveEntry dstEntry = dstZip.CreateEntry(targetEntryName, CompressionLevel.Optimal);
						dstEntry.LastWriteTime = entry.LastWriteTime;
						using Stream srcStream = entry.Open();
						using Stream dstStream = dstEntry.Open();
						srcStream.CopyTo(dstStream);
					}
					var newManifest = new
					{
						version = 1,
						gameId = targetGameId,
						title = targetTitle,
						createdAt = createdAt,
						sourcePaths = effectivePaths,
						totalBytes = totalBytes,
						fileCount = entriesCount,
						kind = kind,
						label = label
					};
					using Stream mOut = dstZip.CreateEntry("_manifest.json", CompressionLevel.Optimal).Open();
					using StreamWriter sw = new StreamWriter(mOut, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
					sw.Write(JsonSerializer.Serialize(newManifest, JsonOptions));
				}
			}
			File.Move(tempOut, destZipPath, overwrite: false);
			return true;
		}
		catch (Exception ex)
		{
			error = ex.Message;
			return false;
		}
		finally
		{
			TryDeleteFile(tempOut);
		}
	}

	private SaveBundleResult ImportRawPlainZipLocked(string bundlePath, SaveGameTarget target, string? confirmedWrapperRoot)
	{
		if (target.Paths == null || target.Paths.Count == 0 || string.IsNullOrWhiteSpace(target.Paths[0]))
		{
			return FailBundle("该游戏还没配置存档目录，请先配置并保存存档目录后再导入普通压缩包。");
		}
		string primaryRoot = CanonicalDirectory(target.Paths[0]);
		if (target.Paths.Any(path => SaveLibraryOverlaps(path, BackupRoot)))
			return FailBundle("存档目录与备份库重叠，请先选择独立目录。");
		string leafName = Path.GetFileName(primaryRoot.TrimEnd('\\', '/'));
		string dirPath = Path.Combine(BackupRoot, SanitizeSegment(target.GameId));
		Directory.CreateDirectory(dirPath);
		string backupId = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-imp-" + Guid.NewGuid().ToString("N").Substring(0, 8);
		string destZip = Path.Combine(dirPath, backupId + ".zip");
		string tempZip = destZip + ".partial";
		try
		{
			long maxBytes = Math.Max(8589934592L, (long)(Math.Clamp(_config.MaxTotalSizeGbPerGame, 1.0, 8.0) * 1024.0 * 1024.0 * 1024.0));
			using ZipArchive srcZip = ZipFile.OpenRead(bundlePath);
			List<ZipArchiveEntry> fileEntries = srcZip.Entries.Where((ZipArchiveEntry e) => !e.FullName.EndsWith("/", StringComparison.Ordinal) && !e.FullName.EndsWith("\\", StringComparison.Ordinal)).ToList();
			if (fileEntries.Count == 0) return FailBundle("压缩包里没有任何文件。");
			if (fileEntries.Count > 20000) return FailBundle("压缩包文件数量超过安全上限（20000）。");

			bool stripLeafPrefix = confirmedWrapperRoot != null && SamePath(confirmedWrapperRoot, primaryRoot) && !string.IsNullOrWhiteSpace(leafName) && fileEntries.All((ZipArchiveEntry e) =>
			{
				string n = e.FullName.Replace('\\', '/').TrimStart('/');
				return n.StartsWith(leafName + "/", StringComparison.OrdinalIgnoreCase) && n.Length > leafName.Length + 1;
			});

			if (confirmedWrapperRoot != null && !stripLeafPrefix)
				return FailBundle("确认后压缩包或目标目录已变化，请重新导入并核对。");
			long totalBytes = 0L;
			byte[] buf = new byte[81920];
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			using (ZipArchive dstZip = ZipFile.Open(tempZip, ZipArchiveMode.Create))
			{
				foreach (ZipArchiveEntry entry in fileEntries)
				{
					string rel = entry.FullName.Replace('\\', '/').TrimStart('/');
					if (stripLeafPrefix) rel = rel.Substring(leafName.Length + 1);
					string[] segs = rel.Split('/');
					if (segs.Any((string s) => !ValidSaveSegment(s)) || IsRestoreTransactionSidecar(segs[^1]))
					{
						return FailBundle("压缩包内包含不安全的文件名，已停止导入。");
					}
					string dstName = "p0/" + string.Join('/', segs);
					if (!seen.Add(dstName)) continue;
					ZipArchiveEntry dstEntry = dstZip.CreateEntry(dstName, CompressionLevel.Optimal);
					dstEntry.LastWriteTime = entry.LastWriteTime;
					using Stream sIn = entry.Open();
					using Stream sOut = dstEntry.Open();
					uint crc = uint.MaxValue;
					long len = 0L;
					int r;
					while ((r = sIn.Read(buf, 0, buf.Length)) != 0)
					{
						len += r;
						totalBytes += r;
						if (totalBytes > maxBytes) return FailBundle("压缩包解压总大小超过上限，未导入。");
						crc = Crc32Update(crc, buf, r);
						sOut.Write(buf, 0, r);
					}
					if ((crc ^ 0xFFFFFFFFu) != entry.Crc32 || len != entry.Length)
					{
						return FailBundle("压缩包内容损坏（CRC 校验失败），未导入。");
					}
				}
				var manifest = new
				{
					version = 1,
					gameId = target.GameId,
					title = target.Title,
					createdAt = DateTimeOffset.Now,
					sourcePaths = new List<string> { primaryRoot },
					totalBytes = totalBytes,
					fileCount = seen.Count,
					kind = "import",
					label = "导入普通压缩包"
				};
				using Stream ms = dstZip.CreateEntry("_manifest.json", CompressionLevel.Optimal).Open();
				using StreamWriter sw = new StreamWriter(ms, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
				sw.Write(JsonSerializer.Serialize(manifest, JsonOptions));
			}
			File.Move(tempZip, destZip, overwrite: false);
			long zipBytes = new FileInfo(destZip).Length;
			List<SaveBackupRecord> list = ListBackupsLocked(target.GameId);
			SaveBackupRecord rec = new SaveBackupRecord
			{
				Id = backupId,
				GameId = target.GameId,
				GameTitle = target.Title,
				CreatedAt = DateTimeOffset.Now,
				SizeBytes = zipBytes,
				FileCount = seen.Count,
				Kind = "import",
				Label = "导入普通压缩包",
				ZipPath = destZip,
				SourcePaths = new List<string> { primaryRoot }
			};
			list.RemoveAll(r => SamePath(r.Id, rec.Id));
			list.Add(rec);
			if (!WriteIndexLocked(target.GameId, list.OrderByDescending((SaveBackupRecord r) => r.CreatedAt).ToList()))
				return FailBundle("已保留导入的存档文件，但索引写入失败。");
			target.LastBackupAt = rec.CreatedAt;
			target.LastBackupBytes = rec.SizeBytes;
			target.LastBackupId = rec.Id;
			if (!PersistLocked(out var metaError)) return FailBundle("备份和索引已保存，最近备份信息写入失败：" + metaError);
			return new SaveBundleResult
			{
				Ok = true,
				Message = $"已将压缩包导入为《{target.Title}》的 1 份备份（{FormatBytes(zipBytes)}，{seen.Count} 个文件），请点「恢复预演」还原到存档目录。",
				Path = bundlePath,
				GameId = target.GameId,
				GameTitle = target.Title,
				Backups = list.Count,
				Imported = 1,
				Bytes = zipBytes
			};
		}
		catch (Exception ex)
		{
			return FailBundle("导入普通压缩包失败：" + ex.Message);
		}
		finally
		{
			TryDeleteFile(tempZip);
		}
	}

	// 只提供可见选择，不从目录名推断用户一定想剥离外层。
	public string? GetRawWrapperCandidate(string bundlePath, string targetGameId)
	{
		string? root;
		lock (_gate) root = _config.Games.FirstOrDefault(g => SamePath(g.GameId, targetGameId))?.Paths.FirstOrDefault();
		if (string.IsNullOrWhiteSpace(root)) return null;
		try
		{
			root = CanonicalDirectory(root);
			if (new FileInfo(bundlePath).Length > 8589934592L) return null;
			using var zip = ZipFile.OpenRead(bundlePath);
			if (zip.GetEntry("maxsave.json") != null || zip.GetEntry("_manifest.json") != null) return null;
			var entries = zip.Entries.Where(e => !e.FullName.EndsWith("/") && !e.FullName.EndsWith("\\")).Take(20001).ToArray();
			string leaf = Path.GetFileName(root) + "/";
			return entries.Length is > 0 and <= 20000 &&
				entries.All(e => e.FullName.Replace('\\', '/').StartsWith(leaf, StringComparison.OrdinalIgnoreCase)
					&& e.FullName.Length > leaf.Length) ? root : null;
		}
		catch { return null; }
	}

	public SaveBundleResult ImportBundle(string bundlePath, string? targetGameId) => ImportBundle(bundlePath, targetGameId, null);

	public SaveBundleResult ImportBundle(string bundlePath, string? targetGameId, string? confirmedWrapperRoot)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(bundlePath) || !File.Exists(bundlePath))
			{
				return FailBundle("找不到要导入的文件。");
			}
			if (new FileInfo(bundlePath).Length > 8589934592L)
			{
				return FailBundle("文件超过 8 GB，不像存档包。");
			}
			SaveBundleManifest? saveBundleManifest = null;
			bool hasSingleManifest = false;
			string? singleGameId = null;
			string? singleTitle = null;
			List<string> singlePaths = new List<string>();
			using (ZipArchive zipArchive = ZipFile.OpenRead(bundlePath))
			{
				ZipArchiveEntry? entry = zipArchive.GetEntry("maxsave.json");
				if (entry != null)
				{
					using StreamReader streamReader = new StreamReader(entry.Open());
					saveBundleManifest = JsonSerializer.Deserialize<SaveBundleManifest>(streamReader.ReadToEnd(), JsonOptions);
				}
				else
				{
					ZipArchiveEntry? singleEntry = zipArchive.GetEntry("_manifest.json");
					if (singleEntry != null && singleEntry.Length <= 1048576)
					{
						hasSingleManifest = true;
						using Stream s = singleEntry.Open();
						using JsonDocument doc = JsonDocument.Parse(s);
						JsonElement r = doc.RootElement;
						singleGameId = JsonString(r, "gameId");
						singleTitle = JsonString(r, "title");
						if (TryGetJsonProp(r, "sourcePaths", out var spEl) && spEl.ValueKind == JsonValueKind.Array)
						{
							foreach (JsonElement item in spEl.EnumerateArray())
							{
								if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
								{
									singlePaths.Add(item.GetString()!.Trim());
								}
							}
						}
					}
				}
			}

			// Format B: Single backup .zip (e.g. downloaded directly from Cloud Backup)
			if (saveBundleManifest == null && hasSingleManifest)
			{
				lock (_gate)
				{
					string? why;
					using FileStream? fileStream = TryEnterSaveMutation(out why);
					if (fileStream == null) return FailBundle(why);

					SaveGameTarget? saveGameTarget = FindExistingGameForImportLocked(targetGameId, singleGameId, singleTitle, singlePaths);
					bool registerNew = saveGameTarget == null;
					if (saveGameTarget == null)
					{
						string fallbackId = !string.IsNullOrWhiteSpace(targetGameId)
							? targetGameId.Trim()
							: (!string.IsNullOrWhiteSpace(singleGameId) ? singleGameId.Trim() : ("import-" + SanitizeSegment(singleTitle ?? Path.GetFileNameWithoutExtension(bundlePath))));
						saveGameTarget = new SaveGameTarget
						{
							GameId = fallbackId,
							Title = string.IsNullOrWhiteSpace(singleTitle) ? fallbackId : singleTitle.Trim(),
							Paths = singlePaths.Select(AdaptPathToCurrentUserIfNeeded).Where((string p) => !string.IsNullOrWhiteSpace(p)).Distinct<string>(StringComparer.OrdinalIgnoreCase).ToList(),
							Enabled = true
						};
						if (saveGameTarget.Paths.Any(path => SaveLibraryOverlaps(path, BackupRoot)))
							return FailBundle("导入的存档目录与备份库重叠，请先配置独立目录。");
					}

					string targetId = saveGameTarget.GameId;
					string backupDir = Path.Combine(BackupRoot, SanitizeSegment(targetId));
					Directory.CreateDirectory(backupDir);
					List<SaveBackupRecord> existingList = ListBackupsLocked(targetId);

					string rawBaseName = SanitizeSegment(Path.GetFileNameWithoutExtension(bundlePath));
					if (!IsBackupFileId(rawBaseName)) rawBaseName = "import";
					string destZip = Path.Combine(backupDir, rawBaseName + ".zip");
					string stage = Path.Combine(backupDir, ".import-" + Guid.NewGuid().ToString("N") + ".pending");
					List<string> effectivePaths; int fileCount; DateTimeOffset createdAt; string kind; string? label;
					bool conflict = false;
					try
					{
						if (!RewriteAndValidateSingleBackupZip(bundlePath, stage, targetId, saveGameTarget.Title, saveGameTarget.Paths ?? new(), out effectivePaths, out fileCount, out createdAt, out kind, out label, out var err))
							return FailBundle("导入单次备份失败：" + err);
						var key = InspectArchive(stage, targetId, effectivePaths, 8589934592L, new(), true);
						if (registerNew)
						{
							_config.Games.Add(saveGameTarget);
							if (!PersistLocked(out var registerError)) return FailBundle(registerError ?? "无法登记游戏，未导入文件");
						}
						// Full normalized content equality preserves reimports after a cross-PC mapping.
						string? rawDigest = null;
						long inputBytes = new FileInfo(bundlePath).Length;
						string collisionStem = ConflictImportId(rawBaseName,key,0);
						foreach (var prior in existingList.OrderByDescending(r => SamePath(r.Id, rawBaseName)))
						{
							bool same;
							if (!SamePath(prior.Id,rawBaseName) && !prior.Id.StartsWith(collisionStem,StringComparison.OrdinalIgnoreCase))
							{
								if (prior.SizeBytes != inputBytes) continue;
								try { rawDigest ??= FileDigest(bundlePath); if (FileDigest(prior.ZipPath) != rawDigest) continue; } catch (IOException) {continue;}
							}
							try { same = InspectArchive(prior.ZipPath, targetId, effectivePaths, 8589934592L, new(), true) == key; }
							catch { same = false; }
							if (!same) continue;
							if (!WriteIndexLocked(targetId, existingList)) return FailBundle("已有相同备份，但索引未能保存。");
							return new SaveBundleResult { Ok=true, Message="已有相同内容的可恢复备份。", Path=bundlePath, GameId=targetId, GameTitle=saveGameTarget.Title, Backups=existingList.Count, Skipped=1, SkippedExisting=1 };
						}
						string initialId = rawBaseName;
						for (int i=0; File.Exists(destZip); i++)
						{
							conflict = true;
							rawBaseName = ConflictImportId(initialId,key,i);
							destZip = Path.Combine(backupDir,rawBaseName + ".zip");
						}
						File.Move(stage,destZip,overwrite:false);
					}
					finally { TryDeleteFile(stage); }
					long zipBytes = new FileInfo(destZip).Length;
					SaveBackupRecord newRec = new SaveBackupRecord
					{
						Id = rawBaseName,
						GameId = targetId,
						GameTitle = saveGameTarget.Title,
						CreatedAt = createdAt,
						SizeBytes = zipBytes,
						FileCount = fileCount,
						Kind = string.IsNullOrWhiteSpace(kind) ? "cloud" : kind,
						Label = string.IsNullOrWhiteSpace(label) ? "导入云备份包" : label,
						ZipPath = destZip,
						SourcePaths = effectivePaths
					};
					existingList.Add(newRec);
					if (!WriteIndexLocked(targetId, existingList.OrderByDescending((SaveBackupRecord r) => r.CreatedAt).ToList())) return FailBundle("存档已保存但索引写入失败；保留文件，可重试");
					if (!saveGameTarget.LastBackupAt.HasValue || newRec.CreatedAt > saveGameTarget.LastBackupAt.Value)
					{
						saveGameTarget.LastBackupAt = newRec.CreatedAt;
						saveGameTarget.LastBackupBytes = newRec.SizeBytes;
						saveGameTarget.LastBackupId = newRec.Id;
						if (!PersistLocked(out var metaError)) return FailBundle("存档和索引已保存，但最近备份信息未保存：" + metaError);
					}
					return new SaveBundleResult
					{
						Ok = true,
						Message = (conflict ? "原同名备份保留，新包已另存。" : "") + $"已导入 1 份备份到《{saveGameTarget.Title}》（{FormatBytes(zipBytes)}，{fileCount} 个文件），请点「恢复预演」还原到存档目录。",
						Path = bundlePath,
						GameId = targetId,
						GameTitle = saveGameTarget.Title,
						Backups = existingList.Count,
						Imported = 1,
						Bytes = zipBytes
					};
				}
			}

			// Format C: Plain raw .zip without maxsave.json or _manifest.json
			if (saveBundleManifest == null)
			{
				if (!string.IsNullOrWhiteSpace(targetGameId))
				{
					lock (_gate)
					{
						string? why;
						using FileStream? fileStream = TryEnterSaveMutation(out why);
						if (fileStream == null) return FailBundle(why);
						SaveGameTarget? explicitTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, targetGameId.Trim(), StringComparison.OrdinalIgnoreCase));
						if (explicitTarget == null)
						{
							return FailBundle("请先点右下角「保存配置」后再导入普通存档压缩包。");
						}
						return ImportRawPlainZipLocked(bundlePath, explicitTarget, confirmedWrapperRoot);
					}
				}
				return FailBundle("这个压缩包不含 MaxTool 清单；如需导入普通存档 zip，请先打开对应游戏的「配置」弹窗，再点里面的「导入备份包」。");
			}

			if (string.IsNullOrWhiteSpace(saveBundleManifest.GameId))
			{
				return FailBundle("存档包清单损坏，读不出游戏信息。");
			}
			string manifestGameId = saveBundleManifest.GameId.Trim();
			lock (_gate)
			{
				string? why;
				using FileStream? fileStream = TryEnterSaveMutation(out why);
				if (fileStream == null)
				{
					return FailBundle(why);
				}
				SaveGameTarget? saveGameTarget = FindExistingGameForImportLocked(targetGameId, manifestGameId, saveBundleManifest.Title, saveBundleManifest.Paths);
				bool registerNew = saveGameTarget == null;
				string? error;
				if (saveGameTarget == null)
				{
					string createdGameId = !string.IsNullOrWhiteSpace(targetGameId) ? targetGameId.Trim() : manifestGameId;
					saveGameTarget = new SaveGameTarget
					{
						GameId = createdGameId,
						Title = (string.IsNullOrWhiteSpace(saveBundleManifest.Title) ? createdGameId : saveBundleManifest.Title),
						Paths = (saveBundleManifest.Paths ?? new List<string>()).Select(AdaptPathToCurrentUserIfNeeded).Where((string p) => !string.IsNullOrWhiteSpace(p)).Distinct<string>(StringComparer.OrdinalIgnoreCase).ToList(),
						Enabled = true,
						AutoBackupOnExit = saveBundleManifest.AutoBackupOnExit,
						AutoTimedBackup = saveBundleManifest.AutoTimedBackup,
						AutoWatchBackup = saveBundleManifest.AutoWatchBackup
					};
					if (saveGameTarget.Paths.Any(path => SaveLibraryOverlaps(path, BackupRoot)))
							return FailBundle("导入的存档目录与备份库重叠，请先配置独立目录。");
				}
				string gameId = saveGameTarget.GameId;
				string path = SanitizeSegment(gameId);
				string text = Path.Combine(BackupRoot, path);
				Directory.CreateDirectory(text);
				List<SaveBackupRecord> list = ListBackupsLocked(gameId);
				HashSet<string> hashSet = new HashSet<string>(list.Select((SaveBackupRecord r) => r.Id), StringComparer.OrdinalIgnoreCase);
				int num = 0;
				int num2 = 0;
				int num3 = 0;
				int num4 = 0;
				int num5 = 0, conflicts = 0;
				long num6 = 0L;
				using (ZipArchive zipArchive2 = ZipFile.OpenRead(bundlePath))
				{
					foreach (SaveBackupRecord item in saveBundleManifest.Backups ?? new List<SaveBackupRecord>())
					{
						num5++;
						if (item == null || string.IsNullOrWhiteSpace(item.Id))
						{
							num4++;
							continue;
						}
						string text2 = SanitizeSegment(item.Id);
						string text3 = Path.Combine(text, text2 + ".zip");
						ZipArchiveEntry? entry2 = zipArchive2.GetEntry("backups/" + text2 + ".zip");
						if (entry2 == null)
						{
							num3++;
							continue;
						}
						string tempRaw = text3 + ".extract-" + Guid.NewGuid().ToString("N");
						string staged = tempRaw + ".mapped";
						try
						{
							using (Stream stream = entry2.Open())
							using (FileStream destination = new FileStream(tempRaw, FileMode.CreateNew, FileAccess.Write, FileShare.None))
							{
								stream.CopyTo(destination);
							}
							if (!RewriteAndValidateSingleBackupZip(tempRaw, staged, gameId, saveGameTarget.Title, saveGameTarget.Paths ?? new List<string>(), out var effectivePaths, out var fileCnt, out var createdAtVal, out var kindVal, out var labelVal, out _))
							{
								num4++;
								continue;
							}
							const long archiveLimit = 8589934592L;
							string key;
							try { key = InspectArchive(staged, gameId, effectivePaths, archiveLimit, new SaveVerifyResult(), fingerprint:true); }
							catch (Exception) { num4++; continue; }
							if (registerNew)
							{
								_config.Games.Add(saveGameTarget);
								if (!PersistLocked(out error)) return FailBundle(error ?? "无法登记游戏，未导入文件");
								registerNew=false;
							}
							string initialId = text2;
							for (int attempt=0; File.Exists(text3) || hashSet.Contains(text2); attempt++)
							{
								bool equal = false;
								try { equal = InspectArchive(text3, gameId, effectivePaths, archiveLimit, new SaveVerifyResult(), true) == key; }
								catch (Exception) { /* Damaged or incompatible local copy: preserve it, never overwrite. */ }
								if (equal) { num2++; break; }
								text2 = ConflictImportId(initialId,key,attempt);
								text3 = Path.Combine(text, text2 + ".zip");
							}
							if (File.Exists(text3) || hashSet.Contains(text2)) continue;
							File.Move(staged, text3, overwrite:false);
							if (!SamePath(initialId,text2)) conflicts++;
							long length = new FileInfo(text3).Length;
							list.Add(new SaveBackupRecord
							{
								Id = text2,
								GameId = gameId,
								GameTitle = (string.IsNullOrWhiteSpace(item.GameTitle) ? saveGameTarget.Title : item.GameTitle),
								CreatedAt = (item.CreatedAt != default(DateTimeOffset) ? item.CreatedAt : createdAtVal),
								SizeBytes = length,
								FileCount = (fileCnt > 0 ? fileCnt : item.FileCount),
								Kind = (string.IsNullOrWhiteSpace(item.Kind) ? (string.IsNullOrWhiteSpace(kindVal) ? "manual" : kindVal) : item.Kind),
								Label = (item.Label ?? labelVal),
								ZipPath = text3,
								SourcePaths = (effectivePaths.Count > 0 ? effectivePaths : (item.SourcePaths ?? new List<string>()))
							});
							hashSet.Add(text2);
							num++;
							num6 += length;
						}
						finally
						{
							TryDeleteFile(tempRaw);
							TryDeleteFile(staged);
						}
					}
				}
				if ((num > 0 || num2 > 0) && !WriteIndexLocked(gameId, list.OrderByDescending((SaveBackupRecord r) => r.CreatedAt).ToList())) return FailBundle("存档文件已保留，但索引写入失败，请重试");
				SaveBackupRecord? saveBackupRecord = list.OrderByDescending((SaveBackupRecord r) => r.CreatedAt).FirstOrDefault();
				if (saveBackupRecord != null)
				{
					if (!saveGameTarget.LastBackupAt.HasValue || saveBackupRecord.CreatedAt > saveGameTarget.LastBackupAt.Value)
					{
						saveGameTarget.LastBackupAt = saveBackupRecord.CreatedAt;
						saveGameTarget.LastBackupBytes = saveBackupRecord.SizeBytes;
						saveGameTarget.LastBackupId = saveBackupRecord.Id;
						if (!PersistLocked(out error)) return FailBundle("存档和索引已保存，但最近备份信息未保存：" + error);
					}
				}
				int skipped = num2 + num3 + num4;
				List<string> list2 = new List<string>();
				if (conflicts > 0) list2.Add($"{conflicts} 份同 ID 内容不同或原件损坏，已保留原件并另存新包");
				if (num2 > 0)
				{
					list2.Add($"{num2} 份本地已有");
				}
				if (num3 > 0)
				{
					list2.Add($"{num3} 份包内缺文件");
				}
				if (num4 > 0)
				{
					list2.Add($"{num4} 份清单损坏");
				}
				string text4 = ((list2.Count > 0) ? ("（" + string.Join("、", list2) + "）") : string.Empty);
				bool ok = num > 0;
				string message;
				if (num > 0)
				{
					message = $"已导入 {num} 份备份到《{saveGameTarget.Title}》（{FormatBytes(num6)}）" + text4 + "，请点「恢复预演」还原到存档目录。";
				}
				else if (num5 == 0)
				{
					message = "这个包里没有任何备份记录，导出时可能没勾选备份。";
				}
				else if (num3 > 0)
				{
					message = $"包内缺少 {num3} 份备份文件，这个包可能没导出完整，重新导出一份再试。";
				}
				else if (num2 > 0 && num4 == 0)
				{
					ok = true;
					message = $"这 {num2} 份备份本地都已经有了，不用重复导入。";
				}
				else
				{
					message = "没有可导入的备份" + text4 + "。";
				}
				return new SaveBundleResult
				{
					Ok = ok,
					Message = message,
					Path = bundlePath,
					GameId = gameId,
					GameTitle = saveGameTarget.Title,
					Backups = list.Count,
					Imported = num,
					Skipped = skipped,
					SkippedExisting = num2,
					SkippedMissing = num3,
					SkippedInvalid = num4,
					Bytes = num6
				};
			}
		}
		catch (Exception ex)
		{
			return FailBundle("导入失败：" + ex.Message);
		}
	}

	public SaveOperationResult AdoptBackupZip(string gameId, string title, string sourceZipPath, SaveCloudEntry meta)
	{
		string gameId2 = gameId;
		string? text = null;
		try
		{
			if (string.IsNullOrWhiteSpace(gameId2) || !File.Exists(sourceZipPath))
			{
				return Fail("没有可导入的备份文件。");
			}
			long num;
			lock (_gate)
			{
				num = (long)(Math.Clamp(_config.MaxTotalSizeGbPerGame, 1.0, 8.0) * 1024.0 * 1024.0 * 1024.0);
			}
			using FileStream fileStream = new FileStream(sourceZipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
			string text2 = Convert.ToHexString(SHA256.HashData(fileStream));
			fileStream.Position = 0L;
			if (!string.IsNullOrWhiteSpace(meta.ContentSha256) && !string.Equals(text2, meta.ContentSha256, StringComparison.OrdinalIgnoreCase))
			{
				return Fail("下载内容和云端登记不一致，未导入。");
			}
			using (ZipArchive zipArchive = new ZipArchive(fileStream, ZipArchiveMode.Read, leaveOpen: true))
			{
				if (zipArchive.Entries.Count == 0 || zipArchive.Entries.Count > 20001)
				{
					return Fail("下载的备份包为空或条目太多，未导入。");
				}
				byte[] array = new byte[81920];
				long num2 = 0L;
				foreach (ZipArchiveEntry entry in zipArchive.Entries)
				{
					if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
					{
						continue;
					}
					using Stream stream = entry.Open();
					uint num3 = uint.MaxValue;
					long num4 = 0L;
					int num5;
					while ((num5 = stream.Read(array, 0, array.Length)) != 0)
					{
						num2 += num5;
						num4 += num5;
						if (num2 > num)
						{
							return Fail("下载的备份解压体积超过上限，未导入。");
						}
						num3 = Crc32Update(num3, array, num5);
					}
					if ((num3 ^ 0xFFFFFFFFu) != entry.Crc32 || num4 != entry.Length)
					{
						return Fail("下载的备份内容读不完整，未导入。");
					}
				}
			}
			lock (_gate)
			{
				string? why;
				using FileStream? fileStream2 = TryEnterSaveMutation(out why);
				if (fileStream2 == null)
				{
					return Fail(why);
				}
				string text3 = Path.Combine(BackupRoot, SanitizeSegment(gameId2));
				Directory.CreateDirectory(text3);
				string safeId;
				string text4 = (safeId = SanitizeSegment(string.IsNullOrWhiteSpace(meta.Id) ? DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss") : meta.Id));
				string text5 = Path.Combine(text3, safeId + ".zip");
				bool flag = false;
				while (File.Exists(text5))
				{
					using FileStream source = File.OpenRead(text5);
					if (string.Equals(Convert.ToHexString(SHA256.HashData(source)), text2, StringComparison.Ordinal))
					{
						return new SaveOperationResult
						{
							Ok = true,
							Message = "本地已有内容完全相同的备份，未重复写入。"
						};
					}
					safeId = text4 + (flag ? ("-" + Guid.NewGuid().ToString("N").Substring(0, 12)) : ("-cloud-" + text2.Substring(0, 12).ToLowerInvariant()));
					text5 = Path.Combine(text3, safeId + ".zip");
					flag = true;
				}
				SaveGameTarget? saveGameTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => string.Equals(g.GameId, gameId2, StringComparison.OrdinalIgnoreCase));
				if (saveGameTarget == null)
				{
					saveGameTarget = new SaveGameTarget
					{
						GameId = gameId2,
						Title = (string.IsNullOrWhiteSpace(title) ? gameId2 : title),
						Paths = new List<string>(),
						Enabled = false
					};
					_config.Games.Add(saveGameTarget);
					if (!PersistLocked(out string? error))
					{
						return Fail(error);
					}
				}
				text = Path.Combine(text3, ".cloud-part-" + Guid.NewGuid().ToString("N"));
				fileStream.Position = 0L;
				using (FileStream fileStream3 = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
				{
					fileStream.CopyTo(fileStream3);
					fileStream3.Flush(flushToDisk: true);
				}
				using (FileStream source2 = File.OpenRead(text))
				{
					if (!string.Equals(text2, Convert.ToHexString(SHA256.HashData(source2)), StringComparison.Ordinal))
					{
						return Fail("本机写入校验失败，未替换任何旧备份。");
					}
				}
				File.Move(text, text5, overwrite: false);
				List<SaveBackupRecord> list = ListBackupsLocked(gameId2);
				list.RemoveAll((SaveBackupRecord r) => string.Equals(r.Id, safeId, StringComparison.OrdinalIgnoreCase));
				SaveBackupRecord saveBackupRecord = new SaveBackupRecord
				{
					Id = safeId,
					GameId = gameId2,
					GameTitle = (string.IsNullOrWhiteSpace(meta.GameTitle) ? saveGameTarget.Title : meta.GameTitle),
					CreatedAt = ((meta.CreatedAt == default(DateTimeOffset)) ? DateTimeOffset.Now : meta.CreatedAt),
					SizeBytes = new FileInfo(text5).Length,
					FileCount = meta.FileCount,
					Kind = (string.IsNullOrWhiteSpace(meta.Kind) ? "cloud" : meta.Kind),
					Label = meta.Label,
					ZipPath = text5,
					SourcePaths = (meta.SourcePaths ?? new List<string>())
				};
				list.Add(saveBackupRecord);
				if (!WriteIndexLocked(gameId2, list.OrderByDescending((SaveBackupRecord r) => r.CreatedAt).ToList()))
				{
					return Fail("包已安全存到本机，但没有更新清单；旧备份未动，可以重新扫描。");
				}
				if (saveGameTarget.LastBackupAt.HasValue)
				{
					DateTimeOffset createdAt = saveBackupRecord.CreatedAt;
					DateTimeOffset? lastBackupAt = saveGameTarget.LastBackupAt;
					if (!(createdAt > lastBackupAt))
					{
						goto IL_068f;
					}
				}
				saveGameTarget.LastBackupAt = saveBackupRecord.CreatedAt;
				saveGameTarget.LastBackupBytes = saveBackupRecord.SizeBytes;
				saveGameTarget.LastBackupId = saveBackupRecord.Id;
				goto IL_068f;
				IL_068f:
				if (!PersistLocked(out string? error2))
				{
					return Fail(error2);
				}
				return new SaveOperationResult
				{
					Ok = true,
					Backup = saveBackupRecord,
					Message = (flag ? "内容和同名本地备份不一样，已另存，两个都保留。" : "已把云端备份安全存到本机；需要时请核对本机存档位置，再点还原。")
				};
			}
		}
		catch (Exception ex)
		{
			return Fail("本地没有确认导入成功：" + ex.Message);
		}
		finally
		{
			if (text != null)
			{
				TryDeleteFile(text);
			}
		}
	}

	private static string ProtectSecret(string plain)
	{
		if (string.IsNullOrEmpty(plain))
		{
			return string.Empty;
		}
		byte[] inArray = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser);
		return "dpapi:" + Convert.ToBase64String(inArray);
	}

	private static string UnprotectSecret(string stored, out bool decryptFailed)
	{
		decryptFailed = false;
		if (string.IsNullOrEmpty(stored))
		{
			return string.Empty;
		}
		if (!stored.StartsWith("dpapi:", StringComparison.Ordinal))
		{
			return stored;
		}
		try
		{
			int length = "dpapi:".Length;
			byte[] bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored.Substring(length, stored.Length - length)), null, DataProtectionScope.CurrentUser);
			return Encoding.UTF8.GetString(bytes);
		}
		catch
		{
			decryptFailed = true;
			return string.Empty;
		}
	}

	public SaveCloudConfig GetCloudConfig()
	{
		lock (_gate)
		{
			bool decryptFailed;
			string password = UnprotectSecret(_config.Cloud.Password, out decryptFailed);
			return new SaveCloudConfig
			{
				Endpoint = _config.Cloud.Endpoint,
				User = _config.Cloud.User,
				Password = password,
				RemoteDir = _config.Cloud.RemoteDir,
				LastSyncAt = _config.Cloud.LastSyncAt,
				SecretDecryptFailed = decryptFailed
			};
		}
	}

	public SaveOperationResult SetCloudConfig(string? user, string? password, string? remoteDir, string? endpoint)
	{
		lock (_gate)
		{
			SaveConfig saveConfig = CloneConfig(_config);
			try
			{
				if (!string.IsNullOrWhiteSpace(user))
				{
					saveConfig.Cloud.User = user.Trim();
				}
				if (!string.IsNullOrWhiteSpace(password))
				{
					saveConfig.Cloud.Password = ProtectSecret(password);
				}
				if (!string.IsNullOrWhiteSpace(remoteDir))
				{
					string text = remoteDir.Trim().Trim('/');
					if (text.Length == 0)
					{
						return Fail("云端目录名不能为空。");
					}
					saveConfig.Cloud.RemoteDir = text;
				}
				if (!string.IsNullOrWhiteSpace(endpoint))
				{
					if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out Uri? result) || !string.IsNullOrEmpty(result.UserInfo) || (!(result.Scheme == Uri.UriSchemeHttps) && (!(result.Scheme == Uri.UriSchemeHttp) || !result.IsLoopback)))
					{
						return Fail("只接受 HTTPS 地址，或本机回环测试地址。");
					}
					saveConfig.Cloud.Endpoint = result.AbsoluteUri;
				}
			}
			catch (Exception ex)
			{
				return Fail("云同步设置无法保存：" + ex.Message);
			}
			_config = saveConfig;
			if (!PersistLocked(out string? error))
			{
				return Fail(error);
			}
			return new SaveOperationResult
			{
				Ok = true,
				Message = "云同步设置已保存。"
			};
		}
	}

	public SaveOperationResult DisconnectLocalCloud()
	{
		lock (_gate)
		{
			SaveConfig saveConfig = CloneConfig(_config);
			saveConfig.Cloud.User = string.Empty;
			saveConfig.Cloud.Password = string.Empty;
			saveConfig.Cloud.LastSyncAt = null;
			_config = saveConfig;
			if (!PersistLocked(out string? error, disconnecting: true))
			{
				return Fail(error);
			}
			return new SaveOperationResult
			{
				Ok = true,
				Message = "已断开同步并清除本机账号凭据，备份文件没有改动。"
			};
		}
	}

	public void TouchCloudSync(DateTimeOffset at)
	{
		lock (_gate)
		{
			_config.Cloud.LastSyncAt = at;
			PersistLocked(out string? _);
		}
	}

	private static SaveBundleResult FailBundle(string? message)
	{
		return new SaveBundleResult
		{
			Ok = false,
			Message = message ?? "备份操作未完成，请查看诊断日志。"
		};
	}

	private static SaveOperationResult Fail(string? message)
	{
		return new SaveOperationResult
		{
			Ok = false,
			Message = message ?? "备份操作未完成，请查看诊断日志。"
		};
	}

	private static string FormatBytes(long bytes)
	{
		if (bytes < 1073741824)
		{
			if (bytes < 1048576)
			{
				if (bytes >= 1024)
				{
					return $"{(double)bytes / 1024.0:0.#} KB";
				}
				return $"{bytes} B";
			}
			return $"{(double)bytes / 1024.0 / 1024.0:0.#} MB";
		}
		return $"{(double)bytes / 1024.0 / 1024.0 / 1024.0:0.##} GB";
	}

	private SaveOperationResult MoveBackupLibrarySafely(string? custom)
	{
		List<(string, string)> list = new List<(string, string)>();
		List<(string, byte[]?, string)> list2 = new List<(string, byte[]?, string)>();
		int num = 0;
		try
		{
			string? text = (string.IsNullOrWhiteSpace(custom) ? null : CanonicalDirectory(custom));
			string text2 = CanonicalDirectory(BackupRoot);
			string text3 = text ?? CanonicalDirectory(Path.Combine(RootDirectory, "backups"));
			if (_config.Games.SelectMany(g => g.Paths ?? new List<string>()).Any(path => SaveLibraryOverlaps(path, text3)))
				return Fail("备份库不能与任何已配置存档目录相同或互相包含。请选择独立目录，旧备份未动。");
			if (SamePath(text2, text3))
			{
				return new SaveOperationResult
				{
					Ok = true,
					Message = "备份位置没有变化"
				};
			}
			if (IsPathUnder(text2, text3) || IsPathUnder(text3, text2) || SamePath(text3, CanonicalDirectory(RootDirectory)))
			{
				return Fail("两个库不能互相嵌套，也不能直接选存档管理配置目录，请选另一个文件夹。");
			}
			CheckPlainParents(text3, includeLeaf: true);
			CheckPlainParents(text2, includeLeaf: true);
			Directory.CreateDirectory(text3);
			if (Directory.Exists(text2))
			{
				foreach (string item4 in Directory.EnumerateDirectories(text2, "*", SearchOption.TopDirectoryOnly))
				{
					if ((File.GetAttributes(item4) & FileAttributes.ReparsePoint) != 0)
					{
						continue;
					}
					string groupName = Path.GetFileName(item4);
					string gameId = _config.Games.FirstOrDefault((SaveGameTarget g) => SamePath(SanitizeSegment(g.GameId), groupName))?.GameId ?? groupName;
					List<SaveBackupRecord> list3 = ReadFolderBackups(gameId, item4);
					if (list3.Count == 0)
					{
						continue;
					}
					string text4 = Path.Combine(text3, groupName);
					CheckPlainParents(text4, includeLeaf: true);
					Directory.CreateDirectory(text4);
					List<SaveBackupRecord> list4 = ReadFolderBackups(gameId, text4);
					List<(string, string)> list5 = new List<(string, string)>();
					foreach (SaveBackupRecord item5 in list3)
					{
						if (!IsOrdinaryFile(item5.ZipPath) || ReadBackupManifest(gameId, item5.ZipPath) == null)
						{
							throw new IOException("旧库的备份「" + item5.Id + "」无法读出，未切换目录。");
						}
						string text5 = FileDigest(item5.ZipPath);
						string id = item5.Id;
						string text6 = Path.Combine(text4, id + ".zip");
						if (File.Exists(text6) && IsOrdinaryFile(text6) && FileDigest(text6) == text5)
						{
							num++;
							if (!list4.Any((SaveBackupRecord r) => SamePath(r.Id, id)))
							{
								SaveBackupRecord saveBackupRecord = CloneBackupRecord(item5);
								saveBackupRecord.ZipPath = text6;
								list4.Add(saveBackupRecord);
							}
							list5.Add((id, text5));
							continue;
						}
						if (File.Exists(text6) || Directory.Exists(text6))
						{
							id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 10);
							text6 = Path.Combine(text4, id + ".zip");
						}
						string text7 = text6 + "." + Guid.NewGuid().ToString("N") + ".partial";
						try
						{
							File.Copy(item5.ZipPath, text7, overwrite: false);
							if (FileDigest(text7) != text5 || FileDigest(item5.ZipPath) != text5)
							{
								throw new IOException("复制两端内容不一致，未切换目录");
							}
							File.Move(text7, text6, overwrite: false);
							list.Add((text6, text5));
						}
						finally
						{
							TryDeleteFile(text7);
						}
						SaveBackupRecord saveBackupRecord2 = CloneBackupRecord(item5);
						saveBackupRecord2.Id = id;
						saveBackupRecord2.ZipPath = text6;
						list4.Add(saveBackupRecord2);
						list5.Add((id, text5));
					}
					string text8 = Path.Combine(text4, "index.json");
					if (File.Exists(text8) && !IsOrdinaryFile(text8))
					{
						throw new IOException("新目录的备份清单不是普通文件");
					}
					byte[]? item3 = (File.Exists(text8) ? File.ReadAllBytes(text8) : null);
					WriteFolderIndex(text4, list4.OrderByDescending((SaveBackupRecord r) => r.CreatedAt).ToList());
					list2.Add((text8, item3, FileDigest(text8)));
					List<SaveBackupRecord> source = ReadFolderBackups(gameId, text4);
					foreach (var item2 in list5)
					{
						SaveBackupRecord? saveBackupRecord3 = source.FirstOrDefault((SaveBackupRecord x) => SamePath(x.Id, item2.Item1));
						if (saveBackupRecord3 == null || FileDigest(saveBackupRecord3.ZipPath) != item2.Item2)
						{
							throw new IOException("新库重新读回时有备份不匹配，未切换目录");
						}
					}
				}
			}
			_config.CustomBackupRoot = text;
			if (!PersistLocked(out string? error))
			{
				throw new IOException(error);
			}
			BackupRoot = text3;
			return new SaveOperationResult
			{
				Ok = true,
				Message = $"已校验并切换备份位置：复制 {list.Count} 份，确认已存在 {num} 份。旧位置没有删除，可作回退。"
			};
		}
		catch (Exception ex)
		{
			bool flag = true;
			for (int num2 = list2.Count - 1; num2 >= 0; num2--)
			{
				(string, byte[]?, string) tuple = list2[num2];
				try
				{
					if (!IsOrdinaryFile(tuple.Item1) || FileDigest(tuple.Item1) != tuple.Item3)
					{
						flag = false;
					}
					else if (tuple.Item2 == null)
					{
						flag &= TryDeleteFile(tuple.Item1);
					}
					else
					{
						string text9 = tuple.Item1 + "." + Guid.NewGuid().ToString("N") + ".rollback";
						try
						{
							File.WriteAllBytes(text9, tuple.Item2);
							File.Move(text9, tuple.Item1, overwrite: true);
						}
						finally
						{
							TryDeleteFile(text9);
						}
					}
				}
				catch
				{
					flag = false;
				}
			}
			foreach (var item6 in list)
			{
				try
				{
					if (IsOrdinaryFile(item6.Item1) && FileDigest(item6.Item1) == item6.Item2)
					{
						flag &= TryDeleteFile(item6.Item1);
					}
					else if (File.Exists(item6.Item1))
					{
						flag = false;
					}
				}
				catch
				{
					flag = false;
				}
			}
			return Fail("没有切换备份位置，原库未删除：" + ex.Message + (flag ? string.Empty : "。新位置可能保留已复制的副本，请不要覆盖原库。"));
		}
	}

	private static SaveBackupRecord CloneBackupRecord(SaveBackupRecord row)
	{
		return new SaveBackupRecord
		{
			Id = row.Id,
			GameId = row.GameId,
			GameTitle = row.GameTitle,
			CreatedAt = row.CreatedAt,
			SizeBytes = row.SizeBytes,
			FileCount = row.FileCount,
			Kind = row.Kind,
			Label = row.Label,
			ZipPath = row.ZipPath,
			SourcePaths = row.SourcePaths.ToList()
		};
	}

	private static bool SamePath(string a, string b)
	{
		return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
	}

	private static string CanonicalDirectory(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			throw new IOException("没有填写目录");
		}
		string text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
		if (SamePath(text, Path.GetPathRoot(text) ?? string.Empty))
		{
			throw new IOException("不能使用整个磁盘或共享根目录，请选择具体的子目录");
		}
		return text;
	}

	private static bool SaveLibraryOverlaps(string left, string right)
	{
		string a = CanonicalDirectory(left), b = CanonicalDirectory(right);
		return SamePath(a, b) || IsPathUnder(a, b) || IsPathUnder(b, a);
	}

	private static bool IsPathUnder(string parent, string child)
	{
		ReadOnlySpan<char> readOnlySpan = Path.TrimEndingDirectorySeparator(parent);
		char reference = Path.DirectorySeparatorChar;
		return child.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase);
	}

	private static string FileDigest(string file)
	{
		using FileStream source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
		return Convert.ToHexString(SHA256.HashData(source));
	}

	private static void CheckPlainParents(string path, bool includeLeaf)
	{
		string? text = (includeLeaf ? path : Path.GetDirectoryName(path));
		while (!string.IsNullOrEmpty(text))
		{
			try
			{
				FileAttributes attributes = File.GetAttributes(text);
				if ((attributes & FileAttributes.Directory) == 0 || (attributes & FileAttributes.ReparsePoint) != 0)
				{
					throw new IOException("不是可安全写入的普通目录：" + text);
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

	private SaveOperationResult RestoreFilesSafely(string gameId, string backupId, bool previewOnly, string? previewToken = null, Func<string, bool>? gameConfirmedIdle = null)
	{
		string backupId2 = backupId;
		string gameId2 = gameId;
		Func<string, bool>? gameConfirmedIdle2 = gameConfirmedIdle;
		SaveBackupRecord? saveBackupRecord = ListBackupsLocked(gameId2).FirstOrDefault((SaveBackupRecord r) => SamePath(r.Id, backupId2));
		SaveGameTarget? saveGameTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => SamePath(g.GameId, gameId2));
		if (saveBackupRecord == null || saveGameTarget == null || !IsOrdinaryFile(saveBackupRecord.ZipPath))
		{
			return Fail("找不到可用的备份或对应的存档配置。");
		}
		if (saveBackupRecord.SourcePaths.Count == 0)
		{
			return Fail("这份备份没有记录原始存档目录。");
		}
		string? text = null;
		List<RestoreItem> list = new List<RestoreItem>();
		bool flag = false;
		bool runningDuringApply = false;
		try
		{
			string[] manifestRoots = saveBackupRecord.SourcePaths.Select(CanonicalDirectory).ToArray();
			string[] configured = saveGameTarget.Paths.Select(CanonicalDirectory).ToArray();
			string[]? mappedRoots = TryMapCrossPcRoots(manifestRoots, configured);
			if (mappedRoots == null || manifestRoots.Distinct<string>(StringComparer.OrdinalIgnoreCase).Count() != manifestRoots.Length)
			{
				return Fail("备份中的目录已不在当前配置里，先核对或加回该游戏存档目录。");
			}
			string[] roots = mappedRoots;
			string[] array = configured;
			for (int i = 0; i < array.Length; i++)
			{
				RequireAvailableSaveRoot(array[i]);
			}
			text = (previewOnly ? null : CreateRestoreJournalFolder());
			string? text2 = ((text == null) ? null : Path.Combine(text, "spool"));
			using (ZipArchive zipArchive = ZipFile.OpenRead(saveBackupRecord.ZipPath))
			{
				ZipArchiveEntry zipArchiveEntry = zipArchive.GetEntry("_manifest.json") ?? throw new IOException("备份缺少文件清单");
				if (zipArchiveEntry.Length > 1048576)
				{
					throw new IOException("备份清单体积异常");
				}
				using Stream utf8Json = zipArchiveEntry.Open();
				using JsonDocument jsonDocument = JsonDocument.Parse(utf8Json);
				if (!TryGetJsonProp(jsonDocument.RootElement, "sourcePaths", out var value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != manifestRoots.Length)
				{
					throw new IOException("备份目录清单缺失或数量不匹配");
				}
				int num = 0;
				while (num < manifestRoots.Length)
				{
					JsonElement jsonElement = value[num];
					if (jsonElement.ValueKind == JsonValueKind.String)
					{
						string? @string = jsonElement.GetString();
						if (@string != null && @string.Length > 0 && Path.IsPathFullyQualified(@string))
						{
							string canonEntry = CanonicalDirectory(@string);
							if (StringComparer.OrdinalIgnoreCase.Equals(canonEntry, manifestRoots[num]) || StringComparer.OrdinalIgnoreCase.Equals(canonEntry, roots[num]))
							{
								num++;
								continue;
							}
						}
					}
					throw new IOException("备份目录或顺序与索引不一致");
				}
				int? num2 = JsonInt(jsonDocument.RootElement, "fileCount");
				string? text3 = JsonString(jsonDocument.RootElement, "gameId");
				if (!string.IsNullOrWhiteSpace(text3) && !SamePath(text3, gameId2) && !SamePath(text3, saveBackupRecord.GameId))
				{
					throw new IOException("备份记录与当前游戏不一致");
				}
				// 预扫备份内各 scope 的相对路径，即使是对已入库的旧包也自动防护套娃子目录或父子错层
				List<string>[] restoreRelByScope = new List<string>[roots.Length];
				for (int ri = 0; ri < roots.Length; ri++) restoreRelByScope[ri] = new List<string>();
				foreach (ZipArchiveEntry preEntry in zipArchive.Entries)
				{
					if (preEntry == zipArchiveEntry || preEntry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
					string pn = preEntry.FullName.Replace('\\', '/');
					int ps = pn.IndexOf('/');
					if (ps > 1 && pn[0] == 'p' && int.TryParse(pn.Substring(1, ps - 1), out var pIdx) && pIdx >= 0 && pIdx < roots.Length)
					{
						restoreRelByScope[pIdx].Add(pn.Substring(ps + 1));
					}
				}
				string?[] restoreStrip = new string?[roots.Length];
				string?[] restorePrepend = new string?[roots.Length];
				for (int ri = 0; ri < roots.Length; ri++)
				{
					ResolveEntryPrefixAdjustment(ri < manifestRoots.Length ? manifestRoots[ri] : string.Empty, roots[ri], restoreRelByScope[ri], out restoreStrip[ri], out restorePrepend[ri]);
				}

				HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				byte[] array2 = new byte[81920];
				long num3 = 0L;
				long num4 = Math.Max(8589934592L, (long)(_config.MaxTotalSizeGbPerGame * 1024.0 * 1024.0 * 1024.0));
				foreach (ZipArchiveEntry entry in zipArchive.Entries)
				{
					if (entry == zipArchiveEntry || entry.FullName.EndsWith("/", StringComparison.Ordinal))
					{
						continue;
					}
					if (list.Count >= 20000)
					{
						throw new IOException("备份文件数超过上限");
					}
					string text4 = entry.FullName.Replace('\\', '/');
					int num5 = text4.IndexOf('/');
					if (num5 <= 1 || text4[0] != 'p' || !int.TryParse(text4.Substring(1, num5 - 1), out var result) || result < 0 || result >= roots.Length)
					{
						throw new IOException("备份中有无法识别来源的条目，整批没有还原。");
					}
					string text5 = text4;
					int num6 = num5 + 1;
					string adjustedRelPath = AdjustRelativePathWithPrefix(text5.Substring(num6, text5.Length - num6), restoreStrip[result], restorePrepend[result]);
					string[] array3 = adjustedRelPath.Split('/');
					if (array3.Any((string segment) => !ValidSaveSegment(segment)))
					{
						throw new IOException("有不安全或不明确的备份文件名，整批没有还原。");
					}
					if (IsRestoreTransactionSidecar(array3[^1]))
					{
						throw new IOException("这个旧包夹带还原临时件；请使用还原前的完整快照或其它已核实的备份。");
					}
					string fullPath = Path.GetFullPath(Path.Combine(roots[result], Path.Combine(array3)));
					if (!IsPathUnder(roots[result], fullPath) || !hashSet.Add(fullPath))
					{
						throw new IOException("备份有重复或超出原存档目录的目标，已停止。");
					}
					long num7 = 0L;
					uint num8 = uint.MaxValue;
					string? text6 = ((text2 == null) ? null : Path.Combine(text2, "entry-" + list.Count));
					using IncrementalHash incrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
					using (Stream stream = entry.Open())
					{
						using FileStream? fileStream = ((text6 == null) ? null : new FileStream(text6, FileMode.CreateNew, FileAccess.Write, FileShare.None));
						int num9;
						while ((num9 = stream.Read(array2, 0, array2.Length)) != 0)
						{
							if ((num3 += num9) > num4)
							{
								throw new IOException("备份解压超过安全体积上限");
							}
							num7 += num9;
							num8 = Crc32Update(num8, array2, num9);
							incrementalHash.AppendData(array2, 0, num9);
							fileStream?.Write(array2, 0, num9);
						}
						fileStream?.Flush(flushToDisk: true);
					}
					if (num7 != entry.Length || (num8 ^ 0xFFFFFFFFu) != entry.Crc32)
					{
						throw new IOException("备份内容损坏：" + Path.GetFileName(fullPath));
					}
					list.Add(new RestoreItem(result, fullPath, text6, entry.LastWriteTime.UtcDateTime)
					{
						BackupHash = Convert.ToHexString(incrementalHash.GetHashAndReset())
					});
				}
				if (list.Count == 0 || (num2.HasValue && num2.Value > 0 && num2.Value != list.Count))
				{
					throw new IOException("备份内的文件数与清单不一致或没有可用文件");
				}
			}
			HashSet<string> hashSet2 = new HashSet<string>(list.Select((RestoreItem p) => p.Target), StringComparer.OrdinalIgnoreCase);
			RestoreItem[] array4 = list.ToArray();
			foreach (RestoreItem restoreItem in array4)
			{
				if (!new string[3] { ".db", ".sqlite", ".sqlite3" }.Contains<string>(Path.GetExtension(restoreItem.Target), StringComparer.OrdinalIgnoreCase))
				{
					continue;
				}
				array = new string[2] { "-wal", "-shm" };
				string[] array5 = array;
				foreach (string text7 in array5)
				{
					string text8 = restoreItem.Target + text7;
					if (hashSet2.Add(text8) && (File.Exists(text8) || Directory.Exists(text8)))
					{
						list.Add(new RestoreItem(restoreItem.Scope, text8, null, null));
					}
				}
			}
			foreach (RestoreItem item in list)
			{
				CheckPlainParents(item.Target, includeLeaf: false);
				if (Directory.Exists(item.Target))
				{
					throw new IOException("目标位置已被同名目录占用");
				}
				if (File.Exists(item.Target))
				{
					if (!IsOrdinaryFile(item.Target))
					{
						throw new IOException("目标不是普通文件");
					}
					item.Attributes = File.GetAttributes(item.Target);
					using FileStream source = new FileStream(item.Target, FileMode.Open, FileAccess.Read, previewOnly ? (FileShare.ReadWrite | FileShare.Delete) : FileShare.None);
					item.OriginalModifiedUtc = File.GetLastWriteTimeUtc(item.Target);
					item.OriginalHash = Convert.ToHexString(SHA256.HashData(source));
				}
			}
			SaveRestorePreview saveRestorePreview = DescribeRestorePreview(gameId2, backupId2, saveBackupRecord.CreatedAt, list, roots, manifestRoots);
			if (previewOnly)
			{
				return new SaveOperationResult
				{
					Ok = true,
					Message = "预演完成，没有改动任何存档。",
					Preview = saveRestorePreview
				};
			}
			if (!string.Equals(saveRestorePreview.Token, previewToken, StringComparison.Ordinal))
			{
				throw new IOException("预演后备份或当前存档已变化，请重新预演");
			}
			if (text == null || gameConfirmedIdle2 == null)
			{
				throw new InvalidOperationException();
			}
			string? snapshotId = null;
			if (CaptureBackupInventory(configured, out var _).Count > 0)
			{
				SaveOperationResult saveOperationResult = CreateBackupCore(gameId2, "pre-restore", "还原前自动快照", allowSuspicious: true, enforceRetention: false);
				if (!saveOperationResult.Ok || saveOperationResult.Backup == null || !IsOrdinaryFile(saveOperationResult.Backup.ZipPath))
				{
					throw new IOException("还原前的安全快照没留好，未写入存档：" + saveOperationResult.Message);
				}
				snapshotId = saveOperationResult.Backup.Id;
				flag = true;
			}
			RestoreJournal restoreJournal = new RestoreJournal
			{
				Id = Path.GetFileName(text),
				GameId = saveGameTarget.GameId,
				SnapshotId = snapshotId,
				Roots = roots,
				Items = list.Select((RestoreItem p) => new RestoreJournalItem
				{
					Scope = p.Scope,
					Relative = Path.GetRelativePath(roots[p.Scope], p.Target),
					Nonce = Guid.NewGuid().ToString("N"),
					OldHash = p.OriginalHash,
					OldAttributes = p.Attributes,
					NewHash = p.BackupHash
				}).ToArray()
			};
			RestoreJournalPath[] array6 = ValidateRestoreTargets(restoreJournal);
			PublishRestorePlan(text, restoreJournal);
			for (int l = 0; l < list.Count; l++)
			{
				RestoreItem restoreItem2 = list[l];
				RestoreJournalPath restoreJournalPath = array6[l];
				CheckPlainParents(restoreJournalPath.Target, includeLeaf: false);
				if (ReadOrdinaryRecoveryDigest(restoreJournalPath.Pending) != null || ReadOrdinaryRecoveryDigest(restoreJournalPath.Undo) != null)
				{
					throw new IOException("本次还原的唯一临时件名称已被占用");
				}
				if (restoreItem2.Extracted == null)
				{
					continue;
				}
				Directory.CreateDirectory(Path.GetDirectoryName(restoreJournalPath.Target) ?? throw new IOException("无法定位存档文件父目录"));
				CheckPlainParents(restoreJournalPath.Target, includeLeaf: false);
				using (FileStream fileStream2 = new FileStream(restoreItem2.Extracted, FileMode.Open, FileAccess.Read, FileShare.Read))
				{
					using FileStream fileStream3 = new FileStream(restoreJournalPath.Pending, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough);
					fileStream2.CopyTo(fileStream3);
					fileStream3.Flush(flushToDisk: true);
				}
				// 还原写入一律刷新为当前最新 UTC 时间，避免 Steam 云同步或按时间选档的游戏误把刚还原的存档当作旧档忽略/覆盖
				File.SetLastWriteTimeUtc(restoreJournalPath.Pending, DateTime.UtcNow);
				if (FileDigest(restoreJournalPath.Pending) != restoreJournalPath.Item.NewHash)
				{
					throw new IOException("还原临时文件的读回校验失败");
				}
			}
			RestoreJournalPath[] array7 = array6;
			for (int m = 0; m < array7.Length; m++)
			{
				RequireReadyToApply(array7[m]);
			}
			if (!gameConfirmedIdle2(gameId2))
			{
				throw new IOException("无法确认游戏已退出，未覆盖存档。请手动退出该游戏后重试。");
			}
			WriteRecoveryMarker(text, "applying", restoreJournal.Id);
			array7 = array6;
			for (int n = 0; n < array7.Length; n++)
			{
				ApplyRestoreItem(array7[n], delegate
				{
					if (gameConfirmedIdle2(gameId2))
					{
						return;
					}
					runningDuringApply = true;
					throw new IOException("无法确认游戏已退出，未覆盖存档。请手动退出该游戏后重试。");
				});
			}
			WriteRecoveryMarker(text, "committed", restoreJournal.Id);
			string text9 = "";
			try
			{
				SettleRestoreJournal(text, restoreJournal);
				_restoreRecoveryNotice = null;
			}
			catch (Exception ex)
			{
				RecordRestoreRecoveryFailure("committed-cleanup", ex);
				text9 = "。还原已完成，临时旁件仍待安全清理，请在存档管理重试。";
			}
			return new SaveOperationResult
			{
				Ok = true,
				Message = $"已完整还原 {list.Count((RestoreItem p) => p.Extracted != null)} 个文件。" + (flag ? "已保留还原目标备份和还原前快照。" : "原目录当时为空，没有旧档需要快照。") + text9,
				RestoredTo = string.Join("；", roots)
			};
		}
		catch (Exception ex2)
		{
			if (runningDuringApply)
			{
				RecordRestoreRecoveryFailure("game-started-during-apply", ex2);
				return Fail("游戏在还原时重新启动，后续替换已经停止。已保留恢复记录和原档旁件，请手动退出游戏后重试恢复。");
			}
			bool flag2 = true;
			if (text != null)
			{
				try
				{
					if (HasRestorePlan(text))
					{
						SettleRestoreJournal(text, ReadRestorePlan(text));
					}
					else
					{
						RemoveUnpreparedRestore(text);
					}
				}
				catch (Exception ex3)
				{
					flag2 = false;
					RecordRestoreRecoveryFailure("restore-failure", ex3);
				}
			}
			return previewOnly ? Fail("无法完成预演：" + ex2.Message + "。没有改动存档。") : Fail("未完成还原：" + ex2.Message + (flag2 ? "。未留下部分替换。" : "。恢复记录、旁件已保留，退出游戏后请从存档管理重试。") + (flag ? "还原前的完整快照也已保留。" : ""));
		}
	}

	private static SaveRestorePreview DescribeRestorePreview(string gameId, string backupId, DateTimeOffset created, List<RestoreItem> plan, string[]? roots = null, string[]? sourceRoots = null)
	{
		byte[] source = JsonSerializer.SerializeToUtf8Bytes(new
		{
			Game = gameId,
			Backup = backupId,
			Created = created,
			Entries = from p in plan.OrderBy<RestoreItem, string>((RestoreItem p) => p.Target, StringComparer.OrdinalIgnoreCase)
				select new { p.Target, p.OriginalHash, p.BackupHash, p.ModifiedUtc, p.OriginalModifiedUtc, p.Attributes }
		});
		List<string> targetRoots = (roots != null && roots.Length > 0)
			? roots.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
			: new List<string>();
		List<string> sampleFiles = plan
			.Where((RestoreItem p) => p.BackupHash != null)
			.Take(4)
			.Select((RestoreItem p) => (roots != null && p.Scope >= 0 && p.Scope < roots.Length) ? Path.GetRelativePath(roots[p.Scope], p.Target) : Path.GetFileName(p.Target))
			.ToList();
		return new SaveRestorePreview(
			OverwriteCount: plan.Count((RestoreItem p) => p.BackupHash != null && p.OriginalHash != null && p.BackupHash != p.OriginalHash),
			Token: Convert.ToHexString(SHA256.HashData(source)),
			BackupCreatedAt: created,
			NewerThanBackupCount: plan.Count((RestoreItem p) => p.BackupHash != null && p.OriginalHash != null && p.BackupHash != p.OriginalHash && p.OriginalModifiedUtc > created.UtcDateTime),
			NewFileCount: plan.Count((RestoreItem p) => p.BackupHash != null && p.OriginalHash == null),
			UnchangedCount: plan.Count((RestoreItem p) => p.BackupHash != null && p.BackupHash == p.OriginalHash),
			SidecarRemovalCount: plan.Count((RestoreItem p) => p.BackupHash == null),
			TargetRoots: targetRoots,
			SampleFiles: sampleFiles,
			RootMappings: roots != null && sourceRoots != null
				? roots.Select((root, i) => sourceRoots[i] + " → " + root).ToList()
				: null,
			SampleTargetPaths: plan.Where(p => p.BackupHash != null).Take(4).Select(p => p.Target).ToList());
	}

	private static void RequireReadyToApply(RestoreJournalPath p)
	{
		RestoreFacts restoreFacts = ReadRecoveryFacts(p);
		if (restoreFacts.Current != p.Item.OldHash || restoreFacts.Pending != p.Item.NewHash || restoreFacts.Undo != null)
		{
			throw new IOException("存档或暂存件在准备后被其它程序改变，已停止还原");
		}
		if (restoreFacts.Current == null)
		{
			return;
		}
		using FileStream source = new FileStream(p.Target, FileMode.Open, FileAccess.Read, FileShare.None);
		if (Convert.ToHexString(SHA256.HashData(source)) != p.Item.OldHash)
		{
			throw new IOException("原存档在准备后变化，已停止还原");
		}
	}

	private static void ApplyRestoreItem(RestoreJournalPath p, Action recheckGameStopped)
	{
		RequireReadyToApply(p);
		recheckGameStopped();
		if (p.Item.OldHash != null)
		{
			EnsureNotReadOnly(p.Target);
			if (p.Item.NewHash == null)
			{
				File.Move(p.Target, p.Undo, overwrite: false);
			}
			else
			{
				File.Replace(p.Pending, p.Target, p.Undo, ignoreMetadataErrors: false);
			}
			if (ReadOrdinaryRecoveryDigest(p.Undo) != p.Item.OldHash)
			{
				throw new IOException("替换期间发现外部写入，原样旁件已保留");
			}
			if (p.Item.NewHash != null && (((uint?)p.Item.OldAttributes & 1u) ?? 0) != 0)
			{
				File.SetAttributes(p.Target, File.GetAttributes(p.Target) | FileAttributes.ReadOnly);
			}
		}
		else
		{
			File.Move(p.Pending, p.Target, overwrite: false);
		}
		if (ReadOrdinaryRecoveryDigest(p.Target) != p.Item.NewHash)
		{
			throw new IOException("还原目标读回校验失败");
		}
	}

	private static bool ValidSaveSegment(string name)
	{
		bool flag = name.Length == 0;
		if (!flag)
		{
			flag = ((name == "." || name == "..") ? true : false);
		}
		if (flag || name.EndsWith('.') || name.EndsWith(' ') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
		{
			return false;
		}
		string text = name.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
		switch (text)
		{
		case "CON":
		case "PRN":
		case "AUX":
		case "NUL":
		case "CONIN$":
		case "CONOUT$":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			return false;
		}
		flag = text.Length == 4 && (text.StartsWith("COM", StringComparison.Ordinal) || text.StartsWith("LPT", StringComparison.Ordinal));
		if (flag)
		{
			bool flag2 = char.IsDigit(text[3]);
			if (!flag2)
			{
				char c = text[3];
				flag2 = ((c == '²' || c == '³' || c == '¹') ? true : false);
			}
			flag = flag2;
		}
		return !flag;
	}

	private IEnumerable<string> RestoreJournalFolders()
	{
		string restoreJournalRoot = RestoreJournalRoot;
		CheckPlainParents(restoreJournalRoot, includeLeaf: true);
		if (!Directory.Exists(restoreJournalRoot))
		{
			return Array.Empty<string>();
		}
		return (from d in Directory.EnumerateDirectories(restoreJournalRoot)
			where IsRestoreNonce(Path.GetFileName(d))
			select d).OrderBy<string, string>((string d) => d, StringComparer.Ordinal).ToArray();
	}

	private void NoticePendingAtStartup()
	{
		try
		{
			if (RestoreJournalFolders().Any())
			{
				_restoreRecoveryNotice = new RestoreRecoveryNotice("pending", RecoveryNeededText, CanRetry: true);
			}
		}
		catch (Exception ex)
		{
			RecordRestoreRecoveryFailure("startup-scan", ex);
		}
	}

	private FileStream? TryEnterSaveMutation(out string? why, bool allowPending = false)
	{
		if (IsBackupRootCustom && (!Path.IsPathFullyQualified(BackupRoot) || !Directory.Exists(BackupRoot)))
		{
			why = "自定义备份库不可用。请重新连接原备份盘后重试；未改用默认库或清理旧备份。";
			return null;
		}
		FileStream? fileStream = null;
		why = null;
		try
		{
			string path = Path.Combine(RootDirectory, "save-mutation.lock");
			CheckPlainParents(path, includeLeaf: false);
			if (File.Exists(path) && !IsOrdinaryFile(path))
			{
				throw new IOException("存档操作锁不是普通文件");
			}
			fileStream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
			if (!allowPending && RestoreJournalFolders().Any())
			{
				if (_restoreRecoveryNotice?.State != "blocked")
				{
					_restoreRecoveryNotice = new RestoreRecoveryNotice("pending", RecoveryNeededText, CanRetry: true);
				}
				why = RecoveryNeededText;
				fileStream.Dispose();
				return null;
			}
			return fileStream;
		}
		catch (Exception ex)
		{
			fileStream?.Dispose();
			why = "存档安全检查未通过，未改动存档；请等待已有操作结束后重试。";
			if (fileStream != null)
			{
				RecordRestoreRecoveryFailure("mutation-guard", ex);
			}
			return null;
		}
	}

	public SaveOperationResult RetryInterruptedRestores(Func<string, bool> gameConfirmedIdle)
	{
		ArgumentNullException.ThrowIfNull(gameConfirmedIdle, "gameConfirmedIdle");
		lock (_gate)
		{
			string? why;
			using FileStream? fileStream = TryEnterSaveMutation(out why, allowPending: true);
			if (fileStream == null)
			{
				return Fail(why);
			}
			int num = 0;
			try
			{
				foreach (string item in RestoreJournalFolders())
				{
					string fileName = Path.GetFileName(item);
					if (!HasRestorePlan(item))
					{
						RemoveUnpreparedRestore(item);
						continue;
					}
					RestoreJournal restoreJournal = ReadRestorePlan(item);
					if (!gameConfirmedIdle(restoreJournal.GameId))
					{
						_restoreRecoveryNotice = new RestoreRecoveryNotice("pending", RecoveryNeededText, CanRetry: true);
						return Fail("无法确认对应游戏已退出，未进行恢复。请先退出游戏再重试。");
					}
					SettleRestoreJournal(item, restoreJournal);
					num++;
					LogRestoreRecovery("resolved", fileName, null);
				}
				_restoreRecoveryNotice = ((num > 0) ? new RestoreRecoveryNotice("recovered", "已安全处理上次中断的还原；保留了可用的还原前备份。", CanRetry: false) : null);
				return new SaveOperationResult
				{
					Ok = true,
					Message = ((num > 0) ? $"已安全处理 {num} 条还原记录。" : "没有待恢复的还原记录。")
				};
			}
			catch (Exception ex)
			{
				RecordRestoreRecoveryFailure("retry", ex);
				return Fail(_restoreRecoveryNotice?.Message ?? RecoveryNeededText);
			}
		}
	}

	private void RecordRestoreRecoveryFailure(string stage, Exception ex)
	{
		_restoreRecoveryNotice = new RestoreRecoveryNotice("blocked", "未能安全完成还原恢复：原目录可能不可用、被占用或已被其它程序改写。已保留恢复现场和可用的还原前备份，请勿删除旁件；确认情况后重试。", CanRetry: true);
		LogRestoreRecovery(stage, null, ex);
	}

	private void LogRestoreRecovery(string stage, string? id, Exception? error)
	{
		try
		{
			string text = ((error == null) ? "ok" : (error.GetType().Name + ": " + error.Message));
			text = text.Replace('\r', ' ').Replace('\n', ' ');
			if (text.Length > 1200)
			{
				text = text.Substring(0, 1200);
			}
			DateTimeOffset utcNow = DateTimeOffset.UtcNow;
			string text2 = $"{stage}:{id}:{text}";
			if (_lastRecoveryFailure == text2 && utcNow - _lastRecoveryLog < TimeSpan.FromSeconds(30.0))
			{
				return;
			}
			string text3 = Path.Combine(RootDirectory, "restore-recovery.log");
			CheckPlainParents(text3, includeLeaf: false);
			if (File.Exists(text3) && !IsOrdinaryFile(text3))
			{
				return;
			}
			if (File.Exists(text3) && new FileInfo(text3).Length > 262144)
			{
				string text4 = text3 + ".previous";
				if (File.Exists(text4) && !IsOrdinaryFile(text4))
				{
					return;
				}
				File.Move(text3, text4, overwrite: true);
			}
			File.AppendAllText(text3, $"{utcNow:O} {stage} transaction={id ?? "-"} {text}{Environment.NewLine}");
			_lastRecoveryFailure = text2;
			_lastRecoveryLog = utcNow;
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
		}
	}

	private string CreateRestoreJournalFolder()
	{
		string restoreJournalRoot = RestoreJournalRoot;
		CheckPlainParents(restoreJournalRoot, includeLeaf: true);
		Directory.CreateDirectory(restoreJournalRoot);
		string text = Path.Combine(restoreJournalRoot, Guid.NewGuid().ToString("N"));
		RequireRestoreJournalFolder(text);
		if (Directory.Exists(text) || File.Exists(text))
		{
			throw new IOException("还原日志目录意外冲突");
		}
		Directory.CreateDirectory(text);
		Directory.CreateDirectory(Path.Combine(text, "spool"));
		return text;
	}

	private void RequireRestoreJournalFolder(string folder)
	{
		string fullPath = Path.GetFullPath(folder);
		if (!SamePath(Path.GetDirectoryName(fullPath) ?? "", Path.GetFullPath(RestoreJournalRoot)) || !IsRestoreNonce(Path.GetFileName(fullPath)))
		{
			throw new IOException("还原日志目录身份不匹配");
		}
		CheckPlainParents(fullPath, includeLeaf: true);
	}

	private bool HasRestorePlan(string folder)
	{
		RequireRestoreJournalFolder(folder);
		string path = Path.Combine(folder, "plan.json");
		if (Directory.Exists(path))
		{
			throw new IOException("还原日志已被替换");
		}
		return File.Exists(path);
	}

	private void PublishRestorePlan(string folder, RestoreJournal journal)
	{
		string text = JsonSerializer.Serialize(journal, JsonOptions);
		if ((long)Encoding.UTF8.GetByteCount(text) > 67108864L)
		{
			throw new IOException("还原日志太大，未写入原存档");
		}
		WriteRecoveryMarker(folder, "plan.json", text);
	}

	private void WriteRecoveryMarker(string folder, string leaf, string payload)
	{
		RequireRestoreJournalFolder(folder);
		string text = Path.Combine(folder, leaf + ".tmp");
		if (File.Exists(text))
		{
			RemoveOwnedRecoveryFile(text);
		}
		WriteDurableText(text, payload);
		File.Move(text, Path.Combine(folder, leaf), overwrite: false);
	}

	private bool HasRecoveryMarker(string folder, string leaf, string expected)
	{
		string text = Path.Combine(folder, leaf);
		if (Directory.Exists(text))
		{
			throw new IOException("还原状态标记被替换");
		}
		if (!File.Exists(text))
		{
			return false;
		}
		if (!IsOrdinaryFile(text) || new FileInfo(text).Length > 64 || File.ReadAllText(text) != expected)
		{
			throw new IOException("还原状态标记无法核对，保留现场");
		}
		return true;
	}

	private RestoreJournal ReadRestorePlan(string folder)
	{
		RequireRestoreJournalFolder(folder);
		string text = Path.Combine(folder, "plan.json");
		bool flag = !IsOrdinaryFile(text);
		if (!flag)
		{
			long length = new FileInfo(text).Length;
			flag = ((length <= 0 || length > 67108864) ? true : false);
		}
		if (flag)
		{
			throw new IOException("还原日志无法读取，保留现场");
		}
		RestoreJournal restoreJournal = JsonSerializer.Deserialize<RestoreJournal>(File.ReadAllText(text), JsonOptions) ?? throw new IOException("还原日志为空，保留现场");
		flag = restoreJournal.Version != 1 || !SamePath(restoreJournal.Id, Path.GetFileName(folder)) || string.IsNullOrWhiteSpace(restoreJournal.GameId) || restoreJournal.Roots == null || restoreJournal.Roots.Length == 0 || restoreJournal.Items == null;
		if (!flag && restoreJournal.Items != null)
		{
			int num = restoreJournal.Items.Length;
			flag = ((num <= 0 || num > 60000) ? true : false);
		}
		if (flag)
		{
			throw new IOException("还原日志结构无法核对，保留现场");
		}
		return restoreJournal;
	}

	private static bool ValidRecoveryHash(string? h)
	{
		if (h != null)
		{
			if (h.Length == 64)
			{
				return h.All(delegate(char c)
				{
					switch (c)
					{
					case '0':
					case '1':
					case '2':
					case '3':
					case '4':
					case '5':
					case '6':
					case '7':
					case '8':
					case '9':
					case 'A':
					case 'B':
					case 'C':
					case 'D':
					case 'E':
					case 'F':
						return true;
					default:
						return false;
					}
				});
			}
			return false;
		}
		return true;
	}

	private RestoreJournalPath[] ValidateRestoreTargets(RestoreJournal journal)
	{
		RestoreJournal journal2 = journal;
		SaveGameTarget saveGameTarget = _config.Games.FirstOrDefault((SaveGameTarget g) => SamePath(g.GameId, journal2.GameId)) ?? throw new IOException("还原日志找不到对应游戏配置");
		HashSet<string> configured = new HashSet<string>(saveGameTarget.Paths.Select(CanonicalDirectory), StringComparer.OrdinalIgnoreCase);
		string[] array = journal2.Roots.Select(CanonicalDirectory).ToArray();
		if (array.Any((string r) => !configured.Contains(r)) || array.Distinct<string>(StringComparer.OrdinalIgnoreCase).Count() != array.Length)
		{
			throw new IOException("还原日志中的原目录与当前配置不同");
		}
		string[] array2 = array;
		int i;
		for (i = 0; i < array2.Length; i++)
		{
			RequireAvailableSaveRoot(array2[i]);
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> hashSet2 = new HashSet<string>(StringComparer.Ordinal);
		List<RestoreJournalPath> list = new List<RestoreJournalPath>(journal2.Items.Length);
		RestoreJournalItem[] items = journal2.Items;
		i = 0;
		while (i < items.Length)
		{
			RestoreJournalItem restoreJournalItem = items[i];
			if (restoreJournalItem != null && restoreJournalItem.Scope >= 0 && restoreJournalItem.Scope < array.Length && IsRestoreNonce(restoreJournalItem.Nonce) && hashSet2.Add(restoreJournalItem.Nonce) && ValidRecoveryHash(restoreJournalItem.OldHash) && ValidRecoveryHash(restoreJournalItem.NewHash) && (restoreJournalItem.OldHash != null || restoreJournalItem.NewHash != null) && !restoreJournalItem.OldAttributes.HasValue == (restoreJournalItem.OldHash == null))
			{
				FileAttributes? oldAttributes = restoreJournalItem.OldAttributes;
				if (!oldAttributes.HasValue || (oldAttributes.GetValueOrDefault() & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0)
				{
					string[] array3 = restoreJournalItem.Relative.Split(new char[2] { '\\', '/' }, StringSplitOptions.None);
					if (array3.Any((string p) => !ValidSaveSegment(p)) || IsRestoreTransactionSidecar(array3[^1]))
					{
						throw new IOException("还原日志目标名不安全");
					}
					string fullPath = Path.GetFullPath(Path.Combine(array[restoreJournalItem.Scope], Path.Combine(array3)));
					if (!IsPathUnder(array[restoreJournalItem.Scope], fullPath) || !hashSet.Add(fullPath))
					{
						throw new IOException("还原日志目标重复或不在原目录内");
					}
					CheckPlainParents(fullPath, includeLeaf: false);
					string text = Path.Combine(Path.GetDirectoryName(fullPath) ?? throw new IOException("无法定位还原目标目录"), ".maxtool-restore-" + restoreJournalItem.Nonce);
					list.Add(new RestoreJournalPath(restoreJournalItem, fullPath, text + ".pending", text + ".undo"));
					i++;
					continue;
				}
			}
			throw new IOException("还原日志条目无法核对");
		}
		return list.ToArray();
	}

	private static string? ReadOrdinaryRecoveryDigest(string path, bool exclusive = false)
	{
		try
		{
			if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
			{
				throw new IOException("还原目标或旁件已被替换为非普通文件");
			}
			if (!exclusive)
			{
				return FileDigest(path);
			}
			using FileStream source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
			return Convert.ToHexString(SHA256.HashData(source));
		}
		catch (FileNotFoundException)
		{
			return null;
		}
		catch (DirectoryNotFoundException)
		{
			return null;
		}
	}

	private static RestoreFacts ReadRecoveryFacts(RestoreJournalPath p, bool exclusive = false)
	{
		CheckPlainParents(p.Target, includeLeaf: false);
		return new RestoreFacts(ReadOrdinaryRecoveryDigest(p.Target, exclusive), ReadOrdinaryRecoveryDigest(p.Pending, exclusive), ReadOrdinaryRecoveryDigest(p.Undo, exclusive));
	}

	private static void RequireRecoveryFacts(RestoreJournalPath p, RestoreFacts f)
	{
		if ((f.Undo != null && f.Undo != p.Item.OldHash) || (f.Pending != null && f.Pending != p.Item.NewHash))
		{
			throw new IOException("还原旁件有新写入，已保留供检查");
		}
		if (f.Current == p.Item.OldHash || (f.Current == null && p.Item.OldHash != null && p.Item.NewHash != null && f.Undo == p.Item.OldHash && f.Pending == p.Item.NewHash) || (!(f.Current != p.Item.NewHash) && (p.Item.OldHash == null || !(f.Undo != p.Item.OldHash)) && (p.Item.NewHash == null || f.Pending == null)))
		{
			return;
		}
		throw new IOException("发现外部存档变更或原样旁件缺失，未覆盖");
	}

	private static void EnsureNotReadOnly(string path)
	{
		FileAttributes attributes = File.GetAttributes(path);
		if ((attributes & FileAttributes.ReadOnly) != 0)
		{
			File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
		}
	}

	private static void RollBackRestoreItem(RestoreJournalPath p)
	{
		RestoreFacts restoreFacts = ReadRecoveryFacts(p, exclusive: true);
		RequireRecoveryFacts(p, restoreFacts);
		if (restoreFacts.Current != p.Item.OldHash)
		{
			if (p.Item.OldHash == null)
			{
				EnsureNotReadOnly(p.Target);
				File.Move(p.Target, p.Pending, overwrite: false);
				if (ReadOrdinaryRecoveryDigest(p.Pending) != p.Item.NewHash)
				{
					try
					{
						File.Move(p.Pending, p.Target, overwrite: false);
					}
					catch (IOException)
					{
					}
					throw new IOException("回滚期间发现新写入，未清理这份数据");
				}
			}
			else if (restoreFacts.Current == null)
			{
				File.Move(p.Undo, p.Target, overwrite: false);
			}
			else
			{
				EnsureNotReadOnly(p.Target);
				File.Replace(p.Undo, p.Target, p.Pending, ignoreMetadataErrors: false);
				if (ReadOrdinaryRecoveryDigest(p.Pending) != p.Item.NewHash)
				{
					throw new IOException("回滚遇到外部写入，另一份内容已保留");
				}
			}
		}
		if (ReadOrdinaryRecoveryDigest(p.Target) != p.Item.OldHash)
		{
			throw new IOException("回滚后原档校验失败，已保留记录");
		}
		if ((((uint?)p.Item.OldAttributes & 1u) ?? 0) != 0)
		{
			File.SetAttributes(p.Target, File.GetAttributes(p.Target) | FileAttributes.ReadOnly);
		}
	}

	private void SettleRestoreJournal(string folder, RestoreJournal journal)
	{
		RestoreJournalPath[] array = ValidateRestoreTargets(journal);
		bool flag = HasRecoveryMarker(folder, "applying", journal.Id);
		bool num = HasRecoveryMarker(folder, "committed", journal.Id);
		bool flag2 = HasRecoveryMarker(folder, "reverted", journal.Id);
		if (num && (!flag || flag2))
		{
			throw new IOException("还原状态标记冲突，保留现场");
		}
		RestoreJournalPath[] array2;
		RestoreJournalPath[] array3;
		if (!num && !flag2)
		{
			if (flag)
			{
				array2 = array;
				array3 = array2;
				foreach (RestoreJournalPath p in array3)
				{
					RequireRecoveryFacts(p, ReadRecoveryFacts(p, exclusive: true));
				}
				foreach (RestoreJournalPath item in array.Reverse())
				{
					RollBackRestoreItem(item);
				}
			}
			else
			{
				array2 = array;
				for (int j = 0; j < array2.Length; j++)
				{
					if (ReadOrdinaryRecoveryDigest(array2[j].Undo) != null)
					{
						throw new IOException("准备阶段留有原样旁件，无法确认状态，已保留");
					}
				}
			}
			WriteRecoveryMarker(folder, "reverted", journal.Id);
		}
		array2 = array;
		array3 = array2;
		foreach (RestoreJournalPath restoreJournalPath in array3)
		{
			CheckPlainParents(restoreJournalPath.Target, includeLeaf: false);
			DeleteCheckedSidecar(restoreJournalPath.Undo, restoreJournalPath.Item.OldHash, permitPartialPreparation: false);
			DeleteCheckedSidecar(restoreJournalPath.Pending, restoreJournalPath.Item.NewHash, !flag);
		}
		RemoveCompletedRestore(folder);
	}

	private static void DeleteCheckedSidecar(string path, string? expected, bool permitPartialPreparation)
	{
		string? text = ReadOrdinaryRecoveryDigest(path);
		if (text != null)
		{
			if (text != expected && (!permitPartialPreparation || expected == null))
			{
				throw new IOException("还原临时件有未识别内容，已保留");
			}
			RemoveOwnedRecoveryFile(path);
		}
	}

	private static void RemoveOwnedRecoveryFile(string path)
	{
		if (Directory.Exists(path))
		{
			throw new IOException("还原文件被换成目录，已保留");
		}
		try
		{
			if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
			{
				throw new IOException("还原旁件不是普通文件，已保留");
			}
			EnsureNotReadOnly(path);
			File.Delete(path);
		}
		catch (FileNotFoundException)
		{
		}
		catch (DirectoryNotFoundException)
		{
		}
	}

	private void RemoveUnpreparedRestore(string folder)
	{
		string folder2 = folder;
		RequireRestoreJournalFolder(folder2);
		if (HasRestorePlan(folder2) || new string[3] { "applying", "committed", "reverted" }.Any((string x) => File.Exists(Path.Combine(folder2, x))))
		{
			throw new IOException("还原留有状态标记但缺少完整日志，已保留现场");
		}
		RemoveOwnedRestoreSpool(folder2);
		RemoveOwnedRecoveryFile(Path.Combine(folder2, "plan.json.tmp"));
		Directory.Delete(folder2, recursive: false);
	}

	private void RemoveOwnedRestoreSpool(string folder)
	{
		RequireRestoreJournalFolder(folder);
		string path = Path.Combine(folder, "spool");
		CheckPlainParents(path, includeLeaf: true);
		if (!Directory.Exists(path))
		{
			return;
		}
		foreach (string item in Directory.EnumerateFileSystemEntries(path))
		{
			string fileName = Path.GetFileName(item);
			bool flag = !fileName.StartsWith("entry-", StringComparison.Ordinal);
			if (!flag)
			{
				int length = fileName.Length;
				flag = ((length <= 6 || length > 12) ? true : false);
			}
			if (flag || !fileName.AsSpan(6).ToString().All(char.IsAsciiDigit))
			{
				throw new IOException("还原工作目录包含无法确认的项目，已保留");
			}
			RemoveOwnedRecoveryFile(item);
		}
		Directory.Delete(path, recursive: false);
	}

	private void RemoveCompletedRestore(string folder)
	{
		RequireRestoreJournalFolder(folder);
		RemoveOwnedRestoreSpool(folder);
		string text = folder + ".done";
		string fullPath = Path.GetFullPath(RestoreJournalRoot);
		if (!SamePath(Path.GetDirectoryName(Path.GetFullPath(text)) ?? "", fullPath) || Directory.Exists(text) || File.Exists(text))
		{
			throw new IOException("还原完成目录冲突，保留已完成记录");
		}
		Directory.Move(folder, text);
		CheckPlainParents(text, includeLeaf: true);
		try
		{
			string[] array = new string[4] { "plan.json", "applying", "committed", "reverted" };
			foreach (string text2 in array)
			{
				RemoveOwnedRecoveryFile(Path.Combine(text, text2));
				RemoveOwnedRecoveryFile(Path.Combine(text, text2 + ".tmp"));
			}
			Directory.Delete(text, recursive: false);
		}
		catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
		}
	}
}
