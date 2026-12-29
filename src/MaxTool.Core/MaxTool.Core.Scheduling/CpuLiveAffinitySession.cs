using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MaxTool.Core.Scheduling;

internal sealed class CpuLiveAffinitySession : IDisposable
{
	internal sealed record Ticket(string Token, long Expires, long Config, long Membership, CpuTopology Topology, long? Hard, long? System, uint[]? Sets, IReadOnlyDictionary<int, ThreadSample> Threads, bool CanHard, bool CanSoft);

	internal sealed record ThreadSample(int Id, long Started, long Mask);

	private sealed record OwnedThread(CpuNative.ThreadHandle Handle, Owned<long> Value);

	private sealed class Owned<T> where T : notnull
	{
		internal readonly T Original;

		internal readonly T Last;

		internal bool Drifted;

		internal readonly string Mapping;

		internal readonly Func<T> Read;

		internal readonly Func<T, T, bool> Write;

		internal readonly Func<T, T, bool> Equal;

		public Owned(T original, T last, string mapping, Func<T> read, Func<T, T, bool> write, Func<T, T, bool> equal)
		{
			Original = original;
			Last = last;
			Mapping = mapping;
			Read = read;
			Write = write;
			Equal = equal;
		}
	}

	private readonly CpuScheduleStore _store;

	private readonly Func<bool> _catalog;

	private readonly CpuNative.GameHandle _game;

	private readonly string _journalPath;

	private FileStream? _journal;

	private CpuNative.GameHandle? _hardWriter;

	private CpuNative.GameHandle? _softWriter;

	private Owned<long>? _hard;

	private Owned<uint[]>? _soft;

	private readonly Dictionary<int, OwnedThread> _threads = new Dictionary<int, OwnedThread>();

	private bool _unsafe;

	private bool _directHard;

	private bool _wholeEdited;

	private bool _released;

	private int[] _reserved = Array.Empty<int>();

	private int[] _initialReserved = Array.Empty<int>();

	private long _hardBase;

	private long _initialHardBase;

	private Ticket? _ticket;

	internal string GameId { get; }

	internal int Pid => _game.Pid;

	internal bool ManualMode { get; private set; }

	private CpuScheduleChangeResult SetSoft(CpuAffinityRequest request, Ticket basis, CpuTopology topology)
	{
		CpuAffinityRequest request2 = request;
		Ticket basis2 = basis;
		CpuTopology topology2 = topology;
		if (basis2.CanSoft)
		{
			uint[]? sets = basis2.Sets;
			if (sets != null)
			{
				if (!EqualSets(sets, _game.DefaultSets()))
				{
					return Fail("stale_affinity");
				}
				if (MapSoft(topology2, sets) == null)
				{
					return Fail("unsupported");
				}
				bool flag = request2.Action == "process-soft-default";
				if (!flag && (request2.Cpus.Length == 0 || request2.Cpus.Except(topology2.AvailableCpus).Any()))
				{
					return Fail("unavailable_cpu");
				}
				if (!flag)
				{
					long? hard = basis2.Hard;
					if (hard.HasValue)
					{
						long valueOrDefault = hard.GetValueOrDefault();
						if (_game.Affinity() != valueOrDefault || (topology2.MaskOf(request2.Cpus) & ~valueOrDefault) != 0L)
						{
							return Fail("conflicting_affinity");
						}
					}
				}
				uint[] target = (flag ? Array.Empty<uint>() : (from p in topology2.Processors
					where request2.Cpus.Contains(p.Number)
					select p.SetId).Order().ToArray());
				CpuNative.GameHandle writer = GetWriter(soft: true);
				return Apply("process-soft", basis2, sets, target, ref _soft, writer.DefaultSets, (uint[] expect, uint[] ids) => EqualSets(writer.DefaultSets(), expect) && writer.SetDefaults(ids), EqualSets, request2.Persist ? ((Func<CpuScheduleChangeResult>)(() => Persist(request2, basis2, topology2))) : null);
			}
		}
		return Fail("unsupported");
	}

