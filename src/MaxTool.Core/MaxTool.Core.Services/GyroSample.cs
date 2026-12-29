namespace MaxTool.Core.Services;

public readonly record struct GyroSample(double PitchDegPerSec, double YawDegPerSec, double RollDegPerSec, double AccelX, double AccelY, double AccelZ, double DeltaSeconds);
