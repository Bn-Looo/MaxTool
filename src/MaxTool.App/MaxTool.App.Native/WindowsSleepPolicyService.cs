using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace MaxTool.App.Native;

public static class WindowsSleepPolicyService
{
	private struct SYSTEM_POWER_STATUS
	{
		public byte AcLineStatus;

		public byte BatteryFlag;

		public byte BatteryLifePercent;

		public byte SystemStatusFlag;

		public uint BatteryLifeTime;

		public uint BatteryFullLifeTime;
	}

	private struct LASTINPUTINFO
	{
		public uint cbSize;

		public uint dwTime;
	}

	internal const string SubButtons = "4f971e89-eebd-4455-a8de-9e59040e7347";

	internal const string SettingPowerButton = "7648efa3-dd9c-4e3e-b566-50f929386280";

	internal const string SettingLidAction = "5ca83367-6e45-459f-a27b-476b1d01c936";

	internal const string SubPcie = "501a4d13-42af-4429-9fd1-a8218c268e20";

	internal const string SettingPcieAspm = "ee12f906-d277-404b-b6da-e5fa1a576df5";

	internal const string SubUsb = "2a737441-1930-4402-8d77-b2bebba308a3";

	internal const string SettingUsbSuspend = "48e6b7a6-50f5-4782-a5d4-53bb8f07e226";

	internal const string SettingWakeTimers = "bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d";

	internal const string SubVideo = "7516b95f-f776-4464-8c53-06167f40cc99";

	internal const string SettingVideoIdle = "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e";

	internal const string SubSleep = "238c9fa8-0aad-41ed-83f4-97be242c8f20";

	internal const string SettingStandbyIdle = "29f6c1db-86da-48c5-9fdb-f2b67b1f44da";

	internal const string SettingHibernateIdle = "9d7815a6-7ee4-497e-8888-515a05f02364";

	internal const string SubNone = "fea3413e-7e05-4911-9a71-700331f1c294";

	internal const string SettingConsoleLock = "0e796bdb-100d-47d6-a2d5-f7d2daa51f51";

	internal const string SettingConnectivityInStandby = "f15576e8-98b7-4186-b944-eafa664402d9";

	private static readonly Regex HexValueRegex = new Regex("0x([0-9a-fA-F]{1,8})\\b", RegexOptions.Compiled);

	private static readonly Regex ActiveSchemeRegex = new Regex("([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\\s*\\(([^)]+)\\)", RegexOptions.Compiled);

