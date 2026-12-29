using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Services;

public static class GpdBoardHardwareCatalog
{
	private readonly record struct BoardEntry(string Id, string Label, string Token, GpdEcFamily Family, ushort? RpmOverride = null);

	private readonly record struct BusProfile(int Slot, byte AddrPort, byte DataPort, ushort EnableReg, ushort RpmReg, ushort PwmReg, int PwmMax, bool DualFan, bool Wm2Ctr);

	private static readonly BoardEntry[] KnownBoards = new BoardEntry[12]
	{
		new BoardEntry("gpd-g1638", "GPD WIN Max 3 (G1638-01)", "G1638-01", GpdEcFamily.Win5DualFan),
		new BoardEntry("gpd-win-5", "GPD Win 5 (Strix Halo)", "G1618-05", GpdEcFamily.Win5DualFan),
		new BoardEntry("gpd-win-mini-ultra", "GPD WIN MINI ULTRA", "G1688-09", GpdEcFamily.Win5DualFan, 1142),
		new BoardEntry("gpd-box", "GPD BOX", "G1668-01", GpdEcFamily.Win5DualFan, 1142),
		new BoardEntry("gpd-g1618-08", "GPD WIN (G1618-08)", "G1618-08", GpdEcFamily.Win5DualFan, 1142),
		new BoardEntry("gpd-duo", "GPD Duo", "G1622-01", GpdEcFamily.Win5DualFan),
		new BoardEntry("gpd-win-mini", "GPD Win Mini (7840U / 8840U / HX370)", "G1617-01/02", GpdEcFamily.WinMiniSingleFan),
		new BoardEntry("gpd-pocket-4", "GPD Pocket 4", "G1628-04", GpdEcFamily.WinMiniSingleFan),
		new BoardEntry("gpd-win-max-2", "GPD Win Max 2 (6800U / 7840U / 8840U / HX370)", "G1619-04/05", GpdEcFamily.WinMax2),
		new BoardEntry("gpd-win-4-7840u", "GPD Win 4 (7840U / 8840U / HX370)", "G1618-04 (Ver.1.0)", GpdEcFamily.WinMax2),
		new BoardEntry("gpd-win-4-6800u", "GPD Win 4 (6800U)", "G1618-04 (Default)", GpdEcFamily.Win4_6800U),
		new BoardEntry("gpd-micropc-2", "GPD MicroPC 2", "G1688-08", GpdEcFamily.MicroPc2)
	};

	private static readonly string[][] TokensPerBoard = KnownBoards.Select((BoardEntry entry) => SplitBoardToken(entry.Token)).ToArray();

	public static IReadOnlyList<GpdBoardEcSpec> AllSpecs { get; } = BuildSpecs();


	private static BusProfile GetBusProfile(GpdEcFamily family)
	{
		return family switch
		{
			GpdEcFamily.Win5DualFan => new BusProfile(1, 78, 79, 1146, 1144, 1146, 244, DualFan: true, Wm2Ctr: false), 
			GpdEcFamily.WinMiniSingleFan => new BusProfile(1, 78, 79, 1146, 1144, 1146, 244, DualFan: false, Wm2Ctr: false), 
			GpdEcFamily.WinMax2 => new BusProfile(1, 78, 79, 629, 536, 6153, 184, DualFan: false, Wm2Ctr: true), 
			GpdEcFamily.Win4_6800U => new BusProfile(0, 46, 47, 49937, 51328, 49937, 127, DualFan: false, Wm2Ctr: false), 
			GpdEcFamily.MicroPc2 => new BusProfile(1, 78, 79, 1146, 1142, 1146, 244, DualFan: false, Wm2Ctr: false), 
			_ => new BusProfile(1, 78, 79, 1146, 1144, 1146, 244, DualFan: false, Wm2Ctr: false), 
		};
	}

	private static string[] SplitBoardToken(string boardToken)
	{
		string text = boardToken.Split(' ', 2)[0];
		int num = text.IndexOf('/');
		if (num < 0)
		{
			return new string[1] { text };
		}
		string text2 = text.Substring(0, num);
		int num2 = text2.LastIndexOf('-');
		string text3 = ((num2 >= 0) ? text2.Substring(0, num2 + 1) : text2);
		string[] array = text.Split('/');
		string[] array2 = new string[array.Length];
		for (int i = 0; i < array.Length; i++)
		{
			array2[i] = ((i == 0) ? array[i] : (text3 + array[i]));
		}
		return array2;
	}

