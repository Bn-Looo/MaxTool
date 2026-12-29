using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.Core.Scheduling;

internal sealed class CpuScheduleSession : IDisposable
{
	private abstract class Field
	{
		public readonly string Name;

		public readonly CpuNative.ThreadHandle? Thread;

		public bool Changed { get; protected set; }

		public bool Unconfirmed { get; protected set; }

		protected Field(string name, CpuNative.ThreadHandle? thread)
		{
			Name = name;
			Thread = thread;
		}

		public abstract void Apply();

		public abstract bool Matches();

		public abstract bool Restore();

		public abstract object Describe();
	}

	private sealed class Field<T> : Field where T : notnull
	{
		private readonly Func<T> _read;

		private readonly Func<T, bool> _write;

		private readonly Func<T, T, bool> _equal;

		private readonly T _request;

		internal readonly T Before;

		private bool _drifted;

		internal bool Live => Thread?.Alive ?? true;

		internal Field(string name, Func<T> read, Func<T, bool> write, T request, CpuNative.ThreadHandle? thread = null, Func<T, T, bool>? equal = null, object? expected = null)
			: base(name, thread)
		{
			_read = read;
			_write = write;
			_request = request;
			_equal = equal ?? new Func<T, T, bool>(EqualityComparer<T>.Default.Equals);
			Before = read();
			if (expected is T arg && !_equal(arg, Before))
			{
				throw new InvalidOperationException("准备操作时原值发生变化。");
			}
		}

		public override object Describe()
		{
			return new
			{
				Name = Name,
				ThreadId = Thread?.Id,
				Birth = Thread?.Started,
				Before = Before,
				Request = _request,
				Changed = base.Changed
			};
		}

		public override void Apply()
		{
			if (!Live || !_equal(_read(), Before))
			{
				throw new InvalidOperationException("对象或原值发生变化，未继续写入。");
			}
			if (!_equal(Before, _request))
			{
				base.Unconfirmed = true;
				if (!_write(_request) || !Live || !_equal(_read(), _request))
				{
					throw new InvalidOperationException("请求被拒绝或读回未确认，已停止后续操作。");
				}
				base.Unconfirmed = false;
				base.Changed = true;
			}
		}

		public override bool Matches()
		{
			if (!_drifted && Live && _equal(_read(), _request))
			{
				return true;
			}
			_drifted = true;
			return false;
		}

		public override bool Restore()
		{
			if (!Live)
			{
				return false;
			}
			T arg = _read();
			if (_equal(arg, Before))
			{
				return true;
			}
			if (!base.Changed || base.Unconfirmed || _drifted || !_equal(arg, _request))
			{
				return false;
			}
			if (_write(Before) && Live)
			{
				return _equal(_read(), Before);
			}
			return false;
		}
	}

	private readonly CpuScheduleStore _store;

	private readonly CpuNative.GameHandle _game;

	private readonly CpuScheduleSettings _rule;

	private readonly Func<bool> _catalogMatches;

	private readonly List<Field> _processChanges = new List<Field>();

	private readonly List<Field> _threadChanges = new List<Field>();

	private readonly Dictionary<int, CpuNative.ThreadHandle> _threads = new Dictionary<int, CpuNative.ThreadHandle>();

	private readonly Dictionary<int, long> _samples = new Dictionary<int, long>();

	private readonly Dictionary<int, long> _cumulative = new Dictionary<int, long>();

	private readonly HashSet<int> _pinned = new HashSet<int>();

	private readonly HashSet<int> _renderPinned = new HashSet<int>();

	private readonly HashSet<int> _logicPinned = new HashSet<int>();

	private readonly string _journalPath;

	private FileStream? _journal;

	private bool _retired;

	private SafeProcessHandle? _self;

	private CpuTopology? _sessionTopology;
	private CpuTopology _topology => _sessionTopology ?? throw new InvalidOperationException("CPU topology has not been detected.");

	private CpuAffinityPlan _plan = new CpuAffinityPlan(0L, 0L, 0L, 0L, 0L);

