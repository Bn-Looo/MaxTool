using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaxTool.Core.Scheduling;

public sealed class CpuScheduleDocument
{
	public int Version { get; set; } = 4;


	public bool AutoImport { get; set; } = true;


	public Dictionary<string, CpuScheduleSettings> Games { get; set; } = new Dictionary<string, CpuScheduleSettings>(StringComparer.OrdinalIgnoreCase);


	public HashSet<string> ExcludedGameIds { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);


	public Dictionary<string, CpuScheduleSettings> ArchivedGames { get; set; } = new Dictionary<string, CpuScheduleSettings>(StringComparer.OrdinalIgnoreCase);


	public long MembershipRevision { get; set; }

	[JsonExtensionData]
	public Dictionary<string, JsonElement>? AdditionalFields { get; set; }
}
