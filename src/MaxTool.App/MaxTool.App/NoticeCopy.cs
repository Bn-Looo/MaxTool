using System;
using MaxTool.Core.Services;

namespace MaxTool.App;

public static class NoticeCopy
{
	public static string Power(bool? onAc, int watts, bool verified, bool en = false)
	{
		string value = (onAc.HasValue ? (onAc.GetValueOrDefault() ? (en ? "AC" : "插电") : (en ? "Battery" : "电池")) : (en ? "Power" : "功耗"));
		if (!verified)
		{
			if (!en)
			{
				return $"{value} · 目标 {watts}W，未核验";
			}
			return $"{value} · {watts}W target, unverified";
		}
		return $"{value} · {watts}W";
	}

	public static string Battery(int percent, bool charging, bool en = false)
	{
		if (!charging)
		{
			if (!en)
			{
				return $"电量 {percent}% · 请接电源";
			}
			return $"Battery {percent}% · Plug in";
		}
		if (!en)
		{
			return $"充电中 · {percent}%";
		}
		return $"Charging · {percent}%";
	}

	public static string Caps(bool on, bool en = false)
	{
		if (!en)
		{
			if (!on)
			{
				return "大写 · 关";
			}
			return "大写 · 开";
		}
		if (!on)
		{
			return "Caps · Off";
		}
		return "Caps · On";
	}

	public static string Screenshot(string receipt, bool en = false)
	{
		if (!receipt.StartsWith("已截图保存：", StringComparison.Ordinal))
		{
			return receipt;
		}
		if (!en)
		{
			return "已保存截图";
		}
		return "Screenshot saved";
	}

	private static string FormatReleasedMemory(long freedBytes, long standbyFreedBytes)
	{
		long bytes = Math.Max(freedBytes, standbyFreedBytes);
		if (bytes >= 1073741824L)
		{
			return $"{(double)bytes / 1073741824.0:0.0}G";
		}
		if (bytes >= 10485760L)
		{
			return $"{Math.Round((double)bytes / 1048576.0):0}M";
		}
		return string.Empty;
	}

	public static string Clean(MemoryCleanTaskCoordinator.Status s, bool en = false)
	{
		string size = (s.Summary != null) ? FormatReleasedMemory(s.Summary.FreedBytes, s.Summary.StandbyFreedBytes) : string.Empty;
		string reasonTag = (!string.IsNullOrWhiteSpace(s.Summary?.ProtectedReason) && s.Summary!.ProtectedReason != "游戏进程")
			? (en ? $" ({s.Summary.ProtectedReason})" : $"（{s.Summary.ProtectedReason}）")
			: string.Empty;
		switch (s.Outcome)
		{
		case "completed":
			if (!string.IsNullOrEmpty(size))
			{
				return en ? $"Freed {size} memory" : $"已释放 {size} 内存";
			}
			return en ? "Memory cleaned · Plenty free" : "内存已清理 · 当前较充足";
		case "partial":
			if (s.ReasonCode == "game-protected")
			{
				if (!string.IsNullOrEmpty(size))
				{
					return en ? $"Freed {size} (game protected{reasonTag})" : $"已释放 {size} 内存（游戏保护{reasonTag}）";
				}
				return en ? $"Partial cleanup · Game protected{reasonTag}" : $"部分清理 · 游戏保护中{reasonTag}";
			}
			if (!string.IsNullOrEmpty(size))
			{
				return en ? $"Freed {size} memory" : $"已释放 {size} 内存";
			}
			return en ? "Memory partially cleaned" : "内存仅部分清理";
		case "failed":
			if (s.ReasonCode == "step-permissions")
			{
				if (!en)
				{
					return "清理失败 · 权限不足";
				}
				return "Cleanup failed · Permission denied";
			}
			if (!en)
			{
				return "内存清理失败";
			}
			return "Memory cleanup failed";
		case "not-run":
			return s.ReasonCode switch
			{
				"game-protected" => en ? $"Cleanup skipped · Game protected{reasonTag}" : $"未清理 · 游戏保护中{reasonTag}", 
				"admin-required" => en ? "Cleanup needs administrator" : "未清理 · 需要管理员", 
				"unsupported" => en ? "Cleanup unsupported" : "未清理 · 接口不支持", 
				"cooldown" => en ? "Cleanup cooling down" : "清理冷却中", 
				"busy" => en ? "Cleanup already running" : "正在清理", 
				_ => en ? "Cleanup unconfirmed" : "未确认清理", 
			};
		default:
			return "";
		}
	}
}
