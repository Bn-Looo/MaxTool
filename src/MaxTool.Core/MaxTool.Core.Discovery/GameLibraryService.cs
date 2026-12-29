using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Analysis;
using MaxTool.Core.Config;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;

namespace MaxTool.Core.Discovery;

public sealed class GameLibraryService
{
	public sealed record HiddenGame(string GameId, string Title);

	public sealed record RemovedGameInfo(string RemovalId, string GameId, string Title, string Source, DateTimeOffset RemovedAt, string? DisplayPath = null);

	public sealed record LocalLibraryManagement(bool Ok, string? Message, IReadOnlyList<HiddenGame> Hidden, IReadOnlyList<RemovedGameInfo> Removed, IReadOnlyList<string> ExcludedGameIds);

	public sealed record LocalLibraryMutation(bool Ok, string Message, string? UndoToken = null, bool LibraryChanged = false, bool ManualRegistrationChanged = false);

	private sealed record OldVisibilityUndo(DateTimeOffset ExpiresAt, string Id, bool WasSetToHidden, HiddenGame? Prior);

	private sealed record Removal(string RemovalId, string GameId, string Title, string Source, DateTimeOffset RemovedAt, string? InstallPath, string? LaunchPath, GameEntry? PriorRegistration);

	private sealed record LibraryLedger(int Version, List<GameEntry> Registrations, List<Removal> Removals);

	public sealed record SteamReceiveResult(IReadOnlyList<GameEntry> Saved, int DuplicateCount, int ExcludedCount);

