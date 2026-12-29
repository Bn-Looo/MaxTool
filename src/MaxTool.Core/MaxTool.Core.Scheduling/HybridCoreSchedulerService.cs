using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MaxTool.Core.Scheduling;

public static class HybridCoreSchedulerService
{
	private const string KernelGroupRegPath = "SYSTEM\\CurrentControlSet\\Control\\Session Manager\\kernel\\Kgroups\\00";

	private const string SmallMaskValueName = "SmallProcessorMask";

	private static readonly Guid SubProcessor = new Guid("54533251-82be-4824-96c1-47b60b740d00");

	private static readonly Guid GuidHeteroPolicy = new Guid("7f2f5cfa-f10c-4823-b5e1-e93ae85f46b5");

	private static readonly Guid GuidHeteroThreadPolicy = new Guid("93b8b6dc-0698-4d1c-9ee4-0644e900c85d");

	private static readonly Guid GuidHeteroShortThreadPolicy = new Guid("bae08b81-2d5e-4688-ad6a-13243356654b");

	private static readonly object PolicyGate = new object();

	[DllImport("powrprof.dll")]
	private static extern uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

	[DllImport("powrprof.dll")]
	private static extern uint PowerWriteACValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint acValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerWriteDCValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint dcValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerSetActiveScheme(nint userRootPowerKey, ref Guid schemeGuid);

	[DllImport("kernel32.dll")]
	private static extern nint LocalFree(nint hMem);

	[DllImport("powrprof.dll")]
	private static extern uint PowerReadACValueIndex(nint root, ref Guid scheme, ref Guid sub, ref Guid key, out uint value);

	[DllImport("powrprof.dll")]
	private static extern uint PowerReadDCValueIndex(nint root, ref Guid scheme, ref Guid sub, ref Guid key, out uint value);

	public static string NormalizeMode(string? mode)
	{
		string text = (mode ?? "auto").Trim().ToLowerInvariant();
		if (text == "prefer_p" || text == "ccd0")
		{
			return "prefer_p";
		}
		if (text == "prefer_e" || text == "ccd1")
		{
			return "prefer_e";
		}
		return "auto";
	}

	public static (string TopologyKind, bool Supported, int ClusterCount, int PrimaryCoreCount, string PrimaryLabel, string SecondaryLabel) DetectTopology(CpuTopology? topo = null)
	{
		CpuTopology current = topo ?? CpuTopology.Current;
		var (isHybrid, pCores, _) = CoreParkingService.AnalyzeEfficiencyClasses(current);
		if (isHybrid)
		{
			return ("hybrid", true, Math.Max(1, current.Clusters.Count), pCores, "优先大核", "优先小核");
		}
		if (current.Clusters.Count >= 2)
		{
			return ("dual_ccd", true, current.Clusters.Count, current.Clusters[0].Cores.Count, "优先 CCD0", "优先 CCD1");
		}
		return ("single_cluster", false, Math.Max(1, current.Clusters.Count), current.PhysicalCoreCount, "优先大核", "优先小核");
	}

	public static (bool HasConflict, string Reason) CheckCoreParkingConflict(string? hybridMode, CoreParkingStatusDto? coreParking, CpuTopology? topo = null)
	{
		string mode = NormalizeMode(hybridMode);
		if (mode == "auto" || coreParking == null || !coreParking.Enabled)
		{
			return (false, string.Empty);
		}
		bool isDc = string.Equals(coreParking.ActivePowerSource, "dc", StringComparison.OrdinalIgnoreCase);
		CoreParkingPowerValues? activeVals = isDc ? coreParking.Dc : coreParking.Ac;
		var (topologyKind, _, _, primaryCoreCount, _, _) = DetectTopology(topo);
		if (topologyKind == "dual_ccd" && mode == "prefer_e" && activeVals != null && activeVals.MaxCores > 0 && activeVals.MaxCores <= primaryCoreCount)
		{
			return (true, $"当前软关核已休眠 CCD1（仅保留前 {activeVals.MaxCores} 核），与「优先 CCD1」冲突；请先在「关核与降压」恢复全核，或改选「优先 CCD0」。");
		}
		if (topologyKind == "hybrid" && mode == "prefer_e" && activeVals != null && activeVals.MaxECores == 0 && (coreParking.Topology?.ECoreCount ?? 0) > 0)
		{
			return (true, "当前软关核已休眠全部小核（仅大核），与「优先小核」冲突；请先恢复全核，或改选「优先大核」。");
		}
		return (false, string.Empty);
	}

