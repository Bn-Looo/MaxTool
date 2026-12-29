using System;
using System.Collections.Generic;
using MaxTool.Core.Models;

namespace MaxTool.App.Native;

public static class OptiCompatCatalog
{
	public static OptiCompatAdvice Inspect(GameEntry game)
	{
		ArgumentNullException.ThrowIfNull(game, "game");
		AntiCheatInfo antiCheat = game.AntiCheat;
		bool flag = antiCheat?.HasAntiCheat ?? false;
		if (!flag)
		{
			AntiCheatRiskLevel? antiCheatRiskLevel = antiCheat?.RiskLevel;
			bool flag2 = ((antiCheatRiskLevel.HasValue && (uint)(antiCheatRiskLevel.GetValueOrDefault() - 1) <= 1u) ? true : false);
			flag = flag2;
		}
		int num;
		if (!flag)
		{
			List<string>? list = antiCheat?.DetectedSystems;
			num = ((list != null && list.Count > 0) ? 1 : 0);
		}
		else
		{
			num = 1;
		}
		bool flag3 = (byte)num != 0;
		bool flag4 = game.Architecture == PeArchitecture.X86;
		bool flag5 = game.Architecture == PeArchitecture.X64 && !string.IsNullOrWhiteSpace(game.MainExecutablePath);
		bool flag6 = !string.IsNullOrWhiteSpace(game.TargetRenderDirectory) || !string.IsNullOrWhiteSpace(game.InstallDirectory);
		bool flag7 = !game.IsWritable;
		bool flag8 = game.Injection?.IsInjected ?? false;
		string text = (flag8 ? SafeDisplayName(game.Injection?.ProxyDllName) : "");
		UpscalerCapabilities nativeUpscalers = game.NativeUpscalers;
		List<string> list2 = new List<string>(5);
		if (nativeUpscalers != null && nativeUpscalers.HasDlss)
		{
			list2.Add("DLSS");
		}
		if (nativeUpscalers != null && nativeUpscalers.HasDlssG)
		{
			list2.Add("DLSS-G");
		}
		if (nativeUpscalers != null && nativeUpscalers.HasFsr)
		{
			list2.Add("FSR");
		}
		if (nativeUpscalers != null && nativeUpscalers.HasXeSs)
		{
			list2.Add("XeSS");
		}
		if (nativeUpscalers != null && nativeUpscalers.HasStreamline)
		{
			list2.Add("Streamline");
		}
		int num2;
		if (list2.Count == 0)
		{
			List<string>? list3 = nativeUpscalers?.DetectedDlls;
			num2 = ((list3 != null && list3.Count > 0) ? 1 : 0);
		}
		else
		{
			num2 = 0;
		}
		bool flag9 = (byte)num2 != 0;
		bool flag10 = list2.Count > 0 || flag9;
		IReadOnlyList<OptiEvidenceItem> checks = Array.AsReadOnly(new OptiEvidenceItem[5]
		{
			new OptiEvidenceItem("antiCheat", flag3 ? "restricted" : "unconfirmed", flag3 ? "扫描记录有反作弊迹象，请不要使用外加画质组件。" : "扫描记录没有明确的反作弊告警，这不表示游戏允许使用外加组件。"),
			new OptiEvidenceItem("architecture", flag4 ? "restricted" : (flag5 ? "observed" : "unconfirmed"), flag4 ? "扫描记录显示为 32 位，不适用当前 64 位方案。" : (flag5 ? "扫描记录识别出 64 位主程序。" : "没有可用于核对的 64 位主程序。")),
			new OptiEvidenceItem("directory", flag7 ? "restricted" : ((flag6 && flag5) ? "observed" : "unconfirmed"), flag7 ? "扫描记录标记目标目录不可写。" : ((flag6 && flag5) ? "扫描记录包含目录与可写标记；这里没有重新测试写入。" : "现有扫描记录不足以确认目标目录可写。")),
			new OptiEvidenceItem("components", flag10 ? "observed" : "unconfirmed", (list2.Count > 0) ? ("扫描记录发现 " + string.Join("、", list2) + " 文件迹象；不代表已启用。") : (flag9 ? "扫描记录发现未分类的组件文件；无法确认具体技术。" : "扫描记录没有识别到相关文件；不能据此判断游戏不支持。")),
			new OptiEvidenceItem("registration", flag8 ? "observed" : "unconfirmed", (!flag8) ? "没有已登记的画质组件。这不是未安装、可安装或代理可用的证明。" : ((text.Length > 0) ? ("MaxTool 有 " + text + " 的登记记录，实际加载状态未验证。") : "MaxTool 有画质组件登记记录，代理文件名与实际加载状态未验证。"))
		});
		if (flag3)
		{
			return new OptiCompatAdvice("not_working", "", "", "发现反作弊迹象，不建议使用第三方画质组件。", checks, "优先使用游戏自带的画质或帧生成设置；不要尝试第三方组件。");
		}
		if (flag4)
		{
			return new OptiCompatAdvice("not_working", "", "", "当前扫描到的是 32 位程序，不适用内置的 64 位方案。", checks, "若选到了启动器，请在游戏详情核对真正的游戏主程序后重新扫描。");
		}
		if (flag8)
		{
			return new OptiCompatAdvice("installed", text, "", "游戏扫描发现已登记的画质组件。文件状态不能证明游戏已加载组件或开启帧生成。", checks, flag7 ? "目录当前不可写；不要覆盖文件，先核对原组件和目录状态。" : "在游戏内检查组件的实际状态；不要仅凭登记再次安装或覆盖原组件。");
		}
		if (flag7)
		{
			return new OptiCompatAdvice("caution", "", "", "当前游戏目录不可写，没有可确认的安装方案。", checks, "核对游戏目录和实际主程序，修正选择后可重新扫描；这里不会修改权限。");
		}
		if (!flag5)
		{
			return new OptiCompatAdvice("reference", "", "", "未能确认 64 位游戏主程序，暂不给出安装建议。", checks, "在游戏详情核对实际主程序并重新扫描；未确认前不要依据猜测选择代理文件。");
		}
		if (nativeUpscalers != null && nativeUpscalers.HasDlssG)
		{
			return new OptiCompatAdvice("reference", "", "dlssg", "本地扫描发现原生 DLSS-G 文件；这不是已启用、已兼容或代理 DLL 可用的证明。", checks, "先在游戏的画质菜单确认是否提供原生帧生成。这里不会为游戏选择代理文件。");
		}
		return new OptiCompatAdvice("reference", "", "", flag10 ? "本地扫描发现超分组件，但尚无可确认的代理 DLL 或帧生成兼容结论。" : "本地扫描未发现可用于判断兼容性的组件，不猜测代理 DLL。", checks, "可先检查游戏自带的画质设置；没有已验证的本地配置时，不建议猜测代理文件。");
	}

	private static string SafeDisplayName(string? value)
	{
		if (string.IsNullOrEmpty(value) || value.Length > 64 || !value.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
		{
			return string.Empty;
		}
		foreach (char c in value)
		{
			if (!char.IsAsciiLetterOrDigit(c) && c != '.' && c != '-' && c != '_')
			{
				return string.Empty;
			}
		}
		return value;
	}
}
