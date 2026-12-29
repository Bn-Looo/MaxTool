using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Services;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

public sealed class GpdVendorHidMenuListener : IDisposable
{
	private sealed class NativeScratch : IDisposable
	{
		private readonly nint _payload;

		private readonly nint _overlapped;

		public nint DataPointer => _payload;

		public nint OverlappedPointer => _overlapped;

		private NativeScratch(nint payload, nint overlapped)
		{
			_payload = payload;
			_overlapped = overlapped;
		}

		public static NativeScratch Acquire()
		{
			nint payload = Marshal.AllocHGlobal(64);
			nint overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<OVERLAPPED>());
			return new NativeScratch(payload, overlapped);
		}

		public void Dispose()
		{
			Marshal.FreeHGlobal(_overlapped);
			Marshal.FreeHGlobal(_payload);
		}
	}

	private struct OVERLAPPED
	{
		public OVERLAPPED() { }

		public nuint Status = default;

		public nuint StatusHigh = default;

		public uint OffsetLow = default;

		public uint OffsetHigh = default;

		public nint hEvent;
	}

	private const int ReportCapacity = 64;

	private const int ErrorIoPending = 997;

	private const int RetryGapMs = 2000;

	private const int WaitQuantumMs = 300;

	private const uint GenericReadWrite = 3221225472u;

	private const uint ShareBoth = 3u;

	private const uint OpenIfPresent = 3u;

	private const uint OverlappedFlag = 1073741824u;

	private const uint WaitObject0 = 0u;

	private const uint WaitTimeout = 258u;

	private readonly CancellationTokenSource _stopSignal = new CancellationTokenSource();

	private readonly GpdVendorHidMenuParser _decoder = new GpdVendorHidMenuParser();

	private Task? _pump;

	public bool IsConnected { get; private set; }

	public string ConnectedDeviceLabel { get; private set; } = string.Empty;


	public string LastOpenError { get; private set; } = string.Empty;


	public event Action? MenuButtonPressed;

	public void Start()
	{
		if (_pump == null)
		{
			CancellationToken token = _stopSignal.Token;
			_pump = Task.Factory.StartNew(delegate
			{
				RunReader(token);
			}, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
		}
	}

	private void RunReader(CancellationToken token)
	{
		using NativeScratch buffers = NativeScratch.Acquire();
		while (!token.IsCancellationRequested)
		{
			ushort vendorId;
			ushort productId;
			string? text = GpdControllerService.FindVendorHidInputPath(out vendorId, out productId);
			if (string.IsNullOrWhiteSpace(text))
			{
				BackOff("未检测到 VID_2F24 (UsagePage=0xFF00) 硬件通道", token);
				continue;
			}
			using SafeFileHandle safeFileHandle = OpenHandle(text);
			if (safeFileHandle.IsInvalid)
			{
				int lastWin32Error = Marshal.GetLastWin32Error();
				BackOff($"打开 {vendorId:X4}:{productId:X4} HID 失败 (Win32={lastWin32Error})", token);
				continue;
			}
			nint num = CreateEventW(0, manualReset: true, initialState: false, null);
			if (num == 0)
			{
				int lastWin32Error2 = Marshal.GetLastWin32Error();
				BackOff($"CreateEvent 失败 (Win32={lastWin32Error2})", token);
				continue;
			}
			try
			{
				MarkOnline(vendorId, productId);
				ReceiveLoop(safeFileHandle, num, buffers, token);
			}
			finally
			{
				IsConnected = false;
				ConnectedDeviceLabel = string.Empty;
				try
				{
					CancelIo(safeFileHandle);
				}
				catch
				{
				}
				CloseHandle(num);
			}
		}
	}

	private void MarkOnline(ushort vid, ushort pid)
	{
		IsConnected = true;
		ConnectedDeviceLabel = $"{vid:X4}:{pid:X4} (UP=0xFF00)";
		LastOpenError = string.Empty;
		_decoder.Reset();
	}

	private void BackOff(string reason, CancellationToken token)
	{
		IsConnected = false;
		ConnectedDeviceLabel = string.Empty;
		LastOpenError = reason;
		_decoder.Reset();
		token.WaitHandle.WaitOne(2000);
	}

	private void ReceiveLoop(SafeFileHandle device, nint signal, NativeScratch buffers, CancellationToken token)
	{
		while (!token.IsCancellationRequested)
		{
			ResetEvent(signal);
			OVERLAPPED structure = default(OVERLAPPED);
			structure.hEvent = signal;
			Marshal.StructureToPtr(structure, buffers.OverlappedPointer, fDeleteOld: false);
			if (!ReadFile(device, buffers.DataPointer, 64u, out var bytesRead, buffers.OverlappedPointer))
			{
				int lastWin32Error = Marshal.GetLastWin32Error();
				if (lastWin32Error != 997)
				{
					LastOpenError = $"ReadFile 失败 (Win32={lastWin32Error})";
					break;
				}
				if (!WaitForTransfer(device, signal, buffers.OverlappedPointer, token, out bytesRead))
				{
					break;
				}
			}
			PublishReport(buffers.DataPointer, bytesRead);
		}
	}

	private bool WaitForTransfer(SafeFileHandle device, nint signal, nint overlappedPtr, CancellationToken token, out uint transferred)
	{
		transferred = 0u;
		while (!token.IsCancellationRequested)
		{
			uint num = WaitForSingleObject(signal, 300u);
			if (num == 0)
			{
				if (GetOverlappedResult(device, overlappedPtr, out transferred, wait: true))
				{
					return true;
				}
				LastOpenError = $"GetOverlappedResult 失败 (Win32={Marshal.GetLastWin32Error()})";
				return false;
			}
			if (num != 258)
			{
				LastOpenError = $"WaitForSingleObject 异常 (0x{num:X8})";
				break;
			}
		}
		CancelIo(device);
		GetOverlappedResult(device, overlappedPtr, out var _, wait: true);
		return false;
	}

	private void PublishReport(nint payload, uint received)
	{
		if (received != 0)
		{
			int num = (int)Math.Min(received, 64u);
			byte[] array = new byte[num];
			Marshal.Copy(payload, array, 0, num);
			if (!GpdControllerService.IsConfigTransferActive && _decoder.ProcessReport(array))
			{
				this.MenuButtonPressed?.Invoke();
			}
		}
	}

	public void Dispose()
	{
		_stopSignal.Cancel();
		try
		{
			_pump?.Wait(600);
		}
		catch
		{
		}
		_stopSignal.Dispose();
	}

	private static SafeFileHandle OpenHandle(string path)
	{
		return CreateFile(path, 3221225472u, 3u, 0, 3u, 1073741824u, 0);
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ReadFile(SafeFileHandle hFile, nint buffer, uint bytesToRead, out uint bytesRead, nint overlapped);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetOverlappedResult(SafeFileHandle hFile, nint overlapped, out uint transferred, [MarshalAs(UnmanagedType.Bool)] bool wait);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool CancelIo(SafeFileHandle hFile);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint CreateEventW(nint eventAttributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset, [MarshalAs(UnmanagedType.Bool)] bool initialState, string? name);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool ResetEvent(nint hEvent);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

	[DllImport("kernel32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool CloseHandle(nint handle);
}
