namespace MaxTool.Core.Services;

public readonly record struct DsuPadState(ushort ButtonsMask, byte LeftTrigger, byte RightTrigger, short ThumbLX, short ThumbLY, short ThumbRX, short ThumbRY);