	public static string GetModeDisplayName(string? mode, CpuTopology? topo = null)
	{
		string normalized = NormalizeMode(mode);
		var (topologyKind, _, _, _, _, _) = DetectTopology(topo);
		if (normalized == "auto")
		{
			return "系统自动调度";
		}
		if (topologyKind == "dual_ccd")
		{
			return (normalized == "prefer_p") ? "优先 CCD0" : "优先 CCD1";
		}
		return (normalized == "prefer_p") ? "优先大核（性能核）" : "优先小核（能效核）";
	}

	public static (bool Ok, string Mode, string Error) ApplyLiveHeteroPolicy(string? mode)
	{
		lock (PolicyGate)
		{
			string normalized = NormalizeMode(mode);
			var (topologyKind, supported, _, _, _, _) = DetectTopology();
			if (!supported || topologyKind == "single_cluster")
			{
				if (normalized != "auto")
				{
					return (Ok: false, Mode: "auto", Error: "当前为单簇全大核处理器，仅支持系统自动调度");
				}
				return (Ok: true, Mode: "auto", Error: string.Empty);
			}
			if (topologyKind == "dual_ccd")
			{
				return (Ok: true, Mode: normalized, Error: string.Empty);
			}
			return ApplyLocked(normalized);
		}
	}

	private static (bool Ok, string Mode, string Error) ApplyLocked(string? mode)
	{
		string text = NormalizeMode(mode);
		uint num7 = ((text == "prefer_p") ? 2u : ((text == "prefer_e") ? 1u : 5u));
		uint num8 = ((text == "prefer_p") ? 2u : ((text == "prefer_e") ? 1u : 5u));
		uint num9 = ((text == "auto") ? 4u : 0u);
		nint activePolicyGuid = 0;
		try
		{
			uint num10 = PowerGetActiveScheme(0, out activePolicyGuid);
			if (num10 != 0 || activePolicyGuid == 0)
			{
				return (Ok: false, Mode: text, Error: $"读取当前电源计划失败 (code={num10})");
			}
			Guid scheme = Marshal.PtrToStructure<Guid>(activePolicyGuid);
			Guid sub = SubProcessor;
			Guid guidHeteroPolicy = GuidHeteroPolicy;
			Guid guidHeteroThreadPolicy = GuidHeteroThreadPolicy;
			Guid guidHeteroShortThreadPolicy = GuidHeteroShortThreadPolicy;
			Guid[] keys = new Guid[6] { guidHeteroThreadPolicy, guidHeteroThreadPolicy, guidHeteroShortThreadPolicy, guidHeteroShortThreadPolicy, guidHeteroPolicy, guidHeteroPolicy };
			uint[] array = new uint[6] { num7, num7, num8, num8, num9, num9 };
			uint[] array2 = new uint[6];
			for (int i = 0; i < 6; i++)
			{
				if (!Read(i, out array2[i]))
				{
					return (Ok: false, Mode: text, Error: "无法读取完整的大小核策略，未改动。");
				}
			}
			List<int> list = new List<int>();
			try
			{
				for (int j = 0; j < 6; j++)
				{
					if (array2[j] != array[j])
					{
						list.Add(j);
						if (!Write(j, array[j]))
						{
							throw new InvalidOperationException($"策略第 {j + 1} 项写入失败");
						}
					}
				}
				if (PowerSetActiveScheme(0, ref scheme) != 0 || !Verified(array))
				{
					throw new InvalidOperationException("策略激活或读回失败");
				}
				return (Ok: true, Mode: text, Error: string.Empty);
			}
			catch (Exception ex)
			{
				bool flag = true;
				foreach (int item in list)
				{
					flag &= Write(item, array2[item]);
				}
				flag &= PowerSetActiveScheme(0, ref scheme) == 0 && Verified(array2);
				return (Ok: false, Mode: text, Error: ex.Message + (flag ? "，已恢复原值。" : "，原值恢复未确认。"));
			}
			bool Read(int num6, out uint value)
			{
				return ((num6 % 2 == 0) ? PowerReadACValueIndex(0, ref scheme, ref sub, ref keys[num6], out value) : PowerReadDCValueIndex(0, ref scheme, ref sub, ref keys[num6], out value)) == 0;
			}
			bool Verified(uint[] expected)
			{
				uint[] expected2 = expected;
				uint value2;
				return Enumerable.Range(0, 6).All((int num6) => Read(num6, out value2) && value2 == expected2[num6]);
			}
			bool Write(int num6, uint value)
			{
				return ((num6 % 2 == 0) ? PowerWriteACValueIndex(0, ref scheme, ref sub, ref keys[num6], value) : PowerWriteDCValueIndex(0, ref scheme, ref sub, ref keys[num6], value)) == 0;
			}
		}
		catch (Exception ex2)
		{
			return (Ok: false, Mode: text, Error: "设置大小核调度异常: " + ex2.Message);
		}
		finally
		{
			if (activePolicyGuid != 0)
			{
				LocalFree(activePolicyGuid);
			}
		}
	}

