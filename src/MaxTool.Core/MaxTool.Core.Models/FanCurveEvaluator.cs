using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Models;

public static class FanCurveEvaluator
{
	public const int MinTempC = 10;

	public const int MaxTempC = 100;

	public const int MinFanPercent = 0;

	public const int MaxFanPercent = 100;

	public const int LowAnchorTempC = 10;

	public const int LowAnchorFanPercent = 20;

	public const int LowAnchor2TempC = 20;

	public const int LowAnchor2FanPercent = 20;

	public const int HighAnchorTempC = 100;

	public const int HighAnchorFanPercent = 100;

	public const int SafetyCriticalTempC = 98;

	public const int SafetyHardEmergencyTempC = 100;

	public const int SafetyExitHysteresisC = 4;

	public const double SafetyTriggerHoldSeconds = 2.5;

	public const int SafetyCriticalMinPercent = 100;

	private static readonly (string Id, string Name, int[] Temps, int[] Fans)[] BuiltIns = new(string, string, int[], int[])[3]
	{
		("low_rpm", "低噪温控", new int[5] { 10, 30, 50, 70, 90 }, new int[5] { 0, 10, 30, 50, 70 }),
		("linear_60", "标准线性", new int[5] { 10, 30, 50, 70, 90 }, new int[5] { 0, 20, 40, 60, 80 }),
		("max_cool", "低温优先", new int[5] { 10, 30, 50, 70, 90 }, new int[5] { 0, 30, 50, 70, 90 })
	};

	public static List<FanCurveProfile> CreateDefaultCurves()
	{
		List<FanCurveProfile> list = new List<FanCurveProfile>(BuiltIns.Length);
		(string, string, int[], int[])[] builtIns = BuiltIns;
		for (int i = 0; i < builtIns.Length; i++)
		{
			(string, string, int[], int[]) tuple = builtIns[i];
			string item = tuple.Item1;
			string item2 = tuple.Item2;
			int[] item3 = tuple.Item3;
			int[] item4 = tuple.Item4;
			List<FanCurvePoint> list2 = new List<FanCurvePoint>(item3.Length);
			for (int j = 0; j < item3.Length; j++)
			{
				list2.Add(new FanCurvePoint
				{
					TempC = item3[j],
					FanPercent = item4[j]
				});
			}
			list.Add(new FanCurveProfile
			{
				Id = item,
				Name = item2,
				Points = list2
			});
		}
		return list;
	}

	private static FanCurveProfile LinearPreset()
	{
		return CreateDefaultCurves().Find((FanCurveProfile p) => p.Id == "linear_60") ?? throw new InvalidOperationException("Missing linear fan preset.");
	}

	public static List<FanCurvePoint> NormalizePoints(IEnumerable<FanCurvePoint>? raw)
	{
		int[] array = new int[91];
		Array.Fill(array, -1);
		if (raw != null)
		{
			foreach (FanCurvePoint item in raw)
			{
				if (item != null && item.TempC < 100)
				{
					int num = Math.Clamp(item.TempC, 10, 99) - 10;
					int num2 = Math.Clamp(item.FanPercent, 0, 100);
					if (num2 > array[num])
					{
						array[num] = num2;
					}
				}
			}
		}
		if (Array.TrueForAll(array, (int v) => v < 0))
		{
			return LinearPreset().Points.Select((FanCurvePoint p) => new FanCurvePoint
			{
				TempC = p.TempC,
				FanPercent = p.FanPercent
			}).ToList();
		}
		List<FanCurvePoint> list = new List<FanCurvePoint>(91);
		int num3 = 0;
		for (int i = 0; i < 91; i++)
		{
			int num4 = array[i];
			if (num4 >= 0)
			{
				num3 = Math.Max(num3, num4);
				list.Add(new FanCurvePoint
				{
					TempC = i + 10,
					FanPercent = num3
				});
			}
		}
		return list;
	}

