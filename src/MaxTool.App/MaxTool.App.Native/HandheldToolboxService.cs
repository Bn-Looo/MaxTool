using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MaxTool.Core.Config;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed class HandheldToolboxService : IDisposable
{
	public struct NativeRect
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;

		public bool IsVisible
		{
			get
			{
				if (Right - Left > 0)
				{
					return Bottom - Top > 0;
				}
				return false;
			}
		}
	}

	[ComImport]
	[Guid("37C994E7-432B-4834-A2F7-DCE1F13B834B")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ITipInvocation
	{
		[PreserveSig]
		int Toggle(nint hwnd);
	}

	[ComImport]
	[Guid("5752238B-24F0-495A-82F1-2FD593056796")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IFrameworkInputPane
	{
		[PreserveSig]
		int Advise([MarshalAs(UnmanagedType.IUnknown)] object pWindow, [MarshalAs(UnmanagedType.IUnknown)] object pHandler, out uint pdwCookie);

		[PreserveSig]
		int AdviseWithHWND(nint hwnd, [MarshalAs(UnmanagedType.IUnknown)] object pHandler, out uint pdwCookie);

		[PreserveSig]
		int Unadvise(uint dwCookie);

		[PreserveSig]
		int Location(out NativeRect prcInputPaneScreenLocation);
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WLAN_INTERFACE_INFO
	{
		public Guid InterfaceGuid;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
		public string strInterfaceDescription;

		public int isState;
	}

	private struct WLAN_PHY_RADIO_STATE
	{
		public uint dwPhyIndex;

		public int dot11SoftwareRadioState;

		public int dot11HardwareRadioState;
	}

	private const uint ProcessSuspendResume = 2048u;

	public const string GpdKeyboardExePath = "C:\\Program Files\\GPD\\GPDKeyboard.exe";

	private readonly object _fridgeGate = new object();

	private readonly Dictionary<int, FrozenGameRecord> _fridge = new Dictionary<int, FrozenGameRecord>();

	private readonly string _fridgeArchivePath;

	private readonly string _sleepFrozenArchivePath;

	private FrozenGameRecord? _sleepFrozen;

	private long _sleepFrozenGeneration;

	private static readonly Guid ClsidUiHostNoLaunch = new Guid("4CE576FA-83DC-4F88-951C-9D0782B4E376");

	private static readonly Guid ClsidFrameworkInputPane = new Guid("D5120AA3-46BA-44C5-822D-CA8092C1FC72");

	private static readonly OskToggleStateGuard KeyboardGuard = new OskToggleStateGuard();

	private static readonly object InkStaLock = new object();

	private static readonly ConcurrentQueue<(Action Work, ManualResetEventSlim Done)> InkStaJobs = new ConcurrentQueue<(Action, ManualResetEventSlim)>();

	private static AutoResetEvent? _inkStaWaker;

	private static Thread? _inkStaThread;

	private static volatile bool _inkStaStopRequested;

	private static int _inkStaThreadId;

	private static IFrameworkInputPane? _inputPane;

	private static int _keyboardToggleGate;

	private const string AccessibilityRegPath = "Software\\Microsoft\\Windows NT\\CurrentVersion\\Accessibility";

	private const string AccessibilityTempRegPath = "Software\\Microsoft\\Windows NT\\CurrentVersion\\AccessibilityTemp";

	private const string OskRegPath = "Software\\Microsoft\\Osk";

	private static int _legacyOskGuardEpoch;

	private readonly object _wifiGate = new object();

	private DateTime _wifiStampUtc = DateTime.MinValue;

	private bool _wifiPresent;

	private bool _wifiOff;

	private bool _wifiSuspended;

	private const int WlanIntfOpcodeRadioState = 4;

	private const int Dot11RadioStateOn = 1;

	private const int Dot11RadioStateOff = 2;

	public static bool IsGpdXboxKeyboardAvailable => File.Exists(ResolveTabTipPath());

	public bool HasSleepFrozenGame
	{
		get
		{
			lock (_fridgeGate)
			{
				return _sleepFrozen != null;
			}
		}
	}

	[DllImport("ntdll.dll")]
	private static extern int NtSuspendProcess(nint processHandle);

	[DllImport("ntdll.dll")]
	private static extern int NtResumeProcess(nint processHandle);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(nint hObject);

	public HandheldToolboxService()
	{
		string path = MaxToolPaths.ResolveAppDataRoot();
		_fridgeArchivePath = Path.Combine(path, "frozen-games.json");
		_sleepFrozenArchivePath = Path.Combine(path, "sleep-frozen-game.json");
		LoadFridgeArchive();
		LoadAndRecoverSleepFrozen();
	}

	public FrozenGameRecord? GetSleepFrozenGame()
	{
		lock (_fridgeGate)
		{
			return _sleepFrozen;
		}
	}

	public SleepGameActionReceipt FreezeGameForSleep(int pid, string gameName, bool hasAntiCheat, bool catalogGame, string? expectedExe, long sleepGeneration = 0)
	{
		if (pid <= 0 || pid == Environment.ProcessId)
		{
			return new SleepGameActionReceipt("skipped-no-game", 0, string.Empty, "睡前未检测到运行中的游戏。");
		}
		if (!catalogGame || string.IsNullOrWhiteSpace(expectedExe))
		{
			return new SleepGameActionReceipt("skipped-unverified", pid, gameName, "不是游戏库中可核对的游戏主程序，未暂停。");
		}
		if (!SleepGamePausePolicy.MayPause(catalogGame, expectedExe, expectedExe, Path.GetFileNameWithoutExtension(expectedExe), null, browserRuntime: false))
		{
			return new SleepGameActionReceipt("skipped-nongame", pid, gameName, "浏览器、聊天、AI 等桌面应用不参与自动暂停。");
		}
		if (hasAntiCheat)
		{
			return new SleepGameActionReceipt("skipped-anticheat", pid, gameName, "检测到反作弊保护，已自动跳过暂停以防掉线或封禁。");
		}
		lock (_fridgeGate)
		{
			PruneExitedLocked();
			if (_fridge.ContainsKey(pid))
			{
				return new SleepGameActionReceipt("skipped-manual-fridge", pid, gameName, "该游戏已由你手动放入游戏冰箱，本次睡眠保持原样。");
			}
			FrozenGameRecord? sleepFrozen = _sleepFrozen;
			if (sleepFrozen != null && sleepFrozen.Pid == pid)
			{
				return new SleepGameActionReceipt("paused", pid, gameName, "睡前已自动暂停「" + gameName + "」。");
			}
			try
			{
				using Process process = Process.GetProcessById(pid);
				if (process.HasExited)
				{
					return new SleepGameActionReceipt("skipped-exited", pid, gameName, "游戏进程已退出。");
				}
				string processName = process.ProcessName;
				if (IsProtectedSystemProcess(processName))
				{
					return new SleepGameActionReceipt("skipped-protected", pid, gameName, "安全保护：跳过系统进程 " + processName + "。");
				}
				_ = process.SafeHandle;
				string? text = process.MainModule?.FileName;
				if (string.IsNullOrWhiteSpace(text))
				{
					return new SleepGameActionReceipt("skipped-unverified", pid, gameName, "无法核对游戏主程序，未暂停。");
				}
				FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(text);
				string productIdentity = $"{versionInfo.ProductName} {versionInfo.FileDescription} {versionInfo.OriginalFilename}";
				if (!SleepGamePausePolicy.MayPause(catalogGame, expectedExe, text, processName, productIdentity, SleepGamePausePolicy.HasBrowserRuntime(text)))
				{
					return new SleepGameActionReceipt("skipped-nongame", pid, gameName, "不是已核对的游戏主程序，浏览器、聊天、AI 及桌面应用不参与自动暂停。");
				}
				long ticks = process.StartTime.ToUniversalTime().Ticks;
				if (process.HasExited)
				{
					return new SleepGameActionReceipt("skipped-exited", pid, gameName, "游戏已退出，未暂停。");
				}
				_sleepFrozen = new FrozenGameRecord
				{
					Pid = pid,
					GameName = gameName,
					ProcessName = processName,
					FrozenAtUtc = DateTime.UtcNow,
					ProcessStartTicksUtc = ticks
				};
				_sleepFrozenGeneration = sleepGeneration;
				try
                {
                    PersistSleepFrozenLocked(required:true);
                    if (process.HasExited) throw new InvalidOperationException("游戏已退出");
                    SuspendProcessHandle(pid);
                }
                catch { _sleepFrozen = null; PersistSleepFrozenLocked(); throw; }
                return new SleepGameActionReceipt("paused", pid, gameName, "睡前已自动暂停「" + gameName + "」。");
			}
			catch (Exception ex)
			{
				return new SleepGameActionReceipt("pause-failed", pid, gameName, "睡前暂停失败：" + ex.Message);
			}
		}
	}

	public SleepGameActionReceipt ResumeGameAfterSleep(long? expectedWorkToken = null)
	{
		bool flag = false;
		FrozenGameRecord? sleepFrozen;
		string detail;
		lock (_fridgeGate)
		{
			sleepFrozen = _sleepFrozen;
			if (sleepFrozen == null)
			{
				return new SleepGameActionReceipt("none", 0, string.Empty, "本次睡眠未暂停游戏。");
			}
			if (expectedWorkToken.HasValue && _sleepFrozenGeneration != 0 && expectedWorkToken.Value != _sleepFrozenGeneration)
			{
				return new SleepGameActionReceipt("skipped-stale-generation", sleepFrozen.Pid, sleepFrozen.GameName, "检测到已进入新一轮睡眠代次，已跳过旧延迟恢复。");
			}
			try
			{
				using Process process = Process.GetProcessById(sleepFrozen.Pid);
				if (process.HasExited)
				{
					_sleepFrozen = null;
					PersistSleepFrozenLocked();
					detail = "「" + sleepFrozen.GameName + "」在睡眠期间已退出。";
					return new SleepGameActionReceipt("exited", sleepFrozen.Pid, sleepFrozen.GameName, detail);
				}
				long num = 0L;
				try
				{
					num = process.StartTime.ToUniversalTime().Ticks;
				}
				catch
				{
				}
				if (sleepFrozen.ProcessStartTicksUtc > 0 && num > 0 && num != sleepFrozen.ProcessStartTicksUtc)
				{
					_sleepFrozen = null;
					PersistSleepFrozenLocked();
					detail = "检测到进程 ID 已被新程序复用，已跳过恢复「" + sleepFrozen.GameName + "」。";
					return new SleepGameActionReceipt("skipped-reused-pid", sleepFrozen.Pid, sleepFrozen.GameName, detail);
				}
				flag = ResumeSingleProcessLocked(sleepFrozen.Pid, sleepFrozen.ProcessName);
				if (flag)
				{
					_sleepFrozen = null;
					PersistSleepFrozenLocked();
				}
				detail = (flag ? ("唤醒后已自动恢复「" + sleepFrozen.GameName + "」并切回前台。") : ("未能恢复「" + sleepFrozen.GameName + "」，已保留恢复记录供重试。"));
			}
			catch (Exception ex)
			{
				detail = "唤醒恢复失败：" + ex.Message;
			}
		}
		if (flag)
		{
			RestoreResumedGameWindowAsync(sleepFrozen.Pid);
		}
		return new SleepGameActionReceipt(flag ? "resumed" : "resume-failed", sleepFrozen.Pid, sleepFrozen.GameName, detail);
	}

	private void LoadAndRecoverSleepFrozen()
	{
		try
		{
			if (File.Exists(_sleepFrozenArchivePath))
			{
				FrozenGameRecord? frozenGameRecord = JsonSerializer.Deserialize<FrozenGameRecord>(File.ReadAllText(_sleepFrozenArchivePath));
				if (frozenGameRecord != null && frozenGameRecord.Pid > 0)
				{
					_sleepFrozen = frozenGameRecord;
					ResumeGameAfterSleep();
				}
				else
				{
					File.Delete(_sleepFrozenArchivePath);
				}
			}
		}
		catch
		{
		}
	}

	private void PersistSleepFrozenLocked(bool required=false)
	{
		try
		{
			if (_sleepFrozen == null)
			{
				if (File.Exists(_sleepFrozenArchivePath))
				{
					File.Delete(_sleepFrozenArchivePath);
				}
			}
			else
			{
				Directory.CreateDirectory(Path.GetDirectoryName(_sleepFrozenArchivePath) ?? throw new IOException("Missing path component."));
				WriteRecoveryRecord(_sleepFrozenArchivePath, JsonSerializer.Serialize(_sleepFrozen));
			}
		}
        catch when (!required) { }
    }

    private static void WriteRecoveryRecord(string destination,string json)
    {
        var temp = destination+"."+Guid.NewGuid().ToString("N")+".tmp";
        using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(json));
            stream.Flush(true);
        }
        try { File.Move(temp, destination, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public bool IsPidFrozen(int pid)
	{
		if (pid <= 0)
		{
			return false;
		}
		lock (_fridgeGate)
		{
			return _fridge.ContainsKey(pid);
		}
	}

	public IReadOnlyList<FrozenGameRecord> GetFrozenGames()
	{
		lock (_fridgeGate)
		{
			PruneExitedLocked();
			return _fridge.Values.ToList();
		}
	}

	public string ExecuteAction(string action, int targetPid = 0, string? targetGameName = null, bool hasAntiCheat = false, string preferredOskMode = "tabtip", bool fromUiClick = false, bool? forceCloseOsk = null, bool fromPhysicalChord = false)
	{
		switch ((action ?? string.Empty).Trim().ToLowerInvariant())
		{
		case "show_desktop":
			Win32Interop.SendWinChord(68);
			return "已切换显示桌面 (Win + D)";
		case "task_view":
			Win32Interop.SendWinChord(9);
			return "已打开多任务视图 (Win + Tab)";
		case "osk":
			return ToggleOnScreenKeyboard(preferredOskMode, fromUiClick, forceCloseOsk, fromPhysicalChord);
		case "screenshot":
			Process.Start(new ProcessStartInfo
			{
				FileName = "explorer.exe",
				Arguments = "ms-screenclip:",
				UseShellExecute = true
			});
			return "已启动系统区域截图工具";
		case "screenshot_silent":
			return CaptureFullScreenSilent();
		case "taskmgr":
			Process.Start(new ProcessStartInfo
			{
				FileName = "taskmgr.exe",
				UseShellExecute = true
			});
			return "已打开 Windows 任务管理器";
		case "kill_game":
			return TerminateGame(targetPid, targetGameName);
		case "toggle_fridge":
			return ToggleGameFridge(targetPid, targetGameName ?? "当前游戏", hasAntiCheat);
		case "resume_all_fridge":
		{
			int num = ResumeAllFrozenProcesses();
			if (num <= 0)
			{
				return "当前没有处于冻结状态的游戏进程";
			}
			return $"已从游戏冰箱解冻恢复 {num} 个进程";
		}
		case "toggle_offline_wifi":
			return ToggleOfflineWifi();
		default:
			throw new ArgumentException("未知快捷工具操作: " + action, "action");
		}
	}

	public static string CaptureFullScreenSilent()
	{
		try
		{
			Rectangle rectangle = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
			if (rectangle.Width <= 0 || rectangle.Height <= 0)
			{
				return "截图失败：未检测到有效主屏分辨率";
			}
			string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
			if (string.IsNullOrWhiteSpace(folderPath))
			{
				folderPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			}
			string text = Path.Combine(folderPath, "MaxTool 截图");
			Directory.CreateDirectory(text);
			string text2 = $"MaxTool-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png";
			string filename = Path.Combine(text, text2);
			using Bitmap bitmap = new Bitmap(rectangle.Width, rectangle.Height, PixelFormat.Format32bppArgb);
			using (Graphics graphics = Graphics.FromImage(bitmap))
			{
				graphics.CopyFromScreen(rectangle.Left, rectangle.Top, 0, 0, rectangle.Size, CopyPixelOperation.SourceCopy);
			}
			bitmap.Save(filename, ImageFormat.Png);
			return "已截图保存：" + text2;
		}
		catch (Exception ex)
		{
			return "截图失败：" + ex.Message;
		}
	}

	public string ToggleGameFridge(int pid, string gameName, bool hasAntiCheat)
	{
		int thawedPid = 0;
		string result;
		lock (_fridgeGate)
		{
			PruneExitedLocked();
			if (TryThawKnownLocked(pid, gameName, ref thawedPid, out string reply))
			{
				result = reply;
			}
			else if (_fridge.Count > 0 && (pid <= 0 || pid == Environment.ProcessId))
			{
				FrozenGameRecord frozenGameRecord = _fridge.Values.First();
				ThawLocked(frozenGameRecord);
				thawedPid = frozenGameRecord.Pid;
				result = "已解冻恢复「" + frozenGameRecord.GameName + "」继续运行";
			}
			else
			{
				result = FreezeNewLocked(pid, gameName, hasAntiCheat);
			}
		}
		if (thawedPid > 0)
		{
			RestoreResumedGameWindowAsync(thawedPid);
		}
		return result;
	}

	private bool TryThawKnownLocked(int pid, string gameName, ref int thawedPid, out string reply)
	{
		reply = string.Empty;
		if (pid <= 0)
		{
			return false;
		}
		if (_fridge.TryGetValue(pid, out FrozenGameRecord? value))
		{
			ThawLocked(value);
			thawedPid = pid;
			reply = "已解冻恢复「" + value.GameName + "」继续运行";
			return true;
		}
		if (!IsProcessEffectivelySuspended(pid))
		{
			return false;
		}
		FrozenGameRecord record = new FrozenGameRecord
		{
			Pid = pid,
			GameName = gameName,
			ProcessName = (TryGetProcessName(pid) ?? gameName)
		};
		ThawLocked(record);
		thawedPid = pid;
		reply = "已解冻恢复「" + gameName + "」继续运行";
		return true;
	}

	private void ThawLocked(FrozenGameRecord record)
	{
		if (!ResumeSingleProcessLocked(record.Pid, record.ProcessName, record.ProcessStartTicksUtc)) throw new InvalidOperationException("解冻未确认，请重试");
		_fridge.Remove(record.Pid);
		PersistFridgeLocked();
	}

	private string FreezeNewLocked(int pid, string gameName, bool hasAntiCheat)
	{
		if (pid <= 0 || pid == Environment.ProcessId)
		{
			throw new InvalidOperationException("当前未检测到可冻结的运行中游戏进程。");
		}
		if (hasAntiCheat)
		{
			throw new InvalidOperationException("检测到反作弊保护，已禁用「游戏冰箱」挂起进程以防掉线或封禁。");
		}
		using Process process = Process.GetProcessById(pid);
		string processName = process.ProcessName;
		if (IsProtectedSystemProcess(processName))
		{
			throw new InvalidOperationException("安全保护：拒绝冻结系统进程 " + processName + "。");
		}
		long processStartTicksUtc = 0L;
		try
		{
			processStartTicksUtc = process.StartTime.ToUniversalTime().Ticks;
		}
		catch
		{
		}
		if (processStartTicksUtc<=0) throw new InvalidOperationException("未确认游戏进程身份");
        _fridge[pid] = new FrozenGameRecord
		{
			Pid = pid,
			GameName = gameName,
			ProcessName = processName,
			FrozenAtUtc = DateTime.UtcNow,
			ProcessStartTicksUtc = processStartTicksUtc
		};
		try
        {
            PersistFridgeLocked(required:true);
            if (process.HasExited) throw new InvalidOperationException("游戏已退出");
            SuspendProcessHandle(pid);
        }
        catch { _fridge.Remove(pid); PersistFridgeLocked(); throw; }
        return "❄\ufe0f 已冻结挂起「" + gameName + "」（功耗降为 0，再次点击即可秒恢复）";
	}

	private static void SuspendProcessHandle(int pid)
	{
		nint num = OpenProcess(2048u, bInheritHandle: false, pid);
		if (num == 0)
		{
			throw new InvalidOperationException($"无法获取进程挂起句柄 (Win32={Marshal.GetLastWin32Error()})。");
		}
		try
		{
			int num2 = NtSuspendProcess(num);
			if (num2 < 0)
			{
				throw new InvalidOperationException($"挂起游戏进程失败 (NTSTATUS=0x{num2:X8})。");
			}
		}
		finally
		{
			CloseHandle(num);
		}
	}

	public int ResumeAllFrozenProcesses()
	{
		List<int> list = new List<int>();
		lock (_fridgeGate)
		{
			foreach (FrozenGameRecord item in _fridge.Values.ToList())
			{
				if (ResumeSingleProcessLocked(item.Pid, item.ProcessName, item.ProcessStartTicksUtc))
				{
					list.Add(item.Pid);
				}
			}
			foreach (var resumed in list) _fridge.Remove(resumed);
			PersistFridgeLocked();
		}
		if (HasSleepFrozenGame)
		{
			SleepGameActionReceipt sleepGameActionReceipt = ResumeGameAfterSleep();
			if (sleepGameActionReceipt.State == "resumed" && sleepGameActionReceipt.Pid > 0)
			{
				list.Add(sleepGameActionReceipt.Pid);
			}
		}
		foreach (int item2 in list)
		{
			RestoreResumedGameWindowAsync(item2);
		}
		return list.Count;
	}

	private static bool ResumeSingleProcessLocked(int pid, string expectedProcessName, long expectedTicks=0)
	{
		try
		{
			using Process process = Process.GetProcessById(pid);
			if (expectedTicks > 0 && process.StartTime.ToUniversalTime().Ticks != expectedTicks) return false;
            if (!string.IsNullOrWhiteSpace(expectedProcessName) && !string.Equals(process.ProcessName, expectedProcessName, StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			nint num = OpenProcess(2048u, bInheritHandle: false, pid);
			if (num == 0)
			{
				return false;
			}
			try
			{
				bool result = false;
				for (int i = 0; i < 8; i++)
				{
					if (NtResumeProcess(num) < 0)
					{
						break;
					}
					result = true;
					if (!IsProcessEffectivelySuspended(pid))
					{
						break;
					}
					Thread.Sleep(15);
				}
				return result && !IsProcessEffectivelySuspended(pid);
            }
            finally
            {
                CloseHandle(num);
			}
		}
		catch
		{
			return false;
		}
	}

	private static bool IsProcessEffectivelySuspended(int pid)
	{
		try
		{
			using Process process = Process.GetProcessById(pid);
			if (process.HasExited)
			{
				return false;
			}
			int num = 0;
			int num2 = 0;
			foreach (ProcessThread thread in process.Threads)
			{
				num++;
				try
				{
					if (thread.ThreadState == System.Diagnostics.ThreadState.Wait && thread.WaitReason == ThreadWaitReason.Suspended)
					{
						num2++;
					}
				}
				catch
				{
				}
			}
			return num > 0 && num2 == num;
		}
		catch
		{
			return false;
		}
	}

	private static string? TryGetProcessName(int pid)
	{
		try
		{
			using Process process = Process.GetProcessById(pid);
			return process.ProcessName;
		}
		catch
		{
			return null;
		}
	}

	private static void RestoreResumedGameWindowAsync(int pid)
	{
		Task.Run(async delegate
		{
			_ = 1;
			try
			{
				await Task.Delay(120).ConfigureAwait(continueOnCapturedContext: false);
				nint hwnd = Win32Interop.FindMainWindowForProcess(pid);
				if (hwnd != 0 && Win32Interop.NativeIsWindow(hwnd))
				{
					if (Win32Interop.NativeIsIconic(hwnd))
					{
						Win32Interop.NativeShowWindowAsync(hwnd, 9);
						await Task.Delay(80).ConfigureAwait(continueOnCapturedContext: false);
					}
					Win32Interop.NativeSetForegroundWindow(hwnd);
				}
			}
			catch
			{
			}
		});
	}

	private void LoadFridgeArchive()
	{
		lock (_fridgeGate)
		{
			try
			{
				if (!File.Exists(_fridgeArchivePath))
				{
					return;
				}
				List<FrozenGameRecord>? list = JsonSerializer.Deserialize<List<FrozenGameRecord>>(File.ReadAllText(_fridgeArchivePath));
				if (list == null)
				{
					return;
				}
				foreach (FrozenGameRecord item in list)
				{
					if (item.Pid <= 0 || string.IsNullOrWhiteSpace(item.ProcessName))
					{
						continue;
					}
					try
					{
						using Process process = Process.GetProcessById(item.Pid);
						if (!process.HasExited && string.Equals(process.ProcessName, item.ProcessName, StringComparison.OrdinalIgnoreCase))
						{
							if (item.ProcessStartTicksUtc <= 0)
							{
								goto IL_00fe;
							}
							long num = 0L;
							try
							{
								num = process.StartTime.ToUniversalTime().Ticks;
							}
							catch
							{
							}
							if (num <= 0 || Math.Abs(num - item.ProcessStartTicksUtc) <= TimeSpan.FromSeconds(5.0).Ticks)
							{
								goto IL_00fe;
							}
						}
						goto end_IL_007f;
						IL_00fe:
						if (IsProcessEffectivelySuspended(item.Pid))
						{
							_fridge[item.Pid] = item;
						}
						end_IL_007f:;
					}
					catch
					{
					}
				}
				PersistFridgeLocked();
			}
			catch
			{
			}
		}
	}

	private void PersistFridgeLocked(bool required=false)
	{
		try
		{
			string? directoryName = Path.GetDirectoryName(_fridgeArchivePath);
			if (!string.IsNullOrWhiteSpace(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			if (_fridge.Count == 0)
			{
				if (File.Exists(_fridgeArchivePath))
				{
					File.Delete(_fridgeArchivePath);
				}
			}
			else
			{
				WriteRecoveryRecord(_fridgeArchivePath, JsonSerializer.Serialize(_fridge.Values.ToList()));
			}
		}
        catch when (!required) { }
    }

    private void PruneExitedLocked()
	{
		bool flag = false;
		foreach (KeyValuePair<int, FrozenGameRecord> item in _fridge.ToList())
		{
			try
			{
				using Process process = Process.GetProcessById(item.Key);
				if (process.HasExited || !string.Equals(process.ProcessName, item.Value.ProcessName, StringComparison.OrdinalIgnoreCase))
				{
					_fridge.Remove(item.Key);
					flag = true;
				}
			}
            catch (ArgumentException) { _fridge.Remove(item.Key); flag=true; }
            catch { /* Unknown access is not proof of exit. */ }
		}
		if (flag)
		{
			PersistFridgeLocked();
		}
	}

	private string TerminateGame(int pid, string? gameName)
	{
		if (pid <= 0 || pid == Environment.ProcessId)
		{
			throw new InvalidOperationException("当前没有正在运行的受控游戏进程可结束。");
		}
		using Process process = Process.GetProcessById(pid);
		if (IsProtectedSystemProcess(process.ProcessName))
		{
			throw new InvalidOperationException("安全保护：拒绝强制结束系统进程 " + process.ProcessName + "。");
		}
		lock (_fridgeGate)
		{
			_fridge.Remove(pid);
		}
		process.Kill(entireProcessTree: false);
		return "已强制结束游戏进程「" + (gameName ?? process.ProcessName) + "」";
	}

	private static bool IsProtectedSystemProcess(string name)
	{
		if (!string.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase) && !string.Equals(name, "dwm", StringComparison.OrdinalIgnoreCase) && !string.Equals(name, "csrss", StringComparison.OrdinalIgnoreCase) && !string.Equals(name, "winlogon", StringComparison.OrdinalIgnoreCase) && !string.Equals(name, "svchost", StringComparison.OrdinalIgnoreCase) && !string.Equals(name, "MaxTool", StringComparison.OrdinalIgnoreCase))
		{
			return string.Equals(name, "MaxTool.App", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	public void Dispose()
	{
		ResumeAllFrozenProcesses();
		RestoreWifiAfterSession();
	}

	public static void AttachInputPaneWatcher(nint hwnd)
	{
		EnsureInkStaMonitor();
	}

	public static void DetachInputPaneWatcher()
	{
		Thread? inkStaThread;
		lock (InkStaLock)
		{
			inkStaThread = _inkStaThread;
			_inkStaStopRequested = true;
			try
			{
				_inkStaWaker?.Set();
			}
			catch
			{
			}
		}
		if (inkStaThread != null && inkStaThread.IsAlive && Environment.CurrentManagedThreadId != _inkStaThreadId)
		{
			try
			{
				inkStaThread.Join(300);
			}
			catch
			{
			}
		}
		lock (InkStaLock)
		{
			if (_inkStaThread == inkStaThread && inkStaThread != null && !inkStaThread.IsAlive)
			{
				_inkStaThread = null;
			}
		}
	}

	private static void EnsureInkStaMonitor()
	{
		if (!_inkStaStopRequested)
		{
			Thread? inkStaThread = _inkStaThread;
			if (inkStaThread != null && inkStaThread.IsAlive)
			{
				return;
			}
		}
		lock (InkStaLock)
		{
			Thread? inkStaThread2;
			if (!_inkStaStopRequested)
			{
				inkStaThread2 = _inkStaThread;
				if (inkStaThread2 != null && inkStaThread2.IsAlive)
				{
					return;
				}
			}
			inkStaThread2 = _inkStaThread;
			if (inkStaThread2 != null && inkStaThread2.IsAlive)
			{
				try
				{
					inkStaThread2.Join(300);
				}
				catch
				{
				}
			}
			_inkStaStopRequested = false;
			if (_inkStaWaker == null)
			{
				_inkStaWaker = new AutoResetEvent(initialState: false);
			}
			ManualResetEventSlim ready = new ManualResetEventSlim(initialState: false);
			Thread thread = new Thread((ThreadStart)delegate
			{
				InkStaMonitorLoop(ready);
			});
			thread.Name = "MaxTool.TabTipStaMonitor";
			thread.IsBackground = true;
			thread.SetApartmentState(ApartmentState.STA);
			_inkStaThread = thread;
			thread.Start();
			ready.Wait(500);
		}
	}

	private static void InkStaMonitorLoop(ManualResetEventSlim ready)
	{
		_inkStaThreadId = Environment.CurrentManagedThreadId;
		try
		{
			ready.Set();
		}
		catch
		{
		}
		try
		{
			while (!_inkStaStopRequested)
			{
				DrainInkStaJobs();
				SampleInputPaneOnSta();
				_inkStaWaker?.WaitOne(100);
				DrainInkStaJobs();
			}
		}
		finally
		{
			DrainInkStaJobs();
			ReleaseInputPane();
			_inkStaThreadId = 0;
		}
	}

	private static void DrainInkStaJobs()
	{
		(Action, ManualResetEventSlim) result;
		while (InkStaJobs.TryDequeue(out result))
		{
			try
			{
				result.Item1();
			}
			catch
			{
			}
			finally
			{
				try
				{
					result.Item2.Set();
				}
				catch
				{
				}
			}
		}
	}

	private static bool SampleInputPaneOnSta()
	{
		try
		{
			if (_inputPane == null)
			{
				Type? typeFromCLSID = Type.GetTypeFromCLSID(ClsidFrameworkInputPane, throwOnError: false);
				if ((object?)typeFromCLSID == null)
				{
					KeyboardGuard.RecordSample(isVisible: false, Environment.TickCount64);
					return false;
				}
				object? obj = Activator.CreateInstance(typeFromCLSID);
				if (!(obj is IFrameworkInputPane inputPane))
				{
					if (obj != null && Marshal.IsComObject(obj))
					{
						try
						{
							Marshal.FinalReleaseComObject(obj);
						}
						catch
						{
						}
					}
					KeyboardGuard.RecordSample(isVisible: false, Environment.TickCount64);
					return false;
				}
				_inputPane = inputPane;
			}
			if (_inputPane.Location(out var prcInputPaneScreenLocation) < 0)
			{
				ReleaseInputPane();
				KeyboardGuard.RecordSample(isVisible: false, Environment.TickCount64);
				return false;
			}
			bool isVisible = prcInputPaneScreenLocation.IsVisible;
			KeyboardGuard.RecordSample(isVisible, Environment.TickCount64);
			return isVisible;
		}
		catch
		{
			ReleaseInputPane();
			KeyboardGuard.RecordSample(isVisible: false, Environment.TickCount64);
			return false;
		}
	}

	private static void ReleaseInputPane()
	{
		IFrameworkInputPane? inputPane = _inputPane;
		_inputPane = null;
		if (inputPane != null && Marshal.IsComObject(inputPane))
		{
			try
			{
				Marshal.FinalReleaseComObject(inputPane);
			}
			catch
			{
			}
		}
	}

	public static bool QueryTabTipVisible()
	{
		EnsureInkStaMonitor();
		bool visible = false;
		RunOnInkSta(delegate
		{
			visible = SampleInputPaneOnSta();
		});
		return visible;
	}

	public static bool ShouldCloseFromHookSnapshotFast()
	{
		return KeyboardGuard.ShouldCloseFromSnapshot(Environment.TickCount64);
	}

	public static bool ShouldCloseFromHookSnapshot()
	{
		EnsureInkStaMonitor();
		if (KeyboardGuard.ShouldCloseFromSnapshot(Environment.TickCount64))
		{
			return true;
		}
		return LegacyOskWindowVisible();
	}

	public static bool ShouldCloseOnUiClick()
	{
		EnsureInkStaMonitor();
		if (KeyboardGuard.ShouldCloseWithLiveQuery(QueryTabTipVisible(), Environment.TickCount64))
		{
			return true;
		}
		return LegacyOskWindowVisible();
	}

	private static bool LegacyOskWindowVisible()
	{
		nint num = Win32Interop.NativeFindWindowW("OSKMainClass", null);
		if (num != 0)
		{
			return Win32Interop.NativeIsWindowVisible(num);
		}
		return false;
	}

	public static string ToggleOnScreenKeyboard(string preferredMode = "tabtip", bool fromUiClick = false, bool? forceClose = null, bool fromPhysicalChord = false)
	{
		EnsureInkStaMonitor();
		if (Interlocked.CompareExchange(ref _keyboardToggleGate, 1, 0) != 0)
		{
			return "屏幕键盘切换中";
		}
		try
		{
			if (string.Equals((preferredMode ?? "tabtip").Trim().ToLowerInvariant(), "osk", StringComparison.Ordinal))
			{
				return ToggleLegacyKeyboard();
			}
			TryDismissLegacyOsk();
			if (forceClose ?? (fromUiClick ? ShouldCloseOnUiClick() : KeyboardGuard.ShouldCloseWithLiveQuery(QueryTabTipVisible(), Environment.TickCount64, 350)))
			{
				CloseTabTipWithFallbacks(fromPhysicalChord, fromUiClick);
				return "已收起屏幕键盘";
			}
			OpenTabTipWithFallbacks();
			return "已呼出屏幕键盘";
		}
		finally
		{
			Thread.Sleep(80);
			Interlocked.Exchange(ref _keyboardToggleGate, 0);
		}
	}

	private static string ToggleLegacyKeyboard()
	{
		nint num = Win32Interop.NativeFindWindowW("OSKMainClass", null);
		if (num != 0 && Win32Interop.NativeIsWindowVisible(num))
		{
			Win32Interop.NativePostMessageW(num, 274u, 61536, 0);
			Win32Interop.NativePostMessageW(num, 16u, 0, 0);
			return "已收起传统屏幕键盘";
		}
		Process.Start(new ProcessStartInfo
		{
			FileName = "osk.exe",
			UseShellExecute = true
		});
		return "已启动传统 Windows 屏幕键盘 (osk.exe)";
	}

	private static void CloseTabTipWithFallbacks(bool fromPhysicalChord, bool fromUiClick)
	{
		KeyboardGuard.BeginIntentionalClose(Environment.TickCount64);
		try
		{
			if ((fromPhysicalChord || fromUiClick) && QueryTabTipVisible())
			{
				AwaitKeyboardVisibility(expectedVisible: false, fromPhysicalChord ? 320 : 220);
			}
			if (!QueryTabTipVisible())
			{
				return;
			}
			Win32Interop.SendStandaloneCtrlTap();
			if (!AwaitKeyboardVisibility(expectedVisible: false, 650))
			{
				ToggleViaTipInvocation();
				if (!AwaitKeyboardVisibility(expectedVisible: false, 500))
				{
					TryCloseWindowByClass("IPTip_Main_Window");
				}
			}
		}
		finally
		{
			TryDismissLegacyOsk();
			KeyboardGuard.CompleteIntentionalClose(Environment.TickCount64);
		}
	}

	private static void OpenTabTipWithFallbacks()
	{
		KeyboardGuard.BeginIntentionalOpen();
		StartTabTipIfNeeded();
		ToggleViaTipInvocation();
		if (!AwaitKeyboardVisibility(expectedVisible: true, 420))
		{
			string text = ResolveTabTipPath();
			if (File.Exists(text))
			{
				try
				{
					Process.Start(new ProcessStartInfo
					{
						FileName = text,
						UseShellExecute = true
					});
					AwaitKeyboardVisibility(expectedVisible: true, 350);
				}
				catch
				{
				}
			}
		}
		TryDismissLegacyOsk();
		QueryTabTipVisible();
	}

	private static bool AwaitKeyboardVisibility(bool expectedVisible, int timeoutMs)
	{
		for (int i = 0; i < timeoutMs; i += 35)
		{
			if (QueryTabTipVisible() == expectedVisible)
			{
				return true;
			}
			Thread.Sleep(35);
		}
		return QueryTabTipVisible() == expectedVisible;
	}

	private static string ResolveTabTipPath()
	{
		string? text = Environment.GetEnvironmentVariable("CommonProgramW6432");
		if (string.IsNullOrWhiteSpace(text))
		{
			text = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
		}
		return Path.Combine(text, "microsoft shared\\ink\\TabTip.exe");
	}

	public static string LaunchTouchKeyboard()
	{
		return ToggleOnScreenKeyboard();
	}

	private static void StartTabTipIfNeeded()
	{
		try
		{
			if (Process.GetProcessesByName("TabTip").Length == 0)
			{
				string text = ResolveTabTipPath();
				if (File.Exists(text))
				{
					Process.Start(new ProcessStartInfo
					{
						FileName = text,
						UseShellExecute = true
					});
					Thread.Sleep(250);
				}
			}
		}
		catch
		{
		}
	}

	private static bool ToggleViaTipInvocation()
	{
		bool invoked = false;
		RunOnInkSta(delegate
		{
			object? obj = null;
			try
			{
				Type? typeFromCLSID = Type.GetTypeFromCLSID(ClsidUiHostNoLaunch, throwOnError: false);
				if ((object?)typeFromCLSID != null)
				{
					obj = Activator.CreateInstance(typeFromCLSID);
					if (obj is ITipInvocation tipInvocation)
					{
						invoked = tipInvocation.Toggle(Win32Interop.NativeGetDesktopWindow()) >= 0;
					}
				}
			}
			catch
			{
				invoked = false;
			}
			finally
			{
				if (obj != null && Marshal.IsComObject(obj))
				{
					try
					{
						Marshal.FinalReleaseComObject(obj);
					}
					catch
					{
					}
				}
			}
		});
		return invoked;
	}

	private static void RunOnInkSta(Action action, int timeoutMs = 1500)
	{
		if (Environment.CurrentManagedThreadId == _inkStaThreadId)
		{
			action();
			return;
		}
		EnsureInkStaMonitor();
		if (!_inkStaStopRequested)
		{
			Thread? inkStaThread = _inkStaThread;
			if (inkStaThread != null && inkStaThread.IsAlive)
			{
				using (ManualResetEventSlim manualResetEventSlim = new ManualResetEventSlim(initialState: false))
				{
					InkStaJobs.Enqueue((action, manualResetEventSlim));
					try
					{
						_inkStaWaker?.Set();
					}
					catch
					{
					}
					manualResetEventSlim.Wait(timeoutMs);
					return;
				}
			}
		}
		RunStaFallback(action, timeoutMs);
	}

	private static void RunStaFallback(Action action, int timeoutMs)
	{
		Action action2 = action;
		if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
		{
			action2();
			return;
		}
		ManualResetEventSlim done = new ManualResetEventSlim(initialState: false);
		try
		{
			Thread thread = new Thread((ThreadStart)delegate
			{
				try
				{
					action2();
				}
				finally
				{
					try
					{
						done.Set();
					}
					catch
					{
					}
				}
			});
			thread.IsBackground = true;
			thread.SetApartmentState(ApartmentState.STA);
			thread.Start();
			done.Wait(timeoutMs);
		}
		finally
		{
			if (done != null)
			{
				((IDisposable)done).Dispose();
			}
		}
	}

	public static bool IsLegacyOskProcessRunning()
	{
		try
		{
			Process[] processesByName = Process.GetProcessesByName("osk");
			bool result = processesByName.Length != 0;
			Process[] array = processesByName;
			foreach (Process process in array)
			{
				try
				{
					process.Dispose();
				}
				catch
				{
				}
			}
			return result;
		}
		catch
		{
			return false;
		}
	}

	public static bool ClearLegacyOskPersistenceState()
	{
		bool result = false;
		try
		{
			using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows NT\\CurrentVersion\\Accessibility", writable: true);
			if (registryKey?.GetValue("Configuration") is string rawConfig)
			{
				bool changed;
				string value = AccessibilityOskStateCleaner.RemoveOskFromConfiguration(rawConfig, out changed);
				if (changed)
				{
					registryKey.SetValue("Configuration", value, RegistryValueKind.String);
					result = true;
				}
			}
		}
		catch
		{
		}
		try
		{
			using RegistryKey? registryKey2 = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows NT\\CurrentVersion\\AccessibilityTemp", writable: true);
			if (registryKey2 != null && TryGetDword(registryKey2, "osk", out var value2) && value2 != 0)
			{
				registryKey2.SetValue("osk", 0, RegistryValueKind.DWord);
				result = true;
			}
		}
		catch
		{
		}
		try
		{
			using RegistryKey? registryKey3 = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Osk", writable: true);
			if (registryKey3 != null && TryGetDword(registryKey3, "RunningState", out var value3) && value3 != 0)
			{
				registryKey3.SetValue("RunningState", 0, RegistryValueKind.DWord);
				result = true;
			}
		}
		catch
		{
		}
		return result;
	}

	private static bool TryGetDword(RegistryKey key, string name, out int value)
	{
		value = 0;
		object? value2 = key.GetValue(name);
		if (!(value2 is int num))
		{
			if (value2 is long num2)
			{
				value = (int)num2;
				return true;
			}
			return false;
		}
		value = num;
		return true;
	}

	public static Task SuppressLegacyOskAcrossSleepWakeAsync(bool shouldSuppress)
	{
		if (!shouldSuppress)
		{
			return Task.CompletedTask;
		}
		int epoch = Interlocked.Increment(ref _legacyOskGuardEpoch);
		ClearLegacyOskPersistenceState();
		TryDismissLegacyOsk();
		return Task.Run(async delegate
		{
			int[] array = new int[3] { 300, 500, 800 };
			int[] array2 = array;
			foreach (int millisecondsDelay in array2)
			{
				try
				{
					await Task.Delay(millisecondsDelay).ConfigureAwait(continueOnCapturedContext: false);
				}
				catch
				{
					break;
				}
				if (Volatile.Read(ref _legacyOskGuardEpoch) != epoch)
				{
					break;
				}
				if (IsLegacyOskProcessRunning())
				{
					TryDismissLegacyOsk();
					ClearLegacyOskPersistenceState();
				}
			}
		});
	}

	public static bool TryDismissLegacyOsk()
	{
		bool result = TryCloseWindowByClass("OSKMainClass");
		try
		{
			Process[] processesByName = Process.GetProcessesByName("osk");
			foreach (Process process in processesByName)
			{
				using (process)
				{
					try
					{
						if (!process.HasExited)
						{
							process.Kill(entireProcessTree: false);
							result = true;
						}
					}
					catch
					{
					}
				}
			}
		}
		catch
		{
		}
		if (ClearLegacyOskPersistenceState())
		{
			result = true;
		}
		return result;
	}

	private static bool TryCloseWindowByClass(string className)
	{
		try
		{
			nint num = Win32Interop.NativeFindWindowW(className, null);
			if (num != 0)
			{
				Win32Interop.NativePostMessageW(num, 274u, 61536, 0);
				return Win32Interop.NativePostMessageW(num, 16u, 0, 0);
			}
		}
		catch
		{
		}
		return false;
	}

	public (bool Supported, bool IsRadioOff) GetWifiRadioStatus(bool forceRefresh = false, bool allowHardwareQuery = true)
	{
		lock (_wifiGate)
		{
			bool flag = _wifiStampUtc != DateTime.MinValue;
			if (!forceRefresh && !allowHardwareQuery && flag)
			{
				return (Supported: _wifiPresent, IsRadioOff: _wifiOff);
			}
			if (!forceRefresh && DateTime.UtcNow - _wifiStampUtc < TimeSpan.FromSeconds(30.0))
			{
				return (Supported: _wifiPresent, IsRadioOff: _wifiOff);
			}
			ReadRadioDevices(out var found, out var anyOn);
			_wifiPresent = found;
			_wifiOff = found && !anyOn;
			_wifiStampUtc = DateTime.UtcNow;
			if (!_wifiOff)
			{
				_wifiSuspended = false;
			}
			return (Supported: _wifiPresent, IsRadioOff: _wifiOff);
		}
	}

	private static void ReadRadioDevices(out bool found, out bool anyOn)
	{
		found = false;
		anyOn = false;
		try
		{
			if (WlanOpenHandle(2u, 0, out var _, out var phClientHandle) != 0 || phClientHandle == 0)
			{
				return;
			}
			try
			{
				if (WlanEnumInterfaces(phClientHandle, 0, out var ppInterfaceList) != 0 || ppInterfaceList == 0)
				{
					return;
				}
				try
				{
					int num = Marshal.ReadInt32(ppInterfaceList, 0);
					int num2 = Marshal.SizeOf<WLAN_INTERFACE_INFO>();
					for (int i = 0; i < num; i++)
					{
						Guid pInterfaceGuid = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(ppInterfaceList + 8 + i * num2).InterfaceGuid;
						if (WlanQueryInterface(phClientHandle, ref pInterfaceGuid, 4, 0, out var pdwDataSize, out var ppData, out var _) != 0 || ppData == 0)
						{
							continue;
						}
						try
						{
							if (pdwDataSize < 16)
							{
								continue;
							}
							int num3 = Math.Clamp(Marshal.ReadInt32(ppData, 0), 1, 16);
							found = true;
							for (int j = 0; j < num3; j++)
							{
								if (Marshal.ReadInt32(ppData, 4 + j * 12 + 4) == 1)
								{
									anyOn = true;
								}
							}
						}
						finally
						{
							WlanFreeMemory(ppData);
						}
					}
				}
				finally
				{
					WlanFreeMemory(ppInterfaceList);
				}
			}
			finally
			{
				WlanCloseHandle(phClientHandle, 0);
			}
		}
		catch
		{
		}
	}

	public string ToggleOfflineWifi(bool? targetRadioOff = null)
	{
		var (flag, flag2) = GetWifiRadioStatus(forceRefresh: true);
		if (!flag)
		{
			throw new InvalidOperationException("未检测到受控的内置 Wi-Fi 无线网卡，或 WLAN AutoConfig 服务未运行。");
		}
		bool flag3 = targetRadioOff ?? (!flag2);
		ApplyWifiRadio(flag3);
		lock (_wifiGate)
		{
			_wifiOff = flag3;
			_wifiStampUtc = DateTime.UtcNow;
			_wifiSuspended = flag3;
		}
		if (!flag3)
		{
			return "已重新唤醒 Wi-Fi 无线网络";
		}
		return "已挂起 Wi-Fi 射频（单机离线省电生效，蓝牙手柄/耳机保持正常连接）";
	}

	private static void ApplyWifiRadio(bool turnOff)
	{
		uint pdwNegotiatedVersion;
		nint phClientHandle;
		uint num = WlanOpenHandle(2u, 0, out pdwNegotiatedVersion, out phClientHandle);
		if (num != 0 || phClientHandle == 0)
		{
			throw new InvalidOperationException($"打开 WLAN 控制器失败 (错误码 {num})。");
		}
		try
		{
			nint ppInterfaceList;
			uint num2 = WlanEnumInterfaces(phClientHandle, 0, out ppInterfaceList);
			if (num2 != 0 || ppInterfaceList == 0)
			{
				throw new InvalidOperationException($"枚举 Wi-Fi 接口失败 (错误码 {num2})。");
			}
			try
			{
				int num3 = Marshal.ReadInt32(ppInterfaceList, 0);
				if (num3 <= 0)
				{
					throw new InvalidOperationException("当前未发现可用的 Wi-Fi 无线接口。");
				}
				bool flag = false;
				uint value = 0u;
				int num4 = Marshal.SizeOf<WLAN_INTERFACE_INFO>();
				for (int i = 0; i < num3; i++)
				{
					Guid pInterfaceGuid = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(ppInterfaceList + 8 + i * num4).InterfaceGuid;
					int num5 = 1;
					if (WlanQueryInterface(phClientHandle, ref pInterfaceGuid, 4, 0, out var pdwDataSize, out var ppData, out var _) == 0 && ppData != 0)
					{
						try
						{
							if (pdwDataSize >= 16)
							{
								num5 = Math.Clamp(Marshal.ReadInt32(ppData, 0), 1, 16);
							}
						}
						finally
						{
							WlanFreeMemory(ppData);
						}
					}
					for (uint num6 = 0u; num6 < (uint)num5; num6++)
					{
						WLAN_PHY_RADIO_STATE wLAN_PHY_RADIO_STATE = default(WLAN_PHY_RADIO_STATE);
						wLAN_PHY_RADIO_STATE.dwPhyIndex = num6;
						wLAN_PHY_RADIO_STATE.dot11SoftwareRadioState = ((!turnOff) ? 1 : 2);
						wLAN_PHY_RADIO_STATE.dot11HardwareRadioState = 1;
						WLAN_PHY_RADIO_STATE pData = wLAN_PHY_RADIO_STATE;
						uint num7 = WlanSetInterface(phClientHandle, ref pInterfaceGuid, 4, (uint)Marshal.SizeOf<WLAN_PHY_RADIO_STATE>(), ref pData, 0);
						if (num7 == 0)
						{
							flag = true;
						}
						else
						{
							value = num7;
						}
					}
				}
				if (!flag)
				{
					throw new InvalidOperationException($"切换 Wi-Fi 射频状态失败 (Win32={value})。");
				}
			}
			finally
			{
				WlanFreeMemory(ppInterfaceList);
			}
		}
		finally
		{
			WlanCloseHandle(phClientHandle, 0);
		}
	}

	private void RestoreWifiAfterSession()
	{
		bool wifiSuspended;
		lock (_wifiGate)
		{
			wifiSuspended = _wifiSuspended;
			_wifiSuspended = false;
		}
		if (!wifiSuspended)
		{
			return;
		}
		try
		{
			ApplyWifiRadio(turnOff: false);
		}
		catch
		{
		}
	}

	[DllImport("wlanapi.dll")]
	private static extern uint WlanOpenHandle(uint dwClientVersion, nint pReserved, out uint pdwNegotiatedVersion, out nint phClientHandle);

	[DllImport("wlanapi.dll")]
	private static extern uint WlanCloseHandle(nint hClientHandle, nint pReserved);

	[DllImport("wlanapi.dll")]
	private static extern uint WlanEnumInterfaces(nint hClientHandle, nint pReserved, out nint ppInterfaceList);

	[DllImport("wlanapi.dll")]
	private static extern uint WlanQueryInterface(nint hClientHandle, ref Guid pInterfaceGuid, int OpCode, nint pReserved, out uint pdwDataSize, out nint ppData, out int pWlanOpcodeValueType);

	[DllImport("wlanapi.dll")]
	private static extern uint WlanSetInterface(nint hClientHandle, ref Guid pInterfaceGuid, int OpCode, uint dwDataSize, ref WLAN_PHY_RADIO_STATE pData, nint pReserved);

	[DllImport("wlanapi.dll")]
	private static extern void WlanFreeMemory(nint pMemory);
}