	private const string ArtworkHostBase = "https://artwork.maxtool.local/";

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		WriteIndented = true
	};

	private readonly SteamLibraryScanner _steamScanner = new SteamLibraryScanner();

	private readonly EpicGogXboxScanner _otherScanner = new EpicGogXboxScanner();

	private readonly InjectionEngine _injection;

	private readonly string _customGamesPath;

	private readonly string _artworkRoot;

	private readonly string _coverMapPath;

	private readonly object _localLibraryGate = new object();

	private readonly Dictionary<string, OldVisibilityUndo> _oldVisibilityUndo = new Dictionary<string, OldVisibilityUndo>(StringComparer.Ordinal);

	public string ArtworkDirectory => _artworkRoot;

	private string HiddenEntriesPath => Path.Combine(Path.GetDirectoryName(_customGamesPath) ?? throw new IOException("Missing parent directory."), "hidden_poster_games.json");

	private string LocalLedgerPath => Path.Combine(Path.GetDirectoryName(_customGamesPath) ?? throw new IOException("Missing parent directory."), "game_library_local_v2.json");

	public GameLibraryService(InjectionEngine injectionEngine, string? appDataRoot = null)
	{
		_injection = injectionEngine;
		string path = MaxToolPaths.ResolveAppDataRoot(appDataRoot);
		_customGamesPath = Path.Combine(path, "custom_games.json");
		_artworkRoot = Path.Combine(path, "artwork");
		_coverMapPath = Path.Combine(path, "cover_overrides.json");
	}

	public void SetCoverOverride(string gameId, string fileName)
	{
		if (!string.IsNullOrWhiteSpace(gameId) && !string.IsNullOrWhiteSpace(fileName))
		{
			Dictionary<string, string> dictionary = ReadCoverMap();
			dictionary[gameId] = fileName;
			WriteCoverMap(dictionary);
		}
	}

	public void RemoveCoverOverride(string gameId)
	{
		Dictionary<string, string> dictionary = ReadCoverMap();
		if (dictionary.Remove(gameId))
		{
			WriteCoverMap(dictionary);
		}
	}

	public string? GetCoverOverride(string gameId)
	{
		if (!ReadCoverMap().TryGetValue(gameId, out string? value))
		{
			return null;
		}
		return value;
	}

	private Dictionary<string, string> ReadCoverMap()
	{
		Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (!File.Exists(_coverMapPath))
		{
			return dictionary;
		}
		try
		{
			Dictionary<string, string>? dictionary2 = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_coverMapPath), JsonOptions);
			return (dictionary2 == null) ? dictionary : new Dictionary<string, string>(dictionary2, StringComparer.OrdinalIgnoreCase);
		}
		catch
		{
			return dictionary;
		}
	}

	private void WriteCoverMap(Dictionary<string, string> map)
	{
		string text = _coverMapPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			string? directoryName = Path.GetDirectoryName(_coverMapPath);
			if (!string.IsNullOrEmpty(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			File.WriteAllText(text, JsonSerializer.Serialize(map, JsonOptions));
			File.Move(text, _coverMapPath, overwrite: true);
		}
		catch
		{
		}
		finally
		{
			try
			{
				File.Delete(text);
			}
			catch
			{
			}
		}
	}

	private void ApplyCoverOverrides(IEnumerable<GameEntry> games)
	{
		Dictionary<string, string> dictionary = ReadCoverMap();
		if (dictionary.Count == 0)
		{
			return;
		}
		foreach (GameEntry game in games)
		{
			if (dictionary.TryGetValue(game.Id, out var value) && !string.IsNullOrWhiteSpace(value))
			{
				string fileName = Path.GetFileName(value);
				if (File.Exists(Path.Combine(_artworkRoot, fileName)))
				{
					game.CoverImageUrl = "https://artwork.maxtool.local/" + Uri.EscapeDataString(fileName);
				}
			}
		}
	}

	public async Task<IReadOnlyList<GameEntry>> ScanAllAsync(IEnumerable<string>? excludedIds = null, CancellationToken ct = default(CancellationToken))
	{
		HashSet<string> excluded = ((excludedIds == null) ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(excludedIds, StringComparer.OrdinalIgnoreCase));
		Task<IReadOnlyList<GameEntry>> steamRun = Task.Run(() => _steamScanner.Scan(), ct);
		Task<IReadOnlyList<GameEntry>> platformRun = Task.Run(() => _otherScanner.ScanAll(), ct);
		IReadOnlyList<GameEntry> manualEntries = LoadCustomGames();
		await Task.WhenAll<IReadOnlyList<GameEntry>>(steamRun, platformRun).ConfigureAwait(continueOnCapturedContext: false);
		Dictionary<string, GameEntry> dictionary = new Dictionary<string, GameEntry>(StringComparer.OrdinalIgnoreCase);
		foreach (GameEntry item in steamRun.Result.Concat(platformRun.Result).Concat(manualEntries))
		{
			ct.ThrowIfCancellationRequested();
			string installDirectory = item.InstallDirectory;
			if (!string.IsNullOrWhiteSpace(installDirectory) && Directory.Exists(installDirectory))
			{
				string key = Path.GetFullPath(installDirectory).TrimEnd(Path.DirectorySeparatorChar);
				if (!dictionary.TryGetValue(key, out var value))
				{
					EnrichGame(item, excluded);
					dictionary[key] = item;
				}
				else if (item.Platform == GamePlatform.Custom && value.Platform != GamePlatform.Custom)
				{
					AdoptManualLaunch(value, item);
				}
			}
		}
		ApplyCoverOverrides(dictionary.Values);
		return (from g in dictionary.Values
			orderby g.IsCurrentlyRunning descending, g.Injection.IsInjected descending, g.NativeUpscalers.HasAnyUpscaler descending
			select g).ThenBy<GameEntry, string>((GameEntry g) => g.Title, StringComparer.OrdinalIgnoreCase).ToList();
	}

	private static void AdoptManualLaunch(GameEntry platformEntry, GameEntry manualEntry)
	{
		string? text = FirstExisting(manualEntry.LaunchExecutablePath, manualEntry.MainExecutablePath);
		if (text != null)
		{
			platformEntry.LaunchExecutablePath = text;
		}
		platformEntry.LaunchUri = null;
		platformEntry.Platform = GamePlatform.Custom;
	}

	private static string? FirstExisting(params string?[] candidates)
	{
		foreach (string? text in candidates)
		{
			if (!string.IsNullOrWhiteSpace(text) && File.Exists(text))
			{
				return text;
			}
		}
		return null;
	}

	public GameEntry EnrichGame(GameEntry game, HashSet<string>? excluded = null)
	{
		if (game.Platform == GamePlatform.Custom && string.IsNullOrWhiteSpace(game.LaunchExecutablePath) && !string.IsNullOrWhiteSpace(game.MainExecutablePath) && File.Exists(game.MainExecutablePath))
		{
			game.LaunchExecutablePath = game.MainExecutablePath;
		}
		ResolvedGameLayout resolvedGameLayout = ExecutableResolver.Resolve(game.InstallDirectory, game.MainExecutablePath);
		game.Engine = resolvedGameLayout.Engine;
		game.TargetRenderDirectory = resolvedGameLayout.TargetRenderDirectory;
		if (!string.IsNullOrWhiteSpace(resolvedGameLayout.MainExecutablePath))
		{
			game.MainExecutablePath = resolvedGameLayout.MainExecutablePath;
		}
		game.Architecture = resolvedGameLayout.Architecture;
		game.NativeUpscalers = resolvedGameLayout.Upscalers;
		game.IsWritable = resolvedGameLayout.IsWritable;
		game.AntiCheat = AntiCheatDetector.Detect(game.InstallDirectory, game.TargetRenderDirectory);
		game.AutoInjectExcluded = excluded?.Contains(game.Id) ?? false;
		RefreshInjectionStatus(game);
		return game;
	}

	public void RefreshInjectionStatus(GameEntry game)
	{
		InjectionManifest? injectionManifest = _injection.ReadManifest(game.TargetRenderDirectory);
		string path = Path.Combine(game.TargetRenderDirectory, "OptiScaler.ini");
		if (injectionManifest == null)
		{
			InjectionEngine.ExternalOptiScalerInfo? externalOptiScalerInfo = _injection.DetectExternalOptiScaler(game.TargetRenderDirectory);
			if (externalOptiScalerInfo == null)
			{
				game.Injection = new InjectionStatus
				{
					IsInjected = false,
					InjectionSource = "none"
				};
				return;
			}
			OptiScalerConfig? optiScalerConfig = null;
			if (File.Exists(path))
			{
				try
				{
					optiScalerConfig = PresetCatalog.ReadConfigFromIni(IniDocument.Load(path));
				}
				catch
				{
				}
			}
			game.Injection = new InjectionStatus
			{
				IsInjected = true,
				InjectionSource = "external",
				ProxyDllName = externalOptiScalerInfo.ProxyDllName,
				PresetId = ((optiScalerConfig == null) ? null : PresetCatalog.MatchPresetId(optiScalerConfig)),
				OptiScalerVersion = externalOptiScalerInfo.OptiScalerVersion,
				HasOptiPatcher = externalOptiScalerInfo.HasOptiPatcher,
				HasFakenvapi = externalOptiScalerInfo.HasFakenvapi,
				LastLogSnippet = InjectionEngine.ReadOptiScalerLogSnippet(game.TargetRenderDirectory),
				AppliedConfig = optiScalerConfig
			};
			return;
		}
		OptiScalerConfig? optiScalerConfig2 = injectionManifest.AppliedConfig?.Clone();
		if (File.Exists(path))
		{
			try
			{
				optiScalerConfig2 = PresetCatalog.ReadConfigFromIni(IniDocument.Load(path), injectionManifest.AppliedConfig);
			}
			catch
			{
			}
		}
		string text = ((optiScalerConfig2 == null) ? injectionManifest.PresetId : PresetCatalog.MatchPresetId(optiScalerConfig2));
		game.Injection = new InjectionStatus
		{
			IsInjected = true,
			InjectionSource = "maxtool",
			ProxyDllName = injectionManifest.ProxyDllName,
			PresetId = (string.IsNullOrWhiteSpace(text) ? injectionManifest.PresetId : text),
			OptiScalerVersion = injectionManifest.OptiScalerVersion,
			HasOptiPatcher = injectionManifest.HasOptiPatcher,
			HasFakenvapi = injectionManifest.HasFakenvapi,
			InjectedAtUtc = injectionManifest.InjectedAtUtc,
			LastLogSnippet = InjectionEngine.ReadOptiScalerLogSnippet(game.TargetRenderDirectory),
			AppliedConfig = optiScalerConfig2
		};
	}

	public GameEntry AddCustomGame(string pathInput, string? customTitle = null)
	{
		string? text = null;
		string? path;
		if (File.Exists(pathInput))
		{
			text = Path.GetFullPath(pathInput);
			path = Path.GetDirectoryName(text);
		}
		else
		{
			if (!Directory.Exists(pathInput))
			{
				throw new DirectoryNotFoundException("找不到目标游戏路径: " + pathInput);
			}
			path = Path.GetFullPath(pathInput);
		}
		string installDir = CanonicalPath(path, directory: true) ?? throw new InvalidOperationException("请选游戏目录或启动文件，不要选整块盘。");
		string text2 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(installDir.ToLowerInvariant()))).Substring(0, 12);
		string title = ((!string.IsNullOrWhiteSpace(customTitle)) ? customTitle.Trim() : ((text != null) ? Path.GetFileNameWithoutExtension(text) : Path.GetFileName(installDir.TrimEnd(Path.DirectorySeparatorChar))));
		GameEntry entry = new GameEntry
		{
			Id = "custom:" + text2,
			Title = title,
			Platform = GamePlatform.Custom,
			InstallDirectory = installDir,
			TargetRenderDirectory = installDir,
			MainExecutablePath = text,
			LaunchExecutablePath = text
		};
		EnrichGame(entry);
		if (!string.IsNullOrWhiteSpace(text))
		{
			entry.LaunchExecutablePath = text;
		}
		lock (_localLibraryGate)
		{
			LibraryLedger libraryLedger = ReadLocalLibraryLedger();
			List<GameEntry> list = libraryLedger.Registrations.Where((GameEntry g) => SameId(g.Id, entry.Id) || SameId(CanonicalPath(g.InstallDirectory, directory: true), installDir)).ToList();
			if (list.Count > 1)
			{
				throw new InvalidOperationException("这个目录有不止一条旧登记。为了不盖错，请先核对，再添加。");
			}
			string? newLauncher = CanonicalLauncher(entry);
			List<Removal> list2 = libraryLedger.Removals.Where(delegate(Removal r)
			{
				if (!IsSameRemovalTarget(r, entry))
				{
					GameEntry? priorRegistration2 = r.PriorRegistration;
					if (priorRegistration2 != null && SameId(CanonicalPath(priorRegistration2.InstallDirectory, directory: true), installDir))
					{
						string? text3 = CanonicalLauncher(priorRegistration2);
						if (text3 != null)
						{
							return SameId(newLauncher, text3);
						}
						return true;
					}
					return false;
				}
				return true;
			}).ToList();
			if (list.Count == 1)
			{
				entry.Id = list[0].Id;
			}
			else if (list2.Count == 1)
			{
				GameEntry? priorRegistration = list2[0].PriorRegistration;
				if (priorRegistration != null)
				{
					entry.Id = priorRegistration.Id;
				}
			}
			foreach (GameEntry item in list)
			{
				libraryLedger.Registrations.Remove(item);
			}
			libraryLedger.Registrations.Add(entry);
			foreach (Removal item2 in list2)
			{
				libraryLedger.Removals.Remove(item2);
			}
			WriteLibraryLedger(libraryLedger);
		}
		return entry;
	}

	private List<GameEntry> LoadCustomGames()
	{
		lock (_localLibraryGate)
		{
			try
			{
				return ReadLocalLibraryLedger().Registrations;
			}
			catch
			{
				return new List<GameEntry>();
			}
		}
	}

	public LocalLibraryManagement GetLocalManagement(IEnumerable<GameEntry>? currentGames = null)
	{
		lock (_localLibraryGate)
		{
			List<HiddenGame> source = new List<HiddenGame>();
			LibraryLedger? libraryLedger = null;
			string? text = null;
			try
			{
				libraryLedger = ReadLocalLibraryLedger();
			}
			catch
			{
				text = "读不到本机游戏库的移出记录。请重试；还没有改任何登记。";
			}
			try
			{
				source = ReadLocalList<HiddenGame>(HiddenEntriesPath);
			}
			catch
			{
				if (text == null)
				{
					text = "读不到旧版隐藏记录。请重试；还没有改任何登记。";
				}
			}
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (Removal item in libraryLedger?.Removals ?? new List<Removal>())
			{
				hashSet.Add(item.GameId);
				GameEntry? priorRegistration = item.PriorRegistration;
				if (priorRegistration != null)
				{
					hashSet.Add(priorRegistration.Id);
				}
				string? text2 = PathIdentity(item.InstallPath, item.LaunchPath);
				if (text2 != null)
				{
					hashSet2.Add(text2);
				}
			}
			if (hashSet2.Count != 0)
			{
				foreach (GameEntry item2 in currentGames ?? Array.Empty<GameEntry>())
				{
					if (!hashSet.Contains(item2.Id))
					{
						string? text3 = GamePathIdentity(item2);
						if (text3 != null && hashSet2.Contains(text3))
						{
							hashSet.Add(item2.Id);
						}
					}
				}
			}
			RemovedGameInfo[] removed = (libraryLedger?.Removals.OrderByDescending((Removal g) => g.RemovedAt).ThenBy<Removal, string>((Removal g) => g.Title, StringComparer.OrdinalIgnoreCase))?.Select((Removal r) => new RemovedGameInfo(r.RemovalId, r.GameId, r.Title, r.Source, r.RemovedAt, LocalDisplayPath(r.LaunchPath) ?? LocalDisplayPath(r.InstallPath))).ToArray() ?? Array.Empty<RemovedGameInfo>();
			return new LocalLibraryManagement(text == null, text, source.OrderBy<HiddenGame, string>((HiddenGame g) => g.Title, StringComparer.OrdinalIgnoreCase).ToArray(), removed, hashSet.OrderBy<string, string>((string x) => x, StringComparer.OrdinalIgnoreCase).ToArray());
		}
	}

	public LocalLibraryMutation MutateLocalManagement(string gameId, string action, GameEntry? knownGame, string? undoToken, string? removalId = null, IReadOnlyList<GameEntry>? currentGames = null)
	{
		lock (_localLibraryGate)
		{
			try
			{
				DateTimeOffset now = DateTimeOffset.UtcNow;
				string[] array = _oldVisibilityUndo.Where<KeyValuePair<string, OldVisibilityUndo>>(delegate(KeyValuePair<string, OldVisibilityUndo> p)
				{
					KeyValuePair<string, OldVisibilityUndo> keyValuePair2 = p;
					return keyValuePair2.Value.ExpiresAt <= now;
				}).Select(delegate(KeyValuePair<string, OldVisibilityUndo> p)
				{
					KeyValuePair<string, OldVisibilityUndo> keyValuePair = p;
					return keyValuePair.Key;
				}).ToArray();
				foreach (string key in array)
				{
					_oldVisibilityUndo.Remove(key);
				}
				if (action == "hide" || action == "show")
				{
					return ChangeLegacyVisibility(gameId, action == "hide", knownGame, now);
				}
				if (action == "undo" && undoToken != null && _oldVisibilityUndo.TryGetValue(undoToken, out OldVisibilityUndo? old))
				{
					List<HiddenGame> list = ReadLocalList<HiddenGame>(HiddenEntriesPath);
					if (list.Any((HiddenGame x) => SameId(x.GameId, old.Id)) != old.WasSetToHidden)
					{
						return new LocalLibraryMutation(Ok: false, "这个旧隐藏状态已经改过，不能再撤销这一步。");
					}
					list.RemoveAll((HiddenGame x) => SameId(x.GameId, old.Id));
					if ((object?)old.Prior != null)
					{
						list.Add(old.Prior);
					}
					WriteLocalList(HiddenEntriesPath, list);
					_oldVisibilityUndo.Remove(undoToken);
					return new LocalLibraryMutation(Ok: true, "已恢复上一次旧隐藏状态。");
				}
				if (action == "undo" || action == "restoreRemoved")
				{
					string? text = ((action == "undo") ? undoToken : removalId);
					if (text == null || !Guid.TryParseExact(text, "N", out var _))
					{
						return new LocalLibraryMutation(Ok: false, "没有找到这条移出记录。");
					}
					return RestoreLocalRemoval(ReadLocalLibraryLedger(), text, currentGames);
				}
				if (!(action == "remove") && !(action == "removeManual"))
				{
					return new LocalLibraryMutation(Ok: false, "不认识这项游戏库操作。");
				}
				if (string.IsNullOrWhiteSpace(gameId) || gameId.Length > 256)
				{
					return new LocalLibraryMutation(Ok: false, "还没选游戏。");
				}
				return RemoveLocalRegistration(ReadLocalLibraryLedger(), gameId, knownGame, action == "removeManual", now);
			}
			catch (Exception ex) when (((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is NotSupportedException) ? 1 : 0) != 0)
			{
				return new LocalLibraryMutation(Ok: false, "本机游戏库清单没能保存或读回，未确认改动。请检查文件是否正在使用，稍后重试。");
			}
		}
	}

	private LocalLibraryMutation RemoveLocalRegistration(LibraryLedger state, string id, GameEntry? knownGame, bool requireManual, DateTimeOffset now)
	{
		string id2 = id;
		GameEntry? knownGame2 = knownGame;
		Removal? removal = state.Removals.FirstOrDefault((Removal x) => SameId(x.GameId, id2) || SameId(x.PriorRegistration?.Id, id2) || (knownGame2 != null && IsSameRemovalTarget(x, knownGame2)));
		if ((object?)removal != null)
		{
			return new LocalLibraryMutation(Ok: true, "这项已移出，可手动重新添加或主动扫描找回。", removal.RemovalId, LibraryChanged: true);
		}
		if (knownGame2 == null || !SameId(knownGame2.Id, id2) || knownGame2.Platform == GamePlatform.RunningProcess)
		{
			return new LocalLibraryMutation(Ok: false, "这个游戏不在当前游戏库里，请先刷新。没有改动任何文件。");
		}
		string? installPath = CanonicalPath(knownGame2.InstallDirectory, directory: true);
		string? launchPath = CanonicalLauncher(knownGame2);
		List<GameEntry> list = state.Registrations.Where((GameEntry e) => SameId(e.Id, id2)).ToList();
		if (list.Count == 0 && installPath != null)
		{
			list = state.Registrations.Where(delegate(GameEntry e)
			{
				if (SameId(CanonicalPath(e.InstallDirectory, directory: true), installPath))
				{
					string? text = CanonicalLauncher(e);
					if (text != null)
					{
						if (launchPath != null)
						{
							return SameId(text, launchPath);
						}
						return false;
					}
					return true;
				}
				return false;
			}).ToList();
		}
		if (list.Count > 1 || (knownGame2.Platform == GamePlatform.Custom && IsManualId(id2) && list.Count == 0) || (requireManual && list.Count == 0))
		{
			return new LocalLibraryMutation(Ok: false, "没有找到唯一的收录登记。为免移错，没有改动；请刷新后再选。");
		}
		GameEntry? gameEntry = ((list.Count == 1) ? list[0] : null);
		bool flag = gameEntry != null && !IsManualId(id2) && !SameId(gameEntry.Id, id2);
		Removal removal2 = new Removal(Guid.NewGuid().ToString("N"), id2, knownGame2.Title, (gameEntry == null) ? "scan" : (flag ? "both" : "manual"), now, installPath, launchPath, gameEntry);
		if (gameEntry != null)
		{
			state.Registrations.Remove(gameEntry);
		}
		state.Removals.Add(removal2);
		WriteLibraryLedger(state);
		return new LocalLibraryMutation(Ok: true, "已移出；可主动扫描或手动添加找回。没有删除游戏文件、封面、配置或存档。", removal2.RemovalId, LibraryChanged: true, gameEntry != null);
	}

	public bool RestoreFoundOnManualScan(IReadOnlyList<GameEntry> scanned)
	{
		lock (_localLibraryGate)
		{
			var ledger = ReadLocalLibraryLedger();
			bool restored = false;
			foreach (var removed in ledger.Removals.ToArray())
			{
				var prior = removed.PriorRegistration;
				var knownExe = prior == null ? null : FirstExisting(prior.LaunchExecutablePath, prior.MainExecutablePath);
				if (!scanned.Any(game => IsSameRemovalTarget(removed, game)) && knownExe == null) continue;
				if (RestoreLocalRemoval(ledger, removed.RemovalId, scanned).Ok) restored = true;
			}
			return restored;
		}
	}

	private LocalLibraryMutation RestoreLocalRemoval(LibraryLedger state, string token, IReadOnlyList<GameEntry>? currentGames)
	{
		string token2 = token;
		Removal? record = state.Removals.SingleOrDefault((Removal x) => string.Equals(x.RemovalId, token2, StringComparison.Ordinal));
		if ((object?)record == null)
		{
			return new LocalLibraryMutation(Ok: false, "找不到这条移出记录，可能已经重新添加。");
		}
		GameEntry? registration = record.PriorRegistration;
		if (registration != null)
		{
			string? path = CanonicalPath(registration.InstallDirectory, directory: true);
			if (path == null || !Directory.Exists(path))
			{
				return new LocalLibraryMutation(Ok: false, "原游戏目录现在找不到，尚未重新加入。可以选现在的实际位置添加。");
			}
			if (state.Registrations.Any((GameEntry g) => SameId(g.Id, registration.Id) || (path != null && SameId(CanonicalPath(g.InstallDirectory, directory: true), path))))
			{
				return new LocalLibraryMutation(Ok: false, "这个目录已有新的手动登记，没有覆盖它。");
			}
			state.Registrations.Add(registration);
		}
		state.Removals.Remove(record);
		WriteLibraryLedger(state);
		bool flag = record.PriorRegistration != null || (currentGames?.Any((GameEntry g) => IsSameRemovalTarget(record, g)) ?? false);
		return new LocalLibraryMutation(Ok: true, flag ? "已重新加入游戏库，未改动任何游戏文件或存档。" : "已允许它重新加入游戏库。等下次扫描找到游戏后就会显示。", null, LibraryChanged: true, record.PriorRegistration != null);
	}

	private LocalLibraryMutation ChangeLegacyVisibility(string gameId, bool hide, GameEntry? known, DateTimeOffset now)
	{
		string gameId2 = gameId;
		if (string.IsNullOrWhiteSpace(gameId2) || gameId2.Length > 256)
		{
			return new LocalLibraryMutation(Ok: false, "还没选游戏。");
		}
		if (hide && (known == null || !SameId(known.Id, gameId2)))
		{
			return new LocalLibraryMutation(Ok: false, "已经找不到这个游戏，没有改动。");
		}
		List<HiddenGame> list = ReadLocalList<HiddenGame>(HiddenEntriesPath);
		HiddenGame? hiddenGame = list.FirstOrDefault((HiddenGame x) => SameId(x.GameId, gameId2));
		if (hide == ((object?)hiddenGame != null))
		{
			return new LocalLibraryMutation(Ok: true, hide ? "这条旧隐藏记录已经存在。" : "没有这条旧隐藏记录。");
		}
		list.RemoveAll((HiddenGame x) => SameId(x.GameId, gameId2));
		if (hide && known != null)
		{
			list.Add(new HiddenGame(gameId2, known.Title));
		}
		WriteLocalList(HiddenEntriesPath, list);
		if (_oldVisibilityUndo.Count >= 32)
		{
			_oldVisibilityUndo.Remove(_oldVisibilityUndo.MinBy((KeyValuePair<string, OldVisibilityUndo> x) => x.Value.ExpiresAt).Key);
		}
		string text = Guid.NewGuid().ToString("N");
		_oldVisibilityUndo.Add(text, new OldVisibilityUndo(now.AddMinutes(10.0), gameId2, hide, hiddenGame));
		return new LocalLibraryMutation(Ok: true, hide ? "已更新旧隐藏记录。" : "已恢复显示旧版隐藏的游戏。", text);
	}

	private static bool IsManualId(string id)
	{
		return id.StartsWith("custom:", StringComparison.OrdinalIgnoreCase);
	}

	private static bool IsSameRemovalTarget(Removal r, GameEntry game)
	{
		if (SameId(r.GameId, game.Id) || SameId(r.PriorRegistration?.Id, game.Id))
		{
			return true;
		}
		return SameId(PathIdentity(r.InstallPath, r.LaunchPath), GamePathIdentity(game));
	}

	private static string? GamePathIdentity(GameEntry game)
	{
		return PathIdentity(CanonicalPath(game.InstallDirectory, directory: true), CanonicalLauncher(game));
	}

	private static string? PathIdentity(string? install, string? launch)
	{
		if (install == null || launch == null)
		{
			return null;
		}
		return install + "\0" + launch;
	}

	private static bool SameId(string? a, string? b)
	{
		if (!string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b))
		{
			return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private static string? LocalDisplayPath(string? path)
	{
		bool flag = string.IsNullOrEmpty(path);
		if (!flag && path != null)
		{
			int length = path.Length;
			flag = ((length < 3 || length > 1024) ? true : false);
		}
		if (flag || path == null || ((path[0] < 'A' || path[0] > 'Z') && (path[0] < 'a' || path[0] > 'z')) || path[1] != ':' || (path[2] != '\\' && path[2] != '/') || path.Any((char ch) => char.IsControl(ch) || char.GetUnicodeCategory(ch) == UnicodeCategory.Format))
		{
			return null;
		}
		return path;
	}

	private static string? CanonicalLauncher(GameEntry? game)
	{
		return CanonicalPath(game?.LaunchExecutablePath) ?? CanonicalPath(game?.MainExecutablePath);
	}

	private static string? CanonicalPath(string? path, bool directory = false)
	{
		if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
		{
			return null;
		}
		try
		{
			string text = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
			return (directory && string.Equals(text, Path.GetPathRoot(text), StringComparison.OrdinalIgnoreCase)) ? null : text;
		}
		catch (Exception ex) when (((ex is ArgumentException || ex is NotSupportedException || ex is IOException) ? 1 : 0) != 0)
		{
			return null;
		}
	}

	private LibraryLedger ReadLocalLibraryLedger()
	{
		string json;
		try
		{
			json = File.ReadAllText(LocalLedgerPath);
		}
		catch (FileNotFoundException)
		{
			return ValidateLibraryLedger(new LibraryLedger(1, ReadLocalList<GameEntry>(_customGamesPath), new List<Removal>()));
		}
		catch (DirectoryNotFoundException)
		{
			return ValidateLibraryLedger(new LibraryLedger(1, ReadLocalList<GameEntry>(_customGamesPath), new List<Removal>()));
		}
		return ValidateLibraryLedger(JsonSerializer.Deserialize<LibraryLedger>(json, JsonOptions));
	}

	private static LibraryLedger ValidateLibraryLedger(LibraryLedger? state)
	{
		if ((object?)state == null || state.Version != 1 || state.Registrations == null || state.Removals == null || state.Registrations.Any((GameEntry r) => r == null || string.IsNullOrWhiteSpace(r.Id)) || state.Removals.Any(delegate(Removal r)
		{
			Guid result;
			bool flag = (object)r == null || !Guid.TryParseExact(r.RemovalId, "N", out result) || string.IsNullOrWhiteSpace(r.GameId);
			if (!flag && r != null)
			{
				bool flag2;
				switch (r.Source)
				{
				case "manual":
				case "scan":
				case "both":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag = !flag2;
			}
			return flag;
		}) || state.Removals.Select((Removal r) => r.RemovalId).Distinct<string>(StringComparer.Ordinal).Count() != state.Removals.Count)
		{
			throw new IOException("库登记文件不完整，未覆盖。");
		}
		return state;
	}

	private void WriteLibraryLedger(LibraryLedger state)
	{
		ValidateLibraryLedger(state);
		WriteLocalJson(LocalLedgerPath, state, Verify);
		static bool Verify(LibraryLedger before, LibraryLedger? after)
		{
			LibraryLedger libraryLedger = ValidateLibraryLedger(after);
			if (before.Version == libraryLedger.Version && before.Registrations.Select((GameEntry e) => e.Id).SequenceEqual<string>(libraryLedger.Registrations.Select((GameEntry e) => e.Id), StringComparer.Ordinal))
			{
				return before.Removals.Select((Removal r) => r.RemovalId).SequenceEqual<string>(libraryLedger.Removals.Select((Removal r) => r.RemovalId), StringComparer.Ordinal);
			}
			return false;
		}
	}

	private static List<T> ReadLocalList<T>(string path)
	{
		try
		{
			List<T>? obj = JsonSerializer.Deserialize<List<T>>(File.ReadAllText(path), JsonOptions) ?? throw new IOException("本机清单内容为空，未覆盖");
			if (obj.Any((T row) => row == null))
			{
				throw new IOException("本机清单有无效条目，未覆盖");
			}
			return obj;
		}
		catch (FileNotFoundException)
		{
			return new List<T>();
		}
		catch (DirectoryNotFoundException)
		{
			return new List<T>();
		}
	}

	private static void WriteLocalList<T>(string path, List<T> rows)
	{
		WriteLocalJson(path, rows, (List<T> before, List<T>? after) => after != null && before.Count == after.Count);
	}

	private static void WriteLocalJson<T>(string path, T obj, Func<T, T?, bool> verify)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path) ?? throw new IOException("Missing parent directory."));
		string text = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			using (FileStream fileStream = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
			{
				JsonSerializer.Serialize(fileStream, obj, JsonOptions);
				fileStream.Flush(flushToDisk: true);
			}
			using (FileStream utf8Json = File.OpenRead(text))
			{
				if (!verify(obj, JsonSerializer.Deserialize<T>(utf8Json, JsonOptions)))
				{
					throw new IOException("新清单无法读回。");
				}
			}
			File.Move(text, path, overwrite: true);
		}
		finally
		{
			try
			{
				if (File.Exists(text))
				{
					File.Delete(text);
				}
			}
			catch
			{
			}
		}
	}

	public IReadOnlyList<string> RegisteredSteamGameIds()
	{
		lock (_localLibraryGate)
		{
			return (from x in ReadLocalLibraryLedger().Registrations
				where x.Platform == GamePlatform.Steam
				select x.Id).ToArray();
		}
	}

	public SteamReceiveResult ReceiveSteamInstallations(IEnumerable<GameEntry> entries, IReadOnlyCollection<string> explicitlyExcluded)
	{
		lock (_localLibraryGate)
		{
			LibraryLedger libraryLedger = ReadLocalLibraryLedger();
			HashSet<string> hashSet = new HashSet<string>(explicitlyExcluded, StringComparer.OrdinalIgnoreCase);
			HashSet<string> hashSet2 = (from hiddenGame in ReadLocalList<HiddenGame>(HiddenEntriesPath)
				select hiddenGame.GameId).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
			List<GameEntry> list = new List<GameEntry>();
			int num = 0;
			int num2 = 0;
			foreach (GameEntry row in entries)
			{
				if (row.Platform == GamePlatform.Steam && row.Id.StartsWith("steam:", StringComparison.Ordinal))
				{
					string id = row.Id;
					if (SteamLibraryScanner.IsInstallImportAppId(id.Substring(6, id.Length - 6)))
					{
						string? folder = CanonicalPath(row.InstallDirectory, directory: true);
						if (folder != null && !string.IsNullOrWhiteSpace(row.Title) && !row.Title.Any(char.IsControl))
						{
							if (hashSet.Contains(row.Id) || hashSet2.Contains(row.Id) || libraryLedger.Removals.Any((Removal r) => SameId(r.GameId, row.Id) || SameId(r.PriorRegistration?.Id, row.Id) || SameId(CanonicalPath(r.InstallPath, directory: true), folder)))
							{
								num2++;
								continue;
							}
							if (libraryLedger.Registrations.Any((GameEntry g) => SameId(g.Id, row.Id) || SameId(CanonicalPath(g.InstallDirectory, directory: true), folder)))
							{
								num++;
								continue;
							}
							GameEntry obj = new GameEntry
							{
								Id = row.Id,
								Title = row.Title,
								Platform = GamePlatform.Steam,
								InstallDirectory = folder,
								TargetRenderDirectory = folder
							};
							id = row.Id;
							obj.LaunchUri = "steam://rungameid/" + id.Substring(6, id.Length - 6);
							obj.IsWritable = false;
							obj.AutoInjectExcluded = true;
							GameEntry item = obj;
							libraryLedger.Registrations.Add(item);
							list.Add(item);
							continue;
						}
					}
				}
				num2++;
			}
			if (list.Count > 0)
			{
				WriteLibraryLedger(libraryLedger);
			}
			return new SteamReceiveResult(list, num, num2);
		}
	}
}
