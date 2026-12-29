using System;

namespace MaxTool.Core.Services;

public sealed record FanRangeBench(Func<int> Temperature, Func<int, bool> SetAndReadBack, Func<(int? First, int? Second)> Tachometers, bool Dual, Func<bool, string> Restore);