	private static GpdBoardEcSpec[] BuildSpecs()
	{
		GpdBoardEcSpec[] array = new GpdBoardEcSpec[KnownBoards.Length];
		for (int i = 0; i < KnownBoards.Length; i++)
		{
			BoardEntry boardEntry = KnownBoards[i];
			BusProfile busProfile = GetBusProfile(boardEntry.Family);
			array[i] = new GpdBoardEcSpec(boardEntry.Id, boardEntry.Label, boardEntry.Token, boardEntry.Family, GpdEcControlLevel.VerifiedReadWrite, busProfile.Slot, busProfile.AddrPort, busProfile.DataPort, busProfile.EnableReg, boardEntry.RpmOverride ?? busProfile.RpmReg, busProfile.PwmReg, busProfile.PwmMax, busProfile.DualFan, busProfile.Wm2Ctr, boardEntry.Id == "gpd-g1638");
		}
		return array;
	}

	public static GpdBoardEcSpec? Match(string? manufacturer, string? productName, string? baseboardProduct, string? baseboardVersion = null)
	{
        // EC layouts are write authority. Never infer a layout from a shared board
        // token, a generic SMBIOS Version/Default string, or an OEM lookalike.
        string vendor = (manufacturer ?? "").Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(vendor, @"(?i)(^|[^A-Z0-9])GPD($|[^A-Z0-9])")) return null;
        string identity = $"{productName} {baseboardProduct}";
        bool Token(string token) => System.Text.RegularExpressions.Regex.IsMatch(identity,
            @"(?i)(?<![A-Z0-9])" + System.Text.RegularExpressions.Regex.Escape(token) + @"(?![A-Z0-9])");
        // If either independent field explicitly identifies another GPD board, a
        // valid token in the other field cannot authorize it. Reject revision-like suffixes too.
        var boardIds=System.Text.RegularExpressions.Regex.Matches(identity,@"(?i)(?<![A-Z0-9])G[0-9]{4}-[A-Z0-9]+(?:-[A-Z0-9]+)*")
            .Select(m=>m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(boardIds.Length!=1 || !TokensPerBoard.Any(group=>group.Contains(boardIds[0],StringComparer.OrdinalIgnoreCase))) return null;
        var matches = KnownBoards.Select((b,i) => (b,i)).Where(x => TokensPerBoard[x.i].Any(Token)).ToArray();
        if (matches.Length == 1) return AllSpecs[matches[0].i];
        if (matches.Length != 2 || matches.Any(x => !x.b.Id.StartsWith("gpd-win-4-", StringComparison.Ordinal))) return null;
        bool legacy = Token("6800U");
        bool modern = Token("7840U") || Token("8840U") || Token("HX370") ||
            string.Equals(baseboardVersion?.Trim(), "Ver.1.0",StringComparison.OrdinalIgnoreCase);
        if (legacy == modern) return null;
        return AllSpecs[matches.Single(x => x.b.Id == (legacy ? "gpd-win-4-6800u" : "gpd-win-4-7840u")).i];
	}

	public static string ClassifyGpdControllerPid(ushort pid)
	{
		return pid switch
		{
			309 => "GPD Controller V1 (Win4/WM2/Mini2023)", 
			311 => "GPD Controller V2 (Win5/Mini2024+/WM2-2024+)", 
			_ => $"GPD HID (PID 0x{pid:X4})", 
		};
	}

