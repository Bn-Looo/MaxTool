using System;
using System.Text.RegularExpressions;

namespace MaxTool.Core.Services;

/// <summary>
/// One confirmed integrated-GPU observation. Never infer a reading from a selected
/// display GPU, missing ADL slot, unsupported clock controls, or wall-clock time.
/// </summary>
public readonly record struct IgpuFloatTelemetry(int UsagePercent, int ClockMhz)
{
    // The caller reads this immediately before evaluating the float controller.
    // Missing/expired samples never enter its low-load hysteresis.
    public const long MaxAgeMs = 3000;

    private static readonly Regex KnownIntegratedRadeon = new(
        @"\b(?:8060S|8050S|8040S|890M|880M|860M|780M|760M|740M|680M|660M)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex KnownIntegratedVega = new(
        @"\bVega\s+(?:3|6|7|8|10|11)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsUnambiguousAmdIntegratedAdapter(string? adapterName, int physicalAmdCount, bool enumerationComplete)
    {
        if (!enumerationComplete || physicalAmdCount != 1 || string.IsNullOrWhiteSpace(adapterName))
            return false;
        // ADL exposes AMD PMLog indices, not a stable mapping from DXGI's LUID.
        // More than one AMD adapter or an unrecognised label is therefore UNKNOWN,
        // rather than permission to clock an APU using discrete-card telemetry.
        if (!adapterName.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
            Regex.IsMatch(adapterName, @"\b(?:RX|Pro|Instinct)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return false;
        return KnownIntegratedRadeon.IsMatch(adapterName) ||
            (adapterName.Contains("Graphics", StringComparison.OrdinalIgnoreCase) && KnownIntegratedVega.IsMatch(adapterName));
    }

    public static bool IsUsageReadingValid(bool slotSupported, int rawValue) =>
        slotSupported && rawValue >= 0 && rawValue <= 100;

    // A supported 0 can be a real power-gated clock. Unknown and invalid ranges are
    // kept separate; the float controller owns its ordinary min/max clamp.
    public static bool IsClockReadingValid(bool slotSupported, int rawValue) =>
        slotSupported && rawValue >= 0 && rawValue <= 10000;

    public static bool TryCreate(bool clockSupported, string? mode, bool usageValid, bool clockValid,
        int usagePercent, int clockMhz, long sampleTickMs, long nowTickMs, out IgpuFloatTelemetry telemetry)
    {
        telemetry = default;
        if (!clockSupported || !string.Equals(mode, "float", StringComparison.OrdinalIgnoreCase) ||
            !IsUsageReadingValid(usageValid, usagePercent) || !IsClockReadingValid(clockValid, clockMhz) ||
            sampleTickMs <= 0 || nowTickMs < sampleTickMs || nowTickMs - sampleTickMs > MaxAgeMs)
            return false;

        telemetry = new IgpuFloatTelemetry(usagePercent, clockMhz);
        return true;
    }
}
