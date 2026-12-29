using System;

namespace MaxTool.App.Bridge;

internal static class SmartFpsTarget
{
	internal static int Resolve(int configured, bool limiterRunning, int globalFpsLimit)
	{
		int num = Math.Clamp(configured, 24, 144);
		if (!limiterRunning || globalFpsLimit < 15)
		{
			return num;
		}
		return Math.Min(num, globalFpsLimit);
	}
}
