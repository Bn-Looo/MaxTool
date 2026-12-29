using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.Core.Scheduling;

internal static class CpuNative
{
	internal sealed class GameHandle : IDisposable
	{
		internal readonly SafeProcessHandle Handle;

		internal readonly int Pid;

		internal readonly long Started;

		internal readonly string Image;

		internal bool Alive
		{
			get
			{
				if (!Handle.IsClosed && !Handle.IsInvalid && WaitForSingleObject(Handle, 0u) == 258 && GetProcessTimes(Handle, out var start, out var _, out var _, out var _))
				{
					return start == Started;
				}
				return false;
			}
		}

		internal bool Ended
		{
			get
			{
				if (!Handle.IsClosed)
				{
					return WaitForSingleObject(Handle, 0u) == 0;
				}
				return false;
			}
		}

		internal bool Current
		{
			get
			{
				if (Alive)
				{
					return IsOwner(Handle, Pid);
				}
				return false;
			}
		}

		private GameHandle(SafeProcessHandle handle, int pid, long started, string image)
		{
			Handle = handle;
			Pid = pid;
			Started = started;
			Image = image;
		}

		internal static GameHandle Open(int pid, string image, CpuScheduleSettings settings)
		{
			bool flag = settings.CoreRangeOn;
			if (flag)
			{
				string corePolicy = settings.CorePolicy;
				flag = ((corePolicy == "hard" || corePolicy == "hard-default") ? true : false);
			}
			bool writeHard = flag || settings.ReservedCoreIndices.Count > 0 || settings.PriorityClass != "leave";
			bool flag2 = settings.CoreRangeOn;
			if (flag2)
			{
				string corePolicy2 = settings.CorePolicy;
				flag2 = ((corePolicy2 == "soft" || corePolicy2 == "system-default") ? true : false);
			}
			return OpenAffinity(pid, image, writeHard, flag2 || settings.SoftCpuSetMode != "unchanged");
		}

		internal static GameHandle OpenAffinity(int pid, string image, bool writeHard = false, bool writeSoft = false)
		{
			if (!OperatingSystem.IsWindows() || pid <= 4 || pid == Environment.ProcessId || !SamePath(image, image) || !File.Exists(image))
			{
				throw new InvalidOperationException("游戏进程身份不可核。");
			}
			using SafeProcessHandle h = OpenProcess(1052672, inherit: false, pid);
			if (!Matches(h, pid, image, out var started))
			{
				throw new InvalidOperationException("映像、所有者或保护状态未能核对。");
			}
			int num = 1052672;
			if (writeHard)
			{
				num |= 0x200;
			}
			if (writeSoft)
			{
				num |= 0x2000;
			}
			SafeProcessHandle safeProcessHandle = OpenProcess(num, inherit: false, pid);
			try
			{
				if (!Matches(safeProcessHandle, pid, image, out var started2) || started != started2 || WaitForSingleObject(h, 0u) != 258)
				{
					throw new InvalidOperationException("游戏进程已变化或访问受限。");
				}
				return new GameHandle(safeProcessHandle, pid, started, image);
			}
			catch
			{
				safeProcessHandle.Dispose();
				throw;
			}
		}

		internal long Affinity()
		{
			return ReadMask(Handle);
		}

		internal long SystemAffinity()
		{
			return ReadMasks(Handle).System;
		}

		internal bool SetAffinity(long mask)
		{
			if (mask != 0L)
			{
				return SetProcessAffinityMask(Handle, (nint)mask);
			}
			return false;
		}

		internal uint Priority()
		{
			uint priorityClass = GetPriorityClass(Handle);
			Require(priorityClass != 0);
			return priorityClass;
		}

		internal bool SetPriority(uint value)
		{
			return SetPriorityClass(Handle, value);
		}

