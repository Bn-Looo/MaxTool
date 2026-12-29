using System;
using System.Collections.Generic;

namespace MaxTool.Core.Diagnostics;

public sealed class DiagnosticBundleRequest
{
	public string AppVersion { get; set; } = "";


	public string Report { get; set; } = "";


	public string HardwareProbe { get; set; } = "";


	public string AdaptationReport { get; set; } = "";


	public string EnvironmentReport { get; set; } = "";


	public string QuickSummary { get; set; } = "";


	public string SystemEvents { get; set; } = "";


	public string RecentSpikesReport { get; set; } = "";


	public string ConflictSnapshot { get; set; } = "";


	public string FrontendErrorsJson { get; set; } = "";


	public IReadOnlyList<DiagnosticBundleLog> Logs { get; set; } = Array.Empty<DiagnosticBundleLog>();


	public string? SettingsJsonPath { get; set; }

	public string? OutputDirectory { get; set; }
}
