#define TRACE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using MaxTool.Core.Config;
using Microsoft.Win32;

namespace MaxTool.App.Native;

internal sealed class HidHideAutomationService : IDisposable
{
	private sealed class CloakJournal
	{
		public bool CloakedByMaxTool { get; set; }

		public bool InvEnabledByMaxTool { get; set; }

		public List<string> HiddenDevicePaths { get; set; } = new List<string>();


		public List<string> CycleDevicePaths { get; set; } = new List<string>();


		public string UpdatedAtUtc { get; set; } = string.Empty;

	}

	public const string OfficialHidHideInstallerUrl = "https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe";

	private readonly bool _enableHardware;

	private readonly object _gate = new object();

	private readonly string _journalPath;

	private bool _cloakActive;
	private readonly HashSet<string> _globalActiveTargets = new(StringComparer.OrdinalIgnoreCase);

	private int _hiddenCount;

	private string _statusText = "未启用自动隐藏";

	private bool _disposed;

	private long _statusCacheTick;

	private bool _cachedInstalled;

	private string? _cachedCliPath;

	private const uint CmDisableUiNotOk = 4u;

	private bool _targetedEnabledCloak;
	internal bool HasTargetedLease { get { lock (_gate) return _targetedHiddenPaths.Count != 0 || _targetedEnabledCloak; } }

	private readonly List<string> _targetedHiddenPaths = new List<string>();

	public HidHideAutomationService(bool enableHardware)
	{
		_enableHardware = enableHardware;
		string text = MaxToolPaths.ResolveAppDataRoot();
		Directory.CreateDirectory(text);
		_journalPath = Path.Combine(text, "hidhide-cloak-session.json");
	}

	public static string? ResolveCliPath()
	{
		string[] defaultCandidates = new string[2]
		{
			"C:\\Program Files\\Nefarius Software Solutions\\HidHide\\x64\\HidHideCLI.exe",
			"C:\\Program Files\\Nefarius Software Solutions\\HidHide\\HidHideCLI.exe"
		};
		foreach (string candidate in defaultCandidates)
		{
			if (File.Exists(candidate))
			{
				return candidate;
			}
		}
		try
		{
			foreach (string subKeyPath in new string[2]
			{
				"SOFTWARE\\Nefarius Software Solutions e.U.\\HidHide",
				"SOFTWARE\\WOW6432Node\\Nefarius Software Solutions e.U.\\HidHide"
			})
			{
				using Microsoft.Win32.RegistryKey? regKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(subKeyPath);
				string? installDir = (regKey?.GetValue("Path") ?? regKey?.GetValue("InstallLocation") ?? regKey?.GetValue("InstallPath"))?.ToString()?.Trim('"', ' ');
				if (!string.IsNullOrWhiteSpace(installDir))
				{
					string p1 = Path.Combine(installDir, "x64", "HidHideCLI.exe");
					if (File.Exists(p1)) return p1;
					string p2 = Path.Combine(installDir, "HidHideCLI.exe");
					if (File.Exists(p2)) return p2;
				}
			}
		}
		catch
		{
		}
		try
		{
			foreach (DriveInfo drive in DriveInfo.GetDrives())
			{
				if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
				{
					continue;
				}
				string root = drive.RootDirectory.FullName;
				string p1 = Path.Combine(root, "Program Files", "Nefarius Software Solutions", "HidHide", "x64", "HidHideCLI.exe");
				if (File.Exists(p1)) return p1;
				string p2 = Path.Combine(root, "Program Files", "Nefarius Software Solutions", "HidHide", "HidHideCLI.exe");
				if (File.Exists(p2)) return p2;
			}
		}
		catch
		{
		}
		return null;
	}

	public HidHideStatusDto GetStatus()
	{
		long tickCount = Environment.TickCount64;
		bool cachedInstalled;
		string? cachedCliPath;
		lock (_gate)
		{
			if (_statusCacheTick == 0L || tickCount - _statusCacheTick >= 5000)
			{
				_cachedInstalled = ViGEmVirtualGamepad.IsHidHideInstalled();
				_cachedCliPath = ResolveCliPath();
				_statusCacheTick = tickCount;
			}
			cachedInstalled = _cachedInstalled;
			cachedCliPath = _cachedCliPath;
		}
		bool isPrivilegedProcess = Environment.IsPrivilegedProcess;
		lock (_gate)
		{
			return new HidHideStatusDto
			{
				Installed = cachedInstalled,
				CliAvailable = !string.IsNullOrWhiteSpace(cachedCliPath),
				IsElevated = isPrivilegedProcess,
				CloakActive = _cloakActive,
				HiddenCount = _hiddenCount,
				StatusText = _statusText
			};
		}
	}

	public void RecoverLeftoverSessionOnStartup()
	{
		if (!_enableHardware)
		{
			return;
		}
		lock (_gate)
		{
			RestoreFromJournalLocked("启动自愈", cycleDevices: false);
		}
	}

