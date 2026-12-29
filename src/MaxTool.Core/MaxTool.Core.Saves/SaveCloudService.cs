using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace MaxTool.Core.Saves;

public sealed class SaveCloudService
{
	private sealed record IndexRead(bool Ok, SaveCloudIndex Index, string? Error, bool Missing = false, string? StrongTag = null);

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
	{
		WriteIndented = true
	};

	private const string IndexFileName = "cloud-index.json";

	private readonly SaveGameService _saves;

	private readonly SemaphoreSlim _cloudGate = new SemaphoreSlim(1, 1);

	private const string Store = "records-v2/";

	private const string GamesStore = "games/";

	private static readonly HashSet<string> WindowsReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6",
		"COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7",
		"LPT8", "LPT9"
	};

	private readonly ConcurrentDictionary<string, string> _cache = new ConcurrentDictionary<string, string>();

	private readonly Queue<string> _history = new Queue<string>();

	private volatile string _progress = "";

	public string Progress => _progress;

	public SaveCloudService(SaveGameService saves)
	{
		_saves = saves ?? throw new ArgumentNullException("saves");
	}

	private static string Key(string gameId, string id)
	{
		return (gameId ?? string.Empty).Trim().ToLowerInvariant() + "|" + (id ?? string.Empty).Trim();
	}

	private SaveWebDavClient? CreateClient(SaveCloudConfig cfg)
	{
		if (!cfg.IsConfigured)
		{
			return null;
		}
		return new SaveWebDavClient(cfg.Endpoint, cfg.User, cfg.Password);
	}

	private static SaveCloudState BaseState(SaveCloudConfig cfg)
	{
		return new SaveCloudState
		{
			Configured = cfg.IsConfigured,
			User = cfg.User,
			Endpoint = cfg.Endpoint,
			RemoteDir = cfg.RemoteDir,
			LastSyncAt = cfg.LastSyncAt
		};
	}

	private static async Task<IndexRead> ReadIndexVersionAsync(SaveWebDavClient client, SaveCloudConfig cfg, CancellationToken ct)
	{
		string relativePath = cfg.RemoteDir.Trim('/') + "/cloud-index.json";
		var tuple = await client.ReadVersionedTextAsync(relativePath, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (tuple.Item1 == WebDavDownloadStatus.NotFound)
		{
			return new IndexRead(Ok: true, new SaveCloudIndex(), null, Missing: true);
		}
		if (tuple.Item1 == WebDavDownloadStatus.Failed)
		{
			return new IndexRead(Ok: false, new SaveCloudIndex(), "读云端清单失败，未覆盖历史：" + tuple.Item3);
		}
		try
		{
			if (string.IsNullOrWhiteSpace(tuple.Item2))
			{
				throw new FormatException("文件内容为空");
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(tuple.Item2);
			if (jsonDocument.RootElement.ValueKind != JsonValueKind.Object || !jsonDocument.RootElement.TryGetProperty("backups", out var value) || value.ValueKind != JsonValueKind.Array)
			{
				throw new FormatException("没有有效备份清单");
			}
			SaveCloudIndex saveCloudIndex = JsonSerializer.Deserialize<SaveCloudIndex>(tuple.Item2, JsonOptions) ?? throw new FormatException("清单内容为空");
			if (saveCloudIndex.Version != 1 || saveCloudIndex.Backups.Any((SaveCloudEntry r) => r == null))
			{
				throw new FormatException("清单有无法识别的记录或版本");
			}
			return new IndexRead(Ok: true, saveCloudIndex, null, Missing: false, tuple.Item4);
		}
		catch (Exception ex)
		{
			return new IndexRead(Ok: false, new SaveCloudIndex(), "云端清单读不完整，未覆盖历史：" + ex.Message);
		}
	}

	private static string Hash(string value)
	{
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
	}

	private static string Blob(string digest)
	{
		return "records-v2/" + digest.ToLowerInvariant() + ".zip";
	}

	private static string IdFor(SaveCloudEntry row)
	{
		string? contentSha = row.ContentSha256;
		if (contentSha == null || contentSha.Length != 64)
		{
			return row.Id;
		}
		return "mt2-" + contentSha.ToLowerInvariant();
	}

	internal static string BuildSafeSegment(string? raw, int maxLen, string fallback)
	{
		if (string.IsNullOrWhiteSpace(raw))
		{
			return fallback;
		}
		char[] invalidFileNameChars = Path.GetInvalidFileNameChars();
		StringBuilder stringBuilder = new StringBuilder(raw.Length);
		bool flag = false;
		foreach (char c in raw)
		{
			if (char.IsControl(c) || c == '/' || c == '\\' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|' || Array.IndexOf(invalidFileNameChars, c) >= 0)
			{
				if (!flag && stringBuilder.Length > 0)
				{
					stringBuilder.Append(' ');
					flag = true;
				}
			}
			else if (char.IsWhiteSpace(c))
			{
				if (!flag && stringBuilder.Length > 0)
				{
					stringBuilder.Append(' ');
					flag = true;
				}
			}
			else
			{
				stringBuilder.Append(c);
				flag = false;
			}
		}
		string text = stringBuilder.ToString().Trim(' ', '.', '_');
		if (text.Length > maxLen)
		{
			text = text.Substring(0, maxLen).Trim(' ', '.', '_');
		}
		bool flag2 = text.Length == 0;
		if (!flag2)
		{
			flag2 = ((text == "." || text == "..") ? true : false);
		}
		if (flag2)
		{
			return fallback;
		}
		if (WindowsReservedNames.Contains(text))
		{
			text = "_" + text;
		}
		return text;
	}

	internal static string BuildGameFolderName(string? gameTitle, string? gameId)
	{
		string fallback = BuildSafeSegment(gameId, 32, "game");
		return BuildSafeSegment(gameTitle, 48, fallback);
	}

	internal static string BuildReadableBaseName(SaveBackupRecord rec, string digest)
	{
		string value = rec.CreatedAt.ToLocalTime().ToString("yyyyMMdd-HHmmss");
		string raw = ((!string.IsNullOrWhiteSpace(rec.Label)) ? rec.Label : (rec.Kind switch
		{
			"pre-restore" => "还原前快照", 
			"auto" => "自动备份", 
			"manual" => "手动备份", 
			_ => "存档备份", 
		}));
		string value2 = BuildSafeSegment(raw, 20, "备份").Replace(' ', '_');
		string value3 = ((digest.Length >= 8) ? digest.Substring(0, 8).ToLowerInvariant() : digest.ToLowerInvariant());
		return $"{value}_{value2}_{value3}";
	}

	public string Report()
	{
		lock (_history)
		{
			return "云备份（仅本次运行）：" + Environment.NewLine + string.Join(Environment.NewLine, _history);
		}
	}

	private void Trace(string phase)
	{
		lock (_history)
		{
			if (_history.Count >= 32)
			{
				_history.Dequeue();
			}
			_history.Enqueue($"{DateTime.Now:HH:mm:ss} {phase}");
		}
	}

	private static string Problem(Exception ex)
	{
		if (ex is HttpRequestException { StatusCode: var statusCode })
		{
			switch (statusCode)
			{
			case HttpStatusCode.Unauthorized:
			case HttpStatusCode.Forbidden:
				return "请检查应用密码和目录权限。";
			case HttpStatusCode.TooManyRequests:
				return "云端请求过多，请稍后重试。";
			}
		}
		else if (!(ex is OperationCanceledException))
		{
			if (ex is InvalidDataException || ex is JsonException || ex is XmlException)
			{
				return "云端文件或记录不完整，未确认成功。";
			}
			return "请检查本地备份文件及云端目录权限。";
		}
		return "网络中断或云端暂时不可用，请稍后重试。";
	}

	private async Task<(bool Ok, SaveCloudIndex Index, string? Error)> LoadIndexAsync(SaveWebDavClient client, SaveCloudConfig cfg, CancellationToken ct)
	{
		SaveWebDavClient client2 = client;
		SaveCloudConfig cfg2 = cfg;
		IndexRead result = await ReadIndexVersionAsync(client2, cfg2, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (!result.Ok)
		{
			Trace("旧清单读取失败");
			return (Ok: false, Index: result.Index, Error: result.Error);
		}
		SaveCloudIndex index = result.Index;
		try
		{
			string root = cfg2.RemoteDir.Trim('/') + "/";
			HashSet<string> names = await client2.ListObjectsAsync(root + "records-v2/", ct).ConfigureAwait(continueOnCapturedContext: false);
			ConcurrentBag<SaveCloudEntry> entries = new ConcurrentBag<SaveCloudEntry>();
			await Parallel.ForEachAsync(names.Where((string n) => n.EndsWith(".json", StringComparison.Ordinal)), new ParallelOptions
			{
				MaxDegreeOfParallelism = 3,
				CancellationToken = ct
			}, async delegate(string name, CancellationToken token)
			{
				if (!_cache.TryGetValue(name, out string? value2))
				{
					var obj3 = await client2.ReadVersionedTextAsync(root + "records-v2/" + name, token).ConfigureAwait(continueOnCapturedContext: false);
					if (obj3.Item1 == WebDavDownloadStatus.Failed)
					{
						throw new HttpRequestException();
					}
					value2 = obj3.Item2;
					if (value2 == null || value2.Length > 131072 || Hash(value2) + ".json" != name)
					{
						throw new InvalidDataException();
					}
					if (_cache.Count < 256)
					{
						_cache.TryAdd(name, value2);
					}
				}
				SaveCloudEntry? saveCloudEntry2 = JsonSerializer.Deserialize<SaveCloudEntry>(value2, JsonOptions);
				string? text6 = saveCloudEntry2?.ContentSha256;
				if (saveCloudEntry2 == null || text6 == null || text6.Length != 64 || !text6.All(Uri.IsHexDigit) || saveCloudEntry2.FileName != Blob(text6) || string.IsNullOrWhiteSpace(saveCloudEntry2.GameId) || string.IsNullOrWhiteSpace(saveCloudEntry2.Id))
				{
					throw new InvalidDataException();
				}
				if (names.Contains(text6.ToLowerInvariant() + ".zip"))
				{
					entries.Add(saveCloudEntry2);
				}
			}).ConfigureAwait(continueOnCapturedContext: false);
			index.Backups.AddRange(entries);
			HashSet<string> gameFolders = (await client2.ListDirectoryEntriesAsync(root + "games/", ct).ConfigureAwait(continueOnCapturedContext: false)).Item1;
			foreach (string folder in gameFolders.OrderBy<string, string>((string x) => x, StringComparer.OrdinalIgnoreCase))
			{
				bool flag = string.IsNullOrWhiteSpace(folder);
				if (!flag)
				{
					string text = folder;
					flag = ((text == "." || text == "..") ? true : false);
				}
				if (flag || folder.Contains('/'))
				{
					continue;
				}
				HashSet<string> gameFiles = (await client2.ListDirectoryEntriesAsync(root + "games/" + folder, ct).ConfigureAwait(continueOnCapturedContext: false)).Item2;
				await Parallel.ForEachAsync(gameFiles.Where((string n) => n.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList(), new ParallelOptions
				{
					MaxDegreeOfParallelism = 3,
					CancellationToken = ct
				}, async delegate(string name, CancellationToken token)
				{
					string text2 = "games/" + folder + "/" + name;
					string scopeKey = $"{cfg2.Endpoint}|{cfg2.User}|{root}|{text2}";
					if (!_cache.TryGetValue(scopeKey, out string? value))
					{
						var obj = await client2.ReadVersionedTextAsync(root + text2, token).ConfigureAwait(continueOnCapturedContext: false);
						if (obj.Item1 == WebDavDownloadStatus.Failed)
						{
							throw new HttpRequestException();
						}
						value = obj.Item2;
						if (value == null || value.Length > 131072)
						{
							return;
						}
						if (_cache.Count < 512)
						{
							_cache.TryAdd(scopeKey, value);
						}
					}
					SaveCloudEntry? saveCloudEntry;
					try
					{
						saveCloudEntry = JsonSerializer.Deserialize<SaveCloudEntry>(value, JsonOptions);
					}
					catch
					{
						return;
					}
					string? text3 = saveCloudEntry?.ContentSha256;
					if (saveCloudEntry != null && text3 != null && text3.Length == 64 && text3.All(Uri.IsHexDigit) && !string.IsNullOrWhiteSpace(saveCloudEntry.GameId) && !string.IsNullOrWhiteSpace(saveCloudEntry.Id) && !string.IsNullOrWhiteSpace(saveCloudEntry.FileName))
					{
						string text4 = "games/" + folder + "/";
						if (saveCloudEntry.FileName.StartsWith(text4, StringComparison.OrdinalIgnoreCase))
						{
							string fileName = saveCloudEntry.FileName;
							int length = text4.Length;
							string text5 = fileName.Substring(length, fileName.Length - length);
							bool flag2 = text5.Contains('/') || text5.Contains('\\');
							if (!flag2)
							{
								flag2 = ((text5 == "." || text5 == "..") ? true : false);
							}
							if (!flag2 && gameFiles.Contains<string>(text5, StringComparer.OrdinalIgnoreCase))
							{
								entries.Add(saveCloudEntry);
							}
						}
					}
				}).ConfigureAwait(continueOnCapturedContext: false);
			}
			index.Backups = (from x in index.Backups.Concat(entries)
				orderby x.CreatedAt descending
				select x).ThenBy<SaveCloudEntry, string>((SaveCloudEntry x) => x.Id, StringComparer.Ordinal).DistinctBy<SaveCloudEntry, string>((SaveCloudEntry x) => Key(x.GameId, IdFor(x)), StringComparer.OrdinalIgnoreCase).ToList();
			Trace($"旧清单={(result.Missing ? "无" : ((result.StrongTag == null) ? "无强版本" : "有强版本"))} 游戏目录={gameFolders.Count} 合并后={index.Backups.Count}");
			return (Ok: true, Index: index, Error: null);
		}
		catch (Exception ex)
		{
			Trace("目录读取失败 " + ex.GetType().Name);
			return (Ok: false, Index: index, Error: Problem(ex));
		}
	}

	private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Length, long LastWriteTicksUtc, string Sha256)> _localHashCache = new(StringComparer.OrdinalIgnoreCase);

	private static async Task<string> LocalHash(SaveBackupRecord rec, CancellationToken ct, bool allowCache = false)
	{
		string path = rec.ZipPath;
		if (allowCache && !string.IsNullOrWhiteSpace(path))
		{
			FileInfo fi = new FileInfo(path);
			if (fi.Exists && _localHashCache.TryGetValue(path, out var cached)
				&& cached.Length == fi.Length && cached.LastWriteTicksUtc == fi.LastWriteTimeUtc.Ticks)
			{
				return cached.Sha256;
			}
		}
		FileStream stream = File.OpenRead(path);
		string result;
		try
		{
			result = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(continueOnCapturedContext: false));
		}
		finally
		{
			if (stream != null)
			{
				await stream.DisposeAsync();
			}
		}
		if (!string.IsNullOrWhiteSpace(path))
		{
			try
			{
				FileInfo fiAfter = new FileInfo(path);
				if (fiAfter.Exists)
				{
					_localHashCache[path] = (fiAfter.Length, fiAfter.LastWriteTimeUtc.Ticks, result);
				}
			}
			catch
			{
			}
		}
		return result;
	}

	public async Task<SaveOperationResult> DisconnectLocalAsync(CancellationToken ct = default(CancellationToken))
	{
		await _cloudGate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			_cache.Clear();
			return _saves.DisconnectLocalCloud();
		}
		finally
		{
			_cloudGate.Release();
		}
	}

	public async Task<SaveOperationResult> TestAsync(CancellationToken ct = default(CancellationToken))
	{
		SaveCloudConfig cloudConfig = _saves.GetCloudConfig();
		if (!cloudConfig.IsConfigured)
		{
			return new SaveOperationResult
			{
				Ok = false,
				Message = "先填坚果云账号和应用密码。"
			};
		}
		using SaveWebDavClient? client = CreateClient(cloudConfig);
		if (client == null)
		{
			return new SaveOperationResult
			{
				Ok = false,
				Message = "云同步还没配置。"
			};
		}
		var (flag, message) = await client.ProbeAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		if (flag)
		{
			_saves.TouchCloudSync(DateTimeOffset.Now);
		}
		return new SaveOperationResult
		{
			Ok = flag,
			Message = message
		};
	}

	public Task<SaveCloudState> GetStateAsync(CancellationToken ct = default(CancellationToken))
	{
		return ReadStateAsync(_saves.GetCloudConfig(), ct);
	}

	private async Task<SaveCloudState> ReadStateAsync(SaveCloudConfig cfg, CancellationToken ct)
	{
		SaveCloudState state = BaseState(cfg);
		if (!cfg.IsConfigured)
		{
			state.Ok = false;
			state.Message = "还没填坚果云账号和应用密码。";
			return state;
		}
		using SaveWebDavClient? client = CreateClient(cfg);
		if (client == null)
		{
			state.Ok = false;
			state.Message = "云同步还没配置。";
			return state;
		}
		var (flag, message) = await client.ProbeAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		if (!flag)
		{
			state.Ok = false;
			Trace("连接测试未通过");
			state.Message = message;
			return state;
		}
		var (flag2, index, text) = await LoadIndexAsync(client, cfg, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (!flag2)
		{
			state.Ok = false;
			state.Message = text ?? "读云端索引失败。";
			return state;
		}
		Dictionary<string, SaveBackupRecord> localMap = new Dictionary<string, SaveBackupRecord>(StringComparer.OrdinalIgnoreCase);
		foreach (SaveBackupRecord item in _saves.ListBackups(null))
		{
			localMap[Key(item.GameId, item.Id)] = item;
		}
		Dictionary<string, string> localContent = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> games = (from x in index.Backups.Where(delegate(SaveCloudEntry x)
			{
				string? contentSha = x.ContentSha256;
				return contentSha != null && contentSha.Length == 64;
			})
			select x.GameId).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, SaveBackupRecord> item2 in localMap)
		{
			item2.Deconstruct(out var key3, out var value);
			string text2 = key3;
			SaveBackupRecord saveBackupRecord = value;
			if (games.Contains(saveBackupRecord.GameId))
			{
				try
				{
					Dictionary<string, string> dictionary = localContent;
					string key2 = text2;
					string gameId = saveBackupRecord.GameId;
					key3 = await LocalHash(saveBackupRecord, ct, allowCache: true).ConfigureAwait(continueOnCapturedContext: false);
					dictionary[key2] = Key(gameId, "mt2-" + key3);
				}
				catch (IOException)
				{
					Trace("本地包读取失败");
				}
				catch (UnauthorizedAccessException)
				{
					Trace("本地包无权限");
				}
			}
		}
		HashSet<string> hashSet = localContent.Values.ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
		HashSet<string> hashSet2 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (SaveCloudEntry backup in index.Backups)
		{
			if (!string.IsNullOrWhiteSpace(backup.GameId) && !string.IsNullOrWhiteSpace(backup.Id))
			{
				string text3 = Key(backup.GameId, IdFor(backup));
				hashSet2.Add(text3);
				state.Remote.Add(new SaveCloudItem
				{
					Id = IdFor(backup),
					GameId = backup.GameId,
					GameTitle = backup.GameTitle,
					CreatedAt = backup.CreatedAt,
					SizeBytes = backup.SizeBytes,
					FileCount = backup.FileCount,
					Kind = (string.IsNullOrWhiteSpace(backup.Kind) ? "manual" : backup.Kind),
					Label = backup.Label,
					ExistsLocal = (localMap.ContainsKey(text3) || hashSet.Contains(text3)),
					ExistsRemote = true
				});
			}
		}
		foreach (KeyValuePair<string, SaveBackupRecord> item3 in localMap)
		{
			if (!hashSet2.Contains(item3.Key) && (!localContent.TryGetValue(item3.Key, out string? value2) || !hashSet2.Contains(value2)))
			{
				SaveBackupRecord value3 = item3.Value;
				state.Pending.Add(new SaveCloudItem
				{
					Id = value3.Id,
					GameId = value3.GameId,
					GameTitle = value3.GameTitle,
					CreatedAt = value3.CreatedAt,
					SizeBytes = value3.SizeBytes,
					FileCount = value3.FileCount,
					Kind = value3.Kind,
					Label = value3.Label,
					ExistsLocal = true,
					ExistsRemote = false
				});
			}
		}
		state.Ok = true;
		state.Message = ((state.Remote.Count == 0 && state.Pending.Count == 0) ? "云端还是空的，本地也没有备份。" : $"云端 {state.Remote.Count} 份（其中 {state.Remote.Count((SaveCloudItem i) => i.ExistsLocal)} 份本地已有），本地待上传 {state.Pending.Count} 份。");
		return state;
	}

	public async Task<SaveOperationResult> UploadAsync(string gameId, string backupId, CancellationToken ct = default(CancellationToken))
	{
		await _cloudGate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			return await UploadCoreAsync(gameId, backupId, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			_cloudGate.Release();
		}
	}

	private async Task<SaveOperationResult> UploadCoreAsync(string gameId, string backupId, CancellationToken ct, SaveWebDavClient? batch = null, SaveCloudConfig? config = null, HashSet<string>? ensuredFolders = null)
	{
		string backupId2 = backupId;
		string gameId2 = gameId;
		SaveCloudConfig cfg = config ?? _saves.GetCloudConfig();
		string phase;
		using (SaveWebDavClient? single = ((batch == null) ? CreateClient(cfg) : null))
		{
			SaveWebDavClient? client = single ?? batch;
			if (client == null)
			{
				return new SaveOperationResult
				{
					Message = "请先配置云同步。"
				};
			}
			phase = "检查本地包";
			try
			{
				SaveBackupRecord? rec = _saves.ListBackups(gameId2).FirstOrDefault((SaveBackupRecord r) => r.Id == backupId2);
				if (rec == null || !File.Exists(rec.ZipPath))
				{
					return new SaveOperationResult
					{
						Message = "本地备份不存在，请刷新列表。"
					};
				}
				FileStream held = File.OpenRead(rec.ZipPath);
				SaveOperationResult result;
				try
				{
					string digest = Convert.ToHexString(await SHA256.HashDataAsync(held, ct).ConfigureAwait(continueOnCapturedContext: false));
					string root = cfg.RemoteDir.Trim('/') + "/";
					string text = BuildGameFolderName(rec.GameTitle, gameId2);
					string folderRel = "games/" + text + "/";
					string baseName = BuildReadableBaseName(rec, digest);
					string fileName = folderRel + baseName + ".zip";
					string metaName = folderRel + baseName + ".json";
					if (batch != null)
					{
						goto IL_03e8;
					}
					phase = "检查已有记录";
					var tuple = await LoadIndexAsync(client, cfg, ct).ConfigureAwait(continueOnCapturedContext: false);
					if (!tuple.Item1)
					{
						result = Failed("云端列表读取失败，请刷新后重试。");
					}
					else
					{
						if (!tuple.Item2.Backups.Any((SaveCloudEntry x) => x.GameId == gameId2 && string.Equals(x.ContentSha256, digest, StringComparison.OrdinalIgnoreCase)))
						{
							goto IL_03e8;
						}
						result = new SaveOperationResult
						{
							Ok = true,
							Message = "云端已有相同备份，已跳过。"
						};
					}
					goto end_IL_0189;
					IL_03e8:
					if (ensuredFolders != null && !ensuredFolders.Add(folderRel))
					{
						goto IL_04c1;
					}
					phase = "创建游戏目录";
					if (await client.EnsureDirAsync(root + folderRel, ct).ConfigureAwait(continueOnCapturedContext: false))
					{
						goto IL_04c1;
					}
					result = Failed("无法创建游戏备份目录，请检查网络和写入权限。");
					goto end_IL_0189;
					IL_04c1:
					phase = "上传压缩包";
					if (!(await client.UploadFileAsync(root + fileName, rec.ZipPath, ct).ConfigureAwait(continueOnCapturedContext: false)).Item1)
					{
						result = Failed("上传未完成，请检查网络、空间和写入权限。");
					}
					else
					{
						phase = "校验压缩包";
						if (!(await client.VerifyZipAsync(root + fileName, digest, held.Length, ct).ConfigureAwait(continueOnCapturedContext: false)))
						{
							result = Failed("没有在云端找到刚上传的文件。");
						}
						else
						{
							SaveCloudEntry value = new SaveCloudEntry
							{
								Id = rec.Id,
								GameId = gameId2,
								GameTitle = rec.GameTitle,
								CreatedAt = rec.CreatedAt,
								SizeBytes = held.Length,
								FileCount = rec.FileCount,
								Kind = rec.Kind,
								Label = rec.Label,
								SourcePaths = (rec.SourcePaths ?? new List<string>()),
								FileName = fileName,
								ContentSha256 = digest
							};
							string json = JsonSerializer.Serialize(value, JsonOptions);
							if (json.Length > 131072)
							{
								result = Failed("备份说明过长。");
							}
							else
							{
								phase = "登记独立记录";
								var tuple2 = await client.PutConditionalTextAsync(root + metaName, json, createOnly: true, null, ct).ConfigureAwait(continueOnCapturedContext: false);
								if (!tuple2.Item1 && !tuple2.Item2)
								{
									result = Failed("文件已传，登记未完成，请检查网络和目录权限。");
								}
								else
								{
									phase = "核对独立记录";
									if ((await client.ReadVersionedTextAsync(root + metaName, ct).ConfigureAwait(continueOnCapturedContext: false)).Item2 != json)
									{
										result = Failed("云端登记未核对成功。");
									}
									else
									{
										if (_cache.Count < 512)
										{
											_cache.TryAdd(metaName, json);
										}
										_saves.TouchCloudSync(DateTimeOffset.Now);
										Trace($"上传校验通过 {folderRel}{baseName}.zip ({held.Length} 字节)");
										result = new SaveOperationResult
										{
											Ok = true,
											Message = $"已上传并校验「{rec.GameTitle}」的备份（{FormatSize(held.Length)}）。"
										};
									}
								}
							}
						}
					}
					end_IL_0189:;
				}
				finally
				{
					if (held != null)
					{
						await held.DisposeAsync();
					}
				}
				return result;
			}
			catch (Exception ex)
			{
				return Failed(Problem(ex));
			}
		}
		SaveOperationResult Failed(string why)
		{
			Trace(phase + "失败 " + why);
			return new SaveOperationResult
			{
				Message = why + " 本地包已保留，重试只补传未完成的备份。"
			};
		}
	}

	public async Task<SaveOperationResult> DownloadAsync(string gameId, string backupId, CancellationToken ct = default(CancellationToken))
	{
		await _cloudGate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			return await DownloadCoreAsync(gameId, backupId, ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			_cloudGate.Release();
		}
	}

	private async Task<SaveOperationResult> DownloadCoreAsync(string gameId, string backupId, CancellationToken ct)
	{
		string gameId2 = gameId;
		string backupId2 = backupId;
		SaveCloudConfig cfg = _saves.GetCloudConfig();
		if (!cfg.IsConfigured)
		{
			return new SaveOperationResult
			{
				Ok = false,
				Message = "先填坚果云账号和应用密码。"
			};
		}
		using SaveWebDavClient? client = CreateClient(cfg);
		if (client == null)
		{
			return new SaveOperationResult
			{
				Ok = false,
				Message = "云同步还没配置。"
			};
		}
		var (flag, saveCloudIndex, text) = await LoadIndexAsync(client, cfg, ct).ConfigureAwait(continueOnCapturedContext: false);
		if (!flag)
		{
			return new SaveOperationResult
			{
				Ok = false,
				Message = (text ?? "读云端索引失败。")
			};
		}
		SaveCloudEntry? entry = saveCloudIndex.Backups.FirstOrDefault((SaveCloudEntry b) => string.Equals(Key(b.GameId, IdFor(b)), Key(gameId2, backupId2), StringComparison.OrdinalIgnoreCase));
		if (entry == null || string.IsNullOrWhiteSpace(entry.FileName) || entry.FileName.Replace('\\', '/').Split('/').Any((string x) => (x == "." || x == "..") ? true : false))
		{
			return new SaveOperationResult
			{
				Ok = false,
				Message = "云端索引里没有这份备份。"
			};
		}
		string text2 = cfg.RemoteDir.Trim('/');
		string tmp = Path.Combine(Path.GetTempPath(), "maxtool-cloud-" + Guid.NewGuid().ToString("N") + ".zip");
		try
		{
			var (flag2, text3) = await client.DownloadFileAsync(text2 + "/" + entry.FileName, tmp, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!flag2)
			{
				return new SaveOperationResult
				{
					Ok = false,
					Message = (text3 ?? "下载失败。")
				};
			}
			if (!string.IsNullOrWhiteSpace(entry.ContentSha256))
			{
				FileStream downloaded = File.OpenRead(tmp);
				try
				{
					if (!string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(downloaded, ct).ConfigureAwait(continueOnCapturedContext: false)), entry.ContentSha256, StringComparison.OrdinalIgnoreCase))
					{
						return new SaveOperationResult
						{
							Ok = false,
							Message = "下载内容和云端登记不一致，未导入，本地备份没有改动。"
						};
					}
				}
				finally
				{
					if (downloaded != null)
					{
						await downloaded.DisposeAsync();
					}
				}
			}
			SaveOperationResult saveOperationResult = _saves.AdoptBackupZip(gameId2, entry.GameTitle, tmp, entry);
			if (saveOperationResult.Ok)
			{
				_saves.TouchCloudSync(DateTimeOffset.Now);
			}
			return saveOperationResult;
		}
		finally
		{
			try
			{
				if (File.Exists(tmp))
				{
					File.Delete(tmp);
				}
			}
			catch
			{
			}
		}
	}

	public async Task<SaveOperationResult> SyncAllAsync(CancellationToken ct = default(CancellationToken))
	{
		await _cloudGate.WaitAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		try
		{
			return await SyncAllCoreAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		finally
		{
			_cloudGate.Release();
		}
	}

	private async Task<SaveOperationResult> SyncAllCoreAsync(CancellationToken ct)
	{
		_progress = "正在核对本地和云端备份…";
		try
		{
			SaveCloudConfig cfg = _saves.GetCloudConfig();
			using SaveWebDavClient? client = CreateClient(cfg);
			if (client == null)
			{
				return new SaveOperationResult
				{
					Message = "请先配置云同步。"
				};
			}
			SaveCloudState state = await ReadStateAsync(cfg, ct).ConfigureAwait(continueOnCapturedContext: false);
			if (!state.Ok)
			{
				return new SaveOperationResult
				{
					Message = state.Message
				};
			}
			int total = state.Pending.Count;
			int done = 0;
			int skipped = state.Remote.Count((SaveCloudItem x) => x.ExistsLocal);
			if (total == 0)
			{
				return new SaveOperationResult
				{
					Ok = true,
					Message = $"无需上传，已跳过 {skipped} 份已有备份。"
				};
			}
			if (!(await client.EnsureDirAsync(cfg.RemoteDir.Trim('/') + "/games/", ct).ConfigureAwait(continueOnCapturedContext: false)))
			{
				Trace("建目录失败");
				return new SaveOperationResult
				{
					Message = "无法创建云端备份目录，请检查网络和写入权限。"
				};
			}
			HashSet<string> ensuredFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (SaveCloudItem item in state.Pending)
			{
				_progress = $"正在上传存档（{done + 1}/{total}） · {item.GameTitle} · 已完成 {done} 份，剩余 {total - done} 份";
				SaveOperationResult saveOperationResult = await UploadCoreAsync(item.GameId, item.Id, ct, client, cfg, ensuredFolders).ConfigureAwait(continueOnCapturedContext: false);
				if (!saveOperationResult.Ok)
				{
					return new SaveOperationResult
					{
						Message = $"新增 {done} 份，跳过 {skipped} 份，失败 1 份，未尝试 {total - done - 1} 份。{saveOperationResult.Message}"
					};
				}
				done++;
			}
			return new SaveOperationResult
			{
				Ok = true,
				Message = $"上传完成，新增 {done} 份，跳过已有 {skipped} 份，失败 0 份。"
			};
		}
		catch (Exception ex)
		{
			Trace("批量上传失败 " + ex.GetType().Name);
			return new SaveOperationResult
			{
				Message = Problem(ex)
			};
		}
		finally
		{
			_progress = "";
		}
	}

	private static string FormatSize(long bytes)
	{
		if (bytes < 1024)
		{
			return bytes + " B";
		}
		if (bytes < 1048576)
		{
			return ((double)bytes / 1024.0).ToString("0.0") + " KB";
		}
		if (bytes < 1073741824)
		{
			return ((double)bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
		}
		return ((double)bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.00") + " GB";
	}
}
