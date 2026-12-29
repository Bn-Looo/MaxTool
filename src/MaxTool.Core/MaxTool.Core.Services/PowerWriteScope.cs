namespace MaxTool.Core.Services;

public readonly record struct PowerWriteScope(bool? OnAc, string? GameId, int GamePid, long GameGeneration, int Mode, long DeviceGeneration = 0L, string? TdpWriteContext = null);
