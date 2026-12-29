using System;
using System.Text.Json.Serialization;

namespace MaxTool.App.Native;

internal sealed record PreferenceReceipt(string Id, string Prior, string Target, Guid Stamp, [property: JsonRequired] bool Verified,
	[property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PairTopologyBound = null);
