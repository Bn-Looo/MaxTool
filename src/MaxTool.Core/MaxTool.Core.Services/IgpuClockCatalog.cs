using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public static class IgpuClockCatalog
{
	public const int AbsoluteMinMhz = 300;

	public const int AbsoluteMaxMhz = 3200;

	private static readonly IgpuClockChipSpec GenericAmdSpec = new IgpuClockChipSpec("generic-amd-igpu", "AMD Radeon iGPU", "AMD", 400, 2800, 900, 2600, new(int, int)[6]
	{
		(10, 1000),
		(15, 1400),
		(20, 1750),
		(25, 2050),
		(35, 2400),
		(50, 2650)
	});

	private static readonly IgpuClockChipSpec GenericIntelSpec = new IgpuClockChipSpec("generic-intel-igpu", "Intel iGPU", "Intel", 400, 2200, 700, 2100, new(int, int)[5]
	{
		(10, 900),
		(15, 1250),
		(20, 1550),
		(25, 1850),
		(35, 2100)
	});

	public static IReadOnlyList<IgpuClockChipSpec> AllSpecs { get; } = new IgpuClockChipSpec[16]
	{
		new IgpuClockChipSpec("radeon-8060s", "Radeon 8060S (Strix Halo 395)", "AMD", 400, 2900, 1000, 2900, new(int, int)[7]
		{
			(15, 1100),
			(25, 1500),
			(35, 1900),
			(45, 2200),
			(60, 2500),
			(80, 2750),
			(100, 2900)
		}),
		new IgpuClockChipSpec("radeon-8050s", "Radeon 8050S (Strix Halo 390/385)", "AMD", 400, 2800, 1000, 2800, new(int, int)[7]
		{
			(15, 1100),
			(25, 1500),
			(35, 1850),
			(45, 2150),
			(60, 2450),
			(80, 2700),
			(100, 2800)
		}),
		new IgpuClockChipSpec("radeon-8040s", "Radeon 8040S (Strix Halo 380)", "AMD", 400, 2600, 900, 2600, new(int, int)[6]
		{
			(15, 1000),
			(25, 1400),
			(35, 1750),
			(45, 2050),
			(60, 2350),
			(80, 2600)
		}),
		new IgpuClockChipSpec("radeon-890m", "Radeon 890M (HX 370 / Z2 Extreme)", "AMD", 400, 2900, 1000, 2900, new(int, int)[7]
		{
			(10, 1000),
			(15, 1500),
			(20, 1900),
			(25, 2200),
			(30, 2500),
			(35, 2700),
			(45, 2900)
		}),
		new IgpuClockChipSpec("radeon-880m", "Radeon 880M (Ryzen AI 9 365)", "AMD", 400, 2900, 1000, 2900, new(int, int)[7]
		{
			(10, 1000),
			(15, 1450),
			(20, 1850),
			(25, 2150),
			(30, 2450),
			(35, 2650),
			(45, 2900)
		}),
		new IgpuClockChipSpec("radeon-860m", "Radeon 860M (Krackan Point)", "AMD", 400, 2800, 900, 2800, new(int, int)[6]
		{
			(10, 1000),
			(15, 1450),
			(20, 1850),
			(25, 2150),
			(30, 2450),
			(40, 2750)
		}),
		new IgpuClockChipSpec("radeon-780m", "Radeon 780M (7840U / 8840U / Z1E)", "AMD", 400, 2700, 900, 2700, new(int, int)[7]
		{
			(8, 900),
			(12, 1300),
			(15, 1600),
			(20, 2000),
			(25, 2300),
			(30, 2550),
			(35, 2700)
		}),
		new IgpuClockChipSpec("radeon-760m", "Radeon 760M (7640U / 8640U)", "AMD", 400, 2600, 800, 2600, new(int, int)[6]
		{
			(8, 900),
			(12, 1300),
			(15, 1600),
			(20, 1950),
			(25, 2250),
			(30, 2500)
		}),
		new IgpuClockChipSpec("radeon-740m", "Radeon 740M (Z1 / 7540U)", "AMD", 400, 2500, 800, 2500, new(int, int)[6]
		{
			(8, 900),
			(12, 1300),
			(15, 1600),
			(20, 2000),
			(25, 2350),
			(30, 2500)
		}),
		new IgpuClockChipSpec("radeon-680m", "Radeon 680M (6800U / Z2 Go)", "AMD", 400, 2200, 800, 2200, new(int, int)[6]
		{
			(8, 900),
			(12, 1200),
			(15, 1500),
			(20, 1800),
			(25, 2000),
			(30, 2200)
		}),
		new IgpuClockChipSpec("radeon-660m", "Radeon 660M (6600U)", "AMD", 400, 1900, 700, 1900, new(int, int)[5]
		{
			(8, 850),
			(12, 1150),
			(15, 1400),
			(20, 1650),
			(25, 1900)
		}),
		new IgpuClockChipSpec("radeon-vega", "Radeon Vega / Lucienne / Cezanne", "AMD", 400, 2100, 700, 2000, new(int, int)[6]
		{
			(8, 800),
			(12, 1100),
			(15, 1350),
			(20, 1600),
			(25, 1850),
			(30, 2000)
		}),
		new IgpuClockChipSpec("intel-arc-b390", "Intel Arc B390 / Panther Lake", "Intel", 400, 2500, 800, 2400, new(int, int)[6]
		{
			(10, 950),
			(15, 1300),
			(20, 1650),
			(25, 1950),
			(30, 2200),
			(40, 2450)
		}),
		new IgpuClockChipSpec("intel-arc-140v", "Intel Arc 140V (Lunar Lake 258V/288V)", "Intel", 400, 2050, 700, 2050, new(int, int)[6]
		{
			(8, 900),
			(12, 1200),
			(15, 1450),
			(20, 1750),
			(25, 1950),
			(30, 2050)
		}),
		new IgpuClockChipSpec("intel-arc-130v", "Intel Arc 130V (Lunar Lake 226V/228V)", "Intel", 400, 1850, 700, 1850, new(int, int)[6]
		{
			(8, 850),
			(12, 1150),
			(15, 1350),
			(20, 1600),
			(25, 1800),
			(30, 1850)
		}),
		new IgpuClockChipSpec("intel-arc-mtl", "Intel Arc 8-Core (Meteor Lake 155H/185H)", "Intel", 400, 2250, 800, 2250, new(int, int)[6]
		{
			(10, 950),
			(15, 1300),
			(20, 1600),
			(25, 1850),
			(30, 2050),
			(40, 2250)
		})
	};


	public static IgpuClockChipSpec Match(string? gpuName, string? cpuName = null)
	{
		string source = gpuName + " " + cpuName;
        if (Contains(source, "B390") || Contains(source, "358H")) return AllSpecs[12];
		if (Contains(source, "8060S") || Contains(source, "395"))
		{
			return AllSpecs[0];
		}
		if (Contains(source, "8050S") || Contains(source, "390") || Contains(source, "385"))
		{
			return AllSpecs[1];
		}
		if (Contains(source, "8040S"))
		{
			return AllSpecs[2];
		}
		if (Contains(source, "890M") || Contains(source, "HX 370") || Contains(source, "Z2 Extreme"))
		{
			return AllSpecs[3];
		}
		if (Contains(source, "880M") || Contains(source, "AI 9 365"))
		{
			return AllSpecs[4];
		}
		if (Contains(source, "860M") || Contains(source, "Krackan"))
		{
			return AllSpecs[5];
		}
		if (Contains(source, "780M") || Contains(source, "7840") || Contains(source, "8840") || Contains(source, "Z1 Extreme"))
		{
			return AllSpecs[6];
		}
		if (Contains(source, "760M") || Contains(source, "7640") || Contains(source, "8640"))
		{
			return AllSpecs[7];
		}
		if (Contains(source, "740M") || Contains(source, "7540"))
		{
			return AllSpecs[8];
		}
		if (Contains(source, "680M") || Contains(source, "6800U") || Contains(source, "6800H") || Contains(source, "Z2 Go"))
		{
			return AllSpecs[9];
		}
		if (Contains(source, "660M") || Contains(source, "6600U"))
		{
			return AllSpecs[10];
		}
		if (Contains(source, "Vega") || Contains(source, "5800U") || Contains(source, "5700U") || Contains(source, "5600U"))
		{
			return AllSpecs[11];
		}
		if (Contains(source, "388H") || Contains(source, "366H"))
		{
			return AllSpecs[12];
		}
		if (Contains(source, "140V") || Contains(source, "258V") || Contains(source, "288V") || Contains(source, "268V"))
		{
			return AllSpecs[13];
		}
		if (Contains(source, "130V") || Contains(source, "226V") || Contains(source, "228V"))
		{
			return AllSpecs[14];
		}
		if (Contains(source, "155H") || Contains(source, "185H") || Contains(source, "135H") || Contains(source, "125H"))
		{
			return AllSpecs[15];
		}
		if (Contains(source, "Intel") || Contains(source, "Arc") || Contains(source, "Iris"))
		{
			return GenericIntelSpec;
		}
		return GenericAmdSpec;
	}

	public static int RecommendClockForTdp(IgpuClockChipSpec spec, int tdpWatts)
	{
		(int, int)[] tdpClockCurve = spec.TdpClockCurve;
		if (tdpClockCurve.Length == 0)
		{
			return Math.Clamp(1600, spec.MinMhz, spec.MaxMhz);
		}
		if (tdpWatts <= tdpClockCurve[0].Item1)
		{
			return Round50(Math.Clamp(tdpClockCurve[0].Item2, spec.MinMhz, spec.MaxMhz));
		}
		if (tdpWatts >= tdpClockCurve[^1].Item1)
		{
			return Round50(Math.Clamp(tdpClockCurve[^1].Item2, spec.MinMhz, spec.MaxMhz));
		}
		for (int i = 0; i < tdpClockCurve.Length - 1; i++)
		{
			(int, int) tuple = tdpClockCurve[i];
			(int, int) tuple2 = tdpClockCurve[i + 1];
			if (tdpWatts >= tuple.Item1 && tdpWatts <= tuple2.Item1)
			{
				double num = (double)(tdpWatts - tuple.Item1) / (double)Math.Max(1, tuple2.Item1 - tuple.Item1);
				return Round50(Math.Clamp((int)Math.Round((double)tuple.Item2 + (double)(tuple2.Item2 - tuple.Item2) * num), spec.MinMhz, spec.MaxMhz));
			}
		}
		return Round50(Math.Clamp(tdpClockCurve[^1].Item2, spec.MinMhz, spec.MaxMhz));
	}

	public static string NormalizeMode(string? mode)
	{
		string text = (mode ?? "auto").Trim().ToLowerInvariant();
		if (!(text == "fixed"))
		{
			if (text == "float")
			{
				return "float";
			}
			return "auto";
		}
		return "fixed";
	}

	private static int Round50(int mhz)
	{
		return (int)Math.Round((double)mhz / 50.0) * 50;
	}

	private static bool Contains(string source, string token)
	{
		return source.Contains(token, StringComparison.OrdinalIgnoreCase);
	}
}
