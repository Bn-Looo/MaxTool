using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using MaxTool.Core.Config;

namespace MaxTool.App.Services;

public sealed class EgpuSearchService : IDisposable
{
	private const string WorkerExeName = "RtxAutoCurveOptimizer.App.exe";

	private const string RequestFileName = "egpu-worker-request.json";

	private const string WorkerHashFileName = ".trusted-sha256";

	private static readonly Dictionary<string, double> PhasePercent = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
	{
		["Preparing"] = 2.0,
		["Calibrating"] = 6.0,
		["WarmingUp"] = 10.0,
		["MeasuringReferences"] = 15.0,
		["SearchingAnchors"] = 20.0,
		["BuildingProposals"] = 84.0,
		["Validating"] = 90.0,
		["Restoring"] = 96.0,
		["Finished"] = 100.0
	};

	private readonly object _sync = new object();

	private readonly Action<EgpuSearchSnapshot> _onUpdate;

	private readonly List<EgpuProposal> _plans = new List<EgpuProposal>();


	private Process? _proc;

	private EgpuSearchSnapshot _snap = new EgpuSearchSnapshot();

	private int _anchorDone;

	private int _anchorTotal = 4;

	public EgpuSearchSnapshot Snapshot
	{
		get
		{
			lock (_sync)
			{
				return Clone();
			}
		}
	}

	public bool IsRunning
	{
		get
		{
			lock (_sync)
			{
				return _snap.Running;
			}
		}
	}

	public Action<EgpuSearchSnapshot>? OnCompleted { get; set; }

	private static bool EnsureWorkerTrusted(string worker, out string error)
	{
		error = string.Empty;
		try
		{
			string text = ComputeFileSha256(worker);
			string path = Path.Combine(Path.GetDirectoryName(worker) ?? throw new IOException("Missing path component."), ".trusted-sha256");
			if (File.Exists(path))
			{
				if (!string.Equals(File.ReadAllText(path).Trim(), text, StringComparison.OrdinalIgnoreCase))
				{
					error = "搜索组件校验失败：SHA-256 与首次记录不一致，已拒绝启动。文件：" + worker + "。如果不是你手动更新过该组件，请删除后重新放置。";
					return false;
				}
				return true;
			}
			File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
			return true;
		}
		catch (Exception ex)
		{
			error = "搜索组件校验失败，已拒绝启动：" + ex.Message;
			return false;
		}
	}

	private static string ComputeFileSha256(string path)
	{
		using FileStream inputStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
		using SHA256 sHA = SHA256.Create();
		return Convert.ToHexString(sHA.ComputeHash(inputStream)).ToLowerInvariant();
	}

	public EgpuSearchService(Action<EgpuSearchSnapshot> onUpdate)
	{
		_onUpdate = onUpdate;
	}

