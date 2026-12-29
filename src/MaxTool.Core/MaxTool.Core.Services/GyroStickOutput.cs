namespace MaxTool.Core.Services;

public readonly record struct GyroStickOutput(short StickX, short StickY, double NormalizedX, double NormalizedY);
