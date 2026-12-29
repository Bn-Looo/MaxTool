namespace MaxTool.Core.Models;

public sealed class HotkeyBinding
{
	public uint Modifiers { get; set; }

	public uint VirtualKey { get; set; }

	public string DisplayText { get; set; } = "";


	public bool Enabled { get; set; } = true;

}
