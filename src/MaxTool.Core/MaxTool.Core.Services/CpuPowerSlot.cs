namespace MaxTool.Core.Services;

public sealed record CpuPowerSlot(bool Requested, uint? Target, uint? Readback, uint? WriteCode)
{
	public bool Verified
	{
		get
		{
			bool flag = !Requested;
			if (!flag)
			{
				bool flag2 = Target.HasValue;
				if (flag2)
				{
					uint? writeCode = WriteCode;
					flag2 = ((!writeCode.HasValue || writeCode.GetValueOrDefault() == 0) ? true : false);
				}
				flag = flag2 && Readback == Target;
			}
			return flag;
		}
	}
}
