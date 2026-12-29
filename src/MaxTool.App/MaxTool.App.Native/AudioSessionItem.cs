namespace MaxTool.App.Native;

public sealed class AudioSessionItem
{
	public int Pid { get; set; }

	public string AppId { get; init; } = string.Empty;


	public bool IsGame { get; set; }

	public string Selection { get; set; } = string.Empty;


	public bool Controllable { get; set; }

	public string ProcessName { get; set; } = string.Empty;


	public string DisplayName { get; set; } = string.Empty;


	public int VolumePercent { get; set; } = 100;


	public bool IsMuted { get; set; }

	public bool IsActive { get; set; }

	public bool IsSystemSounds { get; set; }
}