	private CpuScheduleChangeResult SetHard(CpuAffinityRequest request, Ticket basis, CpuTopology topology)
	{
		CpuAffinityRequest request2 = request;
		Ticket basis2 = basis;
		CpuTopology topology2 = topology;
		if (topology2.CanSetAffinity)
		{
			long? hard = basis2.Hard;
			if (hard.HasValue)
			{
				long valueOrDefault = hard.GetValueOrDefault();
				hard = basis2.System;
				if (hard.HasValue)
				{
					long valueOrDefault2 = hard.GetValueOrDefault();
					if (!basis2.CanHard)
					{
						return Fail("conflicting_affinity");
					}
					if (_game.Affinity() != valueOrDefault || _game.SystemAffinity() != valueOrDefault2)
					{
						return Fail("stale_affinity");
					}
					bool flag = request2.Action == "whole-core";
					bool flag2 = request2.Action == "process-hard-default";
					long num = ((_hardBase != 0L) ? _hardBase : valueOrDefault);
					if (!flag)
					{
						if (!flag2 && (request2.Cpus.Length == 0 || request2.Cpus.Except(topology2.AvailableCpus).Any()))
						{
							return Fail("unavailable_cpu");
						}
						num = (flag2 ? valueOrDefault2 : topology2.MaskOf(request2.Cpus));
					}
					if (num == 0L || (num & ~valueOrDefault2) != 0L)
					{
						return Fail("unavailable_cpu");
					}
					int[] array = (flag ? request2.ReservedCoreIndices.Order().ToArray() : (flag2 ? Array.Empty<int>() : _reserved));
					long result = num;
					if (array.Length != 0)
					{
						string? text = topology2.AvoidWholeCores(array, num, out result);
						if (text != null)
						{
							return Fail((text == "insufficient_cores") ? "unavailable_cpu" : text);
						}
					}
					uint[]? sets = basis2.Sets;
					if (sets != null && sets.Length != 0)
					{
						uint[] a = _game.DefaultSets();
						int[]? array2 = MapSoft(topology2, sets);
						if (!EqualSets(a, sets) || array2 == null)
						{
							return Fail("stale_affinity");
						}
						if ((topology2.MaskOf(array2) & ~result) != 0L)
						{
							return Fail("conflicting_affinity");
						}
					}
					CpuNative.GameHandle writer = GetWriter(soft: false);
					CpuScheduleChangeResult cpuScheduleChangeResult = Apply("process-hard", basis2, valueOrDefault, result, ref _hard, writer.Affinity, (long expect, long mask) => WriteHard(writer, expect, mask), null, request2.Persist ? ((Func<CpuScheduleChangeResult>)(() => Persist(request2, basis2, topology2))) : null);
					if (cpuScheduleChangeResult.Ok)
					{
						if (_initialHardBase == 0L)
						{
							_initialHardBase = valueOrDefault;
						}
						_hardBase = num;
						_reserved = array;
						if (!flag)
						{
							_directHard = _initialHardBase != num;
						}
						if (flag || flag2)
						{
							_wholeEdited = !_initialReserved.SequenceEqual(array);
						}
						if (_hard == null && !_directHard && !_wholeEdited)
						{
							_initialHardBase = (_hardBase = 0L);
						}
					}
					return cpuScheduleChangeResult;
				}
			}
		}
		return Fail("unsupported");
	}

	private bool WriteHard(CpuNative.GameHandle writer, long expected, long mask)
	{
		long num = writer.SystemAffinity();
		if (mask != 0L && (mask & ~num) == 0L && CpuNative.UniformThreads(writer.Handle, Pid, expected))
		{
			return writer.SetAffinity(mask);
		}
		return false;
	}

	private CpuScheduleChangeResult SetThread(CpuAffinityRequest request, Ticket basis, CpuTopology topology)
	{
		if (topology.CanSetAffinity)
		{
			long? hard = basis.Hard;
			if (hard.HasValue && request.ThreadId.HasValue)
			{
				long valueOrDefault = hard.GetValueOrDefault();
				ThreadSample? valueOrDefault2 = basis.Threads.GetValueOrDefault(request.ThreadId.Value);
				if ((object?)valueOrDefault2 == null || Birth(valueOrDefault2.Started) != request.ThreadStarted)
				{
					return Fail("stale_affinity");
				}
				if (_game.Affinity() != valueOrDefault)
				{
					return Fail("stale_affinity");
				}
				bool flag = request.Action == "thread-hard-default";
				if (!flag && (request.Cpus.Length == 0 || request.Cpus.Except(topology.AvailableCpus).Any()))
				{
					return Fail("unavailable_cpu");
				}
				long num = (flag ? valueOrDefault : topology.MaskOf(request.Cpus));
				if (num == 0L || (num & ~valueOrDefault) != 0L)
				{
					return Fail("conflicting_affinity");
				}
				OwnedThread? valueOrDefault3 = _threads.GetValueOrDefault(valueOrDefault2.Id);
				if (valueOrDefault3 != null && (valueOrDefault3.Handle.Started != valueOrDefault2.Started || !valueOrDefault3.Handle.Alive))
				{
					return Fail("stale_affinity");
				}
				CpuNative.ThreadHandle? handle = valueOrDefault3?.Handle ?? CpuNative.ThreadHandle.Capture(_game, valueOrDefault2.Id);
				if (handle == null)
				{
					return Fail("unsupported");
				}
				try
				{
					if (!handle.Alive || handle.Started != valueOrDefault2.Started || handle.Affinity() != valueOrDefault2.Mask)
					{
						return Fail("stale_affinity");
					}
					Owned<long>? owner = valueOrDefault3?.Value;
					CpuScheduleChangeResult result = Apply("thread-hard", basis, valueOrDefault2.Mask, num, ref owner, handle.Affinity, (long expect, long mask) => handle.Alive && handle.Affinity() == expect && (mask & ~_game.Affinity()) == 0L && handle.SetAffinity(mask), null, null, handle);
					if (owner != null)
					{
						_threads[valueOrDefault2.Id] = new OwnedThread(handle, owner);
					}
					else
					{
						_threads.Remove(valueOrDefault2.Id);
					}
					return result;
				}
				finally
				{
					if (!_threads.ContainsKey(valueOrDefault2.Id))
					{
						handle.Dispose();
					}
				}
			}
		}
		return Fail("unsupported");
	}

