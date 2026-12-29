using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace MaxTool.TaskMgr.Core.Models
{
    public sealed class ProcessEntryDto
    {
        public int Pid { get; set; }
        public string ProcessIdentity { get; set; } = string.Empty;
        public int ParentPid { get; set; }
        public int SessionId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string ExeName { get; set; } = string.Empty;
        public string Type { get; set; } = "后台进程";
        public string Publisher { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public string IconUrl { get; set; } = string.Empty;
        public string User { get; set; } = string.Empty;
        public string Arch { get; set; } = "x64";
        public double CpuPercent { get; set; }
        public double GpuPercent { get; set; }
        public bool GpuSampleValid { get; set; } = true;
        public double NpuPercent { get; set; }
        public double MemoryMb { get; set; }
        public double WorkingSetMb { get; set; }
        public double PrivateCommitMb { get; set; }
        public double VramMb { get; set; }
        public double SharedVramMb { get; set; }
        public string GpuEngine { get; set; } = string.Empty;
        public double DiskMbPerSec { get; set; }
        public double NetMbps { get; set; }
        public int Handles { get; set; }
        public int Threads { get; set; }
        public long IoReadOps { get; set; }
        public long IoWriteOps { get; set; }
        public long IoOtherOps { get; set; }
        public long IoReadBytes { get; set; }
        public long IoWriteBytes { get; set; }
        public long IoOtherBytes { get; set; }
        public string CpuTime { get; set; } = "0:00:00";
        public long BasePriority { get; set; }
        public string PowerUsage { get; set; } = "非常低";
        public int PowerRank { get; set; }
        public string Rule { get; set; } = "自动";
        public bool EcoMode { get; set; }
        public bool Frozen { get; set; }
        public bool HighLoad { get; set; }
        public bool VramWarn { get; set; }
        public bool Protected { get; set; }
        public bool AntiCheat { get; set; }
        public string StateText { get; set; } = "正在运行";
    }

    public sealed class CpuTopologyInfo
    {
        public string ModelName { get; set; } = "未知处理器";
        public int PhysicalCores { get; set; }
        public int LogicalProcessors { get; set; }
        public double BaseSpeedGhz { get; set; }
        public double L1CacheMb { get; set; }
        public double L2CacheMb { get; set; }
        public double L3CacheMb { get; set; }
        public int ClusterCount { get; set; } = 1;
        public List<CpuClusterInfo> Clusters { get; set; } = new List<CpuClusterInfo>();
        public bool IsHybrid { get; set; }
        public bool VirtualizationEnabled { get; set; }
        public int SocketCount { get; set; } = 1;
    }

    public sealed class CpuClusterInfo
    {
        public int Index { get; set; }
        public string Label { get; set; } = "Cluster 0";
        public ulong AffinityMask { get; set; }
        public List<int> LogicalIndices { get; set; } = new List<int>();
    }

    public sealed class DiskPerfInfo
    {
        public int Index { get; set; }
        public string InstanceName { get; set; } = string.Empty;
        public string Label { get; set; } = "磁盘 0";
        public double ActivePercent { get; set; }
        public double ReadMbPerSec { get; set; }
        public double WriteMbPerSec { get; set; }
        public double AvgResponseMs { get; set; }
        public string ModelName { get; set; } = string.Empty;
        public string MediaType { get; set; } = string.Empty;
        public double CapacityGb { get; set; }
        public bool IsSystemDisk { get; set; }
        public bool HasPageFile { get; set; }
        public double? TemperatureC { get; set; }
    }

    public sealed class GpuAdapterInfo
    {
        public int Index { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Kind { get; set; } = "GPU";
        public double UtilizationPercent { get; set; }
        public bool SampleValid { get; set; } = true;
        public double Engine3dPercent { get; set; }
        public double EngineCopyPercent { get; set; }
        public double EngineVideoDecodePercent { get; set; }
        public double EngineVideoEncodePercent { get; set; }
        public double DedicatedTotalMb { get; set; }
        public double DedicatedUsedMb { get; set; }
        public double SharedTotalMb { get; set; }
        public double SharedUsedMb { get; set; }
        public double? TemperatureC { get; set; }
        public double? PowerWatts { get; set; }
        public int? CoreClockMhz { get; set; }
        public int? MemClockMhz { get; set; }
        public string DriverVersion { get; set; } = string.Empty;
        public string DriverDate { get; set; } = string.Empty;
        public string PciLocation { get; set; } = string.Empty;
        public string Luid => LuidKey != 0 ? $"0x{LuidKey:X16}" : string.Empty;

        [JsonIgnore]
        public uint VendorId { get; set; }

        [JsonIgnore]
        public IReadOnlyList<ulong> NvidiaPhysicalLuids { get; set; } = Array.Empty<ulong>();

        [JsonIgnore]
        public ulong LuidKey { get; set; }

        [JsonIgnore]
        public List<ulong> ExtraLuidKeys { get; set; } = new List<ulong>();

        [JsonIgnore]
        public bool IsVirtual { get; set; }
    }

    public sealed class HardwareSnapshotDto
    {
        public CpuTopologyInfo CpuTopology { get; set; } = new CpuTopologyInfo();
        public double CpuTotalPercent { get; set; }
        public double[] CorePercents { get; set; } = Array.Empty<double>();
        public int TotalProcessCount { get; set; }
        public int TotalThreadCount { get; set; }
        public int TotalHandleCount { get; set; }
        public string UptimeText { get; set; } = "0:00:00:00";

        public double MemoryUsedGb { get; set; }
        public double MemoryTotalGb { get; set; }
        public int MemoryPercent { get; set; }
        public double MemoryAvailableGb { get; set; }
        public double MemoryCommittedGb { get; set; }
        public double MemoryCommitLimitGb { get; set; }
        public double MemoryCachedGb { get; set; }
        public double MemoryPagedPoolMb { get; set; }
        public double MemoryNonPagedPoolMb { get; set; }
        public double MemoryInstalledGb { get; set; }
        public double MemoryHardwareReservedGb { get; set; }
        public string MemoryType { get; set; } = string.Empty;
        public string MemorySpeedText { get; set; } = string.Empty;
        public string MemorySlotsText { get; set; } = string.Empty;
        public string MemoryFormFactor { get; set; } = string.Empty;

        public double DiskActivePercent { get; set; }
        public bool DiskSampleValid { get; set; } = true;
        public double DiskReadMbPerSec { get; set; }
        public double DiskWriteMbPerSec { get; set; }
        public double DiskAvgResponseMs { get; set; }
        public double? DiskTempC { get; set; }
        public List<DiskPerfInfo> Disks { get; set; } = new List<DiskPerfInfo>();

        public string NetAdapterName { get; set; } = "网络";
        public string NetDescription { get; set; } = string.Empty;
        public string NetConnectionType { get; set; } = string.Empty;
        public string NetIpv4 { get; set; } = string.Empty;
        public string NetIpv6 { get; set; } = string.Empty;
        public double NetSendMbps { get; set; }
        public double NetRecvMbps { get; set; }
        public string NetLinkSpeed { get; set; } = "--";

        public bool HasNpu { get; set; }
        public string NpuName { get; set; } = "NPU";
        public double NpuPercent { get; set; }
        public string NpuDriverVersion { get; set; } = string.Empty;
        public string NpuDriverDate { get; set; } = string.Empty;
        public string NpuLocation { get; set; } = string.Empty;
        public double NpuSharedUsedGb { get; set; }
        public double NpuSharedTotalGb { get; set; }

        public List<GpuAdapterInfo> Gpus { get; set; } = new List<GpuAdapterInfo>();
        public double? CurrentFps { get; set; }
        public double? CpuCurrentSpeedGhz { get; set; }
        public double? CpuTempC { get; set; }
        public double? CpuPowerWatts { get; set; }
        public double? ApuPowerWatts { get; set; }
        public double? SystemDrawWatts { get; set; }
    }

    public sealed class HistoryPointDto
    {
        public long TimestampMs { get; set; }
        public string TimeLabel { get; set; } = string.Empty;
        public double CpuPercent { get; set; }
        public double MemoryPercent { get; set; }
        public double DiskPercent { get; set; }
        public double[] DiskPercents { get; set; } = Array.Empty<double>();
        public double DiskReadMbPerSec { get; set; }
        public double DiskWriteMbPerSec { get; set; }
        public double NetMbps { get; set; }
        public double NetSendMbps { get; set; }
        public double NetRecvMbps { get; set; }
        public double[] GpuPercents { get; set; } = Array.Empty<double>();
        public double[] GpuDedicatedUsedMb { get; set; } = Array.Empty<double>();
        public double[] GpuSharedUsedMb { get; set; } = Array.Empty<double>();
        public double NpuPercent { get; set; }
        public double? Fps { get; set; }
    }

    public sealed class SpikeEventDto
    {
        public string Id { get; set; } = string.Empty;
        public long TimestampMs { get; set; }
        public string TimeLabel { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Detail { get; set; } = string.Empty;
        public string DropLabel { get; set; } = string.Empty;
        public int TargetPid { get; set; }
        public string TargetExeName { get; set; } = string.Empty;
        public double PeakCpuPercent { get; set; }
    }

    public sealed class TaskMgrSnapshotDto
    {
        public long TimestampMs { get; set; }
        public HardwareSnapshotDto Hardware { get; set; } = new HardwareSnapshotDto();
        public List<ProcessEntryDto> Processes { get; set; } = new List<ProcessEntryDto>();
        public List<HistoryPointDto> History { get; set; } = new List<HistoryPointDto>();
        public List<SpikeEventDto> Spikes { get; set; } = new List<SpikeEventDto>();
        public bool IsAdmin { get; set; }
    }

    public sealed class StartupItemDto
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Publisher { get; set; } = string.Empty;
        public string Command { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public string IconUrl { get; set; } = string.Empty;
        public string Scope { get; set; } = "HKCU";
        public bool Enabled { get; set; }
        public string Impact { get; set; } = "中";
        public int ImpactRank { get; set; } = 2;
        public string Tip { get; set; } = string.Empty;
    }

    public sealed class FileLockItemDto
    {
        public int Pid { get; set; }
        public string ProcessName { get; set; } = string.Empty;
        public string AppName { get; set; } = string.Empty;
        public string ServiceShortName { get; set; } = string.Empty;
        public string AppType { get; set; } = string.Empty;
    }

    public sealed class FileLockResultDto
    {
        public bool Ok { get; set; }
        public string TargetPath { get; set; } = string.Empty;
        public long ElapsedMs { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<FileLockItemDto> Lockers { get; set; } = new List<FileLockItemDto>();
    }

    public sealed class ProcessRuleEntry
    {
        public string ExeName { get; set; } = string.Empty;
        public string Rule { get; set; } = "自动";
        public bool EcoMode { get; set; }
    }

    public sealed class TaskMgrSettingsDto
    {
        public bool AlwaysOnTop { get; set; }
        public bool FollowMaxToolTheme { get; set; } = true;
        public string Theme { get; set; } = "follow";
        public int RefreshMs { get; set; } = 1000;
        public bool ReplaceSystemTaskMgr { get; set; }
        public List<string>? VisibleProcCols { get; set; }
        public List<string>? VisibleDetailCols { get; set; }
        public List<string>? VisibleStartupCols { get; set; }
        public Dictionary<string, int>? ProcColWidths { get; set; }
        public Dictionary<string, int>? DetailColWidths { get; set; }
        public Dictionary<string, int>? StartupColWidths { get; set; }
        public int PerfNavWidth { get; set; } = 240;
        public int WindowWidth { get; set; } = 1240;
        public int WindowHeight { get; set; } = 750;
        public int? WindowLeft { get; set; }
        public int? WindowTop { get; set; }
        public bool WindowMaximized { get; set; }
        public string LastPage { get; set; } = "processes";
        public string LastPerfTab { get; set; } = "cpu";
        public string CpuView { get; set; } = "grid";
        public string GpuView { get; set; } = "engines";
        public bool ShowCoreLabels { get; set; }
        public bool ShowCorePercent { get; set; }
        public bool SidebarCollapsed { get; set; }
        public string ProcFilter { get; set; } = "all";
        public string ProcSortKey { get; set; } = "memoryMb";
        public string ProcSortDir { get; set; } = "desc";
        public string DetailSortKey { get; set; } = "memoryMb";
        public string DetailSortDir { get; set; } = "desc";
        public string StartupSortKey { get; set; } = "impactRank";
        public string StartupSortDir { get; set; } = "desc";
        public bool GroupByType { get; set; }
        public string ProcValueMode { get; set; } = "value";
    }

    public sealed class ActionResultDto
    {
        public bool Ok { get; set; }
        public string Message { get; set; } = string.Empty;
        public double FreedMb { get; set; }
        public int AffectedCount { get; set; }
    }
}
