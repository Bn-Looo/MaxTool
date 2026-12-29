namespace MaxTool.App.Native;

public sealed class DisplayFlipMonitorStatus
{
	public ulong Adapter { get; set; }

	public uint VidPnSourceId { get; set; }

	public int Fps { get; set; }

	public int Width { get; set; }

	public int Height { get; set; }

	public int AgeMs { get; set; }

	public int ActiveLayers { get; set; }

	public uint SelectedLayer { get; set; }
}
