using System.Runtime.CompilerServices;

namespace MaxTool.App.Native;

public sealed record GamepadInputSnapshot(bool Connected, ushort Buttons, byte LeftTrigger, byte RightTrigger, short ThumbLX, short ThumbLY, short ThumbRX, short ThumbRY)
{
	public int PhysicalSlotMask { get; init; }

	public int PhysicalCount { get; init; }

	public long SampleTick { get; init; }

	public long ConnectionEpoch { get; init; }

	public static readonly GamepadInputSnapshot Empty = new GamepadInputSnapshot(Connected: false, 0, 0, 0, 0, 0, 0, 0);

	[CompilerGenerated]
	private GamepadInputSnapshot(GamepadInputSnapshot original)
	{
		Connected = original.Connected;
		Buttons = original.Buttons;
		LeftTrigger = original.LeftTrigger;
		RightTrigger = original.RightTrigger;
		ThumbLX = original.ThumbLX;
		ThumbLY = original.ThumbLY;
		ThumbRX = original.ThumbRX;
		ThumbRY = original.ThumbRY;
		PhysicalSlotMask = original.PhysicalSlotMask;
		PhysicalCount = original.PhysicalCount;
		SampleTick = original.SampleTick;
		ConnectionEpoch = original.ConnectionEpoch;
	}
}
