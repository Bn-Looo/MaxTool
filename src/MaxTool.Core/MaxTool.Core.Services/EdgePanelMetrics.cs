using System;

namespace MaxTool.Core.Services;

public static class EdgePanelMetrics
{
	public const double DesignWidthDip = 440.0;

	public const double MinWidthDip = 280.0;

	public const double NarrowScreenRatio = 0.4;

	public static double PanelWidthDip(int monitorWidthPx, uint dpi)
	{
		if (monitorWidthPx <= 0)
		{
			return 440.0;
		}
		double num = ((dpi >= 96) ? ((double)dpi / 96.0) : 1.0);
		return PanelWidthDipFromDip((double)monitorWidthPx / num);
	}

	public static double PanelWidthDipFromDip(double monitorWidthDip)
	{
		if (monitorWidthDip <= 0.0)
		{
			return 440.0;
		}
		return Math.Clamp(Math.Round(monitorWidthDip * 0.4), 280.0, 440.0);
	}
}