	public static WindowsSleepPolicySnapshot ReadCurrentPolicy(string? targetSchemeGuid = null)
	{
		WindowsSleepPolicySnapshot windowsSleepPolicySnapshot = new WindowsSleepPolicySnapshot();
		try
		{
			string text = "SCHEME_CURRENT";
			if (!string.IsNullOrWhiteSpace(targetSchemeGuid))
			{
				windowsSleepPolicySnapshot.SchemeGuid = targetSchemeGuid.Trim();
				text = windowsSleepPolicySnapshot.SchemeGuid;
			}
			else
			{
				var (num, text2, _) = RunPowerCfg("/getactivescheme");
				if (num != 0 || string.IsNullOrWhiteSpace(text2))
				{
					windowsSleepPolicySnapshot.Error = "未能读取当前 Windows 电源方案。";
					return windowsSleepPolicySnapshot;
				}
				Match match = ActiveSchemeRegex.Match(text2);
				if (!match.Success)
				{
					windowsSleepPolicySnapshot.Error = "未能解析当前 Windows 电源方案 GUID。";
					return windowsSleepPolicySnapshot;
				}
				windowsSleepPolicySnapshot.SchemeGuid = match.Groups[1].Value;
				windowsSleepPolicySnapshot.SchemeName = match.Groups[2].Value.Trim();
				text = windowsSleepPolicySnapshot.SchemeGuid;
			}
			(int? Ac, int? Dc) tuple2 = QuerySettingPair(text, "4f971e89-eebd-4455-a8de-9e59040e7347", "7648efa3-dd9c-4e3e-b566-50f929386280");
			int? item = tuple2.Ac;
			int? item2 = tuple2.Dc;
			windowsSleepPolicySnapshot.AcPowerButton = item;
			windowsSleepPolicySnapshot.DcPowerButton = item2;
			(int? Ac, int? Dc) tuple3 = QuerySettingPair(text, "7516b95f-f776-4464-8c53-06167f40cc99", "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");
			int? item3 = tuple3.Ac;
			int? item4 = tuple3.Dc;
			windowsSleepPolicySnapshot.AcDisplayTimeoutSec = item3;
			windowsSleepPolicySnapshot.DcDisplayTimeoutSec = item4;
			(int? Ac, int? Dc) tuple4 = QuerySettingPair(text, "238c9fa8-0aad-41ed-83f4-97be242c8f20", "29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
			int? item5 = tuple4.Ac;
			int? item6 = tuple4.Dc;
			windowsSleepPolicySnapshot.AcSleepTimeoutSec = item5;
			windowsSleepPolicySnapshot.DcSleepTimeoutSec = item6;
			(int? Ac, int? Dc) tuple5 = QuerySettingPair(text, "238c9fa8-0aad-41ed-83f4-97be242c8f20", "9d7815a6-7ee4-497e-8888-515a05f02364");
			int? item7 = tuple5.Ac;
			int? item8 = tuple5.Dc;
			windowsSleepPolicySnapshot.AcHibernateTimeoutSec = item7;
			windowsSleepPolicySnapshot.DcHibernateTimeoutSec = item8;
			(int? Ac, int? Dc) tuple6 = QuerySettingPair(text, "fea3413e-7e05-4911-9a71-700331f1c294", "0e796bdb-100d-47d6-a2d5-f7d2daa51f51");
			int? item9 = tuple6.Ac;
			int? item10 = tuple6.Dc;
			windowsSleepPolicySnapshot.AcRequireWakePassword = (item9.HasValue ? new bool?(item9.Value != 0) : null);
			windowsSleepPolicySnapshot.DcRequireWakePassword = (item10.HasValue ? new bool?(item10.Value != 0) : null);
			(int? Ac, int? Dc) tuple7 = QuerySettingPair(text, "fea3413e-7e05-4911-9a71-700331f1c294", "f15576e8-98b7-4186-b944-eafa664402d9");
			int? item11 = tuple7.Ac;
			int? item12 = tuple7.Dc;
			windowsSleepPolicySnapshot.AcStandbyNetwork = item11;
			windowsSleepPolicySnapshot.DcStandbyNetwork = item12;
			(windowsSleepPolicySnapshot.AcLidAction, windowsSleepPolicySnapshot.DcLidAction) = QuerySettingPair(text, "4f971e89-eebd-4455-a8de-9e59040e7347", "5ca83367-6e45-459f-a27b-476b1d01c936");
			(windowsSleepPolicySnapshot.AcPcieAspm, windowsSleepPolicySnapshot.DcPcieAspm) = QuerySettingPair(text, "501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5");
			(windowsSleepPolicySnapshot.AcUsbSuspend, windowsSleepPolicySnapshot.DcUsbSuspend) = QuerySettingPair(text, "2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226");
			(windowsSleepPolicySnapshot.AcWakeTimers, windowsSleepPolicySnapshot.DcWakeTimers) = QuerySettingPair(text, "238c9fa8-0aad-41ed-83f4-97be242c8f20", "bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d");
		}
		catch (Exception ex)
		{
			windowsSleepPolicySnapshot.Error = ex.Message;
		}
		return windowsSleepPolicySnapshot;
	}

	public static WindowsSleepPolicyApplyResult ApplyPolicy(WindowsSleepPolicyPatch patch)
	{
		var tuple = RunPowerCfg("/getactivescheme");
		int item = tuple.ExitCode;
		string item2 = tuple.StdOut;
		Match match = ((item == 0 && !string.IsNullOrWhiteSpace(item2)) ? ActiveSchemeRegex.Match(item2) : Match.Empty);
		if (!match.Success)
		{
			return new WindowsSleepPolicyApplyResult(Ok: false, Verified: false, "未能锁定当前活动 Windows 电源方案 GUID，已中止写入。", ReadCurrentPolicy());
		}
		string pinnedGuid = match.Groups[1].Value;
        bool Current() => Guid.TryParse(pinnedGuid,out var plan) && SystemControlService.CurrentPowerSchemeGuid()==plan;
		string schemeName = match.Groups[2].Value.Trim();
		List<string> mismatches = new List<string>();
		bool anyWritten = false;
		SetPair("4f971e89-eebd-4455-a8de-9e59040e7347", "7648efa3-dd9c-4e3e-b566-50f929386280", patch.AcPowerButton, patch.DcPowerButton, 0, 4, "电源键动作");
		SetPair("7516b95f-f776-4464-8c53-06167f40cc99", "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e", patch.AcDisplayTimeoutSec, patch.DcDisplayTimeoutSec, 0, 86400, "关闭屏幕超时", "monitor-timeout");
		SetPair("238c9fa8-0aad-41ed-83f4-97be242c8f20", "29f6c1db-86da-48c5-9fdb-f2b67b1f44da", patch.AcSleepTimeoutSec, patch.DcSleepTimeoutSec, 0, 86400, "自动睡眠超时", "standby-timeout");
		SetPair("238c9fa8-0aad-41ed-83f4-97be242c8f20", "9d7815a6-7ee4-497e-8888-515a05f02364", patch.AcHibernateTimeoutSec, patch.DcHibernateTimeoutSec, 0, 86400, "转休眠超时", "hibernate-timeout");
		SetPair("fea3413e-7e05-4911-9a71-700331f1c294", "0e796bdb-100d-47d6-a2d5-f7d2daa51f51", patch.AcRequireWakePassword.HasValue ? new int?(patch.AcRequireWakePassword.Value ? 1 : 0) : null, patch.DcRequireWakePassword.HasValue ? new int?(patch.DcRequireWakePassword.Value ? 1 : 0) : null, 0, 1, "唤醒密码");
		SetPair("fea3413e-7e05-4911-9a71-700331f1c294", "f15576e8-98b7-4186-b944-eafa664402d9", patch.AcStandbyNetwork, patch.DcStandbyNetwork, 0, 2, "待机联网");
		SetPair("4f971e89-eebd-4455-a8de-9e59040e7347", "5ca83367-6e45-459f-a27b-476b1d01c936", patch.AcLidAction, patch.DcLidAction, 0, 3, "合盖动作");
		SetPair("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", patch.AcPcieAspm, patch.DcPcieAspm, 0, 2, "PCIe 链路节能");
		SetPair("2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", patch.AcUsbSuspend, patch.DcUsbSuspend, 0, 1, "USB 选择性挂起");
		SetPair("238c9fa8-0aad-41ed-83f4-97be242c8f20", "bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d", patch.AcWakeTimers, patch.DcWakeTimers, 0, 2, "计划任务唤醒");
		bool flag = true;
		if (anyWritten)
		{
			uint actRc = 1u;
			try
			{
				if (Current() && Guid.TryParse(pinnedGuid, out Guid sgAct))
				{
					actRc = PowerSetActiveScheme(IntPtr.Zero, ref sgAct);
				}
			}
			catch
			{
			}
			int item3 = (actRc == 0u) ? 0 : Current() ? RunPowerCfg("/setactive " + pinnedGuid).ExitCode : -1;
			if (item3 != 0 || !Current())
			{
				flag = false;
				mismatches.Add($"电源方案激活失败({item3})，运行策略尚未确认生效");
			}
		}
		WindowsSleepPolicySnapshot windowsSleepPolicySnapshot = ReadCurrentPolicy(pinnedGuid);
		windowsSleepPolicySnapshot.SchemeName = schemeName;
		if (!windowsSleepPolicySnapshot.Ok)
		{
			return new WindowsSleepPolicyApplyResult(Ok: false, Verified: false, windowsSleepPolicySnapshot.Error, windowsSleepPolicySnapshot);
		}
		VerifyInt(patch.AcPowerButton, windowsSleepPolicySnapshot.AcPowerButton, "插电电源键动作");
		VerifyInt(patch.DcPowerButton, windowsSleepPolicySnapshot.DcPowerButton, "电池电源键动作");
		VerifyInt(patch.AcDisplayTimeoutSec, windowsSleepPolicySnapshot.AcDisplayTimeoutSec, "插电关闭屏幕");
		VerifyInt(patch.DcDisplayTimeoutSec, windowsSleepPolicySnapshot.DcDisplayTimeoutSec, "电池关闭屏幕");
		VerifyInt(patch.AcSleepTimeoutSec, windowsSleepPolicySnapshot.AcSleepTimeoutSec, "插电自动睡眠");
		VerifyInt(patch.DcSleepTimeoutSec, windowsSleepPolicySnapshot.DcSleepTimeoutSec, "电池自动睡眠");
		VerifyInt(patch.AcHibernateTimeoutSec, windowsSleepPolicySnapshot.AcHibernateTimeoutSec, "插电转休眠");
		VerifyInt(patch.DcHibernateTimeoutSec, windowsSleepPolicySnapshot.DcHibernateTimeoutSec, "电池转休眠");
		VerifyBool(patch.AcRequireWakePassword, windowsSleepPolicySnapshot.AcRequireWakePassword, "插电唤醒密码");
		VerifyBool(patch.DcRequireWakePassword, windowsSleepPolicySnapshot.DcRequireWakePassword, "电池唤醒密码");
		VerifyInt(patch.AcStandbyNetwork, windowsSleepPolicySnapshot.AcStandbyNetwork, "插电待机联网");
		VerifyInt(patch.DcStandbyNetwork, windowsSleepPolicySnapshot.DcStandbyNetwork, "电池待机联网");
		VerifyInt(patch.AcLidAction, windowsSleepPolicySnapshot.AcLidAction, "插电合盖动作");
		VerifyInt(patch.DcLidAction, windowsSleepPolicySnapshot.DcLidAction, "电池合盖动作");
		VerifyInt(patch.AcPcieAspm, windowsSleepPolicySnapshot.AcPcieAspm, "插电 PCIe 链路节能");
		VerifyInt(patch.DcPcieAspm, windowsSleepPolicySnapshot.DcPcieAspm, "电池 PCIe 链路节能");
		VerifyInt(patch.AcUsbSuspend, windowsSleepPolicySnapshot.AcUsbSuspend, "插电 USB 选择性挂起");
		VerifyInt(patch.DcUsbSuspend, windowsSleepPolicySnapshot.DcUsbSuspend, "电池 USB 选择性挂起");
		VerifyInt(patch.AcWakeTimers, windowsSleepPolicySnapshot.AcWakeTimers, "插电计划任务唤醒");
		VerifyInt(patch.DcWakeTimers, windowsSleepPolicySnapshot.DcWakeTimers, "电池计划任务唤醒");
		bool flag2 = flag && mismatches.Count == 0;
		string message = (flag2 ? "已写入 Windows 电源方案并回读确认生效。" : string.Join("；", mismatches));
		return new WindowsSleepPolicyApplyResult(flag2 || (anyWritten && flag), flag2, message, windowsSleepPolicySnapshot);
		void SetPair(string sub, string setting, int? acVal, int? dcVal, int min, int max, string label, string? changeAlias = null)
		{
			if (acVal.HasValue)
			{
				int value = Math.Clamp(acVal.Value, min, max);
				if (!Current()) { mismatches.Add("电源方案已切换，停止写入"); return; }
                uint apiRc = TryWritePowerIndexNative(pinnedGuid, sub, setting, isAc: true, (uint)value);
				if (apiRc == 0u)
				{
					anyWritten = true;
				}
				else
				{
					var r1 = RunPowerCfg($"/setacvalueindex {pinnedGuid} {sub} {setting} {value}");
					int item4 = r1.ExitCode;
					string errDetail = FirstNonEmptyLine(r1.StdErr, r1.StdOut);

					if (item4 != 0)
					{
						string reason = string.IsNullOrWhiteSpace(errDetail) ? $"API={apiRc},cmd={item4}" : errDetail;
						mismatches.Add($"插电{label}写入失败({reason})");
					}
					else
					{
						anyWritten = true;
					}
				}
			}
			if (dcVal.HasValue)
			{
				int value2 = Math.Clamp(dcVal.Value, min, max);
				if (!Current()) { mismatches.Add("电源方案已切换，停止写入"); return; }
                uint apiRc = TryWritePowerIndexNative(pinnedGuid, sub, setting, isAc: false, (uint)value2);
				if (apiRc == 0u)
				{
					anyWritten = true;
				}
				else
				{
					var r1 = RunPowerCfg($"/setdcvalueindex {pinnedGuid} {sub} {setting} {value2}");
					int item5 = r1.ExitCode;
					string errDetail = FirstNonEmptyLine(r1.StdErr, r1.StdOut);

					if (item5 != 0)
					{
						string reason = string.IsNullOrWhiteSpace(errDetail) ? $"API={apiRc},cmd={item5}" : errDetail;
						mismatches.Add($"电池{label}写入失败({reason})");
					}
					else
					{
						anyWritten = true;
					}
				}
			}
		}
		void VerifyBool(bool? want, bool? actual, string label)
		{
			if (want.HasValue && actual != want.Value)
			{
				mismatches.Add(label + "可能受系统组策略或登录方式限制（实读 " + ((!actual.HasValue) ? "未知" : (actual.Value ? "开启" : "关闭")) + "）");
			}
		}
		void VerifyInt(int? want, int? actual, string label)
		{
			if (want.HasValue && actual != want.Value)
			{
				mismatches.Add($"{label}回读不符（期望 {want.Value}，实读 {actual?.ToString() ?? "未知"}）");
			}
		}
	}

	public static (int? Ac, int? Dc) ParseAcDcPairFromPowerCfg(string output)
	{
		if (string.IsNullOrWhiteSpace(output))
		{
			return (Ac: null, Dc: null);
		}
		int? item = null;
		int? item2 = null;
		List<int> list = new List<int>();
		string[] array = output.Split(new char[2] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
		for (int i = 0; i < array.Length; i++)
		{
			string text = array[i].Trim();
			int num = text.LastIndexOf(':');
			if (num < 0)
			{
				continue;
			}
			string input = text.Substring(num + 1).Trim();
			Match match = HexValueRegex.Match(input);
			if (match.Success && uint.TryParse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result))
			{
				int num2 = (int)((result > int.MaxValue) ? int.MaxValue : result);
				if (text.Contains("AC", StringComparison.OrdinalIgnoreCase) || text.Contains("交流", StringComparison.Ordinal))
				{
					item = num2;
				}
				else if (text.Contains("DC", StringComparison.OrdinalIgnoreCase) || text.Contains("直流", StringComparison.Ordinal))
				{
					item2 = num2;
				}
				else
				{
					list.Add(num2);
				}
			}
		}
		if (item.HasValue || item2.HasValue)
		{
			return (Ac: item, Dc: item2);
		}
		if (list.Count < 2)
		{
			return (Ac: null, Dc: null);
		}
		return (Ac: list[list.Count - 2], Dc: list[list.Count - 1]);
	}

	private static (int? Ac, int? Dc) QuerySettingPair(string schemeGuid, string sub, string setting)
	{
		var (num, output, _) = RunPowerCfg("/qh " + schemeGuid + " " + sub + " " + setting);
		if (num != 0)
		{
			return (Ac: null, Dc: null);
		}
		return ParseAcDcPairFromPowerCfg(output);
	}

	private static (int ExitCode, string StdOut, string StdErr) RunPowerCfg(string arguments)
	{
		using Process process = new Process
		{
			StartInfo = new ProcessStartInfo
			{
				FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
				Arguments = arguments,
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true
			}
		};
		process.Start();
		var captured = MaxTool.Core.Services.BoundedProcessOutput.Read(process, 5000);
		return captured.Completed
			? (process.ExitCode, captured.StdOut, captured.StdErr)
			: (-1, string.Empty, captured.StdErr);
	}

	private static string FirstNonEmptyLine(params string?[] sources)
	{
		foreach (string? src in sources)
		{
			if (string.IsNullOrWhiteSpace(src)) continue;
			string[] lines = src.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
			foreach (string l in lines)
			{
				string t = l.Trim();
				if (t.Length > 0) return t.Length > 60 ? t.Substring(0, 60) : t;
			}
		}
		return string.Empty;
	}

	private static uint TryWritePowerIndexNative(string schemeGuid, string subGuid, string settingGuid, bool isAc, uint value)
	{
		try
		{
			if (!Guid.TryParse(schemeGuid, out Guid sg) || !Guid.TryParse(subGuid, out Guid sub) || !Guid.TryParse(settingGuid, out Guid st))
			{
				return 87u;
			}
			return isAc
				? PowerWriteACValueIndex(IntPtr.Zero, ref sg, ref sub, ref st, value)
				: PowerWriteDCValueIndex(IntPtr.Zero, ref sg, ref sub, ref st, value);
		}
		catch
		{
			return 1u;
		}
	}

	[DllImport("powrprof.dll")]
	private static extern uint PowerWriteACValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint acValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerWriteDCValueIndex(nint rootPowerKey, ref Guid schemeGuid, ref Guid subGroupOfPowerSettingsGuid, ref Guid powerSettingGuid, uint dcValueIndex);

	[DllImport("powrprof.dll")]
	private static extern uint PowerSetActiveScheme(nint userRootPowerKey, ref Guid schemeGuid);

	public static bool TryRequestSystemSleep()
	{
		try
		{
			return SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);
		}
		catch
		{
			return false;
		}
	}

