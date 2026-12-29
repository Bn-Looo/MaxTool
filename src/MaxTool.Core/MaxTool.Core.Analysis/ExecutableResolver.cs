using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaxTool.Core.Models;

namespace MaxTool.Core.Analysis;

public static class ExecutableResolver
{
	private static readonly string[] ExcludedExeKeywords = new string[28]
	{
		"unins", "crashreport", "crashhandler", "crashpad", "checkenv", "createdump", "prereq", "ueprereq", "vcredist", "dxwebsetup",
		"easyanticheat", "battleye", "beservice", "start_protected_game", "launcher", "updater", "setup", "redist", "dotnetfx", "8za",
		"7za", "7z", "epicwebhelper", "webhelper", "cefprocess", "installermessage", "benchmark", "cleanup"
	};

	private static readonly string[] UpscalerDllPrefixes = new string[9] { "nvngx_dlss", "libxess", "amd_fidelityfx", "ffx_fsr", "ffx_frameinterpolation", "sl.interposer", "sl.common", "sl.xess", "sl.dlss" };

	private static EnumerationOptions Tree(int depth)
	{
		return new EnumerationOptions
		{
			RecurseSubdirectories = true,
			MaxRecursionDepth = depth,
			IgnoreInaccessible = true
		};
	}

	public static ResolvedGameLayout Resolve(string installRoot, string? hintExe = null)
	{
		if (string.IsNullOrWhiteSpace(installRoot) || !Directory.Exists(installRoot))
		{
			return new ResolvedGameLayout(GameEngine.Unknown, installRoot, hintExe, PeArchitecture.Unknown, new UpscalerCapabilities(), IsWritable: false);
		}
		GameEngine num = DetectEngine(installRoot);
		bool flag = !string.IsNullOrWhiteSpace(hintExe) && File.Exists(hintExe) && IsPathSafelyInsideRoot(installRoot, hintExe!);
		string? text = (flag ? hintExe : null);
		string? text2 = installRoot;
		string? text3 = LocateEngineExecutable(num, installRoot);
		if (text3 != null)
		{
			text = text3;
			text2 = Path.GetDirectoryName(text3);
		}
		if (text == null || string.Equals(text2, installRoot, StringComparison.OrdinalIgnoreCase))
		{
			string? text4 = FindBestExecutableByScore(installRoot, 4);
			if (text4 != null)
			{
				text = text4;
				text2 = Path.GetDirectoryName(text4);
			}
			else if (flag)
			{
				text2 = Path.GetDirectoryName(hintExe);
			}
		}
		PeArchitecture architecture = ((text != null && File.Exists(text)) ? PeHeaderReader.ReadArchitecture(text) : PeArchitecture.Unknown);
		text2 ??= installRoot;
		if (!IsPathSafelyInsideRoot(installRoot, text2))
		{
			text2 = installRoot;
		}
		return new ResolvedGameLayout(num, text2, text, architecture, DetectUpscalers(installRoot, text2), CheckDirectoryWritable(text2));
	}

