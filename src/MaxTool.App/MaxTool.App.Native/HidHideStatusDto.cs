namespace MaxTool.App.Native;

public sealed class HidHideStatusDto
{
	public bool Installed { get; set; }

	public bool CliAvailable { get; set; }

	public bool IsElevated { get; set; }

	public bool CloakActive { get; set; }

	public int HiddenCount { get; set; }

	public string StatusText { get; set; } = string.Empty;

}
