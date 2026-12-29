namespace MaxTool.Core.Models;

public sealed class CustomHotkeyBinding
{
	public string Id { get; set; } = "";


	public string Label { get; set; } = "";


	public HotkeyBinding Hotkey { get; set; } = new HotkeyBinding();


	public string TargetPath { get; set; } = "";

}
