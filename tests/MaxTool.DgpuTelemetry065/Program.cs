using MaxTool.App.Native;

static NvidiaGpuSensors Sample(string identity, uint bus, uint device, uint function, uint domain, int temp, double watts) => new()
{
    Name = "Same model NVIDIA GPU", Index = 0, AdapterIdentity = identity,
    AdapterPciDomain = domain, AdapterPciBus = bus, AdapterPciDevice = device, AdapterPciFunction = function,
    Ok = true, TempValid = true, TempC = temp, PowerValid = true, PowerW = watts,
    CoreValid = true, CoreClockMhz = 0, MemClockValid = false, MemClockMhz = 9999
};
int count = 0;
void Check(string label, bool ok) { if (!ok) throw new Exception(label); Console.WriteLine("PASS " + label); count++; }
var first = Sample("GPU-A", 3, 0, 0, 0, 35, 0);
var second = Sample("GPU-B", 4, 0, 0, 0, 70, 113);
var samples = new[]{first,second};
DgpuTelemetryReading? Select(NvidiaGpuSensors[] rows, ulong luid = 100, uint bus = 3, long capture = 10000, long now = 10100, long sampleRevision = 7, long currentRevision = 7) =>
    DgpuTelemetryContract.Select(rows,luid,new DgpuPciAddress(bus,0,0),capture,now,sampleRevision,currentRevision);
var a = Select(samples);var b = Select(samples,101,4);
Check("two same-name cards use unique PCI identity, not name/index", a?.AdapterIdentity == "GPU-A" && b?.AdapterIdentity == "GPU-B" && a?.TemperatureC == 35 && b?.TemperatureC == 70);
Check("real zero watts/clock retained when marked valid", a?.PowerWatts == 0 && a?.CoreClockMhz == 0);
Check("unsupported field does not invent zero or reuse the stale value", a?.MemClockMhz == null);
Check("one physical LUID absent => no data", Select(samples,0) == null);
Check("different PCI target => no data", Select(samples,bus:5) == null);
Check("expired sample => no data", Select(samples,now:12001) == null);
Check("future/unknown clock => no data", Select(samples,now:9999) == null && Select(samples,capture:0) == null);
Check("topology revision changed => no data", Select(samples,currentRevision:8) == null);
Check("exact TTL boundary valid", Select(samples,now:12000) != null);
second.AdapterPciBus = null; Check("unverified PCI identity cannot guess unique match", Select(samples) == null); second.AdapterPciBus = 4;
second.AdapterIdentity = "GPU-A"; Check("duplicate verified identity refused", Select(samples) == null); second.AdapterIdentity = "GPU-B";
second.AdapterPciBus = 3; second.AdapterPciDomain = 1; Check("indistinguishable segment tuple refused", Select(samples) == null); second.AdapterPciBus = 4; second.AdapterPciDomain = 0;
first.AdapterPciDomain = 1; Check("unmatched PCI domain not assumed zero", Select(samples) == null); first.AdapterPciDomain = 0;
first.Ok = false; Check("invalid actual target refused", Select(samples) == null);first.Ok=true;
first.PowerW = double.NaN;first.TempC=200;first.CoreClockMhz=-1;var bad=Select(samples);
Check("nonfinite/unreasonable individual fields remain unknown", bad!=null && bad.PowerWatts==null && bad.TemperatureC==null && bad.CoreClockMhz==null);
Check("no samples => no telemetry", Select(Array.Empty<NvidiaGpuSensors>()) == null);
var map = new Dictionary<ulong,DgpuPciAddress>() {{100,new(3,0,0)},{101,new(4,0,0)}};
Check("full NVIDIA DXGI and NVML populations must agree", DgpuTelemetryContract.MatchesTopology(samples,map));
Check("one missing NVIDIA board refuses enrichment", !DgpuTelemetryContract.MatchesTopology(new[]{first},map));
map[101]=new(3,0,0); Check("two physical LUIDs mapped to same PCI tuple rejected", !DgpuTelemetryContract.MatchesTopology(samples,map));
map[101]=new(4,0,0);second.AdapterPciDomain=1;Check("domain not observable from Windows adapter address is rejected", !DgpuTelemetryContract.MatchesTopology(samples,map));
Console.WriteLine($"D03 CPU ONLY {count}/{count} PASS; no driver calls");