	private int _attempts;

	private long _sampleStarted;

	private long _lastDiscovery;

	private bool _incomplete;

	private bool _isolated;

	private int _leaderThreadId = -1;

	private int _leaderWindows;

	private long _sampleRoundStarted;

	private long _cumulativeTotalTicks;

	private double _pinnedShare;

	private long _initialMask;

	private string _policy
	{
		get
		{
			if (_rule.ReservedCoreIndices.Count == 0)
			{
				if (!_rule.CoreRangeOn)
				{
					return "preserve";
				}
				return _rule.CorePolicy;
			}
			return "hard";
		}
	}

	private bool HasHardWrite
	{
		get
		{
			bool flag = _rule.ReservedCoreIndices.Count != 0;
			if (!flag)
			{
				bool flag2 = _rule.CoreRangeOn;
				if (flag2)
				{
					string corePolicy = _rule.CorePolicy;
					flag2 = ((corePolicy == "hard" || corePolicy == "hard-default") ? true : false);
				}
				flag = flag2;
			}
			return flag;
		}
	}

	private string SoftPolicy
	{
		get
		{
			if (!(_rule.SoftCpuSetMode != "unchanged"))
			{
				if (!(_policy == "soft"))
				{
					if (!(_policy == "system-default"))
					{
						return "unchanged";
					}
					return "default";
				}
				return "select";
			}
			return _rule.SoftCpuSetMode;
		}
	}

	private IReadOnlyList<int> SoftTargets
	{
		get
		{
			if (!(_rule.SoftCpuSetMode == "select"))
			{
				if (!(_policy == "soft"))
				{
					return new List<int>();
				}
				return _rule.CoreCpus;
			}
			return _rule.SoftCpus;
		}
	}

	internal string GameId { get; }

	internal int Pid => _game.Pid;

	internal long ConfigRevision => _rule.ConfigRevision;

	private bool IsGlobalFallback => ConfigRevision < 0;

	internal (long Basis, int[] Cores)? ExistingReservation
	{
		get
		{
			if (_rule.ReservedCoreIndices.Count != 0 && _topology != null)
			{
				return ((_rule.CoreRangeOn && _rule.CorePolicy == "hard") ? _topology.MaskOf(_rule.CoreCpus) : ((_rule.CoreRangeOn && _rule.CorePolicy == "hard-default") ? _game.SystemAffinity() : _initialMask), _rule.ReservedCoreIndices.ToArray());
			}
			return null;
		}
	}

	internal CpuScheduleSession(CpuScheduleStore store, string id, int pid, string image, CpuScheduleSettings rule, Func<bool> catalogMatches)
	{
		_store = store;
		GameId = id;
		_rule = rule;
		_catalogMatches = catalogMatches;
		_game = CpuNative.GameHandle.Open(pid, image, rule);
		_journalPath = $"{store.FilePath}.active-{pid}-{_game.Started}";
	}

	internal static bool Expected(Exception e)
	{
		if (e is Win32Exception || e is IOException || e is InvalidDataException || e is InvalidOperationException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException || e is SecurityException || e is EntryPointNotFoundException || e is DllNotFoundException || e is OverflowException || e is JsonException || e is ExternalException)
		{
			return true;
		}
		return false;
	}

	internal bool SameInstance(string id, int pid, string image)
	{
		if (pid == Pid && StringComparer.OrdinalIgnoreCase.Equals(id, GameId) && CpuNative.SamePath(image, _game.Image))
		{
			return _game.Alive;
		}
		return false;
	}

