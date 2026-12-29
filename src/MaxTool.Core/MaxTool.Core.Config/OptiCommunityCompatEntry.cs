namespace MaxTool.Core.Config;

public sealed class OptiCommunityCompatEntry
{
	public string RawTitle { get; init; } = string.Empty;


	public string NormalizedTitle { get; init; } = string.Empty;


	public string WikiSlug { get; init; } = string.Empty;


	public bool IsWorking { get; init; }

	public bool IsNotWorking { get; init; }

	public bool SupportsOptiPatcher { get; init; }

	public string InputsText { get; init; } = string.Empty;


	public bool? ForceDxgiSpoof { get; init; }

	public string? PreferredProxyDll { get; init; }

	public bool ProxyOnlyForXbox { get; init; }

	public bool ForceHudFixTrue { get; init; }

	public bool AllFgBroken { get; init; }

	public bool FsrFgCrash { get; init; }

	public string RawNotes { get; init; } = string.Empty;

}
