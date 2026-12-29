namespace MaxTool.Core.Services;

public sealed record HandheldDeviceSpec(string DeviceId, string Brand, string DisplayName, HandheldFanBackendKind FanBackend, int LpcIoSlot, ushort EnableReg, byte EnableVal, byte AutoVal, ushort EnableReg2, ushort SpeedReg, ushort SpeedReg2, ushort RpmReg, int SpeedMax, bool HasVerifiedFanWrite, string Note);
