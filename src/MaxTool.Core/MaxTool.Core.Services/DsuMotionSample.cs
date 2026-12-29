namespace MaxTool.Core.Services;

public readonly record struct DsuMotionSample(ulong TimestampMicroseconds, float AccelX, float AccelY, float AccelZ, float GyroPitchDegPerSec, float GyroYawDegPerSec, float GyroRollDegPerSec);
