namespace MaxTool.App.Native;

public readonly record struct GyroCalibrationResult(double BiasX, double BiasY, double BiasZ, int SampleCount);
