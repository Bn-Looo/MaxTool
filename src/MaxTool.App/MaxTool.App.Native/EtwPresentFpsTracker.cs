using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class EtwPresentFpsTracker : IDisposable
{
	internal delegate uint EventTraceBufferCallback(nint logfile);

	internal delegate void EventRecordCallback(nint eventRecord);

	private struct WnodeHeader
	{
		public WnodeHeader() { }

		public uint BufferSize;

		public uint ProviderId = default;

		public ulong HistoricalContext = default;

		public long TimeStamp = default;

		public Guid Guid = default;

		public uint ClientContext;

		public uint Flags;
	}

	private struct TraceProperties
	{
		public TraceProperties() { }

		public WnodeHeader Wnode;

		public uint BufferSize;

		public uint MinimumBuffers;

		public uint MaximumBuffers;

		public uint MaximumFileSize = default;

		public uint LogFileMode;

		public uint FlushTimer;

		public uint EnableFlags = default;

		public int AgeLimit = default;

		public uint NumberOfBuffers = default;

		public uint FreeBuffers = default;

		public uint EventsLost = default;

		public uint BuffersWritten = default;

		public uint LogBuffersLost = default;

		public uint RealTimeBuffersLost = default;

		public nint LoggerThreadId = default;

		public uint LogFileNameOffset;

		public uint LoggerNameOffset;
	}

	private struct EventHeader
	{
		public ushort Size;

		public ushort FieldTypeFlags;

		public uint Version;

		public uint ThreadId;

		public uint ProcessId;

		public long TimeStamp;

		public Guid Guid;

		public ulong ProcessorTime;
	}

	private struct EventTraceData
	{
		public EventHeader Header;

		public uint InstanceId;

		public uint ParentInstanceId;

		public Guid ParentGuid;

		public nint MofData;

		public uint MofLength;

		public uint ClientContext;
	}

	private struct SystemTime
	{
		public ushort Year;

		public ushort Month;

		public ushort DayOfWeek;

		public ushort Day;

		public ushort Hour;

		public ushort Minute;

		public ushort Second;

		public ushort Milliseconds;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct TimeZoneInfo
	{
		public int Bias;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string StandardName;

		public SystemTime StandardDate;

		public int StandardBias;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string DaylightName;

		public SystemTime DaylightDate;

		public int DaylightBias;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct TraceLogFileHeader
	{
		public uint BufferSize;

		public uint Version;

		public uint ProviderVersion;

		public uint NumberOfProcessors;

		public long EndTime;

		public uint TimerResolution;

		public uint MaximumFileSize;

		public uint LogFileMode;

		public uint BuffersWritten;

		public Guid LogInstanceGuid;

		public nint LoggerName;

		public nint LogFileName;

		public TimeZoneInfo TimeZone;

		public long BootTime;

		public long PerfFreq;

		public long StartTime;

		public uint ReservedFlags;

		public uint BuffersLost;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct TraceLogfile
	{
		public string? LogFileName;

		public string? LoggerName;

		public long CurrentTime;

		public uint BuffersRead;

		public uint ProcessTraceMode;

		public EventTraceData CurrentEvent;

		public TraceLogFileHeader LogfileHeader;

		public EventTraceBufferCallback? BufferCallback;

		public uint BufferSize;

		public uint Filled;

		public uint EventsLost;

		public EventRecordCallback? EventRecordCallback;

		public uint IsKernelTrace;

		public nint Context;
	}

	internal interface ITraceTransport
	{
		uint Start(string sessionName, out ulong controller);

		bool Subscribe(ulong controller, Guid provider, ulong keywords);

		ulong Open(string sessionName, EventTraceBufferCallback buffer, EventRecordCallback record);

		void Read(ulong consumer);

		void Stop(ulong controller, string sessionName);

		void Close(ulong consumer);

		int CleanupStaleSessions(int currentPid, string? activeSessionName)
		{
			return 0;
		}
	}

	private sealed class WindowsTraceTransport : ITraceTransport
	{
		public int CleanupStaleSessions(int currentPid, string? activeSessionName)
		{
			int num = Marshal.SizeOf<TraceProperties>();
			int num2 = num + 1024;
			int ofs = ((IntPtr)Marshal.OffsetOf<TraceProperties>("LoggerNameOffset")).ToInt32();
			nint[] array = new nint[64];
			int num3 = 0;
			try
			{
				for (int i = 0; i < 64; i++)
				{
					nint num4 = (array[i] = Marshal.AllocHGlobal(num2));
					Marshal.Copy(new byte[num2], 0, num4, num2);
					TraceProperties structure = default(TraceProperties);
					structure.Wnode = new WnodeHeader
					{
						BufferSize = (uint)num2
					};
					structure.LoggerNameOffset = (uint)num;
					structure.LogFileNameOffset = (uint)(num + 512);
					Marshal.StructureToPtr(structure, num4, fDeleteOld: false);
				}
				if (QueryAllTracesW(array, 64u, out var sessionCount) != 0)
				{
					return 0;
				}
				int num5 = (int)Math.Min(sessionCount, 64u);
				for (int j = 0; j < num5; j++)
				{
					int num6 = Marshal.ReadInt32(array[j], ofs);
					if (num6 <= 0 || num6 >= num2 - 2)
					{
						continue;
					}
					string? text = Marshal.PtrToStringUni(IntPtr.Add(array[j], num6));
					if (!IsStaleMaxToolSession(text, currentPid, activeSessionName, IsProcessAlive))
					{
						continue;
					}
					nint num7 = BuildSessionProperties(text);
					try
					{
						if (ControlTraceW(0uL, text, num7, 1u) == 0)
						{
							num3++;
						}
					}
					finally
					{
						Marshal.FreeHGlobal(num7);
					}
				}
			}
			catch (Exception)
			{
			}
			finally
			{
				for (int k = 0; k < 64; k++)
				{
					if (array[k] != IntPtr.Zero)
					{
						Marshal.FreeHGlobal(array[k]);
					}
				}
			}
			return num3;
		}

		public uint Start(string sessionName, out ulong controller)
		{
			nint num = BuildSessionProperties(sessionName);
			try
			{
				return StartTraceW(out controller, sessionName, num);
			}
			finally
			{
				Marshal.FreeHGlobal(num);
			}
		}

		public bool Subscribe(ulong controller, Guid provider, ulong keywords)
		{
			return EnableTraceEx2(controller, in provider, 1u, 4, keywords, 0uL, 0u, IntPtr.Zero) == 0;
		}

		public ulong Open(string sessionName, EventTraceBufferCallback buffer, EventRecordCallback record)
		{
			TraceLogfile traceLogfile = default(TraceLogfile);
			traceLogfile.LoggerName = sessionName;
			traceLogfile.ProcessTraceMode = 268439808u;
			traceLogfile.BufferCallback = buffer;
			traceLogfile.EventRecordCallback = record;
			TraceLogfile logfile = traceLogfile;
			return OpenTraceW(ref logfile);
		}

		public void Read(ulong consumer)
		{
			ProcessTrace(new ulong[1] { consumer }, 1u, IntPtr.Zero, IntPtr.Zero);
		}

		public void Stop(ulong controller, string sessionName)
		{
			nint num = BuildSessionProperties(sessionName);
			try
			{
				ControlTraceW(controller, null, num, 1u);
			}
			finally
			{
				Marshal.FreeHGlobal(num);
			}
		}

		public void Close(ulong consumer)
		{
			CloseTrace(consumer);
		}
	}

	private sealed class TraceRun
	{
		private enum SourceRole
		{
			Ignore,
			Game,
			Desktop,
			FrameGenHost
		}

		private sealed record Classification(SourceRole Role, long RecheckAfter);

		private const int ClassificationLimit = 256;

		private const int OffsetsPerRecheck = 5;

		private readonly ITraceTransport _transport;

		private readonly Dictionary<int, Classification> _classifications = new Dictionary<int, Classification>();

		private int _closed;

		internal ulong Controller;

		internal ulong Consumer;

		internal Thread? Worker;

		internal string Name { get; }

		internal PresentSamples Desktop { get; } = new PresentSamples(Stopwatch.Frequency);


		internal PresentSamples Samples { get; } = new PresentSamples(Stopwatch.Frequency);


		internal PresentSamples FrameGen { get; } = new PresentSamples(Stopwatch.Frequency);


		internal DisplayFlipBook DisplayFlips { get; } = new DisplayFlipBook(Stopwatch.Frequency);


		internal DisplayFlipBook FallbackDisplayFlips { get; } = new DisplayFlipBook(Stopwatch.Frequency);


		internal bool Closed => Volatile.Read(ref _closed) != 0;

		internal EventRecordCallback OnRecord { get; }

		internal EventTraceBufferCallback OnBuffer { get; }

		internal TraceRun(string name, ITraceTransport transport)
		{
			Name = name;
			_transport = transport;
			OnRecord = HandleRecord;
			OnBuffer = (nint _) => (!Closed) ? 1u : 0u;
		}

		private void HandleRecord(nint pointer)
		{
			try
			{
				if (Closed || pointer == 0)
				{
					return;
				}
				Guid guid = Marshal.PtrToStructure<Guid>(pointer + 24);
				ushort num = (ushort)Marshal.ReadInt16(pointer, 40);
				byte b = Marshal.ReadByte(pointer, 42);
				byte b2 = Marshal.ReadByte(pointer, 45);
				if (guid == DxgKrnlProvider && b2 == 0 && (num == 259 || num == 116 || num == 252) && IntPtr.Size == 8)
				{
					long timestamp = Stopwatch.GetTimestamp();
					long num2 = Marshal.ReadInt64(pointer, 16);
					if (num2 < 1 || num2 > timestamp || timestamp - num2 > Stopwatch.Frequency * 15)
					{
						return;
					}
					ushort num3 = (ushort)Marshal.ReadInt16(pointer, 86);
					nint num4 = Marshal.ReadIntPtr(pointer, 96);
					if (num4 == 0)
					{
						return;
					}
					if (num == 259 && num3 >= 16)
					{
						ulong adapter = (ulong)Marshal.ReadInt64(num4, 0);
						uint vidPnSourceId = (uint)Marshal.ReadInt32(num4, 8);
						uint layerIndex = (uint)Marshal.ReadInt32(num4, 12);
						uint presentId = 0u;
						int width = 0;
						int height = 0;
						if (b >= 2 && num3 >= 112)
						{
							uint num5 = (uint)Marshal.ReadInt32(num4, 104);
							if (Marshal.ReadInt32(num4, 108) == 0 || num5 == 12)
							{
								return;
							}
							presentId = (uint)Marshal.ReadInt32(num4, 44);
							int num6 = Marshal.ReadInt32(num4, 68);
							int num7 = Marshal.ReadInt32(num4, 72);
							int num8 = Marshal.ReadInt32(num4, 76);
							int num9 = Marshal.ReadInt32(num4, 80);
							width = Math.Max(0, num7 - num6);
							height = Math.Max(0, num9 - num8);
						}
						DisplayFlips.Record(adapter, vidPnSourceId, layerIndex, width, height, presentId, num2);
					}
					else if (num == 116 && num3 >= 40)
					{
						ulong adapter2 = (ulong)Marshal.ReadInt64(num4, 0);
						uint vidPnSourceId2 = (uint)Marshal.ReadInt32(num4, 8);
						uint presentId2 = (uint)Marshal.ReadInt32(num4, 36);
						DisplayFlips.Record(adapter2, vidPnSourceId2, uint.MaxValue, 0, 0, presentId2, num2);
					}
					else if (num == 252 && num3 >= 56)
					{
						uint vidPnSourceId3 = (uint)Marshal.ReadInt32(num4, 0);
						uint layerIndex3 = (uint)Marshal.ReadInt32(num4, 4);
						if (Marshal.ReadInt32(num4, 8) == 0)
						{
							return;
						}
						int left3 = Marshal.ReadInt32(num4, 40);
						int right3 = Marshal.ReadInt32(num4, 44);
						int top3 = Marshal.ReadInt32(num4, 48);
						int bottom3 = Marshal.ReadInt32(num4, 52);
						int width3 = Math.Max(0, right3 - left3);
						int height3 = Math.Max(0, bottom3 - top3);
						FallbackDisplayFlips.Record(0uL, vidPnSourceId3, layerIndex3, width3, height3, 0u, num2);
					}
					return;
				}
				bool flag = guid == DwmProvider && num == 141;
				ushort task = (ushort)Marshal.ReadInt16(pointer, 46);
				int num10 = ((!flag) ? MapSource(guid, task) : 0);
				if (num10 < 0 || (!flag && !IsFrameEvent(num10, b2)))
				{
					return;
				}
				int num11 = Marshal.ReadInt32(pointer, 12);
				if (num11 <= 4 || num11 == Environment.ProcessId)
				{
					return;
				}
				long timestamp2 = Stopwatch.GetTimestamp();
				long num12 = Marshal.ReadInt64(pointer, 16);
				if (num12 < 1 || num12 > timestamp2 || timestamp2 - num12 > Stopwatch.Frequency * 15)
				{
					return;
				}
				long chain = 0L;
				bool flag2 = !flag;
				if (flag2)
				{
					bool flag3 = ((num10 == 0 || num10 == 3) ? true : false);
					flag2 = flag3;
				}
				if (flag2 && IntPtr.Size == 8)
				{
					bool flag4 = (Marshal.ReadInt16(pointer, 4) & 0x20) != 0;
					int num13 = (flag4 ? 4 : 8);
					int num14 = ((num10 == 3) ? (num13 + 4) : num13);
					if ((ushort)Marshal.ReadInt16(pointer, 86) >= num14 + 4)
					{
						nint num15 = Marshal.ReadIntPtr(pointer, 96);
						if (num15 != 0)
						{
							if (((uint)Marshal.ReadInt32(num15, num14) & (true ? 1u : 0u)) != 0)
							{
								return;
							}
							chain = (flag4 ? Marshal.ReadInt32(num15) : Marshal.ReadInt64(num15));
						}
					}
				}
				SourceRole sourceRole = Classify(num11, timestamp2);
				switch (sourceRole)
				{
				case SourceRole.Desktop:
					if (flag || num10 == 0)
					{
						Desktop.Record(num11, (!flag) ? 1 : 0, num12, generated: false, 0L);
					}
					break;
				case SourceRole.FrameGenHost:
					if (!flag && !Closed)
					{
						FrameGen.Record(num11, num10, num12, generated: false, chain);
					}
					break;
				default:
					if (!flag && sourceRole != 0 && !Closed)
					{
						Samples.Record(num11, num10, num12, generated: false, chain);
					}
					break;
				}
			}
			catch (Exception)
			{
			}
		}

		private static int MapSource(Guid provider, ushort task)
		{
			bool flag = provider == DxgiProvider;
			if (flag)
			{
				bool flag2 = ((task == 9 || task == 14) ? true : false);
				flag = flag2;
			}
			if (flag)
			{
				return 0;
			}
			if (provider == DxgiProvider && task == 80)
			{
				return 3;
			}
			if (provider == D3d9Provider && task == 1)
			{
				return 1;
			}
			if (provider == DxgKrnlProvider && task == 107)
			{
				return 2;
			}
			return -1;
		}

		private SourceRole Classify(int pid, long now)
		{
			if (_classifications.TryGetValue(pid, out Classification? value) && value.RecheckAfter > now)
			{
				return value.Role;
			}
			SourceRole sourceRole;
			try
			{
				using Process process = Process.GetProcessById(pid);
				string processName = process.ProcessName;
				sourceRole = (processName.Equals("dwm", StringComparison.OrdinalIgnoreCase) ? SourceRole.Desktop : (string.Equals(processName, "MaxTool.FrameGenHost", StringComparison.OrdinalIgnoreCase) ? SourceRole.FrameGenHost : ((!string.Equals(processName, "LosslessScaling", StringComparison.OrdinalIgnoreCase)) ? ((!IgnoredProcessNames.Contains(processName) && !IsLauncher(processName)) ? SourceRole.Game : SourceRole.Ignore) : SourceRole.Ignore)));
			}
			catch (ArgumentException)
			{
				sourceRole = SourceRole.Ignore;
			}
			catch (Exception)
			{
				sourceRole = SourceRole.Game;
			}
			if (_classifications.Count >= 256 && !_classifications.ContainsKey(pid))
			{
				int key = _classifications.MinBy<KeyValuePair<int, Classification>, long>((KeyValuePair<int, Classification> pair) => pair.Value.RecheckAfter).Key;
				_classifications.Remove(key);
			}
			_classifications[pid] = new Classification(sourceRole, now + Stopwatch.Frequency * 5);
			return sourceRole;
		}

		internal void Close()
		{
			if (Interlocked.Exchange(ref _closed, 1) != 0)
			{
				return;
			}
			if (Controller != 0L)
			{
				try
				{
					_transport.Stop(Controller, Name);
				}
				catch (Exception)
				{
				}
			}
			ulong consumer = Consumer;
			if ((consumer == 0L || consumer == ulong.MaxValue) ? true : false)
			{
				return;
			}
			try
			{
				_transport.Close(Consumer);
			}
			catch (Exception)
			{
			}
		}
	}

	private const uint ControlStop = 1u;

	private const uint ControlEnableProvider = 1u;

	private const byte LevelInformation = 4;

	private const uint WnodeTracedGuid = 131072u;

	private const uint LogModeRealTime = 256u;

	private const uint LogModeNoPerProcessorBuffers = 268435456u;

	private const uint ProcessingModeRealTime = 256u;

	private const uint ProcessingModeEventRecord = 268435456u;

	private const uint ProcessingModeRawTimestamp = 4096u;

	private const ulong InvalidTraceHandle = ulong.MaxValue;

	private static readonly Guid DwmProvider = new Guid("9E9BBA3C-2E38-40CB-99F4-9E8281425164");

	private static readonly Guid DxgiProvider = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");

	private static readonly Guid D3d9Provider = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");

	private static readonly Guid DxgKrnlProvider = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");

	private static readonly HashSet<string> IgnoredProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"idle", "system", "dwm", "csrss", "svchost", "explorer", "MaxTool", "MaxTool.App", "msedgewebview2", "shellexperiencehost",
		"searchhost", "startmenuexperiencehost", "applicationframehost", "textinputhost", "tabtip", "gpdkeyboard", "osk", "lockapp", "systemsettings", "taskmgr",
		"perfmon", "sihost", "ctfmon", "ffmpeg", "ffprobe", "python", "pythonw", "wallpaper32", "wallpaper64", "wallpaperengine",
		"lively.wallpaper", "nvcontainer", "nvidia overlay", "steam", "steamwebhelper", "gameoverlayui", "gameoverlayui64", "epicgameslauncher", "antigravity", "code",
		"powershell", "pwsh", "conhost", "windowsterminal", "chrome", "msedge", "firefox", "brave", "opera", "discord",
		"qq", "wechat", "weixin", "tim", "dingtalk", "feishu", "mismartsharehost", "xiaomipcmanager", "aida64", "hwinfo64", "rtss", "cpuz", "cpu-z", "gpu-z", "gpuz"
	};

	private readonly ITraceTransport _transport;

	private readonly object _lifecycle = new object();

	private volatile TraceRun? _active;

	private volatile bool _disposed;

	private long _lastRetry;

	private static readonly long RetryInterval = Stopwatch.Frequency * 5;

	private int _recovering;

	private long _lastRestart;

	private int _restarts;

	private int _cleanedStaleSessions;

	internal string SessionStatus { get; private set; } = "idle";


	public bool IsRunning
	{
		get
		{
			TraceRun? active = _active;
			if (active != null)
			{
				return !active.Closed;
			}
			return false;
		}
	}

	internal int Restarts => Volatile.Read(ref _restarts);

	internal int CleanedStaleSessions => Volatile.Read(ref _cleanedStaleSessions);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern uint StartTraceW(out ulong sessionHandle, string instanceName, nint properties);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern uint ControlTraceW(ulong sessionHandle, string? instanceName, nint properties, uint controlCode);

	[DllImport("advapi32.dll", ExactSpelling = true)]
	private static extern uint EnableTraceEx2(ulong traceHandle, in Guid providerId, uint controlCode, byte level, ulong matchAnyKeyword, ulong matchAllKeyword, uint timeout, nint enableParameters);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern ulong OpenTraceW(ref TraceLogfile logfile);

	[DllImport("advapi32.dll", ExactSpelling = true)]
	private static extern uint ProcessTrace([In] ulong[] handleArray, uint handleCount, nint startTime, nint endTime);

	[DllImport("advapi32.dll", ExactSpelling = true)]
	private static extern uint CloseTrace(ulong traceHandle);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
	private static extern uint QueryAllTracesW([In][Out] nint[] propertyArray, uint propertyArrayCount, out uint sessionCount);

	public EtwPresentFpsTracker()
		: this(new WindowsTraceTransport())
	{
	}

	internal EtwPresentFpsTracker(ITraceTransport transport)
	{
		_transport = transport;
	}

	internal static string SessionIdentifier(int pid, Guid instance)
	{
		return $"MaxTool-FPS-{pid}-{instance:N}";
	}

	internal static bool Excluded(string name)
	{
		if (!IgnoredProcessNames.Contains(name) && !name.Equals("LosslessScaling", StringComparison.OrdinalIgnoreCase))
		{
			return name.Equals("MaxTool.FrameGenHost", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	internal static bool IsStaleMaxToolSession([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? sessionName, int currentPid, string? activeSessionName, Func<int, bool> isPidAlive)
	{
		if (string.IsNullOrWhiteSpace(sessionName) || !sessionName.StartsWith("MaxTool-FPS-", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (!string.IsNullOrEmpty(activeSessionName) && string.Equals(sessionName, activeSessionName, StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		ReadOnlySpan<char> readOnlySpan = sessionName.AsSpan("MaxTool-FPS-".Length);
		int num = readOnlySpan.IndexOf('-');
		if (!int.TryParse((num >= 0) ? readOnlySpan.Slice(0, num) : readOnlySpan, out var result) || result <= 4)
		{
			return true;
		}
		if (result == currentPid)
		{
			return true;
		}
		return !isPidAlive(result);
	}

	private static bool IsProcessAlive(int pid)
	{
		try
		{
			using Process process = Process.GetProcessById(pid);
			return !process.HasExited;
		}
		catch
		{
			return false;
		}
	}

	internal void Recover()
	{
		if (_disposed || Interlocked.CompareExchange(ref _recovering, 1, 0) != 0)
		{
			return;
		}
		Task.Run(delegate
		{
			try
			{
				TraceRun? active;
				lock (_lifecycle)
				{
					long tickCount = Environment.TickCount64;
					if (_disposed || (_lastRestart != 0L && tickCount - _lastRestart < 30000))
					{
						return;
					}
					_lastRestart = tickCount;
					active = _active;
					_active = null;
					_lastRetry = Stopwatch.GetTimestamp();
				}
				active?.Close();
				Thread? thread = active?.Worker;
				if (thread != null && thread.IsAlive)
				{
					thread.Join(500);
				}
				Interlocked.Increment(ref _restarts);
				Start();
			}
			finally
			{
				Volatile.Write(ref _recovering, 0);
			}
		});
	}

	public void Start()
	{
		lock (_lifecycle)
		{
			if (_disposed || IsRunning)
			{
				return;
			}
			try
			{
				int num = _transport.CleanupStaleSessions(Environment.ProcessId, _active?.Name);
				if (num > 0)
				{
					Interlocked.Add(ref _cleanedStaleSessions, num);
				}
			}
			catch (Exception)
			{
			}
			TraceRun traceRun = new TraceRun(SessionIdentifier(Environment.ProcessId, Guid.NewGuid()), _transport);
			bool flag = false;
			try
			{
				if (InitializeRun(traceRun) && traceRun.Worker != null)
				{
					_active = traceRun;
					traceRun.Worker.Start();
					flag = true;
				}
			}
			catch (Exception)
			{
			}
			finally
			{
				if (!flag)
				{
					if (_active == traceRun)
					{
						_active = null;
					}
					traceRun.Close();
				}
			}
		}
	}

	private bool InitializeRun(TraceRun run)
	{
		TraceRun run2 = run;
		ulong controller;
		uint num = _transport.Start(run2.Name, out controller);
		SessionStatus = $"StartTrace={num}";
		if (num != 0 || controller == 0L)
		{
			return false;
		}
		run2.Controller = controller;
		bool flag = _transport.Subscribe(controller, DxgiProvider, 13835058055282163714uL);
		bool flag2 = _transport.Subscribe(controller, D3d9Provider, 9223372036854775811uL);
		bool flag3 = _transport.Subscribe(controller, DxgKrnlProvider, 134217728uL);
		bool flag4 = _transport.Subscribe(controller, DwmProvider, 128uL);
		SessionStatus = $"DXGI={flag} D3D9={flag2} kernel={flag3} DWM={flag4}";
		if (!flag && !flag2 && !flag3 && !flag4)
		{
			return false;
		}
		ulong num2 = _transport.Open(run2.Name, run2.OnBuffer, run2.OnRecord);
		if ((num2 == 0L || num2 == ulong.MaxValue) ? true : false)
		{
			return false;
		}
		run2.Consumer = num2;
		run2.Worker = new Thread((ThreadStart)delegate
		{
			ReadEvents(run2);
		})
		{
			IsBackground = true,
			Name = "MaxTool.PresentTrace"
		};
		return true;
	}

	private void ReadEvents(TraceRun run)
	{
		try
		{
			if (!run.Closed)
			{
				_transport.Read(run.Consumer);
			}
		}
		catch (Exception)
		{
		}
		finally
		{
			run.Close();
			lock (_lifecycle)
			{
				if (_active == run)
				{
					_active = null;
				}
			}
		}
	}

	private TraceRun? Current(bool retry)
	{
		TraceRun? active = _active;
		if (active != null && !active.Closed)
		{
			return active;
		}
		if (!retry || _disposed)
		{
			return null;
		}
		long timestamp = Stopwatch.GetTimestamp();
		long num = Interlocked.Read(ref _lastRetry);
		if ((num == 0L || timestamp - num >= RetryInterval) && Interlocked.CompareExchange(ref _lastRetry, timestamp, num) == num)
		{
			Start();
		}
		TraceRun? active2 = _active;
		if (active2 == null || active2.Closed)
		{
			return null;
		}
		return active2;
	}

	public (int Fps, double FrameTimeMs, int SourcePid) GetCurrentFps(int preferredPid = 0, int[]? children = null)
	{
		TraceRun? traceRun = Current(retry: true);
		PresentSamples.Reading? obj;
		if (traceRun == null)
		{
			obj = null;
		}
		else
		{
			obj = traceRun.Samples.Pick(Stopwatch.GetTimestamp(), preferredPid, generated: false, null, children);
		}
		PresentSamples.Reading? reading = obj;
		if (reading.HasValue)
		{
			PresentSamples.Reading valueOrDefault = reading.GetValueOrDefault();
			return (Fps: valueOrDefault.Fps, FrameTimeMs: valueOrDefault.FrameMs, SourcePid: valueOrDefault.Pid);
		}
		return (Fps: 0, FrameTimeMs: 0.0, SourcePid: 0);
	}

	internal PresentSamples.Reading? GameReading(int targetPid, int[] children)
	{
		return Current(retry: true)?.Samples.Pick(Stopwatch.GetTimestamp(), targetPid, generated: false, 1.0, children);
	}

	internal GamePresentSummary? SummarizeGameReading(int targetPid, long processBirth, PresentSamples.Reading reading)
	{
		return Current(retry: false)?.Samples.UpdateGameSummary(Stopwatch.GetTimestamp(), targetPid, processBirth, reading);
	}

	internal void BreakGameSummary()
	{
		Current(retry: false)?.Samples.BreakGameSummary();
	}

	internal static int SampleAgeMs(long qpc)
	{
		if (qpc > 0)
		{
			return (int)Math.Clamp(Stopwatch.GetElapsedTime(qpc).TotalMilliseconds, 0.0, 2147483647.0);
		}
		return int.MaxValue;
	}

	internal static bool IsFrameEvent(int source, byte opcode)
	{
		bool flag;
		switch (source)
		{
		case 2:
			return opcode == 0;
		case 0:
		case 1:
		case 3:
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		return flag && opcode == 1;
	}

	internal PresentSamples.Reading? GlobalReading(int previous)
	{
		return Current(retry: true)?.Samples.PickGlobal(Stopwatch.GetTimestamp(), previous);
	}

	internal int DesktopRate()
	{
		return (Current(retry: true)?.Desktop.Pick(Stopwatch.GetTimestamp(), 0, generated: false)?.Fps).GetValueOrDefault();
	}

	internal static int Target(int pid, string name)
	{
		if (pid <= 4 || (Excluded(name) && !IsLauncher(name)))
		{
			return -1;
		}
		return pid;
	}

	internal static bool NeedsRestart(long gap, int attempts, bool fallback, bool launcher)
	{
		if (gap >= 8000)
		{
			if (!fallback)
			{
				if (!launcher)
				{
					return attempts == 0;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	internal static bool IsLauncher(string name)
	{
		bool flag = name.EndsWith("launcher", StringComparison.OrdinalIgnoreCase);
		if (!flag)
		{
			bool flag2;
			switch (name.ToLowerInvariant())
			{
			case "leigod":
			case "leigod_launcher":
			case "steam":
			case "epicgameslauncher":
			case "playnite.desktopapp":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		return flag;
	}

	internal static string ProcessLabel(int pid)
	{
		if (pid <= 4)
		{
			return "-";
		}
		try
		{
			using Process process = Process.GetProcessById(pid);
			return process.ProcessName;
		}
		catch
		{
			return "已退出或不可读";
		}
	}

	internal string Candidates(int target, int[] children)
	{
		int[] children2 = children;
		TraceRun? run = _active;
		if (run == null)
		{
			return "采样会话未启动";
		}
		long now = Stopwatch.GetTimestamp();
		return string.Join("；", (from p in new int[1] { target }.Concat(children2).Concat(run.Samples.ActivePids(now))
			where p > 4
			select p).Distinct().Take(64).Select(delegate(int p)
		{
			string text = ProcessLabel(p);
			PresentSamples samples = run.Samples;
			long now2 = now;
			int[] allowedChildren = Array.Empty<int>();
			PresentSamples.Reading? reading = samples.Pick(now2, p, generated: false, null, allowedChildren);
			string value = ((Excluded(text) || IsLauncher(text)) ? "非游戏或启动器" : ((p != target && !children2.Contains(p)) ? "全局候选" : ((!reading.HasValue) ? "无有效帧" : "候选")));
			return $"{text}({p})={reading?.Fps ?? 0} {value}";
		}));
	}

	internal PresentSamples.Reading? FrameGenHostReading()
	{
		return Current(retry: false)?.FrameGen.Pick(Stopwatch.GetTimestamp(), 0, generated: false);
	}

	internal DisplayFlipMonitorStatus[] DisplayFlipSnapshots()
	{
		TraceRun? active = Current(retry: true);
		if (active == null)
		{
			return Array.Empty<DisplayFlipMonitorStatus>();
		}
		long timestamp = Stopwatch.GetTimestamp();
		DisplayFlipMonitorStatus[] array = active.DisplayFlips.SnapshotMonitors(timestamp);
		if (array.Length > 0)
		{
			return array;
		}
		return active.FallbackDisplayFlips.SnapshotMonitors(timestamp);
	}

	internal string DisplayFlipDiagnostic()
	{
		TraceRun? active = _active;
		if (active == null)
		{
			return "会话未启动";
		}
		long timestamp = Stopwatch.GetTimestamp();
		DisplayFlipMonitorStatus[] array = active.DisplayFlips.SnapshotMonitors(timestamp);
		string prefix = string.Empty;
		if (array.Length == 0)
		{
			array = active.FallbackDisplayFlips.SnapshotMonitors(timestamp);
			prefix = "mpo252:";
		}
		if (array.Length == 0)
		{
			return "无";
		}
		return prefix + string.Join("；", array.Select((DisplayFlipMonitorStatus m) => $"src{m.VidPnSourceId}:{m.Fps}fps(L{((m.SelectedLayer == uint.MaxValue) ? "legacy" : m.SelectedLayer.ToString())}/{m.ActiveLayers},{m.Width}x{m.Height},age={m.AgeMs}ms)"));
	}

	public double? GetLowFps(int preferredPid = 0, double percentile = 1.0)
	{
		double value = ((double.IsFinite(percentile) && percentile > 0.0 && percentile <= 100.0) ? percentile : 1.0);
		return Current(retry: false)?.Samples.Pick(Stopwatch.GetTimestamp(), preferredPid, generated: false, value, Array.Empty<int>())?.LowFps;
	}

	private static nint BuildSessionProperties(string name)
	{
		int num = Marshal.SizeOf<TraceProperties>();
		byte[] bytes = Encoding.Unicode.GetBytes(name + "\0");
		byte[] array = new byte[num + Math.Max(1024, bytes.Length)];
		bytes.CopyTo(array, num);
		nint num2 = Marshal.AllocHGlobal(array.Length);
		try
		{
			Marshal.Copy(array, 0, num2, array.Length);
			TraceProperties structure = default(TraceProperties);
			structure.Wnode = new WnodeHeader
			{
				BufferSize = (uint)array.Length,
				ClientContext = 1u,
				Flags = 131072u
			};
			structure.BufferSize = 64u;
			structure.MinimumBuffers = 16u;
			structure.MaximumBuffers = 64u;
			structure.LogFileMode = 268435712u;
			structure.FlushTimer = 1u;
			structure.LoggerNameOffset = (uint)num;
			Marshal.StructureToPtr(structure, num2, fDeleteOld: false);
			return num2;
		}
		catch
		{
			Marshal.FreeHGlobal(num2);
			throw;
		}
	}

	public void Dispose()
	{
		TraceRun? active;
		lock (_lifecycle)
		{
			if (_disposed)
			{
				return;
			}
			_disposed = true;
			active = _active;
			_active = null;
		}
		active?.Close();
		Thread? thread = active?.Worker;
		if (thread != null && thread != Thread.CurrentThread)
		{
			thread.Join(500);
		}
	}
}
