using System;
using MaxTool.TaskMgr.Core.Native;

namespace MaxTool.TaskMgr.Core.Services
{
    /// <summary>
    /// 线程安全的共享 CPU 性能采样器（基于 NtQuerySystemInformation）。
    /// 主程序与任务管理器共用同一数据源与 250ms 最小采样间隔，避免两头差值互相干扰或百分比打架。
    /// </summary>
    public sealed class SharedCpuPerfSampler
    {
        public static SharedCpuPerfSampler Shared { get; } = new SharedCpuPerfSampler();

        private readonly object _lock = new object();
        private readonly int _logicalCount;
        private Win32Native.SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION[]? _prevPerf;
        private long _lastSampleTickMs;
        private double _lastTotalPercent;
        private double[] _lastCorePercents;
        private bool _hasComputedOnce;

        private SharedCpuPerfSampler()
        {
            _logicalCount = Math.Max(1, Environment.ProcessorCount);
            _lastCorePercents = new double[_logicalCount];
            try
            {
                _prevPerf = Win32Native.QueryProcessorPerformance(_logicalCount);
                _lastSampleTickMs = Environment.TickCount64;
            }
            catch
            {
                _prevPerf = null;
            }
        }

        public (double TotalPercent, double[] CorePercents) Sample(int minIntervalMs = 250)
        {
            lock (_lock)
            {
                long now = Environment.TickCount64;
                if (_hasComputedOnce && (now - _lastSampleTickMs) < minIntervalMs)
                {
                    return (_lastTotalPercent, (double[])_lastCorePercents.Clone());
                }

                try
                {
                    var curPerf = Win32Native.QueryProcessorPerformance(_logicalCount);
                    if (_prevPerf != null && curPerf.Length == _prevPerf.Length && curPerf.Length > 0)
                    {
                        var corePcts = new double[curPerf.Length];
                        double totalSum = 0;
                        bool anyDelta = false;
                        for (int i = 0; i < curPerf.Length; i++)
                        {
                            long idleD = curPerf[i].IdleTime - _prevPerf[i].IdleTime;
                            long totalD = (curPerf[i].KernelTime - _prevPerf[i].KernelTime) + (curPerf[i].UserTime - _prevPerf[i].UserTime);
                            double pct;
                            if (totalD > 0)
                            {
                                anyDelta = true;
                                pct = (1.0 - (double)idleD / totalD) * 100.0;
                            }
                            else
                            {
                                pct = i < _lastCorePercents.Length ? _lastCorePercents[i] : 0.0;
                            }
                            pct = Math.Clamp(pct, 0.0, 100.0);
                            corePcts[i] = Math.Round(pct, 1);
                            totalSum += pct;
                        }

                        if (anyDelta || !_hasComputedOnce)
                        {
                            _lastCorePercents = corePcts;
                            _lastTotalPercent = Math.Round(totalSum / curPerf.Length, 1);
                            _hasComputedOnce = true;
                        }
                    }
                    _prevPerf = curPerf;
                    _lastSampleTickMs = now;
                }
                catch
                {
                    // 保留上次缓存
                }

                return (_lastTotalPercent, (double[])_lastCorePercents.Clone());
            }
        }
    }
}
