using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.App.Native;

internal sealed class DisplayFlipBook
{
	private sealed class FlipLane
	{
		private readonly long[] _stamps = new long[512];

		private int _next;

		private int _count;

		internal long Anchor { get; private set; }

		internal int Width { get; private set; }

		internal int Height { get; private set; }

		internal uint LastPresentId { get; private set; }

		internal void Reset()
		{
			_next = 0;
			_count = 0;
		}

		internal void Add(long stamp, int width, int height, uint presentId)
		{
			_stamps[_next] = stamp;
			_next = (_next + 1) % 512;
			_count = Math.Min(_count + 1, 512);
			Anchor = stamp;
			if (width > 0 && height > 0)
			{
				Width = width;
				Height = height;
			}
			if (presentId != 0)
			{
				LastPresentId = presentId;
			}
		}

		private long At(int age)
		{
			return _stamps[(_next + 512 - 1 - age) % 512];
		}

		internal int EstimateRate(long now, long unit, long fastWindow, long midWindow, long slowWindow, long staleAfter, long minSlowSpan)
		{
			if (_count < 2 || Anchor <= 0 || now < Anchor || now - Anchor > staleAfter)
			{
				return 0;
			}
			int num = 0;
			int num2 = 0;
			int num3 = 0;
			long num4 = 0L;
			long num5 = 0L;
			long num6 = 0L;
			for (int i = 1; i < _count; i++)
			{
				long num7 = Anchor - At(i);
				if (num7 > slowWindow)
				{
					break;
				}
				num3 = i;
				num6 = num7;
				if (num7 <= midWindow)
				{
					num2 = i;
					num5 = num7;
				}
				if (num7 <= fastWindow)
				{
					num = i;
					num4 = num7;
				}
			}
			double num8;
			if (num >= 8 && num4 > 0)
			{
				num8 = (double)num * (double)unit / (double)num4;
			}
			else if (num2 >= 2 && num5 > 0)
			{
				num8 = (double)num2 * (double)unit / (double)num5;
			}
			else
			{
				if (num3 < 1 || num6 < minSlowSpan)
				{
					return 0;
				}
				num8 = (double)num3 * (double)unit / (double)num6;
			}
			if (!(num8 >= 0.5) || !(num8 <= 2000.0))
			{
				return 0;
			}
			return Math.Max(1, (int)Math.Round(num8));
		}
	}

	private const int LaneLimit = 64;

	private const int HistoryLength = 512;

	private readonly object _sync = new object();

	private readonly Dictionary<(ulong Adapter, uint VidPnSourceId, uint LayerIndex), FlipLane> _lanes = new Dictionary<(ulong, uint, uint), FlipLane>();

	private readonly long _unit;

	private readonly long _fastWindow;

	private readonly long _midWindow;

	private readonly long _slowWindow;

	private readonly long _staleAfter;

	private readonly long _dedupWindow;

	private readonly long _minSlowSpan;

	internal int LaneCount
	{
		get
		{
			lock (_sync)
			{
				return _lanes.Count;
			}
		}
	}

	internal DisplayFlipBook(long units)
	{
		if (units <= 0 || units > 1844674407370955161L)
		{
			throw new ArgumentOutOfRangeException("units");
		}
		_unit = units;
		_fastWindow = units / 2;
		_midWindow = units;
		_slowWindow = units * 2;
		_staleAfter = units * 15 / 10;
		_dedupWindow = units / 2;
		_minSlowSpan = units / 4;
	}

	internal void Record(ulong adapter, uint vidPnSourceId, uint layerIndex, int width, int height, uint presentId, long stamp)
	{
		if (stamp <= 0)
		{
			return;
		}
		(ulong, uint, uint) key = (adapter, vidPnSourceId, layerIndex);
		lock (_sync)
		{
			if (!_lanes.TryGetValue(key, out FlipLane? value))
			{
				if (_lanes.Count >= 64)
				{
					(ulong, uint, uint) key2 = _lanes.MinBy<KeyValuePair<(ulong, uint, uint), FlipLane>, long>((KeyValuePair<(ulong Adapter, uint VidPnSourceId, uint LayerIndex), FlipLane> p) => p.Value.Anchor).Key;
					_lanes.Remove(key2);
				}
				value = new FlipLane();
				_lanes[key] = value;
			}
			if (stamp > value.Anchor && (presentId == 0 || presentId != value.LastPresentId || stamp - value.Anchor >= _dedupWindow))
			{
				if (value.Anchor != 0L && stamp - value.Anchor > _slowWindow)
				{
					value.Reset();
				}
				value.Add(stamp, width, height, presentId);
			}
		}
	}

