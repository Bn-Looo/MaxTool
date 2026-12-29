using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.Core.Scheduling;

public sealed class CpuTopology
{
	private static readonly object Gate = new object();

	private static readonly string Authority = Guid.NewGuid().ToString("N");

	private static CpuTopology? _cached;

	private static long _observedAt;

	private static long _epoch;

	private static readonly Lazy<string> ProcessorName = new Lazy<string>(ReadName);

	private const int MaxBytes = 4194304;

	public int LogicalCount { get; init; }

	public long SystemMask { get; init; }

	public IReadOnlyList<CpuPhysicalCore> PhysicalCores { get; init; } = Array.Empty<CpuPhysicalCore>();


	public IReadOnlyList<CpuCluster> Clusters { get; init; } = Array.Empty<CpuCluster>();


	public IReadOnlyList<int> AvailableCpus { get; init; } = Array.Empty<int>();


	public string CpuName { get; init; } = "";


	public bool SmtEnabled { get; init; }

	public int PhysicalCoreCount => PhysicalCores.Count;

	public bool IsDetected => PhysicalCores.Count > 0 && Processors.Count > 0;

	public bool CanSetAffinity { get; init; }

	public bool CanSetCpuSets => Processors.Count != 0;

	public string Revision { get; private set; } = "";


	public string Shape { get; private init; } = "";


	internal string Mapping { get; private init; } = "";


	internal int NumberLimit
	{
		get
		{
			if (Processors.Count != 0)
			{
				IReadOnlyList<CpuLogicalProcessor> processors = Processors;
				return processors[processors.Count - 1].Number + 1;
			}
			return 0;
		}
	}

	internal IReadOnlyList<CpuLogicalProcessor> Processors { get; private init; } = Array.Empty<CpuLogicalProcessor>();


	public static CpuTopology Current => Observe(force: false);

	public CpuPhysicalCore? CoreOf(int logicalCpu)
	{
		return PhysicalCores.FirstOrDefault((CpuPhysicalCore c) => c.LogicalCpus.Contains(logicalCpu));
	}

	public long MaskOf(IEnumerable<int> logicalCpus)
	{
		long num = 0L;
		foreach (int logicalCpu in logicalCpus)
		{
			if ((uint)logicalCpu >= 64u)
			{
				return 0L;
			}
			num |= 1L << logicalCpu;
		}
		return num;
	}

	public IReadOnlyList<int> CpusOfMask(long mask)
	{
		return (from n in Enumerable.Range(0, 64)
			where (mask & (1L << n)) != 0
			select n).ToArray();
	}

	public int PhysicalCoresInMask(long mask)
	{
		return PhysicalCores.Count((CpuPhysicalCore c) => c.Group == 0 && c.Mask != 0L && (mask & c.Mask) == c.Mask);
	}

	public long MaskOfPhysicalCore(int coreIndex)
	{
		return PhysicalCores.FirstOrDefault((CpuPhysicalCore c) => c.Index == coreIndex)?.Mask ?? 0;
	}

	internal static CpuTopology Refresh()
	{
		return Observe(force: true);
	}

	private static CpuTopology Observe(bool force)
	{
		lock (Gate)
		{
			if (!force && _cached != null && Environment.TickCount64 - _observedAt < 3000)
			{
				return _cached;
			}
			CpuTopology cpuTopology = Detect();
			_observedAt = Environment.TickCount64;
			if (_cached != null && cpuTopology.Mapping == _cached.Mapping && cpuTopology.AvailableCpus.SequenceEqual(_cached.AvailableCpus))
			{
				return _cached;
			}
			cpuTopology.Revision = $"{Authority}:{++_epoch}:{cpuTopology.Revision}";
			return _cached = cpuTopology;
		}
	}

	public static CpuTopology Detect()
	{
		return DetectFor(null);
	}

