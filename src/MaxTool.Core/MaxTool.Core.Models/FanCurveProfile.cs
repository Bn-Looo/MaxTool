using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class FanCurveProfile
{
	public string Id { get; set; } = string.Empty;


	public string Name { get; set; } = string.Empty;


	public List<FanCurvePoint> Points { get; set; } = new List<FanCurvePoint>();

}
