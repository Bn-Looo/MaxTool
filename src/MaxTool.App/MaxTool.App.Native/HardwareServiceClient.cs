using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MaxTool.Core.Models;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class HardwareServiceClient
{
	private const int SnapshotLifeMs = 700;

	private const int QueryBudgetMs = 320;

	private const int ProbeBudgetMs = 450;

	private const string PawnIoDll = "C:\\Program Files\\PawnIO\\PawnIOLib.dll";

	private const string GpdController = "GPDToolService";

	private static readonly JsonSerializerOptions Wire = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase
	};

	private volatile HardwareDaemonStatus _latest = new HardwareDaemonStatus();
	private readonly object _statusCacheGate = new();
	private DateTime _latestAtUtc = DateTime.MinValue;
	private int _latestPid;
	private long _statusGeneration;

	public HardwareDaemonStatus GetStatus(bool forceRefresh = false, int targetPid = 0)
	{
		long generation;
		lock (_statusCacheGate)
		{
			if (!forceRefresh && _latestPid == targetPid && DateTime.UtcNow - _latestAtUtc < TimeSpan.FromMilliseconds(700.0))
				return _latest;
			generation = ++_statusGeneration;
		}
		HardwareDaemonStatus RememberRequest(HardwareDaemonStatus snapshot) => Remember(snapshot, targetPid, generation);
		if (PawnIoHardwareDaemon.Embedded != null)
		{
			return RememberRequest(EmbeddedStatus(targetPid));
		}
		if (_latest.ServiceRunning)
		{
			var tuple = Talk(new
			{
				op = "status",
				targetPid = targetPid
			});
			if (tuple.Item1)
			{
				HardwareDaemonStatus? item = tuple.Item3;
				if (item != null)
				{
					item.Transport = "service";
					item.ServiceInstalled = true;
					item.ServiceRunning = true;
					return RememberRequest(item);
				}
			}
		}
		var (flag, flag2) = PawnIoHardwareDaemon.ProbeWindowsServiceState("MaxToolHardwareSvc");
		var (gpdInstalled, gpdRunning) = PawnIoHardwareDaemon.ProbeWindowsServiceState("GPDToolService");
		if (!flag || !flag2)
		{
			return RememberRequest(ComposeStatus(flag, flag2, gpdInstalled, gpdRunning, string.Empty));
		}
		var (flag3, _, hardwareDaemonStatus) = Talk(new
		{
			op = "status",
			targetPid = targetPid
		});
		if (flag3 && hardwareDaemonStatus != null)
		{
			hardwareDaemonStatus.Transport = "service";
			hardwareDaemonStatus.ServiceInstalled = true;
			hardwareDaemonStatus.ServiceRunning = true;
			return RememberRequest(hardwareDaemonStatus);
		}
		return RememberRequest(ComposeStatus(flag, flag2, gpdInstalled, gpdRunning, "硬件服务管道响应超时"));
	}

	public HardwareDaemonStatus? ReadFreshTdp()
	{
		var tuple = Talk(new
		{
			op = "status",
			verifyTdp = true
		});
		if (!tuple.Item1)
		{
			return null;
		}
		return tuple.Item3;
	}

	public (bool Ok, string Error, HardwareDaemonStatus Status) SetTdp(int stapmWatts, int? slowWatts = null, int? fastWatts = null, bool? expectedOnAc = null, string? expectedPowerContext = null)
	{
		// Old source callers remain compatible; they capture a fresh context at their
		// immediate request. Callers with a decision ticket must pass its original context.
		if ((expectedOnAc.HasValue || expectedPowerContext != null) &&
			(!expectedOnAc.HasValue || string.IsNullOrWhiteSpace(expectedPowerContext)))
		{
			return (false, "功耗票据必须同时携带供电方向和原服务上下文。", _latest);
		}
		bool? onBattery = WindowsSleepPolicyService.IsOnBattery();
		bool? onAcNow = onBattery.HasValue ? !onBattery.Value : null;
		expectedOnAc ??= onAcNow;
		if (!expectedOnAc.HasValue || expectedOnAc != onAcNow)
		{
			return (false, "供电未知或已变化，未下发功耗请求。", _latest);
		}
		bool callerBound = !string.IsNullOrWhiteSpace(expectedPowerContext);
		HardwareDaemonStatus status = _latest;
		if (!status.ServiceRunning || status.DaemonVersion < ApuTdpWriteContext.ProtocolVersion || !callerBound)
		{
			status = GetStatus(forceRefresh: true);
		}
		if (status.DaemonVersion < ApuTdpWriteContext.ProtocolVersion || !status.ServiceRunning)
		{
			return (false, "硬件服务未提供可验证的功耗协议上下文，请升级服务或等待供电稳定。", status);
		}
		// A cached client status may be older than an explicit decision sample. It
		// must not relabel or reject that sample on its behalf; the service checks it
		// against the actual epoch. Only old source callers capture a fresh binding.
		if (!callerBound)
		{
			if (status.TdpWriteOnAc != expectedOnAc || string.IsNullOrWhiteSpace(status.TdpWriteContext))
				return (false, "功耗请求缺少可信供电/服务上下文。", status);
			expectedPowerContext = status.TdpWriteContext;
		}
		int num = (IsOldDaemon() ? Math.Clamp(stapmWatts, 12, 85) : Math.Clamp(stapmWatts, 3, 120));
		int num2 = Math.Clamp(slowWatts.GetValueOrDefault(num), 3, 130);
		int fastWatts2 = Math.Clamp(fastWatts ?? Math.Min(140, Math.Max(num2, num + 2)), 3, 140);
		var tuple = Talk(new
		{
			op = "set_tdp_v10",
			watts = num,
			slowWatts = num2,
			fastWatts = fastWatts2,
			expectedOnAc,
			expectedPowerContext,
			bridgeOwnsReconcile = true
		});
		return (Ok: tuple.Item1, Error: tuple.Item2, Status: tuple.Item3 ?? new HardwareDaemonStatus());
	}

	public (bool Ok, string Error, HardwareDaemonStatus Status) SetIgpuClock(int mhz)
	{
		int mhz2 = ((mhz > 0) ? Math.Clamp(mhz, 300, 3200) : 0);
		var tuple = Talk(new
		{
			op = "set_igpu_clock",
			mhz = mhz2
		});
		AdoptControlStatus(tuple.Item3);
		return (Ok: tuple.Item1, Error: tuple.Item2, Status: _latest);
	}

	public (bool Ok, string Backend, bool Supported, string Reason, string CurrentSummary, HardwareDaemonStatus Status) ProbeUndervolt()
	{
		try
		{
			string text = JsonSerializer.Serialize(new
			{
				op = "probe_undervolt"
			}, Wire);
						string? text2 = RoundTripWithDeadline(text, 1500);
			if (string.IsNullOrWhiteSpace(text2))
			{
				return (Ok: false, Backend: "none", Supported: false, Reason: "硬件服务返回空响应", CurrentSummary: string.Empty, Status: new HardwareDaemonStatus());
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(text2);
			JsonElement rootElement = jsonDocument.RootElement;
			JsonElement value;
			bool item = rootElement.TryGetProperty("ok", out value) && value.ValueKind == JsonValueKind.True;
			JsonElement value2;
			string item2 = ((rootElement.TryGetProperty("backend", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? "none") : "none");
			JsonElement value3;
			bool item3 = rootElement.TryGetProperty("supported", out value3) && value3.ValueKind == JsonValueKind.True;
			JsonElement value4;
			string item4 = ((rootElement.TryGetProperty("reason", out value4) && value4.ValueKind == JsonValueKind.String) ? (value4.GetString() ?? string.Empty) : string.Empty);
			JsonElement value5;
			string item5 = ((rootElement.TryGetProperty("currentSummary", out value5) && value5.ValueKind == JsonValueKind.String) ? (value5.GetString() ?? string.Empty) : string.Empty);
			JsonElement value6;
			HardwareDaemonStatus hardwareDaemonStatus = (rootElement.TryGetProperty("status", out value6) ? (JsonSerializer.Deserialize<HardwareDaemonStatus>(value6.GetRawText(), Wire) ?? new HardwareDaemonStatus()) : new HardwareDaemonStatus());
			AdoptControlStatus(hardwareDaemonStatus);
			return (Ok: item, Backend: item2, Supported: item3, Reason: item4, CurrentSummary: item5, Status: hardwareDaemonStatus);
		}
		catch (Exception ex)
		{
			return (Ok: false, Backend: "none", Supported: false, Reason: ex.Message, CurrentSummary: string.Empty, Status: new HardwareDaemonStatus());
		}
	}

	public (bool Ok, string Error, bool Verified, string Summary, HardwareDaemonStatus Status) SetUndervolt(string backend, int? allCoreCo, int[]? perCoreCo, int? coreMv, int? cacheMv, int? igpuMv, bool allowExtended)
	{
		try
		{
			string text = JsonSerializer.Serialize(new
			{
				op = "set_undervolt",
				backend = backend,
				allCoreCo = allCoreCo,
				perCoreCo = perCoreCo,
				coreMv = coreMv,
				cacheMv = cacheMv,
				igpuMv = igpuMv,
				allowExtended = allowExtended
			}, Wire);
						string? text2 = RoundTripWithDeadline(text, 2000);
			if (string.IsNullOrWhiteSpace(text2))
			{
				return (Ok: false, Error: "硬件服务返回空响应", Verified: false, Summary: string.Empty, Status: new HardwareDaemonStatus());
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(text2);
			JsonElement rootElement = jsonDocument.RootElement;
			JsonElement value;
			bool item = rootElement.TryGetProperty("ok", out value) && value.ValueKind == JsonValueKind.True;
			JsonElement value2;
			string item2 = ((rootElement.TryGetProperty("error", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? string.Empty) : string.Empty);
			JsonElement value3;
			bool item3 = rootElement.TryGetProperty("verified", out value3) && value3.ValueKind == JsonValueKind.True;
			JsonElement value4;
			string item4 = ((rootElement.TryGetProperty("summary", out value4) && value4.ValueKind == JsonValueKind.String) ? (value4.GetString() ?? string.Empty) : string.Empty);
			JsonElement value5;
			HardwareDaemonStatus hardwareDaemonStatus = (rootElement.TryGetProperty("status", out value5) ? (JsonSerializer.Deserialize<HardwareDaemonStatus>(value5.GetRawText(), Wire) ?? new HardwareDaemonStatus()) : new HardwareDaemonStatus());
			AdoptControlStatus(hardwareDaemonStatus);
			return (Ok: item, Error: item2, Verified: item3, Summary: item4, Status: hardwareDaemonStatus);
		}
		catch (Exception ex)
		{
			return (Ok: false, Error: ex.Message, Verified: false, Summary: string.Empty, Status: new HardwareDaemonStatus());
		}
	}

	public (bool Ok, string Error, bool Verified, HardwareDaemonStatus Status) ResetUndervolt()
	{
		try
		{
			string text = JsonSerializer.Serialize(new
			{
				op = "reset_undervolt"
			}, Wire);
						string? text2 = RoundTripWithDeadline(text, 1500);
			if (string.IsNullOrWhiteSpace(text2))
			{
				return (Ok: false, Error: "硬件服务返回空响应", Verified: false, Status: new HardwareDaemonStatus());
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(text2);
			JsonElement rootElement = jsonDocument.RootElement;
			JsonElement value;
			bool item = rootElement.TryGetProperty("ok", out value) && value.ValueKind == JsonValueKind.True;
			JsonElement value2;
			string item2 = ((rootElement.TryGetProperty("error", out value2) && value2.ValueKind == JsonValueKind.String) ? (value2.GetString() ?? string.Empty) : string.Empty);
			JsonElement value3;
			bool item3 = rootElement.TryGetProperty("verified", out value3) && value3.ValueKind == JsonValueKind.True;
			JsonElement value4;
			HardwareDaemonStatus hardwareDaemonStatus = (rootElement.TryGetProperty("status", out value4) ? (JsonSerializer.Deserialize<HardwareDaemonStatus>(value4.GetRawText(), Wire) ?? new HardwareDaemonStatus()) : new HardwareDaemonStatus());
			AdoptControlStatus(hardwareDaemonStatus);
			return (Ok: item, Error: item2, Verified: item3, Status: hardwareDaemonStatus);
		}
		catch (Exception ex)
		{
			return (Ok: false, Error: ex.Message, Verified: false, Status: new HardwareDaemonStatus());
		}
	}

	public (bool Ok, string Error, HardwareDaemonStatus Status) SetFan(string mode, int percent, int tempC, IEnumerable<FanCurvePoint>? curvePoints = null, int? riseDelaySeconds = null, bool? externalFan = null, string? externalFanMode = null, int? externalFanPercent = null, string? expectedFanLease = null, bool fanHeartbeat = false)
	{
		string text = (mode ?? "auto").Trim().ToLowerInvariant();
		if (text == "auto" || fanHeartbeat)
		{
			if (expectedFanLease == null)
			{
				expectedFanLease = (string.IsNullOrEmpty(_latest.FanControlLease) ? GetStatus(forceRefresh: true).FanControlLease : _latest.FanControlLease);
			}
			if (text == "auto" && string.IsNullOrEmpty(expectedFanLease))
			{
				return (Ok: false, Error: "硬件服务未提供本次风扇接管编号，请重新检测或更新硬件服务；尚未确认已交回系统", Status: _latest);
			}
		}
		if (text == "curve" && IsOldDaemon())
		{
			int percent2 = FanCurveEvaluator.Evaluate(tempC, curvePoints);
			var tuple = Talk(new
			{
				op = "set_fan",
				mode = "manual",
				percent = percent2,
				tempC = tempC
			});
			AdoptControlStatus(tuple.Item3);
			return (Ok: tuple.Item1, Error: tuple.Item2, Status: _latest);
		}
		List<FanCurvePoint>? curvePoints2 = ((curvePoints == null) ? null : FanCurveEvaluator.NormalizePoints(curvePoints));
		var tuple2 = Talk(new
		{
			op = ((text == "auto") ? "release_fan_v8" : "set_fan"),
			mode = text,
			percent = Math.Clamp(percent, 0, 100),
			tempC = tempC,
			curvePoints = curvePoints2,
			riseDelaySeconds = riseDelaySeconds,
			externalFan = externalFan,
			externalFanMode = externalFanMode,
			externalFanPercent = externalFanPercent,
			expectedFanLease = expectedFanLease,
			fanHeartbeat = fanHeartbeat
		});
		AdoptControlStatus(tuple2.Item3);
		return (Ok: tuple2.Item1, Error: tuple2.Item2, Status: _latest);
	}

	public (bool Ok, string Error, HardwareDaemonStatus Status) SetGpdServicePaused(bool paused)
	{
		var tuple = Talk(new
		{
			op = "set_gpd_service",
			paused = paused
		}, 35000);
		AdoptControlStatus(tuple.Item3);
		return (Ok: tuple.Item1, Error: tuple.Item2, Status: _latest);
	}

	public bool SetResumePolicy(bool fan, bool charge, bool sleepGuard = false)
	{
		if (!_latest.ServiceRunning || _latest.DaemonVersion < 8)
		{
			return false;
		}
		var tuple = Talk(new
		{
			op = "power_event",
			state = "resume_policy",
			fan = fan,
			charge = charge,
			sleepGuard = sleepGuard
		});
		AdoptControlStatus(tuple.Item3);
		return tuple.Item1;
	}

	public bool NotifyPowerState(string state, string source, DateTime? gapStartUtc = null)
	{
		if (!_latest.ServiceRunning)
		{
			return false;
		}
		var tuple = Talk(new
		{
			op = "power_event",
			state = state,
			source = source,
			gapStartUtc = gapStartUtc
		});
		if (tuple.Item3 != null)
		{
			AdoptControlStatus(tuple.Item3);
		}
		return tuple.Item1;
	}

	public HardwareEcProbeSnapshot ProbeReadOnlyEc(GpdBoardEcSpec? expectedSpec)
	{
		HardwareEcProbeSnapshot hardwareEcProbeSnapshot = ProbeFallback(expectedSpec);
		try
		{
			string text = JsonSerializer.Serialize(new
			{
				op = "probe_hardware"
			}, Wire);
						string? text2 = RoundTripWithDeadline(text, 450);
			if (string.IsNullOrWhiteSpace(text2))
			{
				hardwareEcProbeSnapshot.Note = "硬件服务未返回 EC 探针数据。";
				return hardwareEcProbeSnapshot;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(text2);
			JsonElement rootElement = jsonDocument.RootElement;
			if (rootElement.TryGetProperty("ok", out var value) && value.GetBoolean() && rootElement.TryGetProperty("probe", out var value2))
			{
				HardwareEcProbeSnapshot? hardwareEcProbeSnapshot2 = JsonSerializer.Deserialize<HardwareEcProbeSnapshot>(value2.GetRawText(), Wire);
				if (hardwareEcProbeSnapshot2 != null)
				{
					return hardwareEcProbeSnapshot2;
				}
			}
			JsonElement value3;
			string text3 = (rootElement.TryGetProperty("error", out value3) ? (value3.GetString() ?? string.Empty) : string.Empty);
			hardwareEcProbeSnapshot.Note = (text3.Contains("Unknown op", StringComparison.OrdinalIgnoreCase) ? "当前运行的 MaxToolHardwareSvc 为旧版协议（v5），点击「重新启用/升级硬件服务」至 v6 即可启用 EC 只读探针。" : (string.IsNullOrWhiteSpace(text3) ? "未能读取 EC 只读探针。" : text3));
			return hardwareEcProbeSnapshot;
		}
		catch (Exception ex)
		{
			hardwareEcProbeSnapshot.Note = "硬件服务未运行或未响应，已跳过 EC 只读探测（" + ex.Message + "）。";
			return hardwareEcProbeSnapshot;
		}
	}

	private bool IsOldDaemon()
	{
		if (_latest.ServiceRunning)
		{
			return _latest.DaemonVersion < 2;
		}
		return false;
	}

	private static HardwareDaemonStatus EmbeddedStatus(int targetPid)
	{
		var tuple = Talk(new
		{
			op = "status",
			targetPid = targetPid
		});
		if (tuple.Item1)
		{
			HardwareDaemonStatus? item = tuple.Item3;
			if (item != null)
			{
				item.Transport = "embedded";
				item.ServiceInstalled = true;
				item.ServiceRunning = true;
				return item;
			}
		}
		return new HardwareDaemonStatus
		{
			ServiceInstalled = true,
			ServiceRunning = true,
			PawnIoInstalled = File.Exists("C:\\Program Files\\PawnIO\\PawnIOLib.dll"),
			LastError = (string.IsNullOrWhiteSpace(tuple.Item2) ? "硬件层响应为空" : tuple.Item2)
		};
	}

	private HardwareDaemonStatus Remember(HardwareDaemonStatus snapshot, int targetPid, long generation)
	{
		lock (_statusCacheGate)
		{
			if (generation == _statusGeneration)
			{
				_latest = snapshot;
				_latestPid = targetPid;
				_latestAtUtc = DateTime.UtcNow;
			}
		}
		return snapshot;
	}

	private static HardwareDaemonStatus ComposeStatus(bool installed, bool running, bool gpdInstalled, bool gpdRunning, string lastError)
	{
		return new HardwareDaemonStatus
		{
			ServiceInstalled = installed,
			ServiceRunning = running,
			PawnIoInstalled = File.Exists("C:\\Program Files\\PawnIO\\PawnIOLib.dll"),
			GpdServiceExists = gpdInstalled,
			GpdServiceRunning = gpdRunning,
			LastError = lastError
		};
	}

	private static HardwareEcProbeSnapshot ProbeFallback(GpdBoardEcSpec? spec)
	{
		return new HardwareEcProbeSnapshot
		{
			ZeroWriteGuaranteed = true,
			ControlLevel = (spec?.ControlLevel.ToString() ?? "Unsupported"),
			MatchedModelId = (spec?.ModelId ?? string.Empty),
			MatchedModelName = (spec?.DisplayName ?? string.Empty),
			EcFamily = (spec?.EcFamily.ToString() ?? "Unknown"),
			LpcIoSlot = (spec?.LpcIoSlot ?? (-1)),
			Ports = (((object?)spec == null) ? string.Empty : $"0x{spec.AddrPort:X2}/0x{spec.DataPort:X2}"),
			ManualEnableRegHex = (((object?)spec == null) ? string.Empty : $"0x{spec.ManualEnableReg:X4}"),
			PwmWriteRegHex = (((object?)spec == null) ? string.Empty : $"0x{spec.PwmWriteReg:X4}"),
			PwmMax = (spec?.PwmMax ?? 0)
		};
	}

	private void AdoptControlStatus(HardwareDaemonStatus? next)
	{
		if (next != null)
		{
			lock (_statusCacheGate)
			{
				++_statusGeneration;
				_latestAtUtc = DateTime.MinValue;
				next.ServiceInstalled = true;
				next.ServiceRunning = true;
				_latest = next;
			}
		}
	}

	private static (bool Ok, string Error, HardwareDaemonStatus? Status) Talk(object payload, int timeoutMs = 320)
	{

		try
		{
			string? text = RoundTripWithDeadline(JsonSerializer.Serialize(payload, Wire), timeoutMs);
			if (string.IsNullOrWhiteSpace(text))
			{
				return (Ok: false, Error: "硬件服务返回空响应", Status: null);
			}
			return ReadReply(text);
		}
		catch (Exception ex2)
		{
			return (Ok: false, Error: ex2.Message, Status: null);
		}
	}

    private static readonly System.Threading.SemaphoreSlim EmbeddedSlots = new(4,4);
    private static string? RoundTripWithDeadline(string request, int timeoutMs)
    {
        // Start one end-to-end clock before scheduling. Expired queued calls are
        // rejected by the same dispatcher as the pipe path. Never interrupt an
        // already-started hardware transaction; its result then needs readback.
        long now=Environment.TickCount64;
        var prepared=BoundedPipeLine.PrepareRequest(request,timeoutMs,now);
        string ticket=prepared.Line; timeoutMs=prepared.RemainingMs; long stop=now+timeoutMs;
        var embedded=PawnIoHardwareDaemon.Embedded;
        if(embedded==null) return PipeRoundTrip(ticket,timeoutMs);
        if(!EmbeddedSlots.Wait(0)) return JsonSerializer.Serialize(new {ok=false,error="硬件请求忙，未执行"},Wire);
        var job=System.Threading.Tasks.Task.Run(() => {
            try {
                if(Environment.TickCount64>=stop) return JsonSerializer.Serialize(new {ok=false,error="请求已过期，未执行"},Wire);
                return JsonSerializer.Serialize(embedded.HandleCommand(ticket),Wire);
            } catch(Exception ex) {return JsonSerializer.Serialize(new {ok=false,error=ex.Message},Wire);}
            finally { EmbeddedSlots.Release(); }
        });
        return job.Wait((int)Math.Clamp(stop-Environment.TickCount64,0,timeoutMs)) ? job.GetAwaiter().GetResult()
            : JsonSerializer.Serialize(new {ok=false,error="等待硬件回执超时，已开始的事务结果待回读，请勿盲目重试"},Wire);
    }

	private static string? PipeRoundTrip(string request, int timeoutMs)
	{
		return BoundedPipeLine.Request("MaxTool.Hardware.v1", request, timeoutMs).GetAwaiter().GetResult();
	}

	public (bool Ok, string State, string Text, int Value, string Error) WriteFanSetting(string kind, string text, int value)
	{
		string text2 = JsonSerializer.Serialize(new
		{
			op = "fan_setting_v2",
			kind = kind,
			text = text,
			value = value
		}, Wire);
				using (JsonDocument jsonDocument = JsonDocument.Parse(RoundTripWithDeadline(text2, 2200) ?? "{}"))
		{
			JsonElement rootElement = jsonDocument.RootElement;
			JsonElement value2;
			JsonElement value3;
			int value4;
			return (Ok: rootElement.TryGetProperty("ok", out value2) && value2.ValueKind == JsonValueKind.True, State: Field(rootElement, "state"), Text: Field(rootElement, "text"), Value: (rootElement.TryGetProperty("value", out value3) && value3.TryGetInt32(out value4)) ? value4 : (-1), Error: Field(rootElement, "error"));
		}
		static string Field(JsonElement n, string k)
		{
			if (!n.TryGetProperty(k, out var value5) || value5.ValueKind != JsonValueKind.String)
			{
				return "";
			}
			return value5.GetString() ?? "";
		}
	}

	public string CalibrateFanRangeJson(string action, string jobId)
	{
		try
		{
			string text = JsonSerializer.Serialize(new
			{
				op = "fan_range_job",
				action = action,
				jobId = jobId
			}, Wire);
						string? text2 = RoundTripWithDeadline(text, 2200);
			return string.IsNullOrWhiteSpace(text2) ? "{\"ok\":false,\"error\":\"硬件服务未返回标定回执。\"}" : text2;
		}
		catch (Exception ex)
		{
			return JsonSerializer.Serialize(new
			{
				ok = false,
				error = "标定通信失败，恢复状态未确认：" + ex.Message
			}, Wire);
		}
	}

	private static (bool Ok, string Error, HardwareDaemonStatus? Status) ReadReply(string line)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(line);
		JsonElement rootElement = jsonDocument.RootElement;
		JsonElement value;
		bool item = rootElement.TryGetProperty("ok", out value) && value.GetBoolean();
		JsonElement value2;
		string item2 = (rootElement.TryGetProperty("error", out value2) ? (value2.GetString() ?? string.Empty) : string.Empty);
		JsonElement value3;
		HardwareDaemonStatus? item3 = (rootElement.TryGetProperty("status", out value3) ? JsonSerializer.Deserialize<HardwareDaemonStatus>(value3.GetRawText(), Wire) : null);
		return (Ok: item, Error: item2, Status: item3);
	}
}
