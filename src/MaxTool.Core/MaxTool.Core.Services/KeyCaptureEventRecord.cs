namespace MaxTool.Core.Services;

public sealed record KeyCaptureEventRecord(long OffsetMs, string Channel, string Summary, string RawHex, bool WouldTriggerQam);
