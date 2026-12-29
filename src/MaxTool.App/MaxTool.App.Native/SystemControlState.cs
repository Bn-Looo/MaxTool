using System;
using System.Collections.Generic;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class SystemControlState
{
	public HardwareDaemonStatus HardwareService { get; set; } = new HardwareDaemonStatus();


	public string ActiveOverlayBackend { get; set; } = "native";


	public int? RtssFpsLimit { get; set; }

	public bool RtssLimitToolRunning { get; set; }

	public bool RtssRunning { get; set; }

	public bool RtssInstalled { get; set; }

	public bool WifiRadioOff { get; set; }

	public bool WifiRadioSupported { get; set; }

	public int IsolatedProcessCount { get; set; }

	public bool SteadyEcoActive { get; set; }

	public string CpuTopologyHint { get; set; } = string.Empty;


	public string CpuTopologyBadge { get; set; } = string.Empty;


	public string CpuTopologyKind { get; set; } = "SingleCcdHomogeneous";


	public bool GpdXboxKeyboardAvailable { get; set; }

	public int[] GpuTempHistory { get; set; } = Array.Empty<int>();


	public int[] CpuTempHistory { get; set; } = Array.Empty<int>();


	public int[] FpsHistory { get; set; } = Array.Empty<int>();


	public int[] TempHistory { get; set; } = Array.Empty<int>();


	public int[] CpuUsageHistory { get; set; } = Array.Empty<int>();


	public int[] GpuUsageHistory { get; set; } = Array.Empty<int>();


	public int[] ApuWattsHistory { get; set; } = Array.Empty<int>();


	public double GpuPowerEstimatorKCpu { get; set; }

	public bool CpuPowerEstimateReady { get; set; }

	public double CpuPowerEstimateWatts { get; set; }

	public double GpuPowerMeasuredWatts { get; set; }

	public bool GpuPowerMeasured { get; set; }

	public string GpuSourceActive { get; set; } = "igpu";


	public bool GpuUsageValid { get; set; }


	public bool GpuTempValid { get; set; }


	public bool GfxClockValid { get; set; }


	public bool MemClockValid { get; set; }


	public bool VramValid { get; set; }


	public double GpuPowerEstimateFloorWatts { get; set; }

	public bool GpuPowerEstimateReady { get; set; }

	public double GpuPowerEstimateWatts { get; set; }

	public double? DiskTempC { get; set; }

	public int[] ScreenOutputHistory { get; set; } = Array.Empty<int>();


	public int ScreenOutputFps { get; set; }

	public string ScreenOutputSource { get; set; } = string.Empty;


	public long ScreenOutputObservedUnixMs { get; set; }

	public long ScreenOutputSequence { get; set; }

	public long ScreenOutputGeneration { get; set; }

	internal long ScreenOutputExpiresMs { get; set; } = -1L;


	public bool FrameGenHostActive { get; set; }

	public long SampleCapturedUnixMs { get; set; }

	public bool FrameGenHostBound { get; set; }

	public int FrameGenTargetPid { get; set; }

	public int FrameGenHostFps { get; set; }

	public double? FpsLow1 { get; set; }

	public double FrameTimeMs { get; set; }

	public int DesktopFps { get; set; }

	public int CurrentFps { get; set; }

	public int? ReportGameFps { get; set; }

	internal GamePerformanceSensors ReportSensors { get; set; }

	public int SharedVramTotalMb { get; set; }

	public int SharedVramUsedMb { get; set; }

	public int VramTotalMb { get; set; }

	public int VramUsedMb { get; set; }

	public int CpuTempC { get; set; }

	public int GpuSocTempC { get; set; }

	public int GpuTempC { get; set; }

	public string IgpuName { get; set; } = string.Empty;

	public int IgpuTempC { get; set; }

	public int IgpuSocTempC { get; set; }

	public int IgpuClockMhz { get; set; }

	public int IgpuMemClockMhz { get; set; }

	public double IgpuPowerWatts { get; set; }

	public int IgpuUsagePercent { get; set; }

	// Independent AMD integrated GPU sample, unaffected by monitoring source override (BE12).
	public bool IgpuUsageValid { get; set; }
	public bool IgpuClockValid { get; set; }
	public long IgpuTelemetryCapturedTickMs { get; set; }

	// Compatibility snapshot fields below are not used as an identity for TaskMgr multi-card enrichment.
	public long DgpuTelemetryCapturedTickMs { get; set; }
	public bool DgpuTempValid { get; set; }
	public bool DgpuPowerValid { get; set; }
	public bool DgpuClockValid { get; set; }
	public bool DgpuMemClockValid { get; set; }
	public bool DgpuUsageValid { get; set; }

	public string DgpuName { get; set; } = string.Empty;

	public int DgpuTempC { get; set; }

	public int DgpuClockMhz { get; set; }

	public int DgpuMemClockMhz { get; set; }

	public bool DgpuIsInternal { get; set; }

	public double DgpuPowerWatts { get; set; }

	public int DgpuUsagePercent { get; set; }

	public int CpuClockMhz { get; set; }

	public double NetDownBytesPerSec { get; set; }

	public double NetUpBytesPerSec { get; set; }

	public int MemClockMhz { get; set; }

	public int GfxClockMhz { get; set; }

	public int GpuUsagePercent { get; set; }

	public int ApuPowerWatts { get; set; }

	public bool ApuPowerValid { get; set; }

	public bool AdlAvailable { get; set; }

	public int ChargeEtaMinutes { get; set; }

	public int BatteryEtaMinutes { get; set; }

	public string PowerRuntimeMode { get; set; } = "battery";


	public bool IsBypassPower { get; set; }

	public int? EstimatedStandbyMinutes { get; set; }

	public double SystemDrawWatts { get; set; }

	public double? EstimatedChargerWatts { get; set; }

	public double VoltageVolts { get; set; }

	public double BatteryFullWh { get; set; }

	public double BatteryRemainingWh { get; set; }

	public DateTime BatteryObservationUtc { get; set; }

	public bool BatteryAcLineKnown { get; set; }

	public double BatteryDischargeWatts { get; set; }

	public double? BatteryPowerWatts { get; set; }

	public int BatteryPercent { get; set; }


	public bool BatteryPercentKnown { get; set; }

	public bool IsBatteryDischarging { get; set; }

	public bool IsCharging { get; set; }

	public bool HasBattery { get; set; }

	public bool BatteryPresenceKnown { get; set; }

	public long PeripheralBatteryGeneration { get; set; }

	public List<PeripheralBatteryItem> PeripheralBatteries { get; set; } = new List<PeripheralBatteryItem>();

	public bool IsAcOnline { get; set; }

	public int CpuMaxFreqMhz { get; set; }

	public string CpuBoostMode { get; set; } = string.Empty;

	public bool CpuBoostKnown { get; set; }

	public string CpuBoostState { get; set; } = "unknown";

	public string CpuBoostLastKnownMode { get; set; } = string.Empty;


	public bool IsMuted { get; set; }

	public int VolumePercent { get; set; } = 50;


	public int BrightnessPercent { get; set; } = 70;


	public bool BrightnessSupported { get; set; }

	public List<string> SupportedResolutions { get; set; } = new List<string>();


	public List<int> SupportedRefreshRates { get; set; } = new List<int>();


	public int DynamicCeilingHz { get; set; }

	public bool DynamicRefreshSupported { get; set; }

	public bool IsDynamicRefreshRate { get; set; }

	public int BaseRefreshRateHz { get; set; }

	public int RefreshRateHz { get; set; }

	public string DisplayModeVersion { get; set; } = string.Empty;


	public string DisplayApplyNote { get; set; } = string.Empty;


	public int ScreenHeight { get; set; }

	public int ScreenWidth { get; set; }

	public double UsedRamGb { get; set; }

	public double TotalRamGb { get; set; }

	public int CpuUsagePercent { get; set; }

	public string GpuName { get; set; } = string.Empty;


	public string CpuName { get; set; } = "AMD Ryzen APU";

}