	public static bool IsHibernateAvailable()
	{
		try
		{
			return IsPwrHibernateAllowed();
		}
		catch
		{
			return false;
		}
	}

	public static bool TryRequestSystemHibernate()
	{
		try
		{
			if (!IsHibernateAvailable())
			{
				return false;
			}
			return SetSuspendState(hibernate: true, forceCritical: false, disableWakeEvent: false);
		}
		catch
		{
			return false;
		}
	}

	internal static uint? ReadLastInputTick()
	{
		try
		{
			LASTINPUTINFO lASTINPUTINFO = default(LASTINPUTINFO);
			lASTINPUTINFO.cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>();
			LASTINPUTINFO plii = lASTINPUTINFO;
			return GetLastInputInfo(ref plii) ? new uint?(plii.dwTime) : null;
		}
		catch
		{
			return null;
		}
	}

	public static uint GetUserIdleMilliseconds()
	{
		try
		{
			LASTINPUTINFO lASTINPUTINFO = default(LASTINPUTINFO);
			lASTINPUTINFO.cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>();
			LASTINPUTINFO plii = lASTINPUTINFO;
			if (!GetLastInputInfo(ref plii))
			{
				return 0u;
			}
			return (uint)Environment.TickCount - plii.dwTime;
		}
		catch
		{
			return 0u;
		}
	}

	public static bool? IsOnBattery()
	{
		try
		{
			if (!GetSystemPowerStatus(out var lpSystemPowerStatus))
			{
				return null;
			}
			return lpSystemPowerStatus.AcLineStatus switch
			{
				0 => true, 
				1 => false, 
				_ => null, 
			};
		}
		catch
		{
			return null;
		}
	}

	[DllImport("kernel32.dll")]
	private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

	[DllImport("user32.dll")]
	private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

	[DllImport("powrprof.dll", SetLastError = true)]
	private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

	[DllImport("powrprof.dll")]
	private static extern bool IsPwrHibernateAllowed();
}
