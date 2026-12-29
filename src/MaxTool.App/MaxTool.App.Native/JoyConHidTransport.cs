using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using MaxTool.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

internal static class JoyConHidTransport
{
	private struct SP_DEVICE_INTERFACE_DATA
	{
		public uint cbSize;

		public Guid InterfaceClassGuid;

		public uint Flags;

		public nint Reserved;
	}

	private struct HIDD_ATTRIBUTES
	{
		public uint Size;

		public ushort VendorID;

		public ushort ProductID;

		public ushort VersionNumber;
	}

	private const uint DIGCF_PRESENT = 2u;

	private const uint DIGCF_DEVICEINTERFACE = 16u;

	private const uint GENERIC_READ = 2147483648u;

	private const uint GENERIC_WRITE = 1073741824u;

	private const uint FILE_SHARE_READ = 1u;

	private const uint FILE_SHARE_WRITE = 2u;

	private const uint OPEN_EXISTING = 3u;

	private const uint FILE_FLAG_OVERLAPPED = 1073741824u;

	[DllImport("hid.dll")]
	private static extern void HidD_GetHidGuid(out Guid hidGuid);

	[DllImport("hid.dll")]
	private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

	[DllImport("hid.dll", CharSet = CharSet.Unicode)]
	private static extern bool HidD_GetSerialNumberString(SafeFileHandle hidDeviceObject, StringBuilder buffer, int bufferLength);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, nint hwndParent, uint flags);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiEnumDeviceInterfaces(nint deviceInfoSet, nint deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

	[DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool SetupDiGetDeviceInterfaceDetailW(nint deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, nint detailData, uint detailDataSize, out uint requiredSize, nint deviceInfoData);

	[DllImport("setupapi.dll", SetLastError = true)]
	private static extern bool SetupDiDestroyDeviceInfoList(nint deviceInfoSet);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

	[DllImport("kernel32.dll", EntryPoint = "ReadFile", SetLastError = true)]
	internal static extern bool ReadFilePtr(SafeFileHandle hFile, nint lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, nint lpOverlapped);

	[DllImport("kernel32.dll", EntryPoint = "WriteFile", SetLastError = true)]
	internal static extern bool WriteFilePtr(SafeFileHandle hFile, nint lpBuffer, uint nNumberOfBytesToWrite, out uint lpNumberOfBytesWritten, nint lpOverlapped);

	[DllImport("kernel32.dll", EntryPoint = "GetOverlappedResult", SetLastError = true)]
	internal static extern bool GetOverlappedResultPtr(SafeFileHandle hFile, nint lpOverlapped, out uint lpNumberOfBytesTransferred, bool bWait);

	[DllImport("kernel32.dll", EntryPoint = "CancelIoEx", SetLastError = true)]
	internal static extern bool CancelIoExPtr(SafeFileHandle hFile, nint lpOverlapped);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	internal static extern nint CreateEventW(nint lpEventAttributes, bool bManualReset, bool bInitialState, string? lpName);

	[DllImport("kernel32.dll", SetLastError = true)]
	internal static extern uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

	[DllImport("kernel32.dll", SetLastError = true)]
	internal static extern bool CloseHandle(nint hObject);

	public static List<JoyConDeviceDto> EnumerateDevices()
	{
		List<JoyConDeviceDto> list = new List<JoyConDeviceDto>();
		if (!OperatingSystem.IsWindows())
		{
			return list;
		}
		HidD_GetHidGuid(out var hidGuid);
		nint num = SetupDiGetClassDevsW(ref hidGuid, null, IntPtr.Zero, 18u);
		if (num == IntPtr.Zero || num == new IntPtr(-1))
		{
			return list;
		}
		try
		{
			SP_DEVICE_INTERFACE_DATA deviceInterfaceData = default(SP_DEVICE_INTERFACE_DATA);
			deviceInterfaceData.cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>();
			for (uint num2 = 0u; SetupDiEnumDeviceInterfaces(num, IntPtr.Zero, ref hidGuid, num2, ref deviceInterfaceData); num2++)
			{
				SetupDiGetDeviceInterfaceDetailW(num, ref deviceInterfaceData, IntPtr.Zero, 0u, out var requiredSize, IntPtr.Zero);
				if (requiredSize < 8 || requiredSize > 4096)
				{
					continue;
				}
				nint num3 = Marshal.AllocHGlobal((int)requiredSize);
				try
				{
					Marshal.WriteInt32(num3, (IntPtr.Size == 8) ? 8 : 6);
					if (!SetupDiGetDeviceInterfaceDetailW(num, ref deviceInterfaceData, num3, requiredSize, out var _, IntPtr.Zero))
					{
						continue;
					}
					string text = Marshal.PtrToStringUni(num3 + 4) ?? string.Empty;
					if (!text.Contains("057e", StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					using SafeFileHandle safeFileHandle = CreateFileW(text, 0u, 3u, IntPtr.Zero, 3u, 0u, IntPtr.Zero);
					if (safeFileHandle.IsInvalid)
					{
						continue;
					}
					HIDD_ATTRIBUTES attributes = default(HIDD_ATTRIBUTES);
					attributes.Size = (uint)Marshal.SizeOf<HIDD_ATTRIBUTES>();
					if (HidD_GetAttributes(safeFileHandle, ref attributes) && attributes.VendorID == 1406)
					{
						JoyConSide joyConSide = attributes.ProductID switch
						{
							8198 => JoyConSide.Left, 
							8199 => JoyConSide.Right, 
							_ => JoyConSide.Unknown, 
						};
						if (joyConSide != 0)
						{
							StringBuilder stringBuilder = new StringBuilder(128);
							string text2 = (HidD_GetSerialNumberString(safeFileHandle, stringBuilder, stringBuilder.Capacity * 2) ? stringBuilder.ToString().Trim() : string.Empty);
							string deviceId = ((!string.IsNullOrWhiteSpace(text2)) ? (joyConSide.ToString().ToLowerInvariant() + ":" + text2) : $"{joyConSide.ToString().ToLowerInvariant()}:path-{ComputeStablePathHash(text):X16}");
							list.Add(new JoyConDeviceDto
							{
								DeviceId = deviceId,
								DevicePath = text,
								Serial = text2,
								Side = joyConSide.ToString().ToLowerInvariant(),
								Connected = true
							});
						}
					}
				}
				finally
				{
					Marshal.FreeHGlobal(num3);
				}
			}
		}
		catch
		{
		}
		finally
		{
			SetupDiDestroyDeviceInfoList(num);
		}
		return list;
	}

	private static ulong ComputeStablePathHash(string path)
	{
		ulong num = 14695981039346656037uL;
		string text = (path ?? string.Empty).Trim().ToLowerInvariant();
		foreach (char c in text)
		{
			num ^= c;
			num *= 1099511628211L;
		}
		return num;
	}

	public static JoyConHidDevice? OpenDevice(JoyConDeviceDto dto)
	{
		if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(dto.DevicePath))
		{
			return null;
		}
		try
		{
			SafeFileHandle safeFileHandle = CreateFileW(dto.DevicePath, 3221225472u, 3u, IntPtr.Zero, 3u, 1073741824u, IntPtr.Zero);
			if (safeFileHandle.IsInvalid)
			{
				safeFileHandle.Dispose();
				return null;
			}
			JoyConSide side = ((!string.Equals(dto.Side, "right", StringComparison.OrdinalIgnoreCase)) ? JoyConSide.Left : JoyConSide.Right);
			return new JoyConHidDevice(dto.DeviceId, dto.DevicePath, dto.Serial, side, safeFileHandle);
		}
		catch
		{
			return null;
		}
	}
}
