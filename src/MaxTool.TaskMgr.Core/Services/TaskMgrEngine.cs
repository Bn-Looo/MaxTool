using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using MaxTool.TaskMgr.Core.Models;
using MaxTool.TaskMgr.Core.Native;

namespace MaxTool.TaskMgr.Core.Services
{
    /// <summary>
    /// 供日后合并入 MaxTool 主程序时实现的桥接接口（独立运行时可为 null）。
    /// </summary>
    public interface ITaskMgrHostBridge
    {
        double? GetCurrentFps();
        void EnrichGpuTelemetry(GpuAdapterInfo gpu);
        void EnrichHardwareSnapshot(HardwareSnapshotDto snapshot) { }
        void OnRuleChanged(string exeName, string rule, bool ecoMode);
        (double TotalPercent, double[] CorePercents)? TryReadSharedCpuSample() => null;
        (double SendMbps, double RecvMbps)? TryReadSharedNetSpeed() => null;
        IReadOnlyList<HistoryPointDto>? GetSeedHistory() => null;
    }

    public sealed class TaskMgrEngine : IDisposable
    {
        private static readonly HashSet<string> ProtectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System", "System Idle Process", "Registry", "Memory Compression",
            "smss", "csrss", "wininit", "services", "lsass", "winlogon", "dwm", "fontdrvhost"
        };

        private static readonly string[] AntiCheatKeywords =
        {
            "vgc", "vgtray", "valorant", "easyanticheat", "beservice", "bedaisy", "faceit", "ace-guard", "sguard64"
        };

        private const string IfeoTaskMgrPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe";
        private const int MaxHistoryPoints = 900; // 1.0s * 900 = 15 分钟纯内存环形缓存

        private readonly HardwarePerfSampler _hw;
        private readonly StartupManager _startup;
        private readonly ITaskMgrHostBridge? _bridge;
        private readonly string _dataDir;
        private readonly string _rulesFile;
        private readonly string _settingsFile;

        private readonly Dictionary<int, (long cpuTime, long ioBytes)> _prevProcSample = new Dictionary<int, (long, long)>();
        private readonly Dictionary<(int pid, long birth), (string desc, string publisher, string path, string arch)> _metaCache = new();
        private readonly Dictionary<int,long> _frozenPids = new();
        private readonly Dictionary<int,long> _ecoPids = new Dictionary<int,long>();
        private readonly Queue<HistoryPointDto> _history = new Queue<HistoryPointDto>(MaxHistoryPoints);
        private readonly List<SpikeEventDto> _spikes = new List<SpikeEventDto>();
        private readonly object _lock = new object();
        private readonly object _sampleGate = new object();

        private Dictionary<string, ProcessRuleEntry> _rules = new Dictionary<string, ProcessRuleEntry>(StringComparer.OrdinalIgnoreCase);
        private TaskMgrSettingsDto _settings = new TaskMgrSettingsDto();
        private long _prevSnapTickMs;
        private long _lastSpikeMs;
        private volatile bool _disposed;

        public CpuTopologyInfo Topology => _hw.Topology;
        public StartupManager Startup => _startup;
        public bool IsAdmin { get; }

