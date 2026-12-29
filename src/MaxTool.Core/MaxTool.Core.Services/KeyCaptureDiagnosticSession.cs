using System;
using System.Collections.Generic;
using System.Text;

namespace MaxTool.Core.Services;

public sealed class KeyCaptureDiagnosticSession
{
	private const int MaxEvents = 200;

	private readonly object _sync = new object();

	private readonly long _baseStampMs;

	private readonly List<KeyCaptureEventRecord> _events = new List<KeyCaptureEventRecord>();

	public KeyCaptureDiagnosticSession(long originStampMs)
	{
		_baseStampMs = originStampMs;
	}

	public KeyCaptureSessionReport BuildReport(KeyCaptureEnvironmentInfo context, int windowMs)
	{
		KeyCaptureEventRecord[] array;
		lock (_sync)
		{
			array = _events.ToArray();
		}
		return new KeyCaptureSessionReport(windowMs, context, array, RenderReport(context, windowMs, array));
	}

	public void Record(long stampMs, string source, string caption, string rawDump = "", bool hitsQam = false)
	{
		long offsetMs = Math.Max(0L, stampMs - _baseStampMs);
		lock (_sync)
		{
			if (_events.Count < 200)
			{
				_events.Add(new KeyCaptureEventRecord(offsetMs, source, caption, rawDump, hitsQam));
			}
		}
	}

	private static string RenderReport(KeyCaptureEnvironmentInfo context, int windowMs, IReadOnlyList<KeyCaptureEventRecord> items)
	{
		List<string> list = new List<string>(items.Count + 12);
		list.Add("=== MaxTool 实体菜单键抓包诊断报告 ===");
		list.Add($"抓包时长: {windowMs} ms | 捕获事件数: {items.Count}");
		list.Add("MaxTool 权限: " + (context.SelfElevated ? "管理员 (High IL)" : "普通用户态 (Medium IL)"));
		list.Add("硬件开关: 切换鼠标键(F13)拦截=" + OnOff(context.InterceptPhysicalMenuButton) + " | Guide(0x0400)=" + OnOff(context.InterceptGuideMenuButton));
		list.Add("GPD Vendor HID (0xFF00): " + DescribeVendorHid(context));
		list.Add("RegisterHotKey(F13): " + (context.RegisterHotKeyF13Ok ? "注册成功" : $"被占用或失败 (Win32={context.RegisterHotKeyF13Error})"));
		list.Add("WH_KEYBOARD_LL 钩子: " + DescribeHook(context));
		list.Add($"XInput 后端: {context.XInputBackend} | 已连接手柄数: {context.ConnectedXInputCount}");
		list.Add("GPD 手柄固件: X=" + DashIfBlank(context.FirmwareX) + " / K=" + DashIfBlank(context.FirmwareK));
		list.Add("GPDTool.exe: " + DescribeGpdTool(context) + " | GPDToolService: " + (context.GpdToolServiceRunning ? "运行中" : "未运行"));
		list.Add("--- 捕获信号明细 ---");
		if (items.Count == 0)
		{
			list.Add("(5秒内未检测到任何键盘 / HID / XInput 原始信号)");
			return string.Join(Environment.NewLine, list);
		}
		foreach (KeyCaptureEventRecord item in items)
		{
			list.Add(FormatEvent(item));
		}
		return string.Join(Environment.NewLine, list);
	}

	private static string OnOff(bool value)
	{
		if (!value)
		{
			return "关";
		}
		return "开";
	}

	private static string DescribeVendorHid(KeyCaptureEnvironmentInfo context)
	{
		if (context.GpdVendorHidConnected)
		{
			return "已连接 (" + context.GpdVendorHidDevice + ")";
		}
		string text = (string.IsNullOrWhiteSpace(context.GpdVendorHidError) ? "未找到设备" : context.GpdVendorHidError);
		return "未连接 (" + text + ")";
	}

	private static string DescribeHook(KeyCaptureEnvironmentInfo context)
	{
		if (!context.KeyboardHookInstalled)
		{
			return $"未安装/失败 (Win32={context.KeyboardHookLastError})";
		}
		return $"运行中 (handle=0x{context.KeyboardHookHandle:X}, 累计命中={context.KeyboardHookHitCount}次)";
	}

	private static string DescribeGpdTool(KeyCaptureEnvironmentInfo context)
	{
		if (!context.GpdToolRunning)
		{
			return "未运行";
		}
		if (!context.GpdToolElevated)
		{
			return "运行中 (普通权限)";
		}
		return "运行中 (管理员)";
	}

	private static string FormatEvent(KeyCaptureEventRecord entry)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append('+').Append(entry.OffsetMs.ToString().PadLeft(4)).Append("ms [")
			.Append(entry.Channel)
			.Append("] ")
			.Append(entry.Summary);
		if (!string.IsNullOrWhiteSpace(entry.RawHex))
		{
			stringBuilder.Append(" | RAW=").Append(entry.RawHex);
		}
		if (entry.WouldTriggerQam)
		{
			stringBuilder.Append(" [可触发侧栏]");
		}
		return stringBuilder.ToString();
	}

	private static string DashIfBlank(string? value)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			return value;
		}
		return "--";
	}
}
