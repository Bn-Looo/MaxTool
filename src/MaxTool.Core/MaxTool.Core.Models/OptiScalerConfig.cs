namespace MaxTool.Core.Models;

public sealed class OptiScalerConfig
{
	public string ProxyDllName { get; set; } = "auto";


	public string SrMode { get; set; } = "fsr4_int8";


	public string Dx12Upscaler { get; set; } = "ffx";


	public string Dx11Upscaler { get; set; } = "ffx_12";


	public string VulkanUpscaler { get; set; } = "ffx_12";


	public string FgType { get; set; } = "xefg";


	public string FgInputMode { get; set; } = "auto";


	public bool EnableOptiPatcher { get; set; } = true;


	public bool EnableFakenvapi { get; set; } = true;


	public bool SpoofDxgi { get; set; } = true;


	public int DxgiVramGb { get; set; }

	public string SpoofedVendorId { get; set; } = "auto";


	public string SpoofedDeviceId { get; set; } = "auto";


	public string SpoofedGpuName { get; set; } = string.Empty;


	public bool StreamlineSpoofing { get; set; } = true;


	public string ShortcutKeyHex { get; set; } = "0x2D";


	public bool EnableFsr4Int8Hint { get; set; } = true;


	public bool Fsr4Watermark { get; set; }

	public int FramerateLimit { get; set; }

	public string VsyncMode { get; set; } = "on";


	public int XeFgMultiplier { get; set; } = 2;


	public bool XeFgDynamicMfg { get; set; }

	public int XeFgDynamicTargetFps { get; set; }

	public bool SharpnessEnabled { get; set; }

	public double Sharpness { get; set; } = 0.4;


	public string UpscaleQualityOverride { get; set; } = "auto";


	public string HudFixMode { get; set; } = "auto";


	public string MipmapBiasOverride { get; set; } = "auto";


	public string FgShortcutKeyHex { get; set; } = "0x23";


	public bool ShowOpMiniFps { get; set; }

	public OptiScalerConfig Clone()
	{
		return (OptiScalerConfig)MemberwiseClone();
	}
}
