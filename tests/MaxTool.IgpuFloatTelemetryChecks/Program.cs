using MaxTool.Core.Services;
using MaxTool.App.Native;

int count = 0;
void Check(string name, bool success)
{
    if (!success) throw new InvalidOperationException("FAIL " + name);
    Console.WriteLine("PASS " + name);
    count++;
}

bool Admit(int usage = 55, int clock = 1600, bool supported = true, string? mode = "float",
    bool usageValid = true, bool clockValid = true, long captured = 10000, long now = 11000)
    => IgpuFloatTelemetry.TryCreate(supported, mode, usageValid, clockValid, usage, clock, captured, now, out _);

// Physical identity is independent of whichever GPU the monitor is displaying.
Check("8060S single AMD", IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon 8060S Graphics", 1, true));
Check("780M integrated", IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon(TM) 780M Graphics", 1, true));
Check("Vega 8 integrated", IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon Vega 8 Graphics", 1, true));
Check("NVIDIA rejected", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("NVIDIA GeForce RTX 5070 Ti Laptop GPU", 0, true));
Check("NVIDIA cannot impersonate 8060S", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("NVIDIA RTX 8060S", 1, true));
Check("AMD dGPU rejected", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon RX 7900 XTX", 1, true));
Check("discrete Vega cannot impersonate apu", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon RX Vega 8 Graphics", 1, true));
Check("generic unknown Radeon rejected", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon(TM) Graphics", 1, true));
Check("ambiguous multiple AMD physical rejected", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon 8060S Graphics", 2, true));
Check("incomplete DXGI enumeration rejected", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon 8060S Graphics", 1, false));
Check("empty name rejected", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter(null, 1, true));
Check("substring name rejected", !IgpuFloatTelemetry.IsUnambiguousAmdIntegratedAdapter("AMD Radeon 1780MX", 1, true));

// Unsupported sample fields are never made valid by the ADL-open flag or clamped display value.
var missing = new AmdTelemetrySnapshot { Available = true };
Check("ADL open without successful sensor leaves tick unknown", !missing.IgpuUsageValid && !missing.IgpuClockValid && missing.IgpuTelemetryCapturedTickMs == 0);
Check("unsupported zero usage rejected", !IgpuFloatTelemetry.IsUsageReadingValid(false, 0));
Check("supported actual zero usage accepted", IgpuFloatTelemetry.IsUsageReadingValid(true, 0));
Check("supported 100% usage accepted", IgpuFloatTelemetry.IsUsageReadingValid(true, 100));
Check("out-of-range raw usage rejected before clamp", !IgpuFloatTelemetry.IsUsageReadingValid(true, 101));
Check("negative raw usage rejected before clamp", !IgpuFloatTelemetry.IsUsageReadingValid(true, -1));
Check("unsupported zero clock rejected", !IgpuFloatTelemetry.IsClockReadingValid(false, 0));
Check("supported power-gated zero clock accepted", IgpuFloatTelemetry.IsClockReadingValid(true, 0));
Check("negative raw clock rejected", !IgpuFloatTelemetry.IsClockReadingValid(true, -1));
Check("absurd raw clock rejected", !IgpuFloatTelemetry.IsClockReadingValid(true, 10001));
Check("partial usage valid alone rejected", !Admit(clockValid: false));
Check("partial clock valid alone rejected", !Admit(usageValid: false));
Check("unsupported hardware never admitted", !Admit(supported: false));
Check("auto mode not a float observation", !Admit(mode: "auto"));
Check("fixed mode not a float observation", !Admit(mode: "fixed"));
Check("null mode rejected", !Admit(mode: null));
Check("genuine usage and clock zero both accepted", Admit(0, 0));
Check("unknown monotonic time rejected", !Admit(captured: 0));
Check("negative capture rejected", !Admit(captured: -1));
Check("future capture rejected", !Admit(captured: 12000));
Check("future now negative rejected", !Admit(now: -1));
Check("fresh boundary exact", Admit(now: 13000));
Check("stale by one millisecond rejected", !Admit(now: 13001));
Check("extreme age overflow safe", !Admit(captured: 1, now: long.MaxValue));
Check("invalid clock gate refuses display fallback", !Admit(clock: 10001));
Check("valid percent/clock passes", Admit());

// Exercise actual existing float algorithm, injected observations ONLY.
var start = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
var curve = new IgpuDynamicFloatController();
(int calls, int? target) FromSample(int iUsage, int iClock, bool iUsageValid, bool iClockValid,
    int displayGpuUsage, int displayGpuClock, DateTime at, long captured, long now)
{
    // Display/selected GPU source is intentionally NOT fed into the actual policy.
    // Simulates an eGPU selected at 100% while the iGPU is genuinely idle.
    _ = displayGpuUsage; _ = displayGpuClock;
    if (!IgpuFloatTelemetry.TryCreate(true, "float", iUsageValid, iClockValid, iUsage, iClock,
        captured, now, out var igpu))
        return (0, null);
    var v = curve.Evaluate(at, igpu.UsagePercent, 1000, 2900, igpu.ClockMhz);
    return (1, v.ShouldApply ? v.TargetMhz : null);
}
var first = FromSample(0, 1600, true, true, 99, 2500, start, 10000, 10000);
Check("EGPU high load no effect on initial iGPU observed target", first == (1, 1600));
var low1 = FromSample(0, 1600, true, true, 99, 2500, start.AddSeconds(2), 12000, 12000);
Check("real low sample 1 holds", low1 == (1, null));
var invalid = FromSample(0, 0, false, false, 0, 0, start.AddSeconds(3), 0, 13000);
Check("no sample calls no Evaluate or write", invalid == (0, null) && curve.CurrentTargetMhz == 1600);
var low2 = FromSample(0, 1600, true, true, 99, 2500, start.AddSeconds(4), 14000, 14000);
Check("two real low samples decrease iGPU despite busy eGPU", low2 == (1, 1500));
var high = FromSample(99, 1500, true, true, 0, 0, start.AddSeconds(6), 16000, 16000);
Check("high real iGPU sample increases despite idle eGPU", high == (1, 1600));
var stale = FromSample(0, 1000, true, true, 99, 2500, start.AddSeconds(9), 16000, 20000);
Check("stale sample calls no Evaluate or write", stale == (0, null) && curve.CurrentTargetMhz == 1600);
curve.Reset();
var unsupported = FromSample(0, 0, false, false, 100, 2600, start, 0, 20000);
Check("unknown startup source cannot initialize midpoint or write", unsupported == (0, null) && curve.CurrentTargetMhz == 0);
Check("fixed table unchanged", IgpuClockCatalog.RecommendClockForTdp(IgpuClockCatalog.Match("AMD Radeon 8060S", "Ryzen AI Max+ 395"), 60) == 2500);
Check("auto name remains normalized", IgpuClockCatalog.NormalizeMode("auto") == "auto");
Console.WriteLine($"IgpuFloatTelemetryChecks passed={count}; hardware_calls=0");
