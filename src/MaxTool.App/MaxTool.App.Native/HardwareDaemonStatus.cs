using System;
using System.Text.Json.Serialization;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class HardwareDaemonStatus
{
	public int DaemonVersion { get; set; }

	// Actual APU service power context, not the selected GPU monitor or NVIDIA dock.
	public string? TdpWriteContext { get; set; }
	public bool? TdpWriteOnAc { get; set; }

	public bool ServiceInstalled { get; set; }

	public bool ServiceRunning { get; set; }

	public bool PawnIoInstalled { get; set; }

	public bool SmuReady { get; set; }

	public string Transport { get; set; } = "unknown";


	public int? Fan1RpmReadback { get; set; }

	public int? Fan2RpmReadback { get; set; }

	public DateTime? FanRpmSampleUtc { get; set; }

	public int? FanDutyReadbackPercent { get; set; }

	public DateTime? FanDutySampleUtc { get; set; }

	public bool EcReady { get; set; }

	public string DmiBoard { get; set; } = string.Empty;


	public int AppliedTdpWatts { get; set; } = 40;


	public int AppliedSlowWatts { get; set; } = 45;


	public int AppliedFastWatts { get; set; } = 50;


	public bool TdpLockActive { get; set; }

	public string PmTableVersion { get; set; } = string.Empty;


	public DateTime? TdpReadbackUtc { get; set; }

	public TdpChannelWrites? TdpWrites { get; set; }

	public double? HwStapmLimitWatts { get; set; }

	public double? HwSlowLimitWatts { get; set; }

	public double? HwFastLimitWatts { get; set; }

	public int CpuTempC { get; set; }

	public double? CpuPackagePowerWatts { get; set; }

	public string FanMode { get; set; } = "auto";


	public string FanControlLease { get; set; } = string.Empty;


	public string FanAutoEvidence { get; set; } = "unknown";


	public string FanCommandState { get; set; } = "unknown";


	public int ManualFanPercent { get; set; } = 55;


	public int FanRpm { get; set; }

	public int Fan2Rpm { get; set; }

	public int AppliedFanPwm { get; set; }

	public int AppliedFanPercent { get; set; }

	public int FanRiseDelaySeconds { get; set; }

	public bool ExternalFanSupported { get; set; }

	public bool ExternalFanControl { get; set; }

	public string ExternalFanMode { get; set; } = "off";


	public int ExternalFanPercent { get; set; } = 50;


	public bool GpdServiceExists { get; set; }

	public bool GpdServiceRunning { get; set; }

	public int HudFps { get; set; }

	public int HudPid { get; set; }

	public double HudFrameMs { get; set; }

	public double? HudLow { get; set; }

	public int DesktopFps { get; set; }

	public bool DesktopMode { get; set; }

	public int FpsTargetPid { get; set; }

	public int CurrentFps { get; set; }

	public double FrameTimeMs { get; set; }

	public int FpsPid { get; set; }

	public bool GameFpsSampleValid { get; set; }

	public string GameFpsSource { get; set; } = string.Empty;


	public string GameFpsStream { get; set; } = string.Empty;


	public long GameFpsSampleStamp { get; set; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public GamePresentSummary? NativeGamePresentSummary { get; set; }

	public int GameFpsSampleAgeMs { get; set; } = -1;


	public long GameFpsObservedAtMs { get; set; } = -1L;


	public string GameFpsState { get; set; } = "unavailable";


	public string HudFpsSource { get; set; } = string.Empty;


	public string HudFpsProcessName { get; set; } = string.Empty;


	internal long HudReceivedAtMs { get; } = Environment.TickCount64;


	public double? FpsLow1 { get; set; }

	public string LastError { get; set; } = string.Empty;


	public string SmuChannel { get; set; } = string.Empty;


	public string CpuVendor { get; set; } = string.Empty;


	public string AmdCpuCodeName { get; set; } = string.Empty;


	public string AmdCpuFamily { get; set; } = string.Empty;


	public string HandheldBrand { get; set; } = string.Empty;


	public string FanBackend { get; set; } = string.Empty;


	public bool ControlDegraded { get; set; }

	public string ControlDegradedReason { get; set; } = string.Empty;


	public int ConsecutiveControlFailures { get; set; }

	public int AppliedIgpuClockMhz { get; set; }

	public bool IgpuClockSupported { get; set; }

	public bool? UndervoltSupported { get; set; }

	public bool UndervoltProbed { get; set; }

	public string UndervoltBackend { get; set; } = "none";


	public string UndervoltReason { get; set; } = string.Empty;


	public string AppliedUndervoltSummary { get; set; } = string.Empty;


	public bool UndervoltReadbackVerified { get; set; }

	public int FrameGenHostFps { get; set; }

	public int FrameGenHostPid { get; set; }

	public int FrameGenHostSampleAgeMs { get; set; } = -1;


	public long FrameGenHostObservedAtMs { get; set; } = -1L;


	public bool FrameGenHostActive { get; set; }

	public DisplayFlipMonitorStatus[] DisplayFlips { get; set; } = Array.Empty<DisplayFlipMonitorStatus>();


	internal long HudDisplayExpiry(long now)
	{
		if (HudPid <= 4 || HudFps <= 0 || now < HudReceivedAtMs)
		{
			return -1L;
		}
		if (HudFpsSource == "global-etw")
		{
			long num = HudReceivedAtMs + 1500;
			if (now > num)
			{
				return -1L;
			}
			return num;
		}
		string hudFpsSource = HudFpsSource;
		bool flag = ((hudFpsSource == "etw" || hudFpsSource == "rtss") ? true : false);
		if (!flag || HudFpsSource != GameFpsSource || HudPid != FpsPid || HudFps != CurrentFps || !HasFreshGameFps(now))
		{
			return -1L;
		}
		return GameFpsObservedAtMs + 2500;
	}

	public bool HasFreshGameFps(long now)
	{
		if (GameFpsSampleValid && CurrentFps > 0 && FpsPid > 4 && GameFpsObservedAtMs >= 0 && now >= GameFpsObservedAtMs)
		{
			return now - GameFpsObservedAtMs <= 2500;
		}
		return false;
	}
}
