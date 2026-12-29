using System;

namespace MaxTool.Core.Services;

public sealed record WakeEntry(string Id, string DeviceId, string Label, bool Original, bool Target, DateTimeOffset Saved, string Stage = "pending");