	private CpuNative.GameHandle GetWriter(bool soft)
	{
		ref CpuNative.GameHandle? reference = ref soft ? ref _softWriter : ref _hardWriter;
		if (reference != null)
		{
			if (!reference.Current)
			{
				throw new InvalidOperationException("游戏身份已变化。");
			}
			return reference;
		}
		CpuNative.GameHandle gameHandle = CpuNative.GameHandle.OpenAffinity(Pid, _game.Image, !soft, soft);
		if (gameHandle.Started != _game.Started || !_game.Alive)
		{
			gameHandle.Dispose();
			throw new InvalidOperationException("游戏身份已变化。");
		}
		return reference = gameHandle;
	}

	private CpuScheduleChangeResult Persist(CpuAffinityRequest request, Ticket basis, CpuTopology topology)
	{
		CpuScheduleSettings? cpuScheduleSettings = _store.Get(GameId);
		CpuScheduleSettings cpuScheduleSettings2 = cpuScheduleSettings?.Clone() ?? new CpuScheduleSettings();
		switch (request.Action)
		{
		case "process-soft":
			cpuScheduleSettings2.SoftCpuSetMode = "select";
			cpuScheduleSettings2.SoftCpus = request.Cpus.ToList();
			break;
		case "process-hard":
			PreserveLegacySoft(cpuScheduleSettings2);
			cpuScheduleSettings2.CoreRangeOn = true;
			cpuScheduleSettings2.CorePolicy = "hard";
			cpuScheduleSettings2.CoreCpus = request.Cpus.ToList();
			break;
		case "whole-core":
			PreserveLegacySoft(cpuScheduleSettings2);
			cpuScheduleSettings2.ReservedCoreIndices = request.ReservedCoreIndices.ToList();
			break;
		default:
			return Fail("invalid_rule");
		}
		if (cpuScheduleSettings2.HasAffinityPlan && cpuScheduleSettings2.TopologyShape != null && cpuScheduleSettings2.TopologyShape != topology.Shape)
		{
			return Fail("topology_changed");
		}
		if (cpuScheduleSettings2.HasAffinityPlan && cpuScheduleSettings2.TopologyShape == null && CurrentRuleNeedsReview(basis.Config))
		{
			return Fail("topology_changed");
		}
		cpuScheduleSettings2.TopologyShape = (cpuScheduleSettings2.HasAffinityPlan ? topology.Shape : cpuScheduleSettings2.TopologyShape);
		cpuScheduleSettings2.Normalize(topology.NumberLimit);
		CpuAffinityPlan plan;
		string? text = topology.Plan(cpuScheduleSettings2, topology.SystemMask, out plan);
		if (text != null)
		{
			return Fail(text);
		}
		if (cpuScheduleSettings != null && cpuScheduleSettings.TopologyShape == cpuScheduleSettings2.TopologyShape && cpuScheduleSettings.CoreRangeOn == cpuScheduleSettings2.CoreRangeOn && cpuScheduleSettings.CorePolicy == cpuScheduleSettings2.CorePolicy && cpuScheduleSettings.CoreIsolation == cpuScheduleSettings2.CoreIsolation && cpuScheduleSettings.CoreCpus.SequenceEqual(cpuScheduleSettings2.CoreCpus) && cpuScheduleSettings.SoftCpuSetMode == cpuScheduleSettings2.SoftCpuSetMode && cpuScheduleSettings.SoftCpus.SequenceEqual(cpuScheduleSettings2.SoftCpus) && cpuScheduleSettings.ReservedCoreIndices.SequenceEqual(cpuScheduleSettings2.ReservedCoreIndices) && _store.MatchesSnapshot(GameId, basis.Config, basis.Membership))
		{
			return CpuScheduleChangeResult.Success(changed: false);
		}
		return _store.Save(GameId, cpuScheduleSettings2, topology.NumberLimit, basis.Membership, basis.Config);
	}

	private bool CurrentRuleNeedsReview(long config)
	{
		CpuScheduleSettings? cpuScheduleSettings = _store.Get(GameId);
		if (cpuScheduleSettings != null && cpuScheduleSettings.HasAffinityPlan && cpuScheduleSettings.TopologyShape == null)
		{
			return cpuScheduleSettings.ConfigRevision == config;
		}
		return false;
	}

	private static void PreserveLegacySoft(CpuScheduleSettings saved)
	{
		bool flag = !saved.CoreRangeOn;
		if (!flag)
		{
			string corePolicy = saved.CorePolicy;
			flag = (!(corePolicy == "soft") && !(corePolicy == "system-default")) || 1 == 0;
		}
		if (flag)
		{
			return;
		}
		if (saved.SoftCpuSetMode == "unchanged")
		{
			saved.SoftCpuSetMode = ((saved.CorePolicy == "soft") ? "select" : "default");
			if (saved.SoftCpuSetMode == "select")
			{
				List<int> coreCpus = saved.CoreCpus;
				int count = coreCpus.Count;
				List<int> list = new List<int>(count);
				CollectionsMarshal.SetCount(list, count);
				Span<int> span = CollectionsMarshal.AsSpan(list);
				int num = 0;
				Span<int> span2 = CollectionsMarshal.AsSpan(coreCpus);
				span2.CopyTo(span.Slice(num, span2.Length));
				num += span2.Length;
				saved.SoftCpus = list;
			}
		}
		saved.CoreRangeOn = false;
		saved.CorePolicy = "hard";
		saved.CoreCpus.Clear();
		saved.CoreIsolation = false;
	}

