using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaxTool.Core.Config;

namespace MaxTool.Core.Scheduling;

public sealed class CpuScheduleStore
{
	internal const int CurrentFormat = 4;

	private const int MaxBytes = 16777216;

	private const long MaxRevision = 9007199254740991L;

	private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;

	private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = true,
		WriteIndented = true,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
	};

	private readonly object _sync = new object();

	private readonly string _path;

	private CpuScheduleDocument _doc = new CpuScheduleDocument();

	private byte[]? _source;

	private bool _readable = true;

	public string FilePath => _path;

	public bool IsReadable
	{
		get
		{
			lock (_sync)
			{
				return _readable;
			}
		}
	}

	public bool AutoImport
	{
		get
		{
			lock (_sync)
			{
				return _readable && _doc.AutoImport;
			}
		}
		set
		{
			TrySetAutoImport(value);
		}
	}

	public IReadOnlyDictionary<string, CpuScheduleSettings> All => GetView().Games;

	public long MembershipRevision
	{
		get
		{
			lock (_sync)
			{
				return _doc.MembershipRevision;
			}
		}
	}

	internal static bool IsRevision(long n)
	{
		if (n >= 0)
		{
			return n <= 9007199254740991L;
		}
		return false;
	}

	private static bool ValidId(string? id)
	{
		if (!string.IsNullOrWhiteSpace(id) && id.Length <= 2048)
		{
			return !id.Any(char.IsControl);
		}
		return false;
	}

	public CpuScheduleStore(string? appDataRoot = null)
	{
		_path = Path.GetFullPath(Path.Combine(string.IsNullOrWhiteSpace(appDataRoot) ? MaxToolPaths.ResolveAppDataRoot() : appDataRoot, "cpu-schedules.json"));
		try
		{
			_source = ReadCurrent();
			if (_source != null)
			{
				_doc = Decode(_source);
			}
		}
		catch (Exception ex) when (ExpectedFailure(ex))
		{
			_doc = new CpuScheduleDocument
			{
				AutoImport = false
			};
			_readable = false;
		}
	}

	public bool TrySetAutoImport(bool value)
	{
		lock (_sync)
		{
			if (!_readable)
			{
				return false;
			}
			if (_doc.AutoImport == value)
			{
				return CurrentBytesMatch();
			}
			CpuScheduleDocument cpuScheduleDocument = Copy();
			cpuScheduleDocument.AutoImport = value;
			return Commit(cpuScheduleDocument);
		}
	}

	public CpuScheduleView GetView()
	{
		lock (_sync)
		{
			return new CpuScheduleView(_doc.Games.ToDictionary<KeyValuePair<string, CpuScheduleSettings>, string, CpuScheduleSettings>((KeyValuePair<string, CpuScheduleSettings> pair) => pair.Key, (KeyValuePair<string, CpuScheduleSettings> pair) => pair.Value.ForDisplay(), Ids), _doc.ExcludedGameIds.OrderBy<string, string>((string id) => id, Ids).ToArray(), _doc.MembershipRevision, _readable && _doc.AutoImport);
		}
	}

	public bool IsExcluded(string gameId)
	{
		lock (_sync)
		{
			return ValidId(gameId) && _doc.ExcludedGameIds.Contains(gameId);
		}
	}

	public CpuScheduleSettings? Get(string gameId)
	{
		lock (_sync)
		{
			CpuScheduleSettings? value;
			return (ValidId(gameId) && _doc.Games.TryGetValue(gameId, out value)) ? value.ForDisplay() : null;
		}
	}

	public CpuScheduleSettings GetOrCreate(string gameId, int logicalCount)
	{
		if (!ValidId(gameId))
		{
			throw new ArgumentException("缺少游戏 ID", "gameId");
		}
		lock (_sync)
		{
			if (!_readable || _doc.ExcludedGameIds.Contains(gameId))
			{
				throw new InvalidOperationException("已排除或无法读取配置。");
			}
			return Get(gameId) ?? new CpuScheduleSettings();
		}
	}

	public CpuScheduleChangeResult Save(string gameId, CpuScheduleSettings cfg, int logicalCount)
	{
		return Save(gameId, cfg, logicalCount, null, null);
	}

	internal CpuScheduleChangeResult Save(string gameId, CpuScheduleSettings cfg, int logicalCount, long? expectedMembership, long? expectedConfig)
	{
		if (!ValidId(gameId))
		{
			return CpuScheduleChangeResult.Failure("invalid_id");
		}
		if (cfg == null || !cfg.IsValid())
		{
			return CpuScheduleChangeResult.Failure("invalid_rule");
		}
		CpuScheduleSettings cpuScheduleSettings = cfg.Clone();
		cpuScheduleSettings.Normalize(logicalCount);
		bool flag = cpuScheduleSettings.CoreRangeOn;
		if (flag)
		{
			string corePolicy = cpuScheduleSettings.CorePolicy;
			flag = ((corePolicy == "hard" || corePolicy == "soft") ? true : false);
		}
		if ((flag && (cpuScheduleSettings.CoreCpus.Count == 0 || cpuScheduleSettings.CoreCpus.Any((int i) => i >= logicalCount))) || (cpuScheduleSettings.SoftCpuSetMode == "select" && (cpuScheduleSettings.SoftCpus.Count == 0 || cpuScheduleSettings.SoftCpus.Any((int i) => i >= logicalCount))) || (cpuScheduleSettings.RenderAffinityOn && cpuScheduleSettings.AffinityMode == "manual" && (cpuScheduleSettings.AffinityPhysicalCpus.Count == 0 || cpuScheduleSettings.AffinityPhysicalCpus.Any((int i) => i >= logicalCount))))
		{
			return CpuScheduleChangeResult.Failure("unavailable_cpu");
		}
		lock (_sync)
		{
			if (!_readable)
			{
				return CpuScheduleChangeResult.Failure("persist_failed");
			}
			if (_doc.ExcludedGameIds.Contains(gameId))
			{
				return CpuScheduleChangeResult.Failure("excluded");
			}
			_doc.Games.TryGetValue(gameId, out CpuScheduleSettings? value);
			long num = value?.ConfigRevision ?? 0;
			if ((expectedMembership.HasValue && expectedMembership != _doc.MembershipRevision) || (expectedConfig.HasValue && expectedConfig != num))
			{
				return CpuScheduleChangeResult.Failure("stale_revision");
			}
			if (!IsRevision(num + 1))
			{
				return CpuScheduleChangeResult.Failure("persist_failed");
			}
			CpuScheduleDocument cpuScheduleDocument = Copy();
			cpuScheduleSettings.AdditionalFields = value?.AdditionalFields;
			cpuScheduleSettings.ConfigRevision = num + 1;
			cpuScheduleSettings.UpdatedAtUtc = DateTimeOffset.UtcNow;
			if (value == null)
			{
				cpuScheduleDocument.MembershipRevision++;
			}
			cpuScheduleDocument.Games[gameId] = cpuScheduleSettings;
			return Persist(cpuScheduleDocument);
		}
	}

	internal CpuScheduleChangeResult SetGameExcluded(string id, bool exclude, long expectedMembershipRevision, long? expectedConfigRevision = null)
	{
		string id2 = id;
		if (!ValidId(id2))
		{
			return CpuScheduleChangeResult.Failure("invalid_id");
		}
		lock (_sync)
		{
			if (!_readable)
			{
				return CpuScheduleChangeResult.Failure("persist_failed");
			}
			CpuScheduleSettings? cpuScheduleSettings = _doc.Games.GetValueOrDefault(id2) ?? _doc.ArchivedGames.GetValueOrDefault(id2);
			if (expectedMembershipRevision != _doc.MembershipRevision || (expectedConfigRevision.HasValue && expectedConfigRevision != (cpuScheduleSettings?.ConfigRevision ?? 0)))
			{
				return CpuScheduleChangeResult.Failure("stale_revision");
			}
			if (_doc.ExcludedGameIds.Contains(id2) == exclude)
			{
				return CurrentBytesMatch() ? CpuScheduleChangeResult.Success(changed: false) : CpuScheduleChangeResult.Failure("stale_revision");
			}
			CpuScheduleDocument cpuScheduleDocument = Copy();
			string text = cpuScheduleDocument.Games.Keys.Concat(cpuScheduleDocument.ArchivedGames.Keys).Concat(cpuScheduleDocument.ExcludedGameIds).FirstOrDefault((string k) => Ids.Equals(k, id2)) ?? id2;
			Dictionary<string, CpuScheduleSettings> obj = (exclude ? cpuScheduleDocument.Games : cpuScheduleDocument.ArchivedGames);
			Dictionary<string, CpuScheduleSettings> dictionary = (exclude ? cpuScheduleDocument.ArchivedGames : cpuScheduleDocument.Games);
			if (obj.Remove(text, out CpuScheduleSettings? value))
			{
				dictionary.Add(text, value);
			}
			if (exclude)
			{
				cpuScheduleDocument.ExcludedGameIds.Add(text);
			}
			else
			{
				cpuScheduleDocument.ExcludedGameIds.Remove(text);
			}
			cpuScheduleDocument.MembershipRevision++;
			return Persist(cpuScheduleDocument);
		}
	}

	public CpuScheduleSettings? EnsureForAutoImport(string gameId, int logicalCount)
	{
		if (!ValidId(gameId))
		{
			return null;
		}
		lock (_sync)
		{
			if (!_readable || !_doc.AutoImport || _doc.ExcludedGameIds.Contains(gameId))
			{
				return null;
			}
			if (_doc.Games.TryGetValue(gameId, out CpuScheduleSettings? value))
			{
				return value.ForDisplay();
			}
			CpuScheduleDocument cpuScheduleDocument = Copy();
			CpuScheduleSettings cpuScheduleSettings = new CpuScheduleSettings
			{
				UpdatedAtUtc = DateTimeOffset.UtcNow
			};
			cpuScheduleDocument.Games.Add(gameId, cpuScheduleSettings);
			cpuScheduleDocument.MembershipRevision++;
			return Commit(cpuScheduleDocument) ? cpuScheduleSettings.ForDisplay() : null;
		}
	}

	private CpuScheduleDocument Copy()
	{
		return new CpuScheduleDocument
		{
			AutoImport = _doc.AutoImport,
			MembershipRevision = _doc.MembershipRevision,
			Games = new Dictionary<string, CpuScheduleSettings>(_doc.Games, Ids),
			ArchivedGames = new Dictionary<string, CpuScheduleSettings>(_doc.ArchivedGames, Ids),
			ExcludedGameIds = new HashSet<string>(_doc.ExcludedGameIds, Ids),
			AdditionalFields = _doc.AdditionalFields
		};
	}

	private static void CheckKeys(JsonElement element)
	{
		if (element.ValueKind == JsonValueKind.Object)
		{
			HashSet<string> hashSet = new HashSet<string>(Ids);
			{
				foreach (JsonProperty item in element.EnumerateObject())
				{
					if (!hashSet.Add(item.Name))
					{
						throw new InvalidDataException("CPU 配置字段重复。");
					}
					CheckKeys(item.Value);
				}
				return;
			}
		}
		if (element.ValueKind != JsonValueKind.Array)
		{
			return;
		}
		foreach (JsonElement item2 in element.EnumerateArray())
		{
			CheckKeys(item2);
		}
	}

	private static CpuScheduleDocument Decode(byte[] bytes)
	{
		int start = (bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0);
		using JsonDocument jsonDocument = JsonDocument.Parse(bytes.AsMemory(start));
		JsonElement rootElement = jsonDocument.RootElement;
		if (rootElement.ValueKind != JsonValueKind.Object)
		{
			throw new InvalidDataException();
		}
		CheckKeys(rootElement);
		Dictionary<string, JsonElement> fields = rootElement.EnumerateObject().ToDictionary<JsonProperty, string, JsonElement>((JsonProperty p) => p.Name, (JsonProperty p) => p.Value, Ids);
		if (!fields.ContainsKey("games") && !fields.ContainsKey("archivedGames") && !fields.ContainsKey("excludedGameIds") && !fields.ContainsKey("autoImport"))
		{
			throw new InvalidDataException("无法识别 CPU 档案结构。");
		}
		CpuScheduleDocument cpuScheduleDocument = rootElement.Deserialize<CpuScheduleDocument>(Options) ?? throw new InvalidDataException();
		int version = (fields.ContainsKey("version") ? cpuScheduleDocument.Version : 0);
		if (version < 0 || version > 4 || false || !IsRevision(cpuScheduleDocument.MembershipRevision) || cpuScheduleDocument.Games == null || cpuScheduleDocument.ArchivedGames == null || cpuScheduleDocument.ExcludedGameIds == null || cpuScheduleDocument.ExcludedGameIds.Any((string id) => !ValidId(id)))
		{
			throw new InvalidDataException();
		}
		cpuScheduleDocument.ExcludedGameIds = new HashSet<string>(cpuScheduleDocument.ExcludedGameIds, Ids);
		ReadRules(cpuScheduleDocument.Games, "games");
		ReadRules(cpuScheduleDocument.ArchivedGames, "archivedGames");
		cpuScheduleDocument.Games = new Dictionary<string, CpuScheduleSettings>(cpuScheduleDocument.Games, Ids);
		cpuScheduleDocument.ArchivedGames = new Dictionary<string, CpuScheduleSettings>(cpuScheduleDocument.ArchivedGames, Ids);
		if (cpuScheduleDocument.Games.Keys.Any(cpuScheduleDocument.ArchivedGames.ContainsKey))
		{
			throw new InvalidDataException("活动方案和归档冲突。");
		}
		cpuScheduleDocument.ExcludedGameIds.UnionWith(cpuScheduleDocument.ArchivedGames.Keys);
		foreach (string excludedGameId in cpuScheduleDocument.ExcludedGameIds)
		{
			if (cpuScheduleDocument.Games.Remove(excludedGameId, out CpuScheduleSettings? value))
			{
				cpuScheduleDocument.ArchivedGames.Add(excludedGameId, value);
			}
		}
		cpuScheduleDocument.Version = 4;
		return cpuScheduleDocument;
		void ReadRules(Dictionary<string, CpuScheduleSettings> rules, string section)
		{
			if (!fields.TryGetValue(section, out var value2))
			{
				return;
			}
			foreach (JsonProperty item in value2.EnumerateObject())
			{
				CpuScheduleSettings cpuScheduleSettings = rules[item.Name];
				if (!ValidId(item.Name) || cpuScheduleSettings == null || !cpuScheduleSettings.IsValid())
				{
					throw new InvalidDataException();
				}
				if (version < 4 && !item.Value.EnumerateObject().Any((JsonProperty p) => Ids.Equals(p.Name, "priorityClass")))
				{
					cpuScheduleSettings.PriorityClass = "normal";
				}
				cpuScheduleSettings.Normalize(int.MaxValue);
				if (version < 2 && !cpuScheduleSettings.CoreRangeOn && !cpuScheduleSettings.RenderAffinityOn && cpuScheduleSettings.PriorityClass == "high")
				{
					cpuScheduleSettings.PriorityClass = "normal";
					cpuScheduleSettings.GameThreadBoost = false;
				}
			}
		}
	}

	private byte[]? ReadCurrent()
	{
		try
		{
			if ((File.GetAttributes(_path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
			{
				throw new InvalidDataException();
			}
			using FileStream fileStream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
			long length = fileStream.Length;
			if (length < 1 || ((length > 16777216) ? true : false))
			{
				throw new InvalidDataException();
			}
			byte[] array = new byte[checked((int)fileStream.Length)];
			fileStream.ReadExactly(array);
			return array;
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

	private static bool Same(byte[]? a, byte[]? b)
	{
		if (a != null)
		{
			if (b != null)
			{
				return a.AsSpan().SequenceEqual(b);
			}
			return false;
		}
		return b == null;
	}

	private bool CurrentBytesMatch()
	{
		try
		{
			return _readable && Same(ReadCurrent(), _source);
		}
		catch (Exception ex) when (ExpectedFailure(ex))
		{
			return false;
		}
	}

	internal bool Matches(string gameId, long configRevision)
	{
		lock (_sync)
		{
			CpuScheduleSettings? value;
			return _doc.Games.TryGetValue(gameId, out value) && value.ConfigRevision == configRevision && CurrentBytesMatch();
		}
	}

	internal bool MatchesSnapshot(string id, long revision, long membership)
	{
		lock (_sync)
		{
			return _doc.MembershipRevision == membership && !_doc.ExcludedGameIds.Contains(id) && (_doc.Games.GetValueOrDefault(id)?.ConfigRevision ?? 0) == revision && CurrentBytesMatch();
		}
	}

	internal FileStream? HoldSnapshot(string id, long revision, long membership)
	{
		lock (_sync)
		{
			if (!MatchesSnapshot(id, revision, membership))
			{
				throw new InvalidOperationException("方案已变化。");
			}
			return (_source == null) ? null : HoldVerifiedBytes();
		}
	}

	internal FileStream HoldCurrent(string id, long revision)
	{
		lock (_sync)
		{
			if (!_readable || _source == null || !_doc.Games.TryGetValue(id, out CpuScheduleSettings? value) || value.ConfigRevision != revision)
			{
				throw new InvalidOperationException("方案已变化。");
			}
			return HoldVerifiedBytes();
		}
	}

	private FileStream HoldVerifiedBytes()
	{
		if (_source == null || (File.GetAttributes(_path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
		{
			throw new InvalidOperationException("方案已变化。");
		}
		FileStream fileStream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
		try
		{
			if (fileStream.Length != _source.Length)
			{
				throw new InvalidOperationException("配置已被替换。");
			}
			Span<byte> span = stackalloc byte[4096];
			ReadOnlySpan<byte> span2 = _source;
			while (!span2.IsEmpty)
			{
				Span<byte> span3 = span.Slice(0, Math.Min(span.Length, span2.Length));
				fileStream.ReadExactly(span3);
				if (!span2.StartsWith(span3))
				{
					throw new InvalidOperationException("配置已被修改。");
				}
				int length = span3.Length;
				span2 = span2.Slice(length, span2.Length - length);
			}
			return fileStream;
		}
		catch
		{
			fileStream.Dispose();
			throw;
		}
	}

	private static bool ExpectedFailure(Exception ex)
	{
		if (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is JsonException || ex is ArgumentException || ex is InvalidOperationException || ex is NotSupportedException || ex is SecurityException || ex is OverflowException)
		{
			return true;
		}
		return false;
	}

	private CpuScheduleChangeResult Persist(CpuScheduleDocument next)
	{
		if (!Commit(next))
		{
			return CpuScheduleChangeResult.Failure("persist_failed");
		}
		return CpuScheduleChangeResult.Success(changed: true);
	}

	private bool Commit(CpuScheduleDocument next)
	{
		if (!_readable || !IsRevision(next.MembershipRevision))
		{
			return false;
		}
		string text = _path + ".pending." + Guid.NewGuid().ToString("N");
		try
		{
			byte[] array = JsonSerializer.SerializeToUtf8Bytes(next, Options);
			if (array.Length > 16777216)
			{
				return false;
			}
			Decode(array);
			if (Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? throw new IOException("Missing parent directory.")).Attributes.HasFlag(FileAttributes.ReparsePoint))
			{
				return false;
			}
			using (new FileStream(_path + ".lock", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
			{
				if (!CurrentBytesMatch())
				{
					return false;
				}
				using (FileStream fileStream = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
				{
					fileStream.Write(array);
					fileStream.Flush(flushToDisk: true);
				}
				if (!File.ReadAllBytes(text).AsSpan().SequenceEqual(array) || !CurrentBytesMatch())
				{
					return false;
				}
				if (_source == null)
				{
					File.Move(text, _path, overwrite: false);
				}
				else
				{
					File.Replace(text, _path, null);
				}
				_doc = next;
				_source = array;
				return true;
			}
		}
		catch (Exception ex) when (ExpectedFailure(ex))
		{
			return false;
		}
		finally
		{
			try
			{
				File.Delete(text);
			}
			catch (Exception ex2) when (ExpectedFailure(ex2))
			{
			}
		}
	}
}
