namespace MaxTool.Core.Services;

public static class GamepadComboRule
{
	public static bool IsGlobalCombo(ushort buttonMask)
	{
		return buttonMask != 0;
	}
}
