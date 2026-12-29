using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

internal sealed class DesktopFrameMeter
{
	[StructLayout(LayoutKind.Explicit, Pack = 1, Size = 292)]
	private struct Timing
	{
		[FieldOffset(0)]
		public uint Size;

		[FieldOffset(48)]
		public long QpcCompose;

		[FieldOffset(56)]
		public ulong Frame;
	}

	private long _qpc;

	private ulong _frame;

	private int _rate;

	[DllImport("dwmapi.dll")]
	private static extern int DwmGetCompositionTimingInfo(nint window, ref Timing info);

	internal int Read()
	{
		int num;
		lock (this)
		{
			Timing timing = default(Timing);
			timing.Size = (uint)Marshal.SizeOf<Timing>();
			Timing info = timing;
			if (DwmGetCompositionTimingInfo(0, ref info) != 0 || info.QpcCompose < 1 || Stopwatch.GetTimestamp() - info.QpcCompose > 2 * Stopwatch.Frequency)
			{
				_qpc = 0L;
				num = (_rate = 0);
			}
			else
			{
				num = Observe(info.Frame, info.QpcCompose, Stopwatch.Frequency);
			}
		}
		return num;
	}

	internal int Observe(ulong frame, long stamp, long frequency)
	{
		long num = stamp - _qpc;
		if (_qpc == 0L || num < 0 || num > frequency * 4 || frame < _frame)
		{
			_rate = 0;
		}
		else
		{
			if (num < frequency / 4)
			{
				return _rate;
			}
			double num2 = (double)(frame - _frame) * (double)frequency / (double)num;
			_rate = ((num2 > 0.0 && num2 <= 2000.0) ? Math.Max(1, (int)Math.Round(num2)) : 0);
		}
		_qpc = stamp;
		_frame = frame;
		return _rate;
	}
}
