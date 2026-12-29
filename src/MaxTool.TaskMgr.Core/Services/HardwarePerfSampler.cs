using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using MaxTool.TaskMgr.Core.Models;
using MaxTool.TaskMgr.Core.Native;

namespace MaxTool.TaskMgr.Core.Services
{
    public sealed class HardwarePerfSampler : IDisposable
    {
        private const string DisplayClassRegPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        private const string ComputeAcceleratorClassRegPath = @"SYSTEM\CurrentControlSet\Control\Class\{f01a9d53-3ff6-48d2-9f97-c8a7004be10c}";

        private static readonly string[] VirtualGpuKeywords =
        {
            "parsec", "virtual", "indirect", "spacedesk", "citrix", "vmware", "hyper-v",
            "basic display", "basic render", "rdp", "amyuni", "luminon", "mirage", "duet"
        };

        private readonly CpuTopologyInfo _topology;
        private volatile List<GpuAdapterInfo> _staticGpus = new List<GpuAdapterInfo>();
        private readonly ConcurrentDictionary<int, DiskStaticMeta> _diskMetaByIndex = new ConcurrentDictionary<int, DiskStaticMeta>();
        private readonly GpuPdhSampler _gpuSampler;
        private readonly DiskPdhSampler _diskSampler;
        private volatile HashSet<ulong> _physicalGpuLuids = new HashSet<ulong>();
        private long _lastGpuTopoCheckTickMs;
        private string _lastDxgiSignature = string.Empty;
        private bool _hasNpu;
        private string _npuName = "NPU";
        private string _npuDriverVersion = string.Empty;
        private string _npuDriverDate = string.Empty;
        private string _npuLocation = string.Empty;

        private volatile string _memType = string.Empty;
        private volatile string _memSpeedText = string.Empty;
        private volatile string _memSlotsText = string.Empty;
        private volatile string _memFormFactor = string.Empty;
        private double _memInstalledGb;

        private long _prevNetSent;
        private long _prevNetRecv;
        private long _prevNetTickMs;
        private long _lastNicMetaTickMs;
        private volatile string _activeNetName = "网络";
        private volatile string _activeNetDesc = string.Empty;
        private volatile string _activeNetConnType = string.Empty;
        private volatile string _activeNetIpv4 = string.Empty;
        private volatile string _activeNetIpv6 = string.Empty;
        private volatile string _activeNetSpeed = "--";
        private volatile bool _disposed;

        private sealed class DiskStaticMeta
        {
            public int Index;
            public string ModelName = string.Empty;
            public string MediaType = string.Empty;
            public double CapacityGb;
            public bool IsSystemDisk;
            public bool HasPageFile;
        }

        public CpuTopologyInfo Topology => _topology;
        public IReadOnlyList<GpuAdapterInfo> StaticGpus => _staticGpus;
        public GpuTelemetrySnapshot LatestGpuTelemetry => _gpuSampler.LatestSnapshot;

        public HardwarePerfSampler()
        {
            _topology = DetectCpuTopology();
            DetectStaticGpusAndNpu();
            _gpuSampler = new GpuPdhSampler();
            _diskSampler = new DiskPdhSampler();
            // 所有较慢的 WMI 静态元数据全部放到后台异步补齐，确保构造耗时 < 15ms，弹窗秒开
            _ = Task.Run(LoadSlowStaticMetadataAsync);
        }

        private void LoadSlowStaticMetadataAsync()
        {
            if (_disposed) return;
            try
            {
                using var s = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Processor");
                int sockets = 0;
                foreach (ManagementObject _ in s.Get()) sockets++;
                if (sockets > 0) _topology.SocketCount = sockets;
            }
            catch { }
            if (_disposed) return;
            DetectStaticMemoryInfo();
            if (_disposed) return;
            DetectStaticDiskMeta();
            if (_disposed) return;
            RefreshNicMetaCache(force: true);
            if (_disposed) return;
            SampleNetworkBaseline();
        }

        public void SetRefreshInterval(int refreshMs)
        {
            _gpuSampler.SetInterval(refreshMs);
            _diskSampler.SetInterval(refreshMs);
        }

        public bool WaitInitialGpuSample(int timeoutMs = 1200)
        {
            return _gpuSampler.WaitInitialSample(timeoutMs);
        }

        private static bool IsVirtualDisplayAdapter(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string lower = name.ToLowerInvariant();
            return VirtualGpuKeywords.Any(k => lower.Contains(k));
        }

        private static (string kind, bool isVirtual, int priority) ClassifyGpuKind(string name, uint vendorId)
        {
            if (IsVirtualDisplayAdapter(name))
            {
                return ("虚拟显示", true, 20);
            }

            string lower = name.ToLowerInvariant();
            bool isDiscrete = vendorId == 0x10DE
                || lower.Contains("nvidia")
                || lower.Contains("geforce")
                || lower.Contains("rtx")
                || lower.Contains("gtx")
                || lower.Contains("quadro")
                || lower.Contains("radeon rx")
                || lower.Contains("arc a")
                || lower.Contains("arc b");

            if (isDiscrete)
            {
                return ("独显", false, 0);
            }

            return ("核显", false, 5);
        }

