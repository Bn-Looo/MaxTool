namespace MaxTool.Core.Config;

public sealed record LogFgAlert(string GameId, bool FgFailed, string CurrentFg, string NextFg, string NextFgLabel, string Reason);
