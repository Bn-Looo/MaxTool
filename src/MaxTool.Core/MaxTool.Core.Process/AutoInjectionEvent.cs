namespace MaxTool.Core.Process;

public sealed record AutoInjectionEvent(string GameId, string GameTitle, bool Success, string Message);
