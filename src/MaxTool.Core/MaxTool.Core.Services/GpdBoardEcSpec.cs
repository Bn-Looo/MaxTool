namespace MaxTool.Core.Services;

public sealed record GpdBoardEcSpec(string ModelId, string DisplayName, string MatchedBoardToken, GpdEcFamily EcFamily, GpdEcControlLevel ControlLevel, int LpcIoSlot, byte AddrPort, byte DataPort, ushort ManualEnableReg, ushort RpmReg, ushort PwmWriteReg, int PwmMax, bool DualFan, bool HasWm2PwmCtrRegs, bool HasExternalFan = false);
