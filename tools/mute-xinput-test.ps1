param(
  [Parameter(Mandatory = $true)][int]$TargetPid,
  [string]$Enable = "false"
)
# Replicates MaxTool's GameXInputIsolator action: inject XInputEnable(TRUE/FALSE) into the target process.
# ASCII-only on purpose (PowerShell 5.1 reads BOM-less .ps1 as ANSI).
$ErrorActionPreference = "Stop"
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class XMute
{
    const uint PROCESS_CREATE_THREAD = 0x0002, PROCESS_VM_OPERATION = 0x0008, PROCESS_VM_READ = 0x0010,
               PROCESS_VM_WRITE = 0x0020, PROCESS_QUERY_INFORMATION = 0x0400;
    const uint ACCESS = PROCESS_CREATE_THREAD | PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_INFORMATION;
    const uint LIST_MODULES_64BIT = 0x02;

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool IsWow64Process(IntPtr h, out bool wow64);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool K32EnumProcessModulesEx(IntPtr h, [Out] IntPtr[] mods, uint cb, out uint needed, uint filter);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint K32GetModuleBaseNameW(IntPtr h, IntPtr mod, StringBuilder name, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint K32GetModuleFileNameExW(IntPtr h, IntPtr mod, StringBuilder name, uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryW(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)] static extern IntPtr GetProcAddress(IntPtr mod, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateRemoteThread(IntPtr h, IntPtr attr, uint stack, IntPtr start, IntPtr param, uint flags, out uint tid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr h, uint ms);

    public static string Apply(int pid, bool enable)
    {
        if (!Environment.Is64BitProcess) return "reject: host not 64-bit";
        IntPtr h = OpenProcess(ACCESS, false, (uint)pid);
        if (h == IntPtr.Zero) return "reject: OpenProcess failed err=" + Marshal.GetLastWin32Error();
        try
        {
            bool wow; if (!IsWow64Process(h, out wow)) return "reject: IsWow64Process failed";
            if (wow) return "reject: target is 32-bit";
            var mods = new IntPtr[512];
            uint needed;
            if (!K32EnumProcessModulesEx(h, mods, (uint)(mods.Length * IntPtr.Size), out needed, LIST_MODULES_64BIT))
                return "reject: EnumProcessModules failed err=" + Marshal.GetLastWin32Error();
            int count = (int)(needed / (uint)IntPtr.Size);
            for (int i = 0; i < count; i++)
            {
                var sb = new StringBuilder(260);
                K32GetModuleBaseNameW(h, mods[i], sb, 260);
                string name = sb.ToString();
                if (!name.Equals("xinput1_4.dll", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals("xinput1_3.dll", StringComparison.OrdinalIgnoreCase)) continue;
                var pathBuf = new StringBuilder(1024);
                K32GetModuleFileNameExW(h, mods[i], pathBuf, 1024);
                IntPtr local = LoadLibraryW(pathBuf.ToString());
                if (local == IntPtr.Zero) return "reject: local LoadLibrary " + name + " failed";
                IntPtr localProc = GetProcAddress(local, "XInputEnable");
                if (localProc == IntPtr.Zero) return "reject: XInputEnable export not found";
                long rva = localProc.ToInt64() - local.ToInt64();
                IntPtr remote = new IntPtr(mods[i].ToInt64() + rva);
                uint tid;
                IntPtr thread = CreateRemoteThread(h, IntPtr.Zero, 0, remote, new IntPtr(enable ? 1 : 0), 0, out tid);
                if (thread == IntPtr.Zero) return "reject: CreateRemoteThread failed err=" + Marshal.GetLastWin32Error();
                WaitForSingleObject(thread, 5000);
                CloseHandle(thread);
                return "ok: " + name + " XInputEnable(" + (enable ? "TRUE" : "FALSE") + ") tid=" + tid;
            }
            var names = new StringBuilder();
            for (int i = 0; i < count && i < 12; i++) { var sb = new StringBuilder(260); K32GetModuleBaseNameW(h, mods[i], sb, 260); names.Append(sb + " "); }
            return "reject: no xinput1_4/1_3 loaded in target; first 12 modules: " + names;
        }
        finally { CloseHandle(h); }
    }
}
'@
$enableBool = ($Enable -eq "true" -or $Enable -eq "1")
"target_pid=$TargetPid enable=$enableBool"
[XMute]::Apply($TargetPid, $enableBool)
