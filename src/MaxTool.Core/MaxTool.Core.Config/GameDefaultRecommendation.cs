using MaxTool.Core.Models;

namespace MaxTool.Core.Config;

public sealed class GameDefaultRecommendation
{
	public string Mode { get; init; } = "op";


	public string PresetId { get; init; } = "strix-halo-quality";


	public OptiScalerConfig Config { get; init; } = new OptiScalerConfig();


	public bool PreferOptiPatcher { get; init; }

	public bool CommunityMatched { get; init; }

	public string? CommunityNoteShort { get; init; }
}
