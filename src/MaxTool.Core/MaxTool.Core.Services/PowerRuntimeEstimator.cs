using System;

namespace MaxTool.Core.Services;

public static class PowerRuntimeEstimator
{
	public static PowerRuntimeResult Compute(bool isAcOnline, bool hasBattery, bool isCharging, int batteryPercent, double? batteryPowerWatts, double batteryRemainingWh, int apuPowerWatts, int brightnessPercent, int fanRpm, double previousEmaSystemDrawWatts, bool isBatteryDischarging = false, double previousSlowApuWatts = -1.0, double internalDgpuWatts = 0.0)
	{
		double num = Math.Max(0.0, batteryPowerWatts.GetValueOrDefault());
		bool flag = isAcOnline && hasBattery && isBatteryDischarging && num > 0.35;
		bool num2 = !isAcOnline && hasBattery && (isBatteryDischarging || !isCharging) && num > 0.35;
		bool flag2 = isAcOnline && hasBattery && !flag && isCharging && num > 0.35;
		double num3 = (flag2 ? Math.Round(num, 1) : 0.0);
		double num4 = Math.Max(1.5, apuPowerWatts);
		double dgpuExtra = (internalDgpuWatts > 0.0 && double.IsFinite(internalDgpuWatts)) ? Math.Clamp(internalDgpuWatts, 0.0, 400.0) : 0.0;
		double dgpuBoard = (dgpuExtra > 0.0) ? Math.Round(dgpuExtra * 0.12, 1) : 0.0;
		double num5 = Math.Round(num4 + dgpuExtra + dgpuBoard + EstimateBoardLoad(num4) + EstimatePanelWatts(brightnessPercent) + EstimateFanWatts(fanRpm), 1);
		double num6 = ((previousSlowApuWatts >= 0.0) ? previousSlowApuWatts : ((double)apuPowerWatts));
		double nextSlowApuWatts = ((apuPowerWatts > 0) ? Math.Round(num6 * 0.78 + (double)apuPowerWatts * 0.22, 2) : num6);
		double num7 = ((num2 && num > 1.0) ? MeasureBatteryDraw(apuPowerWatts, num, num6) : num5);
		if (!hasBattery)
		{
			return new PowerRuntimeResult(num7, isAcOnline ? new double?(num7) : null, 0.0, 0.0, 0.0, nextSlowApuWatts, null, isAcOnline, "no_battery");
		}
		if (isAcOnline && flag)
		{
			double num8 = Math.Round(num, 1);
			double value = Math.Round(Math.Max(0.0, num7 - num8), 1);
			double num9 = SmoothDischarge(num8, previousEmaSystemDrawWatts);
			return new PowerRuntimeResult(num7, value, 0.0, num8, num9, nextSlowApuWatts, RemainingMinutes(batteryRemainingWh, num9), IsBypassPower: false, "ac_discharging");
		}
		if (isAcOnline && flag2)
		{
			double value2 = Math.Round(num7 + num3, 1);
			return new PowerRuntimeResult(num7, value2, num3, 0.0, 0.0, nextSlowApuWatts, null, IsBypassPower: false, "charging");
		}
		if (isAcOnline)
		{
			bool isBypassPower = batteryPercent >= 94 || num3 < 0.4;
			return new PowerRuntimeResult(num7, num7, 0.0, 0.0, 0.0, nextSlowApuWatts, null, isBypassPower, "ac_sustained");
		}
		double num10 = num7;
		double num11 = SmoothDischarge(num10, previousEmaSystemDrawWatts);
		return new PowerRuntimeResult(num7, null, 0.0, num10, num11, nextSlowApuWatts, RemainingMinutes(batteryRemainingWh, num11), IsBypassPower: false, "battery");
	}

	private static double EstimateBoardLoad(double apuWatts)
	{
		double num = apuWatts * 0.18;
		double num2 = Math.Clamp((apuWatts - 9.0) / 14.0, 0.0, 1.0);
		return 1.1 + num + 5.2 * num2;
	}

	private static double EstimatePanelWatts(int brightnessPercent)
	{
		return 0.6 + 2.0 * (double)Math.Clamp(brightnessPercent, 5, 100) / 100.0;
	}

	private static double EstimateFanWatts(int fanRpm)
	{
		if (fanRpm > 0)
		{
			return Math.Clamp(0.2 + 1.8 * Math.Pow((double)fanRpm / 4500.0, 2.2), 0.2, 2.8);
		}
		return 0.35;
	}

	private static double MeasureBatteryDraw(int apuPowerWatts, double batteryWatts, double previousSlow)
	{
		if (apuPowerWatts <= 0)
		{
			return Math.Round(batteryWatts, 1);
		}
		double num = Math.Clamp(batteryWatts - previousSlow, 2.5, 32.0);
		return Math.Round((double)apuPowerWatts + num, 1);
	}

	private static double SmoothDischarge(double currentWatts, double previousEma)
	{
		if (previousEma <= 0.5)
		{
			return currentWatts;
		}
		double num = ((Math.Abs(currentWatts - previousEma) > 8.0) ? 0.65 : 0.42);
		return Math.Round(previousEma * (1.0 - num) + currentWatts * num, 2);
	}

	private static int? RemainingMinutes(double remainingWh, double emaWatts)
	{
		if (remainingWh <= 0.2)
		{
			return null;
		}
		double num = Math.Max(1.0, emaWatts);
		return Math.Clamp((int)Math.Round(remainingWh / num * 60.0), 1, 2400);
	}
}
