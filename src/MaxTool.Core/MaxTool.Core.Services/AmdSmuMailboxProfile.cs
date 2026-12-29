namespace MaxTool.Core.Services;

public sealed record AmdSmuMailboxProfile(AmdCpuCodeName CodeName, AmdSmuFamily Family, uint Mp1CmdReg, uint Mp1RspReg, uint Mp1Arg0Reg, uint PsmuCmdReg, uint PsmuRspReg, uint PsmuArg0Reg, uint CmdStapmLimit, uint CmdFastLimit, uint CmdSlowLimit, uint CmdSlowTime, uint CmdApuSlowLimit, uint CmdPsmuGfxClock, bool SupportsGfxClockLock);
