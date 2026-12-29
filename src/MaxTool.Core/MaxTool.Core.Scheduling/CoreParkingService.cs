using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace MaxTool.Core.Scheduling;

public sealed class CoreParkingService : ICoreControlProvider
{
	private sealed record RollbackSlot(Guid Setting, string Label, uint OriginalValue, uint AppliedValue, bool Accepted = true);

	private sealed record PendingRollbackState(Guid SchemeGuid, bool IsDc, RollbackSlot[] Slots, string[] UnrestoredLabels, bool ActivationDebt);

	public static readonly Guid SubProcessorGuid = new Guid("54533251-82be-4824-96c1-47b60b740d00");

	public static readonly Guid CpMinCoresGuid = new Guid("0cc5b647-c1df-4637-891a-dec35c318583");

	public static readonly Guid CpMaxCoresGuid = new Guid("ea062031-0e34-4ff1-9b6d-eb1059334028");

	public static readonly Guid CpMinCores1Guid = new Guid("0cc5b647-c1df-4637-891a-dec35c318584");

	public static readonly Guid CpMaxCores1Guid = new Guid("ea062031-0e34-4ff1-9b6d-eb1059334029");

	private readonly object _rollbackGate = new object();
	private readonly object _schemeWriteGate = new object();

	private PendingRollbackState? _pendingRollback;

	public string ProviderId => "windows-core-parking";

	public bool RequiresReboot => false;

	[DllImport("powrprof.dll")]
	private static extern uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

	[DllImport("powrprof.dll")]
	private static extern uint PowerSetActiveScheme(nint userRootPowerKey, ref Guid schemeGuid);

