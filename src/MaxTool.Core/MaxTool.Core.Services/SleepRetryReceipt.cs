namespace MaxTool.Core.Services;

public sealed record SleepRetryReceipt(bool Armed, int TimeoutSeconds, int Attempts, string Outcome);
