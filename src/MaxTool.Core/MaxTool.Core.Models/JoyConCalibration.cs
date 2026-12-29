using System;

namespace MaxTool.Core.Models;

public sealed class JoyConCalibration
{
	public int CenterX { get; set; } = 2048;


	public int CenterY { get; set; } = 2048;


	public int MaxAboveX { get; set; } = 1400;


	public int MaxBelowX { get; set; } = 1400;


	public int MaxAboveY { get; set; } = 1400;


	public int MaxBelowY { get; set; } = 1400;


	public bool IsCustomLoaded { get; set; }

	public static JoyConCalibration Default => new JoyConCalibration();

	public static JoyConCalibration? ParseSpiBlock(ReadOnlySpan<byte> block, JoyConSide side)
	{
		if (block.Length < 9)
		{
			return null;
		}
		bool flag = true;
		for (int i = 0; i < 9; i++)
		{
			if (block[i] != byte.MaxValue && block[i] != 0)
			{
				flag = false;
				break;
			}
		}
		if (flag)
		{
			return null;
		}
		int num = block[0] | ((block[1] & 0xF) << 8);
		int num2 = (block[1] >> 4) | (block[2] << 4);
		int num3 = block[3] | ((block[4] & 0xF) << 8);
		int num4 = (block[4] >> 4) | (block[5] << 4);
		int num5 = block[6] | ((block[7] & 0xF) << 8);
		int num6 = (block[7] >> 4) | (block[8] << 4);
		JoyConCalibration joyConCalibration = ((side == JoyConSide.Right) ? new JoyConCalibration
		{
			CenterX = num,
			CenterY = num2,
			MaxBelowX = num3,
			MaxBelowY = num4,
			MaxAboveX = num5,
			MaxAboveY = num6,
			IsCustomLoaded = true
		} : new JoyConCalibration
		{
			MaxAboveX = num,
			MaxAboveY = num2,
			CenterX = num3,
			CenterY = num4,
			MaxBelowX = num5,
			MaxBelowY = num6,
			IsCustomLoaded = true
		});
		if (joyConCalibration.CenterX < 800 || joyConCalibration.CenterX > 3300 || joyConCalibration.CenterY < 800 || joyConCalibration.CenterY > 3300)
		{
			return null;
		}
		if (joyConCalibration.MaxAboveX < 200)
		{
			joyConCalibration.MaxAboveX = 1400;
		}
		if (joyConCalibration.MaxBelowX < 200)
		{
			joyConCalibration.MaxBelowX = 1400;
		}
		if (joyConCalibration.MaxAboveY < 200)
		{
			joyConCalibration.MaxAboveY = 1400;
		}
		if (joyConCalibration.MaxBelowY < 200)
		{
			joyConCalibration.MaxBelowY = 1400;
		}
		return joyConCalibration;
	}

	public (double X, double Y) Normalize(int rawX, int rawY, double deadzone = 0.08)
	{
		double num = rawX - CenterX;
		double num2 = rawY - CenterY;
		double value = ((num >= 0.0) ? (num / (double)Math.Max(200, MaxAboveX)) : (num / (double)Math.Max(200, MaxBelowX)));
		double value2 = ((num2 >= 0.0) ? (num2 / (double)Math.Max(200, MaxAboveY)) : (num2 / (double)Math.Max(200, MaxBelowY)));
		value = Math.Clamp(value, -1.0, 1.0);
		value2 = Math.Clamp(value2, -1.0, 1.0);
		if (deadzone > 0.0)
		{
			double num3 = Math.Sqrt(value * value + value2 * value2);
			if (num3 < deadzone)
			{
				return (X: 0.0, Y: 0.0);
			}
			double num4 = Math.Min(1.0, (num3 - deadzone) / (1.0 - deadzone));
			value = value / num3 * num4;
			value2 = value2 / num3 * num4;
		}
		return (X: value, Y: value2);
	}
}
