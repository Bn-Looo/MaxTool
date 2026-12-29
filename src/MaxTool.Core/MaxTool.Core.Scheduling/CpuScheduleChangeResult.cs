namespace MaxTool.Core.Scheduling;

public sealed record CpuScheduleChangeResult(bool Ok, bool Changed, string ReasonCode)
{
	public static CpuScheduleChangeResult Success(bool changed)
	{
		return new CpuScheduleChangeResult(Ok: true, changed, changed ? "ok" : "unchanged");
	}

	public static CpuScheduleChangeResult Failure(string reasonCode)
	{
		return new CpuScheduleChangeResult(Ok: false, Changed: false, reasonCode);
	}
}
