using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.App.Native;

internal sealed class SteamDeckBridgeClient : IDisposable
{
	private const int MagicStateFrame = 827016275;

	private const int StateFrameBytes = 72;

	private const int RumblePacketBytes = 8;

	private readonly SteamDeckComponentManager _manager;

	private readonly object _gate = new object();

	private Process? _hostProcess;

	private NamedPipeServerStream? _pipe;

	private Thread? _readerThread;

	private volatile bool _connected;

	private int _generation;

	private CancellationTokenSource? _sessionCts;

	private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);

	private string _lastError = string.Empty;

	private readonly byte[] _txBuf = new byte[72];

	public bool IsConnected
	{
		get
		{
			if (_connected)
			{
				NamedPipeServerStream? pipe = _pipe;
				if (pipe != null && pipe.IsConnected)
				{
					Process? hostProcess = _hostProcess;
					if (hostProcess != null)
					{
						return !hostProcess.HasExited;
					}
					return false;
				}
			}
			return false;
		}
	}

	public string LastError => _lastError;

	public event Action<byte, byte>? RumbleReceived;

	public SteamDeckBridgeClient(SteamDeckComponentManager manager)
	{
		_manager = manager;
	}

	public bool TryConnect(out string error)
	{
		lock (_gate)
		{
			if (IsConnected)
			{
				error = string.Empty;
				return true;
			}
			DisconnectCore();
			if (!_manager.IsHostAvailable)
			{
				error = (_lastError = "缺少独立宿主工具 MaxTool.SteamDeckHost");
				return false;
			}
			if (!_manager.IsComponentInstalled())
			{
				error = (_lastError = "尚未安装 Steam Deck 虚拟手柄组件，请先点击「下载并安装」");
				return false;
			}
			string? text = _manager.FindDotNet10Exe();
			if (text == null)
			{
				error = (_lastError = "未检测到 .NET 10 运行时，请重新运行「下载并安装」");
				return false;
			}
			string text2 = "maxtool-sd-" + Guid.NewGuid().ToString("N");
			CancellationTokenSource connectCts = new CancellationTokenSource();
			_sessionCts?.Cancel();
			_sessionCts?.Dispose();
			_sessionCts = connectCts;
			int myGen = Interlocked.Increment(ref _generation);
			try
			{
				NamedPipeServerStream pipe = new NamedPipeServerStream(text2, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
				string value = _manager.FindDotNet10Version() ?? "10.0.0";
				ProcessStartInfo processStartInfo = new ProcessStartInfo();
				processStartInfo.FileName = text;
				processStartInfo.Arguments = $"--fx-version {value} \"{_manager.HostDllPath}\" --bridge --comp-dir \"{_manager.ComponentDir}\" --pipe {text2} --parent-pid {Environment.ProcessId}";
				processStartInfo.UseShellExecute = false;
				processStartInfo.CreateNoWindow = true;
				processStartInfo.RedirectStandardError = true;
				processStartInfo.RedirectStandardOutput = true;
				processStartInfo.Environment["DOTNET_ROLL_FORWARD"] = "Major";
				Process? process = Process.Start(processStartInfo);
				if (process == null)
				{
					pipe.Dispose();
					error = (_lastError = "无法启动外部 SteamDeckHost 进程");
					return false;
				}
				bool accepted = false;
				try
				{
					using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(connectCts.Token);
					waitCts.CancelAfter(8000);
					pipe.WaitForConnectionAsync(waitCts.Token).GetAwaiter().GetResult();
					accepted = true;
				}
				catch
				{
				}
				if (!accepted)
				{
					try
					{
						process.Kill(entireProcessTree: true);
					}
					catch
					{
					}
					string text3 = string.Empty;
					try
					{
						var pendingError = process.StandardError.ReadToEndAsync();
						if (pendingError.Wait(300)) text3 = pendingError.Result;
					}
					catch
					{
					}
					pipe.Dispose();
					process.Dispose();
					error = (_lastError = (string.IsNullOrWhiteSpace(text3) ? "连接 Steam Deck 虚拟手柄宿主超时" : text3.Trim()));
					return false;
				}
				byte[] array = new byte[8];
				int i = 0;
				try
				{
					using CancellationTokenSource cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(connectCts.Token);
					cancellationTokenSource.CancelAfter(TimeSpan.FromSeconds(5.0));
					int result;
					for (; i < array.Length; i += result)
					{
						result = pipe.ReadAsync(array.AsMemory(i, array.Length - i), cancellationTokenSource.Token).AsTask().GetAwaiter()
							.GetResult();
						if (result <= 0)
						{
							break;
						}
					}
				}
				catch
				{
				}
				if (i < 8 || BinaryPrimitives.ReadInt32LittleEndian(array) != 827933778 || Volatile.Read(ref _generation) != myGen)
				{
					try
					{
						process.Kill(entireProcessTree: true);
					}
					catch
					{
					}
					string text4 = string.Empty;
					try
					{
						Task<string> task = process.StandardOutput.ReadToEndAsync();
						if (task.Wait(800))
						{
							text4 = task.Result;
						}
					}
					catch
					{
					}
					pipe.Dispose();
					process.Dispose();
					error = (_lastError = (string.IsNullOrWhiteSpace(text4) ? "Steam Deck 虚拟手柄握手失败" : text4.Trim()));
					return false;
				}
				_pipe = pipe;
				_hostProcess = process;
				_connected = true;
				_lastError = string.Empty;
				process.OutputDataReceived += delegate
				{
				};
				process.ErrorDataReceived += delegate
				{
				};
				try
				{
					process.BeginOutputReadLine();
				}
				catch
				{
				}
				try
				{
					process.BeginErrorReadLine();
				}
				catch
				{
				}
				_readerThread = new Thread((ThreadStart)delegate
				{
					ReadRumbleLoop(pipe);
				})
				{
					Name = "MaxTool.SteamDeckRumble",
					IsBackground = true
				};
				_readerThread.Start();
				error = string.Empty;
				return true;
			}
			catch (Exception ex)
			{
				DisconnectCore();
				error = (_lastError = ex.GetBaseException().Message);
				return false;
			}
		}
	}

	public bool SubmitState(uint hmButtons, byte hat, float lx, float ly, float rx, float ry, float lt, float rt, float gyroDpsX, float gyroDpsY, float gyroDpsZ, float accelGX, float accelGY, float accelGZ, bool t0Active, byte t0Id, ushort t0X, ushort t0Y, bool t1Active, byte t1Id, ushort t1X, ushort t1Y)
	{
		NamedPipeServerStream? pipe;
		CancellationToken sessionToken;
		int gen;
		lock (_gate)
		{
			if (!_connected || _pipe == null || !_pipe.IsConnected || _sessionCts == null)
			{
				return false;
			}
			pipe = _pipe;
			sessionToken = _sessionCts.Token;
			gen = Volatile.Read(ref _generation);
		}
		byte[] frame = new byte[StateFrameBytes];
		Span<byte> span = frame.AsSpan();
		BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, 4), MagicStateFrame);
		BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(4, 4), hmButtons);
		span[8] = hat;
		span[9] = 0;
		span[10] = 0;
		span[11] = 0;
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(12, 4), lx);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(16, 4), ly);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(20, 4), rx);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(24, 4), ry);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(28, 4), lt);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(32, 4), rt);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(36, 4), gyroDpsX);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(40, 4), gyroDpsY);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(44, 4), gyroDpsZ);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(48, 4), accelGX);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(52, 4), accelGY);
		BinaryPrimitives.WriteSingleLittleEndian(span.Slice(56, 4), accelGZ);
		span[60] = (byte)((t0Active ? 1u : 0u) | (t1Active ? 2u : 0u));
		span[61] = 0;
		BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(62, 2), t0X);
		BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(64, 2), t0Y);
		BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(66, 2), t1X);
		BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(68, 2), t1Y);
		span[70] = t0Id;
		span[71] = t1Id;
		// Never perform blocking I/O while holding _gate so Disconnect() cannot be stalled by a hung host.
		if (!_writeGate.Wait(0))
		{
			return false;
		}
		try
		{
			if (Volatile.Read(ref _generation) != gen || sessionToken.IsCancellationRequested)
			{
				return false;
			}
			using var deadline = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
			deadline.CancelAfter(TimeSpan.FromMilliseconds(150));
			pipe.WriteAsync(frame.AsMemory(0, StateFrameBytes), deadline.Token).AsTask().GetAwaiter().GetResult();
			return true;
		}
		catch (Exception ex)
		{
			_lastError = ex.GetBaseException().Message;
			DisconnectGeneration(gen);
			return false;
		}
		finally
		{
			_writeGate.Release();
		}
	}

	private void ReadRumbleLoop(NamedPipeServerStream pipe)
	{
		byte[] array = new byte[8];
		try
		{
			while (_connected && pipe.IsConnected)
			{
				int num;
				for (int i = 0; i < 8; i += num)
				{
					num = pipe.Read(array, i, 8 - i);
					if (num <= 0)
					{
						return;
					}
				}
				if (BinaryPrimitives.ReadInt32LittleEndian(array) == 827151698)
				{
					this.RumbleReceived?.Invoke(array[4], array[5]);
				}
			}
		}
		catch
		{
		}
	}

	public void Disconnect()
	{
		Interlocked.Increment(ref _generation);
		_connected = false;
		try { _sessionCts?.Cancel(); } catch { }
		NamedPipeServerStream? pipeToClose;
		Process? procToClose;
		CancellationTokenSource? ctsToDispose;
		lock (_gate)
		{
			pipeToClose = _pipe;
			_pipe = null;
			procToClose = _hostProcess;
			_hostProcess = null;
			ctsToDispose = _sessionCts;
			_sessionCts = null;
			_readerThread = null;
		}
		CleanupDetached(pipeToClose, procToClose, ctsToDispose);
	}

	private void DisconnectGeneration(int expectedGen)
	{
		if (Volatile.Read(ref _generation) != expectedGen)
		{
			return;
		}
		Disconnect();
	}

	private void DisconnectCore()
	{
		_connected = false;
		NamedPipeServerStream? pipeToClose = _pipe;
		_pipe = null;
		Process? procToClose = _hostProcess;
		_hostProcess = null;
		CancellationTokenSource? ctsToDispose = _sessionCts;
		_sessionCts = null;
		_readerThread = null;
		CleanupDetached(pipeToClose, procToClose, ctsToDispose);
	}

	private static void CleanupDetached(NamedPipeServerStream? pipe, Process? proc, CancellationTokenSource? cts)
	{
		try { cts?.Cancel(); } catch { }
		try { pipe?.Dispose(); } catch { }
		if (proc != null)
		{
			try
			{
				if (!proc.HasExited && !proc.WaitForExit(300))
				{
					proc.Kill(entireProcessTree: true);
				}
			}
			catch
			{
			}
			try { proc.Dispose(); } catch { }
		}
		try { cts?.Dispose(); } catch { }
	}

	public void Dispose()
	{
		Disconnect();
	}
}
