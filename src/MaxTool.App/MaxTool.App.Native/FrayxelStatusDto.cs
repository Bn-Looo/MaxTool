using System.Collections.Generic;

namespace MaxTool.App.Native;

public sealed class FrayxelStatusDto
{
	public string TargetToken { get; set; } = "";


	public string TargetTitle { get; set; } = "";


	public string RunningToken { get; set; } = "";


	public bool Available { get; set; }

	public bool Running { get; set; }

	public bool Ready { get; set; }

	public int Multiplier { get; set; } = 2;


	public string Mode { get; set; } = "balanced";


	public string EffectiveMode { get; set; } = "balanced";


	public bool AdaptiveEnabled { get; set; }

	public int TargetFps { get; set; } = 120;


	public string GpuLuid { get; set; } = "";


	public bool SmartGuard { get; set; } = true;


	public bool HdrActive { get; set; }

	public double FlowMs { get; set; }

	public double FusionMs { get; set; }

	public bool AutoDowngraded { get; set; }

	public string SmartNotice { get; set; } = "";


	public string Hotkey { get; set; } = "Ctrl+Alt+F";


	public string LastError { get; set; } = string.Empty;


	public List<FrayxelGpuOption> AvailableGpus { get; set; } = new List<FrayxelGpuOption>();

}
