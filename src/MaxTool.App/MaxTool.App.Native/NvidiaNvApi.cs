using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace MaxTool.App.Native;

internal static class NvidiaNvApi
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int NoArgDelegate();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate nint QueryInterfaceDelegate(uint id);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int EnumPhysicalGpusDelegate([Out] nint[] handles, out int count);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GpuStructDelegate(nint gpu, nint data);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetFullNameDelegate(nint gpu, StringBuilder name);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetBusIdDelegate(nint gpu, out uint bus);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetErrorMessageDelegate(int status, StringBuilder message);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int DrsOutPtrDelegate(out nint handle);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int DrsOnePtrDelegate(nint handle);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int DrsGetProfileDelegate(nint hSession, out nint hProfile);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int DrsSettingDelegate(nint hSession, nint hProfile, uint settingId, nint pSetting);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int DrsSetSettingDelegate(nint hSession, nint hProfile, nint pSetting);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int DrsRestoreSettingDelegate(nint hSession, nint hProfile, uint settingId);

	[StructLayout(LayoutKind.Sequential, Pack = 8)]
	private struct ParameterDelta
	{
		public int Value;

		public int ValueMin;

		public int ValueMax;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 8)]
	private struct Pstate20ClockEntry
	{
		public uint DomainId;

		public uint TypeId;

		public uint Flags;

		public ParameterDelta FreqDeltaKhz;

		public uint Data0;

		public uint Data1;

		public uint Data2;

		public uint Data3;

		public uint Data4;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 8)]
	private struct Pstate20BaseVoltageEntry
	{
		public uint DomainId;

		public uint Flags;

		public uint Value;

		public ParameterDelta ValueDeltaUv;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 8)]
	private struct Pstate20
	{
		public const int MaxClocks = 8;

		public const int MaxBaseVoltages = 4;

		public uint PstateId;

		public uint Flags;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
		public Pstate20ClockEntry[]? Clocks;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
		public Pstate20BaseVoltageEntry[]? BaseVoltages;
	}

	[StructLayout(LayoutKind.Sequential, Pack = 8)]
	private struct Pstates20InfoV1
	{
		public const int MaxPstates = 16;

		public uint Version;

		public uint Flags;

		public uint NumPstates;

		public uint NumClocks;

		public uint NumBaseVoltages;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
		public Pstate20[] Pstates;
	}

	private const uint ID_DRS_CreateSession = 110417198u;

	private const uint ID_DRS_DestroySession = 3671707640u;

	private const uint ID_DRS_LoadSettings = 928890219u;

	private const uint ID_DRS_SaveSettings = 4240211476u;

	private const uint ID_DRS_GetBaseGlobalProfile = 3666110112u;

	private const uint ID_DRS_GetSetting = 1941930808u;

	private const uint ID_DRS_SetSetting = 1467863554u;

	private const uint ID_DRS_RestoreProfileDefaultSetting = 1408251934u;

	private const uint SettingId_CudaForceP2State = 1343646814u;

	private const int NvDrsSettingV1Size = 12320;

	private const string DllName = "nvapi64.dll";

	private const uint ID_Initialize = 22079528u;

	private const uint ID_Unload = 3526090110u;

	private const uint ID_GetErrorMessage = 1814889612u;

	private const uint ID_EnumPhysicalGPUs = 3853292063u;

	private const uint ID_GPU_GetFullName = 3471740575u;

	private const uint ID_GPU_GetBusId = 467712229u;

	private const uint ID_GPU_GetArchInfo = 3626392868u;

	private const uint ID_GPU_GetPstates20 = 1878528531u;

	private const uint ID_GPU_SetPstates20 = 256749163u;

	private const uint ID_GPU_GetClockBoostMask = 1350257497u;

	private const uint ID_GPU_GetClockBoostTable = 603042099u;

	private const uint ID_GPU_SetClockBoostTable = 120840201u;

	private const uint ID_GPU_GetVfCurveStatus = 559119060u;

	private const int ClockMasksSize = 6188;

	private const int VfPointsMaskBytes = 32;

	private const int ControlTableSize = 9248;

	private const int StatusCurveSize = 7208;

	private const int CtrlEntryBase = 100;

	private const int CtrlEntryStride = 36;

	private const int CtrlDeltaOffset = 24;

	private const int StatusEntryBase = 64;

	private const int StatusEntryStride = 28;

	private const int StatusTypeOffset = 4;

	private const int StatusFreqOffset = 8;

	private const int StatusVoltOffset = 12;

	private const int MinCoreVoltUv = 300000;

	private const int MaxCoreVoltUv = 1300000;

	private const uint ArchPascal = 304u;

	private const uint ClockDomainGraphics = 0u;

	private const uint ClockDomainMemory = 4u;

	private const uint VoltageDomainCore = 0u;

	private static readonly object _loadSync = new object();

	private static nint _queryInterface;

	private static long _lastLoadFailTick = -10000L;

	private static bool _initialized;

	public static bool Available
	{
		get
		{
			EnsureLoaded();
			return _initialized;
		}
	}

	private static void EnsureLoaded()
	{
		if (_initialized)
		{
			return;
		}
		lock (_loadSync)
		{
			if (_initialized)
			{
				return;
			}
			long tickCount = Environment.TickCount64;
			if (tickCount - _lastLoadFailTick < 3000)
			{
				return;
			}
			if (_queryInterface == IntPtr.Zero)
			{
				try
				{
					_queryInterface = Marshal.GetFunctionPointerForDelegate(Marshal.GetDelegateForFunctionPointer<QueryInterfaceDelegate>(NativeLibrary.GetExport(NativeLibrary.Load("nvapi64.dll"), "nvapi_QueryInterface")));
				}
				catch (Exception)
				{
					_lastLoadFailTick = tickCount;
					return;
				}
			}
			try
			{
				_initialized = GetDelegate<NoArgDelegate>(22079528u)() == 0;
			}
			catch (Exception)
			{
				_initialized = false;
			}
			if (!_initialized)
			{
				_lastLoadFailTick = tickCount;
			}
		}
	}

	private static T GetDelegate<T>(uint id) where T : Delegate
	{
		if (_queryInterface == IntPtr.Zero)
		{
			throw new InvalidOperationException("NVAPI 未加载");
		}
		nint num = Marshal.GetDelegateForFunctionPointer<QueryInterfaceDelegate>(_queryInterface)(id);
		if (num == IntPtr.Zero)
		{
			throw new InvalidOperationException($"NVAPI 函数 0x{id:X8} 在当前驱动不可用");
		}
		return Marshal.GetDelegateForFunctionPointer<T>(num);
	}

	public static nint[] EnumerateGpus()
	{
		EnsureLoaded();
		if (!_initialized)
		{
			return Array.Empty<nint>();
		}
		try
		{
			nint[] array = new nint[64];
			if (GetDelegate<EnumPhysicalGpusDelegate>(3853292063u)(array, out var count) != 0 || count <= 0)
			{
				return Array.Empty<nint>();
			}
			return array.Take(Math.Min(count, array.Length)).ToArray();
		}
		catch (Exception)
		{
			return Array.Empty<nint>();
		}
	}

	public static bool TryGetBusId(nint gpu, out uint bus)
	{
		bus = 0u;
		try
		{
			return Available && gpu != IntPtr.Zero && GetDelegate<GetBusIdDelegate>(467712229u)(gpu, out bus) == 0 && bus <= 255;
		}
		catch
		{
			return false;
		}
	}

	public static string GetName(nint gpu)
	{
		try
		{
			StringBuilder stringBuilder = new StringBuilder(64);
			return (GetDelegate<GetFullNameDelegate>(3471740575u)(gpu, stringBuilder) == 0) ? stringBuilder.ToString() : "<unknown>";
		}
		catch (Exception)
		{
			return "<unknown>";
		}
	}

	public static uint? GetArchitecture(nint gpu)
	{
		try
		{
			return BitConverter.ToUInt32(ReadRaw(gpu, 3626392868u, 2, 16, 16, Array.Empty<byte>()), 4);
		}
		catch (Exception)
		{
			return null;
		}
	}

	private static int CurveUnitsPerKhz(nint gpu)
	{
		if (GetArchitecture(gpu) != 304)
		{
			return 1;
		}
		return 2;
	}

	public static byte[] ReadMask(nint gpu)
	{
		return ReadVfPointsMask(gpu);
	}

	private static byte[] ReadVfPointsMask(nint gpu)
	{
		return ReadRaw(gpu, 1350257497u, 1, 6188, 6188, Array.Empty<byte>())[4..36];
	}

	public static int CountVfSlots(byte[] mask)
	{
		int num = 0;
		foreach (byte value in mask)
		{
			num += BitOperations.PopCount(value);
		}
		return num;
	}

	public static (int CoreCount, int[] TunableMemSlots) ReadVfSlotLayout(nint gpu)
	{
		byte[] mask = ReadVfPointsMask(gpu);
		int num = CountVfSlots(mask);
		byte[] array = ReadRaw(gpu, 559119060u, 1, 7208, 7208, mask);
		int num2 = 0;
		bool flag = false;
		List<int> list = new List<int>(4);
		for (int i = 0; i < num; i++)
		{
			int num3 = 64 + i * 28;
			if (num3 + 28 > array.Length)
			{
				break;
			}
			int num4 = BitConverter.ToInt32(array, num3 + 4);
			int num5 = BitConverter.ToInt32(array, num3 + 8);
			int num6 = BitConverter.ToInt32(array, num3 + 12);
			if (!flag)
			{
				if (num4 != 0)
				{
					flag = true;
				}
				else if (num6 < 300000 || num6 > 1300000)
				{
					flag = true;
				}
				else
				{
					num2++;
				}
			}
			else if (num4 == 0 && num5 > 0)
			{
				list.Add(i);
			}
		}
		return (CoreCount: num2, TunableMemSlots: list.ToArray());
	}

	private static int ControlSlotDeltaOffset(int slotIndex)
	{
		return 100 + (slotIndex - 1) * 36 + 24;
	}

	public static List<(int Mv, int Mhz)> ReadCurve(nint gpu)
	{
		int num = CurveUnitsPerKhz(gpu);
		byte[] mask = ReadVfPointsMask(gpu);
		int num2 = CountVfSlots(mask);
		byte[] array = ReadRaw(gpu, 559119060u, 1, 7208, 7208, mask);
		List<(int, int)> list = new List<(int, int)>(Math.Max(num2, 8));
		for (int i = 64; i + 28 <= array.Length; i += 28)
		{
			if (num2 > 0 && list.Count >= num2)
			{
				break;
			}
			if (BitConverter.ToInt32(array, i + 4) != 0)
			{
				break;
			}
			int val = BitConverter.ToInt32(array, i + 8);
			int num3 = BitConverter.ToInt32(array, i + 12);
			if (num3 < 300000 || num3 > 1300000)
			{
				break;
			}
			list.Add((num3 / 1000, Math.Max(0, val) / (1000 * num)));
		}
		return list;
	}

	public static int[] ReadCurveDeltas(nint gpu, int anchorCount)
	{
		int num = CurveUnitsPerKhz(gpu);
		byte[] array = ReadRaw(gpu, 603042099u, 1, 9248, 9248, ReadVfPointsMask(gpu));
		int[] array2 = new int[Math.Max(anchorCount, 1)];
		for (int i = 1; i < array2.Length; i++)
		{
			int num2 = ControlSlotDeltaOffset(i);
			if (num2 < 0 || num2 + 4 > array.Length)
			{
				throw new InvalidDataException("Incomplete NVIDIA VF core readback.");
			}
			array2[i] = BitConverter.ToInt32(array, num2) / num;
		}
		return array2;
	}

	public static int[] ReadMemoryVfDeltas(nint gpu, int[] memSlots)
	{
		if (memSlots.Length == 0)
		{
			return Array.Empty<int>();
		}
		int num = CurveUnitsPerKhz(gpu);
		byte[] array = ReadRaw(gpu, 603042099u, 1, 9248, 9248, ReadVfPointsMask(gpu));
		int[] array2 = new int[memSlots.Length];
		for (int i = 0; i < memSlots.Length; i++)
		{
			int num2 = ControlSlotDeltaOffset(memSlots[i]);
			if (num2 < 0 || num2 + 4 > array.Length)
			{
				throw new InvalidDataException("Incomplete NVIDIA VF memory readback.");
			}
			array2[i] = BitConverter.ToInt32(array, num2) / num;
		}
		return array2;
	}

	public static int ReadEffectiveMemoryOffsetKhz(nint gpu)
	{
		try
		{
			int[] item = ReadVfSlotLayout(gpu).TunableMemSlots;
			if (item.Length != 0)
			{
				int[] array = ReadMemoryVfDeltas(gpu, item);
				if (array.Length != 0)
				{
					int num = array[^1];
					if (num != 0)
					{
						return num;
					}
				}
			}
		}
		catch (Exception)
		{
		}
		return ReadP0Offsets(gpu).MemoryDeltaKhz;
	}

	public static void WriteCurveDeltas(nint gpu, int[] deltasKhz)
	{
		WriteClockBoostTable(gpu, deltasKhz, null, null);
	}

	public static void WriteClockBoostTable(nint gpu, int[]? coreDeltasKhz, int[]? memSlots, int? memDeltaKhz, int[]? slotValues = null, Action? beforeWrite = null)
	{
		if (coreDeltasKhz != null && coreDeltasKhz.Length > 1 && ControlSlotDeltaOffset(coreDeltasKhz.Length - 1) + 4 > 9248)
		{
			throw new InvalidOperationException($"{coreDeltasKhz.Length} 个锚点超出控制表容量");
		}
		if (memSlots != null && memSlots.Length != 0)
		{
			foreach (int num in memSlots)
			{
				int num2 = ControlSlotDeltaOffset(num);
				if (num2 < 0 || num2 + 4 > 9248)
				{
					throw new InvalidOperationException($"显存槽位 {num} 超出控制表容量");
				}
			}
		}
		int num3 = CurveUnitsPerKhz(gpu);
		byte[] array = ReadVfPointsMask(gpu);
		byte[] array2 = ReadRaw(gpu, 603042099u, 1, 9248, 9248, array);
		if (coreDeltasKhz != null && coreDeltasKhz.Length > 1)
		{
			for (int j = 1; j < coreDeltasKhz.Length; j++)
			{
				int index = ControlSlotDeltaOffset(j);
				BitConverter.GetBytes(coreDeltasKhz[j] * num3).CopyTo(array2, index);
			}
		}
		if (memSlots != null && memSlots.Length != 0 && (memDeltaKhz.HasValue || slotValues != null))
		{
			if (slotValues != null && slotValues.Length != memSlots.Length)
			{
				throw new InvalidDataException("显存槽位数量与备份不符");
			}
			for (int k = 0; k < memSlots.Length; k++)
			{
				BitConverter.GetBytes(checked(((slotValues != null) ? slotValues[k] : memDeltaKhz.GetValueOrDefault()) * num3)).CopyTo(array2, ControlSlotDeltaOffset(memSlots[k]));
			}
		}
		BitConverter.GetBytes(MakeVersion(9248, 1)).CopyTo(array2, 0);
		array.CopyTo(array2, 4);
		WriteRaw(gpu, 120840201u, array2, beforeWrite);
	}

	public static void WriteP0Offsets(nint gpu, int graphicsDeltaKhz, int memoryDeltaKhz, int coreVoltageDeltaUv, Action? beforeWrite = null)
	{
		int size = Marshal.SizeOf<Pstates20InfoV1>();
		nint num = AllocZeroed(size);
		try
		{
			Marshal.WriteInt32(num, MakeVersion(size, 1));
			Pstates20InfoV1 structure = NewPstates20();
			structure.NumPstates = 1u;
			structure.NumClocks = 2u;
			structure.NumBaseVoltages = 1u;
			structure.Pstates[0].PstateId = 0u;
			Pstate20ClockEntry[]? obj = structure.Pstates[0].Clocks ?? throw new InvalidOperationException("NVAPI 时钟结构初始化失败");
			Pstate20BaseVoltageEntry[] array = structure.Pstates[0].BaseVoltages ?? throw new InvalidOperationException("NVAPI 电压结构初始化失败");
			obj[0].DomainId = 0u;
			obj[0].FreqDeltaKhz.Value = graphicsDeltaKhz;
			obj[1].DomainId = 4u;
			obj[1].FreqDeltaKhz.Value = memoryDeltaKhz;
			array[0].DomainId = 0u;
			array[0].ValueDeltaUv.Value = coreVoltageDeltaUv;
			Marshal.StructureToPtr(structure, num, fDeleteOld: false);
			Marshal.WriteInt32(num, MakeVersion(size, 1));
			int num2 = InvokeGuardedWrite(beforeWrite, () => GetDelegate<GpuStructDelegate>(256749163u)(gpu, num));
			if (num2 != 0)
			{
				throw new InvalidOperationException("SetPstates20 失败：" + Describe(num2));
			}
		}
		finally
		{
			Marshal.FreeHGlobal(num);
		}
	}

    internal readonly record struct P0DomainValue(uint Domain, int Delta);
    internal readonly record struct P0StateInput(uint Id, IReadOnlyList<P0DomainValue>? Clocks, IReadOnlyList<P0DomainValue>? Voltages);
    internal readonly record struct P0OffsetObservation(bool TableValid, int? GraphicsDeltaKhz, int? MemoryDeltaKhz, int? CoreVoltDeltaUv, bool VoltageDomainDeclared = true)
    {
        internal bool AllKnown => TableValid && GraphicsDeltaKhz.HasValue && MemoryDeltaKhz.HasValue && CoreVoltDeltaUv.HasValue;
        // Safe authorization for automatic restore: table structure is valid,
        // both P0 clock domains (graphics + memory) were explicitly returned,
        // and either the driver declared 0 P0 base-voltage domains (modern Boost 3.0+/RTX 50)
        // or the declared core-voltage domain was explicitly read.
        internal bool AutoRestoreVerified => TableValid && GraphicsDeltaKhz.HasValue && MemoryDeltaKhz.HasValue && (!VoltageDomainDeclared || CoreVoltDeltaUv.HasValue);
        internal bool ConfirmedStockOffsets => AutoRestoreVerified && GraphicsDeltaKhz == 0 && MemoryDeltaKhz == 0 && (!VoltageDomainDeclared || CoreVoltDeltaUv == 0);
        // The old explicit/manual caller contract remains a tuple. Automatic
        // mutation authorization MUST use AllKnown and the real nullable data.
        internal (int GraphicsDeltaKhz, int MemoryDeltaKhz, int CoreVoltDeltaUv) LegacyOffsets()
        {
            if (!TableValid) throw new InvalidOperationException("P0 返回结构不完整或域重复，未确认偏移");
            return (GraphicsDeltaKhz.GetValueOrDefault(), MemoryDeltaKhz.GetValueOrDefault(), CoreVoltDeltaUv.GetValueOrDefault());
        }
    }

    // NVAPI Pstates20 V1 exposes fixed-capacity arrays but separately reports
    // the number of populated states, clock entries and base voltages per state.
    // Only declared entries are observations; an unused zero-filled slot is
    // not a real graphics clock or core voltage with a measured zero delta.
    internal static P0OffsetObservation ParseP0Offsets(uint stateCount, uint clockCount, uint voltageCount, IReadOnlyList<P0StateInput>? states)
    {
        if (stateCount > 16 || clockCount > 8 || voltageCount > 4 || states == null || states.Count < stateCount)
            return default;
        P0StateInput? p0 = null;
        for (int i = 0; i < stateCount; i++)
        {
            if (states[i].Id != 0) continue;
            if (p0.HasValue) return default;
            p0 = states[i];
        }
        if (!p0.HasValue) return new P0OffsetObservation(true, null, null, null, voltageCount > 0);
        var clocks = p0.Value.Clocks;
        var voltages = p0.Value.Voltages;
        if ((clockCount != 0 && (clocks == null || clocks.Count < clockCount)) ||
            (voltageCount != 0 && (voltages == null || voltages.Count < voltageCount))) return default;
        int? graphics = null, memory = null, coreVoltage = null;
        var clockDomains = new HashSet<uint>();
        for (int j = 0; j < clockCount; j++)
        {
            P0DomainValue entry = clocks![j];
            if (!clockDomains.Add(entry.Domain)) return default;
            if (entry.Domain == ClockDomainGraphics) graphics = entry.Delta;
            else if (entry.Domain == ClockDomainMemory) memory = entry.Delta;
        }
        var voltageDomains = new HashSet<uint>();
        for (int j = 0; j < voltageCount; j++)
        {
            P0DomainValue entry = voltages![j];
            if (!voltageDomains.Add(entry.Domain)) return default;
            if (entry.Domain == VoltageDomainCore) coreVoltage = entry.Delta;
        }
        return new P0OffsetObservation(true, graphics, memory, coreVoltage, voltageCount > 0);
    }

    public static (int GraphicsDeltaKhz, int MemoryDeltaKhz, int CoreVoltDeltaUv) ReadP0Offsets(nint gpu)
        => ReadP0OffsetsCore(gpu).LegacyOffsets();

    internal static P0OffsetObservation ReadP0OffsetObservation(nint gpu) => ReadP0OffsetsCore(gpu);

    internal static bool TryReadMemoryP0OffsetKhz(nint gpu, out int khz)
    {
        try
        {
            P0OffsetObservation observed = ReadP0OffsetsCore(gpu);
            khz = observed.MemoryDeltaKhz.GetValueOrDefault();
            return observed.TableValid && observed.MemoryDeltaKhz.HasValue;
        }
        catch { khz = 0; return false; }
    }

    private static P0OffsetObservation ReadP0OffsetsCore(nint gpu)
    {
        int size = Marshal.SizeOf<Pstates20InfoV1>();
        nint buffer = AllocZeroed(size);
        try
        {
            Marshal.WriteInt32(buffer, MakeVersion(size, 1));
            int rc = GetDelegate<GpuStructDelegate>(1878528531u)(gpu, buffer);
            if (rc != 0) throw new InvalidOperationException("GetPstates20 失败：" + Describe(rc));
            Pstates20InfoV1 info = Marshal.PtrToStructure<Pstates20InfoV1>(buffer);
            if (info.NumPstates > Pstates20InfoV1.MaxPstates || info.NumClocks > Pstate20.MaxClocks || info.NumBaseVoltages > Pstate20.MaxBaseVoltages ||
                info.Pstates == null || info.Pstates.Length < info.NumPstates) return default;
            var populated = new List<P0StateInput>((int)info.NumPstates);
            for (int i = 0; i < info.NumPstates; i++)
            {
                Pstate20 state = info.Pstates[i];
                var clocks = state.Clocks?.Take((int)info.NumClocks).Select(x => new P0DomainValue(x.DomainId, x.FreqDeltaKhz.Value)).ToArray();
                var voltages = state.BaseVoltages?.Take((int)info.NumBaseVoltages).Select(x => new P0DomainValue(x.DomainId, x.ValueDeltaUv.Value)).ToArray();
                populated.Add(new P0StateInput(state.PstateId, clocks, voltages));
            }
            return ParseP0Offsets(info.NumPstates, info.NumClocks, info.NumBaseVoltages, populated);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

	private static Pstates20InfoV1 NewPstates20()
	{
		Pstates20InfoV1 pstates20InfoV = default(Pstates20InfoV1);
		pstates20InfoV.Pstates = new Pstate20[16];
		Pstates20InfoV1 result = pstates20InfoV;
		for (int i = 0; i < result.Pstates.Length; i++)
		{
			result.Pstates[i].Clocks = new Pstate20ClockEntry[8];
			result.Pstates[i].BaseVoltages = new Pstate20BaseVoltageEntry[4];
		}
		return result;
	}

	private static int MakeVersion(int size, int version)
	{
		return size | (version << 16);
	}

	private static nint AllocZeroed(int size)
	{
		nint num = Marshal.AllocHGlobal(size);
		Marshal.Copy(new byte[size], 0, num, size);
		return num;
	}

	private static byte[] ReadRaw(nint gpu, uint functionId, int version, int claimedSize, int allocSize, byte[] mask)
	{
		if (claimedSize < 4 || claimedSize > allocSize || 4 + mask.Length > allocSize)
		{
			throw new ArgumentOutOfRangeException("claimedSize", "请求掩码或尺寸超出缓冲区");
		}
		nint num = AllocZeroed(allocSize);
		try
		{
			Marshal.WriteInt32(num, MakeVersion(claimedSize, version));
			if (mask.Length != 0)
			{
				Marshal.Copy(mask, 0, num + 4, mask.Length);
			}
			int num2 = GetDelegate<GpuStructDelegate>(functionId)(gpu, num);
			if (num2 != 0)
			{
				throw new InvalidOperationException($"NVAPI 读取 0x{functionId:X8} 失败：{Describe(num2)}");
			}
			byte[] array = new byte[allocSize];
			Marshal.Copy(num, array, 0, allocSize);
			return array;
		}
		finally
		{
			Marshal.FreeHGlobal(num);
		}
	}

    internal static int InvokeGuardedWrite(Action? beforeWrite, Func<int> write)
    {
        beforeWrite?.Invoke();
        return write();
    }

	private static void WriteRaw(nint gpu, uint functionId, byte[] payload, Action? beforeWrite = null)
	{
		nint num = AllocZeroed(payload.Length);
		try
		{
			Marshal.Copy(payload, 0, num, payload.Length);
            int num2 = InvokeGuardedWrite(beforeWrite, () => GetDelegate<GpuStructDelegate>(functionId)(gpu, num));
			if (num2 != 0)
			{
				throw new InvalidOperationException($"NVAPI 写入 0x{functionId:X8} 失败：{Describe(num2)}");
			}
		}
		finally
		{
			Marshal.FreeHGlobal(num);
		}
	}

	private static string Describe(int status)
	{
		try
		{
			StringBuilder stringBuilder = new StringBuilder(64);
			if (GetDelegate<GetErrorMessageDelegate>(1814889612u)(status, stringBuilder) == 0)
			{
				return $"{stringBuilder} ({status})";
			}
		}
		catch (Exception)
		{
		}
		return $"NVAPI 状态 {status}";
	}

    private static readonly object DrsSync = new object();
    private const uint ForceP2SettingId = 0x50166C5Eu;
    private const int DrsSettingSize = 12320;
    private const int DrsSettingIdOffset = 4100;
    private const int DrsSettingTypeOffset = 4104;
    private const int DrsCurrentPredefinedOffset = 4112;
    private const int DrsPredefinedValidOffset = 4116;
    private const int DrsPredefinedValueOffset = 4120;
    private const int DrsCurrentValueOffset = 8220;

    internal enum CudaForceP2Action { Unknown, NoChange, Disable, RestoreDefault }

    internal static CudaForceP2Action PlanCudaForceP2(bool restoreDefault, bool readable, uint current, bool currentPredefined, bool predefinedValid, uint predefined)
    {
        if (!readable || current > 1) return CudaForceP2Action.Unknown;
        if (!restoreDefault) return current == 0 ? CudaForceP2Action.NoChange : CudaForceP2Action.Disable;
        if (currentPredefined && predefinedValid && predefined <= 1 && current == predefined) return CudaForceP2Action.NoChange;
        return CudaForceP2Action.RestoreDefault;
    }

    // A DRS session stages settings; the Save is the persistent side effect.
    // On a failed guard between stage and save the session is destroyed without
    // committing. No retry and no permissive fallback on unknown read status.
    internal static bool ExecuteCudaForceP2Plan(CudaForceP2Action action, Func<bool>? allowWrite, Func<bool> stage, Func<bool> save, Func<bool> verify, out string step)
    {
        if (action == CudaForceP2Action.Unknown) { step = "read-unknown"; return false; }
        if (action == CudaForceP2Action.NoChange) { step = "unchanged"; return true; }
        if (allowWrite != null && !allowWrite()) { step = "deferred-before-stage"; return false; }
        if (!stage()) { step = "stage-failed"; return false; }
        if (allowWrite != null && !allowWrite()) { step = "deferred-before-save"; return false; }
        if (!save()) { step = "save-failed"; return false; }
        if (!verify()) { step = "readback-unverified"; return false; }
        step = "verified";
        return true;
    }

    public static bool TrySetCudaForceP2State(bool forceP2, out string note)
        => TrySetCudaForceP2State(forceP2, out note, null);

    public static bool TrySetCudaForceP2State(bool forceP2, out string note, Func<bool>? allowWrite)
    {
        lock (DrsSync)
        {
            note = string.Empty;
            EnsureLoaded();
            if (!_initialized) { note = "NVAPI 未初始化"; return false; }
            nint session = IntPtr.Zero;
            nint buffer = IntPtr.Zero;
            string detail = string.Empty;
            try
            {
                int rc = GetDelegate<DrsOutPtrDelegate>(110417198u)(out session);
                if (rc != 0 || session == IntPtr.Zero) { note = "DRS_CreateSession 失败：" + Describe(rc); return false; }
                buffer = AllocZeroed(DrsSettingSize);
                nint profile = IntPtr.Zero;
                bool ReadSetting(nint readSession, out uint current, out bool isCurrentPredefined, out bool isPredefinedValid, out uint predefined)
                {
                    current = predefined = uint.MaxValue;
                    isCurrentPredefined = isPredefinedValid = false;
                    int loadRc = GetDelegate<DrsOnePtrDelegate>(928890219u)(readSession);
                    if (loadRc != 0) { detail = "DRS_LoadSettings 失败：" + Describe(loadRc); return false; }
                    profile = IntPtr.Zero;
                    int profileRc = GetDelegate<DrsGetProfileDelegate>(3666110112u)(readSession, out profile);
                    if (profileRc != 0 || profile == IntPtr.Zero) { detail = "DRS_GetBaseGlobalProfile 失败：" + Describe(profileRc); return false; }
                    Marshal.Copy(new byte[DrsSettingSize], 0, buffer, DrsSettingSize);
                    Marshal.WriteInt32(buffer, MakeVersion(DrsSettingSize, 1));
                    int readRc = GetDelegate<DrsSettingDelegate>(1941930808u)(readSession, profile, ForceP2SettingId, buffer);
                    if (readRc != 0) { detail = "DRS_GetSetting 失败：" + Describe(readRc); return false; }
                    if ((uint)Marshal.ReadInt32(buffer, DrsSettingIdOffset) != ForceP2SettingId || Marshal.ReadInt32(buffer, DrsSettingTypeOffset) != 0)
                    { detail = "CUDA Force P2 设置类型或标识未确认"; return false; }
                    current = (uint)Marshal.ReadInt32(buffer, DrsCurrentValueOffset);
                    isCurrentPredefined = Marshal.ReadInt32(buffer, DrsCurrentPredefinedOffset) == 1;
                    isPredefinedValid = Marshal.ReadInt32(buffer, DrsPredefinedValidOffset) == 1;
                    predefined = (uint)Marshal.ReadInt32(buffer, DrsPredefinedValueOffset);
                    return current <= 1;
                }
                bool readable = ReadSetting(session, out uint current, out bool currentPredefined, out bool predefinedValid, out uint predefined);
                CudaForceP2Action action = PlanCudaForceP2(forceP2, readable, current, currentPredefined, predefinedValid, predefined);
                bool Stage()
                {
                    int stageRc;
                    if (action == CudaForceP2Action.RestoreDefault)
                    {
                        // Keep actual driver-default restoration, never substitute
                        // an invented default value when this call failed.
                        stageRc = GetDelegate<DrsRestoreSettingDelegate>(1408251934u)(session, profile, ForceP2SettingId);
                    }
                    else
                    {
                        Marshal.Copy(new byte[DrsSettingSize], 0, buffer, DrsSettingSize);
                        Marshal.WriteInt32(buffer, MakeVersion(DrsSettingSize, 1));
                        Marshal.WriteInt32(buffer, DrsSettingIdOffset, (int)ForceP2SettingId);
                        Marshal.WriteInt32(buffer, DrsSettingTypeOffset, 0);
                        Marshal.WriteInt32(buffer, DrsCurrentValueOffset, 0);
                        stageRc = GetDelegate<DrsSetSettingDelegate>(1467863554u)(session, profile, buffer);
                    }
                    if (stageRc != 0) detail = "DRS 暂存失败：" + Describe(stageRc);
                    return stageRc == 0;
                }
                bool Save()
                {
                    int saveRc = GetDelegate<DrsOnePtrDelegate>(4240211476u)(session);
                    if (saveRc != 0) detail = "DRS_SaveSettings 失败：" + Describe(saveRc);
                    return saveRc == 0;
                }
                bool Verify()
                {
                    // A fresh DRS session reloads persisted profiles. Do not
                    // use the staged write session as its own readback proof.
                    nint readbackSession = IntPtr.Zero;
                    try
                    {
                        int verifyRc = GetDelegate<DrsOutPtrDelegate>(110417198u)(out readbackSession);
                        if (verifyRc != 0 || readbackSession == IntPtr.Zero) { detail = "DRS 回读会话失败：" + Describe(verifyRc); return false; }
                        if (!ReadSetting(readbackSession, out uint value, out bool isDefault, out bool defaultValid, out uint defaultValue)) return false;
                        bool ok = action == CudaForceP2Action.Disable ? value == 0 : isDefault && defaultValid && defaultValue <= 1 && value == defaultValue;
                        if (!ok) detail = "CUDA Force P2 持久设置回读未确认";
                        return ok;
                    }
                    finally
                    {
                        if (readbackSession != IntPtr.Zero)
                            try { GetDelegate<DrsOnePtrDelegate>(3671707640u)(readbackSession); } catch { }
                    }
                }
                bool result = ExecuteCudaForceP2Plan(action, allowWrite, Stage, Save, Verify, out string step);
                note = step switch
                {
                    "unchanged" => forceP2 ? "CUDA Force P2 已是驱动默认" : "CUDA Force P2 已是关闭（P0 满血显存）",
                    "verified" => forceP2 ? "已还原 CUDA Force P2 驱动默认并回读" : "已关闭 CUDA Force P2（回读=0，P0 满血显存）",
                    "deferred-before-stage" or "deferred-before-save" => "CUDA Force P2 自动写入暂缓（负载或连接状态改变）",
                    _ => detail.Length != 0 ? detail : "CUDA Force P2 状态未确认：" + step
                };
                return result;
            }
            catch (Exception ex) { note = ex.Message; return false; }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                if (session != IntPtr.Zero)
                {
                    try { GetDelegate<DrsOnePtrDelegate>(3671707640u)(session); } catch { }
                }
            }
        }
    }
}