	public static string ResolveWorkerPath()
	{
		return Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "tools", "rtxaco", "RtxAutoCurveOptimizer.App.exe");
	}

	public static string ResolveExePath()
	{
		return Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "tools", "rtxaco", "rtxaco.exe");
	}

	public static string ResolveSessionsDirectory()
	{
		string text = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
		if (string.IsNullOrWhiteSpace(text) || !Directory.Exists(text))
		{
			text = Path.GetDirectoryName(MaxToolPaths.ResolveAppDataRoot()) ?? AppContext.BaseDirectory;
		}
		return Path.Combine(text, "RtxAutoCurveOptimizer", "sessions");
	}

	public void UpdateTemperature(int? tempC)
	{
		bool running;
		lock (_sync)
		{
			if (_snap.TempC == tempC)
			{
				return;
			}
			_snap.TempC = tempC;
			running = _snap.Running;
		}
		if (running)
		{
			Raise();
		}
	}

	public (bool Ok, string Message, EgpuSearchSnapshot Snapshot) Start(string preset, int marginMhz = 30, IReadOnlyList<int>? anchors = null)
	{
		string text = ResolveWorkerPath();
		if (!File.Exists(text))
		{
			return (Ok: false, Message: "找不到搜索组件：" + text, Snapshot: Snapshot);
		}
		if (!EnsureWorkerTrusted(text, out string error))
		{
			return (Ok: false, Message: error, Snapshot: Snapshot);
		}
		string? text2 = preset?.ToLowerInvariant();
		string preset2 = ((text2 == "thorough") ? "thorough" : ((!(text2 == "standard")) ? "quick" : "standard"));
		List<int> list = NormalizeAnchors(anchors, preset2);
		if (list.Count == 0)
		{
			return (Ok: false, Message: "锚点电压为空，至少需要一个", Snapshot: Snapshot);
		}
		lock (_sync)
		{
			if (_snap.Running)
			{
				return (Ok: false, Message: "已经有一轮搜索在跑", Snapshot: Clone());
			}
			_plans.Clear();
			_anchorDone = 0;
			_anchorTotal = list.Count;
			_snap = new EgpuSearchSnapshot
			{
				Running = true,
				Stage = "准备中",
				Detail = "锚点 " + string.Join("/", list) + " mV",
				Percent = 0.0,
				Result = "running"
			};
		}
		string text3 = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "egpu-worker-request.json");
		try
		{
			Directory.CreateDirectory(Path.GetDirectoryName(text3) ?? throw new IOException("Missing path component."));
			File.WriteAllText(text3, BuildRequestJson(preset2, marginMhz, list), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		}
		catch (Exception ex)
		{
			Fail(ex.Message);
			return (Ok: false, Message: "写入搜索请求失败：" + ex.Message, Snapshot: Snapshot);
		}
		ProcessStartInfo startInfo = new ProcessStartInfo
		{
			FileName = text,
			Arguments = "--worker \"" + text3 + "\"",
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardInput = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8,
			WorkingDirectory = (Path.GetDirectoryName(text) ?? Environment.CurrentDirectory)
		};
		Process proc;
		try
		{
			proc = Process.Start(startInfo) ?? throw new InvalidOperationException("进程启动失败");
		}
		catch (Exception ex2)
		{
			Fail(ex2.Message);
			return (Ok: false, Message: "启动搜索失败：" + ex2.Message, Snapshot: Snapshot);
		}
		lock (_sync)
		{
			_proc = proc;
		}
		Task.Run(() => PumpAsync(proc, this));
		return (Ok: true, Message: string.Empty, Snapshot: Snapshot);
	}

	public (bool Ok, string Message, EgpuSearchSnapshot Snapshot) Cancel()
	{
		Process? proc;
		lock (_sync)
		{
			proc = _proc;
			if (proc == null || !_snap.Running)
			{
				return (Ok: false, Message: "当前没有搜索在跑", Snapshot: Clone());
			}
			_snap.Stage = "正在停止";
		}
		Raise();
		try
		{
			if (!proc.HasExited)
			{
				try
				{
					proc.StandardInput.WriteLine("cancel");
					proc.StandardInput.Flush();
				}
				catch
				{
				}
				if (!proc.WaitForExit(8000))
				{
					proc.Kill(entireProcessTree: true);
				}
			}
		}
		catch
		{
		}
		return (Ok: true, Message: string.Empty, Snapshot: Snapshot);
	}

	private void Fail(string detail)
	{
		lock (_sync)
		{
			_snap.Running = false;
			_snap.Result = "failed";
			_snap.Detail = detail;
			_snap.Plans = _plans.ToList();
		}
		Raise();
	}

	private async Task PumpAsync(Process proc, EgpuSearchService self)
	{
		string? finishedSession = null;
		try
		{
			while (true)
			{
				string? text = await proc.StandardOutput.ReadLineAsync().ConfigureAwait(continueOnCapturedContext: false);
				if (text != null)
				{
					string? text2 = ParseEvent(text);
					if (text2 != null)
					{
						finishedSession = text2;
					}
					continue;
				}
				break;
			}
		}
		catch
		{
		}
		int num;
		try
		{
			await proc.WaitForExitAsync().ConfigureAwait(continueOnCapturedContext: false);
			num = proc.ExitCode;
		}
		catch
		{
			num = -1;
		}
		string text3 = finishedSession ?? Snapshot.SessionId;
		List<EgpuProposal> list = ((text3.Length > 0) ? ReadProposals(text3) : new List<EgpuProposal>());
		lock (_sync)
		{
			_snap.Running = false;
			_proc = null;
			_plans.Clear();
            if (num == 0 && _snap.Result == "running")
                _plans.AddRange(list.Where(p=>p.Validated));
			if (_snap.Result == "running")
			{
				EgpuSearchSnapshot snap = _snap;
				snap.Result = num switch
				{
					0 => (_plans.Count <= 0) ? "failed" : "completed", 
					130 => "cancelled", 
					_ => "failed",
				};
				if (_snap.Result == "failed" && string.IsNullOrEmpty(_snap.Detail))
				{
					_snap.Detail = ((num == 3) ? "搜索进程收到无效请求，已退出" : $"搜索进程退出码 {num}");
				}
			}
			if (_snap.Result == "completed")
			{
				_snap.Percent = 100.0;
				_snap.Stage = "完成";
			}
			if (!string.IsNullOrEmpty(text3))
			{
				_snap.SessionId = text3;
			}
			_snap.Plans = _plans.ToList();
		}
		Raise();
		EgpuSearchSnapshot snapshot = Snapshot;
		if (snapshot.Result == "completed" && snapshot.Plans.Count > 0)
		{
			try
			{
				OnCompleted?.Invoke(snapshot);
			}
			catch
			{
			}
		}
	}

	private string? ParseEvent(string raw)
	{
		string text = raw.Trim();
		if (text.Length == 0 || text[0] != '{')
		{
			return null;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(text);
			JsonElement rootElement = jsonDocument.RootElement;
			JsonElement value;
			string text2 = (rootElement.TryGetProperty("$type", out value) ? (value.GetString() ?? string.Empty) : string.Empty);
			if (text2 != null)
			{
				switch (text2.Length)
				{
				case 5:
				{
					if (!(text2 == "phase") || !rootElement.TryGetProperty("Phase", out var value5))
					{
						break;
					}
					string text6 = PhaseName(value5);
					lock (_sync)
					{
						_snap.Stage = DescribePhase(text6);
						if (PhasePercent.TryGetValue(text6, out var value6) && value6 > _snap.Percent)
						{
							_snap.Percent = value6;
						}
					}
					Raise();
					break;
				}
				case 11:
				{
					if (!(text2 == "testStarted") || !rootElement.TryGetProperty("FrequencyKhz", out var value7))
					{
						break;
					}
					double num = value7.GetDouble() / 1000.0;
					lock (_sync)
					{
						if (num > 0.0)
						{
							_snap.AnchorMhz = num;
						}
					}
					Raise();
					break;
				}
				case 6:
				{
					if (text2 == "anchor" && rootElement.TryGetProperty("Result", out var value9))
					{
						ApplyAnchor(value9);
					}
					break;
				}
				case 9:
				{
					if (text2 == "telemetry" && rootElement.TryGetProperty("Telemetry", out var value8))
					{
						ApplyTelemetry(value8);
					}
					break;
				}
				case 3:
				{
					if (text2 == "eta" && rootElement.TryGetProperty("Remaining", out var value10) && value10.ValueKind == JsonValueKind.String && TimeSpan.TryParse(value10.GetString(), CultureInfo.InvariantCulture, out var result))
					{
						lock (_sync)
						{
							_snap.Detail = "预计还需 " + FormatRemaining(result);
						}
						Raise();
					}
					break;
				}
				case 7:
				{
					if (!(text2 == "warning"))
					{
						break;
					}
					JsonElement value3;
					string kind = (rootElement.TryGetProperty("Kind", out value3) ? value3.ToString() : string.Empty);
					JsonElement value4;
					string text4 = ((rootElement.TryGetProperty("Detail", out value4) && value4.ValueKind == JsonValueKind.String) ? (value4.GetString() ?? string.Empty) : string.Empty);
					string text5 = DescribeWarning(kind);
					if (text5.Length > 0)
					{
						lock (_sync)
						{
							_snap.Detail = ((text4.Length > 0) ? (text5 + " · " + text4) : text5);
						}
						Raise();
					}
					break;
				}
				case 8:
				{
					if (!(text2 == "finished"))
					{
						break;
					}
					JsonElement value2;
					string text3 = (rootElement.TryGetProperty("SessionId", out value2) ? (value2.GetString() ?? string.Empty) : string.Empty);
					lock (_sync)
					{
						if (text3.Length > 0)
						{
							_snap.SessionId = text3;
						}
					}
					Raise();
					return text3;
				}
				case 4:
				case 10:
					break;
				}
			}
		}
		catch (JsonException)
		{
		}
		catch (InvalidOperationException)
		{
		}
		return null;
	}

	private void ApplyAnchor(JsonElement res)
	{
		int num = 0;
		if (res.TryGetProperty("VoltageUv", out var value) && value.ValueKind == JsonValueKind.Number)
		{
			num = (int)Math.Round(value.GetDouble() / 1000.0);
		}
		double value2 = 0.0;
		if (res.TryGetProperty("RecommendedKhz", out var value3) && value3.ValueKind == JsonValueKind.Number)
		{
			value2 = value3.GetDouble() / 1000.0;
		}
		double num2 = 0.0;
		if (res.TryGetProperty("MaxStableKhz", out var value4) && value4.ValueKind == JsonValueKind.Number)
		{
			num2 = value4.GetDouble() / 1000.0;
		}
		double num3 = 0.0;
		if (res.TryGetProperty("AvgPowerW", out var value5) && value5.ValueKind == JsonValueKind.Number)
		{
			num3 = value5.GetDouble();
		}
		int? tempC = null;
		if (res.TryGetProperty("AvgTemperatureC", out var value6) && value6.ValueKind == JsonValueKind.Number)
		{
			tempC = (int)Math.Round(value6.GetDouble());
		}
		lock (_sync)
		{
			_anchorDone++;
			double num4 = ((_anchorTotal > 0) ? Math.Min(1.0, (double)_anchorDone / (double)_anchorTotal) : 0.0);
			double num5 = 20.0 + num4 * 62.0;
			if (num5 > _snap.Percent)
			{
				_snap.Percent = num5;
			}
			if (num > 0)
			{
				_snap.AnchorMv = num;
			}
			if (num2 > 0.0)
			{
				_snap.AnchorMhz = num2;
			}
			if (num3 > 0.0)
			{
				_snap.PowerW = num3;
			}
			if (tempC.HasValue)
			{
				_snap.TempC = tempC;
			}
			_snap.Detail = $"{num} mV · 稳定 {num2:0} MHz · 建议 {value2:0} MHz · {num3:0} W";
		}
		Raise();
	}

	private void ApplyTelemetry(JsonElement tel)
	{
		int? tempC = null;
		string[] array = new string[3] { "TemperatureC", "Temperature", "TempC" };
		foreach (string propertyName in array)
		{
			if (tel.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number)
			{
				double @double = value.GetDouble();
				if (@double > 0.0 && @double < 130.0)
				{
					tempC = (int)Math.Round(@double);
					break;
				}
			}
		}
		if (tempC.HasValue)
		{
			UpdateTemperature(tempC);
		}
	}

	private static List<EgpuProposal> ReadProposals(string sessionId)
	{
		List<EgpuProposal> list = new List<EgpuProposal>();
		try
		{
			string path = Path.Combine(ResolveSessionsDirectory(), sessionId + ".json");
			if (!File.Exists(path))
			{
				return list;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(path));
			if (!jsonDocument.RootElement.TryGetProperty("Proposals", out var value) || value.ValueKind != JsonValueKind.Array)
			{
				return list;
			}
			foreach (JsonElement item in value.EnumerateArray())
			{
				EgpuProposal egpuProposal = new EgpuProposal
				{
					SessionId = sessionId
				};
				if (item.TryGetProperty("Kind", out var value2))
				{
					egpuProposal.Proposal = value2.GetString() ?? string.Empty;
				}
				if (item.TryGetProperty("Validated", out var value3))
				{
					egpuProposal.Validated = value3.ValueKind == JsonValueKind.True;
				}
				if (item.TryGetProperty("ExpectedPowerW", out var value4) && value4.ValueKind == JsonValueKind.Number)
				{
					egpuProposal.PowerW = value4.GetDouble();
				}
				if (item.TryGetProperty("ExpectedRelativePerformance", out var value5) && value5.ValueKind == JsonValueKind.Number)
				{
					egpuProposal.PerfPercent = value5.GetDouble() * 100.0;
				}
				if (item.TryGetProperty("CapAnchor", out var value6) && value6.ValueKind == JsonValueKind.Object)
				{
					if (value6.TryGetProperty("VoltageUv", out var value7) && value7.ValueKind == JsonValueKind.Number)
					{
						egpuProposal.CapMv = (int)Math.Round(value7.GetDouble() / 1000.0);
					}
					if (value6.TryGetProperty("RecommendedKhz", out var value8) && value8.ValueKind == JsonValueKind.Number)
					{
						egpuProposal.CapMhz = value8.GetDouble() / 1000.0;
					}
				}
				if (egpuProposal.Proposal.Length > 0)
				{
					list.Add(egpuProposal);
				}
			}
		}
		catch
		{
		}
		return list;
	}

	private static List<int> NormalizeAnchors(IReadOnlyList<int>? anchors, string preset)
	{
		IEnumerable<int> source;
		if (anchors != null && anchors.Count > 0)
		{
			source = anchors;
		}
		else
		{
			IEnumerable<int> enumerable2;
			if (!(preset == "thorough"))
			{
				IEnumerable<int> enumerable = ((preset == "standard") ? new int[7] { 850, 875, 900, 925, 950, 1000, 1050 } : new int[4] { 850, 900, 950, 1000 });
				enumerable2 = enumerable;
			}
			else
			{
				enumerable2 = from i in Enumerable.Range(0, 11)
					select 850 + 25 * i;
			}
			source = enumerable2;
		}
		return (from mv in (from mv in source
				select (int)(Math.Round((double)mv / 5.0) * 5.0) into mv
				where mv >= 600 && mv <= 1250
				select mv).Distinct()
			orderby mv
			select mv).Take(16).ToList();
	}

	private static string BuildRequestJson(string preset, int marginMhz, IReadOnlyList<int> anchors)
	{
		(int, int, int, int, int) obj = ((preset == "thorough") ? (45, 20, 20, 120, 600) : ((!(preset == "standard")) ? (20, 10, 6, 20, 90) : (30, 15, 10, 45, 180)));
		int item = obj.Item1;
		int item2 = obj.Item2;
		int item3 = obj.Item3;
		int item4 = obj.Item4;
		int item5 = obj.Item5;
		string value = string.Join(",", anchors.Select((int a) => a.ToString(CultureInfo.InvariantCulture)));
		string value2 = Math.Clamp(marginMhz, 0, 200).ToString(CultureInfo.InvariantCulture);
		StringBuilder stringBuilder = new StringBuilder(512);
		stringBuilder.Append("{\"Settings\":{");
		stringBuilder.Append("\"AnchorVoltagesMv\":[").Append(value).Append("],");
		stringBuilder.Append("\"WarmupDuration\":\"").Append(Ts(item)).Append("\",");
		stringBuilder.Append("\"ReferenceDuration\":\"").Append(Ts(item2)).Append("\",");
		stringBuilder.Append("\"SearchTestDuration\":\"").Append(Ts(item3)).Append("\",");
		stringBuilder.Append("\"ConfirmTestDuration\":\"").Append(Ts(item4)).Append("\",");
		stringBuilder.Append("\"ValidationDuration\":\"").Append(Ts(item5)).Append("\",");
		stringBuilder.Append("\"StepMhz\":15,\"GallopStepMhz\":30,");
		stringBuilder.Append("\"SafetyMarginMhz\":").Append(value2).Append(',');
		stringBuilder.Append("\"MaxOffsetMhz\":600,\"ThermalDerateAllowanceMhz\":150,\"ColdConfirm\":true");
		stringBuilder.Append("},\"ResumeSessionId\":null}");
		return stringBuilder.ToString();
	}

	private static string Ts(int seconds)
	{
		return TimeSpan.FromSeconds(seconds).ToString();
	}

	private static string PhaseName(JsonElement phaseEl)
	{
		if (phaseEl.ValueKind == JsonValueKind.String)
		{
			return phaseEl.GetString() ?? string.Empty;
		}
		if (phaseEl.ValueKind == JsonValueKind.Number && phaseEl.TryGetInt32(out var value))
		{
			return value switch
			{
				0 => "Preparing", 
				1 => "Calibrating", 
				2 => "WarmingUp", 
				3 => "MeasuringReferences", 
				4 => "SearchingAnchors", 
				5 => "BuildingProposals", 
				6 => "Validating", 
				7 => "Restoring", 
				8 => "Finished", 
				_ => string.Empty, 
			};
		}
		return string.Empty;
	}

	private static string DescribePhase(string phase)
	{
		return phase switch
		{
			"Preparing" => "准备中", 
			"Calibrating" => "校准负载", 
			"WarmingUp" => "预热显卡", 
			"MeasuringReferences" => "测原厂基准", 
			"SearchingAnchors" => "逐电压点搜索", 
			"BuildingProposals" => "生成方案", 
			"Validating" => "复测验证", 
			"Restoring" => "还原原厂曲线", 
			"Finished" => "完成", 
			_ => phase, 
		};
	}

	private static string DescribeWarning(string kind)
	{
		return kind switch
		{
			"DeviceLost" => "显卡掉线，正在重连", 
			"IntensityReduced" => "负载强度已下调", 
			"AnchorLimited" => "该电压点可测范围有限", 
			"AnchorSkipped" => "该电压点被跳过", 
			"AnchorUnconfirmed" => "该电压点复测未通过，已跳过", 
			"CurrentCurveUnstable" => "你当前用的曲线本身就不稳", 
			"MarginIncreased" => "验证失败，已自动提高安全裕量", 
			"ValidationFailed" => "方案验证未通过", 
			"RestoreFailed" => "还原原厂曲线失败", 
			"ResumedFromSession" => "从上次中断处继续", 
			"TelemetryLost" => "读数丢失，正在重连后重测", 
			"WorkerRestarted" => "搜索进程重启，继续跑", 
			"CoolingDown" => "等待显卡降温后复测", 
			_ => string.Empty, 
		};
	}

	private static string FormatRemaining(TimeSpan span)
	{
		if (span.TotalMinutes >= 1.0)
		{
			return $"{Math.Round(span.TotalMinutes)} 分钟";
		}
		return $"{Math.Max(1, (int)Math.Round(span.TotalSeconds))} 秒";
	}

	private void Raise()
	{
		EgpuSearchSnapshot obj;
		lock (_sync)
		{
			obj = Clone();
		}
		try
		{
			_onUpdate?.Invoke(obj);
		}
		catch
		{
		}
	}

	private EgpuSearchSnapshot Clone()
	{
		return new EgpuSearchSnapshot
		{
			Running = _snap.Running,
			Stage = _snap.Stage,
			Detail = _snap.Detail,
			Percent = _snap.Percent,
			AnchorMv = _snap.AnchorMv,
			AnchorMhz = _snap.AnchorMhz,
			PowerW = _snap.PowerW,
			TempC = _snap.TempC,
			SessionId = _snap.SessionId,
			Result = _snap.Result,
			Plans = _plans.Select((EgpuProposal p) => new EgpuProposal
			{
				Proposal = p.Proposal,
				CapMv = p.CapMv,
				CapMhz = p.CapMhz,
				PowerW = p.PowerW,
				PerfPercent = p.PerfPercent,
				Validated = p.Validated,
				SessionId = p.SessionId
			}).ToList()
		};
	}

	public void Dispose()
	{
		Process? proc;
		lock (_sync)
		{
			proc = _proc;
			_proc = null;
			_snap.Running = false;
		}
		try
		{
			if (proc != null && !proc.HasExited)
			{
				proc.Kill(entireProcessTree: true);
			}
		}
		catch
		{
		}
	}
}
