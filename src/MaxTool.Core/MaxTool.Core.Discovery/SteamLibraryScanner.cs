using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MaxTool.Core.Models;
using Microsoft.Win32;

namespace MaxTool.Core.Discovery;

public sealed class SteamLibraryScanner
{
	private sealed record ArtworkLinks(string? Cover, string? Hero, string? HeroBlur, string? Logo);

	private static readonly HashSet<string> IgnoredAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"228980", "1070560", "1391110", "1628350", "250820", "1826330", "1493710", "993090", "241100", "431960",
		"223850", "388080", "966610", "367670", "629520"
	};

	private static readonly string[] ImageFileExtensions = new string[4] { ".jpg", ".jpeg", ".png", ".webp" };

	private const string CoverFallbackTemplate = "https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/{0}/library_600x900.jpg";

	private const string CacheHostPrefix = "https://steamcache.maxtool.local/";

	public static bool IsInstallImportAppId(string value)
	{
		if (uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) && result != 0 && string.Equals(value, result.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
		{
			return !IgnoredAppIds.Contains(value);
		}
		return false;
	}

	public IReadOnlyList<GameEntry> Scan(string? customSteamRoot = null)
	{
		string? text = customSteamRoot ?? LocateSteamClient();
		if (string.IsNullOrWhiteSpace(text) || !Directory.Exists(text))
		{
			return Array.Empty<GameEntry>();
		}
		List<GameEntry> list = new List<GameEntry>();
		HashSet<string> usedAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (string item in ListLibraryRoots(text))
		{
			foreach (string item2 in FindManifestFiles(item))
			{
				GameEntry? gameEntry = ReadManifest(item2, text, usedAppIds);
				if (gameEntry != null)
				{
					list.Add(gameEntry);
				}
			}
		}
		return list;
	}

	public static string? ResolveSteamLibraryCacheDir()
	{
		string? text = LocateSteamClient();
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		string text2 = Path.Combine(text, "appcache", "librarycache");
		if (!Directory.Exists(text2))
		{
			return null;
		}
		return text2;
	}

	private static string? LocateSteamClient()
	{
		if (!OperatingSystem.IsWindows())
		{
			return null;
		}
		try
		{
			string? text = ReadInstalledPath(Registry.CurrentUser, "Software\\Valve\\Steam", "SteamPath");
			if (text != null)
			{
				return text.Replace('/', Path.DirectorySeparatorChar);
			}
			string? text2 = ReadInstalledPath(Registry.LocalMachine, "SOFTWARE\\WOW6432Node\\Valve\\Steam", "InstallPath");
			if (text2 != null)
			{
				return text2.Replace('/', Path.DirectorySeparatorChar);
			}
		}
		catch
		{
		}
		string text3 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
		if (!Directory.Exists(text3))
		{
			return null;
		}
		return text3;
	}

	private static string? ReadInstalledPath(RegistryKey hive, string subKeyPath, string valueName)
	{
		using RegistryKey? registryKey = hive.OpenSubKey(subKeyPath);
		if (!(registryKey?.GetValue(valueName) is string text) || string.IsNullOrWhiteSpace(text))
		{
			return null;
		}
		return Directory.Exists(text) ? text : null;
	}

	private static IEnumerable<string> ListLibraryRoots(string clientRoot)
	{
		List<string> roots = new List<string>();
		HashSet<string> registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		AddRoot(clientRoot);
		string path = Path.Combine(clientRoot, "steamapps", "libraryfolders.vdf");
		if (File.Exists(path))
		{
			try
			{
				VdfNode vdfNode = VdfParser.Parse(File.ReadAllText(path));
				foreach (VdfNode value in (vdfNode.Get("libraryfolders") ?? vdfNode).Children.Values)
				{
					AddRoot(value.GetString("path"));
				}
			}
			catch
			{
			}
		}
		return roots;
		void AddRoot(string? directory)
		{
			if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory) && registered.Add(directory))
			{
				roots.Add(directory);
			}
		}
	}

	private static IEnumerable<string> FindManifestFiles(string libraryRoot)
	{
		string path = Path.Combine(libraryRoot, "steamapps");
		if (!Directory.Exists(path))
		{
			return Array.Empty<string>();
		}
		try
		{
			return Directory.EnumerateFiles(path, "appmanifest_*.acf").ToList();
		}
		catch
		{
			return Array.Empty<string>();
		}
	}

	private static GameEntry? ReadManifest(string manifestPath, string clientRoot, HashSet<string> usedAppIds)
	{
		try
		{
			VdfNode vdfNode = VdfParser.Parse(File.ReadAllText(manifestPath));
			VdfNode? obj = vdfNode.Get("AppState") ?? vdfNode;
			string? @string = obj.GetString("appid");
			string? string2 = obj.GetString("name");
			string? string3 = obj.GetString("installdir");
			if (string.IsNullOrWhiteSpace(@string) || string.IsNullOrWhiteSpace(string2) || string.IsNullOrWhiteSpace(string3))
			{
				return null;
			}
			if (IgnoredAppIds.Contains(@string) || usedAppIds.Contains(@string))
			{
				return null;
			}
			string text = Path.Combine(Path.GetDirectoryName(manifestPath) ?? Path.Combine(clientRoot, "steamapps"), "common", string3);
			if (!Directory.Exists(text) || !usedAppIds.Add(@string)) return null;
            ArtworkLinks artworkLinks = CollectArtwork(clientRoot, @string);
			return new GameEntry
			{
				Id = "steam:" + @string,
				Title = string2,
				Platform = GamePlatform.Steam,
				InstallDirectory = text,
				TargetRenderDirectory = text,
				LaunchUri = "steam://rungameid/" + @string,
				CoverImageUrl = (artworkLinks.Cover ?? ("https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/" + @string + "/library_600x900.jpg")),
				HeroImageUrl = artworkLinks.Hero,
				HeroBlurImageUrl = artworkLinks.HeroBlur,
				LogoImageUrl = artworkLinks.Logo
			};
		}
		catch
		{
			return null;
		}
	}

	private static ArtworkLinks CollectArtwork(string clientRoot, string appId)
	{
		string text = Path.Combine(clientRoot, "appcache", "librarycache");
		if (!Directory.Exists(text))
		{
			return new ArtworkLinks(null, null, null, null);
		}
		List<string> list = GatherImageFiles(text, appId);
		if (list.Count == 0)
		{
			return new ArtworkLinks(null, null, null, null);
		}
		string? imagePath = FirstNamed(list, false, "library_600x900_schinese", "library_600x900", "library_capsule_schinese", "library_capsule", "header_schinese", "header");
		string? text2 = FirstNamed(list, true, "library_hero_schinese", "library_hero", "page_bg");
		string? imagePath2 = FirstNamed(list, false, "library_hero_blur_schinese", "library_hero_blur") ?? text2;
		string? imagePath3 = FirstNamed(list, false, "logo_schinese", "logo");
		return new ArtworkLinks(ToCacheAddress(text, imagePath), ToCacheAddress(text, text2), ToCacheAddress(text, imagePath2), ToCacheAddress(text, imagePath3));
	}

	private static List<string> GatherImageFiles(string cacheRoot, string appId)
	{
		List<string> list = new List<string>();
		string path = Path.Combine(cacheRoot, appId);
		if (Directory.Exists(path))
		{
			try
			{
				list.AddRange(Directory.EnumerateFiles(path, "*.*", SearchOption.AllDirectories).Where(HasImageExtension));
			}
			catch
			{
			}
		}
		try
		{
			list.AddRange(Directory.EnumerateFiles(cacheRoot, appId + "_*.*", SearchOption.TopDirectoryOnly).Where(HasImageExtension));
		}
		catch
		{
		}
		return list;
	}

	private static bool HasImageExtension(string filePath)
	{
		return ImageFileExtensions.Contains<string>(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase);
	}

	private static string? FirstNamed(IReadOnlyList<string> files, bool skipBlurred, params string[] tokens)
	{
		foreach (string value in tokens)
		{
			string? text = null;
			foreach (string file in files)
			{
				string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(file);
				if ((!skipBlurred || !fileNameWithoutExtension.Contains("blur", StringComparison.OrdinalIgnoreCase)) && fileNameWithoutExtension.Contains(value, StringComparison.OrdinalIgnoreCase))
				{
					if (!fileNameWithoutExtension.Contains("_2x", StringComparison.OrdinalIgnoreCase))
					{
						return file;
					}
					if (text == null)
					{
						text = file;
					}
				}
			}
			if (text != null)
			{
				return text;
			}
		}
		return null;
	}

	private static string? ToCacheAddress(string cacheRoot, string? imagePath)
	{
		if (string.IsNullOrWhiteSpace(imagePath))
		{
			return null;
		}
		string text = Path.GetRelativePath(cacheRoot, imagePath).Replace('\\', '/');
		string text2 = string.Join("/", text.Split('/').Select(Uri.EscapeDataString));
		return "https://steamcache.maxtool.local/" + text2;
	}
}