        private static Dictionary<string, (double vramMb, string driverVer, string driverDate, string pciLoc)> ReadRegistryDisplayAdapters()
        {
            var map = new Dictionary<string, (double vramMb, string driverVer, string driverDate, string pciLoc)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var clsKey = Registry.LocalMachine.OpenSubKey(DisplayClassRegPath);
                if (clsKey == null) return map;

                foreach (string subName in clsKey.GetSubKeyNames())
                {
                    if (subName.Length != 4 || !char.IsDigit(subName[0])) continue;
                    using var sub = clsKey.OpenSubKey(subName);
                    if (sub == null) continue;

                    string desc = sub.GetValue("DriverDesc")?.ToString()?.Trim() ?? string.Empty;
                    if (string.IsNullOrEmpty(desc)) continue;

                    string ver = sub.GetValue("DriverVersion")?.ToString()?.Trim() ?? string.Empty;
                    string date = FormatRegDriverDate(sub.GetValue("DriverDate")?.ToString()?.Trim() ?? string.Empty);
                    string matchId = sub.GetValue("MatchingDeviceId")?.ToString()?.Trim() ?? string.Empty;
                    string pciLoc = LookupPciLocationFromRegistry(matchId);
                    ulong memBytes = 0;

                    object? qwObj = sub.GetValue("HardwareInformation.qwMemorySize");
                    if (qwObj is long qwLong && qwLong > 0) memBytes = (ulong)qwLong;
                    else if (qwObj is ulong qwUlong && qwUlong > 0) memBytes = qwUlong;
                    else if (qwObj is byte[] qwBytes && qwBytes.Length >= 8) memBytes = BitConverter.ToUInt64(qwBytes, 0);
                    else if (qwObj is int qwInt && qwInt > 0) memBytes = (ulong)qwInt;

                    if (memBytes == 0)
                    {
                        object? mObj = sub.GetValue("HardwareInformation.MemorySize");
                        if (mObj is int mInt && mInt > 0) memBytes = (ulong)(uint)mInt;
                        else if (mObj is long mLong && mLong > 0) memBytes = (ulong)mLong;
                        else if (mObj is byte[] mBytes && mBytes.Length >= 4) memBytes = BitConverter.ToUInt32(mBytes, 0);
                    }

                    double mb = Math.Round(memBytes / 1048576.0, 1);
                    if (!map.TryGetValue(desc, out var existing) || mb > existing.vramMb || string.IsNullOrEmpty(existing.driverVer))
                    {
                        map[desc] = (
                            Math.Max(mb, existing.vramMb),
                            !string.IsNullOrEmpty(ver) ? ver : existing.driverVer,
                            !string.IsNullOrEmpty(date) ? date : existing.driverDate,
                            !string.IsNullOrEmpty(pciLoc) ? pciLoc : existing.pciLoc);
                    }
                }
            }
            catch { }
            return map;
        }

