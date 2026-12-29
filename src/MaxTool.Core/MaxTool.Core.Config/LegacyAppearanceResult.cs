using System.Collections.Generic;

namespace MaxTool.Core.Config;

public sealed record LegacyAppearanceResult(string Status, IReadOnlyList<LegacyAppearanceChange> Changes);
