namespace MaxTool.Core.Services;

public readonly record struct GyroMouseOutput(int Dx, int Dy, double FilteredYawDegPerSec, double FilteredPitchDegPerSec, double FilteredRollDegPerSec);