	internal void Start()
	{
		_sessionTopology = CpuTopology.DetectFor(_game.Handle);
		if (!_topology.CanSetCpuSets)
		{
			throw new InvalidOperationException("处理器拓扑不可用。");
		}
		_initialMask = (_topology.CanSetAffinity ? _game.Affinity() : 0);
		string? text = _topology.Plan(_rule, _initialMask, out _plan);
		if (text != null)
		{
			throw PlanIssue(text);
		}
		if (HasHardWrite)
		{
			if ((_plan.ProcessMask & ~_game.SystemAffinity()) != 0L)
			{
				throw PlanIssue("unavailable_cpu");
			}
			_processChanges.Add(new Field<long>("process-mask", _game.Affinity, (long mask) => CpuNative.UniformThreads(_game.Handle, Pid, (mask == _initialMask) ? _plan.ProcessMask : _initialMask) && _game.SetAffinity(mask), _plan.ProcessMask, null, null, _initialMask));
			if (_rule.CoreIsolation && _rule.CoreRangeOn && _rule.CorePolicy == "hard")
			{
				_self = CpuNative.OpenSelf();
				long initial = CpuNative.ReadSelf(_self);
				long target = _plan.SelfMask & initial;
				if (_topology.PhysicalCoresInMask(target) < 2)
				{
					throw PlanIssue("insufficient_cores");
				}
				_processChanges.Add(new Field<long>("self-mask", () => CpuNative.ReadSelf(_self), (long mask) => CpuNative.UniformThreads(_self, Environment.ProcessId, (mask == initial) ? target : initial) && CpuNative.SetSelf(_self, mask), target, null, null, initial));
			}
		}
		if (SoftPolicy != "unchanged")
		{
			uint[] request = ((SoftPolicy == "default") ? Array.Empty<uint>() : (from row in _topology.Processors
				where SoftTargets.Contains(row.Number)
				select row.SetId).Order().ToArray());
			Field<uint[]> field = new Field<uint[]>("cpu-sets", _game.DefaultSets, _game.SetDefaults, request, null, (uint[] a, uint[] b) => a.AsSpan().SequenceEqual(b));
			if (field.Before.Except(from row in _topology.Processors
				where row.Available
				select row.SetId).Any())
			{
				throw new InvalidOperationException("原始 CPU Sets 无法安全还原，未修改。");
			}
			_processChanges.Add(field);
		}
		if (_rule.PriorityClass != "leave")
		{
			uint request2 = _rule.PriorityClass switch
			{
				"high" => 128u, 
				"above-normal" => 32768u, 
				"normal" => 32u, 
				"low" => 16384u, 
				_ => throw PlanIssue("invalid_rule"), 
			};
			Field<uint> field2 = new Field<uint>("priority", _game.Priority, _game.SetPriority, request2);
			if (PriorityLabel(field2.Before) == "unknown")
			{
				throw new InvalidOperationException("原优先级不在允许还原的范围。");
			}
			_processChanges.Add(field2);
		}
		Guard(beforeWrite: true);
		if (File.Exists(_journalPath))
		{
			throw new InvalidOperationException("此局已有调度记录，无法确认原设置，请先退出游戏。");
		}
		_journal = new FileStream(_journalPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.WriteThrough);
		Apply(_processChanges);
		_isolated = _self != null;
		if (_rule.RenderAffinityOn)
		{
			TakeSample();
		}
	}

	private static InvalidOperationException PlanIssue(string reason)
	{
		return new InvalidOperationException(reason switch
		{
			"insufficient_cores" => "整核避让或隔离没有足够的完整核心，未套用。", 
			"topology_changed" => "处理器拓扑已变化，或无法完整恢复跨组亲和性，请重新确认。", 
			"unavailable_cpu" => "指定核心不在当前游戏可用范围内，未套用。", 
			_ => "调度选项不兼容，未套用。", 
		});
	}

	private static string PriorityLabel(uint raw)
	{
		return raw switch
		{
			128u => "high", 
			32768u => "above-normal", 
			32u => "normal", 
			16384u => "low", 
			_ => "unknown", 
		};
	}

