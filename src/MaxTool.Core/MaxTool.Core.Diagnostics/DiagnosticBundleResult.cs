using System;
using System.Collections.Generic;

namespace MaxTool.Core.Diagnostics;

public sealed class DiagnosticBundleResult
{
	public bool Ok { get; init; }

	public string? Path { get; init; }

	public long Bytes { get; init; }

	public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

}
