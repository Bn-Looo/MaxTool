using System;

namespace MaxTool.Core.Services;

public sealed class GpdVendorHidMenuParser
{
	public const byte ReportId = 1;

	public const byte MagicA5 = 165;

	public const byte MagicB4 = 180;

	public const byte MenuHidUsageF13 = 104;

	private const int MinimumReportLength = 9;

	private const int UsageIndex = 8;

	private const int MarkerIndex = 1;

	private readonly object _sync = new object();

	private byte _usage;

	public void Reset()
	{
		lock (_sync)
		{
			_usage = 0;
		}
	}

	public bool ProcessReport(ReadOnlySpan<byte> frame)
	{
		if (!TryExtractMenuKeyByte(frame, out var usageByte))
		{
			return false;
		}
		lock (_sync)
		{
			bool result = _usage == 0 && usageByte == 104;
			_usage = usageByte;
			return result;
		}
	}

	public static bool TryExtractMenuKeyByte(ReadOnlySpan<byte> frame, out byte usageByte)
	{
		usageByte = 0;
		if (frame.Length < 9 || frame[0] != 1)
		{
			return false;
		}
		byte b = frame[1];
		if (b != 165 && b != 180)
		{
			return false;
		}
		usageByte = frame[8];
		return true;
	}
}