	public static List<FanCurveProfile> NormalizeCurves(IEnumerable<FanCurveProfile>? raw)
	{
		List<FanCurveProfile> list = new List<FanCurveProfile>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (raw != null)
		{
			int num = 1;
			foreach (FanCurveProfile item in raw)
			{
				if (item != null)
				{
					string text = (string.IsNullOrWhiteSpace(item.Id) ? $"curve_{num}" : item.Id.Trim());
					while (!hashSet.Add(text))
					{
						text = $"{text}_{num++}";
					}
					string name = (string.IsNullOrWhiteSpace(item.Name) ? $"自定义曲线 {list.Count + 1}" : item.Name.Trim());
					list.Add(new FanCurveProfile
					{
						Id = text,
						Name = name,
						Points = NormalizePoints(item.Points)
					});
					num++;
				}
			}
		}
		if (list.Count <= 0)
		{
			return CreateDefaultCurves();
		}
		return list;
	}

	public static FanCurveProfile ResolveActiveCurve(IEnumerable<FanCurveProfile>? curves, string? activeId)
	{
		IList<FanCurveProfile> list = (curves as IList<FanCurveProfile>) ?? curves?.ToList() ?? new List<FanCurveProfile>();
		if (list.Count == 0)
		{
			return LinearPreset();
		}
		if (!string.IsNullOrWhiteSpace(activeId))
		{
			for (int i = 0; i < list.Count; i++)
			{
				if (string.Equals(list[i].Id, activeId, StringComparison.OrdinalIgnoreCase))
				{
					return list[i];
				}
			}
		}
		return list[0];
	}

	public static int EvaluateRaw(int tempC, IEnumerable<FanCurvePoint>? rawPoints)
	{
		List<FanCurvePoint> ladder = NormalizePoints(rawPoints);
		int probe = Math.Clamp(tempC, 0, 115);
		return Math.Clamp(SegmentValue(ladder, probe), 0, 100);
	}

	public static int Evaluate(int tempC, FanCurveProfile? curve)
	{
		return Evaluate(tempC, curve?.Points);
	}

	public static int Evaluate(int tempC, IEnumerable<FanCurvePoint>? rawPoints)
	{
		int tempC2 = Math.Clamp(tempC, 0, 115);
		return ApplySafetyFloor(tempC2, EvaluateRaw(tempC2, rawPoints));
	}

	private static int SegmentValue(List<FanCurvePoint> ladder, int probe)
	{
		if (probe <= ladder[0].TempC)
		{
			return ladder[0].FanPercent;
		}
		if (probe >= 100)
		{
			return 100;
		}
		List<FanCurvePoint> list = ladder;
		if (ladder[ladder.Count - 1].TempC < 100)
		{
			list = new List<FanCurvePoint>(ladder.Count + 1);
			list.AddRange(ladder);
			list.Add(new FanCurvePoint
			{
				TempC = 100,
				FanPercent = 100
			});
		}
		List<FanCurvePoint> list2 = list;
		if (probe >= list2[list2.Count - 1].TempC)
		{
			List<FanCurvePoint> list3 = list;
			return list3[list3.Count - 1].FanPercent;
		}
		for (int i = 1; i < list.Count; i++)
		{
			FanCurvePoint fanCurvePoint = list[i - 1];
			FanCurvePoint fanCurvePoint2 = list[i];
			if (probe <= fanCurvePoint2.TempC)
			{
				if (fanCurvePoint.TempC == fanCurvePoint2.TempC)
				{
					return Math.Max(fanCurvePoint.FanPercent, fanCurvePoint2.FanPercent);
				}
				double num = (double)(probe - fanCurvePoint.TempC) / (double)(fanCurvePoint2.TempC - fanCurvePoint.TempC);
				return (int)Math.Round((double)fanCurvePoint.FanPercent + (double)(fanCurvePoint2.FanPercent - fanCurvePoint.FanPercent) * num);
			}
		}
		return 100;
	}

	public static int ApplySafetyFloor(int tempC, int fanPercent)
	{
		int num = Math.Clamp(fanPercent, 0, 100);
		if (tempC >= 98)
		{
			num = Math.Max(num, 100);
		}
		return num;
	}
}
