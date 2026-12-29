using System;
using System.Collections.Generic;
using System.Linq;
using MaxTool.Core.Models;

namespace MaxTool.Core.Services;

public sealed class FanCurveVersions
{
	private readonly Dictionary<string, (string Signature, string Version)> _entries = new Dictionary<string, (string, string)>(StringComparer.Ordinal);

	public Dictionary<string, string> Observe(IReadOnlyList<FanCurveProfile> curves)
	{
		Dictionary<string, string> live = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (FanCurveProfile curf in curves)
		{
			string text = curf.Name + "\n" + string.Join(",", curf.Points.Select((FanCurvePoint p) => $"{p.TempC}:{p.FanPercent}"));
			if (!_entries.TryGetValue(curf.Id, out (string, string) value) || value.Item1 != text)
			{
				(string, string) tuple2 = (_entries[curf.Id] = (text, Guid.NewGuid().ToString("N")));
				value = tuple2;
			}
			live[curf.Id] = value.Item2;
		}
		string[] array = _entries.Keys.Where((string id) => !live.ContainsKey(id)).ToArray();
		foreach (string key in array)
		{
			_entries.Remove(key);
		}
		return live;
	}

	public List<FanCurveProfile>? TryEdit(IReadOnlyList<FanCurveProfile> curves, string id, string version, IReadOnlyList<FanCurvePoint> points)
	{
		string id2 = id;
		IReadOnlyList<FanCurvePoint> points2 = points;
		if (!Observe(curves).TryGetValue(id2, out string? value) || value != version || points2.Count == 0)
		{
			return null;
		}
		return curves.Select((FanCurveProfile c) => (c.Id == id2) ? new FanCurveProfile
		{
			Id = c.Id,
			Name = c.Name,
			Points = FanCurveEvaluator.NormalizePoints(points2)
		} : c).ToList();
	}
}
