using System;
using System.Runtime.InteropServices;
using System.Threading;
using MaxTool.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

internal sealed class JoyConHidDevice : IDisposable
{
	private readonly object _writeGate = new object();

	private SafeFileHandle? _handle;

	private byte _packetCounter;

	public string DeviceId { get; }

	public string DevicePath { get; }

	public string Serial { get; }

	public JoyConSide Side { get; }

	public bool IsOpen
	{
		get
		{
			if (_handle != null && !_handle.IsInvalid)
			{
				return !_handle.IsClosed;
			}
			return false;
		}
	}

	public JoyConCalibration LeftCal { get; set; } = JoyConCalibration.Default;


	public JoyConCalibration RightCal { get; set; } = JoyConCalibration.Default;


	public bool Calibrated
	{
		get
		{
			if (!LeftCal.IsCustomLoaded)
			{
				return RightCal.IsCustomLoaded;
			}
			return true;
		}
	}

	public int BatteryPercent { get; set; } = -1;


	public string BatteryLevelText { get; set; } = "未读到";


	public bool Charging { get; set; }

	public JoyConHidDevice(string deviceId, string devicePath, string serial, JoyConSide side, SafeFileHandle handle)
	{
		DeviceId = deviceId;
		DevicePath = devicePath;
		Serial = serial;
		Side = side;
		_handle = handle;
	}

	public bool InitializeStandardFullMode()
	{
		if (!IsOpen)
		{
			return false;
		}
		if (!SendSubcommand(3, new byte[1] { 48 }))
		{
			return false;
		}
		SendSubcommand(64, new byte[1] { 1 });
		SendSubcommand(72, new byte[1] { 1 });
		TryLoadSpiCalibration();
		SetPlayerLeds(1);
		return true;
	}

	public bool SetPlayerLeds(byte mask)
	{
		return SendSubcommand(48, new byte[1] { (byte)(mask & 0xFu) });
	}