	private void Guard(bool beforeWrite, bool storeHeld = false)
	{
		if (!_game.Alive || !_catalogMatches())
		{
			throw new InvalidOperationException("游戏实例或目录归属已变化。");
		}
		if (beforeWrite && (!_game.Current || (!storeHeld && !IsGlobalFallback && !_store.Matches(GameId, ConfigRevision))))
		{
			throw new InvalidOperationException("进程归属或磁盘方案变更，停止调度。");
		}
		if (!beforeWrite)
		{
			using (IsGlobalFallback ? null : _store.HoldCurrent(GameId, ConfigRevision))
			{
				if (CpuTopology.Current.Mapping == _topology.Mapping)
				{
					return;
				}
			}
		}
		CpuTopology cpuTopology = CpuTopology.DetectFor(_game.Handle);
		if (cpuTopology.Mapping != _topology.Mapping)
		{
			throw PlanIssue("topology_changed");
		}
		if (beforeWrite && _rule.HasAffinityPlan)
		{
			long mask = (_plan.RenderMask | _plan.AvoidMask | _plan.SelfMask | ((_policy == "hard") ? _plan.ProcessMask : 0)) & _topology.MaskOf(_topology.AvailableCpus);
			if (cpuTopology.CpusOfMask(mask).Except(cpuTopology.AvailableCpus).Any() || (SoftPolicy == "select" && SoftTargets.Except(cpuTopology.AvailableCpus).Any()))
			{
				throw PlanIssue("unavailable_cpu");
			}
		}
	}

	private void Apply(IReadOnlyList<Field> fields)
	{
		if (fields.Count == 0)
		{
			return;
		}
		using (IsGlobalFallback ? null : _store.HoldCurrent(GameId, ConfigRevision))
		{
			Guard(beforeWrite: true, storeHeld: true);
			Record("prepared", fields);
			Field? field = null;
			foreach (Field field2 in fields)
			{
				Guard(beforeWrite: true, storeHeld: true);
				if (!_game.Alive || (field != null && !field.Matches()) || (field2.Thread != null && !_processChanges.All((Field f) => f.Matches())))
				{
					throw new InvalidOperationException("上一项读回已失效，未继续操作。");
				}
				field2.Apply();
				field = field2;
			}
			Guard(beforeWrite: true, storeHeld: true);
			if (fields.Any((Field f) => !f.Matches()))
			{
				throw new InvalidOperationException("有字段读回不符。");
			}
			Record("verified", fields);
		}
	}

	private void Record(string phase, IReadOnlyList<Field> fields)
	{
		if (_journal == null)
		{
			throw new InvalidOperationException("缺少本局操作记录。");
		}
		byte[] array = JsonSerializer.SerializeToUtf8Bytes(new
		{
			phase = phase,
			GameId = GameId,
			ConfigRevision = ConfigRevision,
			Pid = Pid,
			Started = _game.Started,
			Mapping = _topology.Mapping,
			fields = fields.Select((Field f) => f.Describe()).ToArray()
		});
		long length = _journal.Length;
		if (length + array.Length > 16777216)
		{
			throw new IOException("调度记录达到上限。");
		}
		_journal.Position = length;
		_journal.Write(array);
		_journal.WriteByte(10);
		_journal.Flush(flushToDisk: true);
		_journal.Position = length;
		byte[] array2 = new byte[array.Length];
		_journal.ReadExactly(array2);
		if (!array2.AsSpan().SequenceEqual(array) || _journal.ReadByte() != 10)
		{
			throw new IOException("无法核对本局操作记录。");
		}
	}

