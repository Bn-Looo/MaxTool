using System;
using System.Runtime.InteropServices;
using System.Text;

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct ParameterDelta { public int Value; public int ValueMin; public int ValueMax; }

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct Pstate20ClockEntry
{
    public uint DomainId, TypeId, Flags;
    public ParameterDelta FreqDeltaKhz;
    public uint Data0, Data1, Data2, Data3, Data4;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct Pstate20BaseVoltageEntry
{
    public uint DomainId, Flags, Value;
    public ParameterDelta ValueDeltaUv;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct Pstate20
{
    public const int MaxClocks = 8, MaxBaseVoltages = 4;
    public uint PstateId, Flags;
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = MaxClocks)] public Pstate20ClockEntry[] Clocks;
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = MaxBaseVoltages)] public Pstate20BaseVoltageEntry[] BaseVoltages;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct Pstates20InfoV1
{
    public const int MaxPstates = 16;
    public uint Version, Flags, NumPstates, NumClocks, NumBaseVoltages;
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = MaxPstates)] public Pstate20[] Pstates;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct ClockFrequencyDomain { public uint IsPresent, FrequencyKhz; }

[StructLayout(LayoutKind.Sequential, Pack = 8)]
public struct ClockFrequenciesV2
{
    public uint Version, ClockType;
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public ClockFrequencyDomain[] Domains;
}

public static class ReadOnlyNvApiDiagnostic
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NoArgDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr QueryDelegate(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int EnumGpusDelegate([Out] IntPtr[] handles, out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int GpuStructDelegate(IntPtr gpu, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NameDelegate(IntPtr gpu, StringBuilder name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ErrorDelegate(int status, StringBuilder message);

    private static QueryDelegate query;
    private static T Fn<T>(uint id) where T : Delegate
    {
        var ptr = query(id);
        if (ptr == IntPtr.Zero) throw new Exception($"NVAPI function 0x{id:X8} unavailable");
        return Marshal.GetDelegateForFunctionPointer<T>(ptr);
    }
    private static void Check(int code, string name)
    {
        if (code == 0) return;
        var text = new StringBuilder(256);
        Fn<ErrorDelegate>(0x6C2D048C)(code, text);
        throw new Exception($"{name}: {code} {text}");
    }
    private static uint ClockKhz(IntPtr gpu, uint type)
    {
        int size = Marshal.SizeOf<ClockFrequenciesV2>();
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
            Marshal.WriteInt32(buf, size | (2 << 16));
            Marshal.WriteInt32(buf, 4, (int)type);
            Check(Fn<GpuStructDelegate>(0xDCB616C3)(gpu, buf), "GetAllClockFrequencies");
            return (uint)Marshal.ReadInt32(buf, 8 + 4 * 8 + 4);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
    public static void Main()
    {
        var lib = NativeLibrary.Load("nvapi64.dll");
        query = Marshal.GetDelegateForFunctionPointer<QueryDelegate>(NativeLibrary.GetExport(lib, "nvapi_QueryInterface"));
        Check(Fn<NoArgDelegate>(0x0150E828)(), "Initialize");
        try
        {
            var handles = new IntPtr[64];
            Check(Fn<EnumGpusDelegate>(0xE5AC921F)(handles, out int count), "EnumPhysicalGPUs");
            Console.WriteLine($"Physical GPUs: {count}; read-only calls only.");
            for (int i = 0; i < count; i++)
            {
                var gpu = handles[i];
                var name = new StringBuilder(64);
                Fn<NameDelegate>(0xCEEE8E9F)(gpu, name);
                Console.WriteLine($"GPU[{i}] {name}");
                foreach (var t in new uint[] { 0, 1, 2 })
                    Console.WriteLine($"  public memory clock type={t}: {ClockKhz(gpu, t) / 1000.0:0.###} MHz");
                int size = Marshal.SizeOf<Pstates20InfoV1>();
                var buf = Marshal.AllocHGlobal(size);
                try
                {
                    for (int b = 0; b < size; b++) Marshal.WriteByte(buf, b, 0);
                    Marshal.WriteInt32(buf, size | (1 << 16));
                    Check(Fn<GpuStructDelegate>(0x6FF81213)(gpu, buf), "GetPstates20");
                    var info = Marshal.PtrToStructure<Pstates20InfoV1>(buf);
                    Console.WriteLine($"  Pstates: {info.NumPstates}, clocks/pstate: {info.NumClocks}");
                    for (int p = 0; p < Math.Min(info.NumPstates, 16); p++)
                    {
                        var ps = info.Pstates[p];
                        for (int c = 0; c < 8; c++)
                        {
                            var e = ps.Clocks[c];
                            if (e.DomainId != 4) continue;
                            Console.WriteLine($"  Pstate={ps.PstateId} memory Type={e.TypeId} Flags=0x{e.Flags:X} Data0={e.Data0 / 1000.0:0.###}MHz Data1={e.Data1} Data2={e.Data2} Data3={e.Data3} Data4={e.Data4}");
                            Console.WriteLine($"    FreqDeltaKhz value={e.FreqDeltaKhz.Value} min={e.FreqDeltaKhz.ValueMin} max={e.FreqDeltaKhz.ValueMax}");
                        }
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { Fn<NoArgDelegate>(0xD22BDD7E)(); NativeLibrary.Free(lib); }
    }
}
