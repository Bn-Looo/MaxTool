using System;
using System.Threading.Tasks;

namespace MaxTool.App.Native;

// Single-flight, read-only telemetry outside the EC/SMU lock. An old, slow
// result cannot become current after an auto-mode/suspend/session transition.
internal sealed class AsusFanThermalSampler
{
    private readonly object _gate=new();
    private readonly Func<(bool Known,int? Peak)>? _capture;
    private NvidiaGpuService? _reader;
    private long _generation,_lastStart=-10000;
    private bool _working,_active;
    private (long Tick,bool Known,int? Peak) _last;
    internal const long MaxAgeMs=3500;
    internal AsusFanThermalSampler(){}
    internal AsusFanThermalSampler(Func<(bool Known,int? Peak)> capture){_capture=capture;}
    private (bool Known,int? Peak) Capture()
    {
        // One NVML session per active control period. Retired on auto/suspend
        // without blocking EC/SMU. Only the single-flight worker owns this instance.
        if (_capture!=null) return _capture();
        _reader ??= new NvidiaGpuService();
        return (_reader.TryReadInternalFanTemperature(out int? peak),peak);
    }

    private void FinishCapture(long generation,long tick,(bool Known,int? Peak) value)
    {
        NvidiaGpuService? retire=null;
        lock(_gate)
        {
            if (_active && generation==_generation){ _last=(tick,value.Known,value.Peak); _working=false; return; }
            retire=_reader; _reader=null;
        }
        try { retire?.Dispose(); } catch {}
        finally { lock(_gate) _working=false; }
    }

    internal static (int Temp,bool RequireLive) Combine(int cpu,bool known,int? peak,long tick,long now)
    {
        if (!known || tick<=0 || now<tick || now-tick>MaxAgeMs) return (0,true);
        if (!peak.HasValue) return (cpu,false); // verified no internal NVIDIA GPU
        if (peak.Value<1 || peak.Value>150 || cpu<1 || cpu>115) return (0,true);
        return (Math.Min(115,Math.Max(cpu,peak.Value)),true);
    }
    internal (int Temp,bool RequireLive) Read(int cpu)
    {
        lock(_gate)
        {
            long now=Environment.TickCount64;
            _active=true;
            if (!_working && now-_lastStart>=1200)
            {
                _lastStart=now;
                _working=true;
                long generation=_generation;
                _=Task.Run(() =>
                {
                    (bool Known,int? Peak) value=(false,null);
                    try { value=Capture(); }
                    catch { }
                    finally { FinishCapture(generation,now,value); }
                });
            }
            return Combine(cpu,_last.Known,_last.Peak,_last.Tick,now);
        }
    }
    internal void Invalidate()
    {
        lock(_gate)
        {
            if (!_active) return;
            _active=false; _generation++; _last=default; _lastStart=-10000;
            if (!_working && _reader!=null)
            {
                _working=true;
                var retire=_reader; _reader=null;
                _=Task.Run(() => { try { retire.Dispose(); } catch {} finally { lock(_gate) _working=false; } });
            }
        }
    }
}