	internal CpuApplyState Poll()
	{
		Guard(beforeWrite: false);
		if (!_processChanges.All((Field f) => f.Matches()))
		{
			throw new InvalidOperationException("进程设置已被外部更改，停止重复写入。");
		}
		if (_rule.RenderAffinityOn)
		{
			RetireEnded();
			if (_pinned.Count == 0)
			{
				if (_samples.Count == 0)
				{
					if (_attempts >= 8)
					{
						throw new InvalidOperationException("未找到可核实的活跃线程，已停止本局调度。");
					}
					TakeSample();
				}
				else if (Environment.TickCount64 - _sampleStarted >= 300)
				{
					AnalyzeWindow();
					long num = Environment.TickCount64 - _sampleRoundStarted;
					if ((num < 10000 || _leaderWindows < 3 || !TryPinSample()) && num >= 20000)
					{
						CloseThreads();
						if (_attempts >= 2)
						{
							throw new InvalidOperationException("10 秒采样内未识别到占比 ≥35% 且稳定的渲染线程，本局不绑定。");
						}
					}
				}
			}
			else if (_rule.FullCoreAvoid && Environment.TickCount64 - _lastDiscovery >= 2000)
			{
				_lastDiscovery = Environment.TickCount64;
				List<Field> list = new List<Field>();
				_incomplete = false;
				int[] array = _game.Threads();
				foreach (int num2 in array)
				{
					if (!_threads.ContainsKey(num2))
					{
						CpuNative.ThreadHandle? threadHandle = CpuNative.ThreadHandle.Capture(_game, num2);
						if (threadHandle == null)
						{
							_incomplete = true;
							continue;
						}
						_threads.Add(num2, threadHandle);
						PlanThread(list, threadHandle, candidate: false);
					}
				}
				_threadChanges.AddRange(list);
				Apply(list);
			}
		}
		return Read();
	}

