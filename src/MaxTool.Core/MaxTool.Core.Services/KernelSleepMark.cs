using System;

namespace MaxTool.Core.Services;

public sealed record KernelSleepMark(int EventId, long RecordId, DateTime AtUtc, ulong? Boot, ulong? Scenario, bool? EnteredSleep, ulong? StandbyDurationUs, ulong? SleepDurationUs);
