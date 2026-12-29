namespace MaxTool.Core.Services;

public readonly record struct GyroCalibrationUpdate(bool IsCalibrating, bool Completed, double Progress, double BiasX, double BiasY, double BiasZ, int SampleCount);