	private void RetireEnded()
	{
		bool flag = false;
		KeyValuePair<int, CpuNative.ThreadHandle>[] array = _threads.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<int, CpuNative.ThreadHandle> keyValuePair = array[i];
			var (num2, handle) = keyValuePair;
			if (handle.Ended)
			{
				_threadChanges.RemoveAll((Field f) => f.Thread == handle);
				if (_renderPinned.Contains(num2) || _logicPinned.Contains(num2))
				{
					flag = true;
				}
				_pinned.Remove(num2);
				_renderPinned.Remove(num2);
				_logicPinned.Remove(num2);
				_samples.Remove(num2);
				_cumulative.Remove(num2);
				_threads.Remove(num2);
				handle.Dispose();
			}
		}
		if ((_pinned.Count == 0 || flag) && _threadChanges.Count != 0)
		{
			if (!Undo(_threadChanges))
			{
				throw new InvalidOperationException("原采样线程已结束，其他线程的设置无法完整还原。");
			}
			_threadChanges.Clear();
			CloseThreads();
			_attempts = 0;
		}
	}

	private void TakeSample()
	{
		if (_threads.Count > 0)
		{
			CloseThreads();
		}
		_attempts++;
		_incomplete = false;
		_cumulative.Clear();
		_cumulativeTotalTicks = 0L;
		_leaderThreadId = -1;
		_leaderWindows = 0;
		_samples.Clear();
		int[] array = _game.Threads();
		foreach (int num in array)
		{
			CpuNative.ThreadHandle? threadHandle = CpuNative.ThreadHandle.Capture(_game, num);
			if (threadHandle == null)
			{
				_incomplete = true;
				continue;
			}
			_threads.Add(num, threadHandle);
			if (threadHandle.Alive)
			{
				_samples[num] = threadHandle.UsedTime();
			}
		}
		_sampleStarted = Environment.TickCount64;
		_sampleRoundStarted = _sampleStarted;
	}

	private void AnalyzeWindow()
	{
		long tickCount = Environment.TickCount64;
		int num = -1;
		long num2 = -1L;
		Dictionary<int, long> dictionary = new Dictionary<int, long>();
		KeyValuePair<int, long>[] array = _samples.ToArray();
		for (int i = 0; i < array.Length; i++)
		{
			KeyValuePair<int, long> keyValuePair = array[i];
			if (_threads.TryGetValue(keyValuePair.Key, out CpuNative.ThreadHandle? value) && value.Alive)
			{
				long num3 = value.UsedTime();
				long num4 = Math.Max(0L, num3 - keyValuePair.Value);
				dictionary[keyValuePair.Key] = num3;
				_cumulative[keyValuePair.Key] = _cumulative.GetValueOrDefault(keyValuePair.Key) + num4;
				_cumulativeTotalTicks += num4;
				if (num4 > num2 || (num4 == num2 && (num < 0 || keyValuePair.Key < num)))
				{
					num2 = num4;
					num = keyValuePair.Key;
				}
			}
		}
		_samples.Clear();
		foreach (KeyValuePair<int, long> item in dictionary)
		{
			_samples[item.Key] = item.Value;
		}
		_sampleStarted = tickCount;
		if (num >= 0 && _cumulativeTotalTicks > 0)
		{
			if (num == _leaderThreadId)
			{
				_leaderWindows++;
				return;
			}
			_leaderThreadId = num;
			_leaderWindows = 1;
		}
	}

	private bool TryPinSample()
	{
		if (_leaderThreadId < 0 || _cumulativeTotalTicks <= 0)
		{
			return false;
		}
		CpuNative.ThreadHandle? value;
		KeyValuePair<int, long>[] array = _cumulative.Where(delegate(KeyValuePair<int, long> kv)
		{
			Dictionary<int, CpuNative.ThreadHandle> threads = _threads;
			KeyValuePair<int, long> keyValuePair5 = kv;
			return threads.TryGetValue(keyValuePair5.Key, out value) && value.Alive;
		}).OrderByDescending(delegate(KeyValuePair<int, long> kv)
		{
			KeyValuePair<int, long> keyValuePair4 = kv;
			return keyValuePair4.Value;
		}).ThenBy(delegate(KeyValuePair<int, long> kv)
		{
			KeyValuePair<int, long> keyValuePair3 = kv;
			return keyValuePair3.Key;
		})
			.ToArray();
		if (array.Length == 0 || array[0].Key != _leaderThreadId)
		{
			return false;
		}
		double num = (double)array[0].Value / (double)_cumulativeTotalTicks;
		if (num < 0.35)
		{
			return false;
		}
		CpuNative.ThreadHandle threadHandle = _threads[array[0].Key];
		CpuNative.ThreadHandle? threadHandle2 = ((array.Length > 1) ? _threads[array[1].Key] : null);
		int num2 = threadHandle.Ideal();
		int[] preferred = ((num2 < 0) ? Array.Empty<int>() : new int[1] { num2 });
		int? num3 = threadHandle2?.Ideal();
		object obj;
		if (num3.HasValue)
		{
			int valueOrDefault = num3.GetValueOrDefault();
			if (valueOrDefault >= 0)
			{
				obj = new int[1] { valueOrDefault };
				goto IL_016b;
			}
		}
		obj = Array.Empty<int>();
		goto IL_016b;
		IL_016b:
		int[] logicPreferred = (int[])obj;
		string? text = _topology.Plan(_rule, _initialMask, preferred, out _plan, logicPreferred);
		if (text != null)
		{
			throw PlanIssue(text);
		}
		_renderPinned.Add(threadHandle.Id);
		_pinned.Add(threadHandle.Id);
		PlanThread(_threadChanges, threadHandle, candidate: true);
		if (threadHandle2 != null)
		{
			_logicPinned.Add(threadHandle2.Id);
			_pinned.Add(threadHandle2.Id);
			PlanThread(_threadChanges, threadHandle2, candidate: false, logic: true);
		}
		KeyValuePair<int, CpuNative.ThreadHandle>[] array2 = _threads.ToArray();
		for (int i = 0; i < array2.Length; i++)
		{
			KeyValuePair<int, CpuNative.ThreadHandle> keyValuePair = array2[i];
			var (num5, threadHandle4) = keyValuePair;
			if (!_pinned.Contains(num5))
			{
				if (_rule.FullCoreAvoid && threadHandle4.Alive)
				{
					PlanThread(_threadChanges, threadHandle4, candidate: false);
					continue;
				}
				_threads.Remove(num5);
				threadHandle4.Dispose();
			}
		}
		Apply(_threadChanges);
		_pinnedShare = num;
		_attempts = 0;
		_lastDiscovery = Environment.TickCount64;
		_samples.Clear();
		_cumulative.Clear();
		_cumulativeTotalTicks = 0L;
		_leaderThreadId = -1;
		_leaderWindows = 0;
		return true;
	}

	private void PlanThread(List<Field> batch, CpuNative.ThreadHandle thread, bool candidate, bool logic = false)
	{
		long num = (logic ? ((_plan.LogicMask != 0L) ? _plan.LogicMask : _plan.RenderMask) : (candidate ? _plan.RenderMask : _plan.AvoidMask));
		long num2 = thread.Affinity();
		num &= num2;
		if (num == 0L)
		{
			throw new InvalidOperationException("线程已有亲和限制与所选核心冲突，未强制覆盖。");
		}
		batch.Add(new Field<long>(logic ? "logic-mask" : (candidate ? "candidate-mask" : "avoid-mask"), thread.Affinity, thread.SetAffinity, num, thread, null, num2));
		if ((candidate || logic) && _rule.GameThreadBoost)
		{
			int num3 = thread.Priority();
			if (num3 < -2)
			{
				throw new InvalidOperationException("不提升受特殊策略限制的线程。");
			}
			if (num3 < 1)
			{
				batch.Add(new Field<int>("thread-priority", thread.Priority, thread.SetPriority, 1, thread, null, num3));
			}
		}
	}

	internal CpuApplyState Read()
	{
		Guard(beforeWrite: false);
		if (_processChanges.Any((Field f) => !f.Matches()) || _threadChanges.Any((Field f) => !f.Matches()))
		{
			throw new InvalidOperationException("调度读回与请求不符，未重新覆盖。");
		}
		List<int> list = _renderPinned.Where((int t) => _threads[t].Alive).Order().ToList();
		List<int> list2 = _logicPinned.Where((int t) => _threads[t].Alive).Order().ToList();
		List<int> list3 = list.Concat(list2).Order().ToList();
		bool flag = _rule.RenderAffinityOn && list3.Count == 0;
		bool flag2 = _rule.RenderAffinityOn && _rule.FullCoreAvoid && _incomplete;
		List<int> list4 = new List<int>();
		string policy = _policy;
		if (policy == "soft" || policy == "system-default" || false || (_policy == "preserve" && SoftPolicy != "unchanged"))
		{
			uint[] ids = _game.DefaultSets();
			list4 = (from p in _topology.Processors
				where ids.Contains(p.SetId)
				select p.Number).ToList();
			if (list4.Count != ids.Length)
			{
				throw new InvalidOperationException("CPU Set 映射已失效。");
			}
		}
		else if (_topology.CanSetAffinity)
		{
			list4 = _topology.CpusOfMask(_game.Affinity()).ToList();
		}
		int num = _threadChanges.Count((Field f) => f.Name == "avoid-mask" && f.Changed);
		bool flag3 = list2.Count > 0 && _plan.LogicMask != 0L && (_plan.LogicMask & _plan.RenderMask) == 0;
		string message = (flag ? "正在累计采样（约 10 秒）：渲染线程占比需 ≥35% 且连续稳定后才固定；未达标不绑定。" : (flag2 ? "部分线程不可访问，未确认整核避让。" : ((_policy == "soft") ? "已读回进程首选 CPU Sets，不代表已硬绑定全部线程。" : ((_policy == "system-default") ? "已读回：进程默认 CPU Sets 已清空。" : ((_policy == "hard-default") ? "已读回单处理器组的系统进程范围。" : ((_rule.ReservedCoreIndices.Count > 0) ? $"已读回游戏进程整核避让：{_rule.ReservedCoreIndices.Count} 核。" : ((SoftPolicy == "select" && _policy == "preserve") ? "已读回进程首选 CPU Sets，不代表线程硬绑定。" : ((SoftPolicy == "default" && _policy == "preserve") ? "已读回：进程默认 CPU Sets 已清空。" : ((list.Count == 0) ? "已核对本局调度。" : ($"已确认渲染线程 {string.Join(',', list)}（占比 {_pinnedShare * 100.0:0}%）；" + ((list2.Count == 0) ? "未单独确认主逻辑线程；" : ((flag3 ? "主逻辑线程 " : "主逻辑线程（核心不足，未完全分核） ") + string.Join(',', list2) + "；")) + (_rule.FullCoreAvoid ? $"整核避让已调整 {num} 个线程。" : "")))))))))));
		string priorityClass = PriorityLabel(_game.Priority());
		if (!_game.Alive || _processChanges.Any((Field f) => !f.Matches()) || list3.Count != _pinned.Count)
		{
			throw new InvalidOperationException("最终读回时进程状态已变化。");
		}
		return new CpuApplyState
		{
			GameId = GameId,
			Pid = Pid,
			ConfigRevision = ConfigRevision,
			CorePolicy = _policy,
			Applied = (!flag && !flag2),
			Message = message,
			PriorityClass = priorityClass,
			AppliedCpus = list4,
			RenderThreadIds = list,
			LogicThreadIds = list2,
			RenderThreadShare = _pinnedShare,
			PinnedCoreIndices = ((list.Count == 0) ? new List<int>() : (from c in _topology.PhysicalCores
				where (c.Mask & _plan.RenderMask) != 0
				select c.Index).ToList()),
			LogicCoreIndices = ((list2.Count == 0) ? new List<int>() : (from c in _topology.PhysicalCores
				where (c.Mask & _plan.LogicMask) != 0
				select c.Index).ToList()),
			IsolationApplied = _isolated,
			AvoidedThreads = num
		};
	}

	private bool Undo(List<Field> fields)
	{
		bool result = true;
		for (int num = fields.Count - 1; num >= 0; num--)
		{
			Field field = fields[num];
			try
			{
				if (!(field.Name != "self-mask"))
				{
					goto IL_004f;
				}
				if (!_game.Ended)
				{
					CpuNative.ThreadHandle? thread = field.Thread;
					if (thread == null || !thread.Ended)
					{
						goto IL_004f;
					}
				}
				goto end_IL_0018;
				IL_004f:
				if (field.Changed || field.Unconfirmed)
				{
					if (field.Name != "self-mask" && !_game.Current)
					{
						result = false;
					}
					else
					{
						string name = field.Name;
						if (!(name == "priority") && !(name == "thread-priority") && 0 == 0 && _topology.Mapping != CpuTopology.DetectFor((field.Name == "self-mask") ? _self : _game.Handle).Mapping)
						{
							result = false;
						}
						else if (!field.Restore())
						{
							result = false;
						}
					}
				}
				end_IL_0018:;
			}
			catch (Exception e) when (Expected(e))
			{
				result = false;
			}
		}
		return result;
	}

	internal bool Restore()
	{
		if (_journal == null)
		{
			return true;
		}
		Field[] array = (from f in _processChanges.Concat(_threadChanges)
			where f.Changed || f.Unconfirmed
			select f).ToArray();
		bool flag = true;
		if (array.Length != 0)
		{
			try
			{
				Record("restoring-owned-only", array);
			}
			catch (Exception e) when (Expected(e))
			{
				flag = false;
			}
		}
		bool flag2 = Undo(_threadChanges);
		flag2 &= Undo(_processChanges);
		_retired = flag2 && flag;
		return flag2;
	}

	private void CloseThreads()
	{
		foreach (CpuNative.ThreadHandle value in _threads.Values)
		{
			value.Dispose();
		}
		_threads.Clear();
		_samples.Clear();
		_pinned.Clear();
		_renderPinned.Clear();
		_logicPinned.Clear();
		_cumulative.Clear();
		_cumulativeTotalTicks = 0L;
		_leaderThreadId = -1;
		_leaderWindows = 0;
		_pinnedShare = 0.0;
	}

	public void Dispose()
	{
		CloseThreads();
		_self?.Dispose();
		_game.Dispose();
		_journal?.Dispose();
		if (_retired)
		{
			try
			{
				File.Delete(_journalPath);
			}
			catch (Exception e) when (Expected(e))
			{
			}
		}
	}
}
