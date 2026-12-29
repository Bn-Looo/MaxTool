namespace MaxTool.Core.Services;

public sealed class DiagnosticComponentEntry
{
	public string Name { get; set; } = string.Empty;


	public bool Installed { get; set; }

	public string Version { get; set; } = string.Empty;

}
