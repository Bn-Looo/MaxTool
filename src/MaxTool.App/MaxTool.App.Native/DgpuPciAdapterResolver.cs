using System;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

// Only query the Windows graphics-adapter address for an existing DXGI LUID. No device creation,
// graphics context, clock/power operation, or new runtime dependency. Cache and topology policy live in the caller.
internal static class DgpuPciAdapterResolver
{
    [StructLayout(LayoutKind.Sequential)] private struct OpenAdapter { public uint LuidLow; public int LuidHigh; public uint Handle; }
    [StructLayout(LayoutKind.Sequential)] private struct QueryInfo { public uint Handle; public int Type; public IntPtr Data; public uint Bytes; }
    [StructLayout(LayoutKind.Sequential)] private struct AdapterAddress { public uint Bus; public uint Device; public uint Function; }
    [StructLayout(LayoutKind.Sequential)] private struct CloseAdapter { public uint Handle; }
    // KMTQAITYPE_ADAPTERADDRESS = 6, d3dkmthk.h (Windows SDK); query information only.
    private const int AdapterAddressType = 6;
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern int D3DKMTOpenAdapterFromLuid(ref OpenAdapter open);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern int D3DKMTQueryAdapterInfo(ref QueryInfo query);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern int D3DKMTCloseAdapter(ref CloseAdapter close);

    internal static DgpuPciAddress? TryRead(ulong luid)
    {
        if (!OperatingSystem.IsWindows() || luid == 0) return null;
        var open = new OpenAdapter { LuidLow = unchecked((uint)luid), LuidHigh = unchecked((int)(luid >> 32)) };
        IntPtr storage = IntPtr.Zero;
        bool opened = false;
        try
        {
            if (D3DKMTOpenAdapterFromLuid(ref open) != 0 || open.Handle == 0) return null;
            opened = true;
            int size = Marshal.SizeOf<AdapterAddress>();
            storage = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new AdapterAddress(), storage, false);
            var query = new QueryInfo { Handle = open.Handle, Type = AdapterAddressType, Data = storage, Bytes = (uint)size };
            if (D3DKMTQueryAdapterInfo(ref query) != 0) return null;
            var value = Marshal.PtrToStructure<AdapterAddress>(storage);
            var address = new DgpuPciAddress(value.Bus, value.Device, value.Function);
            return address.IsValid ? address : null;
        }
        catch { return null; }
        finally
        {
            if (storage != IntPtr.Zero) Marshal.FreeHGlobal(storage);
            if (opened)
            {
                var close = new CloseAdapter { Handle = open.Handle };
                try { D3DKMTCloseAdapter(ref close); } catch { }
            }
        }
    }
}
