using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MaxTool.App.Native;

internal sealed class DesktopPreferences : IWindowsPreferenceHost
{
	private struct AnimationInfo
	{
		public uint Size;

		public int Enabled;
	}

	private static readonly WindowsOptimizePower.Coordinator Power = new WindowsOptimizePower.Coordinator(new WindowsOptimizePower.NativeApi(Active, FriendlyName));

	private const uint PersistAndBroadcast = 3u;

	private static readonly uint AnimationBytes = (uint)Marshal.SizeOf<AnimationInfo>();

	public PreferenceDesktop Desktop()
	{
		if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393) || !Environment.UserInteractive || SynchronizationContext.Current != null)
		{
			throw new InvalidOperationException("需要 Windows 交互桌面和后台线程。");
		}
		using WindowsIdentity? windowsIdentity = WindowsIdentity.GetCurrent(ifImpersonating: true);
		using WindowsIdentity windowsIdentity2 = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
		if (windowsIdentity != null || windowsIdentity2.User == null || windowsIdentity2.IsSystem || windowsIdentity2.IsAnonymous)
		{
			throw new InvalidOperationException("无法核对当前 Windows 账户。");
		}
		nint shellWindow = GetShellWindow();
		if (shellWindow == 0 || GetWindowThreadProcessId(shellWindow, out var pid) == 0 || pid == 0)
		{
			throw new InvalidOperationException("未检测到当前桌面。");
		}
		using Process process = Process.GetCurrentProcess();
		using Process process2 = Process.GetProcessById(checked((int)pid));
		using SafeProcessHandle safeProcessHandle = OpenProcess(4096u, inherit: false, pid);
		if (process.SessionId <= 0 || process2.SessionId != process.SessionId || safeProcessHandle.IsInvalid || !OpenProcessToken(safeProcessHandle, 8u, out SafeAccessTokenHandle token))
		{
			throw new InvalidOperationException("无法核对桌面会话。");
		}
		using (token)
		{
			using WindowsIdentity windowsIdentity3 = new WindowsIdentity(token.DangerousGetHandle());
			if (windowsIdentity3.User == null || !windowsIdentity3.User.Equals(windowsIdentity2.User) || GetShellWindow() != shellWindow || process2.HasExited)
			{
				throw new InvalidOperationException("当前进程与桌面账户不一致。");
			}
		}
		return new PreferenceDesktop(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(windowsIdentity2.User.Value))), process.SessionId, pid, process2.StartTime.ToUniversalTime().Ticks);
	}

	public bool PageAvailable(string id)
	{
		return WindowsOptimizeCatalog.DestinationExistsOnVersion(id);
	}

	public void OpenPage(string id)
	{
		Desktop();
		if (!PageAvailable(id))
		{
			throw new InvalidOperationException();
		}
		using (Process.Start(NavigationCommand(id)))
		{
		}
	}

	internal static ProcessStartInfo NavigationCommand(string id)
	{
		if (!WindowsOptimizeCatalog.Links.TryGetValue(id, out string? value))
		{
			throw new InvalidOperationException();
		}
		if (value.StartsWith("ms-settings:", StringComparison.Ordinal))
		{
			return new ProcessStartInfo(value)
			{
				UseShellExecute = true
			};
		}
		if (!value.StartsWith("control:", StringComparison.Ordinal))
		{
			throw new InvalidOperationException();
		}
		string text = value;
		int length = "control:".Length;
		string[] array = text.Substring(length, text.Length - length).Split('/');
		length = array.Length;
		if (length < 1 || length > 2 || false || array.Any((string p) => p.Length == 0 || p.Any((char c) => !char.IsAsciiLetterOrDigit(c) && c != '.')))
		{
			throw new InvalidOperationException();
		}
		ProcessStartInfo processStartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "control.exe"))
		{
			UseShellExecute = false,
			CreateNoWindow = true
		};
		processStartInfo.ArgumentList.Add("/name");
		processStartInfo.ArgumentList.Add(array[0]);
		if (array.Length == 2)
		{
			processStartInfo.ArgumentList.Add("/page");
			processStartInfo.ArgumentList.Add(array[1]);
		}
		return processStartInfo;
	}

	public PreferenceReading Read(WindowsOptimizeCatalog.Setting setting)
	{
		WindowsOptimizeCatalog.Setting setting2 = setting;
		switch (setting2.Kind)
		{
		case WindowsOptimizeCatalog.Argument.Plan:
			return Plans();
		case WindowsOptimizeCatalog.Argument.SchemeValue:
			return Power.Read(setting2);
		case WindowsOptimizeCatalog.Argument.MouseAccel:
			return SystemAware(() => WindowsOptimizeDesktopOptions.ReadMouse(setting2));
		case WindowsOptimizeCatalog.Argument.Locale:
			return WindowsOptimizeDesktopOptions.ReadLocale(setting2);
		case WindowsOptimizeCatalog.Argument.Taskbar:
			return WindowsOptimizeDesktopOptions.ReadTaskbar(Desktop());
		case WindowsOptimizeCatalog.Argument.WallpaperFit:
		case WindowsOptimizeCatalog.Argument.SlideInterval:
		case WindowsOptimizeCatalog.Argument.SlideShuffle:
			return WindowsOptimizeWallpaper.Use((WindowsOptimizeWallpaper.IWallpaperOptions api) => WindowsOptimizeWallpaper.Inspect(setting2, api));
		case WindowsOptimizeCatalog.Argument.AccessKey:
			return SystemAware(() => WindowsOptimizeAccessKeys.Read(setting2));
		case WindowsOptimizeCatalog.Argument.ShellView:
			return WindowsOptimizeShellState.Read(setting2);
		case WindowsOptimizeCatalog.Argument.UserAppearance:
			return WindowsOptimizeUserAppearance.Read(setting2);
		case WindowsOptimizeCatalog.Argument.MachineProfile:
			return WindowsOptimizeMachineProfile.Read(setting2);
		case WindowsOptimizeCatalog.Argument.ScheduledTask:
			return WindowsOptimizeScheduledTasks.Read(setting2);
		case WindowsOptimizeCatalog.Argument.GameTuning:
			return WindowsOptimizeGameTuning.Read(setting2);
		default:
			return SystemAware(delegate
			{
				string? text = Guard(setting2);
				return new PreferenceReading(WindowsOptimizeCatalog.Number((setting2.Kind == WindowsOptimizeCatalog.Argument.Animation) ? GetAnimation() : Scalar(setting2.Get)), setting2.Choices, text ?? Guard(setting2));
			});
		}
	}

	public bool StagePower(WindowsOptimizeCatalog.Setting setting, string expected, string value, PreferenceDesktop desktop)
	{
		if (setting.Kind == WindowsOptimizeCatalog.Argument.SchemeValue && WindowsOptimizeCatalog.ById.TryGetValue(setting.Id, out WindowsOptimizeCatalog.Setting? value2) && (object)setting == value2 && Desktop() == desktop)
		{
			return Power.Stage(setting, expected, value);
		}
		return false;
	}

	public bool PublishPowerPair(WindowsOptimizeCatalog.Setting ac, WindowsOptimizeCatalog.Setting dc, string acValue, string dcValue, PreferenceDesktop desktop)
	{
		if (WindowsOptimizeCatalog.ById.TryGetValue(ac.Id, out WindowsOptimizeCatalog.Setting? value) && (object)ac == value && WindowsOptimizeCatalog.ById.TryGetValue(dc.Id, out WindowsOptimizeCatalog.Setting? value2) && (object)dc == value2 && Desktop() == desktop)
		{
			return Power.PublishPair(ac, dc, acValue, dcValue);
		}
		return false;
	}

	private static string? Guard(WindowsOptimizeCatalog.Setting setting)
	{
		if (setting.Motion && Scalar(4158u) != 1)
		{
			return "Windows 动效未开启或刚刚变化，请先检查系统视觉效果。";
		}
		if (setting.RequiredFlag != 0 && Scalar(setting.RequiredFlag) != 1)
		{
			return "请先开启对应的菜单或提示框动画，再选择过渡方式。";
		}
		return null;
	}

	public bool Request(WindowsOptimizeCatalog.Setting setting, string expected, string value, PreferenceDesktop desktop)
	{
		WindowsOptimizeCatalog.Setting setting2 = setting;
		string expected2 = expected;
		string value2 = value;
		if (!WindowsOptimizeCatalog.ById.TryGetValue(setting2.Id, out WindowsOptimizeCatalog.Setting? value3) || (object)value3 != setting2 || !setting2.Accepts(expected2, original: true) || !setting2.Accepts(value2, original: true) || !setting2.SameScope(expected2, value2) || Desktop() != desktop)
		{
			return false;
		}
		switch (setting2.Kind)
		{
		case WindowsOptimizeCatalog.Argument.Plan:
		{
			if (WindowsOptimizeCatalog.IsOverlayValue(value2, out var id))
			{
				if (!WindowsOptimizeCatalog.IsOverlayValue(expected2, out var id2))
				{
					return false;
				}
				if (PowerGetEffectiveOverlayScheme(out var scheme) != 0 || scheme != id2)
				{
					return false;
				}
				return PowerSetActiveOverlayScheme(id) == 0;
			}
			if (WindowsOptimizeCatalog.IsOverlayValue(expected2, out var _))
			{
				return false;
			}
			Guid guid = Guid.ParseExact(value2, "D");
			if (Active().ToString("D") != expected2)
			{
				return false;
			}
			return PowerSetActiveScheme(0, ref guid) == 0;
		}
		case WindowsOptimizeCatalog.Argument.SchemeValue:
			return Power.Request(setting2, expected2, value2);
		case WindowsOptimizeCatalog.Argument.MouseAccel:
			return SystemAware(() => WindowsOptimizeDesktopOptions.RequestMouse(setting2, expected2, value2));
		case WindowsOptimizeCatalog.Argument.Locale:
			return WindowsOptimizeDesktopOptions.RequestLocale(setting2, expected2, value2);
		case WindowsOptimizeCatalog.Argument.Taskbar:
			return WindowsOptimizeDesktopOptions.RequestTaskbar(desktop, expected2, value2);
		case WindowsOptimizeCatalog.Argument.WallpaperFit:
		case WindowsOptimizeCatalog.Argument.SlideInterval:
		case WindowsOptimizeCatalog.Argument.SlideShuffle:
			return WindowsOptimizeWallpaper.Use((WindowsOptimizeWallpaper.IWallpaperOptions api) => WindowsOptimizeWallpaper.Apply(setting2, expected2, value2, api));
		case WindowsOptimizeCatalog.Argument.AccessKey:
			return SystemAware(() => WindowsOptimizeAccessKeys.Request(setting2, expected2, value2));
		case WindowsOptimizeCatalog.Argument.ShellView:
			return WindowsOptimizeShellState.Request(setting2, expected2, value2);
		case WindowsOptimizeCatalog.Argument.MachineProfile:
			return WindowsOptimizeMachineProfile.Request(setting2, expected2, value2);
		case WindowsOptimizeCatalog.Argument.ScheduledTask:
			return WindowsOptimizeScheduledTasks.Request(setting2, expected2, value2);
		case WindowsOptimizeCatalog.Argument.GameTuning:
			return WindowsOptimizeGameTuning.Request(setting2, expected2, value2);
		case WindowsOptimizeCatalog.Argument.UserAppearance:
			return WindowsOptimizeUserAppearance.Request(setting2, expected2, value2);
		default:
		{
			uint target = uint.Parse(value2, CultureInfo.InvariantCulture);
			return SystemAware(delegate
			{
				bool flag = Guard(setting2) == null && !(WindowsOptimizeCatalog.Number((setting2.Kind == WindowsOptimizeCatalog.Argument.Animation) ? GetAnimation() : Scalar(setting2.Get)) != expected2);
				if (flag)
				{
					flag = setting2.Kind switch
					{
						WindowsOptimizeCatalog.Argument.Ui => SetSpi(setting2.Set, target, 0, 3u), 
						WindowsOptimizeCatalog.Argument.Pv => SetSpi(setting2.Set, 0u, checked((nint)target), 3u), 
						WindowsOptimizeCatalog.Argument.Animation => SetAnimation(target), 
						_ => false, 
					};
				}
				return flag;
			});
		}
		}
	}

	private static T SystemAware<T>(Func<T> action)
	{
		nint num = SetThreadDpiAwarenessContext(-2);
		if (num == 0)
		{
			throw new InvalidOperationException();
		}
		try
		{
			if (GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext()) != 1)
			{
				throw new InvalidOperationException();
			}
			return action();
		}
		finally
		{
			if (SetThreadDpiAwarenessContext(num) == 0)
			{
				throw new InvalidOperationException();
			}
		}
	}

	private static uint Scalar(uint action)
	{
		if (!GetSpi(action, 0u, out var pv, 0u))
		{
			throw new InvalidOperationException();
		}
		return pv;
	}

	private static uint GetAnimation()
	{
		AnimationInfo animationInfo = default(AnimationInfo);
		animationInfo.Size = AnimationBytes;
		AnimationInfo info = animationInfo;
		if (!AnimationSpi(72u, AnimationBytes, ref info, 0u) || info.Size != AnimationBytes)
		{
			throw new InvalidOperationException();
		}
		return (uint)info.Enabled;
	}

	private static bool SetAnimation(uint n)
	{
		AnimationInfo animationInfo = default(AnimationInfo);
		animationInfo.Size = AnimationBytes;
		animationInfo.Enabled = checked((int)n);
		AnimationInfo info = animationInfo;
		return AnimationSpi(73u, AnimationBytes, ref info, 3u);
	}

	private static Guid Active()
	{
		if (PowerGetActiveScheme(0, out var guid) != 0 || guid == 0)
		{
			throw new InvalidOperationException();
		}
		try
		{
			return Marshal.PtrToStructure<Guid>(guid);
		}
		finally
		{
			LocalFree(guid);
		}
	}

	private static PreferenceReading Plans()
	{
		Guid active = Active();
		List<WindowsOptimizeCatalog.Choice> list = new List<WindowsOptimizeCatalog.Choice>();
		for (uint num = 0u; num < 256; num++)
		{
			uint bytes = 16u;
			Guid value;
			uint num2 = PowerEnumerate(0, 0, 0, 16u, num, out value, ref bytes);
			if (num2 == 259)
			{
				break;
			}
			if (num2 != 0 || bytes != 16 || value == Guid.Empty)
			{
				throw new InvalidOperationException();
			}
			string text = FriendlyName(value);
			list.Add(new WindowsOptimizeCatalog.Choice(value.ToString("D"), (text.Length == 0) ? value.ToString("D") : text));
		}
		if (list.Count >= 256 || active != Active() || list.All((WindowsOptimizeCatalog.Choice c) => c.Value != active.ToString("D")))
		{
			throw new InvalidOperationException();
		}
		HashSet<string> repeated = (from g in list.GroupBy<WindowsOptimizeCatalog.Choice, string>((WindowsOptimizeCatalog.Choice c) => c.Label, StringComparer.OrdinalIgnoreCase)
			where g.Count() > 1
			select g.Key).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
		WindowsOptimizeCatalog.Choice[] options = (from c in list.OrderBy<WindowsOptimizeCatalog.Choice, string>((WindowsOptimizeCatalog.Choice c) => c.Value, StringComparer.Ordinal)
			select repeated.Contains(c.Label) ? c with
			{
				Label = c.Label + " · " + c.Value
			} : c).ToArray();
		if (list.Count < 2 && PowerGetEffectiveOverlayScheme(out var scheme) == 0 && (scheme == WindowsOptimizeCatalog.OverlayEfficiency || scheme == WindowsOptimizeCatalog.OverlayBalanced || scheme == WindowsOptimizeCatalog.OverlayPerformance))
		{
			string text2 = FriendlyName(active);
			string scope = "Windows 11 电源模式（当前电源计划：" + ((text2.Length == 0) ? active.ToString("D") : text2) + "）";
			return new PreferenceReading("overlay:" + scheme.ToString("D"), WindowsOptimizeCatalog.OverlayChoices, null, scope);
		}
		return new PreferenceReading(active.ToString("D"), options);
	}

	private static string FriendlyName(Guid scheme)
	{
		byte[] array = new byte[1024];
		uint bytes = (uint)array.Length;
		if (PowerReadFriendlyName(0, ref scheme, 0, 0, array, ref bytes) != 0 || bytes > array.Length || bytes % 2 != 0)
		{
			return "";
		}
		return new string((from ch in Encoding.Unicode.GetString(array, 0, (int)bytes)
			where !char.IsControl(ch) && CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.Format
			select ch).Take(96).ToArray()).Trim();
	}

	[DllImport("user32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint GetShellWindow();

	[DllImport("user32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, uint pid);

	[DllImport("advapi32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

	[DllImport("user32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint SetThreadDpiAwarenessContext(nint context);

	[DllImport("user32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint GetThreadDpiAwarenessContext();

	[DllImport("user32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern int GetAwarenessFromDpiAwarenessContext(nint context);

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern bool GetSpi(uint action, uint ui, out uint pv, uint flags);

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern bool SetSpi(uint action, uint ui, nint pv, uint flags);

	[DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern bool AnimationSpi(uint action, uint ui, ref AnimationInfo info, uint flags);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerGetActiveScheme(nint root, out nint guid);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerSetActiveScheme(nint root, ref Guid guid);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerGetEffectiveOverlayScheme(out Guid scheme);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerSetActiveOverlayScheme(Guid scheme);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerEnumerate(nint root, nint plan, nint group, uint scope, uint index, out Guid value, ref uint bytes);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint PowerReadFriendlyName(nint root, ref Guid guid, nint group, nint setting, [Out] byte[] buffer, ref uint bytes);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern nint LocalFree(nint pointer);
}
