using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class AmdGpuTelemetryService : IDisposable
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate nint AdlMallocFn(int size);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int EnumAdaptersFn(nint factory, uint index, out nint adapter);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int ReadAdapterDescFn(nint adapter, out DxgiAdapterDescription desc);

	private struct AdapterLuid
	{
		public AdapterLuid() { }

		public uint LowPart = default;

		public int HighPart = default;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DxgiAdapterDescription
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string Description;

		public uint VendorId;

		public uint DeviceId;

		public uint SubSysId;

		public uint Revision;

		public nuint DedicatedVideoMemory;

		public nuint DedicatedSystemMemory;

		public nuint SharedSystemMemory;

		public AdapterLuid AdapterLuid;

		public uint Flags;
	}

	private struct AdlSensorSlot
	{
		public int Supported;

		public int Value;
	}

	private struct AdlSensorTable
	{
		public int Size;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
		public AdlSensorSlot[] Slots;
	}

	private const int ResultOk = 0;

	private const int HistoryCap = 60;

	private const int SensorSlots = 256;

	private const int VramSampleMinIntervalMs = 700;

	private const int CounterRetryMs = 10000;

	private static readonly Guid DxgiFactory1Id = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");

	private static readonly AdlMallocFn MallocForAdl = (int byteCount) => Marshal.AllocHGlobal(Math.Max(4, byteCount));

	private readonly object _sync = new object();

	private nint _adlContext;

	private int _adlAdapterIndex;

	private bool _adlReady;

	private bool _igpuAdlIdentityConfirmed;

	private bool _released;

	private string _adapterName = "AMD Radeon Graphics";

	private string? _luidPrefix;

	private int _dedicatedTotalMb;

	private int _sharedTotalMb;

	private const uint PdhFmtDouble = 0x00000200u;

	private const uint PdhMoreData = 0x800007D2u;

	private const uint PdhCstatusValidData = 0x00000000u;

	private const uint PdhCstatusNewData = 0x00000001u;

	[StructLayout(LayoutKind.Explicit, Size = 16)]
	private struct PdhFmtCounterValue
	{
		[FieldOffset(0)]
		public uint CStatus;

		[FieldOffset(8)]
		public double DoubleValue;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PdhFmtCounterValueItemW
	{
		public nint NamePtr;

		public PdhFmtCounterValue FmtValue;
	}

	private nint _pdhQuery;

	private nint _pdhDedicatedCounter;

	private nint _pdhSharedCounter;

	private nint _pdhScratchBuf;

	private uint _pdhScratchCap;

	private DateTime _nextCounterAttemptUtc = DateTime.MinValue;

	private DateTime _lastVramSampleUtc = DateTime.MinValue;

	private int _lastDedicatedUsedMb;

	private int _lastSharedUsedMb;

	private readonly List<int> _powerSeries = new List<int>(60);

	private readonly List<int> _gpuUsageSeries = new List<int>(60);

	private readonly List<int> _cpuUsageSeries = new List<int>(60);

	private readonly List<int> _memPercentSeries = new List<int>(60);

	private readonly List<int> _peakTempSeries = new List<int>(60);

	private readonly List<int> _fpsSeries = new List<int>(60);

	private readonly List<int> _cpuTempSeries = new List<int>(60);

	private readonly List<int> _gpuTempSeries = new List<int>(60);

	private DateTime _lastHistoryUtc = DateTime.MinValue;

	public string AdapterLabel => _adapterName;

	[DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int ADL2_Main_Control_Create(AdlMallocFn callback, int connectedAdapters, out nint context);

	[DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int ADL2_Main_Control_Destroy(nint context);

	[DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int ADL2_Adapter_NumberOfAdapters_Get(nint context, out int adapterCount);

	[DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int ADL2_Adapter_DedicatedVRAMUsage_Get(nint context, int adapterIndex, out int usageMb);

	[DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
	private static extern int ADL2_New_QueryPMLogData_Get(nint context, int adapterIndex, ref AdlSensorTable data);

	[DllImport("dxgi.dll", ExactSpelling = true)]
	private static extern int CreateDXGIFactory1(in Guid riid, out nint factory);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhOpenQueryW(string? szDataSource, nint dwUserData, out nint phQuery);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhAddEnglishCounterW(nint hQuery, string szFullCounterPath, nint dwUserData, out nint phCounter);

	[DllImport("pdh.dll")]
	private static extern uint PdhCollectQueryData(nint hQuery);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhGetFormattedCounterArrayW(nint hCounter, uint dwFormat, ref uint lpdwBufferSize, out uint lpdwItemCount, nint itemBuffer);

	[DllImport("pdh.dll")]
	private static extern uint PdhCloseQuery(nint hQuery);

	public AmdGpuTelemetryService()
	{
		LoadDxgiAdapterIdentity();
		OpenAdl();
	}

	private void LoadDxgiAdapterIdentity()
	{
		nint factory = IntPtr.Zero;
		try
		{
			if (CreateDXGIFactory1(in DxgiFactory1Id, out factory) < 0 || factory == IntPtr.Zero)
			{
				return;
			}
			EnumAdaptersFn delegateForFunctionPointer = Marshal.GetDelegateForFunctionPointer<EnumAdaptersFn>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), 12 * IntPtr.Size));
			nuint num = 0u;
			nuint num2 = 0u;
			string text = _adapterName;
			AdapterLuid adapterLuid = default(AdapterLuid);
			bool flag = false;
			int physicalAmdCount = 0;
			bool enumerationReliable = true;
			bool enumerationEnded = false;
			for (uint num3 = 0u; num3 < 8; num3++)
			{
				nint adapter = IntPtr.Zero;
				int hr = delegateForFunctionPointer(factory, num3, out adapter);
				if (hr < 0 || adapter == IntPtr.Zero)
				{
					enumerationEnded = hr == unchecked((int)0x887A0002); // DXGI_ERROR_NOT_FOUND
					break;
				}
				try
				{
					if (Marshal.GetDelegateForFunctionPointer<ReadAdapterDescFn>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(adapter), 10 * IntPtr.Size))(adapter, out var desc) < 0)
					{
						enumerationReliable = false;
						continue;
					}
					if ((desc.Flags & 2u) != 0)
					{
						continue;
					}
					bool flag2 = desc.VendorId == 4098;
					if (flag2) physicalAmdCount++;
					bool flag3;
					if (!flag2)
					{
						if (!flag)
						{
							flag3 = desc.DedicatedVideoMemory > num;
							goto IL_00ee;
						}
						continue;
					}
					if (flag)
					{
						flag3 = desc.DedicatedVideoMemory > num;
						goto IL_00ee;
					}
					goto IL_00f2;
					IL_00ee:
					if (flag3)
					{
						goto IL_00f2;
					}
					goto end_IL_0081;
					IL_00f2:
					flag = flag || flag2;
					num = desc.DedicatedVideoMemory;
					num2 = desc.SharedSystemMemory;
					text = (string.IsNullOrWhiteSpace(desc.Description) ? _adapterName : desc.Description.Trim());
					adapterLuid = desc.AdapterLuid;
					end_IL_0081:;
				}
				finally
				{
					Marshal.Release(adapter);
				}
			}
			_igpuAdlIdentityConfirmed = flag && IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter(text, physicalAmdCount, enumerationReliable && enumerationEnded);
			if (flag || num != 0)
			{
				if (!string.IsNullOrWhiteSpace(text))
				{
					_adapterName = text;
				}
				if (num != 0)
				{
					_dedicatedTotalMb = (int)Math.Round((double)num / 1048576.0);
					_sharedTotalMb = (int)Math.Round((double)num2 / 1048576.0);
					_luidPrefix = $"luid_0x{adapterLuid.HighPart:X8}_0x{adapterLuid.LowPart:X8}_";
				}
			}
		}
		catch
		{
		}
		finally
		{
			if (factory != IntPtr.Zero)
			{
				try
				{
					Marshal.Release(factory);
				}
				catch
				{
				}
			}
		}
	}

	private void EnsureVramCounters()
	{
		if (_pdhQuery != IntPtr.Zero)
		{
			return;
		}
		DateTime utcNow = DateTime.UtcNow;
		if (utcNow < _nextCounterAttemptUtc)
		{
			return;
		}
		_nextCounterAttemptUtc = utcNow.AddMilliseconds(10000.0);
		try
		{
			if (PdhOpenQueryW(null, IntPtr.Zero, out _pdhQuery) == 0 && _pdhQuery != IntPtr.Zero)
			{
				_ = PdhAddEnglishCounterW(_pdhQuery, "\\GPU Adapter Memory(*)\\Dedicated Usage", IntPtr.Zero, out _pdhDedicatedCounter);
				_ = PdhAddEnglishCounterW(_pdhQuery, "\\GPU Adapter Memory(*)\\Shared Usage", IntPtr.Zero, out _pdhSharedCounter);
				_pdhScratchCap = 32768u;
				_pdhScratchBuf = Marshal.AllocHGlobal((int)_pdhScratchCap);
				_ = PdhCollectQueryData(_pdhQuery);
			}
			else
			{
				ReleaseVramCounters();
			}
		}
		catch
		{
			ReleaseVramCounters();
		}
	}

	private double ReadMatchedPdhMb(nint hCounter)
	{
		if (hCounter == IntPtr.Zero || _pdhScratchBuf == IntPtr.Zero)
		{
			return -1.0;
		}
		uint bufSize = _pdhScratchCap;
		uint status = PdhGetFormattedCounterArrayW(hCounter, PdhFmtDouble, ref bufSize, out uint count, _pdhScratchBuf);
		if (status == PdhMoreData && bufSize > _pdhScratchCap && bufSize <= 16777216u)
		{
			var newCapacity = checked(bufSize + 16384u);
                var replacement = Marshal.AllocHGlobal(checked((int)newCapacity));
                var previous = _pdhScratchBuf;
                _pdhScratchBuf = replacement;
                _pdhScratchCap = newCapacity;
                Marshal.FreeHGlobal(previous);
			bufSize = _pdhScratchCap;
			status = PdhGetFormattedCounterArrayW(hCounter, PdhFmtDouble, ref bufSize, out count, _pdhScratchBuf);
		}
		if (status != 0 || count == 0)
		{
			return -1.0;
		}
		int itemSize = Marshal.SizeOf<PdhFmtCounterValueItemW>();
		for (int i = 0; i < count; i++)
		{
			PdhFmtCounterValueItemW item = Marshal.PtrToStructure<PdhFmtCounterValueItemW>(IntPtr.Add(_pdhScratchBuf, i * itemSize));
			if ((item.FmtValue.CStatus != PdhCstatusValidData && item.FmtValue.CStatus != PdhCstatusNewData) || item.NamePtr == IntPtr.Zero)
			{
				continue;
			}
			string? name = Marshal.PtrToStringUni(item.NamePtr);
			if (string.IsNullOrEmpty(name))
			{
				continue;
			}
			double val = item.FmtValue.DoubleValue;
			if (double.IsNaN(val) || double.IsInfinity(val) || val < 0.0)
			{
				continue;
			}
			double mb = val / 1048576.0;
			if (!string.IsNullOrEmpty(_luidPrefix) && name.StartsWith(_luidPrefix, StringComparison.OrdinalIgnoreCase))
			{
				return mb;
			}
		}
		return -1.0;
	}

	private void ReleaseVramCounters()
	{
		if (_pdhQuery != IntPtr.Zero)
		{
			try
			{
				PdhCloseQuery(_pdhQuery);
			}
			catch
			{
			}
			_pdhQuery = IntPtr.Zero;
		}
		_pdhDedicatedCounter = IntPtr.Zero;
		_pdhSharedCounter = IntPtr.Zero;
		if (_pdhScratchBuf != IntPtr.Zero)
		{
			try
			{
				Marshal.FreeHGlobal(_pdhScratchBuf);
			}
			catch
			{
			}
			_pdhScratchBuf = IntPtr.Zero;
			_pdhScratchCap = 0u;
		}
	}

	private void OpenAdl()
	{
		try
		{
			if (!NativeLibrary.TryLoad("atiadlxx.dll", out var _))
			{
				return;
			}
			if (ADL2_Main_Control_Create(MallocForAdl, 1, out _adlContext) != 0 || _adlContext == 0)
			{
				_adlContext = 0;
				return;
			}
			int adapterCount = 0;
			if (ADL2_Adapter_NumberOfAdapters_Get(_adlContext, out adapterCount) != 0 || adapterCount <= 0)
			{
				adapterCount = 1;
			}
			int num = Math.Min(adapterCount, 8);
			for (int i = 0; i < num; i++)
			{
				if (QuerySensors(i, out var table) && (table.Slots[1].Supported != 0 || table.Slots[19].Supported != 0 || table.Slots[23].Supported != 0))
				{
					_adlAdapterIndex = i;
					_adlReady = true;
					return;
				}
			}
			_adlAdapterIndex = 0;
			_adlReady = true;
		}
		catch
		{
			_adlReady = false;
			_adlContext = 0;
		}
	}

	private bool QuerySensors(int adapterIndex, out AdlSensorTable table)
	{
		table = new AdlSensorTable
		{
			Slots = new AdlSensorSlot[256]
		};
		table.Size = Marshal.SizeOf<AdlSensorTable>();
		return ADL2_New_QueryPMLogData_Get(_adlContext, adapterIndex, ref table) == 0;
	}

	public AmdTelemetrySnapshot Sample()
	{
		AmdTelemetrySnapshot amdTelemetrySnapshot = new AmdTelemetrySnapshot
		{
			Available = _adlReady,
			AdapterLabel = _adapterName,
			VramTotalMb = _dedicatedTotalMb,
			SharedVramTotalMb = _sharedTotalMb
		};
		lock (_sync)
		{
			if (_released)
			{
				return amdTelemetrySnapshot;
			}
			try
			{
				if ((DateTime.UtcNow - _lastVramSampleUtc).TotalMilliseconds >= 700.0)
				{
					_lastVramSampleUtc = DateTime.UtcNow;
					EnsureVramCounters();
					if (_pdhQuery != IntPtr.Zero && PdhCollectQueryData(_pdhQuery) == 0)
					{
						double dedMb = ReadMatchedPdhMb(_pdhDedicatedCounter);
						double shMb = ReadMatchedPdhMb(_pdhSharedCounter);
						_lastDedicatedUsedMb = (dedMb >= 0.0) ? Math.Max(0, (int)Math.Round(dedMb)) : -1;
						_lastSharedUsedMb = (shMb >= 0.0) ? Math.Max(0, (int)Math.Round(shMb)) : 0;
					}
				}
			}
			catch
			{
				_lastDedicatedUsedMb = -1;
				ReleaseVramCounters();
			}
			if (_adlReady)
			{
				FillFromAdl(amdTelemetrySnapshot);
			}
			if (_lastDedicatedUsedMb >= 0)
			{
				amdTelemetrySnapshot.VramUsedMb = _lastDedicatedUsedMb;
			}
			amdTelemetrySnapshot.SharedVramUsedMb = _lastSharedUsedMb;
		}
		return amdTelemetrySnapshot;
	}

	private void FillFromAdl(AmdTelemetrySnapshot snapshot)
	{
		try
		{
			if (QuerySensors(_adlAdapterIndex, out var table))
			{
				AdlSensorSlot[] slots = table.Slots;
				if (slots != null && slots.Length >= 36)
				{
					snapshot.GfxClockMhz = ReadSensor(table.Slots, 1);
					snapshot.MemClockMhz = ReadSensor(table.Slots, 2);
					snapshot.SocClockMhz = ReadSensor(table.Slots, 3);
					snapshot.GpuUsagePercent = Math.Clamp(ReadSensor(table.Slots, 19), 0, 100);
					// Read the original supported/raw fields, not the clamped display value or ADL-open status.
					if (_igpuAdlIdentityConfirmed)
					{
						long capturedTick = Environment.TickCount64;
						if (capturedTick > 0)
						{
							snapshot.IgpuUsageValid = IgpuFloatTelemetry.IsUsageReadingValid(slots[19].Supported != 0, slots[19].Value);
							snapshot.IgpuClockValid = IgpuFloatTelemetry.IsClockReadingValid(slots[1].Supported != 0, slots[1].Value);
							if (snapshot.IgpuUsageValid || snapshot.IgpuClockValid)
								snapshot.IgpuTelemetryCapturedTickMs = capturedTick;
						}
					}
					snapshot.ApuPowerWatts = ReadWatts(table.Slots, 23, out var apuPowerValid);
					snapshot.ApuPowerValid = apuPowerValid;
					snapshot.GpuTempC = ReadTemperature(table.Slots, 28);
					snapshot.SocTempC = ReadTemperature(table.Slots, 29);
					int num = ReadTemperature(table.Slots, 32);
					snapshot.CpuTempDirect = num > 0;
					snapshot.CpuTempC = ((num > 0) ? num : snapshot.SocTempC);
					snapshot.CpuClockMhz = ReadSensor(table.Slots, 34);
				}
			}
			if (ADL2_Adapter_DedicatedVRAMUsage_Get(_adlContext, _adlAdapterIndex, out var usageMb) == 0 && usageMb >= 0)
			{
				snapshot.VramUsedMb = usageMb;
			}
		}
		catch
		{
		}
	}

	public void RecordHistoryPoint(AmdTelemetrySnapshot amd, int cpuUsagePercent, int currentFps = 0, int memPercent = 0)
	{
		lock (_sync)
		{
			DateTime utcNow = DateTime.UtcNow;
			if (!((utcNow - _lastHistoryUtc).TotalMilliseconds < 700.0))
			{
				_lastHistoryUtc = utcNow;
				AppendPoint(_powerSeries, Math.Clamp(amd.ApuPowerWatts, 0, 140));
				AppendPoint(_gpuUsageSeries, Math.Clamp(amd.GpuUsagePercent, 0, 100));
				AppendPoint(_cpuUsageSeries, Math.Clamp(cpuUsagePercent, 0, 100));
				if (memPercent > 0)
				{
					AppendPoint(_memPercentSeries, Math.Clamp(memPercent, 0, 100));
				}
				AppendPoint(_peakTempSeries, Math.Clamp(Math.Max(amd.GpuTempC, amd.CpuTempC), 0, 115));
				if (currentFps > 0)
				{
					AppendPoint(_fpsSeries, Math.Clamp(currentFps, 1, 500));
				}
				AppendPoint(_cpuTempSeries, Math.Clamp(amd.CpuTempC, 0, 115));
				AppendPoint(_gpuTempSeries, Math.Clamp(amd.GpuTempC, 0, 115));
			}
		}
	}

	public (int[] CpuUsage, int[] MemPercent, int[] IgpuUsage, int[] Fps) GetSeedHistoryArrays()
	{
		lock (_sync)
		{
			return (CpuUsage: _cpuUsageSeries.ToArray(), MemPercent: _memPercentSeries.ToArray(), IgpuUsage: _gpuUsageSeries.ToArray(), Fps: _fpsSeries.ToArray());
		}
	}

	public (int[] ApuWatts, int[] GpuUsage, int[] CpuUsage, int[] TempC) GetHistoryArrays()
	{
		lock (_sync)
		{
			return (ApuWatts: _powerSeries.ToArray(), GpuUsage: _gpuUsageSeries.ToArray(), CpuUsage: _cpuUsageSeries.ToArray(), TempC: _peakTempSeries.ToArray());
		}
	}

	public int[] GetFpsHistory()
	{
		lock (_sync)
		{
			return _fpsSeries.ToArray();
		}
	}

	public (int[] CpuTempC, int[] GpuTempC) GetSplitTempHistory()
	{
		lock (_sync)
		{
			return (CpuTempC: _cpuTempSeries.ToArray(), GpuTempC: _gpuTempSeries.ToArray());
		}
	}

	private static void AppendPoint(List<int> series, int value)
	{
		if (series.Count >= 60)
		{
			series.RemoveAt(0);
		}
		series.Add(value);
	}

	private static int ReadSensor(AdlSensorSlot[] slots, int index)
	{
		if (index < 0 || index >= slots.Length || slots[index].Supported == 0)
		{
			return 0;
		}
		return slots[index].Value;
	}

	private static int ReadTemperature(AdlSensorSlot[] slots, int index)
	{
		int num = ReadSensor(slots, index);
		if (num <= 0)
		{
			return 0;
		}
		if (num > 200)
		{
			num /= 1000;
		}
		if (num < 1 || num > 125)
		{
			return 0;
		}
		return num;
	}

	private static int ReadWatts(AdlSensorSlot[] slots, int index, out bool valid)
	{
		valid = false;
		if (index < 0 || index >= slots.Length || slots[index].Supported == 0)
		{
			return 0;
		}
		int num = slots[index].Value;
		if (num < 0)
		{
			return 0;
		}
		if (num > 500)
		{
			num /= 1000;
		}
		if (num > 500)
		{
			return 0;
		}
		valid = true;
		return num;
	}

	public void Dispose()
	{
		lock (_sync)
		{
			if (_released)
			{
				return;
			}
			_released = true;
			ReleaseVramCounters();
			if (_adlContext != 0)
			{
				try
				{
					ADL2_Main_Control_Destroy(_adlContext);
				}
				catch
				{
				}
				_adlContext = 0;
			}
			_adlReady = false;
		}
	}
}
