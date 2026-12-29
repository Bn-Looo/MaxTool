using System;
using MaxTool.Core.Services;

namespace MaxTool.App.Bridge;

internal sealed record GamePerformanceReport(string GameId, bool Running, int DurationSeconds, GamePerformanceSource[] Sources, DateTime EndedUtc, bool CoverageLimited = false, int BucketSeconds = 0, GamePerformanceBucket[]? Buckets = null, int? StartedAfterLaunchSeconds = null, bool EndedByContextChange = false);
