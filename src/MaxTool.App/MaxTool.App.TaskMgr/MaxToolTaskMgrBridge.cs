using System;
using System.Collections.Generic;
using System.Linq;
using MaxTool.App.Native;
using MaxTool.TaskMgr.Core.Models;
using MaxTool.TaskMgr.Core.Services;

namespace MaxTool.App.TaskMgr;

public sealed record TaskMgrHostAppearance(string Theme, string Style, bool IsLight, string Language, int FontScalePercent = 100, int CardOpacityPercent = 72);

/// <summary>
/// 将内置任务管理器桥接至 MaxTool 主程序的实时帧率、双卡温度/功耗/频率、磁盘温度、共享 CPU/网速采样、60 秒历史曲线与外观联动。
/// </summary>
public sealed class MaxToolTaskMgrBridge : ITaskMgrHostBridge
{
	private readonly Func<double?>? _fpsProvider;
	private readonly Func<SystemControlState?>? _systemStateProvider;
	private readonly SystemControlService? _systemController;
	private readonly Action<string, string, bool>? _onRuleChanged;

	public MaxToolTaskMgrBridge(Func<double?>? fpsProvider = null)
	{
		_fpsProvider = fpsProvider;
	}

	public MaxToolTaskMgrBridge(Func<SystemControlState?>? systemStateProvider, Action<string, string, bool>? onRuleChanged = null, SystemControlService? systemController = null)
	{
		_systemStateProvider = systemStateProvider;
		_onRuleChanged = onRuleChanged;
		_systemController = systemController;
	}

	public (double TotalPercent, double[] CorePercents)? TryReadSharedCpuSample()
	{
		try
		{
			return SharedCpuPerfSampler.Shared.Sample();
		}
		catch
		{
			return null;
		}
	}

	public (double SendMbps, double RecvMbps)? TryReadSharedNetSpeed()
	{
		try
		{
			var sys = FreshSystemState();
			if (sys == null || sys.SampleCapturedUnixMs <= 0) return null;
			long ageMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - sys.SampleCapturedUnixMs;
			if (ageMs < 0 || ageMs > 3000) return null;
			double sendMbps = sys.NetUpBytesPerSec * 8.0 / 1_000_000.0;
			double recvMbps = sys.NetDownBytesPerSec * 8.0 / 1_000_000.0;
			return (sendMbps, recvMbps);
		}
		catch
		{
			return null;
		}
	}

	public IReadOnlyList<HistoryPointDto>? GetSeedHistory()
	{
		try
		{
			if (_systemController == null) return null;
			var (cpu, mem, igpu, egpu, fps) = _systemController.GetTaskMgrSeedHistory();
			int count = Math.Max(cpu.Length, Math.Max(mem.Length, Math.Max(igpu.Length, egpu.Length)));
			if (count == 0) return null;
			count = Math.Min(60, count);
			var list = new List<HistoryPointDto>(count);
			long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
			for (int i = 0; i < count; i++)
			{
				int cpuVal = PickTail(cpu, count, i);
				int memVal = PickTail(mem, count, i);
				int igpuVal = PickTail(igpu, count, i);
				int egpuVal = PickTail(egpu, count, i);
				int fpsVal = PickTail(fps, count, i);
				long ts = nowMs - (count - 1 - i) * 1000L;
				list.Add(new HistoryPointDto
				{
					TimestampMs = ts,
					TimeLabel = DateTimeOffset.FromUnixTimeMilliseconds(ts).ToLocalTime().ToString("HH:mm:ss"),
					CpuPercent = cpuVal,
					MemoryPercent = memVal,
					GpuPercents = egpu.Length > 0 ? new double[] { egpuVal, igpuVal } : new double[] { igpuVal },
					Fps = fpsVal > 0 ? fpsVal : null
				});
			}
			return list;
		}
		catch
		{
			return null;
		}
	}

	private static int PickTail(int[] arr, int count, int index)
	{
		if (arr == null || arr.Length == 0) return 0;
		int offset = arr.Length - count + index;
		return offset >= 0 && offset < arr.Length ? arr[offset] : 0;
	}

	private SystemControlState? FreshSystemState()
    {
        var state = _systemStateProvider?.Invoke();
        if(state==null || state.SampleCapturedUnixMs<=0) return null;
        long age = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-state.SampleCapturedUnixMs;
        return age is >=0 and <=3000 ? state : null;
    }

    public double? GetCurrentFps()
	{
		try
		{
			var sys = FreshSystemState();
			if (sys != null)
			{
				int fps = sys.ScreenOutputFps > 0 ? sys.ScreenOutputFps : sys.CurrentFps;
				return fps > 0 ? fps : null;
			}
			return _fpsProvider?.Invoke();
		}
		catch
		{
			return null;
		}
	}

