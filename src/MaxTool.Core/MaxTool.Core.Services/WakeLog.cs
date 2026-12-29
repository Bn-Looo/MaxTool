using System;

namespace MaxTool.Core.Services;

public sealed record WakeLog(DateTimeOffset At, string Device, string Status);
