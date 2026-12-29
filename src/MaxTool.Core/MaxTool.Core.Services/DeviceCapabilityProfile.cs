using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed record DeviceCapabilityProfile(string DisplayModel, string ShortGpuName, string HeaderSubtitle, string DmiManufacturer, string DmiProductName, string DmiBoard, string FullGpuName, bool IsGpdWin5, bool SupportsGpdBackKeys, bool SupportsEcFan, string CompatModeLabel)
{
	public string GpuVendor { get; init; } = string.Empty;


	public bool IsKnownHandheld { get; init; }

	public bool SupportsGpuTelemetry { get; init; }

	public IReadOnlyList<string> LimitedFeatures { get; init; } = Array.Empty<string>();


	public IReadOnlyList<string> DetectionTrace { get; init; } = Array.Empty<string>();

}