	internal static CpuTopology DetectFor(SafeProcessHandle? process)
	{
		try
		{
			if (OperatingSystem.IsWindows())
			{
				return FromCpuSets(ReadRows(process), ProcessorName.Value);
			}
		}
		catch (Exception ex) when (((ex is EntryPointNotFoundException || ex is DllNotFoundException || ex is InvalidDataException || ex is OverflowException || ex is ArgumentException || ex is UnauthorizedAccessException || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
		}
		return new CpuTopology
		{
			CpuName = ProcessorName.Value,
			LogicalCount = Environment.ProcessorCount
		};
	}

	private static string Hash(IEnumerable<string> values)
	{
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(";", values))));
	}

	public static CpuTopology FromCpuSets(IEnumerable<CpuLogicalProcessor> processors, string cpuName = "")
	{
		CpuLogicalProcessor[] array = processors.Take(4097).ToArray();
		int num = array.Length;
		if (num > 4096 || num == 0 || false || array.Any((CpuLogicalProcessor p) => (object)p == null || (uint)p.Group > 65535u || (uint)p.LogicalIndex >= 64u || (uint)p.CoreIndex > 255u || (uint)p.CacheIndex > 255u || (uint)p.EfficiencyClass > 255u) || array.DistinctBy((CpuLogicalProcessor p) => p.Number).Count() != array.Length || array.DistinctBy((CpuLogicalProcessor p) => p.SetId).Count() != array.Length)
		{
			throw new InvalidDataException("逻辑处理器拓扑不完整或身份重复。");
		}
		Array.Sort(array, (CpuLogicalProcessor a, CpuLogicalProcessor b) => a.Number.CompareTo(b.Number));
		List<CpuPhysicalCore> list = new List<CpuPhysicalCore>();
		Dictionary<(int, int), List<CpuPhysicalCore>> dictionary = new Dictionary<(int, int), List<CpuPhysicalCore>>();
		foreach (IGrouping<(int, int), CpuLogicalProcessor> item2 in from p in array
			group p by (Group: p.Group, CoreIndex: p.CoreIndex))
		{
			CpuLogicalProcessor first = item2.First();
			if (item2.Any((CpuLogicalProcessor p) => p.CacheIndex != first.CacheIndex))
			{
				throw new InvalidDataException("同一物理核的缓存归属冲突。");
			}
			int[] array2 = item2.Select((CpuLogicalProcessor p) => p.Number).ToArray();
			CpuPhysicalCore item = new CpuPhysicalCore
			{
				Group = first.Group,
				Index = list.Count,
				FirstLogicalCpu = array2[0],
				LogicalCpus = array2,
				Mask = ((first.Group == 0) ? array2.Aggregate(0L, (long m, int n) => m | (1L << n)) : 0)
			};
			list.Add(item);
			(int, int) key = (first.Group, first.CacheIndex);
			if (!dictionary.TryGetValue(key, out var value))
			{
				dictionary.Add(key, value = new List<CpuPhysicalCore>());
			}
			value.Add(item);
		}
		bool flag = array.All((CpuLogicalProcessor p) => p.Group == 0);
		CpuTopology cpuTopology = new CpuTopology
		{
			CpuName = cpuName,
			LogicalCount = array.Length,
			SystemMask = (flag ? list.Aggregate(0L, (long m, CpuPhysicalCore c) => m | c.Mask) : 0),
			SmtEnabled = list.Any((CpuPhysicalCore c) => c.LogicalCpus.Count > 1),
			PhysicalCores = list.ToArray(),
			CanSetAffinity = (flag && (IntPtr.Size == 8 || array[^1].Number < 32)),
			Clusters = dictionary.Select<KeyValuePair<(int, int), List<CpuPhysicalCore>>, CpuCluster>((KeyValuePair<(int Group, int Cache), List<CpuPhysicalCore>> pair) => new CpuCluster
			{
				Name = $"组 {pair.Key.Group} · 缓存域 {pair.Key.Cache}",
				LogicalCpus = pair.Value.SelectMany((CpuPhysicalCore c) => c.LogicalCpus).ToArray(),
				Cores = pair.Value.ToArray()
			}).ToArray(),
			AvailableCpus = (from p in array
				where p.Available
				select p.Number).ToArray(),
			Processors = array,
			Shape = Hash(array.Select((CpuLogicalProcessor p) => FormattableString.Invariant($"{p.Number}:{p.CoreIndex}:{p.CacheIndex}:{p.EfficiencyClass}"))),
			Mapping = Hash(array.Select((CpuLogicalProcessor p) => FormattableString.Invariant($"{p.Number}:{p.CoreIndex}:{p.CacheIndex}:{p.EfficiencyClass}:{p.SetId}")))
		};
		cpuTopology.Revision = Hash(new string[2]
		{
			cpuTopology.Mapping,
			string.Join(",", cpuTopology.AvailableCpus)
		});
		return cpuTopology;
	}

	public string? AvoidWholeCores(IEnumerable<int> coreIndices, long allowed, out long result)
	{
		result = 0L;
		if (!CanSetAffinity || allowed == 0L)
		{
			return "unsupported";
		}
		if ((allowed & ~SystemMask) != 0L)
		{
			return "unavailable_cpu";
		}
		int[] array = coreIndices.Distinct().Take(4097).ToArray();
		if (array.Length > PhysicalCoreCount)
		{
			return "unavailable_cpu";
		}
		long num = 0L;
		int[] array2 = array;
		foreach (int index in array2)
		{
			CpuPhysicalCore? cpuPhysicalCore = PhysicalCores.FirstOrDefault((CpuPhysicalCore c) => c.Index == index);
			if (cpuPhysicalCore == null || cpuPhysicalCore.Group != 0 || cpuPhysicalCore.Mask == 0L)
			{
				return "unavailable_cpu";
			}
			num |= cpuPhysicalCore.Mask;
		}
		result = allowed & ~num;
		if (result != 0L && (result & MaskOf(AvailableCpus)) != 0L)
		{
			return null;
		}
		return "insufficient_cores";
	}

	public string? Plan(CpuScheduleSettings settings, long processMask, out CpuAffinityPlan plan)
	{
		return Plan(settings, processMask, Array.Empty<int>(), out plan);
	}

	internal string? Plan(CpuScheduleSettings settings, long processMask, IReadOnlyList<int> preferred, out CpuAffinityPlan plan, IReadOnlyList<int>? logicPreferred = null)
	{
		plan = new CpuAffinityPlan(processMask, 0L, 0L, 0L, 0L);
		if (!settings.IsValid())
		{
			return "invalid_rule";
		}
		if (!settings.HasAffinityPlan)
		{
			return null;
		}
		if (CanSetCpuSets)
		{
			string? topologyShape = settings.TopologyShape;
			if (topologyShape == null || topologyShape.Length <= 0 || !(topologyShape != Shape))
			{
				bool flag = settings.CoreRangeOn;
				if (flag)
				{
					string corePolicy = settings.CorePolicy;
					flag = ((corePolicy == "hard" || corePolicy == "soft") ? true : false);
				}
				if (flag && (settings.CoreCpus.Count == 0 || settings.CoreCpus.Except(AvailableCpus).Any()))
				{
					return "unavailable_cpu";
				}
				bool flag2 = settings.SoftCpuSetMode != "unchanged";
				flag = settings.CoreRangeOn;
				if (flag)
				{
					string corePolicy2 = settings.CorePolicy;
					flag = ((corePolicy2 == "soft" || corePolicy2 == "system-default") ? true : false);
				}
				bool flag3 = flag;
				List<int> list = ((settings.SoftCpuSetMode == "select") ? settings.SoftCpus : ((!flag2 && flag3 && settings.CorePolicy == "soft") ? settings.CoreCpus : new List<int>()));
				if ((settings.SoftCpuSetMode == "select" && list.Count == 0) || list.Except(AvailableCpus).Any())
				{
					return "unavailable_cpu";
				}
				if (flag3 && (settings.RenderAffinityOn || settings.CoreIsolation || settings.ReservedCoreIndices.Count > 0))
				{
					return "invalid_rule";
				}
				flag = settings.CoreRangeOn;
				if (flag)
				{
					string corePolicy3 = settings.CorePolicy;
					flag = ((corePolicy3 == "hard" || corePolicy3 == "hard-default") ? true : false);
				}
				bool flag4 = flag;
				if (!flag4 && !settings.RenderAffinityOn && settings.ReservedCoreIndices.Count <= 0)
				{
					if (list.Count > 0 && CanSetAffinity && (MaskOf(list) & ~processMask) != 0L)
					{
						return "unavailable_cpu";
					}
					return null;
				}
				if (!CanSetAffinity || processMask == 0L)
				{
					return "topology_changed";
				}
				long availableMask = MaskOf(AvailableCpus);
				long target = ((!flag4) ? processMask : ((settings.CorePolicy == "hard-default") ? SystemMask : MaskOf(settings.CoreCpus)));
				if (settings.CoreRangeOn && settings.CorePolicy == "hard" && (target & ~processMask) != 0L)
				{
					return "unavailable_cpu";
				}
				if (settings.ReservedCoreIndices.Count > 0)
				{
					long result;
					string? text = AvoidWholeCores(settings.ReservedCoreIndices, target, out result);
					if (text != null)
					{
						return text;
					}
					target = result;
				}
				long selected = target & availableMask;
				if (selected == 0L || (list.Count > 0 && (MaskOf(list) & ~selected) != 0L))
				{
					return "unavailable_cpu";
				}
				long num = 0L;
				if (settings.CoreRangeOn && settings.CorePolicy == "hard" && settings.CoreIsolation)
				{
					num = PhysicalCores.Where((CpuPhysicalCore c) => (c.Mask & target) == 0L && (c.Mask & availableMask) == c.Mask).Aggregate(0L, (long m, CpuPhysicalCore c) => m | c.Mask);
					if (PhysicalCoresInMask(num) < 2)
					{
						return "insufficient_cores";
					}
				}
				plan = new CpuAffinityPlan(target, 0L, 0L, num, 0L);
				if (!settings.RenderAffinityOn)
				{
					return null;
				}
				CpuPhysicalCore[] eligible = PhysicalCores.Where((CpuPhysicalCore c) => (c.Mask & selected) != 0).ToArray();
				CpuPhysicalCore[] array2;
				if (settings.AffinityMode == "manual")
				{
					CpuPhysicalCore?[] array = settings.AffinityPhysicalCpus.Select(CoreOf).ToArray();
					if (array.Length == 0 || array.Any((CpuPhysicalCore? c) => c == null || (c.Mask & selected) == 0))
					{
						return "unavailable_cpu";
					}
					array2 = array.OfType<CpuPhysicalCore>().Distinct().ToArray();
				}
				else
				{
					CpuPhysicalCore[] ideals = preferred.Select(CoreOf).OfType<CpuPhysicalCore>().Intersect(eligible)
						.ToArray();
					IReadOnlyList<CpuPhysicalCore> first = Clusters.FirstOrDefault((CpuCluster c) => c.Cores.Contains<CpuPhysicalCore>(ideals.FirstOrDefault() ?? eligible.First()))?.Cores ?? Array.Empty<CpuPhysicalCore>();
					int val = ((!settings.FullCoreAvoid) ? 1 : 2);
					int num2 = Math.Min(2, eligible.Length - Math.Min(val, Math.Max(0, eligible.Length - 1)));
					if (num2 <= 0)
					{
						return "insufficient_cores";
					}
					array2 = ideals.Concat(first.Intersect(eligible)).Concat(eligible).Distinct()
						.Take(num2)
						.ToArray();
				}
				long num3 = array2.Aggregate(0L, (long mask, CpuPhysicalCore core) => mask | core.Mask);
				CpuPhysicalCore[] array3 = eligible.Except(array2).ToArray();
				int num4 = (settings.FullCoreAvoid ? 1 : 0);
				int num5 = Math.Min(2, Math.Max(0, array3.Length - num4));
				CpuPhysicalCore[] source;
				if (num5 > 0)
				{
					CpuPhysicalCore[] first2 = (logicPreferred ?? Array.Empty<int>()).Select(CoreOf).OfType<CpuPhysicalCore>().Intersect(array3)
						.ToArray();
					CpuPhysicalCore[] second = array3.OrderByDescending(CoreEfficiency).ThenBy((CpuPhysicalCore c) => c.Index).ToArray();
					source = first2.Concat(second).Distinct().Take(num5)
						.ToArray();
				}
				else
				{
					source = Array.Empty<CpuPhysicalCore>();
				}
				long num6 = source.Aggregate(0L, (long mask, CpuPhysicalCore core) => mask | core.Mask);
				long num7 = num3 | num6;
				long num8 = (settings.FullCoreAvoid ? (selected & ~num7) : 0);
				if (settings.FullCoreAvoid && num8 == 0L)
				{
					return "insufficient_cores";
				}
				plan = new CpuAffinityPlan(target, selected & num3, num8, num, selected & num6);
				return null;
			}
		}
		return "topology_changed";
	}

	private int CoreEfficiency(CpuPhysicalCore core)
	{
		int num = 0;
		foreach (CpuLogicalProcessor processor in Processors)
		{
			if (core.LogicalCpus.Contains(processor.Number))
			{
				num = Math.Max(num, processor.EfficiencyClass);
			}
		}
		return num;
	}

	private static string ReadName()
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\CentralProcessor\\0");
			return (registryKey?.GetValue("ProcessorNameString") as string)?.Trim() ?? "";
		}
		catch
		{
			return "";
		}
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetSystemCpuSetInformation([Out] byte[]? data, uint length, out uint returned, nint process, uint flags);

	internal List<bool> ReadLiveParking()
    {
        var live = new Dictionary<int,bool>();
        var rows = ReadRows(null, live);
        if (rows.Count != Processors.Count || !rows.OrderBy(x=>x.Number).Select(x=>(x.Number,x.SetId,x.CoreIndex))
            .SequenceEqual(Processors.OrderBy(x=>x.Number).Select(x=>(x.Number,x.SetId,x.CoreIndex))))
            return new List<bool>();
        return Processors.OrderBy(x=>x.Number).Select(x=>live[x.Number]).ToList();
    }

    private static List<CpuLogicalProcessor> ReadRows(SafeProcessHandle? process, Dictionary<int,bool>? live = null)
	{
		bool success = false;
		try
		{
			process?.DangerousAddRef(ref success);
			nint process2 = process?.DangerousGetHandle() ?? IntPtr.Zero;
			if (GetSystemCpuSetInformation(null, 0u, out var returned, process2, 0u) || Marshal.GetLastWin32Error() != 122)
			{
				throw new InvalidDataException();
			}
			for (int i = 0; i < 2; i++)
			{
				if (returned < 32)
				{
					break;
				}
				if (returned > 4194304)
				{
					break;
				}
				byte[] array = new byte[returned];
				if (!GetSystemCpuSetInformation(array, (uint)array.Length, out returned, process2, 0u))
				{
					if (Marshal.GetLastWin32Error() != 122 || returned <= array.Length)
					{
						throw new InvalidDataException();
					}
					continue;
				}
				if (returned > array.Length)
				{
					throw new InvalidDataException();
				}
				List<CpuLogicalProcessor> list = new List<CpuLogicalProcessor>();
				ReadOnlySpan<byte> source = array.AsSpan(0, (int)returned);
				while (!source.IsEmpty)
				{
					if (source.Length < 8)
					{
						throw new InvalidDataException();
					}
					int num = BinaryPrimitives.ReadInt32LittleEndian(source);
					if (num < 8 || num > source.Length)
					{
						throw new InvalidDataException();
					}
					ref ReadOnlySpan<byte> reference = ref source;
					int efficiencyClass;
					if (BinaryPrimitives.ReadUInt32LittleEndian(reference.Slice(4, reference.Length - 4)) == 0)
					{
						if (num < 32)
						{
							throw new InvalidDataException();
						}
						byte b = source[19];
						reference = ref source;
						int group = BinaryPrimitives.ReadUInt16LittleEndian(reference.Slice(12, reference.Length - 12));
						int logicalIndex = source[14];
						int coreIndex = source[15];
						reference = ref source;
						uint setId = BinaryPrimitives.ReadUInt32LittleEndian(reference.Slice(8, reference.Length - 8));
						int cacheIndex = source[16];
						efficiencyClass = source[18];
						live?.Add(checked(group*64+logicalIndex), (b & 1) != 0);
                        // Parking is transient, not a CPU-set allocation.
                        int allocationFlags = b & ~1;
                        bool available = allocationFlags is 0 or 6;
						list.Add(new CpuLogicalProcessor(group, logicalIndex, coreIndex, setId, cacheIndex, efficiencyClass, available));
					}
					reference = ref source;
					efficiencyClass = num;
					source = reference.Slice(efficiencyClass, reference.Length - efficiencyClass);
				}
				return list;
			}
			throw new InvalidDataException();
		}
		finally
		{
			if (success && process != null)
			{
				process.DangerousRelease();
			}
		}
	}
}