	private static bool IsHidHideClientRunning()
	{
		Process[] array = Array.Empty<Process>();
		try
		{
			array = Process.GetProcessesByName("HidHideClient");
			return array.Length != 0;
		}
		catch
		{
			return false;
		}
		finally
		{
			Process[] array2 = array;
			foreach (Process process in array2)
			{
				try
				{
					process.Dispose();
				}
				catch
				{
				}
			}
		}
	}

	public void ApplyPhysicalControllerCloak()
	{
		if (!_enableHardware)
		{
			return;
		}
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}
			_statusCacheTick = 0L;
			if (!ViGEmVirtualGamepad.IsHidHideInstalled())
			{
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "未安装 HidHide（建议安装以防游戏双输入）";
				return;
			}
			string? text = ResolveCliPath();
			if (string.IsNullOrWhiteSpace(text))
			{
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "未找到 HidHideCLI.exe，请重新安装官方 HidHide";
				return;
			}
			if (!Environment.IsPrivilegedProcess)
			{
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "需以管理员权限运行 MaxTool 才能自动配置 HidHide";
				return;
			}
			if (IsHidHideClientRunning())
			{
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "请先关闭 HidHide 官方配置窗口再开启自动隐身";
				return;
			}
			RestoreFromJournalLocked("重扫前清理", cycleDevices: false);
            if (File.Exists(_journalPath)) { _statusText="上次还原未确认，暂停接管"; return; }
			if (!TryRunCli(text, new string[1] { "--cloak-state" }, out string stdout))
			{
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "HidHide 配置锁被占用（若打开了 HidHide 窗口请先关闭）";
				return;
			}
			bool flag = stdout.Contains("--cloak-on", StringComparison.OrdinalIgnoreCase);
			string stdout2;
			bool flag2 = TryRunCli(text, new string[1] { "--inv-state" }, out stdout2) && stdout2.Contains("--inv-on", StringComparison.OrdinalIgnoreCase);
			if (!TryRunCli(text, new string[1] { "--dev-gaming" }, out string stdout3))
			{
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "无法枚举实体游戏手柄列表";
				return;
			}
			List<string> list = ParsePhysicalGamingDevicePaths(stdout3);
			string? processPath = Environment.ProcessPath;
			string stdout4;
			if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
			{
				TryRunCli(text, new string[2] { "--app-reg", processPath }, out stdout4);
			}
			if (list.Count == 0)
			{
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "当前未检测到需隐藏的实体 HID 手柄（MaxTool 已加入白名单）";
				return;
			}
			List<string> list2 = CollectXInputParentDevicePaths(list);
			List<string> list3 = new List<string>(list.Count + list2.Count);
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (string item in list)
			{
				if (hashSet.Add(item))
				{
					list3.Add(item);
				}
			}
			foreach (string item2 in list2)
			{
				if (hashSet.Add(item2))
				{
					list3.Add(item2);
				}
			}
			if ((!flag && !stdout.Contains("--cloak-off", StringComparison.OrdinalIgnoreCase)) ||
                (!flag2 && !stdout2.Contains("--inv-off",StringComparison.OrdinalIgnoreCase)) ||
                !TryRunCli(text,new[]{"--dev-list"},out var before) ||
                !Round2InputPolicy.TryHiddenSet(before,out var prior))
            { _statusText="原有隐藏状态未确认，未修改设备"; return; }
            var added = list3.Where(path=>!prior.Contains(path)).ToList();
            List<string> list4 = BuildSoftCycleTargets(list, list2);
			CloakJournal journal = new CloakJournal
			{
				CloakedByMaxTool = !flag,
				InvEnabledByMaxTool = !flag2,
				HiddenDevicePaths = added,
				CycleDevicePaths = list4,
				UpdatedAtUtc = DateTime.UtcNow.ToString("O")
			};
			if(!WriteJournalSafe(journal)) { _statusText="恢复记录保存失败，未接管"; return; }
			List<string> list5 = new List<string>(list3.Count * 2 + 2) { "--inv-on" };
			foreach (string item3 in added)
			{
				list5.Add("--dev-hide");
				list5.Add(item3);
			}
			list5.Add("--cloak-on");
			if (!TryRunCli(text, list5, out stdout4))
			{
				RestoreFromJournalLocked("应用失败回滚", cycleDevices: false);
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "HidHide 隐藏指令未生效，已自动回滚";
				return;
			}
			TryRunCli(text, new string[1] { "--inv-state" }, out string stdout5);
			TryRunCli(text, new string[1] { "--cloak-state" }, out string stdout6);
			TryRunCli(text, new string[1] { "--dev-list" }, out string stdout7);
			TryRunCli(text, new string[1] { "--app-list" }, out string stdout8);
			if (!VerifyCloakReadback(stdout5, stdout6, stdout7, stdout8, list3, processPath, out string failReason))
			{
				Trace.WriteLine("[HidHide] Readback verification failed: " + failReason);
				RestoreFromJournalLocked("回读校验失败回滚", cycleDevices: false);
				_cloakActive = false;
				_hiddenCount = 0;
				_statusText = "HidHide 校验未通过：" + failReason + "，已自动回滚";
				return;
			}
			int value = SoftCycleControllerDevices(list4);
			Trace.WriteLine($"[HidHide] Cloak verified active: hid={list.Count}, xinputParents={list2.Count}, cycled={value}.");
			_globalActiveTargets.Clear();
			foreach (var p in list3) _globalActiveTargets.Add(p);
			_cloakActive = true;
			_hiddenCount = list.Count;
			_statusText = ((list2.Count > 0) ? $"已自动隐藏 {list.Count} 路原装手柄信号（含 {list2.Count} 路 XInput 节点）· 白名单直读已验证生效" : $"已自动隐藏 {list.Count} 路原装手柄信号 · 白名单直读已验证生效");
		}
	}

	public void ReleaseCloak()
	{
		if (!_enableHardware)
		{
			return;
		}
		lock (_gate)
		{
			_statusCacheTick = 0L;
			RestoreFromJournalLocked("用户关闭/退出", cycleDevices: true);
            if (File.Exists(_journalPath)) { _statusText="恢复未确认，已保留记录供重试"; return; }
            _globalActiveTargets.Clear();
			_cloakActive = false;
			_hiddenCount = 0;
			_statusText = (ViGEmVirtualGamepad.IsHidHideInstalled() ? "已自动解除原手柄隐藏，实体手柄恢复直连" : "HidHide 未安装");
		}
	}

	private void RestoreFromJournalLocked(string reason, bool cycleDevices)
	{
		CloakJournal? cloakJournal = ReadJournalSafe();
		if (cloakJournal == null)
		{
			return;
		}
		string? cli=ResolveCliPath();
        if (string.IsNullOrEmpty(cli) || !Environment.IsPrivilegedProcess) return;
        var args=new List<string>();
        foreach (var path in cloakJournal.HiddenDevicePaths)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            args.Add("--dev-unhide");
            args.Add(path);
        }
        if(args.Count>0 && !TryRunCli(cli,args,out _)) return;
        if(!TryRunCli(cli,new[]{"--dev-list"},out var output) ||
           !Round2InputPolicy.TryHiddenSet(output,out var remaining) ||
           cloakJournal.HiddenDevicePaths.Any(remaining.Contains)) return;
        bool RestoreFlag(string key)
        {
            return TryRunCli(cli,new[]{key+"-off"},out _) &&
                TryRunCli(cli,new[]{key+"-state"},out var state) &&
                state.Contains(key+"-off",StringComparison.OrdinalIgnoreCase);
        }
        if (cloakJournal.CloakedByMaxTool && !RestoreFlag("--cloak")) return;
        if (cloakJournal.InvEnabledByMaxTool && !RestoreFlag("--inv")) return;
        if (cycleDevices && args.Count>0) SoftCycleControllerDevices(cloakJournal.HiddenDevicePaths);
        DeleteJournalSafe();
	}

	public string BuildDiagnosticReport()
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("=== HidHide 自动隐身状态 ===");
		bool value = ViGEmVirtualGamepad.IsHidHideInstalled();
		string? text = ResolveCliPath();
		bool flag = IsHidHideClientRunning();
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder3 = stringBuilder2;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(4, 1, stringBuilder2);
		handler.AppendLiteral("已安装=");
		handler.AppendFormatted(value);
		stringBuilder3.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder4 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(6, 1, stringBuilder2);
		handler.AppendLiteral("CLI路径=");
		handler.AppendFormatted(text ?? "(未找到)");
		stringBuilder4.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder5 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(6, 1, stringBuilder2);
		handler.AppendLiteral("管理员权限=");
		handler.AppendFormatted(Environment.IsPrivilegedProcess);
		stringBuilder5.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder6 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(17, 1, stringBuilder2);
		handler.AppendLiteral("HidHideClient运行中=");
		handler.AppendFormatted(flag);
		stringBuilder6.AppendLine(ref handler);
		lock (_gate)
		{
			stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder7 = stringBuilder2;
			handler = new StringBuilder.AppendInterpolatedStringHandler(45, 3, stringBuilder2);
			handler.AppendLiteral("内部状态: CloakActive=");
			handler.AppendFormatted(_cloakActive);
			handler.AppendLiteral(", HiddenCount=");
			handler.AppendFormatted(_hiddenCount);
			handler.AppendLiteral(", StatusText=");
			handler.AppendFormatted(_statusText);
			stringBuilder7.AppendLine(ref handler);
			CloakJournal? cloakJournal = ReadJournalSafe();
			if (cloakJournal != null)
			{
				stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder8 = stringBuilder2;
				handler = new StringBuilder.AppendInterpolatedStringHandler(66, 4, stringBuilder2);
				handler.AppendLiteral("会话日志: CloakedByMaxTool=");
				handler.AppendFormatted(cloakJournal.CloakedByMaxTool);
				handler.AppendLiteral(", InvEnabledByMaxTool=");
				handler.AppendFormatted(cloakJournal.InvEnabledByMaxTool);
				handler.AppendLiteral(", Hidden=");
				handler.AppendFormatted(cloakJournal.HiddenDevicePaths.Count);
				handler.AppendLiteral(", UpdatedAt=");
				handler.AppendFormatted(cloakJournal.UpdatedAtUtc);
				stringBuilder8.AppendLine(ref handler);
				foreach (string hiddenDevicePath in cloakJournal.HiddenDevicePaths)
				{
					stringBuilder2 = stringBuilder;
					StringBuilder stringBuilder9 = stringBuilder2;
					handler = new StringBuilder.AppendInterpolatedStringHandler(4, 1, stringBuilder2);
					handler.AppendLiteral("  - ");
					handler.AppendFormatted(hiddenDevicePath);
					stringBuilder9.AppendLine(ref handler);
				}
			}
			else
			{
				stringBuilder.AppendLine("会话日志: (无)");
			}
		}
		if (!string.IsNullOrWhiteSpace(text) && Environment.IsPrivilegedProcess && !flag)
		{
			try
			{
				TryRunCli(text, new string[1] { "--inv-state" }, out string stdout);
				TryRunCli(text, new string[1] { "--cloak-state" }, out string stdout2);
				TryRunCli(text, new string[1] { "--dev-list" }, out string stdout3);
				TryRunCli(text, new string[1] { "--app-list" }, out string stdout4);
				stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder10 = stringBuilder2;
				handler = new StringBuilder.AppendInterpolatedStringHandler(17, 1, stringBuilder2);
				handler.AppendLiteral("CLI --inv-state: ");
				handler.AppendFormatted(stdout.Trim());
				stringBuilder10.AppendLine(ref handler);
				stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder11 = stringBuilder2;
				handler = new StringBuilder.AppendInterpolatedStringHandler(19, 1, stringBuilder2);
				handler.AppendLiteral("CLI --cloak-state: ");
				handler.AppendFormatted(stdout2.Trim());
				stringBuilder11.AppendLine(ref handler);
				stringBuilder.AppendLine("CLI --dev-list:");
				stringBuilder.AppendLine(string.IsNullOrWhiteSpace(stdout3) ? "  (空)" : stdout3.Trim());
				stringBuilder.AppendLine("CLI --app-list:");
				stringBuilder.AppendLine(string.IsNullOrWhiteSpace(stdout4) ? "  (空)" : stdout4.Trim());
			}
			catch (Exception ex)
			{
				stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder12 = stringBuilder2;
				handler = new StringBuilder.AppendInterpolatedStringHandler(10, 1, stringBuilder2);
				handler.AppendLiteral("CLI 读取异常: ");
				handler.AppendFormatted(ex.Message);
				stringBuilder12.AppendLine(ref handler);
			}
		}
		return stringBuilder.ToString();
	}

	internal static bool VerifyCloakReadback(string invOut, string cloakOut, string devListOut, string appListOut, IReadOnlyList<string> expectedDevicePaths, string? selfExePath, out string failReason)
	{
		if (string.IsNullOrWhiteSpace(invOut) || !invOut.Contains("--inv-on", StringComparison.OrdinalIgnoreCase))
		{
			failReason = "反向白名单模式 (--inv-on) 未开启";
			return false;
		}
		if (string.IsNullOrWhiteSpace(cloakOut) || !cloakOut.Contains("--cloak-on", StringComparison.OrdinalIgnoreCase))
		{
			failReason = "隐藏总开关 (--cloak-on) 未开启";
			return false;
		}
		foreach (string expectedDevicePath in expectedDevicePaths)
		{
			if (!string.IsNullOrWhiteSpace(expectedDevicePath) && (string.IsNullOrWhiteSpace(devListOut) || !devListOut.Contains(expectedDevicePath, StringComparison.OrdinalIgnoreCase)))
			{
				failReason = "设备未出现在隐藏列表中 (" + expectedDevicePath + ")";
				return false;
			}
		}
		if (!string.IsNullOrWhiteSpace(selfExePath))
		{
			string fileName = Path.GetFileName(selfExePath);
			if (!string.IsNullOrWhiteSpace(fileName) && (string.IsNullOrWhiteSpace(appListOut) || !appListOut.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                    .Select(x=>x.Trim()).Select(x=>x.StartsWith("--app-reg ",StringComparison.OrdinalIgnoreCase)?x.Substring(10).Trim():x)
                    .Any(x=>string.Equals(x.Trim('"'),selfExePath,StringComparison.OrdinalIgnoreCase))))
			{
				failReason = "白名单未包含 " + fileName;
				return false;
			}
		}
		failReason = string.Empty;
		return true;
	}

	internal static List<string> ParsePhysicalGamingDevicePaths(string jsonText)
	{
		List<string> list = new List<string>();
		if (string.IsNullOrWhiteSpace(jsonText))
		{
			return list;
		}
		int num = jsonText.IndexOf('[');
		int num2 = jsonText.LastIndexOf(']');
		if (num < 0 || num2 <= num)
		{
			return list;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(jsonText.Substring(num, num2 - num + 1));
			HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			CollectGamingDevicesRecursive(jsonDocument.RootElement, list, seen);
		}
		catch (Exception ex)
		{
			Trace.WriteLine("[HidHide] Parse --dev-gaming JSON error: " + ex.Message);
		}
		return list;
	}

	private static void CollectGamingDevicesRecursive(JsonElement element, List<string> results, HashSet<string> seen)
	{
		if (element.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement item in element.EnumerateArray())
			{
				CollectGamingDevicesRecursive(item, results, seen);
			}
			return;
		}
		if (element.ValueKind == JsonValueKind.Object)
		{
			JsonElement value;
			bool num = !element.TryGetProperty("gamingDevice", out value) || value.ValueKind != JsonValueKind.False;
			JsonElement value2;
			bool flag = !element.TryGetProperty("present", out value2) || value2.ValueKind != JsonValueKind.False;
			JsonElement value3;
			string text = ((element.TryGetProperty("deviceInstancePath", out value3) && value3.ValueKind == JsonValueKind.String) ? (value3.GetString() ?? string.Empty).Trim() : string.Empty);
			JsonElement value4;
			string baseContainerPath = ((element.TryGetProperty("baseContainerDeviceInstancePath", out value4) && value4.ValueKind == JsonValueKind.String) ? (value4.GetString() ?? string.Empty).Trim() : string.Empty);
			if (num && flag && !string.IsNullOrWhiteSpace(text) && !IsVirtualGamepadDevice(text, baseContainerPath) && seen.Add(text))
			{
				results.Add(text);
			}
			if (element.TryGetProperty("devices", out var value5) && value5.ValueKind == JsonValueKind.Array)
			{
				CollectGamingDevicesRecursive(value5, results, seen);
			}
		}
	}

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);

	[DllImport("cfgmgr32.dll")]
	private static extern int CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags);

	[DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
	private static extern int CM_Get_Device_IDW(uint dnDevInst, StringBuilder buffer, int bufferLen, uint ulFlags);

	[DllImport("cfgmgr32.dll")]
	private static extern int CM_Disable_DevNode(uint dnDevInst, uint ulFlags);

	[DllImport("cfgmgr32.dll")]
	private static extern int CM_Enable_DevNode(uint dnDevInst, uint ulFlags);

	private static bool IsUnsafeOrHubDeviceId(string deviceId)
	{
		if (string.IsNullOrWhiteSpace(deviceId))
		{
			return true;
		}
		if (!deviceId.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase) && !deviceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) && !deviceId.StartsWith("ACPI\\", StringComparison.OrdinalIgnoreCase) && !deviceId.StartsWith("HTREE\\", StringComparison.OrdinalIgnoreCase) && !deviceId.StartsWith("USB\\ROOT_HUB", StringComparison.OrdinalIgnoreCase) && !deviceId.Contains("ViGEm", StringComparison.OrdinalIgnoreCase) && !deviceId.Contains("GENITECH_VIRTUAL", StringComparison.OrdinalIgnoreCase) && !deviceId.Contains("USBIP", StringComparison.OrdinalIgnoreCase) && !deviceId.Contains("HIDMaestro", StringComparison.OrdinalIgnoreCase))
		{
			return deviceId.Contains("HUB", StringComparison.OrdinalIgnoreCase);
		}
		return true;
	}

	internal static List<string> CollectXInputParentDevicePaths(IReadOnlyList<string> physicalHidPaths)
	{
		List<string> list = new List<string>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string physicalHidPath in physicalHidPaths)
		{
			if (!string.IsNullOrWhiteSpace(physicalHidPath))
			{
				string? text = FindXInputParentDevicePath(physicalHidPath);
				if (!string.IsNullOrWhiteSpace(text) && hashSet.Add(text))
				{
					list.Add(text);
				}
			}
		}
		return list;
	}

	private static string? FindXInputParentDevicePath(string hidPath)
	{
		try
		{
			if (CM_Locate_DevNodeW(out var pdnDevInst, hidPath, 0u) != 0)
			{
				return null;
			}
			StringBuilder stringBuilder = new StringBuilder(260);
			for (int i = 0; i < 4; i++)
			{
				if (CM_Get_Parent(out var pdnDevInst2, pdnDevInst, 0u) != 0)
				{
					break;
				}
				stringBuilder.Clear();
				if (CM_Get_Device_IDW(pdnDevInst2, stringBuilder, stringBuilder.Capacity, 0u) == 0)
				{
					string text = stringBuilder.ToString();
					if (!IsUnsafeOrHubDeviceId(text))
					{
						if (IsXInputCompositeDeviceNode(text))
						{
							return text;
						}
						pdnDevInst = pdnDevInst2;
						continue;
					}
					break;
				}
				break;
			}
		}
		catch
		{
		}
		return null;
	}

	private static bool IsXInputCompositeDeviceNode(string deviceId)
	{
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\" + deviceId);
			if (registryKey == null)
			{
				return false;
			}
			string text = ((registryKey.GetValue("Service") as string) ?? string.Empty).Trim();
			string text2 = ((registryKey.GetValue("Class") as string) ?? string.Empty).Trim();
			string text3 = ((registryKey.GetValue("ClassGUID") as string) ?? string.Empty).Trim();
			if (text.Equals("USBHUB3", StringComparison.OrdinalIgnoreCase) || text.Equals("usbhub", StringComparison.OrdinalIgnoreCase) || text.Equals("usbccgp", StringComparison.OrdinalIgnoreCase) || text2.Equals("USB", StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			return text.Equals("xusb22", StringComparison.OrdinalIgnoreCase) || text.Equals("xusb21", StringComparison.OrdinalIgnoreCase) || text.Equals("xusb20", StringComparison.OrdinalIgnoreCase) || text.Equals("xboxgip", StringComparison.OrdinalIgnoreCase) || text2.Equals("XnaComposite", StringComparison.OrdinalIgnoreCase) || text2.Equals("XboxComposite", StringComparison.OrdinalIgnoreCase) || text3.Equals("{d61ca365-5af4-4486-998b-9db4734c6ca3}", StringComparison.OrdinalIgnoreCase) || text3.Equals("{05f5cfe2-4733-4950-a6bb-07aad01a3a84}", StringComparison.OrdinalIgnoreCase);
		}
		catch
		{
			return false;
		}
	}

	private static List<string> BuildSoftCycleTargets(IReadOnlyList<string> physicalHidPaths, IReadOnlyList<string> xinputParentPaths)
	{
		List<string> list = new List<string>();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string physicalHidPath in physicalHidPaths)
		{
			string? text = FindXInputParentDevicePath(physicalHidPath);
			string text2 = ((!string.IsNullOrWhiteSpace(text)) ? text : physicalHidPath);
			if (!IsUnsafeOrHubDeviceId(text2) && hashSet.Add(text2))
			{
				list.Add(text2);
			}
		}
		if (list.Count == 0)
		{
			foreach (string xinputParentPath in xinputParentPaths)
			{
				if (!IsUnsafeOrHubDeviceId(xinputParentPath) && hashSet.Add(xinputParentPath))
				{
					list.Add(xinputParentPath);
				}
			}
		}
		return list;
	}

	private static int SoftCycleControllerDevices(IReadOnlyList<string> devicePaths)
	{
		int num = 0;
		foreach (string devicePath in devicePaths)
		{
			if (IsUnsafeOrHubDeviceId(devicePath) || (!devicePath.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) && !devicePath.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase) && !devicePath.StartsWith("BTH", StringComparison.OrdinalIgnoreCase)))
			{
				continue;
			}
			try
			{
				if (CM_Locate_DevNodeW(out var pdnDevInst, devicePath, 0u) != 0)
				{
					continue;
				}
				int num2 = CM_Disable_DevNode(pdnDevInst, 4u);
				if (num2 != 0)
				{
					Trace.WriteLine($"[HidHide] CM_Disable_DevNode skipped for {devicePath}: cr=0x{num2:X}");
					continue;
				}
				try
				{
					Thread.Sleep(150);
				}
				finally
				{
					int num3 = CM_Enable_DevNode(pdnDevInst, 0u);
					if (num3 != 0)
					{
						Trace.WriteLine($"[HidHide] CM_Enable_DevNode warning for {devicePath}: cr=0x{num3:X}");
					}
				}
				num++;
			}
			catch (Exception ex)
			{
				Trace.WriteLine("[HidHide] SoftCycle exception for " + devicePath + ": " + ex.Message);
			}
		}
		if (num > 0)
		{
			Thread.Sleep(250);
		}
		return num;
	}

	private static bool HasVirtualAncestorInDeviceTree(string deviceInstancePath)
	{
		try
		{
			if (CM_Locate_DevNodeW(out var pdnDevInst, deviceInstancePath, 0u) != 0)
			{
				return false;
			}
			StringBuilder stringBuilder = new StringBuilder(260);
			for (int i = 0; i < 4; i++)
			{
				if (CM_Get_Parent(out var pdnDevInst2, pdnDevInst, 0u) != 0)
				{
					break;
				}
				stringBuilder.Clear();
				if (CM_Get_Device_IDW(pdnDevInst2, stringBuilder, stringBuilder.Capacity, 0u) == 0)
				{
					string text = stringBuilder.ToString();
					if (text.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase) || text.Contains("ViGEm", StringComparison.OrdinalIgnoreCase) || text.Contains("GENITECH_VIRTUAL", StringComparison.OrdinalIgnoreCase) || text.Contains("USBIP", StringComparison.OrdinalIgnoreCase) || text.Contains("HIDMaestro", StringComparison.OrdinalIgnoreCase))
					{
						return true;
					}
					pdnDevInst = pdnDevInst2;
					continue;
				}
				break;
			}
		}
		catch
		{
		}
		return false;
	}

	internal static bool IsVirtualGamepadDevice(string deviceInstancePath, string baseContainerPath)
	{
		if (baseContainerPath.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase) || deviceInstancePath.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (baseContainerPath.Contains("ViGEm", StringComparison.OrdinalIgnoreCase) || baseContainerPath.Contains("GENITECH_VIRTUAL", StringComparison.OrdinalIgnoreCase) || baseContainerPath.Contains("USBIP", StringComparison.OrdinalIgnoreCase) || baseContainerPath.Contains("usbip-win2", StringComparison.OrdinalIgnoreCase) || baseContainerPath.Contains("HIDMaestro", StringComparison.OrdinalIgnoreCase) || deviceInstancePath.Contains("ViGEm", StringComparison.OrdinalIgnoreCase) || deviceInstancePath.Contains("USBIP", StringComparison.OrdinalIgnoreCase) || deviceInstancePath.Contains("usbip-win2", StringComparison.OrdinalIgnoreCase) || deviceInstancePath.Contains("HIDMaestro", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (HasVirtualAncestorInDeviceTree(deviceInstancePath))
		{
			return true;
		}
		if (!string.IsNullOrWhiteSpace(baseContainerPath))
		{
			try
			{
				using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\" + baseContainerPath);
				string? text = registryKey?.GetValue("Service") as string;
				if (!string.IsNullOrWhiteSpace(text) && (text.Contains("ViGEm", StringComparison.OrdinalIgnoreCase) || text.Contains("vhf", StringComparison.OrdinalIgnoreCase) || text.Contains("usbip", StringComparison.OrdinalIgnoreCase) || text.Contains("usbip2_ude", StringComparison.OrdinalIgnoreCase)))
				{
					return true;
				}
			}
			catch
			{
			}
		}
		return false;
	}

	private static string QuoteCmdArg(string value)
	{
		if (value.Length == 0)
		{
			return "\"\"";
		}
		string text = value.Replace("\r", string.Empty).Replace("\n", string.Empty);
		if (!text.Contains(' ') && !text.Contains('&') && !text.Contains('\\') && !text.Contains('(') && !text.Contains(')') && !text.Contains('^') && !text.Contains('|') && !text.Contains('<') && !text.Contains('>') && !text.Contains('"'))
		{
			return text;
		}
		return "\"" + text.Replace("\"", string.Empty) + "\"";
	}

	private static bool TryRunCli(string cliPath, IReadOnlyList<string> args, out string stdout)
	{
		stdout = string.Empty;
		try
		{
			if (!Path.IsPathFullyQualified(cliPath) ||
                !string.Equals(Path.GetFileName(cliPath),"HidHideCLI.exe",StringComparison.OrdinalIgnoreCase)) return false;
            using var pinned = new FileStream(cliPath,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (!MaxTool.App.Bridge.WebUiBridge.HasTrustedWindowsSignature(cliPath,pinned)) return false;
            using var certificate = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(cliPath);
            using var signer = new System.Security.Cryptography.X509Certificates.X509Certificate2(certificate);
            string publisher = signer.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName,false);
            if (!string.Equals(publisher,"Nefarius Software Solutions e.U.",StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(publisher,"Nefarius Software Solutions",StringComparison.OrdinalIgnoreCase)) return false;
            var info = new ProcessStartInfo(cliPath) {
                CreateNoWindow=true, UseShellExecute=false, RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            foreach (string arg in args) info.ArgumentList.Add(arg);
            using var process=Process.Start(info);
            if(process==null) return false;
            process.StandardInput.Close();
            var captured = MaxTool.Core.Services.BoundedProcessOutput.Read(process, 5000);
			if (!captured.Completed) return false;
			stdout = string.IsNullOrWhiteSpace(captured.StdOut) ? captured.StdErr : captured.StdOut;
			return process.ExitCode == 0;
		}
		catch (Exception ex)
		{
			Trace.WriteLine("[HidHide] CLI error: " + ex.Message);
			return false;
		}
	}

	private CloakJournal? ReadJournalSafe()
	{
		try
		{
			if (!File.Exists(_journalPath))
			{
				return null;
			}
			return JsonSerializer.Deserialize<CloakJournal>(File.ReadAllText(_journalPath, Encoding.UTF8));
		}
		catch
		{
			return null;
		}
	}

	private bool WriteJournalSafe(CloakJournal journal)
	{
		try
		{
			string contents = JsonSerializer.Serialize(journal, new JsonSerializerOptions
			{
				WriteIndented = true
			});
			string temp=_journalPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                output.Write(Encoding.UTF8.GetBytes(contents));
                output.Flush(true);
            }
            File.Move(temp,_journalPath,true);
            return File.ReadAllText(_journalPath,Encoding.UTF8)==contents;
        }
        catch { return false; }
    }

    private void DeleteJournalSafe()
	{
		try
		{
			if (File.Exists(_journalPath))
			{
				File.Delete(_journalPath);
			}
		}
		catch
		{
		}
	}

	public bool ApplyTargetedDeviceCloak(IReadOnlyList<string> devicePaths)
	{
		if (!_enableHardware || devicePaths == null || devicePaths.Count == 0)
		{
			return false;
		}
		lock (_gate)
		{
			if (_disposed || !ViGEmVirtualGamepad.IsHidHideInstalled() || !Environment.IsPrivilegedProcess || IsHidHideClientRunning())
			{
				return false;
			}
			string? text = ResolveCliPath();
			if (string.IsNullOrWhiteSpace(text))
			{
				return false;
			}
			List<string> list = devicePaths.Where((string p) => !string.IsNullOrWhiteSpace(p) && !IsUnsafeOrHubDeviceId(p)).Distinct<string>(StringComparer.OrdinalIgnoreCase).ToList();
			if (list.Count == 0)
			{
				return false;
			}
			if (!TryRunCli(text, new[] { "--dev-list" }, out var existing)
				|| !Round2InputPolicy.TryHiddenSet(existing, out var already)
				|| !TryRunCli(text, new[] { "--cloak-state" }, out var priorState)) return false;
			var additions = list.Where(id => !already.Contains(id)).ToList();
			bool priorOn = priorState.Contains("--cloak-on", StringComparison.OrdinalIgnoreCase);
			if (!priorOn && (!priorState.Contains("--cloak-off", StringComparison.OrdinalIgnoreCase) || already.Except(list, StringComparer.OrdinalIgnoreCase).Any())) return false;
			string? processPath = Environment.ProcessPath;
			string stdout;
			if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
			{
				TryRunCli(text, new string[2] { "--app-reg", processPath }, out stdout);
			}
			List<string> list2 = new List<string>(list.Count * 2);
			foreach (string item in additions)
			{
				list2.Add("--dev-hide");
				list2.Add(item);
			}
			CloakJournal cloakJournal = ReadJournalSafe() ?? new CloakJournal
			{
				CloakedByMaxTool = !priorOn
			};
			foreach (string item2 in additions)
			{
				if (!cloakJournal.HiddenDevicePaths.Contains<string>(item2, StringComparer.OrdinalIgnoreCase))
				{
					cloakJournal.HiddenDevicePaths.Add(item2);
				}
				if (!_targetedHiddenPaths.Contains<string>(item2, StringComparer.OrdinalIgnoreCase))
				{
					_targetedHiddenPaths.Add(item2);
				}
			}
			cloakJournal.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
			if (!WriteJournalSafe(cloakJournal)) { _targetedHiddenPaths.RemoveAll(additions.Contains); return false; }
            _targetedEnabledCloak |= !priorOn;
			bool accepted = (list2.Count == 0 || TryRunCli(text, list2, out _)) && (priorOn || TryRunCli(text, new[] { "--cloak-on" }, out _))
				&& TryRunCli(text, new[] { "--cloak-state" }, out var state) && state.Contains("--cloak-on", StringComparison.OrdinalIgnoreCase)
				&& TryRunCli(text, new[] { "--dev-list" }, out var after) && Round2InputPolicy.TryHiddenSet(after, out var hidden)
				&& list.All(hidden.Contains);
			if (!accepted) ReleaseTargetedDeviceCloak();
			return accepted;
		}
	}

	public bool ReleaseTargetedDeviceCloak()
	{
		if (!_enableHardware)
		{
			return false;
		}
		lock (_gate)
		{
			if (_targetedHiddenPaths.Count == 0 && !_targetedEnabledCloak)
			{
				return true;
			}
			string? text = ResolveCliPath();
			if (string.IsNullOrWhiteSpace(text) || !Environment.IsPrivilegedProcess || IsHidHideClientRunning())
			{
				return false;
			}
			List<string> list = new List<string>(_targetedHiddenPaths.Count * 2);
			var release = _targetedHiddenPaths.Where(p => !_cloakActive || !_globalActiveTargets.Contains(p)).ToArray();
			foreach (string targetedHiddenPath in release)
			{
				list.Add("--dev-unhide");
				list.Add(targetedHiddenPath);
			}
			if (list.Count > 0 && (!TryRunCli(text, list, out _) || !TryRunCli(text, new[] { "--dev-list" }, out var after)
				|| !Round2InputPolicy.TryHiddenSet(after, out var hidden) || release.Any(hidden.Contains)))
			{
				return false;
			}
			if (_targetedEnabledCloak && !_cloakActive)
			{
				if (!TryRunCli(text, new[] { "--dev-list" }, out var remaining) || !Round2InputPolicy.TryHiddenSet(remaining, out var ids))
					return false;
				// If another owner now relies on cloaking, leave the global switch untouched.
				if (ids.Count == 0 && (!TryRunCli(text, new[] { "--cloak-off" }, out _)
					|| !TryRunCli(text, new[] { "--cloak-state" }, out var finalState)
					|| !finalState.Contains("--cloak-off", StringComparison.OrdinalIgnoreCase))) return false;
			}
			CloakJournal? cloakJournal = ReadJournalSafe();
			if (cloakJournal != null)
			{
				cloakJournal.HiddenDevicePaths.RemoveAll((string p) => release.Contains(p, StringComparer.OrdinalIgnoreCase));
				cloakJournal.UpdatedAtUtc = DateTime.UtcNow.ToString("O");
				if (cloakJournal.HiddenDevicePaths.Count == 0 && !_cloakActive)
				{
					DeleteJournalSafe();
				}
				else
				{
					WriteJournalSafe(cloakJournal);
				}
			}
			_targetedHiddenPaths.Clear();
			_targetedEnabledCloak = false;
			return true;
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (!_disposed)
			{
				_disposed = true;
				RestoreFromJournalLocked("软件退出", cycleDevices: false);
				_cloakActive = false;
				_hiddenCount = 0;
			}
		}
	}
}
