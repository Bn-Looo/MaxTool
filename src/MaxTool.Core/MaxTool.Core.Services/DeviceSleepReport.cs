using System;

namespace MaxTool.Core.Services;

public sealed record DeviceSleepReport(DateTime? SuspendedUtc, DateTime ResumedUtc, string Source, double? BeforeWh, double? AfterWh, double? DropWh, bool GameWasRunning, bool BeforeOnBattery, bool ResumedWithoutSuspend)
{
	public SleepRecoveryReport? DeviceRecovery { get; init; }

	public SleepGameActionReceipt? GameAction { get; init; }

	public SleepRetryReceipt? TimeoutRetry { get; init; }

	public static DeviceSleepReport? FromTransition(DateTime? suspendedUtc, DateTime resumedUtc, string source, double? beforeWh, bool gameRunning, bool beforeOnBattery)
	{
		if (!suspendedUtc.HasValue || !(suspendedUtc.Value > resumedUtc))
		{
			return new DeviceSleepReport(suspendedUtc, resumedUtc, source, beforeWh, null, null, gameRunning, beforeOnBattery, !suspendedUtc.HasValue);
		}
		return null;
	}

	public DeviceSleepReport WithBattery(double? afterWh, bool afterOnBattery)
	{
		double? num;
		if (BeforeOnBattery && afterOnBattery)
		{
			double? beforeWh = BeforeWh;
			if (beforeWh.HasValue && beforeWh.GetValueOrDefault() >= 0.0 && afterWh.HasValue && afterWh.GetValueOrDefault() >= 0.0 && !ResumedWithoutSuspend)
			{
				num = Math.Round(beforeWh.Value - afterWh.Value, 2);
				goto IL_007c;
			}
		}
		num = null;
		goto IL_007c;
		IL_007c:
		double? dropWh = num;
		return this with
		{
			AfterWh = afterWh,
			DropWh = dropWh
		};
	}
}
