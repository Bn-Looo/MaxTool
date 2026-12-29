using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed record WakeView(bool Ok, string Message, List<WakeRow> Rows, List<WakeEntry> Pending, List<WakeLog> History);