		internal uint[] DefaultSets()
		{
			uint[]? array = null;
			for (int i = 0; i < 3; i++)
			{
				if (GetProcessDefaultCpuSets(Handle, array, (array != null) ? ((uint)array.Length) : 0u, out var needed))
				{
					if (needed == 0)
					{
						return Array.Empty<uint>();
					}
					if (array == null || needed > array.Length)
					{
						throw new InvalidDataException("CPU Set 数量异常。");
					}
					uint[] subArray = array[..(int)needed];
					Array.Sort(subArray);
					if (subArray.Distinct().Count() != subArray.Length)
					{
						throw new InvalidDataException("CPU Set 身份重复。");
					}
					return subArray;
				}
				bool flag = Marshal.GetLastWin32Error() != 122;
				if (!flag)
				{
					flag = ((needed > 4096 || needed == 0) ? true : false);
				}
				if (flag || needed <= ((array != null) ? array.Length : 0))
				{
					throw new InvalidOperationException("CPU Set 不可读。");
				}
				array = new uint[needed];
			}
			throw new InvalidOperationException("CPU Set 列表仍在变化。");
		}

		internal bool SetDefaults(uint[] ids)
		{
			return SetProcessDefaultCpuSets(Handle, (ids.Length == 0) ? null : ids, (uint)ids.Length);
		}

		internal int[] Threads()
		{
			if (!Alive)
			{
				throw new InvalidOperationException("游戏实例已结束。");
			}
			using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(Pid);
			int[] array = (from ProcessThread t in process.Threads
				select t.Id).Distinct().Take(4097).ToArray();
			if (!Alive || array.Length > 4096)
			{
				throw new InvalidOperationException("游戏线程列表不可确认。");
			}
			return array;
		}

		public void Dispose()
		{
			Handle.Dispose();
		}
	}

	private struct GroupAffinity
	{
		public nuint Mask;

		public ushort Group;

		public ushort Reserved0;

		public ushort Reserved1;

		public ushort Reserved2;
	}

	private struct ProcessorNumber
	{
		public ushort Group;

		public byte Number;

		public byte Reserved;
	}

	internal sealed class ThreadHandle : IDisposable
	{
		private readonly SafeWaitHandle _handle;

		private readonly GameHandle _game;

		internal readonly int Id;

		internal readonly long Started;

		internal bool Ended => WaitForSingleObject(_handle, 0u) == 0;

		internal bool Alive
		{
			get
			{
				if (_game.Alive && GetProcessIdOfThread(_handle) == _game.Pid && WaitForSingleObject(_handle, 0u) == 258 && GetThreadTimes(_handle, out var start, out var _, out var _, out var _))
				{
					return start == Started;
				}
				return false;
			}
		}

		private ThreadHandle(SafeWaitHandle handle, GameHandle game, int id, long started)
		{
			_handle = handle;
			_game = game;
			Id = id;
			Started = started;
		}

		internal static ThreadHandle? Capture(GameHandle game, int id)
		{
			return Open(game, id, writable: true);
		}

		internal static ThreadHandle? Observe(GameHandle game, int id)
		{
			return Open(game, id, writable: false);
		}

		private static ThreadHandle? Open(GameHandle game, int id, bool writable)
		{
			if (!game.Alive || id <= 0)
			{
				return null;
			}
			SafeWaitHandle safeWaitHandle = OpenThread(0x100800 | (writable ? 32 : 0), inherit: false, id);
			if (!safeWaitHandle.IsInvalid && GetProcessIdOfThread(safeWaitHandle) == game.Pid && GetThreadTimes(safeWaitHandle, out var start, out var _, out var _, out var _) && start >= game.Started && WaitForSingleObject(safeWaitHandle, 0u) == 258 && game.Alive)
			{
				return new ThreadHandle(safeWaitHandle, game, id, start);
			}
			safeWaitHandle.Dispose();
			return null;
		}

		internal long UsedTime()
		{
			Require(GetThreadTimes(_handle, out var start, out var _, out var kernel, out var user));
			if (start != Started)
			{
				throw new InvalidOperationException("线程身份已变化。");
			}
			return checked(kernel + user);
		}

		internal int Ideal()
		{
			if (!GetThreadIdealProcessorEx(_handle, out var cpu) || cpu.Group != 0)
			{
				return -1;
			}
			return cpu.Number;
		}

