using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using MaxTool.Core.Models;

namespace MaxTool.App.Services;

/// <summary>
/// 后台低开销维护近 15 分钟（450 帧 × 2s）资源波峰与高占用进程快照。
/// 不拉起任务管理器窗口，仅在导出诊断包或 AI 接口查询时生成报告。
/// </summary>
public sealed class RecentSpikeRecorder
{
	private sealed record SampleFrame(
		DateTimeOffset Time,
		int CpuUsage,
		int GpuUsage,
		int CpuTempC,
		int GpuTempC,
		int MemPercent,
		int Fps,
		double SystemWatts,
		bool HasGame);

	private sealed record SpikeEntry(
		DateTimeOffset Time,
		string Reason,
		int CpuUsage,
		int GpuUsage,
		int CpuTempC,
		int GpuTempC,
		int MemPercent,
		int Fps,
		double SystemWatts,
		string[] TopProcesses);

	private const int MaxFrames = 450; // 15 分钟 @ 2s
	private const int MaxSpikes = 40;
	private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(2);
	private static readonly TimeSpan SpikeCooldown = TimeSpan.FromSeconds(10);

	private readonly object _gate = new object();
	private readonly Queue<SampleFrame> _frames = new Queue<SampleFrame>(MaxFrames + 2);
	private readonly Queue<SpikeEntry> _spikes = new Queue<SpikeEntry>(MaxSpikes + 2);
	private DateTimeOffset _lastSampleAt = DateTimeOffset.MinValue;
	private DateTimeOffset _lastSpikeAt = DateTimeOffset.MinValue;
	private int _lastGameFps;

	public void Observe(
		int cpuUsage,
		int gpuUsage,
		int cpuTempC,
		int gpuTempC,
		int memPercent,
		int fps,
		double systemWatts,
		bool hasGame)
	{
		DateTimeOffset now = DateTimeOffset.Now;
		bool needCaptureTop = false;
		string? spikeReason = null;

		lock (_gate)
		{
			if (now - _lastSampleAt < SampleInterval)
			{
				return;
			}
			_lastSampleAt = now;

			var frame = new SampleFrame(
				now,
				Math.Clamp(cpuUsage, 0, 100),
				Math.Clamp(gpuUsage, 0, 100),
				Math.Max(0, cpuTempC),
				Math.Max(0, gpuTempC),
				Math.Clamp(memPercent, 0, 100),
				Math.Max(0, fps),
				Math.Max(0, Math.Round(systemWatts, 1)),
				hasGame);
			_frames.Enqueue(frame);
			while (_frames.Count > MaxFrames)
			{
				_frames.Dequeue();
			}

			if (now - _lastSpikeAt >= SpikeCooldown)
			{
				List<string> reasons = new List<string>(3);
				if (frame.CpuUsage >= 88) reasons.Add($"CPU高占用({frame.CpuUsage}%)");
				if (frame.GpuUsage >= 95) reasons.Add($"GPU满载({frame.GpuUsage}%)");
				if (frame.CpuTempC >= 90) reasons.Add($"CPU高温({frame.CpuTempC}°C)");
				if (frame.GpuTempC >= 90) reasons.Add($"GPU高温({frame.GpuTempC}°C)");
				if (frame.MemPercent >= 90) reasons.Add($"内存吃紧({frame.MemPercent}%)");
				if (hasGame && frame.GpuUsage >= 20 && _lastGameFps >= 40 && frame.Fps > 0 && frame.Fps <= _lastGameFps * 0.6)
				{
					reasons.Add($"帧率骤降({_lastGameFps}→{frame.Fps}FPS)");
				}
				if (reasons.Count > 0)
				{
					spikeReason = string.Join(" / ", reasons);
					_lastSpikeAt = now;
					needCaptureTop = true;
				}
			}

			_lastGameFps = (hasGame && frame.Fps > 0) ? frame.Fps : 0;
		}

		if (needCaptureTop && spikeReason != null)
		{
			string[] top = CaptureTopProcessesLight(5);
			lock (_gate)
			{
				_spikes.Enqueue(new SpikeEntry(
					now,
					spikeReason,
					Math.Clamp(cpuUsage, 0, 100),
					Math.Clamp(gpuUsage, 0, 100),
					Math.Max(0, cpuTempC),
					Math.Max(0, gpuTempC),
					Math.Clamp(memPercent, 0, 100),
					Math.Max(0, fps),
					Math.Max(0, Math.Round(systemWatts, 1)),
					top));
				while (_spikes.Count > MaxSpikes)
				{
					_spikes.Dequeue();
				}
			}
		}
	}

	public object BuildJsonDto(string? taskMgrSpikesJson = null)
	{
		SampleFrame[] frames;
		SpikeEntry[] spikes;
		lock (_gate)
		{
			var end = DateTimeOffset.Now;
            var start = end.AddMinutes(-15);
            frames = _frames.Where(x=>x.Time>=start && x.Time<=end).ToArray();
            spikes = _spikes.Where(x=>x.Time>=start && x.Time<=end).ToArray();
		}
		int maxCpu = frames.Length > 0 ? frames.Max(f => f.CpuUsage) : 0;
		int avgCpu = frames.Length > 0 ? (int)Math.Round(frames.Average(f => f.CpuUsage)) : 0;
		int maxGpu = frames.Length > 0 ? frames.Max(f => f.GpuUsage) : 0;
		int maxCpuTemp = frames.Length > 0 ? frames.Max(f => f.CpuTempC) : 0;
		int maxGpuTemp = frames.Length > 0 ? frames.Max(f => f.GpuTempC) : 0;
		int maxMem = frames.Length > 0 ? frames.Max(f => f.MemPercent) : 0;
		return new
		{
			windowMinutes = 15,
			sampleCount = frames.Length,
			summary = new
			{
				cpuPeakPct = maxCpu,
				cpuAvgPct = avgCpu,
				gpuPeakPct = maxGpu,
				cpuTempPeakC = maxCpuTemp,
				gpuTempPeakC = maxGpuTemp,
				memPeakPct = maxMem,
				spikeCount = spikes.Length
			},
			spikes = spikes.Reverse().Take(25).Select(s => new
			{
				time = s.Time.ToString("yyyy-MM-dd HH:mm:ss"),
				reason = s.Reason,
				cpu = s.CpuUsage,
				gpu = s.GpuUsage,
				cpuTempC = s.CpuTempC,
				gpuTempC = s.GpuTempC,
				memPct = s.MemPercent,
				fps = s.Fps,
				sysWatts = s.SystemWatts,
				topProcesses = s.TopProcesses
			}).ToArray(),
			taskMgrSpikes = TryParseRawJsonElement(taskMgrSpikesJson)
		};
	}