	internal CpuLiveAffinitySession(CpuScheduleStore store, string id, int pid, string image, Func<bool> catalog)
	{
		_store = store;
		_catalog = catalog;
		GameId = id;
		_game = CpuNative.GameHandle.OpenAffinity(pid, image);
		_journalPath = $"{store.FilePath}.manual-{pid}-{_game.Started}";
	}

	internal bool SameInstance(string id, int pid, string image)
	{
		if (pid == Pid && id.Equals(GameId, StringComparison.OrdinalIgnoreCase) && CpuNative.SamePath(image, _game.Image))
		{
			return _game.Alive;
		}
		return false;
	}

	internal void SeedExistingReservation(long basis, int[] cores)
	{
		if (!(_ticket != null) && _hard == null && _hardBase == 0L && cores.Length != 0 && CpuTopology.DetectFor(_game.Handle).AvoidWholeCores(cores, basis, out var result) == null && _game.Affinity() == result)
		{
			_hardBase = (_initialHardBase = basis);
			_reserved = (_initialReserved = cores.ToArray());
		}
	}

	private static T TryRead<T>(Func<T> read, T otherwise)
	{
		try
		{
			return read();
		}
		catch (Exception e) when (CpuScheduleSession.Expected(e))
		{
			return otherwise;
		}
	}

	private static string Birth(long ticks)
	{
		return ticks.ToString(CultureInfo.InvariantCulture);
	}

	private static CpuScheduleChangeResult Fail(string code)
	{
		return CpuScheduleChangeResult.Failure(code);
	}

	private static bool EqualSets(uint[] a, uint[] b)
	{
		return a.AsSpan().SequenceEqual(b);
	}

	internal bool TakeTicket(string? revision, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Ticket? ticket)
	{
		ticket = _ticket;
		if (ticket == null || ticket.Expires < Environment.TickCount64 || revision != ticket.Token)
		{
			return false;
		}
		_ticket = null;
		return true;
	}

	internal CpuAffinitySnapshot Snapshot()
	{
		if (!_game.Current || !_catalog())
		{
			throw new InvalidOperationException("游戏身份已变化。");
		}
		CpuTopology topology = CpuTopology.DetectFor(_game.Handle);
		string revision = CpuTopology.Refresh().Revision;
		long num = _store.Get(GameId)?.ConfigRevision ?? 0;
		long membershipRevision = _store.MembershipRevision;
		if (!_store.MatchesSnapshot(GameId, num, membershipRevision))
		{
			throw new InvalidOperationException("游戏配置已变化。");
		}
		RetireThreads();
		Dictionary<int, ThreadSample> dictionary = new Dictionary<int, ThreadSample>();
		long? hard = null;
		long? system = null;
		bool threadListTruncated = false;
		if (topology.CanSetAffinity)
		{
			hard = TryRead((Func<long?>)(() => _game.Affinity()), (long?)null);
			system = TryRead((Func<long?>)(() => _game.SystemAffinity()), (long?)null);
			if ((hard.HasValue && hard.GetValueOrDefault() > 0) || (hard.HasValue && hard.GetValueOrDefault() < 0))
			{
				int[] array = TryRead(_game.Threads, Array.Empty<int>());
				threadListTruncated = array.Length > 256;
				foreach (int item in array.Order().Take(256))
				{
					using CpuNative.ThreadHandle? threadHandle = CpuNative.ThreadHandle.Observe(_game, item);
					if (threadHandle != null && threadHandle.Alive)
					{
						long num2 = TryRead(threadHandle.Affinity, 0L);
						if (num2 != 0L)
						{
							dictionary.Add(item, new ThreadSample(item, threadHandle.Started, num2));
						}
					}
				}
			}
		}
		uint[]? array2 = (topology.CanSetCpuSets ? TryRead(_game.DefaultSets, null) : null);
		int[]? array3 = ((array2 == null) ? null : MapSoft(topology, array2));
		if (!_game.Current || !_catalog())
		{
			throw new InvalidOperationException("游戏身份已变化。");
		}
		bool usable = !_unsafe && (_journal != null || !File.Exists(_journalPath));
		bool inspectHard = hard.HasValue && system.HasValue;
		bool flag = usable && inspectHard && hard.HasValue && TryRead(() => CpuNative.UniformThreads(_game.Handle, Pid, hard.Value), otherwise: false);
		if (_hard != null && hard.HasValue && hard.GetValueOrDefault() != _hard.Last)
		{
			_hard.Drifted = true;
		}
		if (_soft != null && array2 != null && !EqualSets(array2, _soft.Last))
		{
			_soft.Drifted = true;
		}
		foreach (OwnedThread value2 in _threads.Values)
		{
			if (dictionary.TryGetValue(value2.Handle.Id, out var value) && value.Started == value2.Handle.Started && value.Mask != value2.Value.Last)
			{
				value2.Value.Drifted = true;
			}
		}
		List<string> list = new List<string>();
		if (_soft != null)
		{
			list.Add("process-soft");
		}
		if (_directHard && _hard != null)
		{
			list.Add("process-hard");
		}
		if (_wholeEdited && _hard != null)
		{
			list.Add("whole-core");
		}
		if (_threads.Values.Any((OwnedThread t) => t.Handle.Alive))
		{
			list.Add("thread-hard");
		}
		string text = Guid.NewGuid().ToString("N");
		_ticket = new Ticket(text, Environment.TickCount64 + 90000, num, membershipRevision, topology, hard, system, array2, dictionary, flag, usable && array3 != null);
		int[] processHardCpus = (hard.HasValue ? topology.CpusOfMask(hard.Value).ToArray() : Array.Empty<int>());
		int[] avoidedCoreIndices = (hard.HasValue ? (from c in topology.PhysicalCores
			where c.Mask != 0L && (hard.Value & c.Mask) == 0
			select c.Index).ToArray() : Array.Empty<int>());
		return new CpuAffinitySnapshot
		{
			GameId = GameId,
			Pid = Pid,
			ProcessStarted = Birth(_game.Started),
			MembershipRevision = membershipRevision,
			ConfigRevision = num,
			TopologyRevision = revision,
			AffinityRevision = text,
			CanSetProcessHard = flag,
			CanSetProcessSoft = (usable && array3 != null),
			CanSetThreadHard = (usable && inspectHard),
			CanSetWholeCore = (flag && topology.PhysicalCoreCount >= 2),
			AvailableCpus = topology.AvailableCpus.ToArray(),
			SystemHardCpus = (system.HasValue ? topology.CpusOfMask(system.Value).ToArray() : Array.Empty<int>()),
			ProcessHardCpus = processHardCpus,
			ProcessSoftCpus = (array3 ?? Array.Empty<int>()),
			Threads = (from t in dictionary.Values
				orderby t.Id
				select new CpuThreadAffinityState(t.Id, Birth(t.Started), topology.CpusOfMask(t.Mask).ToArray(), usable && inspectHard)).ToArray(),
			ThreadListTruncated = threadListTruncated,
			PreservedCoreIndices = _reserved.ToArray(),
			AvoidedCoreIndices = avoidedCoreIndices,
			OriginalFields = list.ToArray(),
			Message = ((!usable) ? "发现未确认的本局记录；没有强制重写，请重启游戏后核对。" : (inspectHard ? "已读取本局范围。软偏好不等于每条线程的实际运行核心。" : "仅可核实软偏好；无法完整读写或还原此机器的跨组硬绑定。"))
		};
	}

