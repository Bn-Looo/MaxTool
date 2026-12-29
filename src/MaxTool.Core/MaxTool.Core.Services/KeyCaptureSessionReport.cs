using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed record KeyCaptureSessionReport(int DurationMs, KeyCaptureEnvironmentInfo Environment, IReadOnlyList<KeyCaptureEventRecord> Events, string CopyableReport);
