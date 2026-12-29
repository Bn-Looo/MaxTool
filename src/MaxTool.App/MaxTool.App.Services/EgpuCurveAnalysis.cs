using System;
using System.Collections.Generic;

namespace MaxTool.App.Services;

internal static class EgpuCurveAnalysis
{
	internal static bool CappedVoltFromCurve(IReadOnlyList<(int Mv, int Mhz)> curve, out int capVoltMv)
	{
		capVoltMv = 0;
		if (curve.Count < 6)
		{
			return false;
		}
		int num = 0;
		foreach (var item in curve)
		{
			if (item.Mhz > num)
			{
				num = item.Mhz;
			}
		}
		int num2 = curve.Count - 1;
		while (num2 >= 1 && curve[num2].Mhz >= num - 20)
		{
			num2--;
		}
		if (curve.Count - 1 - num2 < 3)
		{
			return false;
		}
		int index = Math.Min(curve.Count - 1, num2 + 1);
		if (curve[curve.Count - 1].Mv - curve[index].Mv < 150)
		{
			return false;
		}
		capVoltMv = curve[index].Mv;
		return true;
	}
}
