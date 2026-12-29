using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using MaxTool.Core.Analysis;
using MaxTool.Core.Models;

namespace MaxTool.Core.Process;

public sealed class GameXInputIsolator : IDisposable
{
	private static class Kernel32
	{
		[DllImport("kernel32.dll", EntryPoint = "OpenProcess", SetLastError = true)]
		internal static extern nint Open(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

		[DllImport("kernel32.dll", EntryPoint = "CloseHandle", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool Close(nint handle);

		[DllImport("kernel32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool IsWow64Process(nint process, [MarshalAs(UnmanagedType.Bool)] out bool wow64);

		[DllImport("kernel32.dll", EntryPoint = "K32EnumProcessModulesEx", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool EnumModules(nint process, [Out] nint[] modules, uint bytes, out uint needed, uint filter);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "K32GetModuleBaseNameW", SetLastError = true)]
		internal static extern uint ModuleName(nint process, nint module, StringBuilder name, int size);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "K32GetModuleFileNameExW", SetLastError = true)]
		internal static extern uint ModulePath(nint process, nint module, StringBuilder path, int size);

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadLibraryW", SetLastError = true)]
		internal static extern nint LoadLibrary(string path);

		[DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
		internal static extern nint GetProcAddress(nint module, string name);

		[DllImport("kernel32.dll", SetLastError = true)]
		internal static extern nint CreateRemoteThread(nint process, nint attributes, nuint stackSize, nint start, nint parameter, uint flags, out uint threadId);

		[DllImport("kernel32.dll", EntryPoint = "WaitForSingleObject", SetLastError = true)]
		internal static extern uint Wait(nint handle, uint milliseconds);
	}

	private readonly object _gate = new object();

	private readonly HashSet<int> _muted = new HashSet<int>();
	// A timeout proves neither success nor cancellation. Keep the original
	// read-only identity, not a claim that the controller was restored.
	private readonly HashSet<int> _unconfirmed = new();
	private readonly Dictionary<int, long> _unconfirmedStartTicks = new();
	private static readonly string UnconfirmedLedgerPath = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"MaxTool",
		"xinput-unconfirmed.json");
	private bool _unconfirmedLoaded;
	[ThreadStatic] private static bool _missingReceipt;
	public event Action? InputStateUnconfirmed;
	public static bool RequiresConfirmation(bool previous, uint waitResult) => previous || waitResult != 0;
	public static bool CanForgetUnconfirmed(int originalLifetime) => originalLifetime == 0;

	private void EnsureUnconfirmedLoadedLocked()
	{
		if (_unconfirmedLoaded) return;
		_unconfirmedLoaded = true;
		try
		{
			if (!File.Exists(UnconfirmedLedgerPath)) return;
			var items = System.Text.Json.JsonSerializer.Deserialize<Dictionary<int, long>>(File.ReadAllText(UnconfirmedLedgerPath));
			if (items == null) return;
			bool changed = false;
			foreach (var kv in items)
			{
				try
				{
					using var p = System.Diagnostics.Process.GetProcessById(kv.Key);
					if (!p.HasExited && p.StartTime.ToUniversalTime().Ticks == kv.Value)
					{
						var witness = new Microsoft.Win32.SafeHandles.SafeProcessHandle(Kernel32.Open(0x00100000u, false, (uint)kv.Key), ownsHandle: true);
						if (!witness.IsInvalid && IsOriginalAlive(witness))
						{
							_unconfirmed.Add(kv.Key);
							_unconfirmedStartTicks[kv.Key] = kv.Value;
							_ownedLifetime[kv.Key] = witness;
							continue;
						}
						witness.Dispose();
					}
					changed = true;
				}
				catch
				{
					changed = true;
				}
			}
			if (changed) PersistUnconfirmedLocked();
		}
		catch
		{
		}
	}

	private void PersistUnconfirmedLocked()
	{
		try
		{
			string? dir = Path.GetDirectoryName(UnconfirmedLedgerPath);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
			if (_unconfirmedStartTicks.Count == 0)
			{
				if (File.Exists(UnconfirmedLedgerPath)) File.Delete(UnconfirmedLedgerPath);
				return;
			}
			File.WriteAllText(UnconfirmedLedgerPath, System.Text.Json.JsonSerializer.Serialize(_unconfirmedStartTicks));
		}
		catch
		{
		}
	}

	private void MarkUnconfirmed(int pid)
	{
		if (!_unconfirmed.Add(pid)) return;
		try
		{
			using var p = System.Diagnostics.Process.GetProcessById(pid);
			_unconfirmedStartTicks[pid] = p.StartTime.ToUniversalTime().Ticks;
		}
		catch
		{
		}
		PersistUnconfirmedLocked();
		Log($"[xinput] pid={pid} state unconfirmed; automatic changes paused");
		try { InputStateUnconfirmed?.Invoke(); } catch (Exception e) { Log(e.Message); }
	}

	private void ForgetExitedUnconfirmed()
	{
		EnsureUnconfirmedLoadedLocked();
		bool changed = false;
		foreach (int pid in _unconfirmed.ToArray())
		{
			if (!_ownedLifetime.TryGetValue(pid, out var witness) || !CanForgetUnconfirmed(ReadOriginalLifetime(witness))) continue;
			_unconfirmed.Remove(pid);
			_unconfirmedStartTicks.Remove(pid);
			_muted.Remove(pid);
			_ownedLifetime.Remove(pid);
			witness.Dispose();
			changed = true;
		}
		if (changed) PersistUnconfirmedLocked();
	}
	// Synchronize-only lifetime witness. Owning this handle cannot write to the
	// process; holding the original object makes a reused numeric PID ineligible.
	private readonly Dictionary<int, Microsoft.Win32.SafeHandles.SafeProcessHandle> _ownedLifetime = new();

	private readonly Dictionary<int, DateTime> _attemptAt = new Dictionary<int, DateTime>();

	private static readonly ConcurrentDictionary<string, nuint> LoadedRvaCache = new ConcurrentDictionary<string, nuint>(StringComparer.OrdinalIgnoreCase);

	private static readonly ConcurrentDictionary<string, nuint> FileRvaCache = new ConcurrentDictionary<string, nuint>(StringComparer.OrdinalIgnoreCase);

	private const uint ThreadCreate = 2u;

	private const uint MemoryOperate = 8u;

	private const uint MemoryRead = 16u;

	private const uint MemoryWrite = 32u;

	private const uint QueryInformation = 1024u;

	private const uint VmAccess = 1082u;

	private const uint Modules32 = 1u;

	private const uint Modules64 = 2u;

	private static readonly HashSet<string> IgnoredProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"MaxTool.App", "HandheldOpti", "GPDTool", "GPDKeyboard", "GPDKeyboardTools", "explorer", "ShellExperienceHost", "SearchHost", "StartMenuExperienceHost", "TextInputHost",
		"TabTip", "ApplicationFrameHost", "SystemSettings", "dwm", "csrss", "winlogon", "svchost", "sihost", "ctfmon", "LockApp",
		"Taskmgr", "GameBar", "GameBarFTServer", "steam", "steamwebhelper", "gameoverlayui", "gameoverlayui64", "EpicGamesLauncher", "EpicWebHelper", "GalaxyClient",
		"XboxApp", "GamingServices", "Playnite.FullscreenApp", "Playnite.DesktopApp", "msedge", "msedgewebview2", "chrome", "firefox", "Code", "devenv",
		"Antigravity", "powershell", "pwsh", "cmd", "WindowsTerminal", "conhost", "python", "pythonw", "ffmpeg", "ffprobe",
		"MaxTool", "QQ", "WeChat", "Weixin", "DingTalk", "Feishu", "Lark", "Discord", "Telegram", "bilibili",
		"哔哩哔哩", "CloudMusic", "QQMusic", "obs64", "obs32", "ShareX", "SnippingTool", "SearchApp", "WeGame"
	};

	private static readonly string[] AntiCheatTokens = new string[13]
	{
		"EasyAntiCheat", "BattlEye", "BEClient", "BEService", "SGuard", "AntiCheatExpert", "EAAntiCheat", "vgk", "randgrid", "GameGuard",
		"nProtect", "xigncode", "DenuvoAntiCheat"
	};

	private static readonly HashSet<string> XInputLibraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" };

	private static readonly ConcurrentDictionary<string, bool> SafeDirectoryCache = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	public static Action<string>? Trace { get; set; }

	public bool HasMutedProcesses
	{
		get
		{
			lock (_gate)
			{
				return _muted.Count > 0;
			}
		}
	}

	public bool TryMuteProcess(int pid, bool knownHighRiskAntiCheat = false)
	{
		if (!IsCandidatePid(pid) || knownHighRiskAntiCheat)
		{
			Log($"[xinput] mute pid={pid} skipped (badpid/self/anticheat={knownHighRiskAntiCheat})");
			return false;
		}
		lock (_gate)
		{
			ForgetExitedUnconfirmed();
			if (_unconfirmed.Contains(pid)) return false;
			if (_muted.Contains(pid))
			{
				return _ownedLifetime.TryGetValue(pid, out var original) && IsOriginalAlive(original);
			}
			if (_attemptAt.TryGetValue(pid, out var value) && (DateTime.UtcNow - value).TotalMilliseconds < 30000.0)
			{
				return false;
			}
			if (_attemptAt.Count > 64)
			{
				DateTime cutoff = DateTime.UtcNow.AddSeconds(-60.0);
				foreach (int item in _attemptAt.Where(delegate(KeyValuePair<int, DateTime> kv)
				{
					KeyValuePair<int, DateTime> keyValuePair2 = kv;
					return keyValuePair2.Value < cutoff;
				}).Select(delegate(KeyValuePair<int, DateTime> kv)
				{
					KeyValuePair<int, DateTime> keyValuePair = kv;
					return keyValuePair.Key;
				}).ToList())
				{
					_attemptAt.Remove(item);
				}
			}
			_attemptAt[pid] = DateTime.UtcNow;
		}
		var witness = new Microsoft.Win32.SafeHandles.SafeProcessHandle(Kernel32.Open(0x00100000u /* SYNCHRONIZE only */, false, (uint)pid), ownsHandle: true);
		bool transferred = false;
		try
		{
			if (!IsOriginalAlive(witness)) return false;
			bool accepted = TrySetProcessXInputEnabled(pid, enabled: false);
			if (_missingReceipt)
			{
				lock (_gate)
				{
					_ownedLifetime[pid] = witness;
					transferred = true;
					MarkUnconfirmed(pid);
				}
				return false;
			}
			if (!accepted)
			{
				Log($"[xinput] mute pid={pid} FAILED (see reject line above)");
				return false;
			}
			Log($"[xinput] mute pid={pid} ok (XInputEnable(FALSE) applied)");
			lock (_gate)
			{
				_muted.Add(pid);
				_ownedLifetime[pid] = witness;
				transferred = true;
			}
			return true;
		}
		finally { if (!transferred) witness.Dispose(); }
	}

	// Unknown lifetime is not proof of exit; keep ownership and the failure rate limit.
	private static int ReadOriginalLifetime(Microsoft.Win32.SafeHandles.SafeProcessHandle witness)
	{
		if (witness.IsInvalid || witness.IsClosed) return -1;
		return Kernel32.Wait(witness.DangerousGetHandle(), 0) switch { 0u => 0, 258u => 1, _ => -1 };
	}

	private static bool IsOriginalAlive(Microsoft.Win32.SafeHandles.SafeProcessHandle witness)
		=> ReadOriginalLifetime(witness) == 1;

	// Only a confirmed successful release of the same live lease retires its completed
	// attempt receipt. Failures/unknown identity keep the original 30-second limit.
	public static bool RetireCompletedAttempt(IDictionary<int, DateTime> attempts, int pid, bool releaseAccepted, bool sameOriginalAlive)
		=> releaseAccepted && sameOriginalAlive && attempts.Remove(pid);

	public void RestoreAll()
	{
		lock (_gate)
		{
			ForgetExitedUnconfirmed();
			foreach (int pid in _muted.ToArray())
			{
				if (_unconfirmed.Contains(pid)) continue;
				// Never write a release to an unverified or replacement process.
				if (!_ownedLifetime.TryGetValue(pid, out var witness)) continue;
				try
				{
					int lifetime = ReadOriginalLifetime(witness);
					if (lifetime < 0) continue; // failed observation must not drop ownership
					bool released = false;
					if (lifetime == 1)
					{
						released = ReEnable(pid);
						if (_missingReceipt) { MarkUnconfirmed(pid); continue; }
						if (!released)
						{
							Thread.Sleep(40); // unchanged existing retry budget
							lifetime = ReadOriginalLifetime(witness);
							if (lifetime < 0) continue;
							if (lifetime == 1)
							{
								released = ReEnable(pid);
								if (_missingReceipt) { MarkUnconfirmed(pid); continue; }
								if (!released) continue;
							}
						}
					}
					lifetime = ReadOriginalLifetime(witness);
					if (lifetime < 0) continue;
					RetireCompletedAttempt(_attemptAt, pid, released, lifetime == 1);
					_muted.Remove(pid);
					_ownedLifetime.Remove(pid);
					witness.Dispose();
				}
				catch { /* retain the owned receipt for later cleanup; never claim success */ }
			}
		}
	}

	private static bool ReEnable(int pid)
	{
		return TrySetProcessXInputEnabled(pid, enabled: true);
	}

	private static bool IsCandidatePid(int pid)
	{
		if (pid > 4)
		{
			return pid != Environment.ProcessId;
		}
		return false;
	}

	private static bool IsAlive(int pid)
	{
		if (pid <= 4)
		{
			return false;
		}
		try
		{
			using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(pid);
			return !process.HasExited;
		}
		catch
		{
			return false;
		}
	}

	public void Dispose()
	{
		RestoreAll();
		lock (_gate)
		{
			foreach (var witness in _ownedLifetime.Values) witness.Dispose();
			_ownedLifetime.Clear();
			_unconfirmed.Clear();
			_muted.Clear();
		}
	}

	private static nuint ResolveXInputEnableRva(string modulePath, string moduleName)
	{
		string modulePath2 = modulePath;
		string moduleName2 = moduleName;
		string key = ((!string.IsNullOrWhiteSpace(modulePath2)) ? modulePath2 : moduleName2);
		return LoadedRvaCache.GetOrAdd(key, delegate
		{
			nint num = 0;
			if (!string.IsNullOrWhiteSpace(modulePath2) && File.Exists(modulePath2))
			{
				num = Kernel32.LoadLibrary(modulePath2);
			}
			if (num == 0)
			{
				num = Kernel32.LoadLibrary(moduleName2);
			}
			if (num == 0)
			{
				return 0u;
			}
			nint procAddress = Kernel32.GetProcAddress(num, "XInputEnable");
			return (nuint)((procAddress == 0) ? 0 : (procAddress - num));
		});
	}

	private static nuint ResolveExportRvaFromFile(string modulePath, string exportName)
	{
		string modulePath2 = modulePath;
		string exportName2 = exportName;
		if (string.IsNullOrWhiteSpace(modulePath2) || !File.Exists(modulePath2))
		{
			return 0u;
		}
		return FileRvaCache.GetOrAdd(modulePath2 + "|" + exportName2, (string _) => ReadExportRva(modulePath2, exportName2));
	}

	private static nuint ReadExportRva(string modulePath, string exportName)
	{
		try
		{
			byte[] array = File.ReadAllBytes(modulePath);
			ReadOnlySpan<byte> readOnlySpan = array;
			if (readOnlySpan.Length < 64 || readOnlySpan[0] != 77 || readOnlySpan[1] != 90)
			{
				return 0u;
			}
			int num23 = BinaryPrimitives.ReadInt32LittleEndian(readOnlySpan.Slice(60, 4));
			if (num23 <= 0 || num23 + 24 > readOnlySpan.Length)
			{
				return 0u;
			}
			if (BinaryPrimitives.ReadUInt32LittleEndian(readOnlySpan.Slice(num23, 4)) != 17744)
			{
				return 0u;
			}
			int num24 = num23 + 4;
			int sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(readOnlySpan.Slice(num24 + 2, 2));
			int num25 = BinaryPrimitives.ReadUInt16LittleEndian(readOnlySpan.Slice(num24 + 16, 2));
			int num26 = num24 + 20;
			if (num26 + 2 > readOnlySpan.Length)
			{
				return 0u;
			}
			int num27 = BinaryPrimitives.ReadUInt16LittleEndian(readOnlySpan.Slice(num26, 2)) switch
			{
				523 => num26 + 112, 
				267 => num26 + 96, 
				_ => -1, 
			};
			if (num27 < 0 || num27 + 8 > readOnlySpan.Length)
			{
				return 0u;
			}
			uint num28 = BinaryPrimitives.ReadUInt32LittleEndian(readOnlySpan.Slice(num27, 4));
			if (num28 == 0)
			{
				return 0u;
			}
			int sectionTable = num26 + num25;
			int num29 = ToFileOffset(array, num28);
			if (num29 < 0 || num29 + 40 > readOnlySpan.Length)
			{
				return 0u;
			}
			uint val = BinaryPrimitives.ReadUInt32LittleEndian(readOnlySpan.Slice(num29 + 24, 4));
			uint num30 = BinaryPrimitives.ReadUInt32LittleEndian(readOnlySpan.Slice(num29 + 28, 4));
			uint num31 = BinaryPrimitives.ReadUInt32LittleEndian(readOnlySpan.Slice(num29 + 32, 4));
			uint num32 = BinaryPrimitives.ReadUInt32LittleEndian(readOnlySpan.Slice(num29 + 36, 4));
			int num33 = ToFileOffset(array, num31);
			int num34 = ToFileOffset(array, num32);
			int num35 = ToFileOffset(array, num30);
			if (num33 < 0 || num34 < 0 || num35 < 0)
			{
				return 0u;
			}
			int num36 = (int)Math.Min(val, 8192u);
			for (int i = 0; i < num36; i++)
			{
				int num37 = num33 + i * 4;
				if (num37 + 4 > readOnlySpan.Length)
				{
					return 0u;
				}
				int num38 = ToFileOffset(array, BinaryPrimitives.ReadUInt32LittleEndian(readOnlySpan.Slice(num37, 4)));
				if (num38 < 0 || num38 >= readOnlySpan.Length)
				{
					continue;
				}
				int j;
				for (j = num38; j < readOnlySpan.Length && readOnlySpan[j] != 0; j++)
				{
				}
				if (Encoding.ASCII.GetString(array, num38, j - num38).Equals(exportName, StringComparison.Ordinal))
				{
					int num39 = num34 + i * 2;
					if (num39 + 2 > readOnlySpan.Length)
					{
						return 0u;
					}
					int num40 = BinaryPrimitives.ReadUInt16LittleEndian(readOnlySpan.Slice(num39, 2));
					int num41 = num35 + num40 * 4;
					if (num41 + 4 > readOnlySpan.Length)
					{
						return 0u;
					}
					return BinaryPrimitives.ReadUInt32LittleEndian(readOnlySpan.Slice(num41, 4));
				}
			}
			return 0u;
			int ToFileOffset(byte[] bytes, uint num22)
			{
				for (int k = 0; k < sectionCount; k++)
				{
					int num42 = sectionTable + k * 40;
					if (num42 + 40 > bytes.Length)
					{
						break;
					}
					uint val2 = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(num42 + 8, 4));
					uint num43 = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(num42 + 12, 4));
					uint val3 = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(num42 + 16, 4));
					uint num44 = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(num42 + 20, 4));
					uint num45 = Math.Max(val2, val3);
					uint num46 = num22 - num43;
					if (num22 >= num43 && num46 < num45)
					{
						return (int)(num44 + num46);
					}
				}
				return -1;
			}
		}
		catch
		{
			return 0u;
		}
	}

	private static void Log(string message)
	{
		try
		{
			Trace?.Invoke(message);
		}
		catch
		{
		}
	}

	public static bool IsAntiCheatModuleName(string moduleName)
	{
		if (string.IsNullOrWhiteSpace(moduleName))
		{
			return false;
		}
		string[] antiCheatTokens = AntiCheatTokens;
		foreach (string value in antiCheatTokens)
		{
			if (moduleName.Contains(value, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsDirectoryAntiCheatSafe(string exeDir)
	{
		return SafeDirectoryCache.GetOrAdd(exeDir, delegate(string dir)
		{
			try
			{
				return AntiCheatDetector.Detect(dir).RiskLevel == AntiCheatRiskLevel.None;
			}
			catch
			{
				return true;
			}
		});
	}

	public static bool TrySetProcessXInputEnabled(int pid, bool enabled, bool allowSelfForTest = false)
	{
		_missingReceipt = false;
		if (!Environment.Is64BitProcess || pid <= 4)
		{
			Log($"[xinput] pid={pid} reject: not64bithost({Environment.Is64BitProcess}) or badpid");
			return false;
		}
		if (!allowSelfForTest && pid == Environment.ProcessId)
		{
			Log($"[xinput] pid={pid} reject: self");
			return false;
		}
		if (!TryOpenVerifiedProcess(pid, allowSelfForTest, out var handle))
		{
			return false;
		}
		try
		{
			if (!Kernel32.IsWow64Process(handle, out var wow))
			{
				Log($"[xinput] pid={pid} reject: IsWow64Process failed (rc={Marshal.GetLastWin32Error()})");
				return false;
			}
			if (!TryListModules(handle, wow ? 1u : 2u, out nint[] modules, out int count))
			{
				Log($"[xinput] pid={pid} reject: enum modules failed (wow64={wow})");
				return false;
			}
			if (!enabled && !allowSelfForTest && !IsMainImageAntiCheatSafe(handle, modules, count, pid))
			{
				return false;
			}
			List<(string, string, nint)> list = CollectXInputModules(handle, modules, count, pid, enabled || allowSelfForTest);
			if (list.Count == 0)
			{
				Log($"[xinput] pid={pid} reject: no xinput1_4/xinput1_3/xinput9_1_0 loaded in target (wow64={wow}, modules={count})");
				return false;
			}
			bool flag = false;
			foreach (var item in list)
			{
				string text = ResolveRvaSourcePath(item.Item2, item.Item1, wow);
				nuint num = (wow ? ResolveExportRvaFromFile(text, "XInputEnable") : ResolveXInputEnableRva(item.Item2, item.Item1));
				if (num == 0)
				{
					Log($"[xinput] pid={pid} {item.Item1}: XInputEnable export not found");
				}
				else if (InvokeRemoteEnable(handle, item.Item1, item.Item3, num, text, enabled, pid))
				{
					flag = true;
				}
			}
			Log($"[xinput] pid={pid} enabled={enabled} bit={(wow ? 32 : 64)} targets={list.Count} applied={flag}");
			return flag;
		}
		catch (Exception ex)
		{
			Log($"[xinput] pid={pid} exception: {ex.GetType().Name} {ex.Message}");
			return false;
		}
		finally
		{
			Kernel32.Close(handle);
		}
	}

	private static bool TryOpenVerifiedProcess(int pid, bool allowSelf, out nint handle)
	{
		handle = 0;
		try
		{
			using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(pid);
			if (process.HasExited)
			{
				Log($"[xinput] pid={pid} reject: process exited");
				return false;
			}
			if (!allowSelf && IgnoredProcessNames.Contains(process.ProcessName))
			{
				Log($"[xinput] pid={pid} reject: ignored process {process.ProcessName}");
				return false;
			}
		}
		catch (Exception ex)
		{
			Log($"[xinput] pid={pid} reject: open process info failed ({ex.GetType().Name})");
			return false;
		}
		handle = Kernel32.Open(1082u, inherit: false, (uint)pid);
		if (handle != 0)
		{
			return true;
		}
		Log($"[xinput] pid={pid} reject: OpenProcess denied (admin/elevated target?)");
		return false;
	}

	private static bool TryListModules(nint hProc, uint filter, out nint[] modules, out int count)
	{
		modules = new nint[1024];
		if (!Kernel32.EnumModules(hProc, modules, (uint)(modules.Length * IntPtr.Size), out var needed, filter) || needed == 0)
		{
			count = 0;
			return false;
		}
		count = (int)(needed / (uint)IntPtr.Size);
		if (count <= modules.Length)
		{
			return true;
		}
		modules = new nint[count];
		if (!Kernel32.EnumModules(hProc, modules, (uint)(modules.Length * IntPtr.Size), out needed, filter))
		{
			count = 0;
			return false;
		}
		count = Math.Min(modules.Length, (int)(needed / (uint)IntPtr.Size));
		return true;
	}

	private static bool IsMainImageAntiCheatSafe(nint hProc, nint[] modules, int count, int pid)
	{
		if (count <= 0 || modules[0] == 0)
		{
			return true;
		}
		StringBuilder stringBuilder = new StringBuilder(1024);
		if (Kernel32.ModulePath(hProc, modules[0], stringBuilder, stringBuilder.Capacity) == 0)
		{
			return true;
		}
		string? directoryName = Path.GetDirectoryName(stringBuilder.ToString());
		if (string.IsNullOrWhiteSpace(directoryName) || IsDirectoryAntiCheatSafe(directoryName))
		{
			return true;
		}
		Log($"[xinput] pid={pid} reject: anti-cheat directory {directoryName}");
		return false;
	}

	private static List<(string Name, string Path, nint Base)> CollectXInputModules(nint hProc, nint[] modules, int count, int pid, bool allowAntiCheat)
	{
		List<(string, string, nint)> list = new List<(string, string, nint)>();
		StringBuilder stringBuilder = new StringBuilder(260);
		StringBuilder stringBuilder2 = new StringBuilder(1024);
		for (int i = 0; i < count; i++)
		{
			nint num = modules[i];
			if (num == 0)
			{
				continue;
			}
			stringBuilder.Clear();
			if (Kernel32.ModuleName(hProc, num, stringBuilder, stringBuilder.Capacity) != 0)
			{
				string text = stringBuilder.ToString();
				if (!allowAntiCheat && IsAntiCheatModuleName(text))
				{
					Log($"[xinput] pid={pid} reject: anti-cheat module {text}");
					return new List<(string, string, nint)>();
				}
				if (XInputLibraries.Contains(text))
				{
					stringBuilder2.Clear();
					string item = ((Kernel32.ModulePath(hProc, num, stringBuilder2, stringBuilder2.Capacity) != 0) ? stringBuilder2.ToString() : text);
					list.Add((text, item, num));
				}
			}
		}
		return list;
	}

	private static string ResolveRvaSourcePath(string modulePath, string moduleName, bool wow64)
	{
		if (!wow64 || string.IsNullOrWhiteSpace(modulePath))
		{
			return modulePath;
		}
		string path = Path.Combine(Environment.SystemDirectory, moduleName);
		string text = Path.Combine(Path.GetDirectoryName(Environment.SystemDirectory) ?? "C:\\Windows", "SysWOW64", moduleName);
		if (!File.Exists(text))
		{
			return modulePath;
		}
		try
		{
			return string.Equals(Path.GetFullPath(modulePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) ? text : modulePath;
		}
		catch
		{
			return modulePath;
		}
	}

	private static bool InvokeRemoteEnable(nint hProc, string moduleName, nint remoteBase, nuint rva, string sourcePath, bool enabled, int pid)
	{
		nint num = remoteBase + (nint)rva;
		Log($"[xinput] pid={pid} {moduleName} src={sourcePath} base=0x{remoteBase:X} rva=0x{rva:X} addr=0x{num:X}");
		uint threadId;
		nint num2 = Kernel32.CreateRemoteThread(hProc, 0, 0u, num, enabled ? new IntPtr(1) : 0, 0u, out threadId);
		if (num2 == 0)
		{
			Log($"[xinput] pid={pid} {moduleName}: CreateRemoteThread failed (rc={Marshal.GetLastWin32Error()})");
			return false;
		}
		try
		{
			uint receipt = Kernel32.Wait(num2, 350u);
			_missingReceipt = RequiresConfirmation(_missingReceipt, receipt);
			return receipt == 0;
		}
		finally
		{
			Kernel32.Close(num2);
		}
	}
}
