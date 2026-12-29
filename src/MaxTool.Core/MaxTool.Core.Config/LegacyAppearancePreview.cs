using System.Collections.Generic;

namespace MaxTool.Core.Config;

public sealed record LegacyAppearancePreview(string Status, string? SourceName, IReadOnlyList<LegacyAppearanceChange> Changes, string? Token);