	public static string FormatProbeReport(HardwareCompatProbeResult captured)
	{
		ArgumentNullException.ThrowIfNull(captured, "captured");
		List<string> list = new List<string>(16);
		list.Add("=== MaxTool 硬件只读适配探针报告 (Zero-Write Probe) ===");
		list.Add("MaxTool 版本: v" + captured.AppVersion + " | OS: " + captured.OsVersion);
		list.Add("DMI 厂商 / 型号: " + Show(captured.DmiManufacturer) + " / " + Show(captured.DmiProductName));
		list.Add($"DMI 主板 / 版本 / BIOS: {Show(captured.DmiBaseBoardProduct)} | Ver={Show(captured.DmiBaseBoardVersion)} | BIOS={Show(captured.DmiBiosVersion)}");
		list.Add("CPU / GPU: " + Show(captured.CpuName) + " | " + Show(captured.GpuName));
		list.Add("PawnIO & SMU: " + DescribeService(captured));
		HardwareEcProbeSnapshot hardwareEcProbeSnapshot = captured.EcProbe ?? new HardwareEcProbeSnapshot();
		list.Add($"EC 机型匹配: {Show(hardwareEcProbeSnapshot.MatchedModelName)} ({Show(hardwareEcProbeSnapshot.MatchedModelId)}) | Level={hardwareEcProbeSnapshot.ControlLevel} | Family={hardwareEcProbeSnapshot.EcFamily} | ZeroWrite={hardwareEcProbeSnapshot.ZeroWriteGuaranteed}");
		if (hardwareEcProbeSnapshot.Attempted)
		{
			list.Add($"EC 只读探测: ReadOk={hardwareEcProbeSnapshot.ReadSucceeded} | Slot={hardwareEcProbeSnapshot.LpcIoSlot} ({Show(hardwareEcProbeSnapshot.Ports)}) | ChipID={Show(hardwareEcProbeSnapshot.SuperIoChipIdHex)} | RPM={hardwareEcProbeSnapshot.ObservedRpm} (raw={Show(hardwareEcProbeSnapshot.RpmRawHex)})");
			list.Add(DescribeRegisters(hardwareEcProbeSnapshot));
		}
		if (!string.IsNullOrWhiteSpace(hardwareEcProbeSnapshot.Note))
		{
			list.Add("EC 探针备注: " + hardwareEcProbeSnapshot.Note);
		}
		AppendHidDevices(list, captured);
		string text = (string.IsNullOrWhiteSpace(captured.GyroSensorDetail) ? "" : (" (" + captured.GyroSensorDetail + ")"));
		list.Add("陀螺仪 IMU: " + (captured.GyroSensorAvailable ? "可用" : "未检测到") + text);
		return DiagnosticReportBuilder.SanitizePaths(string.Join(Environment.NewLine, list));
	}

	private static string DescribeService(HardwareCompatProbeResult captured)
	{
		if (!captured.HardwareServiceRunning)
		{
			return "SvcStopped | PawnIO=" + (captured.PawnIoInstalled ? "Installed" : "Missing");
		}
		string value = (captured.HwStapmLimitWatts.HasValue ? $"{captured.HwStapmLimitWatts.Value:F0}W" : "--");
		return $"SvcRunning (v{captured.HardwareDaemonVersion}) | SMU={(captured.SmuReady ? "Ready" : "NotReady")} | PM_SPL={value}";
	}

	private static string DescribeRegisters(HardwareEcProbeSnapshot ec)
	{
		string value = (string.IsNullOrWhiteSpace(ec.PwmWrite2ValHex) ? "" : (", PWM2=" + ec.PwmWrite2ValHex));
		string value2 = (string.IsNullOrWhiteSpace(ec.Wm2PwmCtrHex) ? "" : (" | WM2_CTR[1841..43]=" + ec.Wm2PwmCtrHex));
		return $"EC 寄存器快照: Manual[{Show(ec.ManualEnableRegHex)}]={Show(ec.ManualEnableValHex)} | PWM[{Show(ec.PwmWriteRegHex)}]={Show(ec.PwmWriteValHex)}{value} (Max={ec.PwmMax}){value2}";
	}

	private static void AppendHidDevices(List<string> report, HardwareCompatProbeResult captured)
	{
		if (captured.HidDevices.Count == 0)
		{
			report.Add("GPD 手柄 HID (VID_2F24): 未检测到 (请确认手柄开关处于手柄模式)");
			return;
		}
		report.Add($"GPD 手柄 HID (VID_2F24 共 {captured.HidDevices.Count} 个接口):");
		foreach (GpdHidProbeEntry hidDevice in captured.HidDevices)
		{
			report.Add($"  - {hidDevice.VidHex}:{hidDevice.PidHex} [{hidDevice.ControllerGeneration}] UP={hidDevice.UsagePageHex} U={hidDevice.UsageHex} In={hidDevice.InputReportLength}B Out={hidDevice.OutputReportLength}B");
		}
		if (!string.IsNullOrWhiteSpace(captured.GpdFirmwareX) || !string.IsNullOrWhiteSpace(captured.GpdFirmwareK))
		{
			report.Add("GPD V2 固件版本: X" + Show(captured.GpdFirmwareX) + " / K" + Show(captured.GpdFirmwareK));
		}
	}

	private static string Show(string? value)
	{
		if (!string.IsNullOrWhiteSpace(value))
		{
			return value.Trim();
		}
		return "--";
	}
}
