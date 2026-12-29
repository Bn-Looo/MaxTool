namespace MaxTool.Core.Models;

public sealed class InjectionPreset
{
	public string Id { get; set; } = string.Empty;


	public string Name { get; set; } = string.Empty;


	public string Subtitle { get; set; } = string.Empty;


	public string Description { get; set; } = string.Empty;


	public string RecommendedFor { get; set; } = string.Empty;


	public OptiScalerConfig Config { get; set; } = new OptiScalerConfig();

}
