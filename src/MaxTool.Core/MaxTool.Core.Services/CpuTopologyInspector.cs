using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace MaxTool.Core.Services;

public static class CpuTopologyInspector
{
	private readonly record struct Layout(int Physical, int Logical, int Clusters, int CacheMb, string CacheNote, uint[] AllIds);

	private const string QuietHint = "闲置核 CC6 深睡 + EPP 稳压";

	private const string PlainHint = "闲置核休眠 + EPP 稳压";

	private static readonly Lazy<CpuTopologySnapshot> HostSnapshot = new Lazy<CpuTopologySnapshot>(ReadHost);

	public static CpuTopologySnapshot GetCurrent()
	{
		return HostSnapshot.Value;
	}

	public static CpuTopologySnapshot Analyze(IReadOnlyList<CpuSetCoreDescriptor> descriptors, IReadOnlyList<int>? l3CacheSizesKb = null)
	{
		if (descriptors == null || descriptors.Count == 0)
		{
			return BlankSnapshot();
		}
		List<CpuSetCoreDescriptor> list = new List<CpuSetCoreDescriptor>(descriptors);
		list.Sort(delegate(CpuSetCoreDescriptor left, CpuSetCoreDescriptor right)
		{
			int num4 = left.Group.CompareTo(right.Group);
			if (num4 != 0)
			{
				return num4;
			}
			int num5 = left.CoreIndex.CompareTo(right.CoreIndex);
			return (num5 != 0) ? num5 : left.LogicalProcessorIndex.CompareTo(right.LogicalProcessorIndex);
		});
		List<List<CpuSetCoreDescriptor>> list2 = new List<List<CpuSetCoreDescriptor>>();
		foreach (CpuSetCoreDescriptor item in list)
		{
			object? obj = ((list2.Count > 0) ? list2[list2.Count - 1][0] : null);
			CpuSetCoreDescriptor? cpuSetCoreDescriptor = (CpuSetCoreDescriptor?)obj;
			if ((object?)cpuSetCoreDescriptor == null || cpuSetCoreDescriptor.Group != item.Group || cpuSetCoreDescriptor.CoreIndex != item.CoreIndex)
			{
				list2.Add(new List<CpuSetCoreDescriptor>());
			}
			list2[list2.Count - 1].Add(item);
		}
		List<byte> list3 = DistinctSorted(list.ConvertAll((CpuSetCoreDescriptor item) => item.EfficiencyClass));
		List<byte> list4 = DistinctSorted(list.ConvertAll((CpuSetCoreDescriptor item) => item.LastLevelCacheIndex));
		int num = ((l3CacheSizesKb != null && l3CacheSizesKb.Count > 0) ? l3CacheSizesKb.Sum() : 0);
		int num2 = ((num >= 1024) ? ((int)Math.Round((double)num / 1024.0)) : 0);
		int num3 = Math.Max(list4.Count, l3CacheSizesKb?.Count ?? 0);
		if (num3 < 1)
		{
			num3 = 1;
		}
		HashSet<uint> hashSet = new HashSet<uint>();
		List<uint> list5 = new List<uint>();
		foreach (CpuSetCoreDescriptor item2 in list)
		{
			if (hashSet.Add(item2.CpuSetId))
			{
				list5.Add(item2.CpuSetId);
			}
		}
		Layout layout = new Layout(list2.Count, list.Count, num3, num2, (num2 > 0) ? $" · {num2}MB L3" : string.Empty, list5.ToArray());
		if (list3.Count >= 2)
		{
			return HybridShape(list2, list3[list3.Count - 1], layout);
		}
		if (list4.Count >= 2 || (l3CacheSizesKb != null && l3CacheSizesKb.Count >= 2 && layout.Physical >= 12))
		{
			return DualShape(list, list2, list4, layout);
		}
		return SingleShape(list2, layout);
	}

	private static List<byte> DistinctSorted(List<byte> values)
	{
		SortedSet<byte> sortedSet = new SortedSet<byte>();
		foreach (byte value in values)
		{
			sortedSet.Add(value);
		}
		return new List<byte>(sortedSet);
	}

	private static CpuTopologySnapshot BlankSnapshot()
	{
		int num = Math.Max(1, Environment.ProcessorCount);
		int num2 = Math.Max(1, num / 2);
		return new CpuTopologySnapshot
		{
			Kind = CpuTopologyKind.SingleCcdHomogeneous,
			PhysicalCoreCount = num2,
			LogicalProcessorCount = num,
			PerformanceCoreCount = num2,
			EfficiencyCoreCount = 0,
			L3ClusterCount = 1,
			TotalL3SizeMb = 0,
			SummaryBadge = num2 + "核 " + num + "线程",
			StrategyHint = "闲置核休眠 + EPP 稳压"
		};
	}

