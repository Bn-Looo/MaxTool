# 只读诊断：读 NVAPI clock boost table / mask 的真实头信息
$src = @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public class NVProbe
{
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr QueryInterface(uint id);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int InitDel();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int EnumDel(IntPtr[] handles, out int count);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int StructDel(IntPtr gpu, IntPtr buf);

    public static StructDel GetStruct(uint id)
    {
        IntPtr p = QueryInterface(id);
        if (p == IntPtr.Zero) return null;
        return (StructDel)Marshal.GetDelegateForFunctionPointer(p, typeof(StructDel));
    }

    public static int Initialize()
    {
        IntPtr p = QueryInterface(0x0150E828);
        if (p == IntPtr.Zero) return -999;
        InitDel d = (InitDel)Marshal.GetDelegateForFunctionPointer(p, typeof(InitDel));
        return d();
    }

    public static IntPtr[] EnumGpus(out int count)
    {
        IntPtr p = QueryInterface(0xE5AC921F);
        EnumDel d = (EnumDel)Marshal.GetDelegateForFunctionPointer(p, typeof(EnumDel));
        IntPtr[] arr = new IntPtr[64];
        int n = 0;
        int st = d(arr, out n);
        count = (st == 0) ? n : 0;
        return arr;
    }

    public static string ReadHeader(IntPtr gpu, uint fnId, int size, int version, byte[] mask)
    {
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
            Marshal.WriteInt32(buf, size | (version << 16));
            if (mask != null && mask.Length > 0)
            {
                Marshal.Copy(mask, 0, new IntPtr(buf.ToInt64() + 4), mask.Length);
            }
            StructDel d = GetStruct(fnId);
            if (d == null) return "{\"error\":\"query_interface_null\"}";
            int st = d(gpu, buf);
            int hdr = Marshal.ReadInt32(buf, 0);
            int retSize = hdr & 0xFFFF;
            int retVer = (int)((uint)hdr >> 16);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"status\":").Append(st);
            sb.Append(",\"reqSize\":").Append(size);
            sb.Append(",\"reqVer\":").Append(version);
            sb.Append(",\"retSize\":").Append(retSize);
            sb.Append(",\"retVer\":").Append(retVer);
            sb.Append(",\"hdr\":").Append(hdr);
            sb.Append("}");
            return sb.ToString();
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    public static byte[] ReadMaskRaw(IntPtr gpu, int size)
    {
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
            Marshal.WriteInt32(buf, size | (1 << 16));
            StructDel d = GetStruct(0x507B4B59);
            if (d == null) return new byte[0];
            int st = d(gpu, buf);
            if (st != 0) return new byte[0];
            byte[] all = new byte[size];
            Marshal.Copy(buf, all, 0, size);
            byte[] mask = new byte[32];
            Array.Copy(all, 4, mask, 0, 32);
            return mask;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    public static int[] ReadDeltas(IntPtr gpu, byte[] mask, int size, int baseOff, int stride, int deltaOff, int n)
    {
        IntPtr buf = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
            Marshal.WriteInt32(buf, size | (1 << 16));
            Marshal.Copy(mask, 0, new IntPtr(buf.ToInt64() + 4), mask.Length);
            StructDel d = GetStruct(0x23F1B133);
            if (d == null) return new int[0];
            int st = d(gpu, buf);
            if (st != 0) return new int[0];
            int[] outp = new int[n];
            for (int i = 1; i < n; i++)
            {
                long pos = baseOff + (long)(i - 1) * stride + deltaOff;
                if (pos + 4 > size) { outp[i] = -1; continue; }
                outp[i] = Marshal.ReadInt32(buf, (int)pos);
            }
            return outp;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }
}
'@

Add-Type -TypeDefinition $src -Language CSharp

$init = [NVProbe]::Initialize()
$count = 0
$gpus = [NVProbe]::EnumGpus([ref]$count)
$gpu = $gpus[0]

$mask = [NVProbe]::ReadMaskRaw($gpu, 6188)
$bits = 0
foreach ($b in $mask) { $bits += [System.Numerics.BitOperations]::PopCount([byte]$b) }

$h1 = [NVProbe]::ReadHeader($gpu, 0x23F1B133, 9248, 1, $mask)
$h2 = [NVProbe]::ReadHeader($gpu, 0x23F1B133, 9248, 2, $mask)
$h3 = [NVProbe]::ReadHeader($gpu, 0x23F1B133, 9248, 3, $mask)
$h4 = [NVProbe]::ReadHeader($gpu, 0x23F1B133, 9344, 3, $mask)

$deltas = [NVProbe]::ReadDeltas($gpu, $mask, 9248, 0x64, 36, 0x18, 8)

Write-Output ("init={0} gpus={1} maskBits={2}" -f $init, $count, $bits)
Write-Output ("table_v1: " + $h1)
Write-Output ("table_v2: " + $h2)
Write-Output ("table_v3: " + $h3)
Write-Output ("table_v3_9344: " + $h4)
Write-Output ("deltas[0..7]: " + ($deltas -join ','))
Write-Output ("mask[0..8]: " + (($mask[0..8] | ForEach-Object { $_.ToString('X2') }) -join ' '))
