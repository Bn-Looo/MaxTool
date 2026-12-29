namespace MaxTool.Core.Services;

public readonly record struct AudioHapticsMotorOutput(ushort LeftMotor, ushort RightMotor, double LowBandEnergy, double HighBandEnergy);