	private static CpuTopologySnapshot HybridShape(List<List<CpuSetCoreDescriptor>> bundles, byte topTier, Layout layout)
	{
		List<List<CpuSetCoreDescriptor>> list = new List<List<CpuSetCoreDescriptor>>();
		List<List<CpuSetCoreDescriptor>> list2 = new List<List<CpuSetCoreDescriptor>>();
		foreach (List<CpuSetCoreDescriptor> bundle in bundles)
		{
			byte b = 0;
			foreach (CpuSetCoreDescriptor item in bundle)
			{
				if (item.EfficiencyClass > b)
				{
					b = item.EfficiencyClass;
				}
			}
			((b == topTier) ? list : list2).Add(bundle);
		}
		return new CpuTopologySnapshot
		{
			Kind = CpuTopologyKind.HybridBigLittle,
			PhysicalCoreCount = layout.Physical,
			LogicalProcessorCount = layout.Logical,
			PerformanceCoreCount = list.Count,
			EfficiencyCoreCount = list2.Count,
			L3ClusterCount = layout.Clusters,
			TotalL3SizeMb = layout.CacheMb,
			SummaryBadge = $"异构 {list.Count}大+{list2.Count}能效核{layout.CacheNote}",
			StrategyHint = "后台收敛至能效核 · 大核独占稳帧 + EPP 稳压",
			AllCpuSetIds = layout.AllIds,
			BackgroundCpuSetIds = FlattenIds(list2),
			PrimaryGameCpuSetIds = FlattenIds(list)
		};
	}

	private static CpuTopologySnapshot DualShape(List<CpuSetCoreDescriptor> sorted, List<List<CpuSetCoreDescriptor>> bundles, List<byte> domains, Layout layout)
	{
		uint[] primaryGameCpuSetIds;
		uint[] backgroundCpuSetIds;
		if (domains.Count >= 2)
		{
			byte b = domains[0];
			HashSet<uint> hashSet = new HashSet<uint>();
			HashSet<uint> hashSet2 = new HashSet<uint>();
			List<uint> list = new List<uint>();
			List<uint> list2 = new List<uint>();
			foreach (CpuSetCoreDescriptor item in sorted)
			{
				if (item.LastLevelCacheIndex == b)
				{
					if (hashSet.Add(item.CpuSetId))
					{
						list.Add(item.CpuSetId);
					}
				}
				else if (hashSet2.Add(item.CpuSetId))
				{
					list2.Add(item.CpuSetId);
				}
			}
			primaryGameCpuSetIds = list.ToArray();
			backgroundCpuSetIds = list2.ToArray();
		}
		else
		{
			int num = layout.Physical / 2;
			primaryGameCpuSetIds = FlattenIds(bundles.GetRange(0, num));
			backgroundCpuSetIds = FlattenIds(bundles.GetRange(num, bundles.Count - num));
		}
		int num2 = Math.Max(2, layout.Clusters);
		return new CpuTopologySnapshot
		{
			Kind = CpuTopologyKind.DualCcdHomogeneous,
			PhysicalCoreCount = layout.Physical,
			LogicalProcessorCount = layout.Logical,
			PerformanceCoreCount = layout.Physical,
			EfficiencyCoreCount = 0,
			L3ClusterCount = num2,
			TotalL3SizeMb = layout.CacheMb,
			SummaryBadge = $"{num2}CCD {layout.Physical}核{layout.CacheNote}",
			StrategyHint = "后台隔离至副CCD · 副CCD深度休眠省电",
			AllCpuSetIds = layout.AllIds,
			BackgroundCpuSetIds = backgroundCpuSetIds,
			PrimaryGameCpuSetIds = primaryGameCpuSetIds
		};
	}

