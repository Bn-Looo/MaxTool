namespace MaxTool.Core.Services;

public sealed record CapabilityEntry(string Id, string Label, CapStatus Status, string Provider, string Evidence, string Detail);
