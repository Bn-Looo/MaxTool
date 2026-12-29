using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaxTool.Core.Scheduling;

public sealed class CpuScheduleSettings
{
	public bool CoreRangeOn { get; set; }

	public List<int> CoreCpus { get; set; } = new List<int>();


	public bool CoreIsolation { get; set; }

	public bool RenderAffinityOn { get; set; }

	public string AffinityMode { get; set; } = "auto";


	public List<int> AffinityPhysicalCpus { get; set; } = new List<int>();


	public bool FullCoreAvoid { get; set; }

	public string PriorityClass { get; set; } = "leave";


	public bool GameThreadBoost { get; set; }

	public string CorePolicy { get; set; } = "hard";


	public string SoftCpuSetMode { get; set; } = "unchanged";


	public List<int> SoftCpus { get; set; } = new List<int>();


	public List<int> ReservedCoreIndices { get; set; } = new List<int>();


	internal bool HasAffinityPlan
	{
		get
		{
			if (!CoreRangeOn && !RenderAffinityOn && !(SoftCpuSetMode != "unchanged"))
			{
				return ReservedCoreIndices.Count != 0;
			}
			return true;
		}
	}

	public long ConfigRevision { get; set; }

	public string? TopologyShape { get; set; }

	public DateTimeOffset? UpdatedAtUtc { get; set; }

	[JsonExtensionData]
	public Dictionary<string, JsonElement>? AdditionalFields { get; set; }

	public CpuScheduleSettings Clone()
	{
		CpuScheduleSettings obj = (CpuScheduleSettings)MemberwiseClone();
		List<int> coreCpus = CoreCpus;
		int count = coreCpus.Count;
		List<int> list = new List<int>(count);
		CollectionsMarshal.SetCount(list, count);
		Span<int> span = CollectionsMarshal.AsSpan(list);
		int num = 0;
		Span<int> span2 = CollectionsMarshal.AsSpan(coreCpus);
		span2.CopyTo(span.Slice(num, span2.Length));
		num += span2.Length;
		obj.CoreCpus = list;
		List<int> affinityPhysicalCpus = AffinityPhysicalCpus;
		num = affinityPhysicalCpus.Count;
		list = new List<int>(num);
		CollectionsMarshal.SetCount(list, num);
		span2 = CollectionsMarshal.AsSpan(list);
		count = 0;
		span = CollectionsMarshal.AsSpan(affinityPhysicalCpus);
		span.CopyTo(span2.Slice(count, span.Length));
		count += span.Length;
		obj.AffinityPhysicalCpus = list;
		List<int> softCpus = SoftCpus;
		count = softCpus.Count;
		list = new List<int>(count);
		CollectionsMarshal.SetCount(list, count);
		span = CollectionsMarshal.AsSpan(list);
		num = 0;
		span2 = CollectionsMarshal.AsSpan(softCpus);
		span2.CopyTo(span.Slice(num, span2.Length));
		num += span2.Length;
		obj.SoftCpus = list;
		List<int> reservedCoreIndices = ReservedCoreIndices;
		num = reservedCoreIndices.Count;
		list = new List<int>(num);
		CollectionsMarshal.SetCount(list, num);
		span2 = CollectionsMarshal.AsSpan(list);
		count = 0;
		span = CollectionsMarshal.AsSpan(reservedCoreIndices);
		span.CopyTo(span2.Slice(count, span.Length));
		count += span.Length;
		obj.ReservedCoreIndices = list;
		obj.AdditionalFields = ((AdditionalFields == null) ? null : new Dictionary<string, JsonElement>(AdditionalFields));
		return obj;
	}

	internal CpuScheduleSettings ForDisplay()
	{
		CpuScheduleSettings cpuScheduleSettings = Clone();
		cpuScheduleSettings.AdditionalFields = null;
		return cpuScheduleSettings;
	}

	public void Normalize(int logicalCount)
	{
		CoreCpus = CoreCpus.Distinct().Order().ToList();
		AffinityPhysicalCpus = AffinityPhysicalCpus.Distinct().Order().ToList();
		AffinityMode = AffinityMode.ToLowerInvariant();
		CorePolicy = CorePolicy.ToLowerInvariant();
		SoftCpuSetMode = SoftCpuSetMode.ToLowerInvariant();
		SoftCpus = SoftCpus.Distinct().Order().ToList();
		ReservedCoreIndices = ReservedCoreIndices.Distinct().Order().ToList();
		PriorityClass = PriorityClass.ToLowerInvariant();
	}

	internal bool IsValid()
	{
		bool flag = CpuIds(CoreCpus) && CpuIds(AffinityPhysicalCpus) && CpuIds(SoftCpus) && CpuIds(ReservedCoreIndices) && ReservedCoreIndices.All((int i) => i < 4096) && CpuScheduleStore.IsRevision(ConfigRevision);
		if (flag)
		{
			string? text = AffinityMode?.ToLowerInvariant();
			flag = ((text == "manual" || text == "auto") ? true : false);
		}
		bool flag2 = flag;
		if (flag2)
		{
			bool flag3;
			switch (CorePolicy?.ToLowerInvariant())
			{
			case "hard":
			case "soft":
			case "system-default":
			case "hard-default":
				flag3 = true;
				break;
			default:
				flag3 = false;
				break;
			}
			flag2 = flag3;
		}
		bool flag4 = flag2;
		if (flag4)
		{
			bool flag5;
			switch (SoftCpuSetMode?.ToLowerInvariant())
			{
			case "unchanged":
			case "select":
			case "default":
				flag5 = true;
				break;
			default:
				flag5 = false;
				break;
			}
			flag4 = flag5;
		}
		bool flag6 = flag4;
		if (flag6)
		{
			bool flag7;
			switch (PriorityClass?.ToLowerInvariant())
			{
			case "high":
			case "above-normal":
			case "normal":
			case "low":
			case "leave":
				flag7 = true;
				break;
			default:
				flag7 = false;
				break;
			}
			flag6 = flag7;
		}
		if (flag6)
		{
			if (TopologyShape != null)
			{
				if (TopologyShape.Length == 64)
				{
					return TopologyShape.All(Uri.IsHexDigit);
				}
				return false;
			}
			return true;
		}
		return false;
		static bool CpuIds(List<int>? ids)
		{
			if (ids != null && ids.Count <= 4096)
			{
				return ids.All((int i) => i >= 0 && i < 4194304);
			}
			return false;
		}
	}
}
