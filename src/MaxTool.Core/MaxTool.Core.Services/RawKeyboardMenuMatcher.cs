namespace MaxTool.Core.Services;

public static class RawKeyboardMenuMatcher
{
	public const ushort RiKeyBreak = 1;

	public const ushort VkF13 = 124;

	public const ushort ScanF13 = 100;

	public static bool IsF13KeyDown(ushort virtualKey, ushort scanCode, ushort eventFlags)
	{
		if (((uint)eventFlags & (true ? 1u : 0u)) != 0)
		{
			return false;
		}
		return virtualKey switch
		{
			255 => scanCode == 100, 
			124 => true, 
			_ => false, 
		};
	}
}
