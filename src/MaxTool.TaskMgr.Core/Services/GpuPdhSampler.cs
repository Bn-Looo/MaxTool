using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.TaskMgr.Core.Services
{
    public readonly struct ProcGpuMetric
    {
        public double GpuPercent { get; init; }
        public double DedicatedMb { get; init; }
        public double SharedMb { get; init; }
        public ulong PrimaryLuid { get; init; }
        public string EngineType { get; init; }
    }

    public readonly struct AdapterGpuMetric
    {
        public double UtilizationPercent { get; init; }
        public double Engine3d { get; init; }
        public double EngineCopy { get; init; }
        public double EngineVideoDecode { get; init; }
        public double EngineVideoEncode { get; init; }
        public double DedicatedUsedMb { get; init; }
        public double SharedUsedMb { get; init; }
    }

    public sealed class GpuTelemetrySnapshot
    {
        public static readonly GpuTelemetrySnapshot Empty = new GpuTelemetrySnapshot(
            new Dictionary<int, ProcGpuMetric>(0),
            new Dictionary<ulong, AdapterGpuMetric>(0));

        public long SampleTickMs { get; }
        public bool IsFresh(long now, int maxAgeMs) => SampleTickMs > 0 && now >= SampleTickMs && now - SampleTickMs <= maxAgeMs;
        public Dictionary<int, ProcGpuMetric> ByPid { get; }
        public Dictionary<ulong, AdapterGpuMetric> ByLuid { get; }

        public GpuTelemetrySnapshot(
            Dictionary<int, ProcGpuMetric> byPid,
            Dictionary<ulong, AdapterGpuMetric> byLuid, long sampleTickMs = 0)
        {
            ByPid = byPid;
            ByLuid = byLuid;
            SampleTickMs = sampleTickMs;
        }
    }

    /// <summary>
    /// 基于原生 pdh.dll 批量通配数组 (PdhGetFormattedCounterArrayW) 的后台低开销 GPU / 显存异步采样器。
    /// 独立后台线程采集并原子替换快照引用，主进程快照线程 O(1) 读取，零阻塞、零字符串拆分抖动。
    /// </summary>
    public sealed class GpuPdhSampler : IDisposable
    {
        private const uint PDH_FMT_DOUBLE = 0x00000200;
        private const uint PDH_MORE_DATA = 0x800007D2;
        private const uint PDH_CSTATUS_VALID_DATA = 0x00000000;
        private const uint PDH_CSTATUS_NEW_DATA = 0x00000001;

        [StructLayout(LayoutKind.Explicit, Size = 16)]
        private struct PDH_FMT_COUNTERVALUE
        {
            [FieldOffset(0)] public uint CStatus;
            [FieldOffset(8)] public double doubleValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PDH_FMT_COUNTERVALUE_ITEM_W
        {
            public IntPtr szName;
            public PDH_FMT_COUNTERVALUE FmtValue;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQueryW(string? szDataSource, IntPtr dwUserData, out IntPtr phQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(IntPtr hQuery, string szFullCounterPath, IntPtr dwUserData, out IntPtr phCounter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr hQuery);

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhGetFormattedCounterArrayW(
            IntPtr hCounter,
            uint dwFormat,
            ref uint lpdwBufferSize,
            out uint lpdwItemCount,
            IntPtr itemBuffer);

        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr hQuery);

        private readonly object _nativeLock = new object();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private readonly ManualResetEventSlim _initialReady = new ManualResetEventSlim(false);

        private IntPtr _hQuery;
        private IntPtr _cGpuEngine;
        private IntPtr _cProcDedicated;
        private IntPtr _cProcShared;
        private IntPtr _cAdapterDedicated;
        private IntPtr _cAdapterShared;

        private IntPtr _scratchBuf;
        private uint _scratchCap;
        private volatile int _intervalMs = 1000;
        private volatile bool _reinitRequested;
        private volatile GpuTelemetrySnapshot _latest = GpuTelemetrySnapshot.Empty;
        private long _lastReadTickMs = Environment.TickCount64;
        private bool _disposed;

        public GpuTelemetrySnapshot LatestSnapshot
        {
            get
            {
                Interlocked.Exchange(ref _lastReadTickMs, Environment.TickCount64);
                var current = _latest;
                return !_reinitRequested && current.IsFresh(Environment.TickCount64, Math.Max(3000, 2 * _intervalMs)) ? current : GpuTelemetrySnapshot.Empty;
            }
        }

        public GpuPdhSampler()
        {
            _ = Task.Run(BackgroundLoopAsync);
        }

        public void RequestReinit()
        {
            _reinitRequested = true;
            _latest = GpuTelemetrySnapshot.Empty;
        }

        private bool OpenQueryLocked()
        {
            if (_disposed) return false;
            _latest = GpuTelemetrySnapshot.Empty;
            if (_hQuery != IntPtr.Zero)
            {
                try { PdhCloseQuery(_hQuery); } catch { }
                _hQuery = IntPtr.Zero;
                _cGpuEngine = IntPtr.Zero;
                _cProcDedicated = IntPtr.Zero;
                _cProcShared = IntPtr.Zero;
                _cAdapterDedicated = IntPtr.Zero;
                _cAdapterShared = IntPtr.Zero;
            }
            if (PdhOpenQueryW(null, IntPtr.Zero, out _hQuery) == 0 && _hQuery != IntPtr.Zero)
            {
                _ = PdhAddEnglishCounterW(_hQuery, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _cGpuEngine);
                _ = PdhAddEnglishCounterW(_hQuery, @"\GPU Process Memory(*)\Dedicated Usage", IntPtr.Zero, out _cProcDedicated);
                _ = PdhAddEnglishCounterW(_hQuery, @"\GPU Process Memory(*)\Shared Usage", IntPtr.Zero, out _cProcShared);
                _ = PdhAddEnglishCounterW(_hQuery, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _cAdapterDedicated);
                _ = PdhAddEnglishCounterW(_hQuery, @"\GPU Adapter Memory(*)\Shared Usage", IntPtr.Zero, out _cAdapterShared);
                if (_scratchBuf == IntPtr.Zero)
                {
                    _scratchCap = 256 * 1024;
                    _scratchBuf = Marshal.AllocHGlobal((int)_scratchCap);
                }
                return true;
            }
            return false;
        }

        public void SetInterval(int refreshMs)
        {
            _intervalMs = Math.Clamp(refreshMs, 500, 5000);
        }

        public bool WaitInitialSample(int timeoutMs = 1200)
        {
            if (_disposed) return false;
            try
            {
                return _initialReady.Wait(Math.Clamp(timeoutMs, 50, 5000));
            }
            catch
            {
                return false;
            }
        }

        private async Task BackgroundLoopAsync()
        {
            var token = _cts.Token;
            bool opened = false;
            lock (_nativeLock)
            {
                opened = OpenQueryLocked();
            }

            if (!opened)
            {
                _initialReady.Set();
                return;
            }

            try
            {
                // 第 1 次采集：显存瞬时值立即可读，同时建立 GPU Engine 速率基准
                CollectAndPublish(includeEngineRate: false);

                await Task.Delay(220, token).ConfigureAwait(false);

                // 第 2 次采集：产出完整的 GPU 利用率 % + 显存 MB
                CollectAndPublish(includeEngineRate: true);
                _initialReady.Set();

                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(_intervalMs, token).ConfigureAwait(false);
                    if (token.IsCancellationRequested) break;
                    if (Environment.TickCount64 - Interlocked.Read(ref _lastReadTickMs) > 30000L)
                    {
                        continue;
                    }
                    if (_reinitRequested)
                    {
                        _reinitRequested = false;
                        bool reopened;
                        lock (_nativeLock) { reopened = OpenQueryLocked(); }
                        if (reopened)
                        {
                            CollectAndPublish(includeEngineRate: false);
                            await Task.Delay(220, token).ConfigureAwait(false);
                        }
                    }
                    CollectAndPublish(includeEngineRate: true);
                }
            }
            catch (OperationCanceledException)
            {
                // 正常退出
            }
            catch
            {
                // PDH 异常时静默保留上一帧或 0，绝不影响主程序
            }
            finally
            {
                _initialReady.Set();
            }
        }

        private unsafe void CollectAndPublish(bool includeEngineRate)
        {
            lock (_nativeLock)
            {
                if (_disposed || _hQuery == IntPtr.Zero) return;
                if (PdhCollectQueryData(_hQuery) != 0) { _latest = GpuTelemetrySnapshot.Empty; return; }

                var pidUtil = new Dictionary<int, double>(64);
                var pidTopEngine = new Dictionary<int, (double best, ulong luid, string engType)>(64);
                var pidDedicated = new Dictionary<int, double>(64);
                var pidShared = new Dictionary<int, double>(64);

                var adapterEngineSum = new Dictionary<(ulong luid, int phys, int eng), double>(32);
                var adapterEngineCatSum = new Dictionary<(ulong luid, string cat), double>(16);
                var adapterDedicated = new Dictionary<ulong, double>(4);
                var adapterShared = new Dictionary<ulong, double>(4);
                var procDedicatedByLuid = new Dictionary<ulong, double>(4);
                var procSharedByLuid = new Dictionary<ulong, double>(4);

                if (includeEngineRate && _cGpuEngine != IntPtr.Zero && TryReadArray(_cGpuEngine, out uint engCount))
                {
                    var items = (PDH_FMT_COUNTERVALUE_ITEM_W*)_scratchBuf;
                    for (uint i = 0; i < engCount; i++)
                    {
                        ref readonly var it = ref items[i];
                        if (it.FmtValue.CStatus != PDH_CSTATUS_VALID_DATA && it.FmtValue.CStatus != PDH_CSTATUS_NEW_DATA) continue;
                        double val = it.FmtValue.doubleValue;
                        if (double.IsNaN(val) || val <= 0.005 || val > 1000.0) continue;

                        if (TryParseEngineInstance((char*)it.szName, out int pid, out ulong luid, out int phys, out int eng, out string engType))
                        {
                            if (luid != 0)
                            {
                                var ek = (luid, phys, eng);
                                adapterEngineSum.TryGetValue(ek, out double prevE);
                                adapterEngineSum[ek] = prevE + val;

                                if (!string.IsNullOrEmpty(engType))
                                {
                                    string lowerCat = engType.ToLowerInvariant();
                                    string? cat = lowerCat.Contains("3d") ? "3d"
                                        : lowerCat.Contains("copy") ? "copy"
                                        : (lowerCat.Contains("videodecode") || lowerCat.Contains("decode")) ? "decode"
                                        : (lowerCat.Contains("videoencode") || lowerCat.Contains("encode")) ? "encode"
                                        : null;
                                    if (cat != null)
                                    {
                                        var ck = (luid, cat);
                                        adapterEngineCatSum.TryGetValue(ck, out double prevC);
                                        adapterEngineCatSum[ck] = prevC + val;
                                    }
                                }
                            }
                            if (pid > 0)
                            {
                                pidUtil.TryGetValue(pid, out double prevP);
                                pidUtil[pid] = prevP + val;

                                if (!pidTopEngine.TryGetValue(pid, out var top) || val > top.best)
                                {
                                    pidTopEngine[pid] = (val, luid, engType);
                                }
                            }
                        }
                    }
                }

                if (_cProcDedicated != IntPtr.Zero && TryReadArray(_cProcDedicated, out uint pdCount))
                {
                    var items = (PDH_FMT_COUNTERVALUE_ITEM_W*)_scratchBuf;
                    for (uint i = 0; i < pdCount; i++)
                    {
                        ref readonly var it = ref items[i];
                        if (it.FmtValue.CStatus != PDH_CSTATUS_VALID_DATA && it.FmtValue.CStatus != PDH_CSTATUS_NEW_DATA) continue;
                        double bytes = it.FmtValue.doubleValue;
                        if (double.IsNaN(bytes) || bytes <= 32768.0) continue;

                        if (TryParsePidAndLuid((char*)it.szName, out int pid, out ulong luid))
                        {
                            double mb = bytes / 1048576.0;
                            if (pid > 0)
                            {
                                pidDedicated.TryGetValue(pid, out double prev);
                                pidDedicated[pid] = prev + mb;
                            }
                            if (luid != 0)
                            {
                                procDedicatedByLuid.TryGetValue(luid, out double prevL);
                                procDedicatedByLuid[luid] = prevL + mb;
                            }
                        }
                    }
                }

                if (_cProcShared != IntPtr.Zero && TryReadArray(_cProcShared, out uint psCount))
                {
                    var items = (PDH_FMT_COUNTERVALUE_ITEM_W*)_scratchBuf;
                    for (uint i = 0; i < psCount; i++)
                    {
                        ref readonly var it = ref items[i];
                        if (it.FmtValue.CStatus != PDH_CSTATUS_VALID_DATA && it.FmtValue.CStatus != PDH_CSTATUS_NEW_DATA) continue;
                        double bytes = it.FmtValue.doubleValue;
                        if (double.IsNaN(bytes) || bytes <= 32768.0) continue;

                        if (TryParsePidAndLuid((char*)it.szName, out int pid, out ulong luid))
                        {
                            double mb = bytes / 1048576.0;
                            if (pid > 0)
                            {
                                pidShared.TryGetValue(pid, out double prev);
                                pidShared[pid] = prev + mb;
                            }
                            if (luid != 0)
                            {
                                procSharedByLuid.TryGetValue(luid, out double prevL);
                                procSharedByLuid[luid] = prevL + mb;
                            }
                        }
                    }
                }

                if (_cAdapterDedicated != IntPtr.Zero && TryReadArray(_cAdapterDedicated, out uint adCount))
                {
                    var items = (PDH_FMT_COUNTERVALUE_ITEM_W*)_scratchBuf;
                    for (uint i = 0; i < adCount; i++)
                    {
                        ref readonly var it = ref items[i];
                        if (it.FmtValue.CStatus != PDH_CSTATUS_VALID_DATA && it.FmtValue.CStatus != PDH_CSTATUS_NEW_DATA) continue;
                        double bytes = it.FmtValue.doubleValue;
                        if (double.IsNaN(bytes) || bytes <= 0) continue;

                        if (TryParseLuidOnly((char*)it.szName, out ulong luid) && luid != 0)
                        {
                            adapterDedicated.TryGetValue(luid, out double prev);
                            adapterDedicated[luid] = prev + bytes / 1048576.0;
                        }
                    }
                }

                if (_cAdapterShared != IntPtr.Zero && TryReadArray(_cAdapterShared, out uint asCount))
                {
                    var items = (PDH_FMT_COUNTERVALUE_ITEM_W*)_scratchBuf;
                    for (uint i = 0; i < asCount; i++)
                    {
                        ref readonly var it = ref items[i];
                        if (it.FmtValue.CStatus != PDH_CSTATUS_VALID_DATA && it.FmtValue.CStatus != PDH_CSTATUS_NEW_DATA) continue;
                        double bytes = it.FmtValue.doubleValue;
                        if (double.IsNaN(bytes) || bytes <= 0) continue;

                        if (TryParseLuidOnly((char*)it.szName, out ulong luid) && luid != 0)
                        {
                            adapterShared.TryGetValue(luid, out double prev);
                            adapterShared[luid] = prev + bytes / 1048576.0;
                        }
                    }
                }

                // 汇总每个 PID 的 GPU 与显存数据
                var allPids = new HashSet<int>(pidUtil.Keys);
                allPids.UnionWith(pidDedicated.Keys);
                allPids.UnionWith(pidShared.Keys);

                var byPid = new Dictionary<int, ProcGpuMetric>(allPids.Count);
                foreach (int pid in allPids)
                {
                    pidUtil.TryGetValue(pid, out double u);
                    pidDedicated.TryGetValue(pid, out double ded);
                    pidShared.TryGetValue(pid, out double sh);
                    pidTopEngine.TryGetValue(pid, out var top);

                    byPid[pid] = new ProcGpuMetric
                    {
                        GpuPercent = Math.Clamp(u, 0.0, 100.0),
                        DedicatedMb = ded,
                        SharedMb = sh,
                        PrimaryLuid = top.luid,
                        EngineType = top.engType ?? string.Empty
                    };
                }

                // 汇总每张显卡 (LUID) 的峰值引擎利用率与显存已用量
                var adapterMaxUtil = new Dictionary<ulong, double>(4);
                foreach (var kv in adapterEngineSum)
                {
                    ulong luid = kv.Key.luid;
                    double capped = Math.Clamp(kv.Value, 0.0, 100.0);
                    if (!adapterMaxUtil.TryGetValue(luid, out double cur) || capped > cur)
                    {
                        adapterMaxUtil[luid] = capped;
                    }
                }

                var allLuids = new HashSet<ulong>(adapterMaxUtil.Keys);
                allLuids.UnionWith(adapterDedicated.Keys);
                allLuids.UnionWith(adapterShared.Keys);
                allLuids.UnionWith(procDedicatedByLuid.Keys);
                allLuids.UnionWith(procSharedByLuid.Keys);

                var byLuid = new Dictionary<ulong, AdapterGpuMetric>(allLuids.Count);
                foreach (ulong luid in allLuids)
                {
                    adapterMaxUtil.TryGetValue(luid, out double u);
                    if (!adapterDedicated.TryGetValue(luid, out double ded) || ded <= 0.01)
                    {
                        procDedicatedByLuid.TryGetValue(luid, out ded);
                    }
                    if (!adapterShared.TryGetValue(luid, out double sh) || sh <= 0.01)
                    {
                        procSharedByLuid.TryGetValue(luid, out sh);
                    }
                    adapterEngineCatSum.TryGetValue((luid, "3d"), out double e3d);
                    adapterEngineCatSum.TryGetValue((luid, "copy"), out double ecopy);
                    adapterEngineCatSum.TryGetValue((luid, "decode"), out double edec);
                    adapterEngineCatSum.TryGetValue((luid, "encode"), out double eenc);
                    byLuid[luid] = new AdapterGpuMetric
                    {
                        UtilizationPercent = Math.Round(u, 1),
                        Engine3d = Math.Round(Math.Clamp(e3d, 0.0, 100.0), 1),
                        EngineCopy = Math.Round(Math.Clamp(ecopy, 0.0, 100.0), 1),
                        EngineVideoDecode = Math.Round(Math.Clamp(edec, 0.0, 100.0), 1),
                        EngineVideoEncode = Math.Round(Math.Clamp(eenc, 0.0, 100.0), 1),
                        DedicatedUsedMb = Math.Round(ded, 1),
                        SharedUsedMb = Math.Round(sh, 1)
                    };
                }

                _latest = _reinitRequested ? GpuTelemetrySnapshot.Empty : new GpuTelemetrySnapshot(byPid, byLuid, Environment.TickCount64);
            }
        }

        private bool TryReadArray(IntPtr hCounter, out uint itemCount)
        {
            itemCount = 0;
            uint needed = _scratchCap;
            uint status = PdhGetFormattedCounterArrayW(hCounter, PDH_FMT_DOUBLE, ref needed, out itemCount, _scratchBuf);
            if (status == PDH_MORE_DATA && needed > _scratchCap && needed <= 16 * 1024 * 1024)
            {
                var newCapacity = checked(needed + 65536);
                var replacement = Marshal.AllocHGlobal(checked((int)newCapacity));
                var previous = _scratchBuf;
                _scratchBuf = replacement;
                _scratchCap = newCapacity;
                Marshal.FreeHGlobal(previous);
                needed = _scratchCap;
                status = PdhGetFormattedCounterArrayW(hCounter, PDH_FMT_DOUBLE, ref needed, out itemCount, _scratchBuf);
            }
            return status == 0 && itemCount > 0;
        }

        private static unsafe ReadOnlySpan<char> PtrToSpan(char* ptr)
        {
            if (ptr == null) return ReadOnlySpan<char>.Empty;
            int len = 0;
            while (len < 512 && ptr[len] != '\0') len++;
            return new ReadOnlySpan<char>(ptr, len);
        }

        private static unsafe bool TryParseEngineInstance(
            char* szName,
            out int pid,
            out ulong luid,
            out int phys,
            out int eng,
            out string engType)
        {
            pid = 0;
            luid = 0;
            phys = 0;
            eng = 0;
            engType = string.Empty;

            var s = PtrToSpan(szName);
            if (s.Length < 16) return false;

            if (!TryExtractPid(s, out pid)) return false;
            TryExtractLuid(s, out luid);

            int physIdx = s.IndexOf("_phys_".AsSpan(), StringComparison.OrdinalIgnoreCase);
            if (physIdx >= 0) ParseDecimalAt(s, physIdx + 6, out phys);

            int engIdx = s.IndexOf("_eng_".AsSpan(), StringComparison.OrdinalIgnoreCase);
            if (engIdx >= 0) ParseDecimalAt(s, engIdx + 5, out eng);

            int typeIdx = s.IndexOf("_engtype_".AsSpan(), StringComparison.OrdinalIgnoreCase);
            if (typeIdx >= 0)
            {
                var tail = s.Slice(typeIdx + 9);
                engType = InternEngineType(tail);
            }
            return true;
        }

        private static unsafe bool TryParsePidAndLuid(char* szName, out int pid, out ulong luid)
        {
            pid = 0;
            luid = 0;
            var s = PtrToSpan(szName);
            if (s.Length < 10) return false;
            if (!TryExtractPid(s, out pid)) return false;
            TryExtractLuid(s, out luid);
            return true;
        }

        private static unsafe bool TryParseLuidOnly(char* szName, out ulong luid)
        {
            luid = 0;
            var s = PtrToSpan(szName);
            return s.Length >= 10 && TryExtractLuid(s, out luid);
        }

        private static bool TryExtractPid(ReadOnlySpan<char> s, out int pid)
        {
            pid = 0;
            int idx = s.IndexOf("pid_".AsSpan(), StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;
            return ParseDecimalAt(s, idx + 4, out pid);
        }

        private static bool TryExtractLuid(ReadOnlySpan<char> s, out ulong luidKey)
        {
            luidKey = 0;
            int idx = s.IndexOf("luid_0x".AsSpan(), StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;
            int pos = idx + 7;
            if (!ParseHexAt(s, ref pos, out uint high)) return false;
            if (pos + 3 > s.Length || s[pos] != '_' || s[pos + 1] != '0' || (s[pos + 2] != 'x' && s[pos + 2] != 'X'))
            {
                return false;
            }
            pos += 3;
            if (!ParseHexAt(s, ref pos, out uint low)) return false;
            luidKey = ((ulong)high << 32) | low;
            return true;
        }

        private static bool ParseDecimalAt(ReadOnlySpan<char> s, int start, out int val)
        {
            val = 0;
            int i = start;
            int digits = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (c < '0' || c > '9') break;
                val = val * 10 + (c - '0');
                i++;
                digits++;
            }
            return digits > 0;
        }

        private static bool ParseHexAt(ReadOnlySpan<char> s, ref int pos, out uint val)
        {
            val = 0;
            int digits = 0;
            while (pos < s.Length)
            {
                char c = s[pos];
                uint nib;
                if (c >= '0' && c <= '9') nib = (uint)(c - '0');
                else if (c >= 'a' && c <= 'f') nib = (uint)(c - 'a' + 10);
                else if (c >= 'A' && c <= 'F') nib = (uint)(c - 'A' + 10);
                else break;
                val = (val << 4) | nib;
                pos++;
                digits++;
            }
            return digits > 0;
        }

        private static string InternEngineType(ReadOnlySpan<char> raw)
        {
            if (raw.IsEmpty) return string.Empty;
            if (raw.StartsWith("3D".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "3D";
            if (raw.StartsWith("Copy".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "Copy";
            if (raw.StartsWith("VideoDecode".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("Video Decode".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "Video Decode";
            if (raw.StartsWith("VideoEncode".AsSpan(), StringComparison.OrdinalIgnoreCase) ||
                raw.StartsWith("Video Encode".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "Video Encode";
            if (raw.StartsWith("VideoProcessing".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "Video";
            if (raw.StartsWith("Compute".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "Compute";
            if (raw.StartsWith("Graphics".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "3D";
            return "GPU";
        }

        public void Dispose()
        {
            if (_disposed) return;
            _cts.Cancel();
            lock (_nativeLock)
            {
                if (_disposed) return;
                _disposed = true;
                if (_hQuery != IntPtr.Zero)
                {
                    _ = PdhCloseQuery(_hQuery);
                    _hQuery = IntPtr.Zero;
                }
                if (_scratchBuf != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(_scratchBuf);
                    _scratchBuf = IntPtr.Zero;
                    _scratchCap = 0;
                }
            }
            _cts.Dispose();
            _initialReady.Dispose();
        }
    }
}
