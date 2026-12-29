using System;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

public sealed class DiskTemperatureReader
{
	private struct StoragePropertyQuery
	{
		public int PropertyId;

		public int QueryType;

		public byte AdditionalParameters;
	}

	private struct StorageTemperatureInfo
	{
		public StorageTemperatureInfo() { }

		public ushort Index = default;

		public short Temperature = default;

		public short OverThreshold = default;

		public short UnderThreshold = default;

		public byte OverThresholdChangable = default;

		public byte UnderThresholdChangable = default;

		public byte Reserved0 = default;

		public byte Reserved1 = default;
	}

	private const uint IoctlStorageQueryProperty = 2954240u;

	private const int StorageDeviceTemperatureProperty = 21;

	private const int PropertyStandardQuery = 0;

	private const int DescriptorHeaderSize = 24;

	private const int TemperatureInfoSize = 12;

	private const int MaxTemperatureEntries = 64;

	private const int OutputBufferSize = 1024;

	private const int MaxPhysicalDriveIndex = 15;

	private const int MaxConsecutiveOpenFailures = 3;

	private const double MinValidTempC = 1.0;

	private const double MaxValidTempC = 150.0;

	private static readonly TimeSpan CacheDuration = TimeSpan.FromMilliseconds(500.0);

	private static readonly long CacheTicks = (long)(CacheDuration.TotalSeconds * (double)Stopwatch.Frequency);

	private readonly object _sync = new object();

	private long _lastAttemptTimestamp;

	private bool _refreshing;

	private double? _cachedTemperatureC;

	private const uint FileShareRead = 1u;

	private const uint FileShareWrite = 2u;

	private const uint FileShareDelete = 4u;

	private const uint OpenExisting = 3u;

	private const uint FileAttributeNormal = 128u;

	public double? GetTemperatureC()
	{
		try
		{
			lock (_sync)
			{
				long timestamp = Stopwatch.GetTimestamp();
				if ((_lastAttemptTimestamp == 0L || timestamp - _lastAttemptTimestamp >= CacheTicks) && !_refreshing)
				{
					_refreshing = true;
					_lastAttemptTimestamp = timestamp;
					Task.Run((Action)RefreshOnWorker);
				}
				return _cachedTemperatureC;
			}
		}
		catch
		{
			return _cachedTemperatureC;
		}
	}

	public double? ReadTemperatureC()
	{
		return ReadViaIoctl() ?? ReadViaWmi();
	}

	private static double? ReadViaIoctl()
	{
		double? result = null;
		try
		{
			int num = 0;
			for (int i = 0; i <= 15; i++)
			{
				bool opened;
				double? num2 = ReadPhysicalDriveTemperatureC(i, out opened);
				if (!opened)
				{
					num++;
					if (num >= 3)
					{
						break;
					}
					continue;
				}
				num = 0;
				if (num2.HasValue)
				{
					double valueOrDefault = num2.GetValueOrDefault();
					if (!result.HasValue || valueOrDefault > result.Value)
					{
						result = valueOrDefault;
					}
				}
			}
		}
		catch
		{
			return null;
		}
		return result;
	}

	private static double? ReadViaWmi()
	{
		try
		{
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher(new ManagementScope("\\\\.\\root\\Microsoft\\Windows\\Storage"), new ObjectQuery("SELECT ObjectId FROM MSFT_PhysicalDisk"));
			using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
			double num = 0.0;
			bool flag = false;
			foreach (ManagementObject item in managementObjectCollection)
			{
				using (item)
				{
					foreach (ManagementBaseObject item2 in item.GetRelated("MSFT_StorageReliabilityCounter"))
					{
						using (item2)
						{
							object obj = item2["Temperature"];
							if (obj != null)
							{
								double num2 = Convert.ToDouble(obj);
								if (!(num2 < 1.0) && !(num2 > 150.0) && (!flag || num2 > num))
								{
									num = num2;
									flag = true;
								}
							}
						}
					}
				}
			}
			return flag ? new double?(num) : null;
		}
		catch
		{
			return null;
		}
	}

	private void RefreshOnWorker()
	{
		try
		{
			double? cachedTemperatureC = ReadTemperatureC();
			lock (_sync)
			{
				_cachedTemperatureC = cachedTemperatureC;
			}
		}
		catch
		{
		}
		finally
		{
			lock (_sync)
			{
				_refreshing = false;
			}
		}
	}

	private static double? ReadPhysicalDriveTemperatureC(int driveIndex, out bool opened)
	{
		opened = false;
		SafeFileHandle? safeFileHandle = null;
		nint num = IntPtr.Zero;
		try
		{
			safeFileHandle = CreateFileW($"\\\\.\\PhysicalDrive{driveIndex}", 0u, 7u, IntPtr.Zero, 3u, 128u, IntPtr.Zero);
			if (safeFileHandle.IsInvalid)
			{
				return null;
			}
			opened = true;
			StoragePropertyQuery storagePropertyQuery = default(StoragePropertyQuery);
			storagePropertyQuery.PropertyId = 21;
			storagePropertyQuery.QueryType = 0;
			storagePropertyQuery.AdditionalParameters = 0;
			StoragePropertyQuery inBuffer = storagePropertyQuery;
			num = Marshal.AllocHGlobal(1024);
			if (!DeviceIoControl(safeFileHandle, 2954240u, ref inBuffer, (uint)Marshal.SizeOf<StoragePropertyQuery>(), num, 1024u, out var bytesReturned, IntPtr.Zero) || bytesReturned < 24)
			{
				return null;
			}
			ushort val = (ushort)Marshal.ReadInt16(num, 12);
			int val2 = (int)((bytesReturned - 24) / 12);
			int num2 = Math.Min(Math.Min(val, val2), 64);
			double num3 = 0.0;
			bool flag = false;
			for (int i = 0; i < num2; i++)
			{
				double num4 = Marshal.PtrToStructure<StorageTemperatureInfo>(IntPtr.Add(num, 24 + i * 12)).Temperature;
				if (!(num4 < 1.0) && !(num4 > 150.0) && (!flag || num4 > num3))
				{
					num3 = num4;
					flag = true;
				}
			}
			return flag ? new double?(num3) : null;
		}
		catch
		{
			return null;
		}
		finally
		{
			if (num != IntPtr.Zero)
			{
				Marshal.FreeHGlobal(num);
			}
			safeFileHandle?.Dispose();
		}
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool DeviceIoControl(SafeFileHandle device, uint ioControlCode, ref StoragePropertyQuery inBuffer, uint inBufferSize, nint outBuffer, uint outBufferSize, out uint bytesReturned, nint overlapped);
}
