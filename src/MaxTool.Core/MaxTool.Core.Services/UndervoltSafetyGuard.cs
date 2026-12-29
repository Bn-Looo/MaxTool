using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace MaxTool.Core.Services;

public sealed class UndervoltSafetyGuard
{
	public const int DefaultVerifyDurationSeconds = 15;

	private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
	{
		WriteIndented = true,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase
	};

	private readonly object _gate = new object();

	private readonly string _ledgerPath;

	public string LedgerPath => _ledgerPath;

	public UndervoltSafetyGuard(string? customLedgerPath = null)
	{
		if (!string.IsNullOrWhiteSpace(customLedgerPath))
		{
			_ledgerPath = customLedgerPath;
			return;
		}
		string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool");
		_ledgerPath = Path.Combine(path, "undervolt-guard.json");
	}

	public static string ComputeCurrentBootId()
	{
		try
		{
			long tickCount = Environment.TickCount64;
			return (new DateTimeOffset(DateTime.UtcNow - TimeSpan.FromMilliseconds(Math.Max(0L, tickCount))).ToUnixTimeSeconds() / 10).ToString();
		}
		catch
		{
			return "unknown";
		}
	}

	public UndervoltGuardRecord Load()
	{
		lock (_gate)
		{
			return LoadLocked();
		}
	}

	public static string ParameterKey(string backend, int all, int[]? perCore, int core, int cache, int igpu, bool extended)
    {
        // Fixed order: per-core positions are physical identities, NOT a sortable set.
        return JsonSerializer.Serialize(new {v=1,backend=(backend??"").Trim().ToLowerInvariant(),extended,all,
            perCore=perCore??Array.Empty<int>(),core,cache,igpu});
    }

    public static bool Authorized(UndervoltGuardRecord record, string hardware, string parameters) =>
        !string.IsNullOrWhiteSpace(hardware) && !string.IsNullOrWhiteSpace(parameters) &&
        string.Equals(record.State,"verified",StringComparison.OrdinalIgnoreCase) &&
        string.Equals(record.HardwareFingerprintKey,hardware.Trim(),StringComparison.OrdinalIgnoreCase) &&
        string.Equals(record.ParameterFingerprint,parameters,StringComparison.Ordinal);

    public static bool CanSubmit(UndervoltGuardRecord record,string plannedHardware,string plannedParameters,string currentHardware,string currentParameters) =>
        Authorized(record,plannedHardware,plannedParameters) &&
        string.Equals(plannedHardware,currentHardware,StringComparison.OrdinalIgnoreCase) &&
        string.Equals(plannedParameters,currentParameters,StringComparison.Ordinal);

    public UndervoltGuardStartupDecision EvaluateOnStartup(string currentFingerprint, string currentBootId, string parameters = "")
	{
		lock (_gate)
		{
			UndervoltGuardRecord undervoltGuardRecord = LoadLocked();
			string text = (currentFingerprint ?? string.Empty).Trim();
			bool flag = !string.IsNullOrWhiteSpace(undervoltGuardRecord.HardwareFingerprintKey);
			bool flag2 = !string.IsNullOrWhiteSpace(text);
			if (flag && flag2 && !string.Equals(undervoltGuardRecord.HardwareFingerprintKey, text, StringComparison.OrdinalIgnoreCase))
			{
				undervoltGuardRecord.HardwareFingerprintKey = text;
				undervoltGuardRecord.BootId = currentBootId;
				undervoltGuardRecord.State = "idle";
				undervoltGuardRecord.VerifySeq = 0;
				undervoltGuardRecord.LastSummary = "检测到硬件或 BIOS 已变更，已清空旧降压记录并关闭开机自启";
				undervoltGuardRecord.LastAttemptUtc = DateTime.UtcNow.ToString("O");
				SaveLocked(undervoltGuardRecord);
				return new UndervoltGuardStartupDecision(TrippedRollback: false, FingerprintChanged: true, CanAutoApply: false, undervoltGuardRecord.LastSummary, undervoltGuardRecord);
			}
			if (!flag2 || !flag)
			{
				return new UndervoltGuardStartupDecision(TrippedRollback: false, FingerprintChanged: false, CanAutoApply: false, string.Empty, undervoltGuardRecord);
			}
			bool interruptedRestore = undervoltGuardRecord.State == "pending_restore";
            if (interruptedRestore || string.Equals(undervoltGuardRecord.State, "pending_verify", StringComparison.OrdinalIgnoreCase))
			{
				undervoltGuardRecord.State = "tripped_rollback";
				undervoltGuardRecord.BootId = currentBootId;
				undervoltGuardRecord.LastSummary = interruptedRestore ? "上次自动恢复降压时异常中断，暂停自动写入，请检查设置。" : "上次降压未完成 15 秒稳跑验证即重启/退出，已触发熔断并关闭自动应用；实际硬件偏移未独立确认，不主动写零";
				undervoltGuardRecord.LastAttemptUtc = DateTime.UtcNow.ToString("O");
				SaveLocked(undervoltGuardRecord);
				return new UndervoltGuardStartupDecision(TrippedRollback: true, FingerprintChanged: false, CanAutoApply: false, undervoltGuardRecord.LastSummary, undervoltGuardRecord);
			}
			if (string.Equals(undervoltGuardRecord.State, "tripped_rollback", StringComparison.OrdinalIgnoreCase))
			{
				return new UndervoltGuardStartupDecision(TrippedRollback: true, FingerprintChanged: false, CanAutoApply: false, undervoltGuardRecord.LastSummary, undervoltGuardRecord);
			}
			if (string.Equals(undervoltGuardRecord.State, "verified", StringComparison.OrdinalIgnoreCase) &&
				string.Equals(undervoltGuardRecord.HardwareFingerprintKey, text, StringComparison.OrdinalIgnoreCase) &&
				string.IsNullOrWhiteSpace(undervoltGuardRecord.ParameterFingerprint) &&
				MatchesLegacyVerifiedSummary(undervoltGuardRecord.LastSummary, parameters))
			{
				undervoltGuardRecord.ParameterFingerprint = parameters;
				SaveLocked(undervoltGuardRecord);
			}
			bool canAutoApply = Authorized(undervoltGuardRecord,text,parameters);
			return new UndervoltGuardStartupDecision(TrippedRollback: false, FingerprintChanged: false, canAutoApply, string.Empty, undervoltGuardRecord);
		}
	}

