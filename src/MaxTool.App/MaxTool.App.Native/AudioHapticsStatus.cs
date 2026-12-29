namespace MaxTool.App.Native;

public sealed record AudioHapticsStatus(bool Enabled, bool Running, int Intensity, int LowMinHz, int LowMaxHz, int HighMinHz, int HighMaxHz, ushort LastLeftMotor, ushort LastRightMotor, string LastError);
