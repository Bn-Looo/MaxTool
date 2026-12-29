using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class DiagnosticReportInput
{
	public string AppVersion { get; set; } = "0.6.3";


	public bool IsElevated { get; set; }

	public string OsVersion { get; set; } = Environment.OSVersion.VersionString;


	public string DisplayModel { get; set; } = string.Empty;


	public string DmiBoard { get; set; } = string.Empty;


	public string GpuName { get; set; } = string.Empty;


	public string CompatModeLabel { get; set; } = string.Empty;


	public string CpuName { get; set; } = string.Empty;


	public int DedicatedVramMb { get; set; }

	public double TotalRamGb { get; set; }

	public int ScreenWidth { get; set; }

	public int ScreenHeight { get; set; }

	public int RefreshRateHz { get; set; }

	public bool IsDynamicRefreshRate { get; set; }

	public bool HardwareServiceRunning { get; set; }

	public int HardwareDaemonVersion { get; set; }

	public bool SmuReady { get; set; }

	public bool EcReady { get; set; }

	public bool HardwareControlDegraded { get; set; }

	public string HardwareControlDegradedReason { get; set; } = string.Empty;


	public int HardwareConsecutiveControlFailures { get; set; }

	public int CurrentTdpWatts { get; set; }

	public double? HwStapmLimitWatts { get; set; }

	public string FanMode { get; set; } = "auto";


	public int FanRpm { get; set; }

	public bool GpdConnected { get; set; }

	public string GpdFirmwareX { get; set; } = string.Empty;


	public string GpdFirmwareK { get; set; } = string.Empty;


	public bool InterceptPhysicalMenuButton { get; set; } = true;


	public bool InterceptGuideMenuButton { get; set; }

	public string ActiveOptiScalerSlot { get; set; } = "OptiScalerNightly";


	public string DownloadMirrorPrefix { get; set; } = string.Empty;


	public string UserDataDirectory { get; set; } = string.Empty;


	public string LogsDirectory { get; set; } = string.Empty;


	public IReadOnlyList<DiagnosticComponentEntry> Components { get; set; } = Array.Empty<DiagnosticComponentEntry>();


	public IReadOnlyList<DiagnosticPluginEntry> Plugins { get; set; } = Array.Empty<DiagnosticPluginEntry>();


	public string? HardwareProbeSummary { get; set; }

	public string? UpdateLogTail { get; set; }
}