	[DllImport("powrprof.dll")]
	private static extern uint PowerReadACValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, out uint acValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerReadDCValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, out uint dcValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerWriteACValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint acValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerWriteDCValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint dcValueIndex);

	[DllImport("kernel32.dll")]
	private static extern nint LocalFree(nint hMem);

	public static int MinAllowedCores(int totalPhysicalCores)
	{
		if (totalPhysicalCores > 1)
		{
			return 2;
		}
		return 1;
	}

	public static int CoresToPercent(int targetCores, int totalCores)
	{
		int num = Math.Max(1, totalCores);
		int min = MinAllowedCores(num);
		int num2 = Math.Clamp((targetCores <= 0) ? num : targetCores, min, num);
		if (num2 >= num)
		{
			return 100;
		}
		return Math.Clamp((int)Math.Round((double)num2 * 100.0 / (double)num, MidpointRounding.AwayFromZero), 1, 100);
	}

	public static int PercentToCores(int percent, int totalCores)
	{
		int num = Math.Max(1, totalCores);
		int min = MinAllowedCores(num);
		if (percent >= 100)
		{
			return num;
		}
		return Math.Clamp((int)Math.Round((double)(Math.Clamp(percent, 1, 100) * num) / 100.0, MidpointRounding.AwayFromZero), min, num);
	}

	public static int ECoresToPercent(int targetECores, int totalECores)
	{
		if (totalECores <= 0)
		{
			return 0;
		}
		int clamped = Math.Clamp(targetECores, 0, totalECores);
		if (clamped <= 0)
		{
			return 0;
		}
		if (clamped >= totalECores)
		{
			return 100;
		}
		return Math.Clamp((int)Math.Round((double)clamped * 100.0 / (double)totalECores, MidpointRounding.AwayFromZero), 1, 100);
	}

	public static int PercentToECores(int percent, int totalECores)
	{
		if (totalECores <= 0 || percent <= 0)
		{
			return 0;
		}
		if (percent >= 100)
		{
			return totalECores;
		}
		return Math.Clamp((int)Math.Round((double)(Math.Clamp(percent, 0, 100) * totalECores) / 100.0, MidpointRounding.AwayFromZero), 0, totalECores);
	}

	public static (int MaxPCores, int MaxECores) AllocateHybridBudget(int targetTotal, int pTotal, int eTotal)
	{
		int safeP = Math.Max(1, pTotal);
		int safeE = Math.Max(0, eTotal);
		int total = safeP + safeE;
		int capped = Math.Clamp(targetTotal, MinAllowedCores(total), total);
		if (safeE == 0)
		{
			return (capped, 0);
		}
		int minP = Math.Min(safeP, (safeP >= 2) ? 2 : 1);
		int reserveE = Math.Min(safeE, 2);
		int allocP = Math.Min(safeP, Math.Max(minP, capped - reserveE));
		int allocE = Math.Min(safeE, Math.Max(0, capped - allocP));
		if (allocP + allocE < capped)
		{
			allocP = Math.Min(safeP, capped - allocE);
		}
		return (allocP, allocE);
	}

	private static bool Is358H(CoreParkingTopologyDto topology) =>
        topology.TotalPhysicalCores==16 && topology.TotalLogicalProcessors==16 &&
        System.Text.RegularExpressions.Regex.IsMatch(topology.CpuName ?? "", @"(?i)\b358H\b");

    public static (bool IsHybrid, int PCores, int ECores) AnalyzeEfficiencyClasses(CpuTopology topo)
	{
		if (topo == null || !topo.IsDetected)
		{
			return (IsHybrid: false, PCores: 0, ECores: 0);
		}
		IReadOnlyList<CpuPhysicalCore> physicalCores = topo.PhysicalCores;
		if (physicalCores.Count == 0 || topo.Processors.Count == 0)
		{
			return (IsHybrid: false, PCores: 0, ECores: 0);
		}
		Dictionary<int, int> dictionary = new Dictionary<int, int>();
		foreach (CpuPhysicalCore item in physicalCores)
		{
			int num = 0;
			foreach (CpuLogicalProcessor processor in topo.Processors)
			{
				if (item.LogicalCpus.Contains(processor.Number) && processor.EfficiencyClass > num)
				{
					num = processor.EfficiencyClass;
				}
			}
			dictionary[item.Index] = num;
		}
		int maxEff = dictionary.Values.Max();
		int num2 = dictionary.Values.Min();
		if (maxEff <= num2)
		{
			return (IsHybrid: false, PCores: physicalCores.Count, ECores: 0);
		}
		int num3 = dictionary.Values.Count((int v) => v == maxEff);
		int num4 = physicalCores.Count - num3;
		return (IsHybrid: num3 > 0 && num4 > 0, PCores: num3, ECores: num4);
	}

	public CoreParkingTopologyDto BuildTopologyDto(bool includeLiveParking = true)
	{
		return BuildTopologyDto(CpuTopology.Current, includeLiveParking);
	}

	public CoreParkingTopologyDto BuildTopologyDto(CpuTopology current, bool includeLiveParking = true)
	{
		if (current == null || !current.IsDetected)
		{
			return new CoreParkingTopologyDto
			{
				CpuName = current?.CpuName ?? string.Empty,
				TopologyValid = false,
				TotalPhysicalCores = 0,
				TotalLogicalProcessors = Math.Max(0, current?.LogicalCount ?? 0),
				ClusterCount = 0,
				IsHybrid = false,
				PCoreCount = 0,
				ECoreCount = 0,
				SmtEnabled = false,
				ActiveLogicalCount = 0,
				ParkedLogicalCount = 0,
				LogicalParkedFlags = new List<bool>()
			};
		}
		(bool IsHybrid, int PCores, int ECores) tuple = AnalyzeEfficiencyClasses(current);
		bool item = tuple.IsHybrid;
		int item2 = tuple.PCores;
		int item3 = tuple.ECores;
		List<bool> list = new List<bool>();
		int num = 0;
		int num2 = 0;
		if (includeLiveParking && OperatingSystem.IsWindows())
		{
			try
			{
				try { list = current.ReadLiveParking(); } catch (Exception) { list.Clear(); }
                if (list.Count == current.LogicalCount)
                {
                    num = list.Count(x=>x);
                    num2 = list.Count - num;
                }
                else
                {
                list.Clear();
                string[] array = (from n in new PerformanceCounterCategory("Processor Information").GetInstanceNames()
					where n.Contains(',') && !n.EndsWith("_Total", StringComparison.OrdinalIgnoreCase)
					select n).OrderBy(delegate(string n)
				{
					string[] array2 = n.Split(',');
					int result;
					int num3 = ((array2.Length != 0 && int.TryParse(array2[0], out result)) ? result : 0);
					int result2;
					int num4 = ((array2.Length > 1 && int.TryParse(array2[1], out result2)) ? result2 : 0);
					return num3 * 1024 + num4;
				}).ToArray();
				foreach (string instanceName in array)
				{
					using PerformanceCounter performanceCounter = new PerformanceCounter("Processor Information", "Parking Status", instanceName, readOnly: true);
					bool flag = performanceCounter.NextValue() >= 0.5f;
					list.Add(flag);
					if (flag)
					{
						num++;
					}
					else
					{
						num2++;
					}
				}
                if(list.Count != current.LogicalCount) { list.Clear(); num = num2 = 0; }
                }
            }
            catch
            {
                list.Clear();
                num2 = 0;
				num = 0;
			}
		}
		else
		{
			num2 = current.LogicalCount;
		}
		return new CoreParkingTopologyDto
		{
			CpuName = current.CpuName,
			TopologyValid = true,
			TotalPhysicalCores = current.PhysicalCoreCount,
			TotalLogicalProcessors = Math.Max(1, current.LogicalCount),
			ClusterCount = Math.Max(1, current.Clusters.Count),
			IsHybrid = item,
			PCoreCount = item2,
			ECoreCount = item3,
			SmtEnabled = current.SmtEnabled,
			ActiveLogicalCount = num2,
			ParkedLogicalCount = num,
			LogicalParkedFlags = list
		};
	}

	public CoreParkingStatusDto ReadStatus()
	{
		return ReadStatus(includeLiveParking: true);
	}

	public CoreParkingStatusDto ReadStatus(bool includeLiveParking, bool isOnBattery = false, string preset = "all", bool enabled = false)
	{
		CoreParkingTopologyDto coreParkingTopologyDto = BuildTopologyDto(includeLiveParking);
		PendingRollbackState? pending;
		lock (_rollbackGate)
		{
			pending = _pendingRollback;
		}
		CoreParkingStatusDto coreParkingStatusDto = new CoreParkingStatusDto
		{
			Supported = OperatingSystem.IsWindows() && coreParkingTopologyDto.TopologyValid && coreParkingTopologyDto.TotalPhysicalCores >= 1,
			ActivePowerSource = (isOnBattery ? "dc" : "ac"),
			Preset = (string.IsNullOrWhiteSpace(preset) ? "all" : preset),
			Enabled = enabled,
			Topology = coreParkingTopologyDto,
			HasPendingRollback = (pending != null),
			UnrestoredSlots = (pending?.UnrestoredLabels ?? Array.Empty<string>())
		};
		if (!coreParkingTopologyDto.TopologyValid || coreParkingTopologyDto.TotalPhysicalCores < 1)
		{
			coreParkingStatusDto.Supported = false;
			coreParkingStatusDto.Message = "尚未读取到有效的处理器核心拓扑";
			return coreParkingStatusDto;
		}
		if (!OperatingSystem.IsWindows() || !TryGetActiveScheme(out var scheme))
		{
			coreParkingStatusDto.Supported = false;
			coreParkingStatusDto.Message = "无法读取当前 Windows 电源方案";
			return coreParkingStatusDto;
		}
		coreParkingStatusDto.ActiveSchemeGuid = scheme.ToString("D");
		coreParkingStatusDto.Ac = ReadPowerSourceValues(scheme, isDc: false, coreParkingTopologyDto);
		coreParkingStatusDto.Dc = ReadPowerSourceValues(scheme, isDc: true, coreParkingTopologyDto);
		return coreParkingStatusDto;
	}

	public (bool Ok, string Message, CoreParkingStatusDto Status) Apply(string powerSource, int maxCores, int maxPCores, int maxECores, string preset, bool enabled = true)
	{
		lock (_schemeWriteGate) return ApplyLocked(powerSource, maxCores, maxPCores, maxECores, preset, enabled);
	}

	private (bool Ok, string Message, CoreParkingStatusDto Status) ApplyLocked(string powerSource, int maxCores, int maxPCores, int maxECores, string preset, bool enabled = true)
	{
		CoreParkingTopologyDto coreParkingTopologyDto = BuildTopologyDto(includeLiveParking: false);
		if (!coreParkingTopologyDto.TopologyValid || coreParkingTopologyDto.TotalPhysicalCores < 1)
		{
			return (Ok: false, Message: "尚未确认有效的处理器核心拓扑，已拒绝写入软关核策略", Status: ReadStatus(includeLiveParking: false));
		}
		if (!OperatingSystem.IsWindows() || !TryGetActiveScheme(out var schemeGuid))
		{
			return (Ok: false, Message: "无法获取当前活动电源方案", Status: ReadStatus(includeLiveParking: false));
		}
		bool flag = string.Equals(powerSource, "dc", StringComparison.OrdinalIgnoreCase);
		var (okPlan, planErr, num3, num4) = ComputeTargetPercentages(coreParkingTopologyDto, maxCores, maxPCores, maxECores, preset);
		if (!okPlan)
		{
			return (Ok: false, Message: planErr, Status: ReadStatus(includeLiveParking: false, flag, preset, enabled));
		}
		var exec = ApplySchemeValuesCore(
			schemeGuid,
			flag,
			coreParkingTopologyDto,
			num3,
			num4,
			(Guid s, Guid k, bool dc, out uint v) => ReadValue(s, k, dc, out v),
			(Guid s, Guid k, bool dc, uint v) => WriteValue(s, k, dc, v),
			(Guid s) => PowerSetActiveScheme(IntPtr.Zero, ref s) == 0,
			sleepOnSuccess: true, isCurrentScheme: IsCurrentScheme);
		return (Ok: exec.Ok, Message: exec.Message, Status: ReadStatus(includeLiveParking: true, flag, preset, enabled));
	}

	public static (bool Ok, string Error, int TargetPPct, int TargetCoresOrEPct) ComputeTargetPercentages(CoreParkingTopologyDto topo, int maxCores, int maxPCores, int maxECores, string preset)
	{
		if (topo == null || !topo.TopologyValid || topo.TotalPhysicalCores < 1)
		{
			return (false, "尚未确认有效的处理器核心拓扑，已拒绝写入软关核策略", 100, 100);
		}
		string normPreset = (preset ?? "custom").Trim().ToLowerInvariant();
		if (topo.IsHybrid)
		{
			if (topo.PCoreCount < 1 || topo.ECoreCount < 1 || topo.PCoreCount + topo.ECoreCount != topo.TotalPhysicalCores)
			{
				return (false, "混合处理器核心拓扑不完整，已拒绝写入软关核策略", 100, 100);
			}
			int targetP;
			int targetE;
			if (normPreset == "all")
			{
				targetP = topo.PCoreCount;
				targetE = topo.ECoreCount;
			}
			else if (normPreset == "p_only")
			{
				targetP = topo.PCoreCount;
				targetE = 0;
			}
			else if (maxCores > 0 && maxPCores == 0 && maxECores == 0)
            {
                // Old total-only profiles may predate Windows reporting efficiency classes.
                (targetP,targetE) = AllocateHybridBudget(maxCores, topo.PCoreCount, topo.ECoreCount);
            }
            else if (normPreset == "eco_6" || normPreset == "battery_4")
			{
				int budget = (maxCores > 0) ? Math.Min(topo.TotalPhysicalCores, maxCores) : Math.Min(topo.TotalPhysicalCores, (normPreset == "eco_6") ? 6 : 4);
				if (maxPCores > 0 && maxECores >= 0 && maxPCores <= topo.PCoreCount && maxECores <= topo.ECoreCount && maxPCores + maxECores <= budget)
				{
					targetP = Math.Clamp(maxPCores, MinAllowedCores(topo.PCoreCount), topo.PCoreCount);
					targetE = Math.Clamp(maxECores, 0, topo.ECoreCount);
				}
				else
				{
					(targetP, targetE) = AllocateHybridBudget(budget, topo.PCoreCount, topo.ECoreCount);
				}
			}
			else
			{
				targetP = ((maxPCores <= 0) ? topo.PCoreCount : Math.Clamp(maxPCores, MinAllowedCores(topo.PCoreCount), topo.PCoreCount));
				targetE = ((maxECores < 0) ? topo.ECoreCount : Math.Clamp(maxECores, 0, topo.ECoreCount));
				if (maxCores > 0 && maxCores < topo.TotalPhysicalCores && targetP + targetE > maxCores)
				{
					return (false, "大小核分配之和超出目标总核数上限，未写入", 100, 100);
				}
			}
			int pPct = CoresToPercent(targetP, topo.PCoreCount);
			int ePct = ECoresToPercent(targetE, topo.ECoreCount);
			return (true, string.Empty, pPct, ePct);
		}
		int targetHomogeneous = ((normPreset == "all" || maxCores <= 0) ? topo.TotalPhysicalCores : maxCores);
		int pct = CoresToPercent(targetHomogeneous, topo.TotalPhysicalCores);
		return (true, string.Empty, 100, pct);
	}

	public delegate bool SchemeReadDelegate(Guid scheme, Guid setting, bool isDc, out uint value);

	public delegate bool SchemeWriteDelegate(Guid scheme, Guid setting, bool isDc, uint value);

	public (bool Ok, string Message, bool HasPendingRollback, string[] UnrestoredSlots) ApplySchemeValuesCore(
		Guid schemeGuid,
		bool isDc,
		CoreParkingTopologyDto topo,
		int targetPPct,
		int targetCoresOrEPct,
		SchemeReadDelegate readFn,
		SchemeWriteDelegate writeFn,
		Func<Guid, bool> activateFn,
		bool sleepOnSuccess = false, Func<Guid, bool>? isCurrentScheme = null)
	{
		lock (_schemeWriteGate) return ApplySchemeValuesCoreLocked(schemeGuid, isDc, topo, targetPPct, targetCoresOrEPct, readFn, writeFn, activateFn, sleepOnSuccess, isCurrentScheme);
	}

	private (bool Ok, string Message, bool HasPendingRollback, string[] UnrestoredSlots) ApplySchemeValuesCoreLocked(
		Guid schemeGuid,
		bool isDc,
		CoreParkingTopologyDto topo,
		int targetPPct,
		int targetCoresOrEPct,
		SchemeReadDelegate readFn,
		SchemeWriteDelegate writeFn,
		Func<Guid, bool> activateFn,
		bool sleepOnSuccess = false, Func<Guid, bool>? isCurrentScheme = null)
	{
		// A prior incomplete rollback must not be overwritten by a new transaction.
		if (_pendingRollback is { } prior)
		{
			if (prior.SchemeGuid != schemeGuid || prior.IsDc != isDc)
				return (false, "另一供电方案仍有待核对的恢复记录", true, GetUnrestoredSlotsSnapshot());
			var old = ExecuteAndVerifyRollback(schemeGuid, isDc, prior.Slots, readFn, writeFn, activateFn,
				"重试恢复原设置", isCurrentScheme, prior.ActivationDebt);
			if (old.HasPendingRollback || !old.Ok) return old;
		}
		if (isCurrentScheme != null && !isCurrentScheme(schemeGuid))
			return (false, "当前活动方案已变化或无法核实，未写入", false, Array.Empty<string>());
		bool hasMin0 = readFn(schemeGuid, CpMinCoresGuid, isDc, out var origMin0);
		bool hasMax0 = readFn(schemeGuid, CpMaxCoresGuid, isDc, out var origMax0);
		bool hasMin1 = readFn(schemeGuid, CpMinCores1Guid, isDc, out var origMin1);
		bool hasMax1 = readFn(schemeGuid, CpMaxCores1Guid, isDc, out var origMax1);
		if (!hasMin0 || !hasMax0 || (topo.IsHybrid && (!hasMin1 || !hasMax1)))
		{
			return (false, "无法读取原电源方案，未写入。", HasPendingRollbackSnapshot(), GetUnrestoredSlotsSnapshot());
		}

		uint writePrimary = (uint)Math.Clamp(targetCoresOrEPct, 0, 100);
		// Some 358H firmware exposes a flat efficiency class. Apply the same
        // percentage to both power-policy slots if Windows exposes both; never invent core IDs.
        bool mirrorFlat = !topo.IsHybrid && Is358H(topo) && hasMin1 && hasMax1;
        uint writeSecondary = mirrorFlat ? writePrimary : (uint)Math.Clamp(targetPPct, 0, 100);
		// A status notification is not a new write request. The freshly read selected
		// AC/DC slots already prove the desired plan when equal; do not reactivate it.
		bool changed = origMax0 != writePrimary || origMin0 != writePrimary ||
			((topo.IsHybrid || mirrorFlat) && (origMax1 != writeSecondary || origMin1 != writeSecondary));
		if (!changed)
		{
			return (true, "软关核设置已一致，无需重复写入或激活电源方案", HasPendingRollbackSnapshot(), GetUnrestoredSlotsSnapshot());
		}
		var plan = new List<RollbackSlot> {
			new(CpMaxCoresGuid, topo.IsHybrid ? "E核上限" : "核心上限", origMax0, writePrimary),
			new(CpMinCoresGuid, topo.IsHybrid ? "E核下限" : "核心下限", origMin0, writePrimary)
		};
		if (topo.IsHybrid || mirrorFlat)
		{
			plan.Add(new(CpMaxCores1Guid, "P核上限", origMax1, writeSecondary));
			plan.Add(new(CpMinCores1Guid, "P核下限", origMin1, writeSecondary));
		}
		var owned = new List<RollbackSlot>();
		bool verified = true;
		bool Current() => isCurrentScheme == null || isCurrentScheme(schemeGuid);
		foreach (var slot in plan)
		{
			if (!Current() || !readFn(schemeGuid, slot.Setting, isDc, out var observed) || observed != slot.OriginalValue)
			{ verified = false; break; }
			if (slot.OriginalValue == slot.AppliedValue) continue;
			if (!writeFn(schemeGuid, slot.Setting, isDc, slot.AppliedValue))
			{
				// An error code is not proof of no side effect. Read that exact attempted
				// setting, but never assign ownership to an unacknowledged write.
				owned.Add(slot with { Accepted = false });
				verified = false; break;
			}
			owned.Add(slot);
		}
		verified = verified && Current() && activateFn(schemeGuid) && Current()
			&& plan.All(slot => readFn(schemeGuid, slot.Setting, isDc, out var v) && v == slot.AppliedValue);
		if (!verified)
		{
			var undo = ExecuteAndVerifyRollback(schemeGuid, isDc, owned.ToArray(), readFn, writeFn, activateFn,
				"软关核写入后校验失败", isCurrentScheme);
			return (false, undo.Message, undo.HasPendingRollback, undo.UnrestoredSlots);
		}

		ClearMatchingPendingRollback(schemeGuid, isDc);
		if (sleepOnSuccess)
		{
			Thread.Sleep(120);
		}
		string pwrLabel = (isDc ? "电池" : "插电");
		string summary = (topo.IsHybrid
			? $"P核 {PercentToCores(targetPPct, topo.PCoreCount)}/{topo.PCoreCount} · E核 {PercentToECores(targetCoresOrEPct, topo.ECoreCount)}/{topo.ECoreCount} ({targetCoresOrEPct}%)"
			: $"{PercentToCores(targetCoresOrEPct, topo.TotalPhysicalCores)}/{topo.TotalPhysicalCores} 核 ({targetCoresOrEPct}%)");
		return (true, $"已保存{pwrLabel}停泊目标：{summary}，实际状态见实时读数", HasPendingRollbackSnapshot(), GetUnrestoredSlotsSnapshot());
	}

	private (bool Ok, string Message, bool HasPendingRollback, string[] UnrestoredSlots) ExecuteAndVerifyRollback(
		Guid schemeGuid,
		bool isDc,
		RollbackSlot[] slots,
		SchemeReadDelegate readFn,
		SchemeWriteDelegate writeFn,
		Func<Guid, bool> activateFn,
		string reasonPrefix, Func<Guid, bool>? isCurrentScheme, bool activationDebt = false)
	{
		// Only a successfully written, still-owned slot may be compensated. A failed or
		// never attempted write grants no ownership, even if another writer chose our value.
		var remaining = new List<RollbackSlot>();
		var labels = new List<string>();
		var conflicts = new List<string>();
		bool Current() => isCurrentScheme == null || isCurrentScheme(schemeGuid);
		foreach (var slot in slots.Reverse())
		{
			uint observed = 0;
			bool readable = readFn(schemeGuid, slot.Setting, isDc, out observed);
			if (readable && observed == slot.OriginalValue) continue;
			if (readable && observed != slot.AppliedValue)
			{
				conflicts.Add(slot.Label); // External owner: irrevocably release this slot.
				continue;
			}
			if (!slot.Accepted)
			{
				remaining.Add(slot);
				labels.Add($"{slot.Label}(未获写入回执，{(readable ? "当前" + observed + "%" : "读取失败")}，归属待核对；不自动回写)");
				continue;
			}
			if (readable && Current())
			{
				bool accepted = writeFn(schemeGuid, slot.Setting, isDc, slot.OriginalValue);
				// A failed compensation ACK may still have committed. Always check the
				// exact owned slot; remember activation debt if it changed or is unknown.
				readable = readFn(schemeGuid, slot.Setting, isDc, out observed);
				if (accepted || !readable || observed == slot.OriginalValue) activationDebt = true;
				if (readable && observed == slot.OriginalValue) continue;
				if (readable && observed != slot.AppliedValue) { conflicts.Add(slot.Label); continue; }
			}
			remaining.Add(slot);
			labels.Add($"{slot.Label}(当前{(readable ? observed + "%" : "方案变化/读取失败")}/应为{slot.OriginalValue}%)");
		}
		// Never switch Windows back to an old scheme. Activation is only for our actual
		// restoration writes on the still-current plan; unknown state stays pending.
		if (activationDebt)
		{
			if (Current() && activateFn(schemeGuid) && Current()) activationDebt = false;
			else labels.Add("电源方案激活未确认");
		}
		string conflict = conflicts.Count == 0 ? "" : "；其他程序已改动，保留现值：" + string.Join("、", conflicts);
		if (labels.Count == 0)
		{
			ClearMatchingPendingRollback(schemeGuid, isDc);
			string outcome = slots.All(x => !x.Accepted) && conflicts.Count == 0
				? "未获得写入所有权；已核验尝试槽位仍为原值，未回写" :
				(conflicts.Count == 0 ? "已自动恢复原设置" : "已停止回写有冲突的槽位");
			return (conflicts.Count == 0, $"{reasonPrefix}，{outcome}{conflict}", false, Array.Empty<string>());
		}
		string[] unrestored = labels.ToArray();
		lock (_rollbackGate)
			_pendingRollback = new(schemeGuid, isDc, remaining.ToArray(), unrestored, activationDebt);
		return (false, $"{reasonPrefix}，且自动恢复未完成（未恢复槽位：{string.Join("、", unrestored)}）{conflict}；已保留回滚记录可重试", true, unrestored);
	}

	public (bool Ok, string Message, CoreParkingStatusDto Status) RetryPendingRollback()
	{
		lock (_schemeWriteGate) return RetryPendingRollbackLocked();
	}

	private (bool Ok, string Message, CoreParkingStatusDto Status) RetryPendingRollbackLocked()
	{
		PendingRollbackState? pending;
		lock (_rollbackGate)
		{
			pending = _pendingRollback;
		}
		if (pending == null)
		{
			return (true, "当前没有待重试的软关核恢复记录", ReadStatus(includeLiveParking: false));
		}
		var res = ExecuteAndVerifyRollback(
			pending.SchemeGuid,
			pending.IsDc,
			pending.Slots,
			(Guid s, Guid k, bool dc, out uint v) => ReadValue(s, k, dc, out v),
			(Guid s, Guid k, bool dc, uint v) => WriteValue(s, k, dc, v),
			(Guid s) => PowerSetActiveScheme(IntPtr.Zero, ref s) == 0,
			"重试恢复原设置", IsCurrentScheme, pending.ActivationDebt);
		if (res.Ok && !res.HasPendingRollback)
		{
			return (true, "已成功恢复原电源方案软关核设置", ReadStatus(includeLiveParking: true, pending.IsDc));
		}
		return (false, res.Message, ReadStatus(includeLiveParking: true, pending.IsDc));
	}

	private void ClearMatchingPendingRollback(Guid schemeGuid, bool isDc)
	{
		lock (_rollbackGate)
		{
			if (_pendingRollback != null && _pendingRollback.SchemeGuid == schemeGuid && _pendingRollback.IsDc == isDc)
			{
				_pendingRollback = null;
			}
		}
	}

	private bool HasPendingRollbackSnapshot()
	{
		lock (_rollbackGate)
		{
			return _pendingRollback != null;
		}
	}

	private string[] GetUnrestoredSlotsSnapshot()
	{
		lock (_rollbackGate)
		{
			return _pendingRollback?.UnrestoredLabels ?? Array.Empty<string>();
		}
	}

	public (bool Ok, string Message, CoreParkingStatusDto Status) ResetAll()
	{
		lock (_schemeWriteGate) return ResetAllLocked();
	}

	private (bool Ok, string Message, CoreParkingStatusDto Status) ResetAllLocked()
	{
		if (!OperatingSystem.IsWindows() || !TryGetActiveScheme(out var schemeGuid))
		{
			return (Ok: false, Message: "无法获取当前活动电源方案", Status: ReadStatus(includeLiveParking: false));
		}
		CoreParkingTopologyDto topo = BuildTopologyDto(includeLiveParking: false);
		bool flag = true;
		List<string> failedSlots = new List<string>();
		bool[] array = new bool[2] { false, true };
		foreach (bool isDc in array)
		{
			string pwr = isDc ? "电池" : "插电";
			bool wMax0 = WriteValue(schemeGuid, CpMaxCoresGuid, isDc, 100u);
			bool wMin0 = WriteValue(schemeGuid, CpMinCoresGuid, isDc, 100u);
			bool wMax1 = WriteValue(schemeGuid, CpMaxCores1Guid, isDc, 100u);
			bool wMin1 = WriteValue(schemeGuid, CpMinCores1Guid, isDc, 100u);
			flag &= wMax0 && wMin0 && (!topo.IsHybrid || (wMax1 && wMin1));
			if (!ReadValue(schemeGuid, CpMaxCoresGuid, isDc, out var rMax0) || rMax0 != 100u) failedSlots.Add($"{pwr}核心上限");
			if (!ReadValue(schemeGuid, CpMinCoresGuid, isDc, out var rMin0) || rMin0 != 100u) failedSlots.Add($"{pwr}核心下限");
			if (topo.IsHybrid)
			{
				if (!ReadValue(schemeGuid, CpMaxCores1Guid, isDc, out var rMax1) || rMax1 != 100u) failedSlots.Add($"{pwr}P核上限");
				if (!ReadValue(schemeGuid, CpMinCores1Guid, isDc, out var rMin1) || rMin1 != 100u) failedSlots.Add($"{pwr}P核下限");
			}
		}
		bool activated = IsCurrentScheme(schemeGuid) && PowerSetActiveScheme(IntPtr.Zero, ref schemeGuid) == 0 && IsCurrentScheme(schemeGuid);
		flag &= activated && failedSlots.Count == 0;
		if (flag)
		{
			lock (_rollbackGate)
			{
				_pendingRollback = null;
			}
			Thread.Sleep(120);
		}
		string msg = flag
			? "已恢复插电/电池全部核心活跃（100%）"
			: (failedSlots.Count > 0 ? $"恢复全核未全部生效（未恢复：{string.Join("、", failedSlots)}）" : "恢复全核时电源方案激活失败");
		return (Ok: flag, Message: msg, Status: ReadStatus(includeLiveParking: true));
	}

	private static CoreParkingPowerValues ReadPowerSourceValues(Guid scheme, bool isDc, CoreParkingTopologyDto topo)
	{
		uint value;
		int minCoresPct = (int)(ReadValue(scheme, CpMinCoresGuid, isDc, out value) ? Math.Clamp(value, 0u, 100u) : 0);
		uint value2;
		int num = (int)(ReadValue(scheme, CpMaxCoresGuid, isDc, out value2) ? Math.Clamp(value2, 0u, 100u) : 100);
		uint value3;
		int minPCoresPct = (int)(ReadValue(scheme, CpMinCores1Guid, isDc, out value3) ? Math.Clamp(value3, 0u, 100u) : 0);
		uint value4;
		int num2 = (int)(ReadValue(scheme, CpMaxCores1Guid, isDc, out value4) ? Math.Clamp(value4, 0u, 100u) : 100);
		if (!topo.TopologyValid || topo.TotalPhysicalCores < 1)
		{
			return new CoreParkingPowerValues
			{
				MinCoresPct = minCoresPct,
				MaxCoresPct = num,
				MinPCoresPct = minPCoresPct,
				MaxPCoresPct = num2,
				MaxCores = 0,
				MaxPCores = 0,
				MaxECores = 0
			};
		}
		int maxP = (topo.IsHybrid ? PercentToCores(num2, topo.PCoreCount) : topo.TotalPhysicalCores);
		int maxE = (topo.IsHybrid ? PercentToECores(num, topo.ECoreCount) : 0);
		return new CoreParkingPowerValues
		{
			MinCoresPct = minCoresPct,
			MaxCoresPct = num,
			MinPCoresPct = minPCoresPct,
			MaxPCoresPct = num2,
			MaxCores = (topo.IsHybrid ? (maxP + maxE) : PercentToCores(num, topo.TotalPhysicalCores)),
			MaxPCores = maxP,
			MaxECores = maxE
		};
	}

	private static bool IsCurrentScheme(Guid expected) => TryGetActiveScheme(out var current) && current == expected;

	private static bool TryGetActiveScheme(out Guid scheme)
	{
		scheme = Guid.Empty;
		nint activePolicyGuid = IntPtr.Zero;
		try
		{
			if (PowerGetActiveScheme(IntPtr.Zero, out activePolicyGuid) != 0 || activePolicyGuid == IntPtr.Zero)
			{
				return false;
			}
			scheme = Marshal.PtrToStructure<Guid>(activePolicyGuid);
			return scheme != Guid.Empty;
		}
		catch
		{
			return false;
		}
		finally
		{
			if (activePolicyGuid != IntPtr.Zero)
			{
				LocalFree(activePolicyGuid);
			}
		}
	}

	private static bool ReadValueIndex(Guid scheme, Guid setting, bool isDc, out uint value)
	{
		return ReadValue(scheme, setting, isDc, out value);
	}

	private static bool ReadValue(Guid scheme, Guid setting, bool isDc, out uint value)
	{
		Guid subGroupOfPowerSettingsGuid = SubProcessorGuid;
		return (isDc ? PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref subGroupOfPowerSettingsGuid, ref setting, out value) : PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref subGroupOfPowerSettingsGuid, ref setting, out value)) == 0;
	}

	private static bool WriteValue(Guid scheme, Guid setting, bool isDc, uint value)
	{
		Guid subGroupOfPowerSettingsGuid = SubProcessorGuid;
		return (isDc ? PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subGroupOfPowerSettingsGuid, ref setting, value) : PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subGroupOfPowerSettingsGuid, ref setting, value)) == 0;
	}
}
