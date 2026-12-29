using System;
using System.Collections.Generic;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;

namespace MaxTool.Core.Config;

public static class GameDefaultRecommender
{
	public static GameDefaultRecommendation Recommend(GameEntry game, HardwareRecommendContext hw, OptiCommunityCompatEntry? community)
	{
		InjectionPreset byId = PresetCatalog.GetById(hw.IsOnBatteryHandheld ? "handheld-lite-xefg" : "strix-halo-quality");
		OptiScalerConfig optiScalerConfig = CloneConfig(byId.Config);
		if (game.AntiCheat.HasAntiCheat || game.Architecture == PeArchitecture.X86 || !game.NativeUpscalers.HasAnyUpscaler || (community != null && community.IsNotWorking))
		{
			return new GameDefaultRecommendation
			{
				Mode = "window_fg",
				PresetId = byId.Id,
				Config = optiScalerConfig,
				PreferOptiPatcher = false,
				CommunityMatched = (community != null),
				CommunityNoteShort = BuildShortNote(community)
			};
		}
		if (community != null && community.AllFgBroken)
		{
			optiScalerConfig.FgType = "nofg";
			optiScalerConfig.FgInputMode = "upscaler";
			optiScalerConfig.HudFixMode = "auto";
		}
		else if (game.NativeUpscalers.HasDlssG)
		{
			optiScalerConfig.FgInputMode = "dlssg";
			optiScalerConfig.XeFgMultiplier = 3;
			optiScalerConfig.FgType = (hw.IsNvidiaRtx40Or50 ? "dlssg" : "xefg");
			optiScalerConfig.HudFixMode = "auto";
		}
		else if (game.NativeUpscalers.HasFsrFg && (community == null || !community.FsrFgCrash))
		{
			optiScalerConfig.FgType = "optifg";
			optiScalerConfig.FgInputMode = "upscaler";
			optiScalerConfig.HudFixMode = "auto";
		}
		else
		{
			optiScalerConfig.FgType = "xefg";
			optiScalerConfig.FgInputMode = "upscaler";
			optiScalerConfig.XeFgMultiplier = 3;
			optiScalerConfig.HudFixMode = "true";
		}
		bool? flag = community?.ForceDxgiSpoof;
		if (flag.HasValue)
		{
			bool valueOrDefault = flag.GetValueOrDefault();
			optiScalerConfig.SpoofDxgi = valueOrDefault;
		}
		if (!string.IsNullOrWhiteSpace(community?.PreferredProxyDll))
		{
			bool flag2 = game.Platform == GamePlatform.Xbox || game.InstallDirectory.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase) || game.InstallDirectory.Contains("XboxGames", StringComparison.OrdinalIgnoreCase);
			if (!community.ProxyOnlyForXbox || flag2)
			{
				optiScalerConfig.ProxyDllName = community.PreferredProxyDll;
			}
		}
		if (community != null && community.ForceHudFixTrue)
		{
			optiScalerConfig.HudFixMode = "true";
		}
		if (community != null && community.FsrFgCrash && string.Equals(optiScalerConfig.FgType, "optifg", StringComparison.OrdinalIgnoreCase))
		{
			optiScalerConfig.FgType = "xefg";
		}
		return new GameDefaultRecommendation
		{
			Mode = "op",
			PresetId = byId.Id,
			Config = optiScalerConfig,
			PreferOptiPatcher = (community?.SupportsOptiPatcher ?? false),
			CommunityMatched = (community != null),
			CommunityNoteShort = BuildShortNote(community)
		};
	}

	public static (string NextFg, string NextFgLabel) GetNextFallbackFg(string? currentFg)
	{
		return (currentFg ?? string.Empty).Trim().ToLowerInvariant() switch
		{
			"dlssg" => (NextFg: "xefg", NextFgLabel: "XeFG 3X"), 
			"xefg" => (NextFg: "optifg", NextFgLabel: "OptiFG"), 
			"optifg" => (NextFg: "nofg", NextFgLabel: "关闭 OP 插帧"), 
			_ => (NextFg: "xefg", NextFgLabel: "XeFG 3X"), 
		};
	}

	public static LogFgAlert? EvaluateLogFgAlert(GameEntry game, InjectionEngine.OptiScalerLogSummary log)
	{
		if (!game.Injection.IsInjected || !log.HasLog)
		{
			return null;
		}
		string text = (game.Injection.AppliedConfig?.FgType ?? "xefg").Trim().ToLowerInvariant();
		if (text == "nofg")
		{
			return null;
		}
		bool flag = !string.IsNullOrEmpty(log.LoadedUpscaler) && string.IsNullOrEmpty(log.LoadedFrameGen);
		if (!log.FgInitErrorDetected && !flag)
		{
			return null;
		}
		(string NextFg, string NextFgLabel) nextFallbackFg = GetNextFallbackFg(text);
		string item = nextFallbackFg.NextFg;
		string item2 = nextFallbackFg.NextFgLabel;
		string reason = (log.FgInitErrorDetected ? "上次运行日志检测到插帧初始化异常" : ("上次运行仅加载 " + log.LoadedUpscaler + "，未检测到插帧生效"));
		return new LogFgAlert(game.Id, FgFailed: true, text, item, item2, reason);
	}

	public static OptiScalerConfig CloneConfig(OptiScalerConfig src)
	{
		return src.Clone();
	}

	private static string? BuildShortNote(OptiCommunityCompatEntry? entry)
	{
		if (entry == null)
		{
			return null;
		}
		List<string> list = new List<string>();
		if (entry.ForceDxgiSpoof == false)
		{
			list.Add("关 DXGI 伪装");
		}
		if (!string.IsNullOrEmpty(entry.PreferredProxyDll))
		{
			list.Add("代理 " + entry.PreferredProxyDll);
		}
		if (entry.AllFgBroken)
		{
			list.Add("OP 插帧不可用");
		}
		if (entry.SupportsOptiPatcher)
		{
			list.Add("支持 OptiPatcher");
		}
		if (list.Count <= 0)
		{
			return null;
		}
		return string.Join(" · ", list);
	}
}
