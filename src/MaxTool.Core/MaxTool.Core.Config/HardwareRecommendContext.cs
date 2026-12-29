using System;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace MaxTool.Core.Config;

public sealed record HardwareRecommendContext(bool IsNvidiaRtx40Or50, bool IsAmdGpu, bool IsOnBatteryHandheld)
{
	private static readonly Regex Rtx4050Regex = new Regex("RTX\\s*(40|50)\\d{2}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	public static HardwareRecommendContext FromGpuName(string? gpuName, bool isOnBattery, bool isKnownHandheld, bool egpuConnected)
	{
		string text = gpuName ?? string.Empty;
		bool isNvidiaRtx40Or = Rtx4050Regex.IsMatch(text);
		bool isAmdGpu = text.Contains("AMD", StringComparison.OrdinalIgnoreCase) || text.Contains("Radeon", StringComparison.OrdinalIgnoreCase);
		bool isOnBatteryHandheld = isOnBattery && isKnownHandheld && !egpuConnected;
		return new HardwareRecommendContext(isNvidiaRtx40Or, isAmdGpu, isOnBatteryHandheld);
	}

	[CompilerGenerated]
	private HardwareRecommendContext(HardwareRecommendContext original)
	{
		IsNvidiaRtx40Or50 = original.IsNvidiaRtx40Or50;
		IsAmdGpu = original.IsAmdGpu;
		IsOnBatteryHandheld = original.IsOnBatteryHandheld;
	}
}
