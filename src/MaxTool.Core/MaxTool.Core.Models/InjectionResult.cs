using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class InjectionResult
{
	public bool Success { get; set; }

	public bool Ok => Success;

	public string Message { get; set; } = string.Empty;


	public string? SelectedProxyDll { get; set; }

	public bool ConflictAvoided { get; set; }

	public string? ConflictNote { get; set; }

	public InjectionManifest? Manifest { get; set; }

	public List<string> Warnings { get; set; } = new List<string>();

}
