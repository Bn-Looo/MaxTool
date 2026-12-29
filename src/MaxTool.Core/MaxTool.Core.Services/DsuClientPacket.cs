namespace MaxTool.Core.Services;

public readonly record struct DsuClientPacket(uint ClientId, uint MessageType, byte[] RequestedSlots, byte DataRequestFlags, byte DataRequestSlot, ulong DataRequestMac);