	private static bool MatchesLegacyVerifiedSummary(string? lastSummary, string parameters)
	{
		if (string.IsNullOrWhiteSpace(lastSummary) || string.IsNullOrWhiteSpace(parameters))
		{
			return false;
		}
		try
		{
			using JsonDocument doc = JsonDocument.Parse(parameters);
			JsonElement root = doc.RootElement;
			string backend = (root.TryGetProperty("backend", out var b) ? (b.GetString() ?? string.Empty) : string.Empty);
			if (!string.Equals(backend, "amd-smu-co", StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			int all = ((root.TryGetProperty("all", out var a) && a.TryGetInt32(out var av)) ? av : 0);
			bool extended = root.TryGetProperty("extended", out var ex) && ex.ValueKind == JsonValueKind.True;
			if (all >= 0 || (all < -30 && !extended) || all < -50)
			{
				return false;
			}
			if (root.TryGetProperty("perCore", out var pc) && pc.ValueKind == JsonValueKind.Array && pc.GetArrayLength() > 0)
			{
				return false;
			}
			if ((root.TryGetProperty("core", out var c) && c.GetInt32() != 0) || (root.TryGetProperty("cache", out var ca) && ca.GetInt32() != 0) || (root.TryGetProperty("igpu", out var ig) && ig.GetInt32() != 0))
			{
				return false;
			}
			string s = lastSummary.Trim();
			string token = $"全核 CO {all}";
			return string.Equals(s, token, StringComparison.Ordinal) || string.Equals(s, "AMD " + token, StringComparison.Ordinal) || s.EndsWith("：" + token, StringComparison.Ordinal) || s.EndsWith(": " + token, StringComparison.Ordinal) || s.EndsWith(":" + token, StringComparison.Ordinal);
		}
		catch
		{
			return false;
		}
	}

	public UndervoltGuardRecord BeginPendingWrite(string currentFingerprint, string currentBootId, string summary, int verifySeq = 0, string parameters = "", bool restore = false)
	{
		lock (_gate)
		{
			UndervoltGuardRecord undervoltGuardRecord = new UndervoltGuardRecord
			{
				HardwareFingerprintKey = (currentFingerprint ?? string.Empty).Trim(),
				BootId = (currentBootId ?? string.Empty),
				State = restore ? "pending_restore" : "pending_verify",
				ParameterFingerprint = parameters,
				LastAttemptUtc = DateTime.UtcNow.ToString("O"),
				LastSummary = (summary ?? string.Empty),
				VerifyDurationSeconds = restore ? 0 : 15,
				VerifySeq = verifySeq
			};
			SaveLocked(undervoltGuardRecord);
			return undervoltGuardRecord;
		}
	}

	public bool TryMarkVerified(int verifySeq, string summary, bool restore = false)
	{
		lock (_gate)
		{
			UndervoltGuardRecord undervoltGuardRecord = LoadLocked();
			if (!string.Equals(undervoltGuardRecord.State, restore ? "pending_restore" : "pending_verify", StringComparison.OrdinalIgnoreCase) || undervoltGuardRecord.VerifySeq != verifySeq)
			{
				return false;
			}
			undervoltGuardRecord.State = "verified";
			undervoltGuardRecord.LastAttemptUtc = DateTime.UtcNow.ToString("O");
			if (!string.IsNullOrWhiteSpace(summary))
			{
				undervoltGuardRecord.LastSummary = summary;
			}
			SaveLocked(undervoltGuardRecord);
			return true;
		}
	}

	public UndervoltGuardRecord MarkFailed(string currentFingerprint, string reason)
	{
		lock (_gate)
		{
			UndervoltGuardRecord undervoltGuardRecord = LoadLocked();
			if (!string.IsNullOrWhiteSpace(currentFingerprint))
			{
				undervoltGuardRecord.HardwareFingerprintKey = currentFingerprint.Trim();
			}
			undervoltGuardRecord.State = "write_failed";
			undervoltGuardRecord.VerifySeq = 0;
			undervoltGuardRecord.LastAttemptUtc = DateTime.UtcNow.ToString("O");
			undervoltGuardRecord.LastSummary = (string.IsNullOrWhiteSpace(reason) ? "降压或归零操作未确认完成" : reason);
			SaveLocked(undervoltGuardRecord);
			return undervoltGuardRecord;
		}
	}

	public UndervoltGuardRecord MarkVerified(string summary)
	{
		lock (_gate)
		{
			UndervoltGuardRecord undervoltGuardRecord = LoadLocked();
			undervoltGuardRecord.State = "verified";
			undervoltGuardRecord.LastAttemptUtc = DateTime.UtcNow.ToString("O");
			if (!string.IsNullOrWhiteSpace(summary))
			{
				undervoltGuardRecord.LastSummary = summary;
			}
			SaveLocked(undervoltGuardRecord);
			return undervoltGuardRecord;
		}
	}

    public UndervoltGuardRecord MarkResetUnverified(string currentFingerprint,string reason)
    {
        lock(_gate)
        {
            var record=LoadLocked();
            if (!string.IsNullOrWhiteSpace(currentFingerprint)) record.HardwareFingerprintKey=currentFingerprint.Trim();
            record.State="reset_unverified";
            record.VerifySeq=0;
            record.LastAttemptUtc=DateTime.UtcNow.ToString("O");
            record.LastSummary=reason;
            SaveLocked(record);
            return record;
        }
    }

	public UndervoltGuardRecord MarkReset(string currentFingerprint = "")
	{
		lock (_gate)
		{
			UndervoltGuardRecord undervoltGuardRecord = LoadLocked();
			if (!string.IsNullOrWhiteSpace(currentFingerprint))
			{
				undervoltGuardRecord.HardwareFingerprintKey = currentFingerprint.Trim();
			}
			undervoltGuardRecord.State = "idle";
			undervoltGuardRecord.LastAttemptUtc = DateTime.UtcNow.ToString("O");
			undervoltGuardRecord.LastSummary = "已归零降压偏移";
			SaveLocked(undervoltGuardRecord);
			return undervoltGuardRecord;
		}
	}

	private UndervoltGuardRecord LoadLocked()
	{
		try
		{
			if (!File.Exists(_ledgerPath))
			{
				return new UndervoltGuardRecord();
			}
			return JsonSerializer.Deserialize<UndervoltGuardRecord>(File.ReadAllText(_ledgerPath, Encoding.UTF8), JsonOpts) ?? new UndervoltGuardRecord();
		}
		catch
		{
			return new UndervoltGuardRecord();
		}
	}

	private void SaveLocked(UndervoltGuardRecord record)
	{
		string? directoryName = Path.GetDirectoryName(_ledgerPath);
		if (!string.IsNullOrWhiteSpace(directoryName))
		{
			Directory.CreateDirectory(directoryName);
		}
		string text = _ledgerPath + ".tmp";
		string s = JsonSerializer.Serialize(record, JsonOpts);
		using (FileStream fileStream = new FileStream(text, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
		{
			byte[] bytes = Encoding.UTF8.GetBytes(s);
			fileStream.Write(bytes, 0, bytes.Length);
			fileStream.Flush(flushToDisk: true);
		}
		if (File.Exists(_ledgerPath))
		{
			File.Replace(text, _ledgerPath, null);
		}
		else
		{
			File.Move(text, _ledgerPath);
		}
	}
}