		internal long Affinity()
		{
			Require(GetThreadGroupAffinity(_handle, out var affinity));
			if (affinity.Group != 0 || affinity.Mask == 0)
			{
				throw new InvalidOperationException("无法完整还原跨组线程亲和。");
			}
			return (long)affinity.Mask;
		}

		internal bool SetAffinity(long mask)
		{
			GroupAffinity groupAffinity = default(GroupAffinity);
			groupAffinity.Mask = (nuint)mask;
			GroupAffinity affinity = groupAffinity;
			if (mask != 0L)
			{
				return SetThreadGroupAffinity(_handle, in affinity, IntPtr.Zero);
			}
			return false;
		}

		internal int Priority()
		{
			int threadPriority = GetThreadPriority(_handle);
			Require(threadPriority != int.MaxValue);
			return threadPriority;
		}

		internal bool SetPriority(int level)
		{
			return SetThreadPriority(_handle, level);
		}

		public void Dispose()
		{
			_handle.Dispose();
		}
	}

	private const int Query = 4096;

	private const int Synchronize = 1048576;

	private const int SetInfo = 512;

	private const int SetLimited = 8192;

	private const uint WaitTimeout = 258u;

	private const uint ProtectionNone = 4294967294u;

	private const int ThreadQueryLimited = 2048;

	private const int ThreadSet = 32;

	private const int TokenQuery = 8;