	internal DisplayFlipMonitorStatus[] SnapshotMonitors(long now)
	{
		lock (_sync)
		{
			if (_lanes.Count == 0)
			{
				return Array.Empty<DisplayFlipMonitorStatus>();
			}
			Dictionary<(ulong, uint), List<(uint, int, int, int, long)>> dictionary = new Dictionary<(ulong, uint), List<(uint, int, int, int, long)>>();
			foreach (KeyValuePair<(ulong, uint, uint), FlipLane> lane in _lanes)
			{
				lane.Deconstruct(out var key, out var value);
				(ulong, uint, uint) tuple = key;
				FlipLane flipLane = value;
				int num = flipLane.EstimateRate(now, _unit, _fastWindow, _midWindow, _slowWindow, _staleAfter, _minSlowSpan);
				if (num > 0)
				{
					(ulong, uint) key2 = (tuple.Item1, tuple.Item2);
					if (!dictionary.TryGetValue(key2, out var value2))
					{
						value2 = (dictionary[key2] = new List<(uint, int, int, int, long)>(4));
					}
					value2.Add((tuple.Item3, num, flipLane.Width, flipLane.Height, flipLane.Anchor));
				}
			}
			if (dictionary.Count == 0)
			{
				return Array.Empty<DisplayFlipMonitorStatus>();
			}
			List<DisplayFlipMonitorStatus> list2 = new List<DisplayFlipMonitorStatus>(dictionary.Count);
			foreach (KeyValuePair<(ulong, uint), List<(uint, int, int, int, long)>> item in dictionary)
			{
				item.Deconstruct(out var key3, out var value3);
				(ulong, uint) tuple2 = key3;
				List<(uint, int, int, int, long)> list3 = value3;
				long num2 = 0L;
				int num3 = 0;
				int num4 = 0;
				for (int i = 0; i < list3.Count; i++)
				{
					long num5 = (long)list3[i].Item3 * (long)list3[i].Item4;
					if (num5 > num2)
					{
						num2 = num5;
						num3 = list3[i].Item3;
						num4 = list3[i].Item4;
					}
				}
				bool flag = false;
				for (int j = 0; j < list3.Count; j++)
				{
					long num6 = (long)list3[j].Item3 * (long)list3[j].Item4;
					if (num6 == 0L || num2 == 0L || num6 * 5 >= num2)
					{
						flag = true;
						break;
					}
				}
				(uint, int, int, int, long) tuple3 = default((uint, int, int, int, long));
				bool flag2 = false;
				for (int k = 0; k < list3.Count; k++)
				{
					(uint, int, int, int, long) tuple4 = list3[k];
					long num7 = (long)tuple4.Item3 * (long)tuple4.Item4;
					if ((!flag || num7 <= 0 || num2 <= 0 || num7 * 5 >= num2) && (!flag2 || IsBetterLane(tuple4, tuple3)))
					{
						tuple3 = tuple4;
						flag2 = true;
					}
				}
				if (flag2)
				{
					int ageMs = (int)Math.Clamp((double)(now - tuple3.Item5) * 1000.0 / (double)_unit, 0.0, 2147483647.0);
					DisplayFlipMonitorStatus obj = new DisplayFlipMonitorStatus
					{
						Adapter = tuple2.Item1,
						VidPnSourceId = tuple2.Item2,
						Fps = tuple3.Item2,
						Width = ((num3 > 0) ? num3 : tuple3.Item3),
						Height = ((num4 > 0) ? num4 : tuple3.Item4),
						AgeMs = ageMs,
						ActiveLayers = list3.Count
					};
					(obj.SelectedLayer, _, _, _, _) = tuple3;
					list2.Add(obj);
				}
			}
			return list2.ToArray();
		}
	}

	private static bool IsBetterLane((uint Layer, int Fps, int Width, int Height, long Anchor) candidate, (uint Layer, int Fps, int Width, int Height, long Anchor) current)
	{
		if (candidate.Fps != current.Fps)
		{
			return candidate.Fps > current.Fps;
		}
		long num = (long)candidate.Width * (long)candidate.Height;
		long num2 = (long)current.Width * (long)current.Height;
		if (num != num2)
		{
			return num > num2;
		}
		return candidate.Anchor > current.Anchor;
	}
}
