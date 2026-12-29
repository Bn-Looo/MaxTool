using System.Collections.Generic;

namespace MaxTool.App.Native;

public sealed class GpuProbeResult
{
	public bool Detected { get; set; }

	public bool DriverLoaded { get; set; }

	public string DriverVersion { get; set; } = string.Empty;


	public string DeviceText { get; set; } = "—";


	public string LinkText { get; set; } = "—";


	public string DriverText { get; set; } = "—";


	public string StatusText { get; set; } = "未检测到外接显卡";


	public string BadgeKind { get; set; } = "idle";


	public bool NvmlReady { get; set; }

	public string NvmlError { get; set; } = string.Empty;


	public string SmiPath { get; set; } = string.Empty;


	public List<NvidiaGpuInfo> Gpus { get; set; } = new List<NvidiaGpuInfo>();


	public List<string> Notes { get; set; } = new List<string>();

}