	internal static bool SamePath(string? a, string? b)
	{
		if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b) || !Path.IsPathFullyQualified(a) || !Path.IsPathFullyQualified(b))
		{
			return false;
		}
		try
		{
			string fullPath = Path.GetFullPath(a);
			return fullPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && string.Equals(fullPath, Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
		}
		catch (Exception ex) when (((ex is ArgumentException || ex is NotSupportedException || ex is IOException) ? 1 : 0) != 0)
		{
			return false;
		}
	}

	private static void Require(bool ok)
	{
		if (!ok)
		{
			throw new Win32Exception(Marshal.GetLastWin32Error());
		}
	}

	private static bool IsOwner(SafeProcessHandle process, int pid)
	{
		if (!ProcessIdToSessionId(pid, out var session) || !ProcessIdToSessionId(Environment.ProcessId, out var session2) || session != session2 || !GetProcessInformation(process, 7, out var level, 4) || level != 4294967294u || !OpenProcessToken(process, 8, out SafeAccessTokenHandle token))
		{
			return false;
		}
		using (token)
		{
			using WindowsIdentity windowsIdentity = new WindowsIdentity(token.DangerousGetHandle());
			using WindowsIdentity windowsIdentity2 = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
			SecurityIdentifier? user = windowsIdentity.User;
			int num;
			if ((object?)user != null)
			{
				SecurityIdentifier? user2 = windowsIdentity2.User;
				if ((object?)user2 != null)
				{
					num = (user.Equals(user2) ? 1 : 0);
					goto IL_007f;
				}
			}
			num = 0;
			goto IL_007f;
			IL_007f:
			return (byte)num != 0;
		}
	}

	private static bool Matches(SafeProcessHandle h, int pid, string path, out long started)
	{
		started = 0L;
		if (h.IsInvalid || !GetProcessTimes(h, out started, out var _, out var _, out var _) || started <= 0 || GetProcessId(h) != pid || !IsOwner(h, pid))
		{
			return false;
		}
		StringBuilder stringBuilder = new StringBuilder(32768);
		int size = stringBuilder.Capacity;
		if (QueryFullProcessImageNameW(h, 0u, stringBuilder, ref size) && size > 0 && SamePath(path, stringBuilder.ToString()))
		{
			return WaitForSingleObject(h, 0u) == 258;
		}
		return false;
	}

	private static long ReadMask(SafeProcessHandle handle)
	{
		return ReadMasks(handle).Process;
	}

	private static (long Process, long System) ReadMasks(SafeProcessHandle handle)
	{
		Require(GetProcessAffinityMask(handle, out var mask, out var system));
		if (mask == 0 || (mask & ~system) != 0)
		{
			throw new InvalidOperationException("进程核心范围不可确认。");
		}
		return (Process: Extend(mask), System: Extend(system));
		static long Extend(nint n)
		{
			if (IntPtr.Size != 8)
			{
				return (uint)n;
			}
			return n;
		}
	}

	internal static bool UniformThreads(SafeProcessHandle process, int pid, long expectedMask)
	{
		if (expectedMask == 0L || GetProcessId(process) != pid || WaitForSingleObject(process, 0u) != 258)
		{
			return false;
		}
		using System.Diagnostics.Process process2 = System.Diagnostics.Process.GetProcessById(pid);
		bool flag = false;
		int num = 0;
		foreach (ProcessThread thread in process2.Threads)
		{
			if (++num > 4096)
			{
				return false;
			}
			using SafeWaitHandle safeWaitHandle = OpenThread(1050624, inherit: false, thread.Id);
			if (safeWaitHandle.IsInvalid || GetProcessIdOfThread(safeWaitHandle) != pid)
			{
				return false;
			}
			if (WaitForSingleObject(safeWaitHandle, 0u) != 0)
			{
				if (!GetThreadGroupAffinity(safeWaitHandle, out var affinity) || affinity.Group != 0 || (long)affinity.Mask != expectedMask)
				{
					return false;
				}
				flag = true;
			}
		}
		return flag && WaitForSingleObject(process, 0u) == 258 && ReadMask(process) == expectedMask;
	}

	internal static SafeProcessHandle OpenSelf()
	{
		SafeProcessHandle safeProcessHandle = OpenProcess(1053184, inherit: false, Environment.ProcessId);
		if (!safeProcessHandle.IsInvalid)
		{
			return safeProcessHandle;
		}
		safeProcessHandle.Dispose();
		throw new InvalidOperationException("无法读取 MaxTool 的原始核心范围。");
	}

	internal static long ReadSelf(SafeProcessHandle handle)
	{
		return ReadMask(handle);
	}

	internal static bool SetSelf(SafeProcessHandle handle, long mask)
	{
		if (mask != 0L)
		{
			return SetProcessAffinityMask(handle, (nint)mask);
		}
		return false;
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern int GetProcessId(SafeProcessHandle h);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetProcessTimes(SafeProcessHandle h, out long start, out long end, out long kernel, out long user);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
	private static extern bool QueryFullProcessImageNameW(SafeProcessHandle h, uint flags, StringBuilder buffer, ref int size);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetProcessInformation(SafeProcessHandle h, int kind, out uint level, int size);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool ProcessIdToSessionId(int pid, out int session);

	[DllImport("advapi32.dll", SetLastError = true)]
	private static extern bool OpenProcessToken(SafeProcessHandle h, int access, out SafeAccessTokenHandle token);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern uint WaitForSingleObject(SafeHandle h, uint milliseconds);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetProcessAffinityMask(SafeProcessHandle h, out nint mask, out nint system);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetProcessAffinityMask(SafeProcessHandle h, nint mask);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern uint GetPriorityClass(SafeProcessHandle h);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetPriorityClass(SafeProcessHandle h, uint priority);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetProcessDefaultCpuSets(SafeProcessHandle h, [Out] uint[]? ids, uint count, out uint needed);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetProcessDefaultCpuSets(SafeProcessHandle h, [In] uint[]? ids, uint count);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern SafeWaitHandle OpenThread(int access, bool inherit, int tid);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern int GetProcessIdOfThread(SafeWaitHandle h);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetThreadTimes(SafeWaitHandle h, out long start, out long end, out long kernel, out long user);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetThreadGroupAffinity(SafeWaitHandle h, out GroupAffinity affinity);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetThreadGroupAffinity(SafeWaitHandle h, in GroupAffinity affinity, nint previous);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetThreadIdealProcessorEx(SafeWaitHandle h, out ProcessorNumber cpu);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetThreadPriority(SafeWaitHandle h, int level);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern int GetThreadPriority(SafeWaitHandle h);
}
