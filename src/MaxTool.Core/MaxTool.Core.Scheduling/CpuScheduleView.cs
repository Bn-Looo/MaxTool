using System.Collections.Generic;

namespace MaxTool.Core.Scheduling;

public sealed record CpuScheduleView(IReadOnlyDictionary<string, CpuScheduleSettings> Games, string[] ExcludedGameIds, long MembershipRevision, bool AutoImport);
