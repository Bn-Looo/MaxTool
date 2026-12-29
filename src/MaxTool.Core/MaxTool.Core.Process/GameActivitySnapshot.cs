namespace MaxTool.Core.Process;

public sealed record GameActivitySnapshot(GameActivityState State, string? GameId, int ProcessId, long StartTimeUtcTicks, string? ExecutablePath, bool IsForeground, long Generation);
