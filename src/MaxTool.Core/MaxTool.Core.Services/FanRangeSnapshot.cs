using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed record FanRangeSnapshot(string JobId, bool Running, bool Ok, int Step, string Error, string RestoreState, bool SupportsZeroRpm, int? MinRpm1, int? MaxRpm1, int? MinRpm2, int? MaxRpm2, IReadOnlyList<FanRangeSample> Samples);
