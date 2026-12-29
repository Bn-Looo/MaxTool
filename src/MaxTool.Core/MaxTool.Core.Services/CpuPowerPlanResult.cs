using System;

namespace MaxTool.Core.Services;

public sealed record CpuPowerPlanResult(Guid Scheme, bool SameActivePlan, CpuPowerSlot Ac, CpuPowerSlot Dc, bool OperationAccepted)
{
	public bool Complete
	{
		get
		{
			if (SameActivePlan && OperationAccepted && Ac.Verified)
			{
				return Dc.Verified;
			}
			return false;
		}
	}

	public string State
	{
		get
		{
			if (!Complete)
			{
				if (SameActivePlan)
				{
					if ((!Ac.Requested || !Ac.Verified) && (!Dc.Requested || !Dc.Verified))
					{
						return "not-confirmed";
					}
					return "partial";
				}
				return "plan-changed";
			}
			return "verified";
		}
	}

	public string Describe(string unit = "")
	{
		string unit2 = unit;
		return (SameActivePlan ? "" : "电源计划已切换；") + "插电：" + Slot(Ac) + "；电池：" + Slot(Dc);
		string Slot(CpuPowerSlot x)
		{
			if (x.Requested)
			{
				if (x.Verified)
				{
					return $"已核验 {x.Readback}{unit2}";
				}
				return $"未核验（目标 {x.Target?.ToString() ?? "未知"}{unit2}，读回 {x.Readback?.ToString() ?? "未知"}{unit2}" + ((x.WriteCode.GetValueOrDefault() != 0) ? $"，写入错误 {x.WriteCode}" : "") + "）";
			}
			return "未改";
		}
	}
}
