using System;

namespace MaxTool.Core.Models;

public static class JoyConReportParser
{
	public const ushort NintendoVendorId = 1406;

	public const ushort JoyConLeftProductId = 8198;

	public const ushort JoyConRightProductId = 8199;

	public static int BatteryLevelToPercent(int level)
	{
		if (level < 4)
		{
			return level switch
			{
				3 => 75, 
				2 => 50, 
				1 => 25, 
				_ => 10, 
			};
		}
		return 100;
	}

	public static string BatteryLevelToText(int level, bool charging)
	{
		string text = ((level >= 4) ? "满电" : (level switch
		{
			3 => "良好", 
			2 => "中等", 
			1 => "偏低", 
			_ => "极低", 
		}));
		string text2 = text;
		if (!charging)
		{
			return text2;
		}
		return text2 + " · 充电中";
	}

	public static JoyConParsedReport? ParseReport0x30(ReadOnlySpan<byte> data)
	{
		if (data.Length < 12 || data[0] != 48)
		{
			return null;
		}
		byte timer = data[1];
		int num = (data[2] >> 4) & 0xF;
		bool charging = (num & 1) != 0;
		int num2 = Math.Clamp((num >> 1) & 7, 0, 4);
		uint buttons = (uint)(data[3] | (data[4] << 8) | (data[5] << 16));
		int rawLeftX = data[6] | ((data[7] & 0xF) << 8);
		int rawLeftY = (data[7] >> 4) | (data[8] << 4);
		int rawRightX = data[9] | ((data[10] & 0xF) << 8);
		int rawRightY = (data[10] >> 4) | (data[11] << 4);
		JoyConImuSample[] array = Array.Empty<JoyConImuSample>();
		if (data.Length >= 49)
		{
			array = new JoyConImuSample[3];
			for (int i = 0; i < 3; i++)
			{
				int num3 = 13 + i * 12;
				array[i] = new JoyConImuSample((short)(data[num3] | (data[num3 + 1] << 8)), (short)(data[num3 + 2] | (data[num3 + 3] << 8)), (short)(data[num3 + 4] | (data[num3 + 5] << 8)), (short)(data[num3 + 6] | (data[num3 + 7] << 8)), (short)(data[num3 + 8] | (data[num3 + 9] << 8)), (short)(data[num3 + 10] | (data[num3 + 11] << 8)));
			}
		}
		return new JoyConParsedReport
		{
			ReportId = data[0],
			Timer = timer,
			BatteryLevel = num2,
			BatteryPercent = BatteryLevelToPercent(num2),
			Charging = charging,
			Buttons = (JoyConButtons)buttons,
			RawLeftX = rawLeftX,
			RawLeftY = rawLeftY,
			RawRightX = rawRightX,
			RawRightY = rawRightY,
			ImuSamples = array
		};
	}

	public static (double X, double Y) RotateSingleSidewaysStick(double x, double y, JoyConSide side)
	{
		return side switch
		{
			JoyConSide.Left => (X: 0.0 - y, Y: x), 
			JoyConSide.Right => (X: y, Y: 0.0 - x), 
			_ => (X: x, Y: y), 
		};
	}
}