	public void EnrichGpuTelemetry(GpuAdapterInfo gpu)
	{
		if (gpu == null || gpu.IsVirtual) return;
		try
		{
			// Never copy the selected OSD GPU's values (or an old primary cache) onto every physical dGPU.
			if (gpu.VendorId == 0x10DE || string.Equals(gpu.Kind, "独显", StringComparison.Ordinal))
			{
				if (gpu.VendorId != 0x10DE || gpu.LuidKey == 0 || gpu.ExtraLuidKeys.Any(x => x != gpu.LuidKey)) return;
				var observed = _systemController?.ReadTaskMgrDgpuTelemetry(gpu.LuidKey, gpu.NvidiaPhysicalLuids);
				if (observed == null || observed.AdapterLuid != gpu.LuidKey || !DgpuTelemetryContract.IsFresh(observed.CapturedTickMs, Environment.TickCount64, observed.TopologyRevision, NvidiaDriverControl.Revision)) return;
				if (observed.TemperatureC.HasValue) gpu.TemperatureC = observed.TemperatureC.Value;
				if (observed.PowerWatts.HasValue) gpu.PowerWatts = observed.PowerWatts.Value;
				if (observed.CoreClockMhz.HasValue) gpu.CoreClockMhz = observed.CoreClockMhz.Value;
				if (observed.MemClockMhz.HasValue) gpu.MemClockMhz = observed.MemClockMhz.Value;
				return;
			}
			var sys = FreshSystemState();
			if (sys == null) return;

			if (string.Equals(gpu.Kind, "核显", StringComparison.Ordinal))
			{
				if (sys.IgpuTempC > 0) gpu.TemperatureC = sys.IgpuTempC;
				else if (sys.IgpuSocTempC > 0) gpu.TemperatureC = sys.IgpuSocTempC;
				if (sys.IgpuPowerWatts > 0) gpu.PowerWatts = Math.Round(sys.IgpuPowerWatts, 1);
				if (sys.IgpuClockMhz > 0) gpu.CoreClockMhz = sys.IgpuClockMhz;
				if (sys.IgpuMemClockMhz > 0) gpu.MemClockMhz = sys.IgpuMemClockMhz;
				return;
			}

			if (!IsMatchingGpu(sys, gpu)) return;
			if (sys.GpuTempValid && sys.GpuTempC > 0) gpu.TemperatureC = sys.GpuTempC;
			if (sys.GpuPowerMeasured && sys.GpuPowerMeasuredWatts > 0) gpu.PowerWatts = Math.Round(sys.GpuPowerMeasuredWatts, 1);
			else if (sys.GpuPowerEstimateReady && sys.GpuPowerEstimateWatts > 0) gpu.PowerWatts = Math.Round(sys.GpuPowerEstimateWatts, 1);
		}
		catch
		{
		}
	}

	public void EnrichHardwareSnapshot(HardwareSnapshotDto snapshot)
	{
		if (snapshot == null) return;
		try
		{
			var sys = FreshSystemState();
			if (sys == null) return;

			if (sys.CpuClockMhz > 0)
			{
				snapshot.CpuCurrentSpeedGhz = Math.Round(sys.CpuClockMhz / 1000.0, 2);
			}
			if (sys.CpuTempC > 0)
			{
				snapshot.CpuTempC = sys.CpuTempC;
			}
			if (sys.CpuPowerEstimateReady && sys.CpuPowerEstimateWatts > 0)
			{
				snapshot.CpuPowerWatts = Math.Round(sys.CpuPowerEstimateWatts, 1);
			}
			if (sys.ApuPowerValid && sys.ApuPowerWatts > 0)
			{
				snapshot.ApuPowerWatts = sys.ApuPowerWatts;
			}
			if (sys.SystemDrawWatts > 0)
			{
				snapshot.SystemDrawWatts = Math.Round(sys.SystemDrawWatts, 1);
			}
			if (sys.DiskTempC.HasValue && sys.DiskTempC.Value > 0)
			{
				snapshot.DiskTempC = Math.Round(sys.DiskTempC.Value, 0);
				if (snapshot.Disks.Count == 1)
				{
					snapshot.Disks[0].TemperatureC = snapshot.DiskTempC;
				}
			}
		}
		catch
		{
		}
	}

	public void OnRuleChanged(string exeName, string rule, bool ecoMode)
	{
		try
		{
			_onRuleChanged?.Invoke(exeName, rule, ecoMode);
		}
		catch
		{
		}
	}

	private static bool IsMatchingGpu(SystemControlState sys, GpuAdapterInfo gpu)
	{
		string active = (sys.GpuSourceActive ?? string.Empty).Trim().ToLowerInvariant();
		if (active == "dgpu" && string.Equals(gpu.Kind, "独显", StringComparison.Ordinal)) return true;
		if (active == "igpu" && string.Equals(gpu.Kind, "核显", StringComparison.Ordinal)) return true;

		string sysName = (sys.GpuName ?? string.Empty).ToLowerInvariant();
		string gpuName = (gpu.Name ?? string.Empty).ToLowerInvariant();
		if (sysName.Length == 0 || gpuName.Length == 0) return false;
		if (sysName.Contains(gpuName, StringComparison.Ordinal) || gpuName.Contains(sysName, StringComparison.Ordinal)) return true;

		string[] tokens = { "5070", "5080", "5090", "4090", "4080", "4070", "4060", "8060", "890m", "880m", "780m", "680m", "nvidia", "radeon", "intel" };
		foreach (string t in tokens)
		{
			if (sysName.Contains(t, StringComparison.Ordinal) && gpuName.Contains(t, StringComparison.Ordinal)) return true;
		}
		return false;
	}
}