	public static HybridCoreStatus ReadStatus(string configuredMode, string? activeGameFallback = null, CpuTopology? topo = null)
	{
		CpuTopology current = topo ?? CpuTopology.Current;
		string text = NormalizeMode(configuredMode);
		var (topologyKind, supported, clusterCount, _, primaryLabel, secondaryLabel) = DetectTopology(current);
		if (!supported || topologyKind == "single_cluster")
		{
			text = "auto";
		}
		bool hasSmallProcessorMaskOverride = false;
		string smallProcessorMaskHex = string.Empty;
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Session Manager\\kernel\\Kgroups\\00", writable: false);
			object? obj = registryKey?.GetValue("SmallProcessorMask");
			if (obj is int value)
			{
				hasSmallProcessorMaskOverride = true;
				smallProcessorMaskHex = $"0x{value:X}";
			}
			else if (obj is long value2)
			{
				hasSmallProcessorMaskOverride = true;
				smallProcessorMaskHex = $"0x{value2:X}";
			}
		}
		catch
		{
		}
		string fallbackText = (activeGameFallback ?? string.Empty).Trim();
		string note;
		if (!supported || topologyKind == "single_cluster")
		{
			note = "当前为单簇全大核处理器，默认由 Windows 自动调度";
		}
		else if (topologyKind == "dual_ccd")
		{
			note = text switch
			{
				"prefer_p" => "未在 CPU 调度页单独配置的游戏，将免重启通过软核心集（CPU Sets）优先运行在 CCD0",
				"prefer_e" => "未在 CPU 调度页单独配置的游戏，将免重启通过软核心集（CPU Sets）优先运行在 CCD1",
				_ => "双 CCD 全大核处理器：自动由 Windows 调度；切至 CCD0/CCD1 可为未单独配置的游戏免重启优先指定核心簇"
			};
			if (!string.IsNullOrEmpty(fallbackText))
			{
				note = note + "（" + fallbackText + "）";
			}
		}
		else
		{
			note = ((text == "prefer_p") ? "实时电源策略：优先调度至性能大核（立即生效）" : ((!(text == "prefer_e")) ? "实时电源策略：Windows 系统自动异构调度" : "实时电源策略：优先调度至能效小核（立即生效）"));
		}
		return new HybridCoreStatus(text, hasSmallProcessorMaskOverride, smallProcessorMaskHex, current.LogicalCount > 0 ? current.LogicalCount : Environment.ProcessorCount, note, topologyKind, supported, clusterCount, "自动", primaryLabel, secondaryLabel, fallbackText);
	}

	public static (bool Ok, string Message) SetSmallProcessorMask(ulong? mask)
	{
		try
		{
			using RegistryKey registryKey = Registry.LocalMachine.CreateSubKey("SYSTEM\\CurrentControlSet\\Control\\Session Manager\\kernel\\Kgroups\\00", writable: true);
			if (registryKey == null)
			{
				return (Ok: false, Message: "无法打开内核处理器组注册表键（需要管理员权限）");
			}
			if (!mask.HasValue || mask.Value == 0L)
			{
				if (registryKey.GetValue("SmallProcessorMask") != null)
				{
					registryKey.DeleteValue("SmallProcessorMask", throwOnMissingValue: false);
				}
				return (Ok: true, Message: "已清除内核 SmallProcessorMask 覆盖项，重启 Windows 后恢复原厂大小核识别");
			}
			if (Environment.ProcessorCount > 32)
			{
				registryKey.SetValue("SmallProcessorMask", (long)mask.Value, RegistryValueKind.QWord);
			}
			else
			{
				registryKey.SetValue("SmallProcessorMask", (int)(mask.Value & 0xFFFFFFFFu), RegistryValueKind.DWord);
			}
			return (Ok: true, Message: $"已写入内核 SmallProcessorMask=0x{mask.Value:X}，重启 Windows 后生效");
		}
		catch (Exception ex)
		{
			return (Ok: false, Message: "写入 SmallProcessorMask 失败: " + ex.Message);
		}
	}
}
