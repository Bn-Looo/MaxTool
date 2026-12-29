namespace MaxTool.Core.Services;

public readonly record struct PowerWriteTicket(long Sequence, long Epoch, PowerWriteScope Scope, TdpPowerTarget Target);