	public bool SendRumble(byte[] rumble8)
	{
		if (!IsOpen || rumble8 == null || rumble8.Length < 8)
		{
			return false;
		}
		byte[] array = new byte[10] { 16, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
		lock (_writeGate)
		{
			array[1] = (byte)(_packetCounter++ & 0xFu);
			Array.Copy(rumble8, 0, array, 2, 8);
			return WriteRaw(array);
		}
	}

	public bool SendSubcommand(byte subcmd, byte[] args)
	{
		if (!IsOpen)
		{
			return false;
		}
		byte[] array = new byte[Math.Max(11, 11 + ((args != null) ? args.Length : 0))];
		array[0] = 1;
		lock (_writeGate)
		{
			array[1] = (byte)(_packetCounter++ & 0xFu);
			Array.Copy(JoyConHdRumbleEncoder.NeutralFrame, 0, array, 2, 8);
			array[10] = subcmd;
			if (args != null && args.Length != 0)
			{
				Array.Copy(args, 0, array, 11, args.Length);
			}
			return WriteRaw(array);
		}
	}

	public int ReadReport(byte[] buffer, int timeoutMs)
	{
		SafeFileHandle? handle = _handle;
		if (handle == null || handle.IsInvalid || handle.IsClosed)
		{
			return -1;
		}
		nint num = JoyConHidTransport.CreateEventW(IntPtr.Zero, bManualReset: true, bInitialState: false, null);
		if (num == IntPtr.Zero)
		{
			return -1;
		}
		int num2 = Marshal.SizeOf<NativeOverlapped>();
		nint num3 = Marshal.AllocHGlobal(num2);
		GCHandle gCHandle = default(GCHandle);
		bool flag = false;
		uint lpNumberOfBytesTransferred;
		try
		{
			gCHandle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
			for (int i = 0; i < num2; i++)
			{
				Marshal.WriteByte(num3, i, 0);
			}
			NativeOverlapped structure = default(NativeOverlapped);
			structure.EventHandle = num;
			Marshal.StructureToPtr(structure, num3, fDeleteOld: false);
			if (!JoyConHidTransport.ReadFilePtr(handle, gCHandle.AddrOfPinnedObject(), (uint)buffer.Length, out var lpNumberOfBytesRead, num3))
			{
				if (Marshal.GetLastWin32Error() == 997)
				{
					flag = true;
					if (JoyConHidTransport.WaitForSingleObject(num, (uint)Math.Max(1, timeoutMs)) == 0)
					{
						flag = false;
						return JoyConHidTransport.GetOverlappedResultPtr(handle, num3, out lpNumberOfBytesRead, bWait: false) ? ((int)lpNumberOfBytesRead) : (-1);
					}
					JoyConHidTransport.CancelIoExPtr(handle, num3);
					JoyConHidTransport.GetOverlappedResultPtr(handle, num3, out lpNumberOfBytesTransferred, bWait: true);
					flag = false;
					return 0;
				}
				return -1;
			}
			return (int)lpNumberOfBytesRead;
		}
		catch
		{
			if (flag)
			{
				try
				{
					JoyConHidTransport.CancelIoExPtr(handle, num3);
					JoyConHidTransport.GetOverlappedResultPtr(handle, num3, out lpNumberOfBytesTransferred, bWait: true);
				}
				catch
				{
				}
			}
			return -1;
		}
		finally
		{
			if (gCHandle.IsAllocated)
			{
				gCHandle.Free();
			}
			Marshal.FreeHGlobal(num3);
			JoyConHidTransport.CloseHandle(num);
		}
	}

	private void TryLoadSpiCalibration()
	{
		uint address = ((Side == JoyConSide.Right) ? 32797u : 32786u);
		uint address2 = ((Side == JoyConSide.Right) ? 24646u : 24637u);
		byte[]? array = ReadSpiBytes(address, 9);
		JoyConCalibration? joyConCalibration = ((array != null) ? JoyConCalibration.ParseSpiBlock(array, Side) : null);
		if (joyConCalibration == null)
		{
			array = ReadSpiBytes(address2, 9);
			joyConCalibration = ((array != null) ? JoyConCalibration.ParseSpiBlock(array, Side) : null);
		}
		if (joyConCalibration != null)
		{
			if (Side == JoyConSide.Right)
			{
				RightCal = joyConCalibration;
			}
			else
			{
				LeftCal = joyConCalibration;
			}
		}
	}

	private byte[]? ReadSpiBytes(uint address, byte length)
	{
		byte[] args = new byte[5]
		{
			(byte)(address & 0xFFu),
			(byte)((address >> 8) & 0xFFu),
			(byte)((address >> 16) & 0xFFu),
			(byte)((address >> 24) & 0xFFu),
			length
		};
		if (!SendSubcommand(16, args))
		{
			return null;
		}
		byte[] array = new byte[64];
		for (int i = 0; i < 6; i++)
		{
			int num = ReadReport(array, 35);
			if (num >= 20 && array[0] == 33 && array[14] == 16 && num >= 20 + length)
			{
				byte[] array2 = new byte[length];
				Array.Copy(array, 20, array2, 0, length);
				return array2;
			}
		}
		return null;
	}

	private bool WriteRaw(byte[] data)
	{
		SafeFileHandle? handle = _handle;
		if (handle == null || handle.IsInvalid || handle.IsClosed)
		{
			return false;
		}
		nint num = JoyConHidTransport.CreateEventW(IntPtr.Zero, bManualReset: true, bInitialState: false, null);
		if (num == IntPtr.Zero)
		{
			return false;
		}
		int num2 = Marshal.SizeOf<NativeOverlapped>();
		nint num3 = Marshal.AllocHGlobal(num2);
		GCHandle gCHandle = default(GCHandle);
		bool flag = false;
		uint lpNumberOfBytesTransferred;
		try
		{
			gCHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
			for (int i = 0; i < num2; i++)
			{
				Marshal.WriteByte(num3, i, 0);
			}
			NativeOverlapped structure = default(NativeOverlapped);
			structure.EventHandle = num;
			Marshal.StructureToPtr(structure, num3, fDeleteOld: false);
			if (!JoyConHidTransport.WriteFilePtr(handle, gCHandle.AddrOfPinnedObject(), (uint)data.Length, out var lpNumberOfBytesWritten, num3))
			{
				if (Marshal.GetLastWin32Error() == 997)
				{
					flag = true;
					if (JoyConHidTransport.WaitForSingleObject(num, 80u) == 0)
					{
						flag = false;
						return JoyConHidTransport.GetOverlappedResultPtr(handle, num3, out lpNumberOfBytesWritten, bWait: false) && lpNumberOfBytesWritten != 0;
					}
					JoyConHidTransport.CancelIoExPtr(handle, num3);
					JoyConHidTransport.GetOverlappedResultPtr(handle, num3, out lpNumberOfBytesTransferred, bWait: true);
					flag = false;
					return false;
				}
				return false;
			}
			return lpNumberOfBytesWritten != 0;
		}
		catch
		{
			if (flag)
			{
				try
				{
					JoyConHidTransport.CancelIoExPtr(handle, num3);
					JoyConHidTransport.GetOverlappedResultPtr(handle, num3, out lpNumberOfBytesTransferred, bWait: true);
				}
				catch
				{
				}
			}
			return false;
		}
		finally
		{
			if (gCHandle.IsAllocated)
			{
				gCHandle.Free();
			}
			Marshal.FreeHGlobal(num3);
			JoyConHidTransport.CloseHandle(num);
		}
	}

	public void Dispose()
	{
		SafeFileHandle? safeFileHandle = Interlocked.Exchange(ref _handle, null);
		if (safeFileHandle != null)
		{
			try
			{
				safeFileHandle.Dispose();
			}
			catch
			{
			}
		}
	}
}