	private static CpuTopologySnapshot SingleShape(List<List<CpuSetCoreDescriptor>> bundles, Layout layout)
	{
		int num = ((layout.Physical >= 8) ? 2 : ((layout.Physical >= 4) ? 1 : 0));
		int num2 = layout.Physical - num;
		uint[] primaryGameCpuSetIds = ((num > 0) ? FlattenIds(bundles.GetRange(0, num2)) : layout.AllIds);
		uint[] backgroundCpuSetIds = ((num > 0) ? FlattenIds(bundles.GetRange(num2, num)) : Array.Empty<uint>());
		return new CpuTopologySnapshot
		{
			Kind = CpuTopologyKind.SingleCcdHomogeneous,
			PhysicalCoreCount = layout.Physical,
			LogicalProcessorCount = layout.Logical,
			PerformanceCoreCount = layout.Physical,
			EfficiencyCoreCount = 0,
			L3ClusterCount = 1,
			TotalL3SizeMb = layout.CacheMb,
			SummaryBadge = $"单CCD {layout.Physical}核{layout.CacheNote}",
			StrategyHint = ((num > 0) ? ("闲置核 CC6 深睡 + EPP 稳压" + $" · 后台收敛末尾 {num} 核") : "闲置核 CC6 深睡 + EPP 稳压"),
			AllCpuSetIds = layout.AllIds,
			BackgroundCpuSetIds = backgroundCpuSetIds,
			PrimaryGameCpuSetIds = primaryGameCpuSetIds
		};
	}

	private static uint[] FlattenIds(IEnumerable<List<CpuSetCoreDescriptor>> range)
	{
		HashSet<uint> hashSet = new HashSet<uint>();
		List<uint> list = new List<uint>();
		foreach (List<CpuSetCoreDescriptor> item in range)
		{
			foreach (CpuSetCoreDescriptor item2 in item)
			{
				if (hashSet.Add(item2.CpuSetId))
				{
					list.Add(item2.CpuSetId);
				}
			}
		}
		return list.ToArray();
	}

	private static CpuTopologySnapshot ReadHost()
	{
		return Analyze(ReadCpuSets(), ReadL3SizesKb());
	}

	private static List<CpuSetCoreDescriptor> ReadCpuSets()
	{
		List<CpuSetCoreDescriptor> list = new List<CpuSetCoreDescriptor>();
		try
		{
			QueryCpuSetTable(0, 0u, out var returned, 0, 0u);
			if (returned == 0)
			{
				return list;
			}
			nint num = Marshal.AllocHGlobal((int)returned);
			try
			{
				if (!QueryCpuSetTable(num, returned, out var returned2, 0, 0u))
				{
					return list;
				}
				int num2;
				for (int i = 0; i + 24 <= returned2; i += num2)
				{
					num2 = Marshal.ReadInt32(num, i);
					if (num2 > 0)
					{
						if (Marshal.ReadInt32(num, i + 4) == 0 && i + 20 <= returned2)
						{
							list.Add(new CpuSetCoreDescriptor((uint)Marshal.ReadInt32(num, i + 8), (ushort)Marshal.ReadInt16(num, i + 12), Marshal.ReadByte(num, i + 14), Marshal.ReadByte(num, i + 15), Marshal.ReadByte(num, i + 16), Marshal.ReadByte(num, i + 18)));
						}
						continue;
					}
					break;
				}
			}
			finally
			{
				Marshal.FreeHGlobal(num);
			}
		}
		catch
		{
		}
		return list;
	}

	private static List<int> ReadL3SizesKb()
	{
		List<int> list = new List<int>();
		try
		{
			uint returned = 0u;
			QueryProcessorRelations(2, 0, ref returned);
			if (returned == 0)
			{
				return list;
			}
			nint num = Marshal.AllocHGlobal((int)returned);
			try
			{
				if (!QueryProcessorRelations(2, num, ref returned))
				{
					return list;
				}
				int num3;
				for (int i = 0; i + 24 <= returned; i += num3)
				{
					int num2 = Marshal.ReadInt32(num, i);
					num3 = Marshal.ReadInt32(num, i + 4);
					if (num3 <= 0)
					{
						break;
					}
					if (num2 == 2 && Marshal.ReadByte(num, i + 8) == 3)
					{
						int num4 = Marshal.ReadInt32(num, i + 12);
						if (num4 > 0)
						{
							list.Add(num4 / 1024);
						}
					}
				}
			}
			finally
			{
				Marshal.FreeHGlobal(num);
			}
		}
		catch
		{
		}
		return list;
	}

	[DllImport("kernel32.dll", EntryPoint = "GetSystemCpuSetInformation", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool QueryCpuSetTable(nint information, uint length, out uint returned, nint process, uint flags);

	[DllImport("kernel32.dll", EntryPoint = "GetLogicalProcessorInformationEx", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool QueryProcessorRelations(int relation, nint buffer, ref uint returned);
}
