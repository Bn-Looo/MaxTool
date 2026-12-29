using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MaxTool.Core.Services;

public static class PagingFileChange
{
	public static PagingPlan Preview(IPagingStore store)
	{
		string[] before = store.Read();
		string revision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(before)));
		string text = store.SystemDrive.TrimEnd('\\');
		if (!Regex.IsMatch(text, "^[A-Za-z]:$"))
		{
			return Stop("无法确认系统盘，未更改。");
		}
		string text2 = text + "\\pagefile.sys";
		int num = -1;
		long num2 = 24576L;
		long num3 = 40960L;
		for (int i = 0; i < before.Length; i++)
		{
			Match match = Regex.Match(before[i].Trim(), "^(?:\"(?<file>[^\"]+)\"|(?<file>\\S+))(?:\\s+(?<min>\\d+)\\s+(?<max>\\d+))?$", RegexOptions.CultureInvariant);
			if (!match.Success || !Regex.IsMatch(match.Groups["file"].Value, "^[a-zA-Z]:\\\\"))
			{
				return Stop("检测到全盘自动管理或无法识别的分页配置；为保留原规则，请在 Windows 虚拟内存中手动调整。");
			}
			if (string.Equals(match.Groups["file"].Value, text2, StringComparison.OrdinalIgnoreCase))
			{
				if (num >= 0 || !long.TryParse(match.Groups["min"].Value, out var result) || !long.TryParse(match.Groups["max"].Value, out var result2) || result <= 0 || result2 < result)
				{
					return Stop("系统盘使用自动管理、重复或未知规则；未覆盖原设置。");
				}
				num = i;
				num2 = Math.Max(num2, result);
				num3 = Math.Max(num3, result2);
				if (num2 == result && num3 == result2)
				{
					return Stop("系统盘原设置已达到目标，无需改动。");
				}
			}
		}
		if ((double)store.FreeBytes < (double)num2 * 1048576.0)
		{
			return Stop("系统盘空闲空间不足以安全预留目标初始容量，未更改。");
		}
		List<string> list = before.ToList();
		string text3 = $"{text2} {num2} {num3}";
		if (num >= 0)
		{
			list[num] = text3;
		}
		else
		{
			list.Add(text3);
		}
		return new PagingPlan(before, list.ToArray(), revision, CanApply: true, "只调整系统盘；其他盘保留。Windows 在重启后才可能采用新配置。");
		PagingPlan Stop(string why)
		{
			return new PagingPlan(before, before, revision, CanApply: false, why);
		}
	}

	public static int Commit(IPagingStore store, string revision)
	{
		PagingPlan pagingPlan = Preview(store);
		if (!pagingPlan.CanApply || !string.Equals(revision, pagingPlan.Revision, StringComparison.Ordinal))
		{
			return 2;
		}
		store.Backup(pagingPlan.Before);
		if (!store.Read().SequenceEqual<string>(pagingPlan.Before, StringComparer.Ordinal))
		{
			return 2;
		}
		store.Write(pagingPlan.After);
		if (!store.Read().SequenceEqual<string>(pagingPlan.After, StringComparer.Ordinal))
		{
			return 3;
		}
		return 0;
	}
}
