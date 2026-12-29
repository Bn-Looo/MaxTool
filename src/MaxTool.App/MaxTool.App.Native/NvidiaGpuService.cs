using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using MaxTool.Core.Services;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.App.Native;

public enum NvidiaComputeWorkloadState
{
    Unknown,
    Busy,
    Idle,
    Absent
}

public sealed record NvidiaComputeWorkloadStatus(NvidiaComputeWorkloadState State, string Reason, long DeviceRevision, long SampleTick);

public sealed class NvidiaGpuService
{
	private struct NvmlUtilization
	{
		public uint Gpu;

		public uint Memory;
	}

	private struct NvmlMemory
	{
		public ulong Total;

		public ulong Free;

		public ulong Used;
	}

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct NvmlPciInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)] public string BusIdLegacy;
        public uint Domain, Bus, Device, PciDeviceId, PciSubSystemId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string BusId;
    }

    [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int nvmlDeviceGetPciInfo_v3(nint device, ref NvmlPciInfo pci);

    private static bool TryReadVerifiedPciIdentity(nint device, out (uint Domain, uint Bus, uint Device, uint Function) identity)
    {
        identity = default;
        try
        {
            NvmlPciInfo info = new NvmlPciInfo { BusIdLegacy = string.Empty, BusId = string.Empty };
            if (nvmlDeviceGetPciInfo_v3(device, ref info) != NvmlSuccess ||
                !NvidiaExternalAttachment.TryParseBusId(info.BusId, out uint domain, out uint bus, out uint slot, out uint function) ||
                info.Domain != domain || info.Bus != bus || info.Device != slot) return false;
            identity = (domain, bus, slot, function);
            return true;
        }
        catch { return false; }
    }

    private static void PopulateVerifiedPciIdentity(nint device, NvidiaGpuSensors sensors)
    {
        if (!TryReadVerifiedPciIdentity(device, out var identity)) return;
        sensors.AdapterPciDomain = identity.Domain;
        sensors.AdapterPciBus = identity.Bus;
        sensors.AdapterPciDevice = identity.Device;
        sensors.AdapterPciFunction = identity.Function;
    }

    // PnP exposes PCI bus/address, NVML also exposes domain. Require a unique
    // one-to-one mapping by full available tuple; duplicate bus/slot/function
    // across PCI domains is ambiguous and cannot license a global DRS write.
    internal static bool CanProveAllNvidiaAdapters(bool complete, IReadOnlyList<NvidiaDriverControl.NvidiaDisplayTarget> pnpTargets, IReadOnlyList<(uint Domain, uint Bus, uint Device, uint Function)> nvmlTargets)
    {
        if (!complete || pnpTargets.Count == 0 || pnpTargets.Count != nvmlTargets.Count) return false;
        var expected = new HashSet<(uint Bus, uint Device, uint Function)>();
        foreach (var target in pnpTargets)
        {
            if (!target.DriverReady || target.HasProblem || !target.Bus.HasValue || !target.Address.HasValue || target.Bus.Value > 255u) return false;
            uint slot = target.Address.Value >> 16;
            uint function = target.Address.Value & 0xFFFFu;
            if (slot > 31u || function > 7u || !expected.Add((target.Bus.Value, slot, function))) return false;
        }
        var observed = new HashSet<(uint Bus, uint Device, uint Function)>();
        foreach (var device in nvmlTargets)
            if (device.Bus > 255u || device.Device > 31u || device.Function > 7u || !observed.Add((device.Bus, device.Device, device.Function))) return false;
        return expected.SetEquals(observed);
    }

	private const int NvmlSuccess = 0;

	private const int NvmlErrorInsufficientSize = 7;
	private const int NvmlErrorNotSupported = 3;

	private const int NvmlTemperatureGpu = 0;

	private const int NvmlClockGraphics = 0;

	private const int NvmlClockMem = 2;

	private readonly object _gate = new object();

	private readonly Dictionary<string, (double PowerW, long TickMs)> _lastValidPowerByKey = new Dictionary<string, (double, long)>(StringComparer.OrdinalIgnoreCase);

	internal static bool IsPlausiblePowerSample(double powerW, bool limitValid, double powerLimitW, bool usageValid, int gpuUsagePercent)
	{
		if (!double.IsFinite(powerW) || powerW < 0.0)
		{
			return false;
		}
		if (limitValid && powerLimitW >= 20.0 && powerW > powerLimitW * 1.35)
		{
			return false;
		}
		if (!limitValid && powerW > 700.0)
		{
			return false;
		}
		if (usageValid && gpuUsagePercent <= 2 && limitValid && powerLimitW >= 20.0 && powerW > Math.Max(45.0, powerLimitW * 0.60))
		{
			return false;
		}
		if (usageValid && gpuUsagePercent <= 2 && !limitValid && powerW > 90.0)
		{
			return false;
		}
		return true;
	}

	private NvidiaComputeWorkloadStatus? _workloadCache;

	private string _workloadCacheIdentity = string.Empty;

	private bool _nvmlInited;
    private bool _disposed;
    private long _lastResetRevision = -1L;

	private long _lastNvmlResetTick;

	private volatile bool _nvmlResetPending;

	private string _nvmlVersion = string.Empty;

	private string _nvmlError = string.Empty;

	private string _smiPath = string.Empty;

	private DateTime _lastProbeUtc = DateTime.MinValue;

	private GpuProbeResult _lastProbe = new GpuProbeResult();

	private static string SystemDir => Environment.GetFolderPath(Environment.SpecialFolder.System);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlInit_v2();

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlShutdown();

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlSystemGetDriverVersion(StringBuilder version, uint length);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlSystemGetNVMLVersion(StringBuilder version, uint length);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetCount_v2(out uint count);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetName(nint device, byte[] name, uint length);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetTemperature(nint device, int sensorType, out uint temp);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetUtilizationRates(nint device, ref NvmlUtilization utilization);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetClockInfo(nint device, int type, out uint clock);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetPowerUsage(nint device, out uint milliwatts);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetPowerManagementLimit(nint device, out uint milliwatts);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetPowerManagementLimitConstraints(nint device, out uint minLimit, out uint maxLimit);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceSetPowerManagementLimit(nint device, uint limit);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceSetGpuLockedClocks(nint device, uint minGpuClockMHz, uint maxGpuClockMHz);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceResetGpuLockedClocks(nint device);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetMaxClockInfo(nint device, int type, out uint clock);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetMemoryInfo(nint device, ref NvmlMemory memory);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetComputeRunningProcesses_v3(nint device, ref uint infoCount, nint infos);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetComputeRunningProcesses_v2(nint device, ref uint infoCount, nint infos);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetComputeRunningProcesses(nint device, ref uint infoCount, nint infos);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetGraphicsRunningProcesses_v3(nint device, ref uint infoCount, nint infos);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int nvmlDeviceGetGraphicsRunningProcesses_v2(nint device, ref uint infoCount, nint infos);

	[StructLayout(LayoutKind.Sequential)]
	private struct NvmlProcessInfoV2
	{
		public uint Pid;
		public ulong UsedGpuMemory;
		public uint GpuInstanceId;
		public uint ComputeInstanceId;
	}

	[StructLayout(LayoutKind.Sequential)]
	internal struct NvmlProcessInfoV3
	{
		public uint Pid;
		public ulong UsedGpuMemory;
		public uint GpuInstanceId;
		public uint ComputeInstanceId;
		public ulong UsedGpuCcProtectedMemory;
	}

	private long _gpuModeHotplugGuardUntilTick;

	public bool IsGpuTopologyCoolingDown => Environment.TickCount64 < System.Threading.Interlocked.Read(ref _gpuModeHotplugGuardUntilTick);

	public void NotifyGpuTopologySwitching(int cooldownMs = 2500)
	{
		int clamped = Math.Clamp(cooldownMs, 500, 10000);
		System.Threading.Interlocked.Exchange(ref _gpuModeHotplugGuardUntilTick, Environment.TickCount64 + clamped);
		ResetNvml();
	}

	private static readonly HashSet<string> ProtectedGpuProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"System", "Idle", "csrss", "wininit", "winlogon", "services", "lsass", "smss", "svchost",
		"dwm", "explorer", "fontdrvhost", "sihost", "ctfmon", "ShellExperienceHost", "StartMenuExperienceHost",
		"SearchHost", "TextInputHost", "RuntimeBroker", "ApplicationFrameHost", "SystemSettings",
		"MaxTool", "RTSS", "RTSSHooksLoader64", "msedgewebview2", "Taskmgr", "conhost", "WmiPrvSE"
	};

	public bool TryStopRunningGpuProcesses(out int stoppedCount, out string summary, bool internalOnly = false)
	{
		stoppedCount = 0;
		var pids = new HashSet<int>();
		HashSet<(uint Bus, uint Device, uint Function)>? allowedInternalPci = null;
		if (internalOnly)
		{
			var (complete, targets) = NvidiaDriverControl.ReadNvidiaDisplayTargets();
			if (!complete || targets == null || targets.Count == 0)
			{
				summary = "未能完整确认内置独显拓扑，已跳过进程清理以防误杀";
				return false;
			}
			// 若存在 RemovalPolicy 未知的设备，拒绝盲杀
			if (targets.Any(t => !t.RemovalPolicy.HasValue))
			{
				summary = "存在内外置属性不明确的 NVIDIA 设备，已跳过进程清理";
				return false;
			}
			allowedInternalPci = new HashSet<(uint, uint, uint)>();
			foreach (var t in targets)
			{
				if (t.RemovalPolicy == 1u && t.DriverReady && !t.HasProblem && t.Bus.HasValue && t.Address.HasValue)
				{
					uint dev = (t.Address.Value >> 16) & 0xFFFFu;
					uint fn = t.Address.Value & 0xFFFFu;
					allowedInternalPci.Add((t.Bus.Value, dev, fn));
				}
			}
			if (allowedInternalPci.Count == 0)
			{
				summary = "未定位到可确认的内置 NVIDIA 独显，已跳过进程清理（不触碰外接显卡坞）";
				return false;
			}
		}

		lock (_gate)
		{
			if (_disposed || IsGpuTopologyCoolingDown || !EnsureNvml())
			{
				summary = "NVML 未就绪或处于热插拔冷却期，跳过独显进程清理";
				return false;
			}
			try
			{
				if (nvmlDeviceGetCount_v2(out uint deviceCount) == NvmlSuccess && deviceCount > 0 && deviceCount <= 8)
				{
					int structSizeV3 = Marshal.SizeOf<NvmlProcessInfoV3>();
					int structSizeV2 = Marshal.SizeOf<NvmlProcessInfoV2>();
					int matchedDevices = 0;
					for (uint di = 0; di < deviceCount; di++)
					{
						if (nvmlDeviceGetHandleByIndex_v2(di, out nint device) != NvmlSuccess || device == IntPtr.Zero) continue;
						if (allowedInternalPci != null)
						{
							if (!TryReadVerifiedPciIdentity(device, out var pci) || !allowedInternalPci.Contains((pci.Bus, pci.Device, pci.Function)))
							{
								continue;
							}
							matchedDevices++;
						}
						if (!CollectNvmlPids(device, nvmlDeviceGetGraphicsRunningProcesses_v3, structSizeV3, pids))
						{
							CollectNvmlPids(device, nvmlDeviceGetGraphicsRunningProcesses_v2, structSizeV2, pids);
						}
						if (!CollectNvmlPids(device, nvmlDeviceGetComputeRunningProcesses_v3, structSizeV3, pids))
						{
							CollectNvmlPids(device, nvmlDeviceGetComputeRunningProcesses_v2, structSizeV2, pids);
						}
					}
					if (allowedInternalPci != null && matchedDevices == 0)
					{
						summary = "NVML 未匹配到内置独显 PCI 身份，已跳过进程清理";
						return false;
					}
				}
			}
			catch
			{
				summary = "枚举独显进程失败";
				return false;
			}
		}

		int selfPid = Environment.ProcessId;
		var closedNames = new List<string>();
		foreach (int pid in pids)
		{
			if (pid <= 4 || pid == selfPid) continue;
			try
			{
				using var proc = Process.GetProcessById(pid);
				if (proc.HasExited) continue;
				string name = proc.ProcessName ?? string.Empty;
				if (ProtectedGpuProcessNames.Contains(name)) continue;
				try { proc.CloseMainWindow(); } catch { }
				if (!proc.WaitForExit(250))
				{
					try { proc.Kill(); proc.WaitForExit(500); } catch { }
				}
				if (proc.HasExited)
				{
					stoppedCount++;
					if (closedNames.Count < 4) closedNames.Add(name);
				}
			}
			catch
			{
			}
		}
		summary = stoppedCount > 0
			? $"已清理 {stoppedCount} 个占用独显的程序（{string.Join("/", closedNames)}）"
			: "未发现需清理的用户独显程序";
		return true;
	}

	private static bool CollectNvmlPids(nint device, QueryComputeCount query, int structSize, HashSet<int> target)
	{
		uint count = 32;
		nint buf = IntPtr.Zero;
		try
		{
			buf = Marshal.AllocHGlobal((int)count * structSize);
			int rc = query(device, ref count, buf);
			if (rc == NvmlErrorInsufficientSize && count > 0 && count <= 256)
			{
				Marshal.FreeHGlobal(buf);
				buf = Marshal.AllocHGlobal((int)count * structSize);
				rc = query(device, ref count, buf);
			}
			if (rc == NvmlSuccess && count > 0 && count <= 256)
			{
				for (uint i = 0; i < count; i++)
				{
					int pid = Marshal.ReadInt32(buf, (int)i * structSize);
					if (pid > 4) target.Add(pid);
				}
				return true;
			}
			return rc == NvmlSuccess;
		}
		catch
		{
			return false;
		}
		finally
		{
			if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
		}
	}

    private delegate int QueryComputeCount(nint device, ref uint count, nint infos);

    private static int QueryComputeProcessCount(nint device)
    {
        QueryComputeCount[] versions = { nvmlDeviceGetComputeRunningProcesses_v3, nvmlDeviceGetComputeRunningProcesses_v2, nvmlDeviceGetComputeRunningProcesses };
        foreach (QueryComputeCount query in versions)
        {
            uint count = 0;
            try
            {
                int rc = query(device, ref count, IntPtr.Zero);
                if (rc == NvmlSuccess || (rc == NvmlErrorInsufficientSize && count > 0))
                    return count <= int.MaxValue ? (int)count : -1;
                if (rc != NvmlErrorNotSupported) return -1;
            }
            catch (EntryPointNotFoundException) { }
            catch { return -1; }
        }
        return -1;
    }

    // A positive, valid observation can prove busy even when another metric is
    // unavailable. Idle is deliberately stronger: every required measurement
    // must be valid, including a real zero compute-client count.
	internal static NvidiaComputeWorkloadState EvaluateComputeWorkloadState(int computeProcessCount, bool usageValid, int gpuUsagePercent, int memUsagePercent, bool memoryValid, int memUsedMb, int memTotalMb, out string reason)
	{
		if (computeProcessCount > 0)
		{
			reason = $"cuda-proc:{computeProcessCount}";
			return NvidiaComputeWorkloadState.Busy;
		}
        bool usageKnown = usageValid && gpuUsagePercent >= 0 && gpuUsagePercent <= 100 && memUsagePercent >= 0 && memUsagePercent <= 100;
        bool memoryKnown = memoryValid && memTotalMb > 0 && memUsedMb >= 0 && memUsedMb <= memTotalMb;
		if (usageKnown && gpuUsagePercent >= 25)
		{
			reason = $"gpu-busy:{gpuUsagePercent}%";
			return NvidiaComputeWorkloadState.Busy;
		}
		if (usageKnown && memUsagePercent >= 25)
		{
			reason = $"vram-bw:{memUsagePercent}%";
			return NvidiaComputeWorkloadState.Busy;
		}
		if (memoryKnown && memUsedMb >= 4096 && (long)memUsedMb * 100L >= (long)memTotalMb * 50L)
		{
			reason = $"vram-heavy:{memUsedMb}/{memTotalMb}MB";
			return NvidiaComputeWorkloadState.Busy;
		}
        if (computeProcessCount != 0 || !usageKnown || !memoryKnown)
        {
            reason = "workload-unknown";
            return NvidiaComputeWorkloadState.Unknown;
        }
		reason = "idle";
		return NvidiaComputeWorkloadState.Idle;
	}

    // Legacy boolean is conservative for automatic callers. A physically absent
    // NVIDIA device and positively idle NVIDIA device are distinguishable via
    // the new API; unknown never becomes permission to mutate a ready card.
	internal static bool EvaluateComputeWorkload(int computeProcessCount, bool usageValid, int gpuUsagePercent, int memUsagePercent, bool memoryValid, int memUsedMb, int memTotalMb, out string reason)
        => EvaluateComputeWorkloadState(computeProcessCount, usageValid, gpuUsagePercent, memUsagePercent, memoryValid, memUsedMb, memTotalMb, out reason) != NvidiaComputeWorkloadState.Idle;

    internal static bool IsCachedWorkloadUsable(NvidiaComputeWorkloadStatus? cached, string cachedIdentity, string requestedIdentity, long now, long revision)
        => cached != null && cached.DeviceRevision == revision && now >= cached.SampleTick && now - cached.SampleTick < 1500L && string.Equals(cachedIdentity, requestedIdentity, StringComparison.OrdinalIgnoreCase);

    internal static NvidiaComputeWorkloadState MergeWorkloadState(NvidiaComputeWorkloadState a, NvidiaComputeWorkloadState b)
        => a == NvidiaComputeWorkloadState.Busy || b == NvidiaComputeWorkloadState.Busy ? NvidiaComputeWorkloadState.Busy
            : a == NvidiaComputeWorkloadState.Idle && b == NvidiaComputeWorkloadState.Idle ? NvidiaComputeWorkloadState.Idle : NvidiaComputeWorkloadState.Unknown;

    public NvidiaComputeWorkloadStatus ObserveComputeWorkload(string? preferredAdapterIdentity, bool forceFresh = false)
    {
        string targetId = (preferredAdapterIdentity ?? string.Empty).Trim();
        lock (_gate)
        {
            long now = Environment.TickCount64;
            long revision = NvidiaDriverControl.Revision;
            string presence = NvidiaDriverControl.ObserveStablePresence();
            if (presence != "ready")
            {
                ClearWorkloadCache();
                return new NvidiaComputeWorkloadStatus(presence == "absent" ? NvidiaComputeWorkloadState.Absent : NvidiaComputeWorkloadState.Unknown,
                    presence == "absent" ? "nvidia-absent-confirmed" : "nvidia-presence-unconfirmed", revision, now);
            }
            if (!forceFresh && IsCachedWorkloadUsable(_workloadCache, _workloadCacheIdentity, targetId, now, revision))
                return _workloadCache!;
            NvidiaComputeWorkloadState state = NvidiaComputeWorkloadState.Unknown;
            string reason = "nvml-unavailable";
            try
            {
                if (_nvmlResetPending) ResetNvmlCore(force: true);
                if (EnsureNvml() && nvmlDeviceGetCount_v2(out uint deviceCount) == NvmlSuccess && deviceCount > 0u && deviceCount <= 64u)
                {
                    bool allCards = targetId.Length == 0;
                    var pnp = allCards ? NvidiaDriverControl.ReadNvidiaDisplayTargets() : (false, (IReadOnlyList<NvidiaDriverControl.NvidiaDisplayTarget>)Array.Empty<NvidiaDriverControl.NvidiaDisplayTarget>());
                    var nvmlTargets = new List<(uint Domain, uint Bus, uint Device, uint Function)>();
                    int matched = 0;
                    bool uncertainIdentity = false;
                    NvidiaComputeWorkloadState aggregate = NvidiaComputeWorkloadState.Idle;
                    string aggregateReason = "idle";
                    for (uint i = 0; i < deviceCount; i++)
                    {
                        if (nvmlDeviceGetHandleByIndex_v2(i, out nint device) != NvmlSuccess || device == IntPtr.Zero)
                        {
                            uncertainIdentity = true;
                            continue;
                        }
                        if (allCards)
                        {
                            if (TryReadVerifiedPciIdentity(device, out var identity)) nvmlTargets.Add(identity);
                            else uncertainIdentity = true;
                        }
                        if (!allCards)
                        {
                            string id = NvidiaExternalAttachment.SensorIdentity(device) ?? string.Empty;
                            if (id.Length == 0) { uncertainIdentity = true; continue; }
                            if (!string.Equals(id, targetId, StringComparison.OrdinalIgnoreCase)) continue;
                        }
                        matched++;
                        int procCount = QueryComputeProcessCount(device);
                        NvmlUtilization util = default;
                        bool usageValid = nvmlDeviceGetUtilizationRates(device, ref util) == NvmlSuccess;
                        NvmlMemory mem = default;
                        bool memValid = nvmlDeviceGetMemoryInfo(device, ref mem) == NvmlSuccess && mem.Used <= mem.Total && mem.Total / 1048576UL <= int.MaxValue;
                        int usedMb = memValid ? (int)(mem.Used / 1048576UL) : 0;
                        int totalMb = memValid ? (int)(mem.Total / 1048576UL) : 0;
                        NvidiaComputeWorkloadState sampled = EvaluateComputeWorkloadState(procCount, usageValid, (int)util.Gpu, (int)util.Memory, memValid, usedMb, totalMb, out string sampledReason);
                        aggregate = MergeWorkloadState(aggregate, sampled);
                        if (sampled == NvidiaComputeWorkloadState.Busy || (sampled == NvidiaComputeWorkloadState.Unknown && aggregate != NvidiaComputeWorkloadState.Busy))
                            aggregateReason = sampledReason;
                    }
                    // Multiple matches, missing handles/identities or an absent
                    // target are not a verified idle result. A verified busy
                    // target still blocks regardless of other evidence.
                    if (aggregate == NvidiaComputeWorkloadState.Busy)
                    { state = aggregate; reason = aggregateReason; }
                    else if (uncertainIdentity || (allCards ? matched != deviceCount || !CanProveAllNvidiaAdapters(pnp.Item1, pnp.Item2, nvmlTargets) : matched != 1))
                    { state = NvidiaComputeWorkloadState.Unknown; reason = "nvidia-identity-unconfirmed"; }
                    else
                    { state = aggregate; reason = aggregateReason; }
                }
            }
            catch (Exception ex)
            {
                state = NvidiaComputeWorkloadState.Unknown;
                reason = "nvml-workload:" + ex.GetType().Name;
            }
            long finished = Environment.TickCount64;
            if (revision != NvidiaDriverControl.Revision || NvidiaDriverControl.Settling || finished - now > 1500L)
            { state = NvidiaComputeWorkloadState.Unknown; reason = "nvidia-observation-stale"; }
            _workloadCacheIdentity = targetId;
            return _workloadCache = new NvidiaComputeWorkloadStatus(state, reason, revision, finished);
        }
    }

    public bool HasActiveComputeOrHeavyWorkload(string? preferredAdapterIdentity, out string reason, bool forceFresh = false)
    {
        NvidiaComputeWorkloadStatus status = ObserveComputeWorkload(preferredAdapterIdentity, forceFresh);
        reason = status.Reason;
        return status.State == NvidiaComputeWorkloadState.Busy || status.State == NvidiaComputeWorkloadState.Unknown;
    }

    private void ClearWorkloadCache()
    {
        _workloadCache = null;
        _workloadCacheIdentity = string.Empty;
    }

	private string? ResolveSmi()
	{
		if (!string.IsNullOrEmpty(_smiPath) && File.Exists(_smiPath))
		{
			return _smiPath;
		}
		string[] array = new string[3]
		{
			Path.Combine(SystemDir, "nvidia-smi.exe"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe"),
			Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NVIDIA Corporation", "NVSMI", "nvidia-smi.exe")
		};
		foreach (string text in array)
		{
			if (File.Exists(text))
			{
				_smiPath = text;
				return text;
			}
		}
		_smiPath = string.Empty;
		return null;
	}

    private static string RunExe(string exe, string arguments, int timeoutMs)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo
            {
                FileName = exe, Arguments = arguments, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            });
            if (process == null) return string.Empty;
            using var timeout = new CancellationTokenSource(timeoutMs);
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.ReadToEndAsync(timeout.Token);
                process.WaitForExitAsync(timeout.Token).GetAwaiter().GetResult();
                Task.WhenAll(output, error).WaitAsync(timeout.Token).GetAwaiter().GetResult();
                return process.ExitCode == 0 ? output.GetAwaiter().GetResult() : string.Empty;
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                return string.Empty;
            }
        }
        catch { return string.Empty; }
    }

	private bool EnsureNvml()
	{
		if (_disposed) return false;
		if (_nvmlInited)
		{
			return true;
		}
		try
		{
			int num = nvmlInit_v2();
			if (num != 0)
			{
				_nvmlError = $"nvmlInit 返回 {num}";
				return false;
			}
            _nvmlInited = true;
            try
            {
                StringBuilder stringBuilder = new StringBuilder(96);
                if (nvmlSystemGetNVMLVersion(stringBuilder, (uint)stringBuilder.Capacity) == 0)
                    _nvmlVersion = stringBuilder.ToString().TrimEnd('\0', ' ');
            }
            catch { /* version metadata is not NVML session ownership */ }
			_nvmlError = string.Empty;
			return true;
		}
		catch (DllNotFoundException)
		{
			_nvmlError = "未找到 nvml.dll（未安装 NVIDIA 驱动）";
			return false;
		}
		catch (Exception ex2)
		{
			_nvmlError = ex2.GetType().Name + ": " + ex2.Message;
			return false;
		}
	}

	public GpuProbeResult Probe(int cacheSeconds = 5)
	{
		lock (_gate)
		{
			if (DateTime.UtcNow - _lastProbeUtc < TimeSpan.FromSeconds(Math.Max(0, cacheSeconds)) && _lastProbe.SmiPath != string.Empty)
			{
				return _lastProbe;
			}
			GpuProbeResult result = (_lastProbe = ProbeCore());
			_lastProbeUtc = DateTime.UtcNow;
			return result;
		}
	}

    public void ResetNvml()
    {
        lock (_gate) ResetNvmlCore(force: false);
    }

    // Called under the one NVML gate. Adjacent external notifications about the
    // same revision share the previous reset; actual sensor-failure recovery
    // may explicitly force a reset after its existing backoff.
    private void ResetNvmlCore(bool force)
    {
        long now = Environment.TickCount64;
        long revision = NvidiaDriverControl.Revision;
        ClearWorkloadCache();
        _lastProbeUtc = DateTime.MinValue;
        if (_disposed) return;
        if (!force && _lastResetRevision == revision && now - _lastNvmlResetTick >= 0 && now - _lastNvmlResetTick < 750L) return;
        NvidiaExternalAttachment.ResetNvml();
        if (_nvmlInited)
        {
            try { nvmlShutdown(); } catch { }
            _nvmlInited = false;
        }
        _nvmlResetPending = false;
        _lastNvmlResetTick = now;
        _lastResetRevision = revision;
    }

	private GpuProbeResult ProbeCore()
	{
		if (_nvmlResetPending)
		{
			ResetNvmlCore(force: true);
		}
		GpuProbeResult gpuProbeResult = new GpuProbeResult();
		bool flag2 = (gpuProbeResult.NvmlReady = EnsureNvml());
		bool flag3 = flag2;
		gpuProbeResult.NvmlError = (flag3 ? string.Empty : _nvmlError);
		string? text = ResolveSmi();
		gpuProbeResult.SmiPath = text ?? string.Empty;
		if (text != null)
		{
			string[] array = RunExe(text, "--query-gpu=index,name,driver_version,pci.bus_id,pcie.link.gen.current,pcie.link.width.current,memory.total --format=csv,noheader,nounits", 4000).Split('\n', StringSplitOptions.RemoveEmptyEntries);
			for (int i = 0; i < array.Length; i++)
			{
				string text2 = array[i].Trim();
				if (text2.Length == 0 || text2.Contains("not supported", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				string[] array2 = text2.Split(',');
				if (array2.Length >= 4)
				{
					NvidiaGpuInfo nvidiaGpuInfo = new NvidiaGpuInfo
					{
						Index = ParseInt(array2[0]),
						Name = array2[1].Trim(),
						DriverVersion = array2[2].Trim(),
						BusId = array2[3].Trim()
					};
					if (array2.Length > 4)
					{
						nvidiaGpuInfo.PcieGen = ParseInt(array2[4]);
					}
					if (array2.Length > 5)
					{
						nvidiaGpuInfo.PcieWidth = ParseInt(array2[5]);
					}
					if (array2.Length > 6)
					{
						nvidiaGpuInfo.MemoryTotalMb = ParseInt(array2[6]);
					}
					nvidiaGpuInfo.ExternalGuess = nvidiaGpuInfo.PcieWidth > 0 && nvidiaGpuInfo.PcieWidth < 16;
					nvidiaGpuInfo.LinkText = ((nvidiaGpuInfo.PcieGen > 0 && nvidiaGpuInfo.PcieWidth > 0) ? $"PCIe {nvidiaGpuInfo.PcieGen}.0 x{nvidiaGpuInfo.PcieWidth}" : "未知");
					gpuProbeResult.Gpus.Add(nvidiaGpuInfo);
				}
			}
		}
		if (flag3 && gpuProbeResult.Gpus.Count == 0)
		{
			try
			{
				if (nvmlDeviceGetCount_v2(out var count) == 0)
				{
					for (uint num = 0u; num < count; num++)
					{
						if (nvmlDeviceGetHandleByIndex_v2(num, out var device) == 0)
						{
							byte[] array3 = new byte[128];
							string name = "NVIDIA GPU";
							if (nvmlDeviceGetName(device, array3, (uint)array3.Length) == 0)
							{
								name = Encoding.UTF8.GetString(array3).TrimEnd('\0');
							}
							StringBuilder stringBuilder = new StringBuilder(64);
							string driverVersion = ((nvmlSystemGetDriverVersion(stringBuilder, (uint)stringBuilder.Capacity) == 0) ? stringBuilder.ToString().TrimEnd('\0', ' ') : string.Empty);
							gpuProbeResult.Gpus.Add(new NvidiaGpuInfo
							{
								Index = (int)num,
								Name = name,
								DriverVersion = driverVersion,
								LinkText = "未知"
							});
						}
					}
				}
			}
			catch
			{
			}
		}
		gpuProbeResult.Detected = gpuProbeResult.Gpus.Count > 0;
		gpuProbeResult.DriverLoaded = gpuProbeResult.Detected;
		NvidiaGpuInfo? nvidiaGpuInfo2 = gpuProbeResult.Gpus.FirstOrDefault();
		if (nvidiaGpuInfo2 != null)
		{
			gpuProbeResult.DriverVersion = nvidiaGpuInfo2.DriverVersion;
			int value = (int)Math.Round((double)nvidiaGpuInfo2.MemoryTotalMb / 1024.0, MidpointRounding.AwayFromZero);
			gpuProbeResult.DeviceText = nvidiaGpuInfo2.Name + ((nvidiaGpuInfo2.MemoryTotalMb > 0) ? $" · {value} GB" : string.Empty);
			gpuProbeResult.LinkText = nvidiaGpuInfo2.LinkText + (nvidiaGpuInfo2.ExternalGuess ? "（推断为外接）" : string.Empty);
			gpuProbeResult.DriverText = ((!string.IsNullOrWhiteSpace(nvidiaGpuInfo2.DriverVersion)) ? (nvidiaGpuInfo2.DriverVersion + " · " + (flag3 ? "NVML 就绪" : "仅 smi")) : (flag3 ? "已就绪（NVML）" : "未知"));
			gpuProbeResult.StatusText = (nvidiaGpuInfo2.ExternalGuess ? "外接显卡就绪" : "已检测到 NVIDIA 显卡");
			gpuProbeResult.BadgeKind = "ok";
		}
		else
		{
			gpuProbeResult.StatusText = (flag3 ? "驱动就绪但无显卡" : "未检测到外接显卡");
			gpuProbeResult.BadgeKind = (flag3 ? "warn" : "idle");
		}
		if (!string.IsNullOrEmpty(_nvmlVersion))
		{
			gpuProbeResult.Notes.Add("NVML " + _nvmlVersion);
		}
		if (text == null)
		{
			gpuProbeResult.Notes.Add("未找到 nvidia-smi，链路信息不可用");
		}
		if (gpuProbeResult.Gpus.Count > 1)
		{
			gpuProbeResult.Notes.Add($"检测到 {gpuProbeResult.Gpus.Count} 块 NVIDIA GPU");
		}
		gpuProbeResult.Notes.Add("写曲线/偏移未接入 NVAPI，本版本只读");
		return gpuProbeResult;
	}

    private string? _fanThermalTopology;
    private long _fanThermalReopenTick=-30000;
    private void RetireFanThermalSession()
    {
        if (_nvmlInited)
        {
            try { nvmlShutdown(); } catch {}
            _nvmlInited=false;
        }
        _fanThermalReopenTick=Environment.TickCount64;
    }
    // Thermal protection must not inherit the monitor's selected GPU. Read only
    // confirmed internal PCI targets, independent of frontend visibility.
    internal bool TryReadInternalFanTemperature(out int? hottest)
    {
        hottest = null;
        lock (_gate)
        {
            string? otherBefore=FanIntegratedGpuProof.CaptureOtherTopology();
            if(otherBefore==null) return false;
            var before = NvidiaDriverControl.ReadNvidiaDisplayTargets();
            if (!before.Complete || before.Targets.Any(t => !OemHardwareSafety.HasKnownRemovalPolicy(t.RemovalPolicy))) return false;
            string topology=NvidiaDriverControl.BuildCompleteNvidiaTopology(true,before.Targets)!;
            if (_fanThermalTopology!=null && !string.Equals(_fanThermalTopology,topology,StringComparison.Ordinal))
            {
                // Release only this sampler's own reference. Do not reset global
                // external-adapter state or other monitoring sessions.
                if(Environment.TickCount64-_fanThermalReopenTick<4000) return false;
                RetireFanThermalSession();
            }
            _fanThermalTopology=topology;
            var internalTargets = before.Targets.Where(t => OemHardwareSafety.IsInternalDisplay(t.RemovalPolicy)).ToArray();
            if (internalTargets.Length == 0)
            {
                var recheck=NvidiaDriverControl.ReadNvidiaDisplayTargets();
                return recheck.Complete && string.Equals(topology,NvidiaDriverControl.BuildCompleteNvidiaTopology(true,recheck.Targets),StringComparison.Ordinal) &&
                    string.Equals(otherBefore,FanIntegratedGpuProof.CaptureOtherTopology(),StringComparison.Ordinal);
            }
            // An unknown/incomplete identity is not evidence of an absent GPU.
            if (!EnsureNvml()) return false;
            if (nvmlDeviceGetCount_v2(out uint count)!=0)
            {
                if(Environment.TickCount64-_fanThermalReopenTick>=15000) RetireFanThermalSession();
                return false;
            }
            if(count!=before.Targets.Count || count>128) return false;
            var handles = new Dictionary<(uint Bus,uint Device,uint Function),nint>();
            var identities = new List<(uint Domain,uint Bus,uint Device,uint Function)>();
            for (uint i=0;i<count;i++)
            {
                if (nvmlDeviceGetHandleByIndex_v2(i,out nint handle)!=0 ||
                    !TryReadVerifiedPciIdentity(handle,out var pci) || pci.Domain!=0 ||
                    !handles.TryAdd((pci.Bus,pci.Device,pci.Function),handle)) return false;
                identities.Add(pci);
            }
            if (!CanProveAllNvidiaAdapters(before.Complete,before.Targets,identities)) return false;
            int peak=0;
            foreach (var t in internalTargets)
            {
                if (t.Bus is not uint bus || t.Address is not uint address || !handles.TryGetValue((bus,address>>16,address&0xffffu),out var h) ||
                    nvmlDeviceGetTemperature(h,0,out uint temp)!=0 || temp<1 || temp>150) return false;
                peak=Math.Max(peak,(int)temp);
            }
            var after=NvidiaDriverControl.ReadNvidiaDisplayTargets();
            if (!after.Complete || NvidiaDriverControl.BuildCompleteNvidiaTopology(true,before.Targets)!=NvidiaDriverControl.BuildCompleteNvidiaTopology(true,after.Targets)) return false;
            if (!string.Equals(otherBefore,FanIntegratedGpuProof.CaptureOtherTopology(),StringComparison.Ordinal)) return false;
            hottest=peak;
            return true;
        }
    }

	public List<NvidiaGpuSensors> ReadSensors(bool identifyAdapters = false)
	{
		lock (_gate)
		{
			return ReadSensorsCore(identifyAdapters);
		}
	}

	public NvidiaGpuSensors? ReadPrimary()
	{
		foreach (NvidiaGpuSensors item in ReadSensors())
		{
			if (item.Ok)
			{
				return item;
			}
		}
		return null;
	}

    private List<NvidiaGpuSensors> ReadSensorsCore(bool identifyAdapters)
    {
        if (_nvmlResetPending) ResetNvmlCore(force: true);
        if (!EnsureNvml()) return new List<NvidiaGpuSensors>();
        List<NvidiaGpuSensors> list = ReadSensorsPass(identifyAdapters, out int countStatus, out uint deviceCount);
        bool needRetry = countStatus != 0 || deviceCount == 0 || list.All(x => !x.Ok);
        if (needRetry && Environment.TickCount64 - _lastNvmlResetTick >= 4000 && NvidiaDriverControl.IsReadyNow() && !NvidiaDriverControl.Settling)
        {
            ResetNvmlCore(force: true);
            if (EnsureNvml()) list = ReadSensorsPass(identifyAdapters, out _, out _);
        }
        return list;
    }

	private List<NvidiaGpuSensors> ReadSensorsPass(bool identifyAdapters, out int countStatus, out uint deviceCount)
	{
		List<NvidiaGpuSensors> list = new List<NvidiaGpuSensors>();
		countStatus = -1;
		deviceCount = 0u;
		try
		{
			countStatus = nvmlDeviceGetCount_v2(out deviceCount);
			if (countStatus != 0)
			{
				return list;
			}
			for (uint num = 0u; num < deviceCount; num++)
			{
				NvidiaGpuSensors nvidiaGpuSensors = new NvidiaGpuSensors
				{
					Index = (int)num
				};
				if (nvmlDeviceGetHandleByIndex_v2(num, out var device) != 0)
				{
					list.Add(nvidiaGpuSensors);
					continue;
				}
				if (identifyAdapters)
				{
					nvidiaGpuSensors.AdapterIdentity = NvidiaExternalAttachment.SensorIdentity(device) ?? string.Empty;
                    PopulateVerifiedPciIdentity(device, nvidiaGpuSensors);
				}
				byte[] array = new byte[128];
				if (nvmlDeviceGetName(device, array, (uint)array.Length) == 0)
				{
					nvidiaGpuSensors.Name = Encoding.UTF8.GetString(array).TrimEnd('\0', ' ').Trim();
				}
				if (nvmlDeviceGetTemperature(device, 0, out var temp) == 0)
				{
					nvidiaGpuSensors.TempValid = true;
					nvidiaGpuSensors.TempC = (int)temp;
				}
				NvmlUtilization utilization = default(NvmlUtilization);
				if (nvmlDeviceGetUtilizationRates(device, ref utilization) == 0)
				{
					nvidiaGpuSensors.UsageValid = true;
					nvidiaGpuSensors.GpuUsagePercent = (int)utilization.Gpu;
					nvidiaGpuSensors.MemUsagePercent = (int)utilization.Memory;
				}
				if (nvmlDeviceGetClockInfo(device, 0, out var clock) == 0)
				{
					nvidiaGpuSensors.CoreValid = true;
					nvidiaGpuSensors.CoreClockMhz = (int)clock;
				}
				if (nvmlDeviceGetClockInfo(device, 2, out var clock2) == 0)
				{
					nvidiaGpuSensors.MemClockValid = true;
					nvidiaGpuSensors.MemClockMhz = (int)clock2;
				}
				if (nvmlDeviceGetPowerManagementLimit(device, out var milliwatts2) == 0)
				{
					nvidiaGpuSensors.LimitValid = true;
					nvidiaGpuSensors.PowerLimitW = Math.Round((double)milliwatts2 / 1000.0, 1);
				}
				if (nvmlDeviceGetPowerUsage(device, out var milliwatts) == 0)
				{
					double rawPowerW = Math.Round((double)milliwatts / 1000.0, 1);
					string gpuKey = nvidiaGpuSensors.AdapterPciBus > 0 || nvidiaGpuSensors.AdapterPciDevice > 0
						? $"{nvidiaGpuSensors.AdapterPciDomain:X4}:{nvidiaGpuSensors.AdapterPciBus:X2}:{nvidiaGpuSensors.AdapterPciDevice:X2}.{nvidiaGpuSensors.AdapterPciFunction}"
						: (string.IsNullOrEmpty(nvidiaGpuSensors.Name) ? $"idx:{num}" : nvidiaGpuSensors.Name);
					long nowTick = Environment.TickCount64;
					if (IsPlausiblePowerSample(rawPowerW, nvidiaGpuSensors.LimitValid, nvidiaGpuSensors.PowerLimitW, nvidiaGpuSensors.UsageValid, nvidiaGpuSensors.GpuUsagePercent))
					{
						nvidiaGpuSensors.PowerValid = true;
						nvidiaGpuSensors.PowerW = rawPowerW;
						_lastValidPowerByKey[gpuKey] = (rawPowerW, nowTick);
					}
					else if (_lastValidPowerByKey.TryGetValue(gpuKey, out var cached) && nowTick - cached.TickMs >= 0 && nowTick - cached.TickMs <= 4000)
					{
						nvidiaGpuSensors.PowerValid = true;
						nvidiaGpuSensors.PowerW = cached.PowerW;
					}
					else
					{
						nvidiaGpuSensors.PowerValid = false;
						nvidiaGpuSensors.PowerW = 0.0;
					}
				}
				NvmlMemory memory = default(NvmlMemory);
				if (nvmlDeviceGetMemoryInfo(device, ref memory) == 0)
				{
					nvidiaGpuSensors.MemoryValid = true;
					nvidiaGpuSensors.MemTotalMb = (int)(memory.Total / 1024 / 1024);
					nvidiaGpuSensors.MemUsedMb = (int)(memory.Used / 1024 / 1024);
				}
				nvidiaGpuSensors.Ok = nvidiaGpuSensors.TempValid || nvidiaGpuSensors.UsageValid || nvidiaGpuSensors.CoreValid || nvidiaGpuSensors.PowerValid || nvidiaGpuSensors.MemoryValid;
				list.Add(nvidiaGpuSensors);
			}
		}
		catch
		{
		}
		return list;
	}

	public bool TryReadPowerLimitConstraints(out int minW, out int maxW, out int curW)
	{
		minW = 0;
		maxW = 0;
		curW = 0;
		lock (_gate)
		{
			if (_disposed || IsGpuTopologyCoolingDown)
			{
				return false;
			}
			try
			{
				if (!EnsureNvml() || nvmlDeviceGetCount_v2(out uint count) != NvmlSuccess || count == 0)
				{
					return false;
				}
				if (nvmlDeviceGetHandleByIndex_v2(0, out nint device) != NvmlSuccess || device == IntPtr.Zero)
				{
					return false;
				}
				if (nvmlDeviceGetPowerManagementLimitConstraints(device, out uint minMw, out uint maxMw) != NvmlSuccess)
				{
					return false;
				}
				int min = (int)Math.Round(minMw / 1000.0);
				int max = (int)Math.Round(maxMw / 1000.0);
				if (min <= 0 || max <= min)
				{
					return false;
				}
				minW = min;
				maxW = max;
				if (nvmlDeviceGetPowerManagementLimit(device, out uint curMw) == NvmlSuccess)
				{
					curW = Math.Clamp((int)Math.Round(curMw / 1000.0), minW, maxW);
				}
				else
				{
					curW = minW;
				}
				return true;
			}
			catch (EntryPointNotFoundException)
			{
				return false;
			}
			catch
			{
				return false;
			}
		}
	}

	public bool TrySetPowerLimitWatts(int watts, out string message)
	{
		message = string.Empty;
		lock (_gate)
		{
			if (_disposed)
			{
				message = "NVML 服务已释放";
				return false;
			}
			if (IsGpuTopologyCoolingDown)
			{
				message = "独显正在切换或重枚举，请稍后再试";
				return false;
			}
			try
			{
				if (!EnsureNvml() || nvmlDeviceGetCount_v2(out uint count) != NvmlSuccess || count == 0)
				{
					message = "未检测到可用的 NVIDIA 独立显卡";
					return false;
				}
				if (nvmlDeviceGetHandleByIndex_v2(0, out nint device) != NvmlSuccess || device == IntPtr.Zero)
				{
					message = "获取 NVIDIA 显卡句柄失败";
					return false;
				}
				if (nvmlDeviceGetPowerManagementLimitConstraints(device, out uint minMw, out uint maxMw) != NvmlSuccess)
				{
					message = "当前显卡固件未开放 NVML 功耗上限调节";
					return false;
				}
				int minW = (int)Math.Round(minMw / 1000.0);
				int maxW = (int)Math.Round(maxMw / 1000.0);
				if (minW <= 0 || maxW <= minW)
				{
					message = "当前显卡功耗上限范围不可调";
					return false;
				}
				int clamped = Math.Clamp(watts, minW, maxW);
				int rc = nvmlDeviceSetPowerManagementLimit(device, (uint)(clamped * 1000));
				if (rc != NvmlSuccess)
				{
					message = $"写入显卡功耗上限被拒绝（NVML 错误码 {rc}）";
					return false;
				}
				message = $"已将独显功耗上限设为 {clamped}W";
				return true;
			}
			catch (EntryPointNotFoundException)
			{
				message = "当前 NVIDIA 驱动不支持功耗上限写入接口";
				return false;
			}
			catch (Exception ex)
			{
				message = ex.Message;
				return false;
			}
		}
	}

	public bool TryReadGpuClockCapInfo(out int maxClockMhz)
	{
		maxClockMhz = 0;
		lock (_gate)
		{
			if (_disposed || IsGpuTopologyCoolingDown)
			{
				return false;
			}
			try
			{
				if (!EnsureNvml() || nvmlDeviceGetCount_v2(out uint count) != NvmlSuccess || count == 0)
				{
					return false;
				}
				if (nvmlDeviceGetHandleByIndex_v2(0, out nint device) != NvmlSuccess || device == IntPtr.Zero)
				{
					return false;
				}
				if (nvmlDeviceGetMaxClockInfo(device, 0, out uint maxClk) != NvmlSuccess || maxClk < 600)
				{
					return false;
				}
				maxClockMhz = Math.Clamp((int)maxClk, 600, 3500);
				return true;
			}
			catch (EntryPointNotFoundException)
			{
				return false;
			}
			catch
			{
				return false;
			}
		}
	}

	internal static int[] BuildClockCapCurveDeltasKhz(IReadOnlyList<(int Mv, int Mhz)> baseCurve, int capMhz, int anchorCount, int coreOffsetMhz = 0)
	{
		int len = Math.Max(anchorCount, baseCurve?.Count ?? 0);
		if (len <= 0)
		{
			return Array.Empty<int>();
		}
		int[] deltas = new int[len];
		int clampedCore = Math.Clamp(coreOffsetMhz, -200, 300);
		if ((capMhz <= 0 && clampedCore == 0) || baseCurve == null || baseCurve.Count == 0)
		{
			return deltas;
		}
		int clampedCap = capMhz > 0 ? Math.Clamp(capMhz, 600, 3200) : 0;
		int count = Math.Min(baseCurve.Count, len);
		for (int i = 0; i < count; i++)
		{
			int baseMhz = baseCurve[i].Mhz;
			int targetMhz = baseMhz + clampedCore;
			if (clampedCap > 0)
			{
				targetMhz = Math.Min(targetMhz, clampedCap);
			}
			int deltaKhz = (targetMhz - baseMhz) * 1000;
			deltas[i] = Math.Clamp(deltaKhz, -1500000, 300000);
		}
		return deltas;
	}

	private bool TryFindAsusInternal(out nint device, out nint gpu, out string? id)
    {
        device=gpu=0; id=null;
        if (IsGpuTopologyCoolingDown || !EnsureNvml() || !NvidiaNvApi.Available) return false;
        var (complete,targets)=NvidiaDriverControl.ReadNvidiaDisplayTargets();
        var onboard=targets.Where(x=>x.RemovalPolicy==1 && x.DriverReady && !x.HasProblem).ToArray();
        if (!complete || onboard.Length!=1 || onboard[0].Bus is not uint bus || onboard[0].Address is not uint address ||
            targets.Count(x=>x.Bus==bus)!=1 || targets.Any(x=>x.RemovalPolicy==null || x.Bus==null)) return false;
        if(nvmlDeviceGetCount_v2(out uint count)!=NvmlSuccess) return false;
        for(uint index=0;index<count;index++)
        {
            if(nvmlDeviceGetHandleByIndex_v2(index,out var handle)!=NvmlSuccess ||
               !TryReadVerifiedPciIdentity(handle,out var pci)) return false;
            if(pci.Bus!=bus) continue;
            if(device!=0 || pci.Device!=(address>>16) || pci.Function!=(address&65535)) return false;
            device=handle;
        }
        foreach(var handle in NvidiaNvApi.EnumerateGpus())
        {
            if(!NvidiaNvApi.TryGetBusId(handle,out var nativeBus)) return false;
            if(nativeBus!=bus) continue;
            if(gpu!=0) return false;
            gpu=handle;
        }
        if(device==0 || gpu==0 || IsGpuTopologyCoolingDown) return false;
        id=NvidiaExternalAttachment.SensorIdentity(device);
        return !string.IsNullOrWhiteSpace(id);
    }

    private static bool TryApplyNvApiAsusTuning(nint gpu, int maxClockMhz, int coreOffsetMhz, int memOffsetMhz, out string detail)
    {
        detail = string.Empty;
        try
        {
            (int coreCount, int[] memSlots) = NvidiaNvApi.ReadVfSlotLayout(gpu);
			if (coreCount <= 1)
			{
				detail = "当前显卡未开放 VF 曲线槽位";
				return false;
			}
			int clampedCore = Math.Clamp(coreOffsetMhz, -200, 300);
			int clampedMem = Math.Clamp(memOffsetMhz, -500, 500);
			int memKhz = clampedMem * 1000;
			int[]? targetDeltas;
			if (maxClockMhz <= 0 && clampedCore == 0)
			{
				targetDeltas = new int[coreCount];
			}
			else
			{
				var curCurve = NvidiaNvApi.ReadCurve(gpu);
				int[] curDeltas = NvidiaNvApi.ReadCurveDeltas(gpu, coreCount);
				if (curCurve == null || curCurve.Count != coreCount || curDeltas.Length != coreCount)
				{
					detail = "读取 VF 曲线失败";
					return false;
				}
				var baseCurve = new List<(int Mv, int Mhz)>(curCurve.Count);
				for (int i = 0; i < curCurve.Count; i++)
				{
					double appliedMhz = (i < curDeltas.Length) ? (curDeltas[i] / 1000.0) : 0.0;
					baseCurve.Add((curCurve[i].Mv, (int)Math.Round(curCurve[i].Mhz - appliedMhz)));
				}
				targetDeltas = BuildClockCapCurveDeltasKhz(baseCurve, maxClockMhz, coreCount, clampedCore);
			}
			if (memSlots != null && memSlots.Length > 0)
			{
				NvidiaNvApi.WriteClockBoostTable(gpu, targetDeltas, memSlots, memKhz);
			}
			else
			{
				NvidiaNvApi.WriteClockBoostTable(gpu, targetDeltas, null, null);
				NvidiaNvApi.WriteP0Offsets(gpu, 0, memKhz, 0);
			}
			var readback=NvidiaNvApi.ReadCurveDeltas(gpu,coreCount);
            var p0=NvidiaNvApi.ReadP0OffsetObservation(gpu);
            bool hasSlots=memSlots is {Length:>0};
            var mem=hasSlots ? NvidiaNvApi.ReadMemoryVfDeltas(gpu,memSlots!) : Array.Empty<int>();
            if(readback.Length!=targetDeltas.Length || readback.Skip(1).Where((v,i)=>Math.Abs((long)v-targetDeltas[i+1])>15000).Any() ||
                !p0.AutoRestoreVerified || p0.MemoryDeltaKhz!=(hasSlots?0:memKhz) || p0.GraphicsDeltaKhz!=0 ||
                (hasSlots && (mem.Length!=memSlots!.Length || mem.Any(v=>v!=memKhz))))
            { detail="频率或偏移读回不一致"; return false; }
            detail = $"VF(cap={maxClockMhz},core={clampedCore:+#;-#;0},mem={clampedMem:+#;-#;0})";
			return true;
		}
		catch (Exception ex)
		{
			detail = ex.Message;
			return false;
		}
	}

	public bool TrySetGpuClockCapMhz(int maxClockMhz, out string message)
	{
		return TryApplyAsusGpuTuning(maxClockMhz, 0, 0, out message);
	}

	public bool TryApplyAsusGpuTuning(int maxClockMhz, int coreOffsetMhz, int memOffsetMhz, out string message)
	{
		message = string.Empty;
		lock (_gate)
		{
			if (_disposed)
			{
				message = "NVML 服务已释放";
				return false;
			}
			if (IsGpuTopologyCoolingDown)
			{
				message = "独显正在切换或重枚举，请稍后再试";
				return false;
			}
			int clampedCore = Math.Clamp(coreOffsetMhz, -200, 300);
			int clampedMem = Math.Clamp(memOffsetMhz, -500, 500);
			bool nvmlOk = false;
			string nvmlDetail = string.Empty;
			uint curClkMhz = 0;
			uint curPwrMw = 0;
            string? boundId=null; nint boundGpu=0;
			try
			{
				if (!TryFindAsusInternal(out nint device,out var gpu,out var id))
                { message="未确认华硕内置显卡，未调频"; return false; }
                boundId=id;
                boundGpu=gpu;
                {
                    if (maxClockMhz <= 0)
					{
						int resetRc = nvmlDeviceResetGpuLockedClocks(device);
						nvmlOk = resetRc == NvmlSuccess;
						nvmlDetail = nvmlOk ? "NVML 已重置" : $"NVML 错误码 {resetRc}";
					}
					else
					{
						uint targetMax = (uint)Math.Clamp(maxClockMhz, 600, 3200);
						int rc = nvmlDeviceSetGpuLockedClocks(device, 0u, targetMax);
						if (rc != NvmlSuccess && rc != 3 /* NOT_SUPPORTED */ && rc != 4 /* NO_PERMISSION */)
						{
							rc = nvmlDeviceSetGpuLockedClocks(device, 210u, targetMax);
						}
						nvmlOk = rc == NvmlSuccess;
						nvmlDetail = nvmlOk ? $"NVML min=0 max={targetMax}" : $"NVML 错误码 {rc}";
					}
					try { nvmlDeviceGetClockInfo(device, 0, out curClkMhz); } catch { }
					try { nvmlDeviceGetPowerUsage(device, out curPwrMw); } catch { }
				}

			}
			catch (EntryPointNotFoundException)
			{
				nvmlDetail = "NVML 驱动不支持锁频接口";
			}
			catch (Exception ex)
			{
				nvmlDetail = ex.Message;
			}

			try
            {
                if (boundId==null || !TryFindAsusInternal(out _,out var again,out var secondId) || again!=boundGpu || boundId!=secondId)
                { message="调频目标已变化，后续操作已停止，请核对频率"; return false; }
            }
            catch(Exception ex) { message=ex.Message; return false; }
            bool vfOk = TryApplyNvApiAsusTuning(boundGpu,maxClockMhz, clampedCore, clampedMem, out string vfDetail);
			string telemetryNote = (curClkMhz > 0 || curPwrMw > 0) ? $"（当前 {curClkMhz} MHz / {Math.Round(curPwrMw / 1000.0, 1)}W）" : string.Empty;
			string ocNote = (clampedCore != 0 || clampedMem != 0) ? $"，偏移 核心{clampedCore:+#;-#;0}/显存{clampedMem:+#;-#;0} MHz" : string.Empty;
			if (maxClockMhz <= 0 && clampedCore == 0 && clampedMem == 0)
			{
				if (nvmlOk && vfOk)
				{
					string ch = (nvmlOk && vfOk) ? "NVML + VF 曲线" : (nvmlOk ? "NVML" : "VF 曲线");
					message = $"已恢复独显核心频率与偏移默认（{ch}）{telemetryNote}";
					return true;
				}
				message = $"恢复独显默认频率失败（{nvmlDetail}；{vfDetail}）";
				return false;
			}
			if (vfOk && nvmlOk)
			{
				string ch = (nvmlOk && vfOk) ? "NVML + VF 曲线" : (nvmlOk ? "NVML" : "VF 曲线");
				string capText = maxClockMhz > 0 ? $"封顶 {Math.Clamp(maxClockMhz, 600, 3200)} MHz" : "频率不限";
				message = $"已应用独显 {capText}{ocNote}（{ch}）{telemetryNote}";
				return true;
			}
			message = $"应用独显频率/偏移失败（{nvmlDetail}；{vfDetail}）";
			return false;
		}
	}

	private static int ParseInt(string raw)
	{
		if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
		{
			return 0;
		}
		return result;
	}

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_nvmlInited)
            {
                try { nvmlShutdown(); } catch { }
                _nvmlInited = false;
            }
            ClearWorkloadCache();
            _lastProbeUtc = DateTime.MinValue;
        }
    }
}