        public static string ResolveCanonicalDataDir(string? customDataDir = null)
        {
            if (!string.IsNullOrWhiteSpace(customDataDir)) return customDataDir;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "TaskMgr");
        }

        public static void MigrateLegacyTaskMgrDataOnce(string canonicalDir, string? legacyDirOverride = null)
        {
            try
            {
                string sentinel = Path.Combine(canonicalDir, ".legacy-migrated");
                if (File.Exists(sentinel)) return;
                string legacyDir = string.IsNullOrWhiteSpace(legacyDirOverride)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxToolTaskMgr")
                    : legacyDirOverride;
                if (string.Equals(Path.GetFullPath(legacyDir).TrimEnd('\\'), Path.GetFullPath(canonicalDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
                if (!Directory.Exists(legacyDir)) return;
                Directory.CreateDirectory(canonicalDir);

                string legacySettings = Path.Combine(legacyDir, "settings.json");
                string canonSettings = Path.Combine(canonicalDir, "settings.json");
                if (File.Exists(legacySettings) && !File.Exists(canonSettings))
                {
                    File.Copy(legacySettings, canonSettings, overwrite: false);
                }

                string legacyRules = Path.Combine(legacyDir, "rules.json");
                string canonRules = Path.Combine(canonicalDir, "rules.json");
                if (File.Exists(legacyRules))
                {
                    if (!File.Exists(canonRules))
                    {
                        File.Copy(legacyRules, canonRules, overwrite: false);
                    }
                    else
                    {
                        // 合并历史目录中尚未在规范目录出现的规则，保留规范目录已有条目以防静默覆盖冲突
                        var legacyList = JsonSerializer.Deserialize<List<ProcessRuleEntry>>(File.ReadAllText(legacyRules, Encoding.UTF8)) ?? new();
                        var canonList = JsonSerializer.Deserialize<List<ProcessRuleEntry>>(File.ReadAllText(canonRules, Encoding.UTF8)) ?? new();
                        var map = new Dictionary<string, ProcessRuleEntry>(StringComparer.OrdinalIgnoreCase);
                        foreach (var r in canonList.Where(x => !string.IsNullOrWhiteSpace(x.ExeName))) map[r.ExeName] = r;
                        bool added = false;
                        foreach (var r in legacyList.Where(x => !string.IsNullOrWhiteSpace(x.ExeName)))
                        {
                            if (!map.ContainsKey(r.ExeName)) { map[r.ExeName] = r; added = true; }
                        }
                        if (added)
                        {
                            File.WriteAllText(canonRules, JsonSerializer.Serialize(map.Values.ToList(), new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
                        }
                    }
                }
                File.WriteAllText(sentinel, DateTime.UtcNow.ToString("O"), Encoding.UTF8);
            }
            catch { }
        }

        public string DataDir => _dataDir;

        public TaskMgrEngine(ITaskMgrHostBridge? bridge = null, string? customDataDir = null)
        {
            _bridge = bridge;
            _hw = new HardwarePerfSampler();
            _startup = new StartupManager();
            _dataDir = ResolveCanonicalDataDir(customDataDir);
            string canonicalDefault = ResolveCanonicalDataDir(null);
            if (string.IsNullOrWhiteSpace(customDataDir)
                || string.Equals(Path.GetFullPath(_dataDir).TrimEnd('\\'), Path.GetFullPath(canonicalDefault).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                MigrateLegacyTaskMgrDataOnce(_dataDir);
            }
            Directory.CreateDirectory(_dataDir);
            _rulesFile = Path.Combine(_dataDir, "rules.json");
            _settingsFile = Path.Combine(_dataDir, "settings.json");
            IsAdmin = CheckIsAdmin();
            LoadRules();
            LoadSettings();
            if (TryGetReplaceSystemTaskMgrState(out bool enabled,out _)) _settings.ReplaceSystemTaskMgr = enabled;
            _hw.SetRefreshInterval(_settings.RefreshMs);
            var seedHistory = _bridge?.GetSeedHistory();
            if (seedHistory != null && seedHistory.Count > 0)
            {
                lock (_lock)
                {
                    int skip = Math.Max(0, seedHistory.Count - 60);
                    for (int i = skip; i < seedHistory.Count; i++)
                    {
                        _history.Enqueue(seedHistory[i]);
                    }
                    while (_history.Count > MaxHistoryPoints) _history.Dequeue();
                }
            }
        }

        public bool WaitInitialGpuSample(int timeoutMs = 1200)
        {
            return _hw.WaitInitialGpuSample(timeoutMs);
        }

        private static bool CheckIsAdmin()
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(id);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static bool IsProtectedProcess(int pid, string exeOrName)
        {
            if (pid <= 4 || pid == Environment.ProcessId) return true;
            string bare = Path.GetFileNameWithoutExtension(exeOrName);
            return ProtectedNames.Contains(bare) || ProtectedNames.Contains(exeOrName);
        }

        public static bool IsAntiCheatProcess(string exeOrName)
        {
            string lower = exeOrName.ToLowerInvariant();
            return AntiCheatKeywords.Any(k => lower.Contains(k));
        }

        public TaskMgrSnapshotDto CaptureSnapshot(bool includeProcessList = true)
        {
            lock (_sampleGate)
            {
                if (_disposed)
                {
                    return new TaskMgrSnapshotDto
                    {
                        TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        Hardware = new HardwareSnapshotDto(),
                        Processes = new List<ProcessEntryDto>(0),
                        History = new List<HistoryPointDto>(0),
                        Spikes = new List<SpikeEventDto>(0),
                        IsAdmin = IsAdmin
                    };
                }
                return CaptureSnapshotLocked(includeProcessList);
            }
        }

        private TaskMgrSnapshotDto CaptureSnapshotLocked(bool includeProcessList)
        {
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var rawList = Win32Native.QueryAllProcesses();
            var gpuTelemetry = _hw.LatestGpuTelemetry;
            var staticGpus = _hw.StaticGpus;
            int logicalCount = Math.Max(1, _hw.Topology.LogicalProcessors);
            double dtTicks = _prevSnapTickMs > 0 ? Math.Max(200.0, nowMs - _prevSnapTickMs) * 10_000.0 : 10_000_000.0;
            double dtSec = Math.Max(0.2, (nowMs - _prevSnapTickMs) / 1000.0);
            bool hasBaseline = _prevSnapTickMs > 0;

            int totalThreads = 0;
            int totalHandles = 0;
            var entries = includeProcessList ? new List<ProcessEntryDto>(rawList.Count) : new List<ProcessEntryDto>(0);
            var activePids = new HashSet<int>();

            lock (_lock)
            {
                foreach (var r in rawList)
                {
                    activePids.Add(r.Pid);
                    totalThreads += r.ThreadCount;
                    totalHandles += r.HandleCount;

                    long cpuTotalTime = r.KernelTime + r.UserTime;
                    long ioTotalBytes = r.ReadBytes + r.WriteBytes;
                    if (!includeProcessList)
                    {
                        _prevProcSample[r.Pid] = (cpuTotalTime, ioTotalBytes);
                        continue;
                    }
                    double cpuPct = 0;
                    double diskMb = 0;

                    if (hasBaseline && _prevProcSample.TryGetValue(r.Pid, out var prev))
                    {
                        long dCpu = cpuTotalTime - prev.cpuTime;
                        if (dCpu > 0)
                        {
                            cpuPct = Math.Clamp(dCpu / (dtTicks * logicalCount) * 100.0, 0.0, 100.0);
                        }
                        long dIo = ioTotalBytes - prev.ioBytes;
                        if (dIo > 0)
                        {
                            diskMb = dIo / 1048576.0 / dtSec;
                        }
                    }
                    _prevProcSample[r.Pid] = (cpuTotalTime, ioTotalBytes);

                    string exeName = string.IsNullOrEmpty(r.Name) ? $"pid-{r.Pid}" : r.Name;
                    string bare = Path.GetFileNameWithoutExtension(exeName);
                    bool isProtected = IsProtectedProcess(r.Pid, exeName);
                    bool isAntiCheat = IsAntiCheatProcess(exeName);
                    bool isFrozen = _frozenPids.TryGetValue(r.Pid, out long frozenBirth) && frozenBirth == r.CreateTime;
                    bool isEco = _ecoPids.TryGetValue(r.Pid,out var ecoBirth) && ecoBirth>0 && ecoBirth==r.CreateTime;

                    string ruleName = "自动";
                    if (_rules.TryGetValue(exeName, out var ruleEntry))
                    {
                        ruleName = ruleEntry.Rule;
                        // Saved preference alone is not proof of activation.
                    }

                    // 元数据按进程名缓存，避免每秒重复打开数百个文件
                    string path = string.Empty, desc = bare, publisher = string.Empty, arch = "x64";
                    var identity = ProcessIdentityKey(r.Pid, r.CreateTime);
                    if (_metaCache.TryGetValue(identity, out var cached))
                    {
                        desc = cached.desc;
                        publisher = cached.publisher;
                        path = cached.path;
                        arch = cached.arch;
                    }
                    else if (r.Pid > 4)
                    {
                        string? pPath = Win32Native.TryGetProcessImagePath(r.Pid);
                        if (!string.IsNullOrEmpty(pPath))
                        {
                            path = pPath;
                            arch = Win32Native.TryGetProcessArch(r.Pid);
                            try
                            {
                                var fvi = FileVersionInfo.GetVersionInfo(pPath);
                                if (!string.IsNullOrWhiteSpace(fvi.FileDescription)) desc = fvi.FileDescription.Trim();
                                if (!string.IsNullOrWhiteSpace(fvi.CompanyName)) publisher = fvi.CompanyName.Trim();
                            }
                            catch { }
                        }
                        if (!string.IsNullOrEmpty(path) && r.CreateTime > 0) _metaCache[identity] = (desc, publisher, path, arch);
                    }

                    // O(1) 读取后台异步 PDH 采集到的逐进程 GPU / 显存占用
                    double gpuPct = 0, vramMb = 0, sharedVramMb = 0;
                    string gpuEngine = string.Empty;
                    if (!isFrozen && r.Pid > 4 && gpuTelemetry.ByPid.TryGetValue(r.Pid, out var gm))
                    {
                        gpuPct = Math.Round(gm.GpuPercent, 1);
                        vramMb = Math.Round(gm.DedicatedMb, 1);
                        sharedVramMb = Math.Round(gm.SharedMb, 1);
                        if (gpuPct >= 0.1 && !string.IsNullOrEmpty(gm.EngineType))
                        {
                            int gIdx = ResolveGpuIndexByLuid(staticGpus, gm.PrimaryLuid);
                            gpuEngine = gIdx >= 0 ? $"GPU {gIdx} - {gm.EngineType}" : gm.EngineType;
                        }
                    }

                    double wsMb = r.WorkingSetBytes / 1048576.0;
                    double privMb = r.PrivateBytes / 1048576.0;
                    bool isVramWarn = !isProtected && !isFrozen && vramMb >= 1400.0 && cpuPct < 15.0;
                    bool isHighLoad = !isProtected && !isFrozen && (cpuPct >= 12.0 || diskMb >= 25.0 || gpuPct >= 35.0);
                    var (powerText, powerRank) = EstimatePower(cpuPct, diskMb, gpuPct);

                    string procType = r.SessionId == 0 || isProtected ? "Windows 进程" : ((cpuPct >= 5 || gpuPct >= 4 || vramMb >= 120) && wsMb >= 180 ? "应用" : "后台进程");
                    if (desc.Length > 0 && r.SessionId > 0 && !isProtected && path.Contains("\\Program Files", StringComparison.OrdinalIgnoreCase))
                    {
                        procType = "应用";
                    }

                    entries.Add(new ProcessEntryDto
                    {
                        Pid = r.Pid,
                        ParentPid = r.ParentPid,
                        ProcessIdentity = r.CreateTime.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        SessionId = r.SessionId,
                        Name = desc,
                        ExeName = exeName,
                        Type = procType,
                        Publisher = publisher,
                        Description = desc,
                        Path = path,
                        User = "—", // No verified process token owner in the snapshot.
                        Arch = arch,
                        CpuPercent = Math.Round(cpuPct, 1),
                        GpuPercent = gpuPct,
                        GpuSampleValid = gpuTelemetry.SampleTickMs > 0,
                        MemoryMb = Math.Round(wsMb, 1),
                        WorkingSetMb = Math.Round(wsMb, 1),
                        PrivateCommitMb = Math.Round(privMb, 1),
                        VramMb = vramMb,
                        SharedVramMb = sharedVramMb,
                        GpuEngine = gpuEngine,
                        DiskMbPerSec = Math.Round(diskMb, 2),
                        Handles = r.HandleCount,
                        Threads = r.ThreadCount,
                        IoReadOps = r.ReadOps,
                        IoWriteOps = r.WriteOps,
                        IoOtherOps = r.OtherOps,
                        IoReadBytes = r.ReadBytes,
                        IoWriteBytes = r.WriteBytes,
                        IoOtherBytes = r.OtherBytes,
                        CpuTime = FormatCpuTime(cpuTotalTime),
                        BasePriority = r.BasePriority,
                        PowerUsage = powerText,
                        PowerRank = powerRank,
                        Rule = ruleName,
                        EcoMode = isEco,
                        Frozen = isFrozen,
                        HighLoad = isHighLoad,
                        VramWarn = isVramWarn,
                        Protected = isProtected,
                        AntiCheat = isAntiCheat,
                        StateText = isFrozen ? "已挂起" : "正在运行"
                    });
                }

                // 清理已退出 PID 的状态
                var liveIdentity = rawList.ToDictionary(r => r.Pid, r => r.CreateTime);
                foreach (var id in _frozenPids.Keys.Where(id => !liveIdentity.TryGetValue(id, out long liveBirth) || liveBirth != _frozenPids[id]).ToArray()) _frozenPids.Remove(id);
                foreach (var key in _metaCache.Keys.Where(k => !liveIdentity.TryGetValue(k.pid, out long liveBirth) || liveBirth != k.birth).ToArray()) _metaCache.Remove(key);
                foreach (int key in _ecoPids.Keys.Where(id=>!activePids.Contains(id)).ToArray()) _ecoPids.Remove(key);
                var deadKeys = _prevProcSample.Keys.Where(id => !activePids.Contains(id)).ToList();
                foreach (var k in deadKeys) _prevProcSample.Remove(k);
                _prevSnapTickMs = nowMs;
            }

            var hwSnap = _hw.Sample(rawList.Count, totalThreads, totalHandles, _bridge);
            RecordHistoryAndSpikes(nowMs, hwSnap, entries);

            lock (_lock)
            {
                return new TaskMgrSnapshotDto
                {
                    TimestampMs = nowMs,
                    Hardware = hwSnap,
                    Processes = entries,
                    History = _history.ToList(),
                    Spikes = _spikes.ToList(),
                    IsAdmin = IsAdmin
                };
            }
        }

        internal static (int pid, long birth) ProcessIdentityKey(int pid, long birth) => (pid,birth);

        private static int ResolveGpuIndexByLuid(IReadOnlyList<GpuAdapterInfo> gpus, ulong luid)
        {
            if (luid != 0)
            {
                for (int i = 0; i < gpus.Count; i++)
                {
                    if (gpus[i].LuidKey == luid || gpus[i].ExtraLuidKeys.Contains(luid)) return gpus[i].Index;
                }
            }
            return -1;
        }

        private void RecordHistoryAndSpikes(long nowMs, HardwareSnapshotDto hw, List<ProcessEntryDto> entries)
        {
            lock (_lock)
            {
                _history.Enqueue(new HistoryPointDto
                {
                    TimestampMs = nowMs,
                    TimeLabel = DateTime.Now.ToString("HH:mm:ss"),
                    CpuPercent = hw.CpuTotalPercent,
                    MemoryPercent = hw.MemoryPercent,
                    DiskPercent = hw.DiskActivePercent,
                    DiskPercents = hw.Disks.Select(d => d.ActivePercent).ToArray(),
                    DiskReadMbPerSec = hw.DiskReadMbPerSec,
                    DiskWriteMbPerSec = hw.DiskWriteMbPerSec,
                    NetMbps = Math.Round(hw.NetSendMbps + hw.NetRecvMbps, 2),
                    NetSendMbps = hw.NetSendMbps,
                    NetRecvMbps = hw.NetRecvMbps,
                    GpuPercents = hw.Gpus.Select(g => Math.Round(g.UtilizationPercent, 1)).ToArray(),
                    GpuDedicatedUsedMb = hw.Gpus.Select(g => Math.Round(g.DedicatedUsedMb, 1)).ToArray(),
                    GpuSharedUsedMb = hw.Gpus.Select(g => Math.Round(g.SharedUsedMb, 1)).ToArray(),
                    NpuPercent = hw.NpuPercent,
                    Fps = hw.CurrentFps
                });
                while (_history.Count > MaxHistoryPoints) _history.Dequeue();

                // 自动检测高负载波峰（冷却 25 秒防刷屏）
                if (nowMs - _lastSpikeMs >= 25_000 && hw.CpuTotalPercent >= 65.0)
                {
                    var top = entries.Where(p => !p.Protected && !p.Frozen).OrderByDescending(p => p.CpuPercent).FirstOrDefault();
                    if (top != null && top.CpuPercent >= 18.0)
                    {
                        _lastSpikeMs = nowMs;
                        _spikes.Add(new SpikeEventDto
                        {
                            Id = $"sp-{nowMs}",
                            TimestampMs = nowMs,
                            TimeLabel = DateTime.Now.ToString("HH:mm:ss"),
                            Title = $"高负载波峰：{top.Name}（{top.ExeName}）",
                            Detail = $"CPU 总占用升至 {hw.CpuTotalPercent:0.0}%，该进程占用 {top.CpuPercent:0.0}%。",
                            DropLabel = $"CPU {hw.CpuTotalPercent:0}%",
                            TargetPid = top.Pid,
                            TargetExeName = top.ExeName,
                            PeakCpuPercent = top.CpuPercent
                        });
                        if (_spikes.Count > 12) _spikes.RemoveAt(0);
                    }
                }
            }
        }

        /// <summary>
        /// C2-05: 结束进程树前统一校验根进程与所有子进程的系统关键保护与反作弊保护。
        /// </summary>
        public static string? ValidateKillTreeTargets(IEnumerable<(int Pid, string Name)> targets, int currentPid)
        {
            foreach (var (pid, name) in targets)
            {
                if (pid == currentPid) return "不能结束任务管理自身。";
                if (IsProtectedProcess(pid, name)) return $"安全拦截：拒绝结束系统关键进程 {name}";
                if (IsAntiCheatProcess(name)) return $"反作弊保护：已拒绝结束 {name}，防止联机掉线或异常";
            }
            return null;
        }

        public ActionResultDto KillProcessTree(int rootPid)
        {
            var raw = Win32Native.QueryAllProcesses();
            var target = raw.FirstOrDefault(p => p.Pid == rootPid);
            if (target.Pid == 0 && rootPid != 0)
            {
                return new ActionResultDto { Ok = false, Message = "进程已退出。" };
            }
            if (IsProtectedProcess(rootPid, target.Name))
            {
                return new ActionResultDto { Ok = false, Message = $"安全拦截：拒绝结束系统关键进程 {target.Name}" };
            }
            if (IsAntiCheatProcess(target.Name))
            {
                return new ActionResultDto { Ok = false, Message = $"反作弊保护：已拒绝结束 {target.Name}，防止联机掉线或异常" };
            }
            if (rootPid == Environment.ProcessId)
            {
                return new ActionResultDto { Ok = false, Message = "不能结束任务管理自身。" };
            }

            // BFS 收集完整子进程树
            var byParent = raw.ToLookup(p => p.ParentPid, p => p);
            var toKill = new List<Win32Native.RawProcessRow>();
            var visited = new HashSet<int>();
            var queue = new Queue<int>();
            queue.Enqueue(rootPid);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                if (!visited.Add(cur)) continue;
                var row = raw.FirstOrDefault(x => x.Pid == cur);
                if (row.Pid <= 4 || row.Pid == Environment.ProcessId) continue;
                toKill.Add(row);
                foreach (var child in byParent[cur])
                {
                    if (row.CreateTime > 0 && child.CreateTime >= row.CreateTime && !visited.Contains(child.Pid)) queue.Enqueue(child.Pid);
                }
            }

            string? treeBlockReason = ValidateKillTreeTargets(toKill.Select(r => (r.Pid, r.Name)), Environment.ProcessId);
            if (!string.IsNullOrEmpty(treeBlockReason))
            {
                return new ActionResultDto { Ok = false, Message = treeBlockReason };
            }

            int killed = 0;
            double freedMb = 0;
            // 先杀子进程再杀父进程
            foreach (var row in Enumerable.Reverse(toKill))
            {
                if (IsProtectedProcess(row.Pid, row.Name) || IsAntiCheatProcess(row.Name)) continue;
                try
                {
                    using var p = Process.GetProcessById(row.Pid);
                    _ = p.Handle;
                    if (row.CreateTime <= 0 || p.StartTime.ToFileTimeUtc() != row.CreateTime) continue;
                    p.Kill(false);
                    freedMb += row.WorkingSetBytes / 1048576.0;
                    killed++;
                }
                catch { }
            }

            return killed > 0
                ? new ActionResultDto { Ok = true, AffectedCount = killed, FreedMb = Math.Round(freedMb, 1), Message = $"已结束 {killed} 个进程，释放约 {freedMb:0.#} MB 内存" }
                : new ActionResultDto { Ok = false, Message = "未能结束目标进程（可能已退出或需要管理员权限）。" };
        }

        public ActionResultDto SetFrozen(int pid, bool freeze, long expectedBirth = 0)
        {
            lock (_lock)
            {
                if (_disposed || pid == Environment.ProcessId) return new ActionResultDto { Ok = false, Message = "不能冻结任务管理自身。" };
                var raw = Win32Native.QueryAllProcesses().FirstOrDefault(p => p.Pid == pid);
                if (raw.Pid == 0 || raw.CreateTime <= 0 || (expectedBirth > 0 && expectedBirth != raw.CreateTime)) return new ActionResultDto { Ok = false, Message = "进程已退出或无法核验身份。" };
                if (IsProtectedProcess(pid, raw.Name)) return new ActionResultDto { Ok = false, Message = $"安全保护：禁止冻结系统进程 {raw.Name}" };
                if (freeze && IsAntiCheatProcess(raw.Name)) return new ActionResultDto { Ok = false, Message = $"反作弊保护：已禁止冻结 {raw.Name}，防止掉线或误封" };
                bool owned = _frozenPids.TryGetValue(pid, out long birth) && birth == raw.CreateTime;
                if (freeze == owned) return new ActionResultDto { Ok = true, AffectedCount = 0, Message = freeze ? "此进程已由任务管理器冻结。" : "此进程没有由本任务管理器持有的冻结。" };
                var (ok, err) = Win32Native.SuspendOrResume(pid, freeze, raw.CreateTime);
                if (!ok) return new ActionResultDto { Ok = false, Message = err };
                if (freeze) _frozenPids[pid] = raw.CreateTime; else _frozenPids.Remove(pid);
                return new ActionResultDto { Ok = true, AffectedCount = 1, Message = freeze ? $"已冻结 {raw.Name}" : $"已恢复运行 {raw.Name}" };
            }
        }

        public ActionResultDto SetEcoMode(int pid, bool enable)
        {
            var raw = Win32Native.QueryAllProcesses().FirstOrDefault(p => p.Pid == pid);
            if (raw.Pid == 0) return new ActionResultDto { Ok = false, Message = "进程已退出。" };
            if (IsProtectedProcess(pid, raw.Name)) return new ActionResultDto { Ok = false, Message = $"安全保护：系统进程 {raw.Name} 不支持效率模式" };

            var (ok, err) = Win32Native.SetEcoMode(pid, enable);
            if (!ok) return new ActionResultDto { Ok = false, Message = err };
            lock (_lock)
            {
                if (enable) _ecoPids[pid]=raw.CreateTime;
                else _ecoPids.Remove(pid);
            }
            return new ActionResultDto { Ok = true, AffectedCount = 1, Message = enable ? $"已对 {raw.Name} 开启效率模式" : $"已关闭 {raw.Name} 效率模式" };
        }

        public ActionResultDto ApplyRule(string exeName, string rule, int? targetPid = null)
        {
            if (string.IsNullOrWhiteSpace(exeName)) return new ActionResultDto { Ok = false, Message = "无效的进程名。" };
            if (IsProtectedProcess(targetPid ?? 9999, exeName)) return new ActionResultDto { Ok = false, Message = "系统关键进程不支持修改调度规则。" };

            ulong? mask = ResolveAffinityMask(rule);
            if ((rule == "优先 CCD0" || rule == "优先 CCD1" || rule == "优先小核限速") && (!mask.HasValue || mask.Value == 0))
                return new ActionResultDto { Ok = false, Message = "当前 CPU 拓扑不支持所选核心簇；未保存规则，也未改进程。" };
            if (rule is not ("自动" or "高优先级" or "优先小核限速" or "优先 CCD0" or "优先 CCD1"))
                return new ActionResultDto { Ok = false, Message = "未知调度规则；未执行。" };
            uint? prio = rule switch
            {
                "高优先级" => Win32Native.HIGH_PRIORITY_CLASS,
                "优先小核限速" => Win32Native.IDLE_PRIORITY_CLASS,
                "自动" => Win32Native.NORMAL_PRIORITY_CLASS,
                _ => null
            };

            bool saveOk;
            string? saveError;
            lock (_lock)
            {
                bool hadPrev = _rules.TryGetValue(exeName, out ProcessRuleEntry? prevEntry);
                if (rule == "自动") _rules.Remove(exeName);
                else _rules[exeName] = new ProcessRuleEntry { ExeName = exeName, Rule = rule, EcoMode = rule == "优先小核限速" };
                (saveOk, saveError) = SaveRulesLocked();
                if (!saveOk)
                {
                    // C2-12: 写盘失败时回滚内存规则表，绝不误报「已保存」
                    if (hadPrev && prevEntry != null) _rules[exeName] = prevEntry;
                    else _rules.Remove(exeName);
                }
            }

            if (!saveOk)
            {
                return new ActionResultDto
                {
                    Ok = false,
                    AffectedCount = 0,
                    Message = $"保存「{exeName}」规则失败（磁盘未落盘：{saveError ?? "无写入权限"}）"
                };
            }

            // 对当前同名运行中进程立即应用。保存成功不等于运行实例已接受。
            int matched = 0, applied = 0;
            string? firstFailure = null;
            foreach (var r in Win32Native.QueryAllProcesses().Where(x => string.Equals(x.Name, exeName, StringComparison.OrdinalIgnoreCase)))
            {
                matched++;
                var (ok, error) = Win32Native.SetAffinityAndPriority(r.Pid, mask, prio);
                if (ok) applied++;
                else firstFailure ??= error;
            }

            _bridge?.OnRuleChanged(exeName, rule, rule == "优先小核限速");
            string receipt = matched == 0 ? "当前没有同名运行实例" :
                applied == matched ? $"运行实例已接受 {applied}/{matched}" :
                $"运行实例已接受 {applied}/{matched}，另 {matched-applied} 个未确认生效：{firstFailure ?? "系统未接受设置"}";
            return new ActionResultDto
            {
                Ok = true, // 规则已持久化；AffectedCount 只表示当前运行实例的成功回执数
                AffectedCount = applied,
                Message = $"已保存「{exeName}」规则：{rule}（{receipt}）"
            };
        }

        private ulong? ResolveAffinityMask(string rule)
        {
            var clusters = _hw.Topology.Clusters;
            if (rule == "自动")
            {
                return _hw.Topology.LogicalProcessors >= 64 ? ulong.MaxValue : ((1UL << _hw.Topology.LogicalProcessors) - 1UL);
            }
            if (rule == "优先 CCD0" && clusters.Count >= 1) return clusters[0].AffinityMask;
            if ((rule == "优先 CCD1" || rule == "优先小核限速") && clusters.Count >= 2) return clusters[1].AffinityMask;
            return null;
        }

        public List<ProcessRuleEntry> GetRules()
        {
            lock (_lock) return _rules.Values.OrderBy(r => r.ExeName).ToList();
        }

        public ActionResultDto TrimProcessMemory(int pid)
        {
            var raw = Win32Native.QueryAllProcesses().FirstOrDefault(p => p.Pid == pid);
            if (raw.Pid == 0) return new ActionResultDto { Ok = false, Message = "进程已退出。" };
            if (IsProtectedProcess(pid, raw.Name)) return new ActionResultDto { Ok = false, Message = "跳过系统关键进程。" };
            var (ok, freed, err) = Win32Native.TrimWorkingSet(pid);
            if (!ok) return new ActionResultDto { Ok = false, Message = err };
            return new ActionResultDto { Ok = true, AffectedCount = 1, FreedMb = Math.Round(freed ?? 0, 1), Message = freed.HasValue ? $"已为「{raw.Name}」释放 {freed:0.#} MB 内存" : "已执行内存整理，释放量无法读回。" };
        }

        public ActionResultDto TrimAllBackgroundMemory()
        {
            double totalFreed = 0;
            int count = 0;
            foreach (var r in Win32Native.QueryAllProcesses())
            {
                if (r.SessionId == 0 || r.Pid == Environment.ProcessId || IsProtectedProcess(r.Pid, r.Name)) continue;
                if (r.WorkingSetBytes < 40 * 1048576L) continue;
                var (ok, freed, _) = Win32Native.TrimWorkingSet(r.Pid);
                if (ok && freed.GetValueOrDefault() > 0.5) { totalFreed += freed!.Value; count++; }
            }
            return new ActionResultDto
            {
                Ok = true,
                AffectedCount = count,
                FreedMb = Math.Round(totalFreed, 1),
                Message = $"后台瘦身完成：清理 {count} 个进程，释放约 {totalFreed:0.#} MB 内存"
            };
        }

        /// <summary>
        /// 使用 Windows Restart Manager API 按需瞬扫文件占用进程（平时零占用）。
        /// </summary>
        public FileLockResultDto CheckFileLocks(string targetPath)
        {
            var sw = Stopwatch.StartNew();
            var result = new FileLockResultDto { TargetPath = targetPath };
            if (string.IsNullOrWhiteSpace(targetPath) || (!File.Exists(targetPath) && !Directory.Exists(targetPath)))
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Message = "文件或路径不存在。";
                return result;
            }

            if (Directory.Exists(targetPath))
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Message = "请拖入或选择具体文件（暂不对整个文件夹递归扫锁）。";
                return result;
            }

            var key = new StringBuilder(Guid.NewGuid().ToString("N"));
            int rc = Win32Native.RmStartSession(out uint session, 0, key);
            if (rc != 0)
            {
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                result.Message = $"启动文件占用扫描会话失败（代码 {rc}）。";
                return result;
            }

            try
            {
                rc = Win32Native.RmRegisterResources(session, 1, new[] { targetPath }, 0, null, 0, null);
                if (rc != 0)
                {
                    result.Message = $"登记目标文件失败（代码 {rc}）。";
                    return result;
                }

                uint needed = 0, count = 0, reasons = 0;
                rc = Win32Native.RmGetList(session, out needed, ref count, null, ref reasons);
                if (rc == 234 /* ERROR_MORE_DATA */ && needed > 0)
                {
                    var apps = new Win32Native.RM_PROCESS_INFO[needed];
                    count = needed;
                    rc = Win32Native.RmGetList(session, out needed, ref count, apps, ref reasons);
                    if (rc == 0)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            string pName;
                            try
                            {
                                using var p = Process.GetProcessById(apps[i].Process.dwProcessId);
                                pName = p.ProcessName + ".exe";
                            }
                            catch { pName = apps[i].strAppName; }

                            result.Lockers.Add(new FileLockItemDto
                            {
                                Pid = apps[i].Process.dwProcessId,
                                ProcessName = pName,
                                AppName = apps[i].strAppName,
                                ServiceShortName = apps[i].strServiceShortName ?? string.Empty,
                                AppType = apps[i].ApplicationType.ToString()
                            });
                        }
                    }
                }
                if(rc!=0)
                {
                    result.Ok=false;
                    result.Message=$"查询占用失败（代码 {rc}），请重试";
                    return result;
                }
                result.Ok = true;
                result.Message = result.Lockers.Count > 0
                    ? $"发现 {result.Lockers.Count} 个进程正在占用此文件"
                    : "当前没有进程占用此文件。";
            }
            finally
            {
                Win32Native.RmEndSession(session);
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
            }
            return result;
        }

        public (bool ok, string priority, ulong mask, ulong systemMask) GetProcessPriorityAndAffinity(int pid)
        {
            IntPtr h = Win32Native.OpenProcess(Win32Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) h = Win32Native.OpenProcess(Win32Native.PROCESS_QUERY_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return (false, "normal", 0, 0);
            try
            {
                uint prio = Win32Native.GetPriorityClass(h);
                string key = prio switch
                {
                    Win32Native.REALTIME_PRIORITY_CLASS => "realtime",
                    Win32Native.HIGH_PRIORITY_CLASS => "high",
                    Win32Native.ABOVE_NORMAL_PRIORITY_CLASS => "aboveNormal",
                    Win32Native.BELOW_NORMAL_PRIORITY_CLASS => "belowNormal",
                    Win32Native.IDLE_PRIORITY_CLASS => "idle",
                    _ => "normal"
                };
                ulong mask = 0, sysMask = 0;
                if (Win32Native.GetProcessAffinityMask(h, out var pm, out var sm))
                {
                    mask = pm.ToUInt64();
                    sysMask = sm.ToUInt64();
                }
                return (true, key, mask, sysMask);
            }
            catch { return (false, "normal", 0, 0); }
            finally { Win32Native.CloseHandle(h); }
        }

        public ActionResultDto SetProcessPriority(int pid, string level)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (IsProtectedProcess(pid, p.ProcessName))
                    return new ActionResultDto { Ok = false, Message = "已拦截：系统关键进程不允许修改优先级" };
                uint cls = level switch
                {
                    "realtime" => Win32Native.REALTIME_PRIORITY_CLASS,
                    "high" => Win32Native.HIGH_PRIORITY_CLASS,
                    "aboveNormal" => Win32Native.ABOVE_NORMAL_PRIORITY_CLASS,
                    "belowNormal" => Win32Native.BELOW_NORMAL_PRIORITY_CLASS,
                    "idle" => Win32Native.IDLE_PRIORITY_CLASS,
                    _ => Win32Native.NORMAL_PRIORITY_CLASS
                };
                IntPtr h = Win32Native.OpenProcess(Win32Native.PROCESS_SET_INFORMATION, false, pid);
                if (h == IntPtr.Zero) return new ActionResultDto { Ok = false, Message = "权限不足，无法修改优先级" };
                try
                {
                    bool ok = Win32Native.SetPriorityClass(h, cls);
                    string label = level switch
                    {
                        "realtime" => "实时",
                        "high" => "高",
                        "aboveNormal" => "高于正常",
                        "belowNormal" => "低于正常",
                        "idle" => "低",
                        _ => "正常"
                    };
                    return new ActionResultDto { Ok = ok, Message = ok ? $"已将 {p.ProcessName} 优先级设为{label}" : "修改优先级失败" };
                }
                finally { Win32Native.CloseHandle(h); }
            }
            catch (Exception ex) { return new ActionResultDto { Ok = false, Message = ex.Message }; }
        }

        public ActionResultDto SetProcessCustomAffinity(int pid, ulong mask)
        {
            if (mask == 0) return new ActionResultDto { Ok = false, Message = "至少需要勾选一个逻辑处理器" };
            try
            {
                using var p = Process.GetProcessById(pid);
                if (IsProtectedProcess(pid, p.ProcessName))
                    return new ActionResultDto { Ok = false, Message = "已拦截：系统关键进程不允许修改相关性" };
                IntPtr h = Win32Native.OpenProcess(Win32Native.PROCESS_SET_INFORMATION, false, pid);
                if (h == IntPtr.Zero) return new ActionResultDto { Ok = false, Message = "权限不足，无法修改相关性" };
                try
                {
                    bool ok = Win32Native.SetProcessAffinityMask(h, (UIntPtr)mask);
                    return new ActionResultDto { Ok = ok, Message = ok ? $"已更新 {p.ProcessName} 的 CPU 相关性" : "修改相关性失败" };
                }
                finally { Win32Native.CloseHandle(h); }
            }
            catch (Exception ex) { return new ActionResultDto { Ok = false, Message = ex.Message }; }
        }

        public ActionResultDto SwitchToProcess(int pid)
        {
            bool ok = Win32Native.TrySwitchToProcessWindow(pid);
            return new ActionResultDto { Ok = ok, Message = ok ? "已切换到前台窗口" : "该进程没有可切换的可见窗口" };
        }

        public ActionResultDto RestartProcess(int pid)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                string name = p.ProcessName;
                if (string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill(false);
                    Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
                    return new ActionResultDto { Ok = true, Message = "已重启资源管理器" };
                }
                if (IsProtectedProcess(pid, name))
                    return new ActionResultDto { Ok = false, Message = "已拦截：系统关键进程不允许重启" };
                if (IsAntiCheatProcess(name))
                    return new ActionResultDto { Ok = false, Message = "已拦截：反作弊进程不允许重启" };
                string? exePath = null;
                try { exePath = p.MainModule?.FileName; } catch { }
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                    return new ActionResultDto { Ok = false, Message = "未获取到程序路径，无法自动重启" };
                p.Kill(false);
                try { p.WaitForExit(1500); } catch { }
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true });
                return new ActionResultDto { Ok = true, Message = $"已重启 {name}" };
            }
            catch (Exception ex) { return new ActionResultDto { Ok = false, Message = $"重启失败：{ex.Message}" }; }
        }

        private sealed class RegistryReplacementStore : ITaskMgrReplacementStore
        {
            // One journal value prevents a partially updated set of backup metadata.
            private const string JournalName = "MaxTool.TaskMgr.JournalV1";
            private readonly RegistryKey _key;
            public RegistryReplacementStore(RegistryKey key) { _key = key; }
            public TaskMgrDebuggerValue? ReadDebugger()
            {
                object? value = _key.GetValue("Debugger", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value == null) return null;
                if (value is not string text) throw new IOException("任务管理器转发不是字符串，无法安全接管。");
                return new TaskMgrDebuggerValue(text, _key.GetValueKind("Debugger"));
            }
            public TaskMgrReplacementJournal? ReadJournal()
            {
                var raw = _key.GetValue(JournalName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (raw == null) return null;
                if (raw is not string text) throw new IOException("任务管理器接管记录损坏。");
                return JsonSerializer.Deserialize<TaskMgrReplacementJournal>(text) ?? throw new IOException("任务管理器接管记录损坏。");
            }
            public void WriteJournal(TaskMgrReplacementJournal? value)
            {
                if (value == null) _key.DeleteValue(JournalName, false);
                else _key.SetValue(JournalName, JsonSerializer.Serialize(value), RegistryValueKind.String);
                _key.Flush();
            }
            public void WriteDebugger(TaskMgrDebuggerValue? value)
            {
                if (value == null) _key.DeleteValue("Debugger", false);
                else _key.SetValue("Debugger", value.Text, value.Kind);
                _key.Flush();
            }
        }

        public static bool TryGetReplaceSystemTaskMgrState(out bool enabled, out string? error)
        {
            enabled = false;
            error = null;
            try
            {
                using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = hive.OpenSubKey(IfeoTaskMgrPath, false);
                if (key == null) return true;
                var exe = Environment.ProcessPath ?? throw new IOException("无法确定程序路径。");
                enabled = TaskMgrReplacementPolicy.Owns(new RegistryReplacementStore(key).ReadDebugger(), TaskMgrReplacementPolicy.Command(exe, "--taskmgr"));
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        public static bool TryReadReplacementAfterWriters(out bool enabled, out string? error)
        {
            enabled = false; error = null;
            try
            {
                using var gate = new System.Threading.Mutex(false, "Global\\MaxTool.TaskMgr.ReplaceDebugger");
                bool acquired;
                try { acquired = gate.WaitOne(3000); } catch (System.Threading.AbandonedMutexException) { acquired = true; }
                if (!acquired) { error = "已有接管操作尚未结束"; return false; }
                try { return TryGetReplaceSystemTaskMgrState(out enabled, out error); }
                finally { gate.ReleaseMutex(); }
            }
            catch (Exception e) { error = e.Message; return false; }
        }

        public static bool IsReplaceSystemTaskMgrEnabled()
        {
            return TryGetReplaceSystemTaskMgrState(out bool enabled, out _) && enabled;
        }

        // The host owns the module setting. Always permit an owner-checked rollback;
        // enabling must use the latest persisted module preference, also in a standalone/elevated helper.
        public static Func<bool>? ReplacementEnableAllowed { get; set; }

        public static ActionResultDto WriteReplaceSystemTaskMgrRegistry(bool enable, string currentExePath, string? arguments = null)
        {
            if (!CheckIsAdmin())
                return new ActionResultDto { Ok = false, Message = "需要管理员权限才能修改系统任务管理器接管项。" };
            try
            {
                string cmd = TaskMgrReplacementPolicy.Command(currentExePath, arguments ?? "--taskmgr");
                // Serialize this app's elevated writers across sessions/installations.
                using var writerGate = new System.Threading.Mutex(false, "Global\\MaxTool.TaskMgr.ReplaceDebugger");
                bool owned;
                try { owned = writerGate.WaitOne(3000); }
                catch (System.Threading.AbandonedMutexException) { owned = true; }
                if (!owned) return new ActionResultDto { Ok = false, Message = "任务管理器接管项正被其他操作修改，请稍后重试。" };
                try
                {
                    if (enable && ReplacementEnableAllowed?.Invoke() != true)
                        return new ActionResultDto { Ok = false, Message = "无法确认任务管理模块已启用，未接管系统入口。" };
                    using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                    using var key = enable ? hive.CreateSubKey(IfeoTaskMgrPath, true) : hive.OpenSubKey(IfeoTaskMgrPath, true);
                    if (key == null)
                        return new ActionResultDto { Ok = !enable, Message = enable ? "无法打开接管项。" : "本安装未接管系统任务管理器。" };
                    var (ok,message) = TaskMgrReplacementPolicy.Apply(new RegistryReplacementStore(key), cmd, enable);
                    return new ActionResultDto { Ok = ok, Message = message };
                }
                finally { writerGate.ReleaseMutex(); }
            }
            catch (Exception ex) { return new ActionResultDto { Ok = false, Message = $"设置失败：{ex.Message}" }; }
        }

        public static ActionResultDto ApplyReplaceSystemTaskMgrWithElevationIfNeeded(bool enable, string currentExePath, string? arguments = null)
        {
            if (CheckIsAdmin())
            {
                return WriteReplaceSystemTaskMgrRegistry(enable, currentExePath, arguments);
            }
            try
            {
                string cleanExe = currentExePath.Trim().Trim('"');
                var psi = new ProcessStartInfo
                {
                    FileName = cleanExe,
                    Arguments = $"--set-replace-taskmgr {(enable ? "on" : "off")}",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    return new ActionResultDto { Ok = false, Message = "未能启动管理员授权进程" };
                }
                if (!proc.WaitForExit(15000))
                {
                    return new ActionResultDto { Ok = false, Message = "等待管理员授权超时，请重试" };
                }
                bool readOk = TryGetReplaceSystemTaskMgrState(out bool nowEnabled,out _);
                if (proc.ExitCode == 0 && readOk && nowEnabled == enable)
                {
                    return new ActionResultDto
                    {
                        Ok = true,
                        Message = enable ? "已设置 MaxTool 任务管理器接管" : "本安装已不接管任务管理器；保留或恢复此前配置。"
                    };
                }
                return new ActionResultDto { Ok = false, Message = "管理员授权已执行，但注册表状态未如预期生效" };
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return new ActionResultDto { Ok = false, Message = "已取消管理员授权，未修改系统任务管理器设置" };
            }
            catch (Exception ex)
            {
                return new ActionResultDto { Ok = false, Message = $"提权设置失败：{ex.Message}" };
            }
        }

        public ActionResultDto SetReplaceSystemTaskMgr(bool enable, string currentExePath, string? arguments = null)
        {
            var res = WriteReplaceSystemTaskMgrRegistry(enable, currentExePath, arguments);
            if (res.Ok)
            {
                lock (_lock)
                {
                    _settings.ReplaceSystemTaskMgr = enable;
                    SaveSettingsLocked();
                }
            }
            return res;
        }

        public ActionResultDto SetReplaceSystemTaskMgrWithElevationIfNeeded(bool enable, string currentExePath, string? arguments = null)
        {
            var res = ApplyReplaceSystemTaskMgrWithElevationIfNeeded(enable, currentExePath, arguments);
            bool actual = IsReplaceSystemTaskMgrEnabled();
            lock (_lock)
            {
                _settings.ReplaceSystemTaskMgr = actual;
                SaveSettingsLocked();
            }
            return res;
        }

        public TaskMgrSettingsDto GetSettings()
        {
            lock (_lock)
            {
                if (TryGetReplaceSystemTaskMgrState(out bool enabled,out _)) _settings.ReplaceSystemTaskMgr = enabled;
                return JsonSerializer.Deserialize<TaskMgrSettingsDto>(JsonSerializer.Serialize(_settings))!;
            }
        }

        public ActionResultDto SaveSettings(TaskMgrSettingsDto next)
        {
            lock (_lock)
            {
                var previous = _settings;
                _settings = next;
                var (saved,error) = SaveSettingsLocked();
                if (!saved)
                {
                    _settings = previous;
                    return new ActionResultDto { Ok = false, Message = "设置未保存：" + error };
                }
            }
            _hw.SetRefreshInterval(next.RefreshMs);
            return new ActionResultDto { Ok = true, Message = "已保存设置。" };
        }

        /// <summary>
        /// 预留给未来 MaxTool「诊断包」调用，自动脱敏输出近 15 分钟资源波峰与采样。
        /// </summary>
        public string ExportRecentSpikesJson()
        {
            lock (_lock)
            {
                return JsonSerializer.Serialize(new
                {
                    exportedAt = DateTime.Now.ToString("O"),
                    historyCount = _history.Count,
                    spikes = _spikes,
                    recentHistory = _history.TakeLast(120).ToList()
                }, new JsonSerializerOptions { WriteIndented = true });
            }
        }

        private void LoadRules()
        {
            try
            {
                if (!File.Exists(_rulesFile)) return;
                var list = JsonSerializer.Deserialize<List<ProcessRuleEntry>>(File.ReadAllText(_rulesFile, Encoding.UTF8));
                if (list == null) return;
                _rules = list.Where(x => !string.IsNullOrWhiteSpace(x.ExeName))
                             .ToDictionary(x => x.ExeName, x => x, StringComparer.OrdinalIgnoreCase);
            }
            catch { }
        }

        private (bool Ok, string? Error) SaveRulesLocked()
        {
            try
            {
                Directory.CreateDirectory(_dataDir);
                File.WriteAllText(_rulesFile, JsonSerializer.Serialize(_rules.Values.ToList(), new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        private void LoadSettings()
        {
            try
            {
                if (File.Exists(_settingsFile))
                {
                    var loaded = JsonSerializer.Deserialize<TaskMgrSettingsDto>(File.ReadAllText(_settingsFile, Encoding.UTF8));
                    if (loaded != null) _settings = loaded;
                }
            }
            catch { }
            try
            {
                if (TryGetReplaceSystemTaskMgrState(out bool enabled, out _)) _settings.ReplaceSystemTaskMgr = enabled;
            }
            catch { }
        }

        private (bool saved, string? error) SaveSettingsLocked()
        {
            string temporary = _settingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
                File.Move(temporary, _settingsFile, overwrite: true);
                return (true, null);
            }
            catch (Exception ex) { return (false, ex.Message); }
            finally { try { File.Delete(temporary); } catch { } }
        }

        private static (string label, int rank) EstimatePower(double cpuPct, double diskMb, double gpuPct)
        {
            double score = cpuPct + diskMb * 0.35 + gpuPct * 0.45;
            if (score >= 25) return ("非常高", 4);
            if (score >= 12) return ("高", 3);
            if (score >= 4) return ("中", 2);
            if (score >= 0.8) return ("低", 1);
            return ("非常低", 0);
        }

        private static string FormatCpuTime(long ticks100ns)
        {
            var ts = TimeSpan.FromTicks(Math.Max(0, ticks100ns));
            return $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}";
        }

        public void Dispose()
        {
            lock (_sampleGate)
            {
                if (_disposed) return;
                lock (_lock)
                {
                    _disposed = true;
                    foreach (var owned in _frozenPids) Win32Native.SuspendOrResume(owned.Key, false, owned.Value);
                    _frozenPids.Clear();
                }
                _hw.Dispose();
            }
        }
    }
}
