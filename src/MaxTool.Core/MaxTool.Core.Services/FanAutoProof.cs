using System;

namespace MaxTool.Core.Services;

public static class FanAutoProof
{
	public static string Release(Func<bool> send, Func<bool> releaseExternal, Func<bool>? autoBit)
	{
		if (!send() || !releaseExternal())
		{
			return "pending";
		}
		if (autoBit == null)
		{
			return "oem-ack";
		}
		if (!autoBit())
		{
			return "pending";
		}
		return "auto-bit-readback";
	}
}
