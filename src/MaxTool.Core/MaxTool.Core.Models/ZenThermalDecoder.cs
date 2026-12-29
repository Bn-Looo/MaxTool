using System;

namespace MaxTool.Core.Models;

public static class ZenThermalDecoder
{
	private const uint RangeSelectMask = 524288u;

	private const int TempShift = 21;

	private const uint TempMask = 2047u;

	public static int DecodeTctlTempC(uint rawReg)
	{
		if (rawReg == 0 || rawReg == uint.MaxValue)
		{
			return 0;
		}
		double num = (double)(int)((rawReg >> 21) & 0x7FF) * 0.125;
		if ((rawReg & 0x80000u) != 0)
		{
			num -= 49.0;
		}
		int num2 = (int)Math.Round(num);
		if (num2 < 5 || num2 > 125)
		{
			return 0;
		}
		return num2;
	}
}
