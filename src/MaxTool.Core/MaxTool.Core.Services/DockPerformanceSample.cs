using System;

namespace MaxTool.Core.Services;

public sealed record DockPerformanceSample(Guid Id, DateTimeOffset CapturedUtc, string CardName, string Game, DockPerformanceConditions Conditions, string ProfileEvidence, int? CurveEstimateMv, double TempC, double Watts, double LowFps);
