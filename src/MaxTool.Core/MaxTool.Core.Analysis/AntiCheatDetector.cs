using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaxTool.Core.Models;

namespace MaxTool.Core.Analysis;

public static class AntiCheatDetector
{
	private const int MaxDepth = 3;

	private static readonly StringComparer Fold = StringComparer.OrdinalIgnoreCase;

	private static readonly (string Marker, string Label, AntiCheatRiskLevel Level)[] Signatures = BuildSignatures();

	private static readonly HashSet<string> SkippedFolderNames = new HashSet<string>("audio sound video movies shadercache shader_dx12 shaders shader pak paks archives archive .maxtool_backup .handheldopti_backup".Split(' '), Fold);

	private static readonly HashSet<string> ScannedExtensions = new HashSet<string>(".asi .bin .cfg .ini .json .sys .dll .exe".Split(' '), Fold);

	public static AntiCheatInfo Detect(string installDirectory, string? targetRenderDirectory = null)
	{
		AntiCheatInfo antiCheatInfo = new AntiCheatInfo();
		if (!Directory.Exists(installDirectory))
		{
			return antiCheatInfo;
		}
		List<string> list = new List<string> { installDirectory };
		if (!string.IsNullOrWhiteSpace(targetRenderDirectory) && Directory.Exists(targetRenderDirectory) && !string.Equals(targetRenderDirectory, installDirectory, StringComparison.OrdinalIgnoreCase))
		{
			list.Add(targetRenderDirectory);
		}
		HashSet<string> hashSet = new HashSet<string>(Fold);
		AntiCheatRiskLevel worst = AntiCheatRiskLevel.None;
		foreach (string item in list)
		{
			if (!ScanTree(item, hashSet, ref worst))
			{
				antiCheatInfo.ScanReadLimited = true;
			}
		}
		antiCheatInfo.ScanAttempted = true;
		antiCheatInfo.DetectedSystems = hashSet.OrderBy<string, string>((string name) => name, Fold).ToList();
		antiCheatInfo.HasAntiCheat = hashSet.Count > 0;
		antiCheatInfo.RiskLevel = worst;
		return antiCheatInfo;
	}

	private static (string Marker, string Label, AntiCheatRiskLevel Level)[] BuildSignatures()
	{
		List<(string, string, AntiCheatRiskLevel)> list = new List<(string, string, AntiCheatRiskLevel)>();
		AddRows(list, AntiCheatRiskLevel.HighRisk, new string[11]
		{
			"EasyAntiCheat|Easy Anti-Cheat (EAC)", "start_protected_game.exe|Easy Anti-Cheat (EAC)", "BattlEye|BattlEye", "BEService|BattlEye Service", "vgk.sys|Riot Vanguard", "vgc.exe|Riot Vanguard", "AntiCheatExpert|Tencent ACE", "SGuard64|Tencent ACE (SGuard64)", "EAAntiCheat|EA AntiCheat", "randgrid.sys|Call of Duty Ricochet",
			"DenuvoAntiCheat|Denuvo Anti-Cheat"
		});
		AddRows(list, AntiCheatRiskLevel.Warning, new string[4] { "nProtect|nProtect GameGuard", "GameGuard|GameGuard", "Wellbia|XIGNCODE3", "xigncode|XIGNCODE3" });
		return list.ToArray();
	}

	private static void AddRows(List<(string Marker, string Label, AntiCheatRiskLevel Level)> sink, AntiCheatRiskLevel level, string[] rows)
	{
		foreach (string obj in rows)
		{
			int num = obj.IndexOf('|');
			string item = obj.Substring(0, num);
			string text = obj;
			int num2 = num + 1;
			sink.Add((item, text.Substring(num2, text.Length - num2), level));
		}
	}

	private static bool ScanTree(string root, HashSet<string> hits, ref AntiCheatRiskLevel worst)
	{
		bool result = true;
		Queue<(string, int)> queue = new Queue<(string, int)>();
		queue.Enqueue((root, 0));
		while (queue.Count > 0)
		{
			var (path, num) = queue.Dequeue();
			if (num > 3)
			{
				continue;
			}
			try
			{
				foreach (string item in Directory.EnumerateFiles(path))
				{
					if (ScannedExtensions.Contains(Path.GetExtension(item)))
					{
						MatchMarker(Path.GetFileName(item), hits, ref worst);
					}
				}
				foreach (string item2 in Directory.EnumerateDirectories(path))
				{
					string fileName = Path.GetFileName(item2);
					if (!SkippedFolderNames.Contains(fileName))
					{
						MatchMarker(fileName, hits, ref worst);
						queue.Enqueue((item2, num + 1));
					}
				}
			}
			catch
			{
				result = false;
			}
		}
		return result;
	}

	private static void MatchMarker(string candidate, HashSet<string> hits, ref AntiCheatRiskLevel worst)
	{
		(string, string, AntiCheatRiskLevel)[] signatures = Signatures;
		for (int i = 0; i < signatures.Length; i++)
		{
			(string, string, AntiCheatRiskLevel) tuple = signatures[i];
			if (candidate.Contains(tuple.Item1, StringComparison.OrdinalIgnoreCase))
			{
				hits.Add(tuple.Item2);
				if (tuple.Item3 > worst)
				{
					worst = tuple.Item3;
				}
			}
		}
	}
}