        private static string LookupPciLocationFromRegistry(string matchingDeviceId)
        {
            if (string.IsNullOrWhiteSpace(matchingDeviceId) || !matchingDeviceId.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            try
            {
                string devPart = matchingDeviceId.Substring(4).ToUpperInvariant();
                using var pciKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\PCI");
                if (pciKey == null) return string.Empty;
                foreach (string devName in pciKey.GetSubKeyNames())
                {
                    if (!devName.StartsWith(devPart, StringComparison.OrdinalIgnoreCase) && !devPart.StartsWith(devName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    using var devSub = pciKey.OpenSubKey(devName);
                    if (devSub == null) continue;
                    foreach (string instName in devSub.GetSubKeyNames())
                    {
                        using var instSub = devSub.OpenSubKey(instName);
                        string? locRaw = instSub?.GetValue("LocationInformation")?.ToString();
                        if (!string.IsNullOrWhiteSpace(locRaw))
                        {
                            int idx = locRaw.IndexOf("PCI bus", StringComparison.OrdinalIgnoreCase);
                            if (idx >= 0) locRaw = locRaw.Substring(idx);
                            int paren = locRaw.IndexOf(')');
                            if (paren >= 0) locRaw = locRaw.Substring(0, paren);
                            return FormatPciLocation(locRaw);
                        }
                    }
                }
            }
            catch { }
            return string.Empty;
        }

        private static string FormatRegDriverDate(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            var parts = raw.Split('-');
            if (parts.Length == 3 && parts[2].Length == 4)
            {
                return $"{parts[2]}/{parts[0].TrimStart('0')}/{parts[1].TrimStart('0')}";
            }
            return raw;
        }

        private static string FormatWmiDriverDate(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            if (raw.Length >= 8 && int.TryParse(raw.Substring(0, 4), out int y) && int.TryParse(raw.Substring(4, 2), out int m) && int.TryParse(raw.Substring(6, 2), out int d))
            {
                return $"{y}/{m}/{d}";
            }
            return raw;
        }

        private static string FormatPciLocation(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            return raw
                .Replace("PCI bus ", "PCI 总线 ", StringComparison.OrdinalIgnoreCase)
                .Replace(", device ", "、设备 ", StringComparison.OrdinalIgnoreCase)
                .Replace(", function ", "、功能 ", StringComparison.OrdinalIgnoreCase)
                .Trim();
        }

        private void DetectStaticMemoryInfo()
        {
            try
            {
                ulong totalBytes = 0;
                int usedSlots = 0;
                int speed = 0;
                int memType = 0;
                int formFactor = 0;
                using (var s = new ManagementObjectSearcher("SELECT Capacity, ConfiguredClockSpeed, Speed, SMBIOSMemoryType, FormFactor FROM Win32_PhysicalMemory"))
                {
                    foreach (ManagementObject obj in s.Get())
                    {
                        usedSlots++;
                        if (obj["Capacity"] != null && ulong.TryParse(obj["Capacity"].ToString(), out ulong cap)) totalBytes += cap;
                        int cfgSpd = obj["ConfiguredClockSpeed"] != null ? Convert.ToInt32(obj["ConfiguredClockSpeed"]) : 0;
                        int spd = obj["Speed"] != null ? Convert.ToInt32(obj["Speed"]) : 0;
                        if (speed == 0) speed = cfgSpd > 0 ? cfgSpd : spd;
                        if (memType == 0 && obj["SMBIOSMemoryType"] != null) memType = Convert.ToInt32(obj["SMBIOSMemoryType"]);
                        if (formFactor == 0 && obj["FormFactor"] != null) formFactor = Convert.ToInt32(obj["FormFactor"]);
                    }
                }
                int totalSlots = usedSlots;
                using (var sArr = new ManagementObjectSearcher("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray"))
                {
                    int sum = 0;
                    foreach (ManagementObject obj in sArr.Get())
                    {
                        if (obj["MemoryDevices"] != null) sum += Convert.ToInt32(obj["MemoryDevices"]);
                    }
                    if (sum >= usedSlots && sum > 0) totalSlots = sum;
                }
                if (totalBytes > 0) _memInstalledGb = Math.Round(totalBytes / 1073741824.0, 1);
                if (speed > 0) _memSpeedText = $"{speed} MT/秒";
                if (totalSlots > 0) _memSlotsText = $"{usedSlots}/{totalSlots}";
                _memType = memType switch
                {
                    35 => "LPDDR5",
                    34 => "DDR5",
                    30 => "LPDDR4",
                    26 => "DDR4",
                    24 => "DDR3",
                    29 => "LPDDR3",
                    _ => string.Empty
                };
                _memFormFactor = formFactor switch
                {
                    8 => "DIMM",
                    12 => "SODIMM",
                    _ => "其他"
                };
            }
            catch { }
        }

        private void DetectStaticDiskMeta()
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            bool hasPageFile = false;
            try { hasPageFile = File.Exists(Path.Combine(sysRoot, "pagefile.sys")); } catch { }

            try
            {
                using var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, FriendlyName, MediaType, BusType, Size FROM MSFT_PhysicalDisk");
                foreach (ManagementObject obj in s.Get())
                {
                    if (!int.TryParse(obj["DeviceId"]?.ToString(), out int idx)) continue;
                    string model = obj["FriendlyName"]?.ToString()?.Trim() ?? string.Empty;
                    int mediaType = obj["MediaType"] != null ? Convert.ToInt32(obj["MediaType"]) : 0;
                    int busType = obj["BusType"] != null ? Convert.ToInt32(obj["BusType"]) : 0;
                    double capGb = 0;
                    if (obj["Size"] != null && ulong.TryParse(obj["Size"].ToString(), out ulong sz)) capGb = Math.Round(sz / 1073741824.0, 1);
                    string mediaLabel = mediaType switch
                    {
                        4 => busType == 17 ? "SSD (NVMe)" : "SSD",
                        3 => "HDD",
                        5 => "SCM",
                        _ => busType == 17 ? "NVMe" : "磁盘"
                    };
                    _diskMetaByIndex[idx] = new DiskStaticMeta
                    {
                        Index = idx,
                        ModelName = model,
                        MediaType = mediaLabel,
                        CapacityGb = capGb,
                        IsSystemDisk = idx == 0,
                        HasPageFile = idx == 0 && hasPageFile
                    };
                }
            }
            catch { }

            if (_diskMetaByIndex.Count == 0)
            {
                try
                {
                    using var s = new ManagementObjectSearcher("SELECT Index, Model, Size, InterfaceType FROM Win32_DiskDrive");
                    foreach (ManagementObject obj in s.Get())
                    {
                        if (!int.TryParse(obj["Index"]?.ToString(), out int idx)) continue;
                        string model = obj["Model"]?.ToString()?.Trim() ?? string.Empty;
                        string iface = obj["InterfaceType"]?.ToString()?.Trim() ?? string.Empty;
                        double capGb = 0;
                        if (obj["Size"] != null && ulong.TryParse(obj["Size"].ToString(), out ulong sz)) capGb = Math.Round(sz / 1073741824.0, 1);
                        _diskMetaByIndex[idx] = new DiskStaticMeta
                        {
                            Index = idx,
                            ModelName = model,
                            MediaType = iface,
                            CapacityGb = capGb,
                            IsSystemDisk = idx == 0,
                            HasPageFile = idx == 0 && hasPageFile
                        };
                    }
                }
                catch { }
            }
        }

        private void DetectStaticGpusAndNpu()
        {
            var (gpus, physLuids, sig) = BuildGpuListFromDxgi();
            _staticGpus = gpus;
            _physicalGpuLuids = physLuids;
            _lastDxgiSignature = sig;
            _lastGpuTopoCheckTickMs = Environment.TickCount64;
            DetectNpuFromRegistryFast();
        }

        private void RefreshGpusIfTopologyChanged()
        {
            long now = Environment.TickCount64;
            if (now - _lastGpuTopoCheckTickMs < 4000) return;
            _lastGpuTopoCheckTickMs = now;
            try
            {
                var sigParts = new List<string>(4);
                foreach (var dx in Win32Native.QueryDxgiAdapters())
                {
                    if (dx.IsSoftware) continue;
                    sigParts.Add($"{dx.VendorId:X}:{dx.DeviceId:X}:{dx.LuidKey:X}");
                }
                sigParts.Sort(StringComparer.Ordinal);
                string curSig = string.Join("|", sigParts);
                if (!string.Equals(curSig, _lastDxgiSignature, StringComparison.Ordinal))
                {
                    var (gpus, physLuids, newSig) = BuildGpuListFromDxgi();
                    _staticGpus = gpus;
                    _physicalGpuLuids = physLuids;
                    _lastDxgiSignature = newSig;
                    _gpuSampler.RequestReinit();
                }
            }
            catch { }
        }

        private static Dictionary<(uint VendorId, uint DeviceId), int> ReadPhysicalPciAdapterCounts()
        {
            var counts = new Dictionary<(uint VendorId, uint DeviceId), int>();
            try
            {
                using var clsKey = Registry.LocalMachine.OpenSubKey(DisplayClassRegPath);
                if (clsKey == null) return counts;

                foreach (string subName in clsKey.GetSubKeyNames())
                {
                    if (subName.Length != 4 || !char.IsDigit(subName[0])) continue;
                    using var sub = clsKey.OpenSubKey(subName);
                    if (sub == null) continue;

                    string matchId = sub.GetValue("MatchingDeviceId")?.ToString()?.Trim() ?? string.Empty;
                    if (!matchId.StartsWith(@"PCI\VEN_", StringComparison.OrdinalIgnoreCase)) continue;
                    int devIdx = matchId.IndexOf("&DEV_", StringComparison.OrdinalIgnoreCase);
                    if (devIdx < 0 || matchId.Length < devIdx + 9) continue;
                    string venHex = matchId.Substring(8, 4);
                    string devHex = matchId.Substring(devIdx + 5, 4);
                    if (uint.TryParse(venHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint ven)
                        && uint.TryParse(devHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint dev))
                    {
                        var key = (ven, dev);
                        counts[key] = counts.TryGetValue(key, out int c) ? (c + 1) : 1;
                    }
                }
            }
            catch { }
            return counts;
        }

        private (List<GpuAdapterInfo> gpus, HashSet<ulong> physLuids, string signature) BuildGpuListFromDxgi()
        {
            var regMap = ReadRegistryDisplayAdapters();
            var pciCounts = ReadPhysicalPciAdapterCounts();
            var candidates = new List<(GpuAdapterInfo gpu, int priority, uint vendorId, uint deviceId)>();
            var virtualFallback = new List<(GpuAdapterInfo gpu, int priority, uint vendorId, uint deviceId)>();
            var physLuids = new HashSet<ulong>();
            var sigParts = new List<string>(4);

            // 1. 纯原生 DXGI 1.1 + 注册表快读（零 WMI，耗时 < 5ms）；过滤 Parsec 等虚拟显示器及间接显示驱动克隆的核显影子卡
            foreach (var dx in Win32Native.QueryDxgiAdapters())
            {
                if (dx.IsSoftware) continue;
                sigParts.Add($"{dx.VendorId:X}:{dx.DeviceId:X}:{dx.LuidKey:X}");

                var (kind, isVirt, prio) = ClassifyGpuKind(dx.Name, dx.VendorId);
                var targetList = isVirt ? virtualFallback : candidates;

                // Physical boards of the same model remain distinct only when registry reports >=2 physical PCI instances.
                // Virtual display drivers (Parsec/GameViewer) can spawn extra LUIDs cloning the iGPU (same VID+DID).
                bool singlePhysicalBoard = kind == "核显"
                    || (pciCounts.TryGetValue((dx.VendorId, dx.DeviceId), out int physCnt) && physCnt <= 1);
                int dupIdx = targetList.FindIndex(c => isVirt
                    ? c.vendorId == dx.VendorId && c.deviceId == dx.DeviceId &&
                      string.Equals(NormalizeGpuName(c.gpu.Name), NormalizeGpuName(dx.Name), StringComparison.OrdinalIgnoreCase)
                    : ((dx.LuidKey != 0 && c.gpu.LuidKey == dx.LuidKey)
                        || (singlePhysicalBoard && c.vendorId == dx.VendorId && c.deviceId == dx.DeviceId)));
                if (dupIdx >= 0)
                {
                    if (dx.LuidKey != 0 && dx.LuidKey != targetList[dupIdx].gpu.LuidKey && !targetList[dupIdx].gpu.ExtraLuidKeys.Contains(dx.LuidKey))
                    {
                        targetList[dupIdx].gpu.ExtraLuidKeys.Add(dx.LuidKey);
                        if (!isVirt) physLuids.Add(dx.LuidKey);
                    }
                    continue;
                }

                double dedMb = Math.Round(dx.DedicatedVramBytes / 1048576.0, 1);
                double sharedMb = Math.Round(dx.SharedMemoryBytes / 1048576.0, 1);
                string drvVer = string.Empty;
                string drvDate = string.Empty;
                string pciLoc = string.Empty;

                if (TryMatchAdapterMeta(dx.Name, regMap, out var regMeta))
                {
                    if (!isVirt && regMeta.vramMb > dedMb) dedMb = regMeta.vramMb;
                    drvVer = regMeta.driverVer;
                    drvDate = regMeta.driverDate;
                    pciLoc = regMeta.pciLoc;
                }

                if (!isVirt && dx.LuidKey != 0) physLuids.Add(dx.LuidKey);
                targetList.Add((new GpuAdapterInfo
                {
                    Name = dx.Name,
                    Kind = kind,
                    DedicatedTotalMb = Math.Round(dedMb),
                    SharedTotalMb = Math.Round(sharedMb),
                    DriverVersion = drvVer,
                    DriverDate = drvDate,
                    PciLocation = pciLoc,
                    VendorId = dx.VendorId,
                    LuidKey = dx.LuidKey,
                    IsVirtual = isVirt
                }, prio, dx.VendorId, dx.DeviceId));
            }

            var resultGpus = new List<GpuAdapterInfo>();
            var finalList = candidates.Count > 0 ? candidates : virtualFallback;
            ulong[] nvidiaLuids = candidates.Where(x => x.vendorId == 0x10DE).Select(x => x.gpu.LuidKey).ToArray();
            if (nvidiaLuids.Any(x => x == 0) || nvidiaLuids.Distinct().Count() != nvidiaLuids.Length)
                nvidiaLuids = Array.Empty<ulong>(); // no inferred mapping for ambiguous/unknown physical topology
            int idx = 0;
            foreach (var item in finalList.OrderBy(c => c.priority).ThenByDescending(c => c.gpu.DedicatedTotalMb))
            {
                item.gpu.Index = idx++;
                if (item.vendorId == 0x10DE && !item.gpu.IsVirtual) item.gpu.NvidiaPhysicalLuids = nvidiaLuids;
                resultGpus.Add(item.gpu);
            }

            if (resultGpus.Count == 0)
            {
                resultGpus.Add(new GpuAdapterInfo { Index = 0, Name = "默认显示适配器", Kind = "GPU" });
            }

            sigParts.Sort(StringComparer.Ordinal);
            return (resultGpus, physLuids, string.Join("|", sigParts));
        }

        private void DetectNpuFromRegistryFast()
        {
            // 纯注册表快读 ComputeAccelerator 设备类（< 1ms，零 WMI，绝不误匹配 Microsoft Input Configuration Device）
            try
            {
                using var clsKey = Registry.LocalMachine.OpenSubKey(ComputeAcceleratorClassRegPath);
                if (clsKey == null) return;
                foreach (string subName in clsKey.GetSubKeyNames())
                {
                    if (subName.Length != 4 || !char.IsDigit(subName[0])) continue;
                    using var sub = clsKey.OpenSubKey(subName);
                    if (sub == null) continue;
                    string desc = sub.GetValue("DriverDesc")?.ToString()?.Trim() ?? string.Empty;
                    if (string.IsNullOrEmpty(desc)) continue;
                    _hasNpu = true;
                    _npuName = desc;
                    _npuDriverVersion = sub.GetValue("DriverVersion")?.ToString()?.Trim() ?? string.Empty;
                    _npuDriverDate = FormatRegDriverDate(sub.GetValue("DriverDate")?.ToString()?.Trim() ?? string.Empty);
                    string matchId = sub.GetValue("MatchingDeviceId")?.ToString()?.Trim() ?? string.Empty;
                    _npuLocation = LookupPciLocationFromRegistry(matchId);
                    break;
                }
            }
            catch { }
        }

        private static string NormalizeGpuName(string name)
        {
            return (name ?? string.Empty)
                .Replace("(TM)", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("(R)", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Trim();
        }

        private static bool NamesMatch(string a, string b)
        {
            string na = NormalizeGpuName(a);
            string nb = NormalizeGpuName(b);
            if (string.IsNullOrEmpty(na) || string.IsNullOrEmpty(nb)) return false;
            return string.Equals(na, nb, StringComparison.OrdinalIgnoreCase)
                || na.Contains(nb, StringComparison.OrdinalIgnoreCase)
                || nb.Contains(na, StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryMatchAdapterMeta(
            string name,
            Dictionary<string, (double vramMb, string driverVer, string driverDate, string pciLoc)> regMap,
            out (double vramMb, string driverVer, string driverDate, string pciLoc) meta)
        {
            if (regMap.TryGetValue(name, out meta)) return true;
            foreach (var kv in regMap)
            {
                if (NamesMatch(name, kv.Key))
                {
                    meta = kv.Value;
                    return true;
                }
            }
            meta = default;
            return false;
        }

        private static CpuTopologyInfo DetectCpuTopology()
        {
            var info = new CpuTopologyInfo
            {
                LogicalProcessors = Environment.ProcessorCount,
                PhysicalCores = Math.Max(1, Environment.ProcessorCount / 2),
                VirtualizationEnabled = Win32Native.IsVirtualizationEnabled()
            };

            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                if (key != null)
                {
                    info.ModelName = key.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? info.ModelName;
                    if (key.GetValue("~MHz") is int mhz && mhz > 0)
                    {
                        int snappedMhz = (int)(Math.Round(mhz / 50.0) * 50);
                        info.BaseSpeedGhz = Math.Round(snappedMhz / 1000.0, 2);
                    }
                }
            }
            catch { }

            // 识别物理核心数与效率等级（区分大小核）
            var effClasses = new HashSet<byte>();
            int coreCount = 0;
            var coreBuf = QueryLogicalInfoBuffer(Win32Native.RelationProcessorCore, out int coreLen);
            if (coreBuf != IntPtr.Zero)
            {
                try
                {
                    int off = 0;
                    while (off + 8 <= coreLen)
                    {
                        int rel = Marshal.ReadInt32(coreBuf, off);
                        int size = Marshal.ReadInt32(coreBuf, off + 4);
                        if (size <= 0 || off + size > coreLen) break;
                        if (rel == Win32Native.RelationProcessorCore)
                        {
                            coreCount++;
                            byte eff = Marshal.ReadByte(coreBuf, off + 9);
                            effClasses.Add(eff);
                        }
                        off += size;
                    }
                }
                finally { Marshal.FreeHGlobal(coreBuf); }
            }
            if (coreCount > 0) info.PhysicalCores = coreCount;
            info.IsHybrid = effClasses.Count > 1;

            // 识别 L1 / L2 / L3 缓存与双 CCD（按 L3 缓存共享组划分）
            // Windows x64 SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX (RelationCache):
            //   +0 Relationship(4), +4 Size(4),
            //   +8 Level(1), +9 Associativity(1), +10 LineSize(2), +12 CacheSize(4),
            //   +16 Type(4), +20 Reserved[18](18), +38 GroupCount(2), +40 GroupMask.Mask(8)
            long l1Bytes = 0, l2Bytes = 0, l3Bytes = 0;
            var l3Masks = new List<ulong>();
            int maskEndNeeded = 40 + IntPtr.Size;
            var cacheBuf = QueryLogicalInfoBuffer(Win32Native.RelationCache, out int cacheLen);
            if (cacheBuf != IntPtr.Zero)
            {
                try
                {
                    int off = 0;
                    while (off + 8 <= cacheLen)
                    {
                        int rel = Marshal.ReadInt32(cacheBuf, off);
                        int size = Marshal.ReadInt32(cacheBuf, off + 4);
                        if (size <= 0 || off + size > cacheLen) break;
                        if (rel == Win32Native.RelationCache && size >= maskEndNeeded)
                        {
                            byte level = Marshal.ReadByte(cacheBuf, off + 8);
                            int cacheSize = Marshal.ReadInt32(cacheBuf, off + 12);
                            ulong mask = IntPtr.Size == 8
                                ? (ulong)Marshal.ReadInt64(cacheBuf, off + 40)
                                : (uint)Marshal.ReadInt32(cacheBuf, off + 40);

                            if (level == 1) l1Bytes += cacheSize;
                            else if (level == 2) l2Bytes += cacheSize;
                            else if (level == 3)
                            {
                                l3Bytes += cacheSize;
                                if (mask != 0 && !l3Masks.Contains(mask))
                                {
                                    l3Masks.Add(mask);
                                }
                            }
                        }
                        off += size;
                    }
                }
                finally { Marshal.FreeHGlobal(cacheBuf); }
            }

            info.L1CacheMb = Math.Round(l1Bytes / 1048576.0, 1);
            info.L2CacheMb = Math.Round(l2Bytes / 1048576.0, 1);
            info.L3CacheMb = Math.Round(l3Bytes / 1048576.0, 1);

            if (l3Masks.Count >= 2)
            {
                // 按最低有效线程位升序排列，保证 CCD0 = 0..15，CCD1 = 16..31
                l3Masks.Sort((a, b) => BitOperations.TrailingZeroCount(a).CompareTo(BitOperations.TrailingZeroCount(b)));
                info.ClusterCount = l3Masks.Count;
                for (int i = 0; i < l3Masks.Count; i++)
                {
                    ulong mask = l3Masks[i];
                    var indices = new List<int>();
                    for (int bit = 0; bit < Math.Min(64, info.LogicalProcessors); bit++)
                    {
                        if ((mask & (1UL << bit)) != 0) indices.Add(bit);
                    }
                    info.Clusters.Add(new CpuClusterInfo
                    {
                        Index = i,
                        Label = info.IsHybrid ? (i == 0 ? "大核簇" : "小核簇") : $"CCD{i}",
                        AffinityMask = mask,
                        LogicalIndices = indices
                    });
                }
            }
            else
            {
                ulong allMask = info.LogicalProcessors >= 64 ? ulong.MaxValue : ((1UL << info.LogicalProcessors) - 1UL);
                info.ClusterCount = 1;
                info.Clusters.Add(new CpuClusterInfo
                {
                    Index = 0,
                    Label = "CCD0",
                    AffinityMask = allMask,
                    LogicalIndices = Enumerable.Range(0, info.LogicalProcessors).ToList()
                });
            }

            return info;
        }

        private static IntPtr QueryLogicalInfoBuffer(int relationship, out int len)
        {
            len = 0;
            Win32Native.GetLogicalProcessorInformationEx(relationship, IntPtr.Zero, ref len);
            if (len <= 0) return IntPtr.Zero;
            IntPtr buf = Marshal.AllocHGlobal(len);
            if (!Win32Native.GetLogicalProcessorInformationEx(relationship, buf, ref len))
            {
                Marshal.FreeHGlobal(buf);
                len = 0;
                return IntPtr.Zero;
            }
            return buf;
        }

        private void SampleNetworkBaseline()
        {
            try
            {
                var nic = PickPrimaryNic();
                if (nic == null) return;
                var stats = nic.GetIPv4Statistics();
                _prevNetSent = stats.BytesSent;
                _prevNetRecv = stats.BytesReceived;
                _prevNetTickMs = Environment.TickCount64;
                _activeNetName = nic.Name;
                _activeNetSpeed = nic.Speed > 0 ? $"{nic.Speed / 1_000_000.0:0.#} Mbps" : "--";
            }
            catch { }
        }

        private static NetworkInterface? PickPrimaryNic()
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                            && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .OrderByDescending(n => n.GetIPv4Statistics().BytesReceived + n.GetIPv4Statistics().BytesSent)
                .FirstOrDefault();
        }

        private void RefreshNicMetaCache(bool force = false)
        {
            long now = Environment.TickCount64;
            if (!force && (now - _lastNicMetaTickMs) < 10_000) return;
            _lastNicMetaTickMs = now;
            try
            {
                var nic = PickPrimaryNic();
                if (nic == null) return;
                _activeNetName = nic.Name;
                _activeNetDesc = nic.Description;
                _activeNetConnType = nic.NetworkInterfaceType switch
                {
                    NetworkInterfaceType.Wireless80211 => "Wi-Fi",
                    NetworkInterfaceType.Ethernet => "以太网",
                    NetworkInterfaceType.GigabitEthernet => "以太网",
                    _ => nic.NetworkInterfaceType.ToString()
                };
                _activeNetSpeed = nic.Speed >= 1_000_000_000 ? $"{nic.Speed / 1_000_000_000.0:0.#} Gbps" : (nic.Speed > 0 ? $"{nic.Speed / 1_000_000.0:0.#} Mbps" : "--");
                string ipv4 = string.Empty;
                string ipv6 = string.Empty;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && string.IsNullOrEmpty(ipv4))
                        ipv4 = ua.Address.ToString();
                    else if (ua.Address.AddressFamily == AddressFamily.InterNetworkV6 && !ua.Address.IsIPv6LinkLocal && string.IsNullOrEmpty(ipv6))
                        ipv6 = ua.Address.ToString();
                }
                _activeNetIpv4 = ipv4;
                _activeNetIpv6 = ipv6;
            }
            catch { }
        }

        public HardwareSnapshotDto Sample(int procCount, int threadCount, int handleCount, ITaskMgrHostBridge? bridge)
        {
            var snap = new HardwareSnapshotDto
            {
                CpuTopology = _topology,
                TotalProcessCount = procCount,
                TotalThreadCount = threadCount,
                TotalHandleCount = handleCount,
                HasNpu = _hasNpu,
                NpuName = _npuName,
                NpuDriverVersion = _npuDriverVersion,
                NpuDriverDate = _npuDriverDate,
                NpuLocation = _npuLocation,
                UptimeText = FormatUptime(TimeSpan.FromMilliseconds(Win32Native.GetTickCount64()))
            };

            // 统一 CPU 采样（与主程序共用 SharedCpuPerfSampler，避免差值互相干扰）
            var (cpuTotal, corePcts) = bridge?.TryReadSharedCpuSample() ?? SharedCpuPerfSampler.Shared.Sample();
            snap.CpuTotalPercent = cpuTotal;
            snap.CorePercents = corePcts;

            // 内存
            var (usedGb, totalGb, availGb, memPct) = Win32Native.GetMemoryStatus();
            snap.MemoryUsedGb = Math.Round(usedGb, 1);
            snap.MemoryTotalGb = Math.Round(totalGb, 1);
            snap.MemoryAvailableGb = Math.Round(availGb, 1);
            snap.MemoryPercent = memPct;
            snap.MemoryInstalledGb = _memInstalledGb > 0 ? _memInstalledGb : Math.Round(totalGb, 1);
            snap.MemoryHardwareReservedGb = Math.Max(0, Math.Round(snap.MemoryInstalledGb - snap.MemoryTotalGb, 1));
            snap.MemoryType = _memType;
            snap.MemorySpeedText = _memSpeedText;
            snap.MemorySlotsText = _memSlotsText;
            snap.MemoryFormFactor = _memFormFactor;
            var (commitUsed, commitLimit, cachedGb, pagedMb, nonPagedMb) = Win32Native.GetPerformanceMemoryDetails();
            snap.MemoryCommittedGb = commitUsed;
            snap.MemoryCommitLimitGb = commitLimit;
            snap.MemoryCachedGb = cachedGb;
            snap.MemoryPagedPoolMb = pagedMb;
            snap.MemoryNonPagedPoolMb = nonPagedMb;

            // 磁盘（原生 PDH 零托管 PerformanceCounter）
            var diskSnap = _diskSampler.LatestSnapshot;
            snap.DiskSampleValid = diskSnap.SampleTickMs > 0;
            snap.DiskActivePercent = diskSnap.TotalActivePercent;
            snap.DiskReadMbPerSec = diskSnap.TotalReadMbPerSec;
            snap.DiskWriteMbPerSec = diskSnap.TotalWriteMbPerSec;
            snap.DiskAvgResponseMs = diskSnap.TotalAvgResponseMs;
            foreach (var kv in diskSnap.ByInstance.OrderBy(p =>
            {
                int sp = p.Key.IndexOf(' ');
                string numStr = sp > 0 ? p.Key.Substring(0, sp) : p.Key;
                return int.TryParse(numStr, out int parsed) ? parsed : 999;
            }).Take(8))
            {
                string inst = kv.Key;
                int sp = inst.IndexOf(' ');
                int dIdx = sp > 0 && int.TryParse(inst.Substring(0, sp), out int parsed) ? parsed : snap.Disks.Count;
                string drives = sp > 0 ? inst.Substring(sp + 1).Trim() : string.Empty;
                string lbl = string.IsNullOrEmpty(drives) ? $"磁盘 {dIdx}" : $"磁盘 {dIdx} ({drives})";
                _diskMetaByIndex.TryGetValue(dIdx, out var meta);
                snap.Disks.Add(new DiskPerfInfo
                {
                    Index = dIdx,
                    InstanceName = inst,
                    Label = lbl,
                    ActivePercent = kv.Value.ActivePercent,
                    ReadMbPerSec = kv.Value.ReadMbPerSec,
                    WriteMbPerSec = kv.Value.WriteMbPerSec,
                    AvgResponseMs = kv.Value.AvgResponseMs,
                    ModelName = meta?.ModelName ?? string.Empty,
                    MediaType = meta?.MediaType ?? string.Empty,
                    CapacityGb = meta?.CapacityGb ?? 0,
                    IsSystemDisk = meta?.IsSystemDisk ?? false,
                    HasPageFile = meta?.HasPageFile ?? false
                });
            }

            // 网络（优先复用宿主 NetworkSpeedSampler，避免每秒重复枚举网卡）
            RefreshNicMetaCache();
            var sharedNet = bridge?.TryReadSharedNetSpeed();
            if (sharedNet.HasValue)
            {
                snap.NetSendMbps = Math.Round(Math.Max(0, sharedNet.Value.SendMbps), 3);
                snap.NetRecvMbps = Math.Round(Math.Max(0, sharedNet.Value.RecvMbps), 3);
            }
            else
            {
                try
                {
                    var nic = PickPrimaryNic();
                    if (nic != null)
                    {
                        var stats = nic.GetIPv4Statistics();
                        long now = Environment.TickCount64;
                        double dtSec = Math.Max(0.2, (now - _prevNetTickMs) / 1000.0);
                        if (now > _prevNetTickMs && _prevNetTickMs > 0)
                        {
                            snap.NetSendMbps = Math.Round(Math.Max(0, (stats.BytesSent - _prevNetSent) * 8.0 / 1_000_000.0 / dtSec), 3);
                            snap.NetRecvMbps = Math.Round(Math.Max(0, (stats.BytesReceived - _prevNetRecv) * 8.0 / 1_000_000.0 / dtSec), 3);
                        }
                        _prevNetSent = stats.BytesSent;
                        _prevNetRecv = stats.BytesReceived;
                        _prevNetTickMs = now;
                    }
                }
                catch { }
            }
            snap.NetAdapterName = _activeNetName;
            snap.NetDescription = _activeNetDesc;
            snap.NetConnectionType = _activeNetConnType;
            snap.NetIpv4 = _activeNetIpv4;
            snap.NetIpv6 = _activeNetIpv6;
            snap.NetLinkSpeed = _activeNetSpeed;

            // GPU（每 4s 轻查 DXGI 拓扑热插拔，O(1) 读取后台 PDH 异步快照，并支持 MaxTool 宿主桥接叠加双卡实时温度/功耗/频率）
            RefreshGpusIfTopologyChanged();
            var gpuList = _staticGpus;
            var gpuTelemetry = _gpuSampler.LatestSnapshot;
            foreach (var g in gpuList)
            {
                double util = 0, e3d = 0, ecopy = 0, edec = 0, eenc = 0, dedUsed = 0, shUsed = 0;
                bool hasSample = gpuTelemetry.SampleTickMs > 0 && (gpuTelemetry.ByLuid.ContainsKey(g.LuidKey) || g.ExtraLuidKeys.Any(luid => gpuTelemetry.ByLuid.ContainsKey(luid)));
                if (g.LuidKey != 0 && gpuTelemetry.ByLuid.TryGetValue(g.LuidKey, out var gm))
                {
                    util = gm.UtilizationPercent;
                    e3d = gm.Engine3d;
                    ecopy = gm.EngineCopy;
                    edec = gm.EngineVideoDecode;
                    eenc = gm.EngineVideoEncode;
                    dedUsed = gm.DedicatedUsedMb;
                    shUsed = gm.SharedUsedMb;
                }
                foreach (ulong extraLuid in g.ExtraLuidKeys)
                {
                    if (gpuTelemetry.ByLuid.TryGetValue(extraLuid, out var egm))
                    {
                        util = Math.Max(util, egm.UtilizationPercent);
                        e3d = Math.Max(e3d, egm.Engine3d);
                        ecopy = Math.Max(ecopy, egm.EngineCopy);
                        edec = Math.Max(edec, egm.EngineVideoDecode);
                        eenc = Math.Max(eenc, egm.EngineVideoEncode);
                        dedUsed += egm.DedicatedUsedMb;
                        shUsed += egm.SharedUsedMb;
                    }
                }

                var copy = new GpuAdapterInfo
                {
                    Index = g.Index,
                    Name = g.Name,
                    Kind = g.Kind,
                    SampleValid = hasSample,
                    UtilizationPercent = Math.Round(Math.Clamp(util, 0, 100), 1),
                    Engine3dPercent = Math.Round(Math.Clamp(e3d, 0, 100), 1),
                    EngineCopyPercent = Math.Round(Math.Clamp(ecopy, 0, 100), 1),
                    EngineVideoDecodePercent = Math.Round(Math.Clamp(edec, 0, 100), 1),
                    EngineVideoEncodePercent = Math.Round(Math.Clamp(eenc, 0, 100), 1),
                    DedicatedTotalMb = g.DedicatedTotalMb,
                    DedicatedUsedMb = g.DedicatedTotalMb > 0 ? Math.Min(g.DedicatedTotalMb, dedUsed) : dedUsed,
                    SharedTotalMb = g.SharedTotalMb,
                    SharedUsedMb = g.SharedTotalMb > 0 ? Math.Min(g.SharedTotalMb, shUsed) : shUsed,
                    DriverVersion = g.DriverVersion,
                    DriverDate = g.DriverDate,
                    PciLocation = g.PciLocation,
                    VendorId = g.VendorId,
                    NvidiaPhysicalLuids = g.NvidiaPhysicalLuids,
                    LuidKey = g.LuidKey,
                    ExtraLuidKeys = g.ExtraLuidKeys,
                    IsVirtual = g.IsVirtual
                };
                if (bridge != null)
                {
                    bridge.EnrichGpuTelemetry(copy);
                }
                snap.Gpus.Add(copy);
            }

            if (_hasNpu)
            {
                double maxSharedMb = _staticGpus.Count > 0 ? _staticGpus.Max(x => x.SharedTotalMb) : 0;
                snap.NpuSharedTotalGb = Math.Round(maxSharedMb / 1024.0, 1);
                foreach (var kv in gpuTelemetry.ByLuid)
                {
                    if (_physicalGpuLuids.Contains(kv.Key)) continue;
                    if (kv.Value.DedicatedUsedMb > 0) continue;
                    if (kv.Value.UtilizationPercent > snap.NpuPercent)
                    {
                        snap.NpuPercent = Math.Round(Math.Clamp(kv.Value.UtilizationPercent, 0, 100), 1);
                    }
                    if (kv.Value.SharedUsedMb > 0)
                    {
                        snap.NpuSharedUsedGb = Math.Round(kv.Value.SharedUsedMb / 1024.0, 1);
                    }
                }
            }

            if (bridge != null)
            {
                snap.CurrentFps = bridge.GetCurrentFps();
                try
                {
                    bridge.EnrichHardwareSnapshot(snap);
                }
                catch { }
            }
            return snap;
        }

        private static string FormatUptime(TimeSpan ts)
        {
            return $"{(int)ts.TotalDays}:{ts.Hours:00}:{ts.Minutes:00}:{ts.Seconds:00}";
        }

        public void Dispose()
        {
            _disposed = true;
            _gpuSampler.Dispose();
            _diskSampler.Dispose();
        }
    }
}
