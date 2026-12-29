namespace MaxTool.Core.Services;

public readonly record struct AmdCoMailboxSpec(bool SupportsCo, bool UseMp1, uint CmdAllCoreCo, uint CmdPerCoreCo, uint CmdReadCo, int CoreIndexShift, int CcdShift, uint ValueMask, string Note);
