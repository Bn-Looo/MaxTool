using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.TaskMgr.Core.Services
{
    public sealed class DiskInstanceMetric
    {
        public double ActivePercent { get; set; }
        public double ReadMbPerSec { get; set; }
        public double WriteMbPerSec { get; set; }
        public double AvgResponseMs { get; set; }
    }

    public sealed class DiskPdhSnapshot
    {
        public static readonly DiskPdhSnapshot Empty = new DiskPdhSnapshot();
        public long SampleTickMs { get; set; }
        public bool IsFresh(long now,int maxAgeMs) => SampleTickMs > 0 && now >= SampleTickMs && now - SampleTickMs <= maxAgeMs;
        public double TotalActivePercent { get; set; }
        public double TotalReadMbPerSec { get; set; }
        public double TotalWriteMbPerSec { get; set; }
        public double TotalAvgResponseMs { get; set; }
        public Dictionary<string, DiskInstanceMetric> ByInstance { get; } = new Dictionary<string, DiskInstanceMetric>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 基于原生 pdh.dll 的低开销异步磁盘性能采样器，彻底替代托管 System.Diagnostics.PerformanceCounter("PhysicalDisk")。
    /// 单次通配查询同时采集活动时间、读写吞吐与平均响应时间 (Avg. Disk sec/Transfer)。
    /// </summary>
    public sealed class DiskPdhSampler : IDisposable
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
        private IntPtr _cActive;
        private IntPtr _cRead;
        private IntPtr _cWrite;
        private IntPtr _cResp;
        private IntPtr _scratchBuf;
        private uint _scratchCap;
        private volatile int _intervalMs = 1000;
        private volatile DiskPdhSnapshot _latest = DiskPdhSnapshot.Empty;
        private long _lastReadTickMs = Environment.TickCount64;
        private bool _disposed;

        public DiskPdhSnapshot LatestSnapshot
        {
            get
            {
                Interlocked.Exchange(ref _lastReadTickMs, Environment.TickCount64);
                var current = _latest;
                return current.IsFresh(Environment.TickCount64, Math.Max(3000, 2 * _intervalMs)) ? current : DiskPdhSnapshot.Empty;
            }
        }

        public DiskPdhSampler()
        {
            _ = Task.Run(BackgroundLoopAsync);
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
                if (_disposed) return;
                if (PdhOpenQueryW(null, IntPtr.Zero, out _hQuery) == 0 && _hQuery != IntPtr.Zero)
                {
                    _ = PdhAddEnglishCounterW(_hQuery, @"\PhysicalDisk(*)\% Disk Time", IntPtr.Zero, out _cActive);
                    _ = PdhAddEnglishCounterW(_hQuery, @"\PhysicalDisk(*)\Disk Read Bytes/sec", IntPtr.Zero, out _cRead);
                    _ = PdhAddEnglishCounterW(_hQuery, @"\PhysicalDisk(*)\Disk Write Bytes/sec", IntPtr.Zero, out _cWrite);
                    _ = PdhAddEnglishCounterW(_hQuery, @"\PhysicalDisk(*)\Avg. Disk sec/Transfer", IntPtr.Zero, out _cResp);
                    _scratchCap = 32 * 1024;
                    _scratchBuf = Marshal.AllocHGlobal((int)_scratchCap);
                    opened = true;
                }
            }

            if (!opened)
            {
                _initialReady.Set();
                return;
            }

            try
            {
                lock (_nativeLock)
                {
                    if (_disposed || _hQuery == IntPtr.Zero) return;
                    _ = PdhCollectQueryData(_hQuery);
                }

                await Task.Delay(150, token).ConfigureAwait(false);
                CollectAndPublish();
                _initialReady.Set();

                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(_intervalMs, token).ConfigureAwait(false);
                    if (Environment.TickCount64 - Interlocked.Read(ref _lastReadTickMs) > 30000L)
                    {
                        continue;
                    }
                    CollectAndPublish();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
            finally
            {
                _initialReady.Set();
            }
        }

        private void CollectAndPublish()
        {
            lock (_nativeLock)
            {
                if (_disposed || _hQuery == IntPtr.Zero) return;
                if (PdhCollectQueryData(_hQuery) != 0) { _latest = DiskPdhSnapshot.Empty; return; }

                var snap = new DiskPdhSnapshot();
                ReadCounter(_cActive, (name, val) =>
                {
                    double v = Math.Clamp(val, 0.0, 100.0);
                    if (string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase)) snap.TotalActivePercent = Math.Round(v, 1);
                    else GetOrCreate(snap, name).ActivePercent = Math.Round(v, 1);
                });
                ReadCounter(_cRead, (name, val) =>
                {
                    double mb = Math.Max(0.0, val / 1048576.0);
                    if (string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase)) snap.TotalReadMbPerSec = Math.Round(mb, 3);
                    else GetOrCreate(snap, name).ReadMbPerSec = Math.Round(mb, 3);
                });
                ReadCounter(_cWrite, (name, val) =>
                {
                    double mb = Math.Max(0.0, val / 1048576.0);
                    if (string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase)) snap.TotalWriteMbPerSec = Math.Round(mb, 3);
                    else GetOrCreate(snap, name).WriteMbPerSec = Math.Round(mb, 3);
                });
                ReadCounter(_cResp, (name, val) =>
                {
                    double ms = Math.Max(0.0, val * 1000.0);
                    if (string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase)) snap.TotalAvgResponseMs = Math.Round(ms, 2);
                    else GetOrCreate(snap, name).AvgResponseMs = Math.Round(ms, 2);
                });

                snap.SampleTickMs = Environment.TickCount64;
                _latest = snap;
            }
        }

        private static DiskInstanceMetric GetOrCreate(DiskPdhSnapshot snap, string name)
        {
            if (!snap.ByInstance.TryGetValue(name, out var m))
            {
                m = new DiskInstanceMetric();
                snap.ByInstance[name] = m;
            }
            return m;
        }

        private void ReadCounter(IntPtr hCounter, Action<string, double> onItem)
        {
            if (hCounter == IntPtr.Zero) return;
            uint bufSize = _scratchCap;
            uint status = PdhGetFormattedCounterArrayW(hCounter, PDH_FMT_DOUBLE, ref bufSize, out uint count, _scratchBuf);
            if (status == PDH_MORE_DATA && bufSize > _scratchCap && bufSize <= 16 * 1024 * 1024)
            {
                var newCapacity = checked(bufSize + 16384);
                var replacement = Marshal.AllocHGlobal(checked((int)newCapacity));
                var previous = _scratchBuf;
                _scratchBuf = replacement;
                _scratchCap = newCapacity;
                Marshal.FreeHGlobal(previous);
                bufSize = _scratchCap;
                status = PdhGetFormattedCounterArrayW(hCounter, PDH_FMT_DOUBLE, ref bufSize, out count, _scratchBuf);
            }
            if (status != 0 || count == 0) return;

            int itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM_W>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM_W>(IntPtr.Add(_scratchBuf, i * itemSize));
                uint cs = item.FmtValue.CStatus;
                if (cs != PDH_CSTATUS_VALID_DATA && cs != PDH_CSTATUS_NEW_DATA) continue;
                if (item.szName == IntPtr.Zero) continue;
                string? name = Marshal.PtrToStringUni(item.szName);
                if (string.IsNullOrEmpty(name)) continue;
                double val = item.FmtValue.doubleValue;
                if (double.IsNaN(val) || double.IsInfinity(val)) continue;
                onItem(name, val);
            }
        }

        public void Dispose()
        {
            try { _cts.Cancel(); } catch { }
            lock (_nativeLock)
            {
                if (_disposed) return;
                _disposed = true;
                if (_hQuery != IntPtr.Zero)
                {
                    try { PdhCloseQuery(_hQuery); } catch { }
                    _hQuery = IntPtr.Zero;
                }
                if (_scratchBuf != IntPtr.Zero)
                {
                    try { Marshal.FreeHGlobal(_scratchBuf); } catch { }
                    _scratchBuf = IntPtr.Zero;
                }
            }
            _cts.Dispose();
            _initialReady.Dispose();
        }
    }
}