	private static int[]? MapSoft(CpuTopology topology, uint[] sets)
	{
		uint[] sets2 = sets;
		int[] array = (from c in topology.Processors
			where sets2.Contains(c.SetId)
			select c.Number).ToArray();
		if (array.Length != sets2.Length)
		{
			return null;
		}
		return array;
	}

	private CpuTopology Guard(Ticket basis, bool forWrite)
	{
		if (!_game.Current || !_catalog() || !_store.MatchesSnapshot(GameId, basis.Config, basis.Membership))
		{
			throw new InvalidOperationException("游戏实例或配置已变化。");
		}
		CpuTopology cpuTopology = CpuTopology.DetectFor(_game.Handle);
		if (!cpuTopology.CanSetCpuSets || cpuTopology.Mapping != basis.Topology.Mapping)
		{
			throw new InvalidOperationException("处理器映射已变化。");
		}
		if (forWrite && _unsafe)
		{
			throw new InvalidOperationException("有未确认的本局改动。");
		}
		return cpuTopology;
	}

	internal CpuApplyState ObserveStatus(long configRevision)
	{
		RetireThreads();
		bool flag = _hard != null || _soft != null || _threads.Count != 0;
		bool flag2 = !_unsafe && TryRead(() => _game.Current && _catalog() && (_hard == null || MatchesOwned(_hard)) && (_soft == null || MatchesOwned(_soft)) && _threads.Values.All((OwnedThread x) => x.Handle.Alive && MatchesOwned(x.Value)), otherwise: false);
		return new CpuApplyState
		{
			GameId = GameId,
			Pid = Pid,
			ConfigRevision = configRevision,
			Applied = (flag2 && flag),
			CorePolicy = "live-edit",
			Message = ((!flag2) ? "本局手动调度有未确认或外部更改，未重复写入。" : "本局手动亲和运行中；已保存的策略将在下次游戏启动时套用。")
		};
	}

