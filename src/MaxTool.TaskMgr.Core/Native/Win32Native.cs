using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MaxTool.TaskMgr.Core.Native
{
    public static class Win32Native
    {
        public const int SystemProcessInformation = 5;
        public const int SystemProcessorPerformanceInformation = 8;
        public const int StatusInfoLengthMismatch = unchecked((int)0xC0000004);

        public const uint PROCESS_SUSPEND_RESUME = 0x0800;
        public const uint PROCESS_SET_INFORMATION = 0x0200;
        public const uint PROCESS_QUERY_INFORMATION = 0x0400;
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const uint PROCESS_SET_QUOTA = 0x0100;
        public const uint PROCESS_TERMINATE = 0x0001;

        public const int ProcessPowerThrottling = 4;
        public const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
        public const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

        public const uint IDLE_PRIORITY_CLASS = 0x00000040;
        public const uint BELOW_NORMAL_PRIORITY_CLASS = 0x00004000;
        public const uint NORMAL_PRIORITY_CLASS = 0x00000020;
        public const uint ABOVE_NORMAL_PRIORITY_CLASS = 0x00008000;
        public const uint HIGH_PRIORITY_CLASS = 0x00000080;
        public const uint REALTIME_PRIORITY_CLASS = 0x00000100;

        public const int RelationProcessorCore = 0;
        public const int RelationCache = 2;

        private const uint PF_VIRT_FIRMWARE_ENABLED = 21;
        private const uint DXGI_ADAPTER_FLAG_SOFTWARE = 2;
        private static readonly Guid IID_IDXGIFactory1 = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");

        [DllImport("ntdll.dll")]
        public static extern int NtQuerySystemInformation(
            int systemInformationClass,
            IntPtr systemInformation,
            int systemInformationLength,
            out int returnLength);

        [DllImport("ntdll.dll")]
        public static extern int NtSuspendProcess(IntPtr processHandle);

        [DllImport("ntdll.dll")]
        public static extern int NtResumeProcess(IntPtr processHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessAffinityMask(IntPtr hProcess, UIntPtr dwProcessAffinityMask);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetPriorityClass(IntPtr hProcess, uint dwPriorityClass);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessInformation(
            IntPtr hProcess,
            int processInformationClass,
            ref PROCESS_POWER_THROTTLING_STATE processInformation,
            int processInformationSize);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool QueryFullProcessImageNameW(
            IntPtr hProcess,
            int dwFlags,
            StringBuilder lpExeName,
            ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWow64Process(IntPtr hProcess, [MarshalAs(UnmanagedType.Bool)] out bool wow64Process);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsProcessorFeaturePresent(uint processorFeature);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetLogicalProcessorInformationEx(
            int relationshipType,
            IntPtr buffer,
            ref int returnedLength);

        [DllImport("dxgi.dll")]
        private static extern int CreateDXGIFactory1(in Guid riid, out IntPtr ppFactory);

        // Restart Manager API (按需瞬扫文件锁定进程，平时零占用)
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        public static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, StringBuilder strSessionKey);

        [DllImport("rstrtmgr.dll")]
        public static extern int RmEndSession(uint pSessionHandle);

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        public static extern int RmRegisterResources(
            uint pSessionHandle,
            uint nFiles,
            string[] rgsFileNames,
            uint nApplications,
            [In] RM_UNIQUE_PROCESS[]? rgApplications,
            uint nServices,
            string[]? rgsServiceNames);

        [DllImport("rstrtmgr.dll")]
        public static extern int RmGetList(
            uint dwSessionHandle,
            out uint pnProcInfoNeeded,
            ref uint pnProcInfo,
            [In, Out] RM_PROCESS_INFO[]? rgAffectedApps,
            ref uint lpdwRebootReasons);

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_POWER_THROTTLING_STATE
        {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION
        {
            public long IdleTime;
            public long KernelTime;
            public long UserTime;
            public long DpcTime;
            public long InterruptTime;
            public uint InterruptCount;
            public uint Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct UNICODE_STRING
        {
            public ushort Length;
            public ushort MaximumLength;
            public IntPtr Buffer;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RM_UNIQUE_PROCESS
        {
            public int dwProcessId;
            public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string strAppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string strServiceShortName;
            public int ApplicationType;
            public uint AppStatus;
            public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bRestartable;
        }

        [StructLayout(LayoutKind.Sequential)]
        private unsafe struct DXGI_ADAPTER_DESC1
        {
            public fixed char Description[128];
            public uint VendorId;
            public uint DeviceId;
            public uint SubSysId;
            public uint Revision;
            public nuint DedicatedVideoMemory;
            public nuint DedicatedSystemMemory;
            public nuint SharedSystemMemory;
            public uint AdapterLuidLowPart;
            public int AdapterLuidHighPart;
            public uint Flags;
        }

        public readonly struct DxgiAdapterEntry
        {
            public string Name { get; init; }
            public uint VendorId { get; init; }
            public uint DeviceId { get; init; }
            public ulong DedicatedVramBytes { get; init; }
            public ulong SharedMemoryBytes { get; init; }
            public ulong LuidKey { get; init; }
            public uint Flags { get; init; }
            public bool IsSoftware => (Flags & DXGI_ADAPTER_FLAG_SOFTWARE) != 0 || VendorId == 0x1414;
        }

        public readonly struct RawProcessRow
        {
            public int Pid { get; init; }
            public int ParentPid { get; init; }
            public int SessionId { get; init; }
            public string Name { get; init; }
            public long CreateTime { get; init; }
            public long KernelTime { get; init; }
            public long UserTime { get; init; }
            public long WorkingSetBytes { get; init; }
            public long PrivateBytes { get; init; }
            public long BasePriority { get; init; }
            public int HandleCount { get; init; }
            public int ThreadCount { get; init; }
            public long ReadOps { get; init; }
            public long WriteOps { get; init; }
            public long OtherOps { get; init; }
            public long ReadBytes { get; init; }
            public long WriteBytes { get; init; }
            public long OtherBytes { get; init; }
        }

        public static bool IsVirtualizationEnabled()
        {
            try
            {
                return IsProcessorFeaturePresent(PF_VIRT_FIRMWARE_ENABLED);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 通过原生用户态 DXGI 1.1 枚举全部显示适配器（获取真实 64 位显存容量与匹配 PDH 的 LUID）。
        /// </summary>
        public static unsafe List<DxgiAdapterEntry> QueryDxgiAdapters()
        {
            var list = new List<DxgiAdapterEntry>(4);
            IntPtr factoryPtr = IntPtr.Zero;
            try
            {
                int hr = CreateDXGIFactory1(in IID_IDXGIFactory1, out factoryPtr);
                if (hr < 0 || factoryPtr == IntPtr.Zero) return list;

                IntPtr* factoryVtbl = *(IntPtr**)factoryPtr;
                var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)factoryVtbl[12];
                var seenLuids = new HashSet<ulong>();

                for (uint idx = 0; idx < 16; idx++)
                {
                    IntPtr adapterPtr = IntPtr.Zero;
                    int ehr = enumAdapters1(factoryPtr, idx, &adapterPtr);
                    if (ehr < 0 || adapterPtr == IntPtr.Zero) break;

                    try
                    {
                        IntPtr* adapterVtbl = *(IntPtr**)adapterPtr;
                        var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, DXGI_ADAPTER_DESC1*, int>)adapterVtbl[10];
                        DXGI_ADAPTER_DESC1 desc = default;
                        if (getDesc1(adapterPtr, &desc) >= 0)
                        {
                            int len = 0;
                            while (len < 128 && desc.Description[len] != '\0') len++;
                            string name = len > 0 ? new string(desc.Description, 0, len).Trim() : $"GPU {idx}";
                            ulong luidKey = ((ulong)(uint)desc.AdapterLuidHighPart << 32) | desc.AdapterLuidLowPart;
                            if (luidKey != 0 && !seenLuids.Add(luidKey)) continue;

                            list.Add(new DxgiAdapterEntry
                            {
                                Name = name,
                                VendorId = desc.VendorId,
                                DeviceId = desc.DeviceId,
                                DedicatedVramBytes = desc.DedicatedVideoMemory,
                                SharedMemoryBytes = desc.SharedSystemMemory,
                                LuidKey = luidKey,
                                Flags = desc.Flags
                            });
                        }
                    }
                    finally
                    {
                        Marshal.Release(adapterPtr);
                    }
                }
            }
            catch
            {
                // 若受限环境 DXGI 不可用则静默回退至注册表 + WMI
            }
            finally
            {
                if (factoryPtr != IntPtr.Zero) Marshal.Release(factoryPtr);
            }
            return list;
        }

        /// <summary>
        /// 单次调用抓取全部进程信息（x64 Windows 10/11 官方布局）。
        /// </summary>
        public static List<RawProcessRow> QueryAllProcesses()
        {
            var result = new List<RawProcessRow>(256);
            int bufSize = 512 * 1024;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    buffer = Marshal.AllocHGlobal(bufSize);
                    int status = NtQuerySystemInformation(SystemProcessInformation, buffer, bufSize, out int needed);
                    if (status == 0)
                    {
                        break;
                    }
                    Marshal.FreeHGlobal(buffer);
                    buffer = IntPtr.Zero;
                    if (status == StatusInfoLengthMismatch)
                    {
                        bufSize = Math.Max(bufSize * 2, needed + 65536);
                        continue;
                    }
                    return result;
                }
                if (buffer == IntPtr.Zero) return result;

                long offset = 0;
                while (true)
                {
                    IntPtr ptr = IntPtr.Add(buffer, (int)offset);
                    int nextEntryOffset = Marshal.ReadInt32(ptr, 0);
                    int threadCount = Marshal.ReadInt32(ptr, 4);
                    long userTime = Marshal.ReadInt64(ptr, 40);
                    long kernelTime = Marshal.ReadInt64(ptr, 48);

                    ushort nameLen = (ushort)Marshal.ReadInt16(ptr, 56);
                    IntPtr nameBuf = Marshal.ReadIntPtr(ptr, 64);
                    string procName = (nameLen > 0 && nameBuf != IntPtr.Zero)
                        ? Marshal.PtrToStringUni(nameBuf, nameLen / 2)
                        : string.Empty;

                    long basePriority = Marshal.ReadInt64(ptr, 72);
                    int pid = unchecked((int)Marshal.ReadInt64(ptr, 80));
                    int ppid = unchecked((int)Marshal.ReadInt64(ptr, 88));
                    int handleCount = Marshal.ReadInt32(ptr, 96);
                    int sessionId = Marshal.ReadInt32(ptr, 100);
                    long workingSet = Marshal.ReadInt64(ptr, 136);
                    long privatePageCount = Marshal.ReadInt64(ptr, 184);
                    long readOps = Marshal.ReadInt64(ptr, 200);
                    long writeOps = Marshal.ReadInt64(ptr, 208);
                    long otherOps = Marshal.ReadInt64(ptr, 216);
                    long readBytes = Marshal.ReadInt64(ptr, 224);
                    long writeBytes = Marshal.ReadInt64(ptr, 232);
                    long otherBytes = Marshal.ReadInt64(ptr, 240);

                    if (pid == 0 && string.IsNullOrEmpty(procName)) procName = "System Idle Process";

                    result.Add(new RawProcessRow
                    {
                        Pid = pid,
                        ParentPid = ppid,
                        SessionId = sessionId,
                        Name = procName,
                        CreateTime = Marshal.ReadInt64(ptr, 32),
                        KernelTime = kernelTime,
                        UserTime = userTime,
                        WorkingSetBytes = workingSet,
                        PrivateBytes = privatePageCount,
                        BasePriority = basePriority,
                        HandleCount = handleCount,
                        ThreadCount = threadCount,
                        ReadOps = readOps,
                        WriteOps = writeOps,
                        OtherOps = otherOps,
                        ReadBytes = readBytes,
                        WriteBytes = writeBytes,
                        OtherBytes = otherBytes
                    });

                    if (nextEntryOffset == 0) break;
                    offset += nextEntryOffset;
                }
            }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            }
            return result;
        }

        public static SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[] QueryProcessorPerformance(int logicalCount)
        {
            int structSize = Marshal.SizeOf<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>();
            int bufSize = structSize * logicalCount;
            IntPtr buf = Marshal.AllocHGlobal(bufSize);
            try
            {
                int status = NtQuerySystemInformation(SystemProcessorPerformanceInformation, buf, bufSize, out _);
                if (status != 0) return Array.Empty<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>();
                var arr = new SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[logicalCount];
                for (int i = 0; i < logicalCount; i++)
                {
                    arr[i] = Marshal.PtrToStructure<SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION>(IntPtr.Add(buf, i * structSize));
                }
                return arr;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }

        public static string? TryGetProcessImagePath(int pid)
        {
            if (pid <= 4) return null;
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int len = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref len) ? sb.ToString(0, len) : null;
            }
            finally
            {
                CloseHandle(h);
            }
        }

        public static string TryGetProcessArch(int pid)
        {
            if (pid <= 4) return "x64";
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "x64";
            try
            {
                if (IsWow64Process(h, out bool isWow64) && isWow64) return "x86";
                return "x64";
            }
            finally
            {
                CloseHandle(h);
            }
        }

        public static (bool ok, string error) SetEcoMode(int pid, bool enable)
        {
            IntPtr h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero)
            {
                return (false, $"无法打开进程句柄（错误码 {Marshal.GetLastWin32Error()}，可能需要管理员权限）");
            }
            try
            {
                var state = new PROCESS_POWER_THROTTLING_STATE
                {
                    Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                    ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                    StateMask = enable ? PROCESS_POWER_THROTTLING_EXECUTION_SPEED : 0
                };
                bool ok1 = SetProcessInformation(h, ProcessPowerThrottling, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
                bool ok2 = SetPriorityClass(h, enable ? IDLE_PRIORITY_CLASS : NORMAL_PRIORITY_CLASS);
                if (!ok1 && !ok2)
                {
                    return (false, $"设置效率模式失败（错误码 {Marshal.GetLastWin32Error()}）");
                }
                return (true, string.Empty);
            }
            finally
            {
                CloseHandle(h);
            }
        }

        public static (bool ok, string error) SetAffinityAndPriority(int pid, ulong? mask, uint? priorityClass)
        {
            IntPtr h = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero)
            {
                return (false, $"无法打开进程句柄（错误码 {Marshal.GetLastWin32Error()}）");
            }
            try
            {
                if (mask.HasValue && mask.Value != 0)
                {
                    if (!SetProcessAffinityMask(h, new UIntPtr(mask.Value)))
                    {
                        return (false, $"设置核心亲和力失败（错误码 {Marshal.GetLastWin32Error()}）");
                    }
                }
                if (priorityClass.HasValue)
                {
                    if (!SetPriorityClass(h, priorityClass.Value))
                    {
                        return (false, $"设置优先级失败（错误码 {Marshal.GetLastWin32Error()}）");
                    }
                }
                return (true, string.Empty);
            }
            finally
            {
                CloseHandle(h);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long create, out long exit, out long kernel, out long user);

        public static (bool ok, string error) SuspendOrResume(int pid, bool suspend, long expectedCreateTime = 0)
        {
            if (pid == Environment.ProcessId) return (false, "禁止挂起当前进程");
            IntPtr h = OpenProcess(PROCESS_SUSPEND_RESUME | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero)
            {
                return (false, $"无法获取进程挂起权限（错误码 {Marshal.GetLastWin32Error()}）");
            }
            try
            {
                if (expectedCreateTime > 0 && (!GetProcessTimes(h,out long born,out _,out _,out _) || born != expectedCreateTime)) return (false, "进程身份已变化，未执行");
                int nt = suspend ? NtSuspendProcess(h) : NtResumeProcess(h);
                if (nt < 0) return (false, $"操作失败（NTSTATUS=0x{nt:X8}）");
                return (true, string.Empty);
            }
            finally
            {
                CloseHandle(h);
            }
        }

        public static (bool ok, double? freed, string error) TrimWorkingSet(int pid)
        {
            double? before = null;
            try { using var p = Process.GetProcessById(pid); before = p.WorkingSet64 / 1048576.0; }
            catch { }
            IntPtr h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return (false, null, $"无法打开目标进程（错误码 {Marshal.GetLastWin32Error()}）");
            try
            {
                if (!EmptyWorkingSet(h)) return (false, null, $"整理失败（错误码 {Marshal.GetLastWin32Error()}）");
            }
            finally { CloseHandle(h); }
            if (!before.HasValue) return (true, null, string.Empty);
            try
            {
                using var p = Process.GetProcessById(pid);
                return (true, Math.Max(0, before.Value - p.WorkingSet64 / 1048576.0), string.Empty);
            }
            catch { return (true,null,string.Empty); }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint GetPriorityClass(IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetProcessAffinityMask(IntPtr hProcess, out UIntPtr lpProcessAffinityMask, out UIntPtr lpSystemAffinityMask);

        [StructLayout(LayoutKind.Sequential)]
        public struct PERFORMANCE_INFORMATION
        {
            public uint cb;
            public UIntPtr CommitTotal;
            public UIntPtr CommitLimit;
            public UIntPtr CommitPeak;
            public UIntPtr PhysicalTotal;
            public UIntPtr PhysicalAvailable;
            public UIntPtr SystemCache;
            public UIntPtr KernelTotal;
            public UIntPtr KernelPaged;
            public UIntPtr KernelNonpaged;
            public UIntPtr PageSize;
            public uint HandleCount;
            public uint ProcessCount;
            public uint ThreadCount;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, uint cb);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        public static (double commitUsedGb, double commitLimitGb, double cachedGb, double pagedPoolMb, double nonPagedPoolMb) GetPerformanceMemoryDetails()
        {
            uint size = (uint)Marshal.SizeOf<PERFORMANCE_INFORMATION>();
            if (!GetPerformanceInfo(out var pi, size)) return (0, 0, 0, 0, 0);
            double pageBytes = pi.PageSize.ToUInt64();
            double commitUsed = pi.CommitTotal.ToUInt64() * pageBytes / 1073741824.0;
            double commitLimit = pi.CommitLimit.ToUInt64() * pageBytes / 1073741824.0;
            double cached = pi.SystemCache.ToUInt64() * pageBytes / 1073741824.0;
            double pagedMb = pi.KernelPaged.ToUInt64() * pageBytes / 1048576.0;
            double nonPagedMb = pi.KernelNonpaged.ToUInt64() * pageBytes / 1048576.0;
            return (Math.Round(commitUsed, 1), Math.Round(commitLimit, 1), Math.Round(cached, 1), Math.Round(pagedMb, 0), Math.Round(nonPagedMb, 0));
        }

        public static bool TrySwitchToProcessWindow(int pid)
        {
            IntPtr found = IntPtr.Zero;
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.MainWindowHandle != IntPtr.Zero) found = p.MainWindowHandle;
            }
            catch { }

            if (found == IntPtr.Zero)
            {
                EnumWindows((hWnd, _) =>
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    GetWindowThreadProcessId(hWnd, out uint winPid);
                    if (winPid == (uint)pid)
                    {
                        found = hWnd;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (found == IntPtr.Zero) return false;
            if (IsIconic(found)) ShowWindow(found, 9 /* SW_RESTORE */);
            return SetForegroundWindow(found);
        }

        public static (double usedGb, double totalGb, double availGb, int percent) GetMemoryStatus()
        {
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (!GlobalMemoryStatusEx(ref mem)) return (0, 0, 0, 0);
            double total = mem.ullTotalPhys / 1073741824.0;
            double avail = mem.ullAvailPhys / 1073741824.0;
            return (Math.Max(0, total - avail), total, avail, (int)mem.dwMemoryLoad);
        }
    }
}