	public static bool IsPathSafelyInsideRoot(string? rootDir, string? candidatePath)
	{
		if (string.IsNullOrWhiteSpace(rootDir) || string.IsNullOrWhiteSpace(candidatePath))
		{
			return false;
		}
		try
		{
			string rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDir));
			string candFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidatePath));
			if (!string.Equals(rootFull, candFull, StringComparison.OrdinalIgnoreCase))
			{
				string rel = Path.GetRelativePath(rootFull, candFull);
				if (Path.IsPathRooted(rel) || rel == ".." || rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || rel.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
				{
					return false;
				}
			}
			string cur = candFull;
			while (!string.IsNullOrEmpty(cur))
			{
				if (File.Exists(cur) || Directory.Exists(cur))
				{
					if ((File.GetAttributes(cur) & FileAttributes.ReparsePoint) != 0)
					{
						return false;
					}
				}
				if (string.Equals(Path.TrimEndingDirectorySeparator(cur), rootFull, StringComparison.OrdinalIgnoreCase))
				{
					break;
				}
				string? parent = Path.GetDirectoryName(cur);
				if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase))
				{
					return false;
				}
				cur = parent;
			}
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static string? LocateEngineExecutable(GameEngine engineKind, string searchRoot)
	{
		switch (engineKind)
		{
		case GameEngine.Unreal:
			return FindUnrealShippingExe(searchRoot);
		case GameEngine.RedEngine:
		{
			string text = Path.Combine(searchRoot, "bin", "x64");
			if (!Directory.Exists(text))
			{
				return null;
			}
			return PickLargestExe(text);
		}
		case GameEngine.Unity:
			return FindUnityExe(searchRoot);
		default:
			return null;
		}
	}

	public static GameEngine DetectEngine(string installRoot)
	{
		try
		{
			if (File.Exists(Path.Combine(installRoot, "UnityPlayer.dll")) || Directory.EnumerateFiles(installRoot, "UnityPlayer.dll", Tree(2)).Any())
			{
				return GameEngine.Unity;
			}
			if (Directory.Exists(Path.Combine(installRoot, "Engine", "Binaries")) || Directory.EnumerateFiles(installRoot, "*-Shipping.exe", Tree(4)).Any())
			{
				return GameEngine.Unreal;
			}
			if (Directory.Exists(Path.Combine(installRoot, "bin", "x64")) && (Directory.Exists(Path.Combine(installRoot, "r6")) || Directory.Exists(Path.Combine(installRoot, "archive"))))
			{
				return GameEngine.RedEngine;
			}
		}
		catch
		{
		}
		return GameEngine.Native;
	}

	private static string? FindUnrealShippingExe(string searchRoot)
	{
		try
		{
			string? text = (from candidateFile in Directory.EnumerateFiles(searchRoot, "*-Shipping.exe", Tree(5))
				where IsGameBinaryInWin64(candidateFile) && !Path.GetFileName(candidateFile).Contains("CrashReport", StringComparison.OrdinalIgnoreCase)
				orderby new FileInfo(candidateFile).Length descending
				select candidateFile).FirstOrDefault();
			if (text != null)
			{
				return text;
			}
			string? text2 = (from candidateFile in Directory.EnumerateFiles(searchRoot, "*.exe", Tree(5))
				where IsGameBinaryInWin64(candidateFile) && !IsExcludedExe(Path.GetFileName(candidateFile)) && new FileInfo(candidateFile).Length >= 15728640
				orderby new FileInfo(candidateFile).Length descending
				select candidateFile).FirstOrDefault();
			string? text3 = FindBestExecutableByScore(searchRoot, 4);
			if (text2 == null)
			{
				return text3;
			}
			if (text3 != null && new FileInfo(text3).Length > new FileInfo(text2).Length * 2)
			{
				return text3;
			}
			return text2;
		}
		catch
		{
			return null;
		}
	}

	private static bool IsGameBinaryInWin64(string candidateFile)
	{
		string text = candidateFile.Replace('/', '\\');
		if (text.Contains("\\Binaries\\Win64\\", StringComparison.OrdinalIgnoreCase))
		{
			return !text.Contains("\\Engine\\Binaries\\", StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

	private static string? FindUnityExe(string searchRoot)
	{
		try
		{
			string? text = Directory.EnumerateFiles(searchRoot, "UnityPlayer.dll", Tree(2)).FirstOrDefault();
			return (text == null) ? null : PickLargestExe(Path.GetDirectoryName(text) ?? throw new IOException("Missing parent directory."));
		}
		catch
		{
			return null;
		}
	}

	private static string? PickLargestExe(string folder)
	{
		try
		{
			return (from candidateFile in Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly)
				where !IsExcludedExe(Path.GetFileName(candidateFile))
				orderby new FileInfo(candidateFile).Length descending
				select candidateFile).FirstOrDefault();
		}
		catch
		{
			return null;
		}
	}

	private static string? FindBestExecutableByScore(string searchRoot, int depthLimit)
	{
		try
		{
			List<string> list = (from candidateFile in Directory.EnumerateFiles(searchRoot, "*.exe", Tree(depthLimit))
				where !IsExcludedExe(Path.GetFileName(candidateFile))
				select candidateFile).ToList();
			if (list.Count == 0)
			{
				return null;
			}
			string rootFolderName = Path.GetFileName(searchRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
			return (from candidateFile in list
				where !candidateFile.Replace('/', '\\').Contains("\\Engine\\Binaries\\", StringComparison.OrdinalIgnoreCase)
				select (Path: candidateFile, Score: ScoreExecutable(candidateFile, rootFolderName)) into item
				orderby item.Score descending
				select item.Path).FirstOrDefault();
		}
		catch
		{
			return null;
		}
	}

	private static int ScoreExecutable(string exeFile, string rootFolderName)
	{
		string directoryName = Path.GetDirectoryName(exeFile) ?? string.Empty;
		string fileName = Path.GetFileName(exeFile);
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(exeFile);
		double num = (double)new FileInfo(exeFile).Length / 1048576.0;
		int num2 = 0;
		if (fileName.Contains("-Shipping", StringComparison.OrdinalIgnoreCase))
		{
			num2 += 120;
		}
		if (directoryName.Replace('/', '\\').Contains("\\Binaries\\Win64", StringComparison.OrdinalIgnoreCase) && num >= 15.0)
		{
			num2 += 35;
		}
		if (directoryName.Replace('/', '\\').Contains("\\bin\\x64", StringComparison.OrdinalIgnoreCase) && num >= 15.0)
		{
			num2 += 35;
		}
		if (File.Exists(Path.Combine(directoryName, "re_chunk_000.pak")))
		{
			num2 += 80;
		}
		if (File.Exists(Path.Combine(directoryName, fileNameWithoutExtension + ".pck")))
		{
			num2 += 65;
		}
		if (fileName.Contains("REDprelauncher", StringComparison.OrdinalIgnoreCase) || fileName.Contains("CrashReporter", StringComparison.OrdinalIgnoreCase) || fileName.Contains("EasyAntiCheat", StringComparison.OrdinalIgnoreCase) || fileName.Contains("BEService", StringComparison.OrdinalIgnoreCase))
		{
			num2 -= 200;
		}
		if (HasUpscalerDll(directoryName))
		{
			num2 += 90;
		}
		if (File.Exists(Path.Combine(directoryName, "UnityPlayer.dll")))
		{
			num2 += 80;
		}
		if (!string.IsNullOrWhiteSpace(rootFolderName) && (fileNameWithoutExtension.Contains(rootFolderName, StringComparison.OrdinalIgnoreCase) || rootFolderName.Contains(fileNameWithoutExtension, StringComparison.OrdinalIgnoreCase)))
		{
			num2 += 40;
		}
		int num3 = num2;
		int num4 = ((num >= 100.0) ? 95 : ((num >= 30.0) ? 55 : ((num >= 10.0) ? 25 : ((num < 2.5) ? (-40) : 0))));
		num2 = num3 + num4;
		if (PeHeaderReader.ReadArchitecture(exeFile) == PeArchitecture.X64)
		{
			num2 += 20;
		}
		return num2;
	}

	private static bool HasUpscalerDll(string folder)
	{
		try
		{
			foreach (string item in Directory.EnumerateFiles(folder, "*.dll", SearchOption.TopDirectoryOnly))
			{
				if (IsUpscalerDllName(Path.GetFileName(item)))
				{
					return true;
				}
			}
		}
		catch
		{
		}
		return false;
	}

	public static UpscalerCapabilities DetectUpscalers(string installRoot, string renderRoot)
	{
		UpscalerCapabilities upscalerCapabilities = new UpscalerCapabilities();
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		List<string> list = new List<string> { installRoot };
		if (!string.Equals(installRoot, renderRoot, StringComparison.OrdinalIgnoreCase))
		{
			list.Add(renderRoot);
		}
		foreach (string item in list)
		{
			if (!Directory.Exists(item))
			{
				continue;
			}
			try
			{
				foreach (string item2 in Directory.EnumerateFiles(item, "*.dll", Tree(9)))
				{
					string fileName = Path.GetFileName(item2);
					if (IsUpscalerDllName(fileName))
					{
						hashSet.Add(fileName);
						ApplyDllCapability(upscalerCapabilities, fileName.ToLowerInvariant());
					}
				}
			}
			catch
			{
			}
		}
		upscalerCapabilities.DetectedDlls = hashSet.OrderBy<string, string>((string dllBase) => dllBase, StringComparer.OrdinalIgnoreCase).ToList();
		return upscalerCapabilities;
	}

	private static void ApplyDllCapability(UpscalerCapabilities detected, string folded)
	{
		if (folded.Contains("nvngx_dlssg") || folded.Contains("sl.dlss_g"))
		{
			detected.HasDlssG = true;
			detected.HasDlss = true;
		}
		else if (folded.Contains("nvngx_dlss") || folded.Contains("sl.dlss"))
		{
			detected.HasDlss = true;
		}
		if (folded.Contains("libxess_fg") || folded.Contains("sl.xefg"))
		{
			detected.HasXeFg = true;
			detected.HasXeSs = true;
		}
		else if (folded.Contains("libxess") || folded.Contains("sl.xess"))
		{
			detected.HasXeSs = true;
		}
		if (folded.Contains("framegeneration") || folded.Contains("frameinterpolation") || folded.Contains("ffx_fsr3"))
		{
			detected.HasFsrFg = true;
			detected.HasFsr = true;
		}
		else if (folded.Contains("fidelityfx") || folded.Contains("ffx_fsr"))
		{
			detected.HasFsr = true;
		}
		if (folded.Contains("sl.interposer") || folded.Contains("sl.common") || folded.Contains("sl.dlss"))
		{
			detected.HasStreamline = true;
		}
	}

	private static bool IsUpscalerDllName(string exeName)
	{
		string text = exeName.ToLowerInvariant();
		string[] upscalerDllPrefixes = UpscalerDllPrefixes;
		foreach (string value in upscalerDllPrefixes)
		{
			if (text.StartsWith(value, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsExcludedExe(string exeName)
	{
		string[] excludedExeKeywords = ExcludedExeKeywords;
		foreach (string value in excludedExeKeywords)
		{
			if (exeName.Contains(value, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	public static bool CheckDirectoryWritable(string folderToProbe)
	{
		if (string.IsNullOrWhiteSpace(folderToProbe) || !Directory.Exists(folderToProbe))
		{
			return false;
		}
		string path = Path.Combine(folderToProbe, $".maxtool_probe_{Guid.NewGuid():N}.tmp");
		try
		{
			File.WriteAllText(path, "ok");
			File.Delete(path);
			return true;
		}
		catch
		{
			return false;
		}
	}
}
