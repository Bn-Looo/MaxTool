using System.Globalization;

namespace MaxTool.Core.Services;

public static class NetSpeedFormatter
{
	public static string Format(double bytesPerSec)
	{
		if (double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec) || bytesPerSec < 0.0)
		{
			bytesPerSec = 0.0;
		}
		if (bytesPerSec >= 1073741824.0)
		{
			return (bytesPerSec / 1073741824.0).ToString("F1", CultureInfo.InvariantCulture) + " GB/s";
		}
		if (bytesPerSec >= 1048576.0)
		{
			return (bytesPerSec / 1048576.0).ToString("F1", CultureInfo.InvariantCulture) + " MB/s";
		}
		if (bytesPerSec >= 10240.0)
		{
			return (bytesPerSec / 1024.0).ToString("F0", CultureInfo.InvariantCulture) + " KB/s";
		}
		return (bytesPerSec / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + " KB/s";
	}
}
