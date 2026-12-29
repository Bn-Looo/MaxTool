using System.Collections.Generic;
using System.Linq;

namespace MaxTool.App.Native;

internal sealed record EgpuPanelReading(int Index, int? TempC, int? GpuUsagePercent, int? MemUsagePercent, int? CoreClockMhz, int? MemClockMhz, double? PowerW, double? PowerLimitW, int? MemUsedMb, int? MemTotalMb)
{
	internal static EgpuPanelReading? Select(IEnumerable<NvidiaGpuSensors> samples, string? expectedIdentity)
	{
		string? expectedIdentity2 = expectedIdentity;
		if (string.IsNullOrWhiteSpace(expectedIdentity2))
		{
			return null;
		}
		NvidiaGpuSensors[] array = samples.Where((NvidiaGpuSensors x) => x.Ok && x.AdapterIdentity == expectedIdentity2).Take(2).ToArray();
		if (array.Length != 1)
		{
			return null;
		}
		NvidiaGpuSensors nvidiaGpuSensors = array[0];
		return new EgpuPanelReading(nvidiaGpuSensors.Index, nvidiaGpuSensors.TempValid ? new int?(nvidiaGpuSensors.TempC) : null, nvidiaGpuSensors.UsageValid ? new int?(nvidiaGpuSensors.GpuUsagePercent) : null, nvidiaGpuSensors.UsageValid ? new int?(nvidiaGpuSensors.MemUsagePercent) : null, nvidiaGpuSensors.CoreValid ? new int?(nvidiaGpuSensors.CoreClockMhz) : null, nvidiaGpuSensors.MemClockValid ? new int?(nvidiaGpuSensors.MemClockMhz) : null, nvidiaGpuSensors.PowerValid ? new double?(nvidiaGpuSensors.PowerW) : null, nvidiaGpuSensors.LimitValid ? new double?(nvidiaGpuSensors.PowerLimitW) : null, nvidiaGpuSensors.MemoryValid ? new int?(nvidiaGpuSensors.MemUsedMb) : null, nvidiaGpuSensors.MemoryValid ? new int?(nvidiaGpuSensors.MemTotalMb) : null);
	}
}
