using System;
using System.Collections.Generic;

namespace MaxTool.Core.Discovery;

public sealed class VdfNode
{
	public string? Value { get; set; }

	public Dictionary<string, VdfNode> Children { get; } = new Dictionary<string, VdfNode>(StringComparer.OrdinalIgnoreCase);


	public VdfNode? Get(string key)
	{
		if (!Children.TryGetValue(key, out VdfNode? value))
		{
			return null;
		}
		return value;
	}

	public string? GetString(string key)
	{
		return Get(key)?.Value;
	}
}