	private void RetireThreads()
	{
		KeyValuePair<int, OwnedThread>[] array = _threads.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<int, OwnedThread> keyValuePair = array[i];
			var (key, ownedThread2) = keyValuePair;
			if (ownedThread2.Handle.Ended)
			{
				_threads.Remove(key);
				ownedThread2.Handle.Dispose();
			}
		}
	}

	private static bool MatchesOwned<T>(Owned<T> owner) where T : notnull
	{
		if (owner.Drifted)
		{
			return false;
		}
		if (owner.Equal(owner.Read(), owner.Last))
		{
			return true;
		}
		owner.Drifted = true;
		return false;
	}

	private static bool ValidIds(int[]? ids, int limit)
	{
		if (ids != null && ids.Length <= 4096 && ids.All((int n) => n >= 0 && n < limit))
		{
			return ids.Distinct().Count() == ids.Length;
		}
		return false;
	}

	internal CpuScheduleChangeResult Change(CpuAffinityRequest request, Ticket basis)
	{
		try
		{
			CpuTopology topology = Guard(basis, forWrite: true);
			if (!ValidIds(request.Cpus, 4194304) || !ValidIds(request.ReservedCoreIndices, 4096))
			{
				return Fail("invalid_rule");
			}
			string action = request.Action;
			bool flag = action == "thread-hard" || action == "thread-hard-default" || (action == "restore-original" && request.Field == "thread-hard");
			bool flag2 = action == "restore-original";
			bool flag3 = flag != (request.ThreadId.HasValue && !string.IsNullOrEmpty(request.ThreadStarted)) || (!flag && (request.ThreadId.HasValue || request.ThreadStarted != null)) || (action != "whole-core" && request.ReservedCoreIndices.Length != 0);
			if (!flag3)
			{
				bool flag4;
				switch (action)
				{
				case "process-soft":
				case "process-hard":
				case "thread-hard":
					flag4 = true;
					break;
				default:
					flag4 = false;
					break;
				}
				flag3 = !flag4 && request.Cpus.Length != 0;
			}
			bool flag5 = flag3;
			if (!flag5)
			{
				bool flag6 = request.Persist;
				if (flag6)
				{
					bool flag7;
					switch (action)
					{
					case "process-soft":
					case "process-hard":
					case "whole-core":
						flag7 = true;
						break;
					default:
						flag7 = false;
						break;
					}
					flag6 = !flag7;
				}
				flag5 = flag6;
			}
			if (flag5 || (!flag2 && request.Field != null))
			{
				return Fail("invalid_rule");
			}
			CpuScheduleChangeResult result;
			switch (action)
			{
			case "process-soft":
			case "process-soft-default":
				result = SetSoft(request, basis, topology);
				break;
			case "process-hard":
			case "process-hard-default":
			case "whole-core":
				result = SetHard(request, basis, topology);
				break;
			case "thread-hard":
			case "thread-hard-default":
				result = SetThread(request, basis, topology);
				break;
			case "restore-original":
				result = RestoreItem(request, basis, topology);
				break;
			default:
				result = Fail("invalid_rule");
				break;
			}
			return result;
		}
		catch (Exception e) when (CpuScheduleSession.Expected(e))
		{
			return Fail(_unsafe ? "restore_unconfirmed" : "stale_affinity");
		}
	}

	private CpuScheduleChangeResult Apply<T>(string field, Ticket basis, T before, T target, ref Owned<T>? owner, Func<T> read, Func<T, T, bool> write, Func<T, T, bool>? compare, Func<CpuScheduleChangeResult>? save, CpuNative.ThreadHandle? thread = null) where T : notnull
	{
		CpuNative.ThreadHandle? thread2 = thread;
		Ticket basis2 = basis;
		Func<T> read2 = read;
		T before2 = before;
		T target2 = target;
		Func<T, T, bool> write2 = write;
		string field2 = field;
		Func<T, T, bool> equal = compare ?? new Func<T, T, bool>(EqualityComparer<T>.Default.Equals);
		if (owner != null && (owner.Mapping != basis2.Topology.Mapping || owner.Drifted || !equal(owner.Last, before2)))
		{
			owner.Drifted = true;
			return Fail("stale_affinity");
		}
		T original = (T)((owner == null) ? ((object)before2) : ((object)owner.Original));
		bool flag = !equal(before2, target2);
		bool flag2 = false;
		bool accepted = false;
		bool flag3 = false;
		bool flag4 = false;
		try
		{
			using (_store.HoldSnapshot(GameId, basis2.Config, basis2.Membership))
			{
				CpuTopology cpuTopology = Guard(basis2, forWrite: true);
				if ((thread2 != null && !thread2.Alive) || !equal(read2(), before2))
				{
					return Fail("stale_affinity");
				}
				if (flag)
				{
					EnsureJournal();
					Frame("prepared", field2, basis2, original, before2, target2, thread2);
					cpuTopology = Guard(basis2, forWrite: true);
					if ((thread2 != null && !thread2.Alive) || !equal(read2(), before2))
					{
						return Fail("stale_affinity");
					}
					if (field2 == "process-soft" && target2 is uint[] first && first.Except(from p in cpuTopology.Processors
						where p.Available
						select p.SetId).Any())
					{
						return Fail("unavailable_cpu");
					}
					flag2 = true;
					accepted = write2(before2, target2);
					if (!accepted || (thread2 != null && !thread2.Alive) || !equal(read2(), target2))
					{
						throw new InvalidOperationException("写入或读回未确认。");
					}
					Guard(basis2, forWrite: true);
					if (!equal(read2(), target2))
					{
						throw new InvalidOperationException("核对期间值已变化。");
					}
					Frame("verified", field2, basis2, original, before2, target2, thread2);
				}
			}
			if (save != null)
			{
				Guard(basis2, forWrite: true);
				if (!equal(read2(), target2))
				{
					throw new InvalidOperationException("保存前运行值已变化。");
				}
				CpuScheduleChangeResult cpuScheduleChangeResult = save();
				flag4 = cpuScheduleChangeResult.Changed;
				if (!cpuScheduleChangeResult.Ok)
				{
					flag3 = true;
					throw new InvalidOperationException("每游戏配置未保存。");
				}
			}
		}
		catch (Exception e) when (CpuScheduleSession.Expected(e))
		{
			if (!flag2)
			{
				return Fail(flag3 ? "persist_failed" : "write_failed");
			}
			bool restored = TryRead(delegate
			{
				if (!_game.Ended)
				{
					CpuNative.ThreadHandle? threadHandle = thread2;
					if (threadHandle == null || !threadHandle.Ended)
					{
						if (!RecoveryGuard(basis2.Topology.Mapping, thread2))
						{
							return false;
						}
						T arg = read2();
						if (equal(arg, before2))
						{
							return true;
						}
						if (accepted && equal(arg, target2) && write2(arg, before2))
						{
							return equal(read2(), before2);
						}
						return false;
					}
				}
				return true;
			}, otherwise: false);
			TryRead(delegate
			{
				Frame(restored ? "compensated" : "uncertain", field2, basis2, original, before2, target2, thread2);
				return true;
			}, otherwise: false);
			if (!restored)
			{
				bool flag6 = (ManualMode = true);
				bool @unsafe = flag6;
				_unsafe = @unsafe;
			}
			return Fail((!restored) ? "restore_unconfirmed" : (flag3 ? "persist_failed" : "rolled_back"));
		}
		if (flag)
		{
			owner = (equal(original, target2) ? null : new Owned<T>(original, target2, basis2.Topology.Mapping, read2, write2, equal));
			ManualMode = true;
		}
		if (flag4)
		{
			ManualMode = true;
		}
		return CpuScheduleChangeResult.Success(flag || flag4);
	}

	private void EnsureJournal()
	{
		if (_journal == null)
		{
			if (Directory.CreateDirectory(Path.GetDirectoryName(_journalPath) ?? throw new IOException("Missing parent directory.")).Attributes.HasFlag(FileAttributes.ReparsePoint))
			{
				throw new IOException("调度原值目录不可确认。");
			}
			_journal = new FileStream(_journalPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.WriteThrough);
		}
	}

	private void Frame<T>(string phase, string field, Ticket basis, T original, T before, T target, CpuNative.ThreadHandle? thread)
	{
		FileStream fileStream = _journal ?? throw new InvalidOperationException("无法记录调度原值。");
		byte[] array = JsonSerializer.SerializeToUtf8Bytes(new
		{
			phase = phase,
			field = field,
			GameId = GameId,
			Pid = Pid,
			ProcessStarted = Birth(_game.Started),
			Mapping = basis.Topology.Mapping,
			Config = basis.Config,
			Membership = basis.Membership,
			ThreadId = thread?.Id,
			ThreadStarted = ((thread == null) ? null : Birth(thread.Started)),
			original = original,
			before = before,
			target = target
		});
		long length = fileStream.Length;
		if (length + array.Length + 1 > 4194304)
		{
			throw new IOException("本局操作记录达到上限。");
		}
		fileStream.Position = length;
		fileStream.Write(array);
		fileStream.WriteByte(10);
		fileStream.Flush(flushToDisk: true);
		fileStream.Position = length;
		byte[] array2 = new byte[array.Length];
		fileStream.ReadExactly(array2);
		if (!array2.AsSpan().SequenceEqual(array) || fileStream.ReadByte() != 10)
		{
			throw new IOException("本局原值记录无法读回。");
		}
	}

	private bool RecoveryGuard(string mapping, CpuNative.ThreadHandle? thread)
	{
		if (_game.Current && (thread == null || thread.Alive))
		{
			return CpuTopology.DetectFor(_game.Handle).Mapping == mapping;
		}
		return false;
	}

	private CpuScheduleChangeResult RestoreItem(CpuAffinityRequest request, Ticket basis, CpuTopology topology)
	{
		if (request.Field == "process-soft")
		{
			Owned<uint[]>? soft = _soft;
			if (soft == null)
			{
				return Fail("original_missing");
			}
			if (basis.CanSoft)
			{
				uint[]? sets = basis.Sets;
				if (sets != null && MapSoft(topology, soft.Original) != null)
				{
					return Apply("process-soft", basis, sets, soft.Original, ref _soft, soft.Read, soft.Write, EqualSets, null);
				}
			}
			return Fail("unsupported");
		}
		string? field = request.Field;
		if (field == "process-hard" || field == "whole-core")
		{
			bool flag = request.Field == "whole-core";
			Owned<long>? hard = _hard;
			if (hard == null || (flag ? (!_wholeEdited) : (!_directHard)))
			{
				return Fail("original_missing");
			}
			if (!basis.CanHard || !basis.Hard.HasValue)
			{
				return Fail("conflicting_affinity");
			}
			long result = (flag ? _hardBase : _initialHardBase);
			long hardBase = result;
			int[] array = (flag ? _initialReserved : _reserved);
			if (array.Length != 0 && topology.AvoidWholeCores(array, result, out result) != null)
			{
				return Fail("unavailable_cpu");
			}
			uint[]? sets2 = basis.Sets;
			if (sets2 != null && sets2.Length != 0)
			{
				int[]? array2 = MapSoft(topology, sets2);
				if (array2 != null && (topology.MaskOf(array2) & ~result) != 0L)
				{
					return Fail("conflicting_affinity");
				}
			}
			CpuScheduleChangeResult cpuScheduleChangeResult = Apply("process-hard", basis, basis.Hard.Value, result, ref _hard, hard.Read, hard.Write, null, null);
			if (cpuScheduleChangeResult.Ok)
			{
				if (flag)
				{
					_wholeEdited = false;
				}
				else
				{
					_directHard = false;
				}
				_reserved = array;
				_hardBase = hardBase;
			}
			return cpuScheduleChangeResult;
		}
		if (request.Field == "thread-hard")
		{
			if (!request.ThreadId.HasValue || !_threads.TryGetValue(request.ThreadId.Value, out OwnedThread? value))
			{
				return Fail("original_missing");
			}
			if (!(Birth(value.Handle.Started) != request.ThreadStarted) && basis.Threads.TryGetValue(value.Handle.Id, out ThreadSample? value2) && value2.Started == value.Handle.Started)
			{
				long? hard2 = basis.Hard;
				if (hard2.HasValue)
				{
					long valueOrDefault = hard2.GetValueOrDefault();
					if ((value.Value.Original & ~valueOrDefault) == 0L)
					{
						Owned<long>? owner = value.Value;
						CpuScheduleChangeResult result2 = Apply("thread-hard", basis, value2.Mask, owner.Original, ref owner, owner.Read, owner.Write, null, null, value.Handle);
						if (owner != null)
						{
							_threads[value.Handle.Id] = new OwnedThread(value.Handle, owner);
							return result2;
						}
						_threads.Remove(value.Handle.Id);
						value.Handle.Dispose();
						return result2;
					}
				}
			}
			return Fail("stale_affinity");
		}
		if (request.Field == "all")
		{
			if (_hard == null && _soft == null && _threads.Count == 0)
			{
				return Fail("original_missing");
			}
			if (!RestoreOwnedFields())
			{
				return Fail("restore_unconfirmed");
			}
			_reserved = _initialReserved.ToArray();
			_directHard = (_wholeEdited = false);
			_hardBase = _initialHardBase;
			return CpuScheduleChangeResult.Success(changed: true);
		}
		return Fail("invalid_rule");
	}

	private bool RestoreField<T>(Owned<T> owned, CpuNative.ThreadHandle? thread = null) where T : notnull
	{
		CpuNative.ThreadHandle? thread2 = thread;
		Owned<T> owned2 = owned;
		return TryRead(delegate
		{
			if (!_game.Ended)
			{
				CpuNative.ThreadHandle? threadHandle = thread2;
				if (threadHandle == null || !threadHandle.Ended)
				{
					if (!RecoveryGuard(owned2.Mapping, thread2))
					{
						return false;
					}
					T arg = owned2.Read();
					if (owned2.Equal(arg, owned2.Original))
					{
						return true;
					}
					if (owned2.Drifted || !owned2.Equal(arg, owned2.Last))
					{
						return false;
					}
					if (owned2.Original is uint[] sets)
					{
						CpuTopology cpuTopology = CpuTopology.DetectFor(_game.Handle);
						if (cpuTopology.Mapping != owned2.Mapping || MapSoft(cpuTopology, sets) == null)
						{
							return false;
						}
					}
					if (owned2.Write(arg, owned2.Original))
					{
						return owned2.Equal(owned2.Read(), owned2.Original);
					}
					return false;
				}
			}
			return true;
		}, otherwise: false);
	}

	private bool RestoreOwnedFields()
	{
		bool flag = true;
		KeyValuePair<int, OwnedThread>[] array = _threads.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<int, OwnedThread> keyValuePair = array[i];
			if (RestoreField(keyValuePair.Value.Value, keyValuePair.Value.Handle))
			{
				_threads.Remove(keyValuePair.Key);
				keyValuePair.Value.Handle.Dispose();
			}
			else
			{
				flag = false;
			}
		}
		if (_hard != null)
		{
			if (flag && !_unsafe && RestoreField(_hard))
			{
				_hard = null;
			}
			else
			{
				flag = false;
			}
		}
		if (_soft != null)
		{
			if (RestoreField(_soft))
			{
				_soft = null;
			}
			else
			{
				flag = false;
			}
		}
		if (flag)
		{
			return !_unsafe;
		}
		return false;
	}

	internal bool Release()
	{
		_ticket = null;
		_released = _game.Ended || RestoreOwnedFields();
		return _released;
	}

	public void Dispose()
	{
		foreach (OwnedThread value in _threads.Values)
		{
			value.Handle.Dispose();
		}
		_hardWriter?.Dispose();
		_softWriter?.Dispose();
		_game.Dispose();
		_journal?.Dispose();
		if (_released && _journal != null)
		{
			TryRead(delegate
			{
				File.Delete(_journalPath);
				return true;
			}, otherwise: false);
		}
	}
}
