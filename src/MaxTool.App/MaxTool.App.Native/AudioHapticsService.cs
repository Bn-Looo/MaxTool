using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class AudioHapticsService : IDisposable
{
	private readonly record struct SimpleWaveFormat(int SampleRate, int Channels, int BitsPerSample, bool IsFloat);

	[ComImport]
	[Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
	private class MMDeviceEnumeratorCom
	{
	}

	[ComImport]
	[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDeviceEnumerator
	{
		[PreserveSig]
		int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out nint ppDevices);

		[PreserveSig]
		int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
	}

	[ComImport]
	[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IMMDevice
	{
		[PreserveSig]
		int Activate(ref Guid iid, uint dwClsCtx, nint pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
	}

	[ComImport]
	[Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioClient
	{
		[PreserveSig]
		int Initialize(uint shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, nint pFormat, nint audioSessionGuid);

		[PreserveSig]
		int GetBufferSize(out uint pNumBufferFrames);

		[PreserveSig]
		int GetStreamLatency(out long phnsLatency);

		[PreserveSig]
		int GetCurrentPadding(out uint pNumPaddingFrames);

		[PreserveSig]
		int IsFormatSupported(uint shareMode, nint pFormat, out nint ppClosestMatch);

		[PreserveSig]
		int GetMixFormat(out nint ppDeviceFormat);

		[PreserveSig]
		int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);

		[PreserveSig]
		int Start();

		[PreserveSig]
		int Stop();

		[PreserveSig]
		int Reset();

		[PreserveSig]
		int SetEventHandle(nint eventHandle);

		[PreserveSig]
		int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
	}

	[ComImport]
	[Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioCaptureClient
	{
		[PreserveSig]
		int GetBuffer(out nint ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);

		[PreserveSig]
		int ReleaseBuffer(uint numFramesRead);

		[PreserveSig]
		int GetNextPacketSize(out uint pNumFramesInNextPacket);
	}

	private const uint AUDCLNT_SHAREMODE_SHARED = 0u;

	private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 131072u;

	private const uint AUDCLNT_BUFFERFLAGS_SILENT = 2u;

	private const ushort WAVE_FORMAT_PCM = 1;

	private const ushort WAVE_FORMAT_IEEE_FLOAT = 3;

	private const ushort WAVE_FORMAT_EXTENSIBLE = 65534;

	private static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid("00000003-0000-0010-8000-00AA00389B71");

	private readonly object _gate = new object();

	private readonly AudioHapticsProcessor _processor = new AudioHapticsProcessor();

	private CancellationTokenSource? _cts;

	private int _workerGeneration;

	private Thread? _worker;

	private bool _enabled;

	private bool _epochYield;

	private bool _epochDrain;

	private bool _ordinarySuspend;

	private bool _waitForOrdinaryResume;

	private volatile bool _running;

	private volatile bool _disposed;

	private int _intensity = 55;

	private int _lowMinHz = 20;

	private int _lowMaxHz = 100;

	private int _highMinHz = 100;

	private int _highMaxHz = 350;

	private ushort _lastLeft;

	private ushort _lastRight;

	private string _lastError = string.Empty;

	internal void ObserveOrdinarySuspend(bool suspend)
	{
		lock (_gate)
		{
			_ordinarySuspend = suspend;
			if (!suspend && _waitForOrdinaryResume)
			{
				_waitForOrdinaryResume = false;
				ResumeAfterEpochLocked();
			}
		}
	}

	private void ResumeAfterEpochLocked()
	{
		if (_ordinarySuspend)
		{
			_waitForOrdinaryResume = true;
		}
		else if (!_disposed && _enabled && !_epochYield && !_epochDrain && _worker == null)
		{
			StartWorkerLocked();
		}
	}

	internal void SetEpochYield(bool hold)
	{
		lock (_gate)
		{
			if (_disposed || hold == _epochYield)
			{
				return;
			}
			_epochYield = hold;
			if (!hold)
			{
				ResumeAfterEpochLocked();
			}
			else
			{
				if (_epochDrain)
				{
					return;
				}
				Thread? old = _worker;
				if (old == null)
				{
					return;
				}
				_epochDrain = true;
				_cts?.Cancel();
				Task.Run(delegate
				{
					old.Join();
					lock (_gate)
					{
						_epochDrain = false;
						if (_worker == old)
						{
							_worker = null;
							_cts?.Dispose();
							_cts = null;
							if (!_epochYield)
							{
								ResumeAfterEpochLocked();
							}
						}
					}
				});
			}
		}
	}

	public void Configure(bool enabled, int intensity, int lowMinHz, int lowMaxHz, int highMinHz, int highMaxHz)
	{
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			_intensity = Math.Clamp(intensity, 0, 100);
			_lowMinHz = Math.Clamp(lowMinHz, 15, 250);
			_lowMaxHz = Math.Clamp(lowMaxHz, _lowMinHz + 10, 400);
			_highMinHz = Math.Clamp(highMinHz, 60, 1000);
			_highMaxHz = Math.Clamp(highMaxHz, _highMinHz + 20, 4000);
			_processor.IntensityPercent = _intensity;
			_processor.LowMinHz = _lowMinHz;
			_processor.LowMaxHz = _lowMaxHz;
			_processor.HighMinHz = _highMinHz;
			_processor.HighMaxHz = _highMaxHz;
			if (_enabled == enabled)
			{
				return;
			}
			_enabled = enabled;
			if (!_epochYield && !_epochDrain && !_waitForOrdinaryResume)
			{
				if (enabled)
				{
					StartWorkerLocked();
				}
				else
				{
					StopWorkerLocked();
				}
			}
		}
	}

	public AudioHapticsStatus GetStatus()
	{
		lock (_gate)
		{
			return new AudioHapticsStatus(_enabled, _running, _intensity, _lowMinHz, _lowMaxHz, _highMinHz, _highMaxHz, _lastLeft, _lastRight, _lastError);
		}
	}

	private void StartWorkerLocked()
	{
		StopWorkerLocked();
		_processor.Reset();
		_lastError = string.Empty;
		_cts = new CancellationTokenSource();
		CancellationToken token = _cts.Token;
		int gen = Interlocked.Increment(ref _workerGeneration);
		_worker = new Thread((ThreadStart)delegate
		{
			CaptureLoop(token, gen);
		})
		{
			IsBackground = true,
			Name = "MaxTool-AudioHaptics"
		};
		_worker.SetApartmentState(ApartmentState.MTA);
		_worker.Start();
	}

	private void StopWorkerLocked()
	{
		Interlocked.Increment(ref _workerGeneration);
		try
		{
			_cts?.Cancel();
		}
		catch
		{
		}
		Thread? worker = _worker;
		_worker = null;
		if (worker != null && worker.IsAlive)
		{
			try
			{
				worker.Join(400);
			}
			catch
			{
			}
		}
		try
		{
			_cts?.Dispose();
		}
		catch
		{
		}
		_cts = null;
		_running = false;
		_lastLeft = 0;
		_lastRight = 0;
		XInputInterop.SetVibration(0, 0);
	}

	private void CaptureLoop(CancellationToken ct, int generation)
	{
		while (!ct.IsCancellationRequested && Volatile.Read(ref _workerGeneration) == generation)
		{
			IMMDeviceEnumerator? iMMDeviceEnumerator = null;
			IMMDevice? ppEndpoint = null;
			IAudioClient? audioClient = null;
			IAudioCaptureClient? audioCaptureClient = null;
			nint ppDeviceFormat = IntPtr.Zero;
			try
			{
				iMMDeviceEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
				int defaultAudioEndpoint = iMMDeviceEnumerator.GetDefaultAudioEndpoint(0, 0, out ppEndpoint);
				if (defaultAudioEndpoint != 0 || ppEndpoint == null)
				{
					SetError($"未找到默认音频输出设备 (0x{defaultAudioEndpoint:X8})");
					if (WaitOrCancel(ct, 1500))
					{
						break;
					}
					continue;
				}
				Guid iid = typeof(IAudioClient).GUID;
				defaultAudioEndpoint = ppEndpoint.Activate(ref iid, 23u, IntPtr.Zero, out object ppInterface);
				if (defaultAudioEndpoint != 0 || !(ppInterface is IAudioClient audioClient2))
				{
					SetError($"激活 WASAPI 音频客户端失败 (0x{defaultAudioEndpoint:X8})");
					if (WaitOrCancel(ct, 1500))
					{
						break;
					}
					continue;
				}
				audioClient = audioClient2;
				defaultAudioEndpoint = audioClient.GetMixFormat(out ppDeviceFormat);
				if (defaultAudioEndpoint != 0 || ppDeviceFormat == IntPtr.Zero)
				{
					SetError($"读取音频混音格式失败 (0x{defaultAudioEndpoint:X8})");
					if (WaitOrCancel(ct, 1500))
					{
						break;
					}
					continue;
				}
				SimpleWaveFormat fmt = ParseWaveFormat(ppDeviceFormat);
				_processor.SampleRate = fmt.SampleRate;
				_processor.Reset();
				defaultAudioEndpoint = audioClient.Initialize(0u, 131072u, 1000000L, 0L, ppDeviceFormat, IntPtr.Zero);
				if (defaultAudioEndpoint != 0)
				{
					SetError($"初始化 WASAPI 回环采集失败 (0x{defaultAudioEndpoint:X8})");
					if (WaitOrCancel(ct, 1500))
					{
						break;
					}
					continue;
				}
				Guid riid = typeof(IAudioCaptureClient).GUID;
				defaultAudioEndpoint = audioClient.GetService(ref riid, out object ppv);
				if (defaultAudioEndpoint != 0 || !(ppv is IAudioCaptureClient audioCaptureClient2))
				{
					SetError($"获取 WASAPI 捕获服务失败 (0x{defaultAudioEndpoint:X8})");
					if (WaitOrCancel(ct, 1500))
					{
						break;
					}
					continue;
				}
				audioCaptureClient = audioCaptureClient2;
				defaultAudioEndpoint = audioClient.Start();
				if (defaultAudioEndpoint != 0)
				{
					SetError($"启动 WASAPI 捕获失败 (0x{defaultAudioEndpoint:X8})");
					if (WaitOrCancel(ct, 1500))
					{
						break;
					}
					continue;
				}
				_running = true;
				SetError(string.Empty);
				float[] array = new float[8192];
				byte[] rawScratch = new byte[65536];
				long tickCount = Environment.TickCount64;
				long num = 0L;
				ushort num2 = 0;
				ushort num3 = 0;
				bool flag = false;
				uint pNumFramesInNextPacket;
				while (!ct.IsCancellationRequested && audioCaptureClient.GetNextPacketSize(out pNumFramesInNextPacket) == 0)
				{
					bool flag2 = false;
					nint ppData;
					uint pNumFramesToRead;
					uint pdwFlags;
					ulong pu64DevicePosition;
					ulong pu64QPCPosition;
					while (pNumFramesInNextPacket != 0 && !ct.IsCancellationRequested && audioCaptureClient.GetBuffer(out ppData, out pNumFramesToRead, out pdwFlags, out pu64DevicePosition, out pu64QPCPosition) == 0)
					{
						try
						{
							if (pNumFramesToRead != 0)
							{
								bool num4 = (pdwFlags & 2u) != 0 || ppData == IntPtr.Zero;
								int num5 = (int)pNumFramesToRead;
								if (array.Length < num5)
								{
									array = new float[num5];
								}
								if (num4)
								{
									Array.Clear(array, 0, num5);
								}
								else
								{
									flag2 = true;
									DownmixToMono(ppData, num5, fmt, ref rawScratch, array);
								}
								if (_processor.ProcessMonoSamples(array.AsSpan(0, num5), out var output))
								{
									num2 = output.LeftMotor;
									num3 = output.RightMotor;
									if (num2 > 0 || num3 > 0)
									{
										tickCount = Environment.TickCount64;
									}
								}
							}
						}
						finally
						{
							audioCaptureClient.ReleaseBuffer(pNumFramesToRead);
						}
						if (audioCaptureClient.GetNextPacketSize(out pNumFramesInNextPacket) != 0)
						{
							break;
						}
					}
					long tickCount2 = Environment.TickCount64;
					if (!flag2 && tickCount2 - tickCount >= 200)
					{
						AudioHapticsMotorOutput audioHapticsMotorOutput = _processor.DecayTowardZero();
						num2 = audioHapticsMotorOutput.LeftMotor;
						num3 = audioHapticsMotorOutput.RightMotor;
					}
					if (tickCount2 - num >= 30)
					{
						num = tickCount2;
						if (num2 > 0 || num3 > 0 || flag)
						{
							XInputInterop.SetVibration(num2, num3);
							_lastLeft = num2;
							_lastRight = num3;
							flag = num2 > 0 || num3 > 0;
						}
					}
					Thread.Sleep(15);
				}
				try
				{
					audioClient.Stop();
				}
				catch
				{
				}
			}
			catch (Exception ex)
			{
				SetError("音频震动采集异常: " + ex.Message);
				if (WaitOrCancel(ct, 1200))
				{
					break;
				}
			}
			finally
			{
				_running = false;
				XInputInterop.SetVibration(0, 0);
				_lastLeft = 0;
				_lastRight = 0;
				if (ppDeviceFormat != IntPtr.Zero)
				{
					Marshal.FreeCoTaskMem(ppDeviceFormat);
				}
				if (audioCaptureClient != null)
				{
					Marshal.FinalReleaseComObject(audioCaptureClient);
				}
				if (audioClient != null)
				{
					Marshal.FinalReleaseComObject(audioClient);
				}
				if (ppEndpoint != null)
				{
					Marshal.FinalReleaseComObject(ppEndpoint);
				}
				if (iMMDeviceEnumerator != null)
				{
					Marshal.FinalReleaseComObject(iMMDeviceEnumerator);
				}
			}
		}
	}

	private static bool WaitOrCancel(CancellationToken token, int delay)
	{
		try
		{
			return token.WaitHandle.WaitOne(delay);
		}
		catch (ObjectDisposedException)
		{
			return true;
		}
	}

	private void SetError(string msg)
	{
		lock (_gate)
		{
			_lastError = msg;
		}
	}

	private static SimpleWaveFormat ParseWaveFormat(nint ptr)
	{
		ushort num = (ushort)Marshal.ReadInt16(ptr, 0);
		ushort value = (ushort)Marshal.ReadInt16(ptr, 2);
		int value2 = Marshal.ReadInt32(ptr, 4);
		ushort bitsPerSample = (ushort)Marshal.ReadInt16(ptr, 14);
		bool isFloat = num == 3;
		if (num == 65534)
		{
			isFloat = Marshal.PtrToStructure<Guid>(ptr + 24) == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
		}
		return new SimpleWaveFormat(Math.Clamp(value2, 8000, 192000), Math.Clamp((int)value, 1, 8), bitsPerSample, isFloat);
	}

	private static void DownmixToMono(nint dataPtr, int frames, SimpleWaveFormat fmt, ref byte[] rawScratch, float[] dest)
	{
		int channels = fmt.Channels;
		int num = Math.Max(1, fmt.BitsPerSample / 8);
		int num2 = frames * channels * num;
		if (num2 <= 0)
		{
			Array.Clear(dest, 0, frames);
			return;
		}
		if (rawScratch.Length < num2)
		{
			rawScratch = new byte[num2];
		}
		Marshal.Copy(dataPtr, rawScratch, 0, num2);
		float num3 = 1f / (float)channels;
		Span<byte> span = rawScratch.AsSpan(0, num2);
		if (fmt.IsFloat && fmt.BitsPerSample == 32)
		{
			Span<float> span2 = MemoryMarshal.Cast<byte, float>(span);
			for (int i = 0; i < frames; i++)
			{
				float num4 = 0f;
				int num5 = i * channels;
				for (int j = 0; j < channels; j++)
				{
					num4 += span2[num5 + j];
				}
				dest[i] = num4 * num3;
			}
		}
		else if (fmt.BitsPerSample == 16)
		{
			Span<short> span3 = MemoryMarshal.Cast<byte, short>(span);
			for (int k = 0; k < frames; k++)
			{
				float num6 = 0f;
				int num7 = k * channels;
				for (int l = 0; l < channels; l++)
				{
					num6 += (float)span3[num7 + l] * 3.0517578E-05f;
				}
				dest[k] = num6 * num3;
			}
		}
		else if (fmt.BitsPerSample == 32)
		{
			Span<int> span4 = MemoryMarshal.Cast<byte, int>(span);
			for (int m = 0; m < frames; m++)
			{
				float num8 = 0f;
				int num9 = m * channels;
				for (int n = 0; n < channels; n++)
				{
					num8 += (float)span4[num9 + n] * 4.656613E-10f;
				}
				dest[m] = num8 * num3;
			}
		}
		else
		{
			Array.Clear(dest, 0, frames);
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (!_disposed)
			{
				_disposed = true;
				_enabled = false;
				StopWorkerLocked();
			}
		}
	}
}
