namespace MaxTool.Core.Process;

public sealed record ForegroundProcessSnapshot(int ProcessId, nint WindowHandle, string ProcessName, string ExecutablePath);
