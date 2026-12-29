namespace MaxTool.Core.Services;

public sealed record SteadyEcoPowerOptions(bool EnableCpuCoreEco, bool EnablePeripheralEco, int CpuEppIndex, CpuTopologyKind TopologyKind, bool IsOnlineAntiCheatGame);
