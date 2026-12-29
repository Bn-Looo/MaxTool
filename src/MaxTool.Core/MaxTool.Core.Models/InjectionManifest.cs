using System;
using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class InjectionManifest
{
	public string GameId { get; set; } = string.Empty;


	public string GameTitle { get; set; } = string.Empty;


	public string TargetRenderDirectory { get; set; } = string.Empty;


	public string ProxyDllName { get; set; } = string.Empty;


	public string PresetId { get; set; } = string.Empty;


	public string? OptiScalerVersion { get; set; }

	public bool HasOptiPatcher { get; set; }

	public bool HasFakenvapi { get; set; }

	public bool HasMfgUnlocker { get; set; }

	public DateTimeOffset InjectedAtUtc { get; set; }

	public List<string> CreatedFiles { get; set; }

	public Dictionary<string, string> CreatedFileSha256 { get; set; }

	public List<BackedUpOriginalFile> BackedUpFiles { get; set; }

	public OptiScalerConfig AppliedConfig { get; set; }

	public InjectionManifest()
	{
		CreatedFiles = new List<string>();
		CreatedFileSha256 = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		BackedUpFiles = new List<BackedUpOriginalFile>();
		AppliedConfig = new OptiScalerConfig();
	}
}
