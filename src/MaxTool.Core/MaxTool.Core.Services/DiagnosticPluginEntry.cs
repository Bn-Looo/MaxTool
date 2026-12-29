namespace MaxTool.Core.Services;

public sealed class DiagnosticPluginEntry
{
	public string Id { get; set; } = string.Empty;


	public string Name { get; set; } = string.Empty;


	public string Version { get; set; } = string.Empty;


	public bool Enabled { get; set; }

	public bool IsValid { get; set; }
}
