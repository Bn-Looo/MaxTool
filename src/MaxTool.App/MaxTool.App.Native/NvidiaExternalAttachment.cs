using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MaxTool.App.Native;

internal static class NvidiaExternalAttachment
{
	internal sealed record Snapshot(string Connection, string Target, bool DriverReady, string Name = "", string Identity = "", nint Handle = 0, string AttachmentToken = "", int NvmlIndex = -1);

	private struct PciInfo
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)]
		public string BusIdLegacy;

		public uint Domain;

		public uint Bus;

		public uint Device;

		public uint PciDeviceId;

		public uint PciSubSystemId;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string BusId;
	}

	private static readonly object NvmlGate = new object();

	private static bool _initialized;

	private const int Success = 0;

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int nvmlInit_v2();

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int nvmlShutdown();

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int nvmlDeviceGetCount_v2(out uint count);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int nvmlDeviceGetUUID(nint device, StringBuilder text, uint length);

	[DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int nvmlDeviceGetPciInfo_v3(nint device, ref PciInfo pci);

	internal static bool TryParseBusId(string? value, out uint domain, out uint bus, out uint device, out uint function)
	{
		domain = (bus = (device = (function = 0u)));
		string[] array = (value ?? string.Empty).Trim().Split(':', '.');
		if (array.Length == 4 && uint.TryParse(array[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out domain) && uint.TryParse(array[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bus) && bus <= 255 && uint.TryParse(array[2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out device) && device <= 31 && uint.TryParse(array[3], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out function))
		{
			return function <= 7;
		}
		return false;
	}

	internal static void ResetNvml()
	{
		lock (NvmlGate)
		{
			if (_initialized)
			{
				try
				{
					nvmlShutdown();
				}
				catch
				{
				}
				_initialized = false;
			}
		}
	}

	private static string? FindUniqueIdentity(uint targetBus, uint address, out int matchedIndex)
	{
		matchedIndex = -1;
		lock (NvmlGate)
		{
			if (!_initialized)
			{
				_initialized = nvmlInit_v2() == 0;
				if (!_initialized)
				{
					return null;
				}
			}
			if (nvmlDeviceGetCount_v2(out var count) != 0 || count == 0 || count > 64)
			{
				if (_initialized)
				{
					try
					{
						nvmlShutdown();
					}
					catch
					{
					}
					_initialized = false;
				}
				if (!NvidiaDriverControl.IsReadyNow())
				{
					return null;
				}
				_initialized = nvmlInit_v2() == 0;
				if (!_initialized || nvmlDeviceGetCount_v2(out count) != 0 || count == 0 || count > 64)
				{
					return null;
				}
			}
			uint num = address >> 16;
			uint num2 = address & 0xFFFFu;
			if (num > 31 || num2 > 7)
			{
				return null;
			}
			string? text = null;
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for (uint num3 = 0u; num3 < count; num3++)
			{
				if (nvmlDeviceGetHandleByIndex_v2(num3, out var device) != 0 || device == IntPtr.Zero)
				{
					return null;
				}
				PciInfo pciInfo = default(PciInfo);
				pciInfo.BusIdLegacy = "";
				pciInfo.BusId = "";
				PciInfo pci = pciInfo;
				if (nvmlDeviceGetPciInfo_v3(device, ref pci) != 0 || !TryParseBusId(pci.BusId, out var domain, out var bus, out var device2, out var function) || pci.Domain != domain || pci.Bus != bus || pci.Device != device2)
				{
					return null;
				}
				StringBuilder stringBuilder = new StringBuilder(96);
				if (nvmlDeviceGetUUID(device, stringBuilder, (uint)stringBuilder.Capacity) != 0)
				{
					return null;
				}
				string text2 = stringBuilder.ToString();
				if (!text2.StartsWith("GPU-", StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(text2.AsSpan(4), "D", out var result) || result == Guid.Empty || !hashSet.Add(text2))
				{
					return null;
				}
				if (bus == targetBus)
				{
					if (text != null || device2 != num || function != num2)
					{
						return null;
					}
					text = text2.ToUpperInvariant();
					matchedIndex = (int)num3;
				}
			}
			return (text == null) ? null : ("nvml-v1:" + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(text))));
		}
	}

	internal static string? SensorIdentity(nint handle)
	{
		StringBuilder stringBuilder = new StringBuilder(96);
		if (handle == IntPtr.Zero || nvmlDeviceGetUUID(handle, stringBuilder, (uint)stringBuilder.Capacity) != 0)
		{
			return null;
		}
		string text = stringBuilder.ToString();
		if (!text.StartsWith("GPU-", StringComparison.OrdinalIgnoreCase) || !Guid.TryParseExact(text.AsSpan(4), "D", out var result) || result == Guid.Empty)
		{
			return null;
		}
		return "nvml-v1:" + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(text.ToUpperInvariant())));
	}

	internal static Snapshot Read()
	{
		try
		{
			var (flag, source) = NvidiaDriverControl.ReadNvidiaDisplayTargets();
			if (!flag)
			{
				return new Snapshot("unknown", "not-ready", DriverReady: false);
			}
			NvidiaDriverControl.NvidiaDisplayTarget[] array = source.Where(delegate(NvidiaDriverControl.NvidiaDisplayTarget x)
			{
				uint? removalPolicy2 = x.RemovalPolicy;
				return (removalPolicy2.HasValue && removalPolicy2.GetValueOrDefault() - 2 <= 1) ? true : false;
			}).ToArray();
			bool flag2 = source.Any(delegate(NvidiaDriverControl.NvidiaDisplayTarget x)
			{
				uint? removalPolicy = x.RemovalPolicy;
				bool flag3 = ((removalPolicy.HasValue && removalPolicy.GetValueOrDefault() - 1 <= 2) ? true : false);
				return !flag3;
			});
			if (array.Length == 0)
			{
				return new Snapshot(flag2 ? "unknown" : "disconnected", "not-ready", DriverReady: false);
			}
			if (array.Length != 1 || flag2)
			{
				return new Snapshot("attached", "ambiguous", DriverReady: false);
			}
			NvidiaDriverControl.NvidiaDisplayTarget nvidiaDisplayTarget = array[0];
			if (!nvidiaDisplayTarget.DriverReady)
			{
				return new Snapshot(nvidiaDisplayTarget.HasProblem ? "attached" : "enumerating", "not-ready", DriverReady: false);
			}
			uint? bus = nvidiaDisplayTarget.Bus;
			if (bus.HasValue)
			{
				uint valueOrDefault = bus.GetValueOrDefault();
				bus = nvidiaDisplayTarget.Address;
				if (bus.HasValue)
				{
					uint valueOrDefault2 = bus.GetValueOrDefault();
					if (NvidiaNvApi.Available)
					{
						nint[] array2 = NvidiaNvApi.EnumerateGpus();
						if (array2.Length == 0)
						{
							return new Snapshot("enumerating", "not-ready", DriverReady: true);
						}
						nint num = IntPtr.Zero;
						nint[] array3 = array2;
						foreach (nint num2 in array3)
						{
							if (num2 == IntPtr.Zero || !NvidiaNvApi.TryGetBusId(num2, out var bus2))
							{
								return new Snapshot("attached", "not-ready", DriverReady: true);
							}
							if (bus2 == valueOrDefault)
							{
								if (num != IntPtr.Zero)
								{
									return new Snapshot("attached", "ambiguous", DriverReady: true);
								}
								num = num2;
							}
						}
						if (num == IntPtr.Zero)
						{
							return new Snapshot("enumerating", "not-ready", DriverReady: true);
						}
						string name = NvidiaNvApi.GetName(num);
						int matchedIndex;
						string? text = FindUniqueIdentity(valueOrDefault, valueOrDefault2, out matchedIndex);
						if (text == null)
						{
							return new Snapshot("attached", "not-ready", DriverReady: true, name);
						}
						IFormatProvider invariantCulture = CultureInfo.InvariantCulture;
						DefaultInterpolatedStringHandler handler = new DefaultInterpolatedStringHandler(3, 4, invariantCulture);
						handler.AppendFormatted(nvidiaDisplayTarget.DevInst, "X");
						handler.AppendLiteral(":");
						nint num3 = num;
						handler.AppendFormatted(((IntPtr)num3).ToInt64(), "X");
						handler.AppendLiteral(":");
						handler.AppendFormatted(valueOrDefault, "X");
						handler.AppendLiteral(":");
						handler.AppendFormatted(valueOrDefault2, "X");
						string attachmentToken = string.Create(invariantCulture, ref handler);
						return new Snapshot("attached", "ready", DriverReady: true, name, text, num, attachmentToken, matchedIndex);
					}
				}
			}
			return new Snapshot("attached", "not-ready", DriverReady: true);
		}
		catch
		{
			return new Snapshot("unknown", "not-ready", DriverReady: false);
		}
	}

	internal static bool IsCompetingTunerRunning()
	{
		try
		{
			string[] array = new string[4] { "MSIAfterburner", "PrecisionX_x64", "GPU-Tweak-III", "GPUTweakIII" };
			for (int i = 0; i < array.Length; i++)
			{
				Process[] processesByName = Process.GetProcessesByName(array[i]);
				try
				{
					if (processesByName.Length != 0)
					{
						return true;
					}
				}
				finally
				{
					Process[] array2 = processesByName;
					for (int j = 0; j < array2.Length; j++)
					{
						array2[j].Dispose();
					}
				}
			}
			return false;
		}
		catch
		{
			return true;
		}
	}
}
