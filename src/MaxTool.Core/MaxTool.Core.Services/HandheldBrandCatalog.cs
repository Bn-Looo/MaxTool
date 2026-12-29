using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public static class HandheldBrandCatalog
{
	public static IReadOnlyList<HandheldDeviceSpec> AllSpecs { get; } = new HandheldDeviceSpec[22]
	{
		new HandheldDeviceSpec("asus-rog-ally", "ASUS", "ROG ALLY", HandheldFanBackendKind.AsusAtkAcpi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 ATKACPI 接口直控双风扇"),
		new HandheldDeviceSpec("asus-rog-ally-x", "ASUS", "ROG ALLY X", HandheldFanBackendKind.AsusAtkAcpi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 ATKACPI 接口直控双风扇"),
		new HandheldDeviceSpec("asus-rog-xbox-ally", "ASUS", "ROG XBOX ALLY", HandheldFanBackendKind.AsusAtkAcpi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 ATKACPI 接口直控双风扇"),
		new HandheldDeviceSpec("asus-rog-flow-z13", "ASUS", "ROG FLOW Z13", HandheldFanBackendKind.AsusAtkAcpi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 ATKACPI 接口直控双风扇"),
		new HandheldDeviceSpec("asus-rog-zephyrus-g14", "ASUS", "ROG ZEPHYRUS G14", HandheldFanBackendKind.AsusAtkAcpi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 ATKACPI 接口直控双风扇与显卡模式"),
		new HandheldDeviceSpec("asus-rog-zephyrus-g16", "ASUS", "ROG ZEPHYRUS G16", HandheldFanBackendKind.AsusAtkAcpi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 ATKACPI 接口直控双风扇与显卡模式"),
		new HandheldDeviceSpec("asus-rog-flow-x", "ASUS", "ROG FLOW X13 / X16", HandheldFanBackendKind.AsusAtkAcpi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 ATKACPI 接口直控双风扇与显卡模式"),
		new HandheldDeviceSpec("asus-rog-generic", "ASUS", "ASUS ROG / TUF", HandheldFanBackendKind.AsusAtkAcpi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "通用华硕 ATKACPI 双风扇与显卡模式"),
		new HandheldDeviceSpec("lenovo-legion-go", "Lenovo", "LEGION GO", HandheldFanBackendKind.LenovoLegionWmi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 Lenovo WMI 接口控速与模式切换"),
		new HandheldDeviceSpec("lenovo-legion-go-s", "Lenovo", "LEGION GO S", HandheldFanBackendKind.LenovoLegionWmi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 Lenovo WMI 接口控速与模式切换"),
		new HandheldDeviceSpec("lenovo-legion-go-2", "Lenovo", "LEGION GO 2", HandheldFanBackendKind.LenovoLegionWmi, -1, 0, 0, 0, 0, 0, 0, 0, 100, HasVerifiedFanWrite: true, "官方 Lenovo WMI 接口控速与模式切换"),
		new HandheldDeviceSpec("ayaneo-2-series", "AYANEO", "AYANEO 2 / 2S / KUN", HandheldFanBackendKind.GenericPawnIoSuperIo, 1, 1098, 1, 0, 50250, 1099, 50251, 6153, 100, HasVerifiedFanWrite: true, "签名 PawnIO SuperIO 4E/4F"),
		new HandheldDeviceSpec("ayaneo-air-series", "AYANEO", "AYANEO AIR / AIR 1S", HandheldFanBackendKind.GenericPawnIoSuperIo, 1, 1098, 1, 0, 50250, 1099, 50251, 6147, 100, HasVerifiedFanWrite: true, "签名 PawnIO SuperIO 4E/4F"),
		new HandheldDeviceSpec("ayaneo-air-plus-6800u", "AYANEO", "AYANEO AIR PLUS 6800U", HandheldFanBackendKind.GenericPawnIoSuperIo, 1, 53704, 165, 0, 0, 6148, 0, 6148, 255, HasVerifiedFanWrite: true, "签名 PawnIO SuperIO 4E/4F"),
		new HandheldDeviceSpec("onexplayer-amd", "ONEXPLAYER", "ONEXPLAYER", HandheldFanBackendKind.GenericPawnIoSuperIo, 1, 1098, 1, 0, 0, 1099, 0, 6153, 100, HasVerifiedFanWrite: true, "签名 PawnIO SuperIO 4E/4F"),
		new HandheldDeviceSpec("aokzoe-a1", "AOKZOE", "AOKZOE A1 / A1 PRO", HandheldFanBackendKind.GenericPawnIoSuperIo, 1, 1098, 1, 0, 0, 1099, 0, 6153, 100, HasVerifiedFanWrite: true, "签名 PawnIO SuperIO 4E/4F"),
		new HandheldDeviceSpec("ayn-loki-max", "AYN", "AYN LOKI MAX", HandheldFanBackendKind.GenericPawnIoSuperIo, 0, 784, 0, 1, 0, 785, 0, 0, 128, HasVerifiedFanWrite: true, "签名 PawnIO SuperIO 2E/2F"),
		new HandheldDeviceSpec("linglong-arb33p", "LingLong", "LINGLONG ARB33P", HandheldFanBackendKind.GenericPawnIoSuperIo, 1, 3842, 108, 0, 0, 6153, 0, 536, 184, HasVerifiedFanWrite: true, "签名 PawnIO SuperIO 4E/4F"),
		new HandheldDeviceSpec("msi-claw", "MSI", "MSI CLAW", HandheldFanBackendKind.None, -1, 0, 0, 0, 0, 0, 0, 0, 0, HasVerifiedFanWrite: false, "功耗/核显/大小核可用；风扇保持安全 BIOS 自动"),
		new HandheldDeviceSpec("zotac-zone", "ZOTAC", "ZOTAC ZONE", HandheldFanBackendKind.None, -1, 0, 0, 0, 0, 0, 0, 0, 0, HasVerifiedFanWrite: false, "AMD SMU 功耗/核显可用；风扇保持安全 BIOS 自动"),
		new HandheldDeviceSpec("orangepi-neo", "OrangePi", "ORANGEPI NEO", HandheldFanBackendKind.None, -1, 0, 0, 0, 0, 0, 0, 0, 0, HasVerifiedFanWrite: false, "AMD SMU 功耗/核显可用；风扇保持安全 BIOS 自动"),
		new HandheldDeviceSpec("xiaomi-book-pro", "XIAOMI", "Xiaomi Book Pro 14", HandheldFanBackendKind.None, -1, 0, 0, 0, 0, 0, 0, 0, 0, HasVerifiedFanWrite: false, "Intel/AMD 功耗/大小核/频率可用；风扇保持安全 BIOS 自动")
	};


	private static readonly System.Text.RegularExpressions.Regex AsusDesktopChipsetRegex = new System.Text.RegularExpressions.Regex(
		@"\b(?:[ABXZ]\d{3}[A-Z]?|H\d{3}[A-Z]?|TRX\d{2}|WRX\d{2})\b",
		System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

	private static readonly System.Text.RegularExpressions.Regex AsusLaptopModelRegex = new System.Text.RegularExpressions.Regex(
		@"\b(?:ALLY|RC7[1-4][A-Z0-9]*|ZEPHYRUS|FLOW\s*[XZ]\d{1,2}|SCAR|G[AUVZ]\d{3}[A-Z0-9]*|G[5-8]\d{2}[A-Z0-9]*|F[AX]\d{3}[A-Z0-9]*|TUF\s+GAMING\s+[AF]\d{2})\b",
		System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

	public static bool IsAsusDesktopMotherboard(string? productName, string? baseboardProduct)
	{
		string prod = (productName ?? string.Empty).Trim();
		string board = (baseboardProduct ?? string.Empty).Trim();
		string combined = $"{prod} {board}".Trim();
		if (string.IsNullOrWhiteSpace(combined))
		{
			return false;
		}
		if (AsusLaptopModelRegex.IsMatch(combined))
		{
			return false;
		}
		bool placeholderProd = string.IsNullOrWhiteSpace(prod)
			|| prod.Equals("System Product Name", StringComparison.OrdinalIgnoreCase)
			|| prod.Equals("To Be Filled By O.E.M.", StringComparison.OrdinalIgnoreCase)
			|| prod.Equals("Default string", StringComparison.OrdinalIgnoreCase);
		if (AsusDesktopChipsetRegex.IsMatch(board))
		{
			return true;
		}
		if (Has(board, "PRIME ") || Has(board, "PROART ") || Has(board, "CROSSHAIR") || Has(board, "MAXIMUS")
			|| Has(board, "APEX") || Has(board, "DARK HERO") || Has(board, "FORMULA") || Has(board, "WIFI"))
		{
			return true;
		}
		if (placeholderProd && (Has(board, "TUF GAMING") || Has(board, "ROG STRIX")))
		{
			return true;
		}
		return false;
	}

	public static HandheldDeviceSpec? Match(string? manufacturer, string? productName, string? baseboardProduct)
	{
		string text = $"{manufacturer} {productName} {baseboardProduct}".Trim();
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		if (Has(text, "ASUS") && IsAsusDesktopMotherboard(productName, baseboardProduct))
		{
			return null;
		}
		if (Has(text, "RC72LA") || Has(text, "ALLY X"))
		{
			return Find("asus-rog-ally-x");
		}
		if (Has(text, "RC73XA") || Has(text, "RC74XA"))
		{
			return Find("asus-rog-xbox-ally");
		}
		if (Has(text, "GZ301") || Has(text, "GZ302") || Has(text, "FLOW Z13"))
		{
			return Find("asus-rog-flow-z13");
		}
		if (Has(text, "GU405") || Has(text, "GA403") || Has(text, "GA402") || Has(text, "GA401") || Has(text, "ZEPHYRUS G14"))
		{
			return Find("asus-rog-zephyrus-g14");
		}
		if (Has(text, "GU605") || Has(text, "GA605") || Has(text, "GU604") || Has(text, "GU603") || Has(text, "ZEPHYRUS G16"))
		{
			return Find("asus-rog-zephyrus-g16");
		}
		if (Has(text, "GV301") || Has(text, "GV302") || Has(text, "GV601") || Has(text, "FLOW X13") || Has(text, "FLOW X16"))
		{
			return Find("asus-rog-flow-x");
		}
		if (Has(text, "RC71L") || Has(text, "ROG ALLY"))
		{
			return Find("asus-rog-ally");
		}
		if (Has(text, "ASUS") && (Has(text, "ROG") || Has(text, "TUF") || Has(text, "ZEPHYRUS") || Has(text, "STRIX") || Has(text, "FLOW")))
		{
			return Find("asus-rog-generic");
		}
		if (Has(text, "8ARP1") || Has(text, "LEGION GO S"))
		{
			return Find("lenovo-legion-go-s");
		}
		if (Has(text, "8ASP2") || Has(text, "LEGION GO 2"))
		{
			return Find("lenovo-legion-go-2");
		}
		if (Has(text, "83E1") || Has(text, "8APU1") || Has(text, "LEGION GO"))
		{
			return Find("lenovo-legion-go");
		}
        // Register mappings are board-specific. A vendor name alone does not grant
        // EC write permission; known product aliases stay supported, unknowns stay identifiable/read-only.
        bool Model(params string[] aliases) => Array.Exists(aliases, x =>
            string.Equals(productName?.Trim(), x, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(baseboardProduct?.Trim(), x, StringComparison.OrdinalIgnoreCase));
        string maker=(manufacturer ?? "").Trim();
        bool Vendor(params string[] words) => Array.Exists(words, x => System.Text.RegularExpressions.Regex.IsMatch(maker,
            @"(?i)(?<![A-Z0-9])"+System.Text.RegularExpressions.Regex.Escape(x)+@"(?![A-Z0-9])"));
        if (Vendor("AYANEO","AYA NEO"))
        {
            var candidates = new List<string>();
            if (Model("AYANEO AIR PLUS 6800U", "AIR PLUS 6800U")) candidates.Add("ayaneo-air-plus-6800u");
            if (Model("AYANEO AIR","AIR","AYANEO AIR 1S","AIR 1S")) candidates.Add("ayaneo-air-series");
            if (Model("AYANEO 2","AYA NEO 2","AYANEO 2S","AYA NEO 2S","AYANEO KUN","KUN")) candidates.Add("ayaneo-2-series");
            return candidates.Count == 1 ? Find(candidates[0]) : Unverified("AYANEO");
        }
        if (Vendor("ONEXPLAYER","ONE-NETBOOK","ONE NETBOOK"))
        {
            if (Model("ONEXPLAYER X1 MINI","X1 MINI","ONEXPLAYER F1 PRO","F1 PRO")) return Find("onexplayer-amd");
            return Unverified("ONEXPLAYER");
        }
        if (Vendor("AOKZOE"))
            return Model("AOKZOE A1","A1","AOKZOE A1 PRO","A1 PRO") ? Find("aokzoe-a1") : Unverified("AOKZOE");
        if (Vendor("AYN") && Has(text,"LOKI"))
            return Model("AYN LOKI MAX","LOKI MAX") ? Find("ayn-loki-max") : Unverified("AYN");
        if (Vendor("LINGLONG"))
            return Model("ARB33P","LINGLONG ARB33P") ? Find("linglong-arb33p") : Unverified("LingLong");
		if (Has(text, "CLAW") && (Has(text, "MSI") || Has(text, "MICRO-STAR") || Has(text, "A1M") || Has(text, "A2VM")))
		{
			return Find("msi-claw");
		}
		if (Has(text, "ZOTAC") && Has(text, "ZONE"))
		{
			return Find("zotac-zone");
		}
		if (Has(text, "ORANGEPI") && Has(text, "NEO"))
		{
			return Find("orangepi-neo");
		}
		if (Vendor("XIAOMI", "TIMI") && (Has(text, "TM2424") || Has(text, "XIAOMI BOOK PRO") || Has(text, "REDMI BOOK PRO") || Has(text, "REDMIBOOK PRO")))
		{
			return Find("xiaomi-book-pro");
		}
		return null;
	}

	private static HandheldDeviceSpec Unverified(string brand) => new HandheldDeviceSpec("unverified-"+brand.ToLowerInvariant(),brand,brand+" (型号待确认)",HandheldFanBackendKind.None,-1,0,0,0,0,0,0,0,0,false,"型号未验证，风扇保持安全 BIOS 自动");

	private static HandheldDeviceSpec? Find(string id)
	{
		for (int i = 0; i < AllSpecs.Count; i++)
		{
			if (AllSpecs[i].DeviceId == id)
			{
				return AllSpecs[i];
			}
		}
		return null;
	}

	private static bool Has(string text, string token)
	{
		return text.Contains(token, StringComparison.OrdinalIgnoreCase);
	}
}
