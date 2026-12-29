using System;
using System.Text.Json.Serialization;

namespace MaxTool.Core.Services;

public sealed record GamePresentSummary(Guid SegmentId, long IntervalCount, double? AverageFps, double? OnePercentLowFps, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? FramesAtLeast50Ms = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? FramesAtLeast100Ms = null);