	public string BuildDiagnosticReportText(string? taskMgrSpikesJson = null)
	{
		SampleFrame[] frames;
		SpikeEntry[] spikes;
		lock (_gate)
		{
			var end = DateTimeOffset.Now;
            var start = end.AddMinutes(-15);
            frames = _frames.Where(x=>x.Time>=start && x.Time<=end).ToArray();
            spikes = _spikes.Where(x=>x.Time>=start && x.Time<=end).ToArray();
		}
		StringBuilder sb = new StringBuilder(1024);
		sb.AppendLine("=== MaxTool 近 15 分钟卡顿现场快照 ===");
		sb.AppendLine($"生成时间: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
		sb.AppendLine($"采样帧数: {frames.Length}（每 2 秒 1 帧，上限 450 帧 / 15 分钟）");
		if (frames.Length > 0)
		{
			sb.AppendLine($"CPU 占用: 均值 {(int)Math.Round(frames.Average(f => f.CpuUsage))}% | 峰值 {frames.Max(f => f.CpuUsage)}%");
			sb.AppendLine($"GPU 占用: 均值 {(int)Math.Round(frames.Average(f => f.GpuUsage))}% | 峰值 {frames.Max(f => f.GpuUsage)}%");
			sb.AppendLine($"CPU/GPU 最高温度: {frames.Max(f => f.CpuTempC)}°C / {frames.Max(f => f.GpuTempC)}°C");
			sb.AppendLine($"内存最高占用: {frames.Max(f => f.MemPercent)}%");
			int[] validFps = frames.Where(f => f.Fps > 0).Select(f => f.Fps).ToArray();
			if (validFps.Length > 0)
			{
				sb.AppendLine($"帧率范围: 最低 {validFps.Min()} FPS | 最高 {validFps.Max()} FPS");
			}
		}
		else
		{
			sb.AppendLine("（刚启动，暂无足够历史采样帧）");
		}
		sb.AppendLine();
		sb.AppendLine($"[1] 自动捕捉波峰事件（共 {spikes.Length} 条，按时间倒序）");
		if (spikes.Length == 0)
		{
			sb.AppendLine("  近 15 分钟未触发高负载/高温/帧率骤降阈值。");
		}
		else
		{
			foreach (SpikeEntry s in spikes.Reverse())
			{
				sb.AppendLine($"  - {s.Time:HH:mm:ss} | {s.Reason} | CPU {s.CpuUsage}%({s.CpuTempC}°C) GPU {s.GpuUsage}%({s.GpuTempC}°C) MEM {s.MemPercent}% FPS {s.Fps} {s.SystemWatts:F1}W");
				if (s.TopProcesses.Length > 0)
				{
					sb.AppendLine("      高内存进程: " + string.Join(", ", s.TopProcesses));
				}
			}
		}
		sb.AppendLine();
		string[] curTop = CaptureTopProcessesLight(8);
		sb.AppendLine("[2] 当前时刻高内存进程快照（仅进程名/PID/工作集，已脱敏路径）");
		if (curTop.Length == 0)
		{
			sb.AppendLine("  （未采样到）");
		}
		else
		{
			foreach (string line in curTop)
			{
				sb.AppendLine("  - " + line);
			}
		}
		if (!string.IsNullOrWhiteSpace(taskMgrSpikesJson) && taskMgrSpikesJson.Trim().Length > 2)
		{
			sb.AppendLine();
			sb.AppendLine("[3] 任务管理器历史波峰记录");
			sb.AppendLine(taskMgrSpikesJson.Length > 8000 ? taskMgrSpikesJson.Substring(0, 8000) + "...(truncated)" : taskMgrSpikesJson);
		}
		return sb.ToString();
	}

	private static string[] CaptureTopProcessesLight(int count)
	{
		try
		{
			Process[] procs = Process.GetProcesses();
			var items = new List<(string Name, int Pid, long Mb)>(procs.Length);
			foreach (Process p in procs)
			{
				try
				{
					items.Add((p.ProcessName, p.Id, p.WorkingSet64 / (1024 * 1024)));
				}
				catch
				{
				}
				finally
				{
					p.Dispose();
				}
			}
			return items
				.OrderByDescending(x => x.Mb)
				.Take(Math.Clamp(count, 1, 15))
				.Select(x => $"{x.Name}(pid={x.Pid},{x.Mb}MB)")
				.ToArray();
		}
		catch
		{
			return Array.Empty<string>();
		}
	}

	private static object? TryParseRawJsonElement(string? raw)
	{
		if (string.IsNullOrWhiteSpace(raw)) return null;
		try
		{
			using JsonDocument doc = JsonDocument.Parse(raw);
			return doc.RootElement.Clone();
		}
		catch
		{
			return null;
		}
	}
}
