using System;

namespace MaxTool.Core.Services;

public sealed record TdpVerification(string State, string Sustained, string Slow, string Fast)
{
	public bool Verified => State == "verified";

	public static TdpVerification Compare(TdpPowerTarget expected, double? sustained, double? slow, double? fast)
	{
		string text = Check(expected.StapmWatts, sustained);
		string text2 = Check(expected.SlowWatts, slow);
		string text3 = Check(expected.FastWatts, fast);
		int num = ((text == "verified") ? 1 : 0) + ((text2 == "verified") ? 1 : 0) + ((text3 == "verified") ? 1 : 0);
		return new TdpVerification((num == 3) ? "verified" : ((num > 0) ? "partial" : ((text == "different" || text2 == "different" || text3 == "different") ? "different" : "unknown")), text, text2, text3);
		static string Check(int target, double? read)
		{
			if (read.HasValue)
			{
				double valueOrDefault = read.GetValueOrDefault();
				if (double.IsFinite(valueOrDefault) && !(valueOrDefault <= 0.0))
				{
					if (!(Math.Abs(valueOrDefault - (double)target) <= 0.5))
					{
						return "different";
					}
					return "verified";
				}
			}
			return "unknown";
		}
	}
}
