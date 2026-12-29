namespace MaxTool.App.Native;

public sealed class VirtualControllerStatusDto
{
	public bool Enabled { get; set; }

	public string Profile { get; set; } = "ps4";


	public bool SwapAbxyEffective { get; set; }

	public bool RawGyroActive { get; set; }

	public string TouchpadCombo { get; set; } = "back_start";


	public bool RumblePassthrough { get; set; } = true;


	public bool AutoHidHide { get; set; } = true;


	public bool BackKeysToDs4Touchpad { get; set; }

	public bool ViGEmInstalled { get; set; }

	public bool Connected { get; set; }

	public bool Settled { get; set; }

	public bool IsDualShock4 { get; set; }

	public bool IsSteamDeck { get; set; }

	public int? AssignedSlot { get; set; }

	public string ErrorText { get; set; } = string.Empty;


	public bool RumbleReceiving { get; set; }

	public HidHideStatusDto HidHide { get; set; } = new HidHideStatusDto();


	public SteamDeckComponentStatusDto SteamDeckComponent { get; set; } = new SteamDeckComponentStatusDto();

}
