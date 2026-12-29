using System.Collections.Generic;

namespace MaxTool.App.Native;

internal sealed record PreferenceLegacy(HashSet<string> Held, string? Notice);
