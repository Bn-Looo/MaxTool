using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.App.Native;

internal readonly record struct DgpuPciAddress(uint Bus, uint Device, uint Function)
{
    internal bool IsValid => Bus <= 255 && Device <= 31 && Function <= 7;
}

internal sealed record DgpuTelemetryReading(
    ulong AdapterLuid, string AdapterIdentity, long CapturedTickMs, long TopologyRevision,
    double? TemperatureC, double? PowerWatts, int? CoreClockMhz, int? MemClockMhz);

// Pure identity/freshness/validity contract shared by live code and CPU-only fixtures.
internal static class DgpuTelemetryContract
{
    internal const long MaxAgeMs = 2000;
    internal static bool IsFresh(long capturedTick, long now, long sampleRevision, long currentRevision) =>
        capturedTick > 0 && now >= capturedTick && now - capturedTick <= MaxAgeMs && sampleRevision == currentRevision;

    internal static bool HasCompleteIdentity(IReadOnlyList<NvidiaGpuSensors> rows)
    {
        if (rows.Count == 0) return false;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.IsNullOrEmpty(row.AdapterIdentity) || !ids.Add(row.AdapterIdentity) ||
                !row.AdapterPciDomain.HasValue || !row.AdapterPciBus.HasValue || !row.AdapterPciDevice.HasValue || !row.AdapterPciFunction.HasValue ||
                !new DgpuPciAddress(row.AdapterPciBus.Value, row.AdapterPciDevice.Value, row.AdapterPciFunction.Value).IsValid)
                return false;
        }
        return true;
    }

    // Complete NVIDIA population agreement is required before enriching any one row: no adapter omitted by
    // one API can accidentally inherit the sensor values of a different adapter at the same tuple.
    internal static bool MatchesTopology(IReadOnlyList<NvidiaGpuSensors> rows, IReadOnlyDictionary<ulong,DgpuPciAddress> addresses)
    {
        if (rows.Count != addresses.Count || !HasCompleteIdentity(rows) || addresses.Keys.Any(x => x == 0) ||
            addresses.Values.Any(x => !x.IsValid) || addresses.Values.Distinct().Count() != addresses.Count) return false;
        return addresses.Values.All(a => rows.Count(r => r.AdapterPciDomain == 0 && r.AdapterPciBus == a.Bus &&
            r.AdapterPciDevice == a.Device && r.AdapterPciFunction == a.Function) == 1);
    }

    internal static DgpuTelemetryReading? Select(IReadOnlyList<NvidiaGpuSensors> rows, ulong luid, DgpuPciAddress target,
        long capturedTick, long now, long sampleRevision, long currentRevision)
    {
        if (luid == 0 || !target.IsValid || !IsFresh(capturedTick, now, sampleRevision, currentRevision) || !HasCompleteIdentity(rows)) return null;
        // Windows ADAPTERADDRESS does not expose the PCI segment/domain. Match only domain zero, and refuse an
        // equal tuple in any other segment rather than guessing the card by NVML index, name, or adapter order.
        var hits = rows.Where(x => x.AdapterPciBus == target.Bus && x.AdapterPciDevice == target.Device && x.AdapterPciFunction == target.Function).Take(2).ToArray();
        if (hits.Length != 1 || hits[0].AdapterPciDomain != 0 || !hits[0].Ok) return null;
        var row = hits[0];
        return new DgpuTelemetryReading(luid, row.AdapterIdentity, capturedTick, sampleRevision,
            row.TempValid && row.TempC >= 0 && row.TempC <= 150 ? row.TempC : null,
            row.PowerValid && double.IsFinite(row.PowerW) && row.PowerW >= 0 ? Math.Round(row.PowerW, 1) : null,
            row.CoreValid && row.CoreClockMhz >= 0 ? row.CoreClockMhz : null,
            row.MemClockValid && row.MemClockMhz >= 0 ? row.MemClockMhz : null);
    }
}
