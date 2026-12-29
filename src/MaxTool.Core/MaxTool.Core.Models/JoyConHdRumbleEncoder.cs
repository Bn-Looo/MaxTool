using System;

namespace MaxTool.Core.Models;

public static class JoyConHdRumbleEncoder
{
	public static readonly byte[] NeutralFrame = new byte[8] { 0, 1, 64, 64, 0, 1, 64, 64 };

	public static byte[] Encode(byte largeMotor, byte smallMotor)
	{
		if (largeMotor == 0 && smallMotor == 0)
		{
			return (byte[])NeutralFrame.Clone();
		}
		byte[] array = new byte[8];
		EncodeSide(array.AsSpan(0, 4), largeMotor, smallMotor);
		EncodeSide(array.AsSpan(4, 4), largeMotor, smallMotor);
		return array;
	}

	private static void EncodeSide(Span<byte> dst, byte largeMotor, byte smallMotor)
	{
		double num = (double)(int)largeMotor / 255.0;
		double num2 = (double)(int)smallMotor / 255.0;
		if (Math.Max(num, num2) <= 0.01)
		{
			dst[0] = 0;
			dst[1] = 1;
			dst[2] = 64;
			dst[3] = 64;
			return;
		}
		ushort num3 = EncodeFreq((num2 >= num) ? 320.0 : 160.0);
		byte b = (byte)Math.Clamp(Math.Round(Math.Log2(((num >= num2) ? 80.0 : 120.0) / 10.0) * 32.0) - 64.0, 1.0, 127.0);
		byte b2 = (byte)(EncodeAmplitude(num2) * 2);
		ushort num4 = (ushort)(EncodeAmplitude(num) / 2 + 64);
		dst[0] = (byte)(num3 & 0xFFu);
		dst[1] = (byte)(b2 + ((num3 >> 8) & 0xFF));
		dst[2] = (byte)(b + ((num4 >> 8) & 0xFF));
		dst[3] = (byte)(num4 & 0xFFu);
	}

	private static ushort EncodeFreq(double hz)
	{
		return (ushort)(((byte)Math.Clamp(Math.Round(Math.Log2(Math.Clamp(hz, 41.0, 1252.0) / 10.0) * 32.0) - 96.0, 1.0, 255.0) - 96) * 4);
	}

	private static byte EncodeAmplitude(double amp)
	{
		if (amp <= 0.005)
		{
			return 0;
		}
		return (byte)Math.Clamp(Math.Round(Math.Log2(Math.Clamp(amp, 0.01, 1.0) * 8.7) * 32.0), 0.0, 100.0);
	}
}
