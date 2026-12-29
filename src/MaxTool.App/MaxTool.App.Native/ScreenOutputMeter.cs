using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

internal sealed class ScreenOutputMeter
{
	internal readonly record struct Reading(int Fps, long ObservedAtMs, long Generation, long Sequence = 0L, int[]? Trail = null);

	internal readonly record struct Sample(nint Hwnd, nint Monitor, uint AdapterLow, int AdapterHigh, uint Source, uint Output, uint Unique, ulong CompletedFrame, ulong Count, int CounterKind = 0);

	internal readonly record struct HardwareFlip(ulong Adapter, uint VidPnSourceId, int Fps, int Width, int Height, int AgeMs, int ActiveLayers, uint SelectedLayer);

	internal readonly record struct ForegroundDisplay(nint Monitor, uint VidPnSourceId, int Width, int Height, int MonitorCount, bool Resolved, bool SourceAmbiguous = false);

	[StructLayout(LayoutKind.Explicit, Pack = 1, Size = 292)]
	private struct UniqueDisplayed
	{
		[FieldOffset(0)]
		internal uint Size;

		[FieldOffset(132)]
		internal long Stamp;

		[FieldOffset(180)]
		internal ulong Count;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct MonitorInfo
	{
		internal int Size;

		internal int L;

		internal int T;

		internal int R;

		internal int B;

		internal int WL;

		internal int WT;

		internal int WR;

		internal int WB;

		internal int Flags;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		internal string Device;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct SourceName
	{
		internal uint Type;

		internal uint Size;

		internal uint Low;

		internal int High;

		internal uint Id;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		internal string Name;
	}

	private struct Target
	{
		internal uint DisplayLow;

		internal int DisplayHigh;

		internal uint RenderLow;

		internal int RenderHigh;

		internal uint Source;

		internal uint Output;

		internal uint Unique;
	}

	private struct Counts
	{
		internal uint PresentCount;

		internal uint RefreshCount;

		internal uint VirtualRefreshCount;

		internal ulong Time;
	}

	private struct TargetStats
	{
		internal uint Outstanding;

		internal ulong PresentTime;

		internal ulong Vblank;

		internal Counts Presented;

		internal Counts Completed;
	}

	private struct FrameStats
	{
		internal ulong Start;

		internal ulong Target;

		internal ulong Period;
	}

	private struct DisplayConfigPathSourceInfo
	{
		public DisplayConfigPathSourceInfo() { }

		internal uint AdapterIdLow = default;

		internal int AdapterIdHigh = default;

		internal uint Id = default;

		internal uint ModeInfoIdx = default;

		internal uint StatusFlags = default;
	}

	private struct DisplayConfigPathTargetInfo
	{
		public DisplayConfigPathTargetInfo() { }

		internal uint AdapterIdLow = default;

		internal int AdapterIdHigh = default;

		internal uint Id = default;

		internal uint ModeInfoIdx = default;

		internal uint OutputTechnology = default;

		internal uint Rotation = default;

		internal uint Scaling = default;

		internal uint RefreshNum = default;

		internal uint RefreshDen = default;

		internal uint ScanLineOrdering = default;

		internal int TargetAvailable = default;

		internal uint StatusFlags = default;
	}

	private struct DisplayConfigPathInfo
	{
		public DisplayConfigPathInfo() { }

		internal DisplayConfigPathSourceInfo SourceInfo = default;

		internal DisplayConfigPathTargetInfo TargetInfo = default;

		internal uint Flags = default;
	}

	[StructLayout(LayoutKind.Explicit, Size = 64)]
	private struct DisplayConfigModeInfo
	{
		[FieldOffset(0)]
		internal uint InfoType;
	}

	private Sample? _previous;

	private readonly Queue<int> _history = new Queue<int>(60);

	private long _sequence;

	private long _tick;

	private long _generation;

	private Reading _reading;

	private readonly object _gate = new object();

	private readonly Target[] _targets = new Target[32];

	private (nint Monitor, ulong Adapter, uint VidPnSourceId)? _hardwareKey;

	private Dictionary<string, (uint SourceId, bool Ambiguous)> _deviceSourceCache = new Dictionary<string, (uint, bool)>(StringComparer.OrdinalIgnoreCase);

	private long _deviceSourceCacheAtMs = -10000L;

	internal string LastProbeReason { get; private set; } = "untested";


	internal Reading Observe(Sample? sample, long now)
	{
		if (sample.HasValue)
		{
			Sample valueOrDefault = sample.GetValueOrDefault();
			if (valueOrDefault.Hwnd != 0 && valueOrDefault.Monitor != 0 && valueOrDefault.CompletedFrame != 0L)
			{
				Sample? previous = _previous;
				if (previous.HasValue)
				{
					Sample valueOrDefault2 = previous.GetValueOrDefault();
					if (!(valueOrDefault with
					{
						CompletedFrame = valueOrDefault2.CompletedFrame,
						Count = valueOrDefault2.Count
					} != valueOrDefault2) && valueOrDefault.CompletedFrame >= valueOrDefault2.CompletedFrame && valueOrDefault.Count >= valueOrDefault2.Count && now >= _tick && now - _tick <= 3000)
					{
						if (valueOrDefault.CompletedFrame == valueOrDefault2.CompletedFrame || now - _tick < 250)
						{
							long num = now - _reading.ObservedAtMs;
							if (num < 0 || num > 1500)
							{
								return default(Reading);
							}
							return _reading;
						}
						double num2 = (double)(valueOrDefault.Count - valueOrDefault2.Count) * 1000.0 / (double)(now - _tick);
						_previous = valueOrDefault;
						_tick = now;
						_reading = ((num2 >= 0.5 && num2 <= 2000.0) ? new Reading(Math.Max(1, (int)Math.Round(num2)), now, _generation, 0L) : default(Reading));
						if (_reading.Fps == 0)
						{
							_history.Clear();
						}
						else
						{
							if (_history.Count >= 60)
							{
								_history.Dequeue();
							}
							_history.Enqueue(_reading.Fps);
						}
						return _reading;
					}
				}
				_previous = valueOrDefault;
				_tick = now;
				_generation++;
				_history.Clear();
				return _reading = default(Reading);
			}
		}
		_previous = null;
		_history.Clear();
		return _reading = default(Reading);
	}

	internal static HardwareFlip? SelectHardwareFlip(ForegroundDisplay fg, HardwareFlip[]? flips)
	{
		if (flips == null || flips.Length == 0)
		{
			return null;
		}
		List<HardwareFlip> list = new List<HardwareFlip>(flips.Length);
		for (int i = 0; i < flips.Length; i++)
		{
			HardwareFlip item = flips[i];
			int fps = item.Fps;
			if (fps > 0 && fps <= 2000)
			{
				fps = item.AgeMs;
				if (fps >= 0 && fps <= 1500)
				{
					list.Add(item);
				}
			}
		}
		if (list.Count == 0)
		{
			return null;
		}
		if (!fg.Resolved || fg.SourceAmbiguous)
		{
			return null;
		}
		if (fg.MonitorCount == 1 && list.Count == 1 && fg.VidPnSourceId == list[0].VidPnSourceId)
		{
			return list[0];
		}
		List<HardwareFlip> list2 = new List<HardwareFlip>(list.Count);
		for (int j = 0; j < list.Count; j++)
		{
			if (list[j].VidPnSourceId == fg.VidPnSourceId)
			{
				list2.Add(list[j]);
			}
		}
		if (list2.Count == 0)
		{
			return null;
		}
		ulong adapter = list2[0].Adapter;
		for (int k = 1; k < list2.Count; k++)
		{
			if (list2[k].Adapter != adapter)
			{
				return null;
			}
		}
		if (list2.Count > 1 && fg.Width > 0 && fg.Height > 0)
		{
			List<HardwareFlip> list3 = new List<HardwareFlip>(list2.Count);
			for (int l = 0; l < list2.Count; l++)
			{
				if (list2[l].Width == fg.Width && list2[l].Height == fg.Height)
				{
					list3.Add(list2[l]);
				}
			}
			if (list3.Count > 0)
			{
				list2 = list3;
			}
		}
		if (list2.Count != 1)
		{
			return null;
		}
		return list2[0];
	}

	internal Reading Read()
	{
		return Read(null, 0L);
	}

	internal Reading Read(HardwareFlip[]? hardwareFlips, long receivedAtMs)
	{
		Reading reading2;
		lock (_gate)
		{
			long tickCount = Environment.TickCount64;
			HardwareFlip valueOrDefault;
			long num;
			(nint, ulong, uint) tuple;
			if (hardwareFlips != null && hardwareFlips.Length > 0 && receivedAtMs > 0 && tickCount >= receivedAtMs && tickCount - receivedAtMs <= 1500)
			{
				ForegroundDisplay fg = QueryForegroundDisplay(tickCount);
				if (fg.Monitor != 0)
				{
					HardwareFlip? hardwareFlip = SelectHardwareFlip(fg, hardwareFlips);
					if (hardwareFlip.HasValue)
					{
						valueOrDefault = hardwareFlip.GetValueOrDefault();
						num = Math.Clamp(receivedAtMs - valueOrDefault.AgeMs, 0L, tickCount);
						long num2 = tickCount - num;
						if (num2 >= 0 && num2 <= 1500)
						{
							tuple = (fg.Monitor, valueOrDefault.Adapter, valueOrDefault.VidPnSourceId);
							(nint, ulong, uint)? hardwareKey = _hardwareKey;
							(nint, ulong, uint) tuple2 = tuple;
							bool hasValue = hardwareKey.HasValue;
							if (!hasValue)
							{
								goto IL_0127;
							}
							if (hasValue)
							{
								(nint, ulong, uint) valueOrDefault2 = hardwareKey.GetValueOrDefault();
								if (valueOrDefault2.Item1 != tuple2.Item1 || valueOrDefault2.Item2 != tuple2.Item2 || valueOrDefault2.Item3 != tuple2.Item3)
								{
									goto IL_0127;
								}
							}
							goto IL_015a;
						}
					}
				}
			}
			if (_hardwareKey.HasValue)
			{
				_hardwareKey = null;
				_previous = null;
				_generation++;
				_history.Clear();
			}
			Sample? sample = null;
			try
			{
				sample = Query();
			}
			catch (EntryPointNotFoundException)
			{
			}
			catch (DllNotFoundException)
			{
			}
			Reading reading = Observe(sample, tickCount);
			reading2 = reading with
			{
				Sequence = ++_sequence,
				Trail = ((reading.Fps > 0) ? _history.ToArray() : null)
			};
			goto end_IL_0009;
			IL_0127:
			_hardwareKey = tuple;
			_previous = null;
			_generation++;
			_history.Clear();
			goto IL_015a;
			IL_015a:
			if (_history.Count >= 60)
			{
				_history.Dequeue();
			}
			_history.Enqueue(valueOrDefault.Fps);
			LastProbeReason = $"dxgkrnl-mmio-flip(src={valueOrDefault.VidPnSourceId},L{((valueOrDefault.SelectedLayer == uint.MaxValue) ? "legacy" : valueOrDefault.SelectedLayer.ToString())}/{valueOrDefault.ActiveLayers},{valueOrDefault.Width}x{valueOrDefault.Height})";
			reading2 = (_reading = new Reading(valueOrDefault.Fps, num, _generation, ++_sequence, _history.ToArray()));
			end_IL_0009:;
		}
		return reading2;
	}

	internal ForegroundDisplay QueryForegroundDisplay(long nowMs = -1L)
	{
		if (nowMs < 0)
		{
			nowMs = Environment.TickCount64;
		}
		int num = Math.Max(0, GetSystemMetrics(80));
		nint num2 = GetForegroundWindow();
		nint num3 = MonitorFromWindow(num2, 0u);
		if (num2 == 0 && num == 1)
		{
			num2 = GetDesktopWindow();
			num3 = MonitorFromWindow(num2, 1u);
		}
		if (num2 == 0 || num3 == 0)
		{
			return default(ForegroundDisplay);
		}
		MonitorInfo monitorInfo = default(MonitorInfo);
		monitorInfo.Size = Marshal.SizeOf<MonitorInfo>();
		monitorInfo.Device = string.Empty;
		MonitorInfo info = monitorInfo;
		if (!GetMonitorInfoW(num3, ref info))
		{
			return new ForegroundDisplay(num3, 0u, 0, 0, num, Resolved: false);
		}
		int width = Math.Max(0, info.R - info.L);
		int height = Math.Max(0, info.B - info.T);
		if (nowMs - _deviceSourceCacheAtMs >= 2000 || !_deviceSourceCache.ContainsKey(info.Device))
		{
			RefreshDeviceSourceCache();
			_deviceSourceCacheAtMs = nowMs;
		}
		(uint, bool) value;
		bool flag = _deviceSourceCache.TryGetValue(info.Device, out value);
		return new ForegroundDisplay(num3, flag ? value.Item1 : 0u, width, height, num, flag, flag && value.Item2);
	}

	private void RefreshDeviceSourceCache()
	{
		Dictionary<string, (uint, bool)> dictionary = new Dictionary<string, (uint, bool)>(StringComparer.OrdinalIgnoreCase);
		Dictionary<uint, HashSet<(uint, int)>> dictionary2 = new Dictionary<uint, HashSet<(uint, int)>>();
		List<(string, uint)> list = new List<(string, uint)>();
		try
		{
			if (GetDisplayConfigBufferSizes(2u, out var numPathArrayElements, out var numModeInfoArrayElements) != 0 || numPathArrayElements == 0)
			{
				return;
			}
			DisplayConfigPathInfo[] array = new DisplayConfigPathInfo[numPathArrayElements];
			DisplayConfigModeInfo[] modeInfoArray = new DisplayConfigModeInfo[numModeInfoArrayElements];
			if (QueryDisplayConfig(2u, ref numPathArrayElements, array, ref numModeInfoArrayElements, modeInfoArray, IntPtr.Zero) != 0)
			{
				return;
			}
			for (int i = 0; i < numPathArrayElements; i++)
			{
				DisplayConfigPathSourceInfo sourceInfo = array[i].SourceInfo;
				if (!dictionary2.TryGetValue(sourceInfo.Id, out var value))
				{
					value = new HashSet<(uint, int)>();
					dictionary2[sourceInfo.Id] = value;
				}
				value.Add((sourceInfo.AdapterIdLow, sourceInfo.AdapterIdHigh));
				SourceName sourceName = default(SourceName);
				sourceName.Type = 1u;
				sourceName.Size = (uint)Marshal.SizeOf<SourceName>();
				sourceName.Low = sourceInfo.AdapterIdLow;
				sourceName.High = sourceInfo.AdapterIdHigh;
				sourceName.Id = sourceInfo.Id;
				sourceName.Name = string.Empty;
				SourceName info = sourceName;
				if (DisplayConfigGetDeviceInfo(ref info) == 0 && !string.IsNullOrEmpty(info.Name))
				{
					list.Add((info.Name, sourceInfo.Id));
				}
			}
			for (int j = 0; j < list.Count; j++)
			{
				(string, uint) tuple = list[j];
				string item = tuple.Item1;
				uint item2 = tuple.Item2;
				HashSet<(uint, int)>? value2;
				bool item3 = dictionary2.TryGetValue(item2, out value2) && value2.Count > 1;
				dictionary[item] = (item2, item3);
			}
		}
		catch
		{
		}
		if (dictionary.Count > 0)
		{
			_deviceSourceCache = dictionary;
		}
	}

	private Sample? None(string reason)
	{
		LastProbeReason = reason;
		return null;
	}

	private Sample? Query()
	{
		nint num = GetForegroundWindow();
		nint num2 = MonitorFromWindow(num, 0u);
		if (num == 0 && GetSystemMetrics(80) == 1)
		{
			num = GetDesktopWindow();
			num2 = MonitorFromWindow(num, 1u);
		}
		if (num == 0 || num2 == 0)
		{
			return None("no-foreground-display");
		}
		if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
		{
			return None("unsupported-system");
		}
		MonitorInfo monitorInfo = default(MonitorInfo);
		monitorInfo.Size = Marshal.SizeOf<MonitorInfo>();
		monitorInfo.Device = string.Empty;
		MonitorInfo info = monitorInfo;
		if (!GetMonitorInfoW(num2, ref info))
		{
			return None("monitor-info-unavailable");
		}
		int num3 = DCompositionGetFrameId(2, out var frame);
		if (num3 != 0 || frame == 0L)
		{
			return None($"completed-frame-unavailable:{num3:X8}");
		}
		num3 = DCompositionGetStatistics(frame, out var _, (uint)_targets.Length, _targets, out var actual);
		if (num3 != 0 || actual > _targets.Length)
		{
			return None($"frame-targets-unavailable:{num3:X8}");
		}
		Target? target = null;
		for (int i = 0; i < actual; i++)
		{
			Target value = _targets[i];
			SourceName sourceName = default(SourceName);
			sourceName.Type = 1u;
			sourceName.Size = (uint)Marshal.SizeOf<SourceName>();
			sourceName.Low = value.DisplayLow;
			sourceName.High = value.DisplayHigh;
			sourceName.Id = value.Source;
			sourceName.Name = string.Empty;
			SourceName info2 = sourceName;
			if (DisplayConfigGetDeviceInfo(ref info2) == 0 && string.Equals(info2.Name, info.Device, StringComparison.OrdinalIgnoreCase))
			{
				if (target.HasValue)
				{
					return None("ambiguous-clone");
				}
				target = value;
			}
		}
		if (target.HasValue)
		{
			Target target2 = target.GetValueOrDefault();
			num3 = DCompositionGetTargetStatistics(frame, in target2, out var stats2);
			if (num3 != 0)
			{
				return None($"target-stats-unavailable:{num3:X8}");
			}
			nint num4 = GetForegroundWindow();
			if (num4 == 0 && GetSystemMetrics(80) == 1)
			{
				num4 = GetDesktopWindow();
			}
			if (num4 != num || MonitorFromWindow(num, 1u) != num2)
			{
				return None("foreground-changed");
			}
			int num5 = ((stats2.Presented.PresentCount != 0) ? 1 : 0);
			uint num6 = ((num5 == 1) ? stats2.Presented.PresentCount : stats2.Completed.PresentCount);
			if (num6 != 0)
			{
				LastProbeReason = ((num5 == 0) ? "completed-target-presents" : "presented-count-on-completed-frame");
				return new Sample(num, num2, target2.DisplayLow, target2.DisplayHigh, target2.Source, target2.Output, target2.Unique, frame, num6, num5);
			}
			if (GetSystemMetrics(80) == 1)
			{
				UniqueDisplayed uniqueDisplayed = default(UniqueDisplayed);
				uniqueDisplayed.Size = (uint)Marshal.SizeOf<UniqueDisplayed>();
				UniqueDisplayed data = uniqueDisplayed;
				long timestamp = Stopwatch.GetTimestamp();
				if (DwmGetCompositionTimingInfo(0, ref data) == 0 && data.Count != 0 && data.Stamp > 0 && timestamp >= data.Stamp && timestamp - data.Stamp <= 2 * Stopwatch.Frequency)
				{
					LastProbeReason = "single-display-unique-frames";
					return new Sample(num, num2, target2.DisplayLow, target2.DisplayHigh, target2.Source, target2.Output, target2.Unique, (ulong)data.Stamp, data.Count, 2);
				}
			}
			return None("no-positive-target-present-counter");
		}
		return None($"no-matching-output:{actual}");
	}

	[DllImport("dwmapi.dll")]
	private static extern int DwmGetCompositionTimingInfo(nint hwnd, ref UniqueDisplayed data);

	[DllImport("user32.dll", ExactSpelling = true)]
	private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

	[DllImport("user32.dll", ExactSpelling = true)]
	private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DisplayConfigPathInfo[] pathArray, ref uint numModeInfoArrayElements, [Out] DisplayConfigModeInfo[] modeInfoArray, nint currentTopologyId);

	[DllImport("user32.dll")]
	private static extern nint GetDesktopWindow();

	[DllImport("user32.dll")]
	private static extern int GetSystemMetrics(int metric);

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern nint MonitorFromWindow(nint hwnd, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern int DisplayConfigGetDeviceInfo(ref SourceName info);

	[DllImport("dcomp.dll", ExactSpelling = true)]
	private static extern int DCompositionGetFrameId(int type, out ulong frame);

	[DllImport("dcomp.dll", ExactSpelling = true)]
	private static extern int DCompositionGetStatistics(ulong frame, out FrameStats stats, uint count, [Out] Target[] targets, out uint actual);

	[DllImport("dcomp.dll", ExactSpelling = true)]
	private static extern int DCompositionGetTargetStatistics(ulong frame, in Target target, out TargetStats stats);
}
