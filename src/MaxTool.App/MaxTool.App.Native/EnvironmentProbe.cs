using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public static class EnvironmentProbe
{
	private static readonly (string Match, string Label)[] KnownProfiles = new(string, string)[5]
	{
		("G1638-01", "GPD WIN Max 3（内置适配）"),
		("G1618-05", "GPD WIN 5（内置适配）"),
		("G1622-01", "GPD Duo（内置适配）"),
		("G1618-04", "GPD WIN 4（内置适配）"),
		("G1619-06", "GPD WIN Max 3（内置适配）")
	};

	private static string ProbeDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool");

	private static string AdaptFile => Path.Combine(ProbeDir, "adapt.json");

	public static object Build(EnvironmentProbeInput input)
	{
		List<object> items = new List<object>();
		bool flag = false;
		bool flag2 = false;
		try
		{
			string detail = Environment.OSVersion.VersionString + "（" + (Environment.Is64BitOperatingSystem ? "x64" : "x86") + "）";
			Add(items, "os", "系统版本", "基础", "ok", detail);
		}
		catch (Exception ex)
		{
			Add(items, "os", "系统版本", "基础", "fail", ex.Message);
			flag = true;
		}
		if (input.Elevated)
		{
			Add(items, "elevated", "管理员权限", "基础", "ok", "当前以管理员身份运行");
		}
		else
		{
			Add(items, "elevated", "管理员权限", "基础", "fail", "未以管理员运行：风扇与功耗控制不可用");
			flag = true;
		}
		string text = input.DmiBoard?.Trim() ?? string.Empty;
		string text2 = $"{input.Manufacturer} | {input.ProductName} | {text}".Trim(' ', '|');
		Add(items, "dmi", "机型指纹", "识别", string.IsNullOrWhiteSpace(text) ? "warn" : "ok", text2);
		if (string.IsNullOrWhiteSpace(text))
		{
			flag2 = true;
		}
		Add(items, "cpu", "CPU", "识别", string.IsNullOrWhiteSpace(input.CpuName) ? "warn" : "ok", string.IsNullOrWhiteSpace(input.CpuName) ? "未读取到 CPU 名称" : input.CpuName);
		Add(items, "gpu", "显卡", "识别", string.IsNullOrWhiteSpace(input.GpuName) ? "warn" : "ok", string.IsNullOrWhiteSpace(input.GpuName) ? "未读取到显卡名称" : input.GpuName);
		if (input.ScreenWidth > 0 && input.ScreenHeight > 0)
		{
			Add(items, "display", "屏幕", "识别", "ok", $"{input.ScreenWidth}x{input.ScreenHeight} · {input.ScreenDpi} DPI");
		}
		else
		{
			Add(items, "display", "屏幕", "识别", "warn", "未读取到主屏参数");
			flag2 = true;
		}
		string text3 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO", "PawnIOLib.dll");
		bool flag3 = File.Exists(text3);
		if (input.PawnIoInstalled || flag3)
		{
			Add(items, "pawnio", "PawnIO 驱动", "通道", "ok", flag3 ? text3 : "驱动已安装");
		}
		else
		{
			Add(items, "pawnio", "PawnIO 驱动", "通道", "fail", "未检测到 PawnIO，风扇/功耗/温度不可用");
			flag = true;
		}
		if (input.ServiceRunning)
		{
			Add(items, "service", "硬件服务", "通道", "ok", "硬件控制服务运行中");
		}
		else
		{
			Add(items, "service", "硬件服务", "通道", "fail", "硬件控制服务未运行");
			flag = true;
		}
		if (input.EcReady)
		{
			Add(items, "ec", "EC 通道", "通道", "ok", "可读写（风扇转速/PWM 可用）");
		}
		else
		{
			Add(items, "ec", "EC 通道", "通道", "fail", "不可用：风扇控制与转速读数会失效");
			flag = true;
		}
		if (input.SmuReady)
		{
			Add(items, "smu", "SMU 通道", "通道", "ok", string.IsNullOrWhiteSpace(input.PmTableVersion) ? "可读" : ("可读 · PM 表 " + input.PmTableVersion));
		}
		else
		{
			Add(items, "smu", "SMU 通道", "通道", "warn", "不可读：TDP 直写与功耗估算会降级");
			flag2 = true;
		}
		string text4 = string.Empty;
		string text5 = "warn";
		GpdBoardEcSpec? gpdSpec = GpdBoardHardwareCatalog.Match(input.Manufacturer, input.ProductName, text);
		if (gpdSpec != null)
		{
			text4 = gpdSpec.DisplayName + "（内置适配）";
			text5 = "ok";
		}
		else
		{
			HandheldDeviceSpec? handheldSpec = HandheldBrandCatalog.Match(input.Manufacturer, input.ProductName, text);
			if (handheldSpec != null && !handheldSpec.DeviceId.StartsWith("unverified-",StringComparison.Ordinal))
			{
				bool isAsusRog = handheldSpec.DeviceId.StartsWith("asus-rog-", StringComparison.Ordinal) && !handheldSpec.DeviceId.Contains("ally", StringComparison.Ordinal);
				text4 = handheldSpec.DeviceId=="xiaomi-book-pro"
                    ? (string.IsNullOrWhiteSpace(input.ProductName) ? "Xiaomi / Redmi" : input.ProductName)+"（笔记本适配）"
                    : handheldSpec.DisplayName + (isAsusRog ? "（华硕 ROG 适配）" : "（掌机适配）");
				text5 = "ok";
			}
		}
		if (text5 != "ok")
		{
			(string, string)[] knownProfiles = KnownProfiles;
			for (int i = 0; i < knownProfiles.Length; i++)
			{
				(string, string) tuple = knownProfiles[i];
				if (!string.IsNullOrWhiteSpace(text) && text.Contains(tuple.Item1, StringComparison.OrdinalIgnoreCase))
				{
					text4 = tuple.Item2;
					text5 = "ok";
					break;
				}
			}
		}
		if (text5 == "ok")
		{
			Add(items, "profile", "适配档案", "适配", "ok", text4);
		}
		else
		{
			text4 = (string.IsNullOrWhiteSpace(text) ? "未识别机型" : ("未收录机型（" + text + "）"));
			string fallbackNote = (input.ServiceRunning && (input.SmuReady || input.EcReady)) ? "：已按探测通道启用基础功能，可导出诊断包提交适配" : "：以只读模式运行，可导出诊断包";
			Add(items, "profile", "适配档案", "适配", "warn", text4 + fallbackNote);
			flag2 = true;
		}
		string gpuVendor = DeviceProfileDetector.DetectGpuVendor(input.GpuName);
		HardwareFingerprint hardwareFingerprint = HardwareCapabilityMatrix.BuildFingerprint(text, input.CpuName, string.Empty, input.PmTableVersion, gpuVendor);
		HandheldDeviceSpec? matchedFanSpec = HandheldBrandCatalog.Match(input.Manufacturer, input.ProductName, text);
		bool hasVendorFan = (matchedFanSpec?.HasVerifiedFanWrite ?? false) && input.EcReady;
		string? vendorFanProvider = matchedFanSpec?.FanBackend == HandheldFanBackendKind.AsusAtkAcpi ? "asus-atkacpi"
			: matchedFanSpec?.FanBackend == HandheldFanBackendKind.LenovoLegionWmi ? "lenovo-wmi" : null;
		IReadOnlyList<CapabilityEntry> readOnlyList = HardwareCapabilityMatrix.Probe(hardwareFingerprint, input.ServiceRunning, input.SmuReady, input.EcReady, input.PawnIoInstalled, input.GpdDeviceConnected, input.Elevated, gpuVendor, hasVendorFan, vendorFanProvider);
		foreach (CapabilityEntry item in readOnlyList)
		{
			Add(items, "cap-" + item.Id, item.Label, "能力", HardwareCapabilityMatrix.StatusKey(item.Status), $"{HardwareCapabilityMatrix.StatusText(item.Status)} · 通路 {(string.IsNullOrWhiteSpace(item.Provider) ? "无" : item.Provider)} · {item.Detail}" + ((item.Status == CapStatus.Likely) ? "（未实测）" : string.Empty));
		}
		if (readOnlyList.Any((CapabilityEntry c) => c.Status == CapStatus.Unsupported))
		{
			flag2 = true;
		}
		string text6 = (flag ? "fail" : (flag2 ? "warn" : "ok"));
		string level = text6;
		string levelText = ((text6 == "ok") ? "适配成功" : ((!(text6 == "warn")) ? "未适配" : "部分可用"));
		var anon = new
		{
			ok = true,
			level = level,
			levelText = levelText,
			generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
			fingerprint = text2,
			board = text,
			profile = text4,
			capabilityFingerprint = new
			{
				key = hardwareFingerprint.Key,
				platform = hardwareFingerprint.PlatformFamily,
				platformKind = hardwareFingerprint.PlatformKind,
				cpuVendor = hardwareFingerprint.CpuVendor,
				family = hardwareFingerprint.Family,
				model = hardwareFingerprint.Model,
				stepping = hardwareFingerprint.Stepping,
				smuVersion = hardwareFingerprint.SmuVersion,
				pmTableVersion = hardwareFingerprint.PmTableVersion
			},
			capabilities = readOnlyList.Select((CapabilityEntry c) => new
			{
				id = c.Id,
				label = c.Label,
				status = HardwareCapabilityMatrix.StatusKey(c.Status),
				statusText = HardwareCapabilityMatrix.StatusText(c.Status),
				provider = c.Provider,
				evidence = c.Evidence,
				detail = c.Detail
			}).ToArray(),
			items = items
		};
		TryCacheAdapt(anon, text6, text2);
		return anon;
	}

	private static void Add(List<object> items, string id, string label, string group, string status, string detail)
	{
		items.Add(new { id, label, group, status, detail });
	}

	private static void TryCacheAdapt(object report, string level, string fingerprint)
	{
		try
		{
			Directory.CreateDirectory(ProbeDir);
			var value = new
			{
				generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
				level = level,
				fingerprint = fingerprint,
				report = report
			};
			File.WriteAllText(AdaptFile, JsonSerializer.Serialize(value, new JsonSerializerOptions
			{
				WriteIndented = true,
				Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
			}));
		}
		catch
		{
		}
	}

	public static string BuildReportText()
	{
		List<string> list = new List<string>
		{
			"# MaxTool 适配报告",
			$"# 导出时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}",
			$"# 版本：{typeof(EnvironmentProbe).Assembly.GetName().Version}",
			"# 机器：" + Environment.MachineName + " / " + Environment.UserName,
			string.Empty,
			"## 系统",
			"OS          : " + Environment.OSVersion.VersionString,
			$"64bit       : {Environment.Is64BitOperatingSystem}",
			$"Processors  : {Environment.ProcessorCount}",
			$"CLR         : {Environment.Version}",
			string.Empty,
			"## DMI"
		};
		foreach (var (value, value2) in ReadBiosRegistry())
		{
			list.Add($"{value,-14}: {value2}");
		}
		list.Add(string.Empty);
		list.Add("## 最近一次探测");
		try
		{
			list.Add(File.Exists(AdaptFile) ? File.ReadAllText(AdaptFile) : "(尚未探测)");
		}
		catch (Exception ex)
		{
			list.Add("(读取失败：" + ex.Message + ")");
		}
		list.Add(string.Empty);
		list.Add("## 风扇日志尾部");
		try
		{
			string path = Path.Combine(ProbeDir, "fan-debug.log");
			if (File.Exists(path))
			{
				string[] array = File.ReadAllLines(path);
				for (int i = Math.Max(0, array.Length - 120); i < array.Length; i++)
				{
					list.Add(array[i]);
				}
			}
			else
			{
				list.Add("(无 fan-debug.log)");
			}
		}
		catch (Exception ex2)
		{
			list.Add("(读取失败：" + ex2.Message + ")");
		}
		return string.Join(Environment.NewLine, list);
	}

	public static object Export()
	{
		string[] array = BuildReportText().Split(Environment.NewLine);
		string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"MaxTool-适配报告-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
		File.WriteAllLines(path, array, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
		return new
		{
			ok = true,
			path = path,
			lines = array.Length
		};
	}

	private static IEnumerable<(string Key, string Value)> ReadBiosRegistry()
	{
		List<(string, string)> list = new List<(string, string)>();
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("HARDWARE\\DESCRIPTION\\System\\BIOS");
			if (registryKey != null)
			{
				string[] array = new string[9] { "SystemManufacturer", "SystemProductName", "SystemVersion", "BaseBoardManufacturer", "BaseBoardProduct", "BaseBoardVersion", "BIOSVendor", "BIOSVersion", "BIOSReleaseDate" };
				foreach (string text in array)
				{
					if (registryKey.GetValue(text) is string text2 && !string.IsNullOrWhiteSpace(text2))
					{
						list.Add((text, text2.Trim()));
					}
				}
			}
		}
		catch
		{
		}
		return list;
	}
}
