using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using MaxTool.Core.Models;
using Microsoft.Win32;

namespace MaxTool.Core.Discovery;

public sealed class EpicGogXboxScanner
{
	private const string GogGamesRegistryPath = "SOFTWARE\\WOW6432Node\\GOG.com\\Games";

	private const string XboxDescriptorName = "MicrosoftGame.config";

	public IReadOnlyList<GameEntry> ScanAll()
	{
		List<GameEntry> list = new List<GameEntry>();
		list.AddRange(ScanEpic());
		list.AddRange(ScanGog());
		list.AddRange(ScanXbox());
		return list;
	}

	public IReadOnlyList<GameEntry> ScanEpic(string? customManifestDir = null)
	{
		string path = customManifestDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
		if (!Directory.Exists(path))
		{
			return Array.Empty<GameEntry>();
		}
		List<GameEntry> list = new List<GameEntry>();
		foreach (string item in Directory.EnumerateFiles(path, "*.item"))
		{
			GameEntry? gameEntry = ReadEpicManifest(item);
			if (gameEntry != null)
			{
				list.Add(gameEntry);
			}
		}
		return list;
	}

	private static GameEntry? ReadEpicManifest(string manifestPath)
	{
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(manifestPath));
			JsonElement rootElement = jsonDocument.RootElement;
			string? text = ReadText(rootElement, "InstallLocation");
			string? text2 = ReadText(rootElement, "DisplayName");
			if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(text2) || !Directory.Exists(text))
			{
				return null;
			}
			if (rootElement.TryGetProperty("bIsIncompleteInstall", out var value) && value.ValueKind == JsonValueKind.True)
			{
				return null;
			}
			string? text3 = ReadText(rootElement, "AppName");
			string? text4 = ReadText(rootElement, "CatalogNamespace");
			string? text5 = ReadText(rootElement, "CatalogItemId");
			string? launchUri = null;
			if (!string.IsNullOrWhiteSpace(text3) && !string.IsNullOrWhiteSpace(text4) && !string.IsNullOrWhiteSpace(text5))
			{
				IEnumerable<string> values = new string[3] { text4, text5, text3 }.Select(Uri.EscapeDataString);
				launchUri = "com.epicgames.launcher://apps/" + string.Join("%3A", values) + "?action=launch&silent=true";
			}
			return new GameEntry
			{
				Id = "epic:" + (text3 ?? text2),
				Title = text2,
				Platform = GamePlatform.Epic,
				InstallDirectory = text,
				TargetRenderDirectory = text,
				LaunchUri = launchUri
			};
		}
		catch
		{
			return null;
		}
	}

	private static string? ReadText(JsonElement element, string property)
	{
		if (!element.TryGetProperty(property, out var value))
		{
			return null;
		}
		return value.GetString();
	}

	public IReadOnlyList<GameEntry> ScanGog()
	{
		if (!OperatingSystem.IsWindows())
		{
			return Array.Empty<GameEntry>();
		}
		List<GameEntry> list = new List<GameEntry>();
		try
		{
			using RegistryKey? registryKey = Registry.LocalMachine.OpenSubKey("SOFTWARE\\WOW6432Node\\GOG.com\\Games");
			if (registryKey == null)
			{
				return list;
			}
			string[] subKeyNames = registryKey.GetSubKeyNames();
			foreach (string text in subKeyNames)
			{
				using RegistryKey? registryKey2 = registryKey.OpenSubKey(text);
				if (registryKey2 != null)
				{
					string? text2 = registryKey2.GetValue("path") as string;
					string? text3 = registryKey2.GetValue("gameName") as string;
					if (!string.IsNullOrWhiteSpace(text2) && !string.IsNullOrWhiteSpace(text3) && Directory.Exists(text2))
					{
						string? text4 = registryKey2.GetValue("exe") as string;
						list.Add(new GameEntry
						{
							Id = "gog:" + text,
							Title = text3,
							Platform = GamePlatform.Gog,
							InstallDirectory = text2,
							TargetRenderDirectory = text2,
							MainExecutablePath = ((!string.IsNullOrWhiteSpace(text4) && File.Exists(text4)) ? text4 : null)
						});
					}
				}
			}
		}
		catch
		{
		}
		return list;
	}

	public IReadOnlyList<GameEntry> ScanXbox(IEnumerable<string>? customXboxRoots = null)
	{
		object obj = ((customXboxRoots != null) ? ((object)customXboxRoots.ToList()) : ((object)FindXboxRoots()));
		List<GameEntry> list = new List<GameEntry>();
		foreach (string item in (List<string>)obj)
		{
			if (!Directory.Exists(item))
			{
				continue;
			}
			foreach (string item2 in Directory.EnumerateDirectories(item))
			{
				GameEntry? gameEntry = ReadXboxGame(item2);
				if (gameEntry != null)
				{
					list.Add(gameEntry);
				}
			}
		}
		return list;
	}

	private static List<string> FindXboxRoots()
	{
		List<string> list = new List<string>();
		DriveInfo[] drives = DriveInfo.GetDrives();
		foreach (DriveInfo driveInfo in drives)
		{
			try
			{
				bool flag = !driveInfo.IsReady;
				if (!flag)
				{
					flag = (uint)(driveInfo.DriveType - 2) > 1u;
				}
				if (!flag)
				{
					string text = Path.Combine(driveInfo.RootDirectory.FullName, "XboxGames");
					if (Directory.Exists(text))
					{
						list.Add(text);
					}
				}
			}
			catch
			{
			}
		}
		return list;
	}

	private static GameEntry? ReadXboxGame(string gameFolder)
	{
		string text = Path.Combine(gameFolder, "Content");
		string text2 = (Directory.Exists(text) ? text : gameFolder);
		string text3 = Path.Combine(text2, "MicrosoftGame.config");
		if (!File.Exists(text3))
		{
			return null;
		}
		try
		{
			XDocument xDocument = XDocument.Load(text3);
			XElement? xElement = xDocument.Descendants("ShellVisuals").FirstOrDefault();
			XElement? xElement2 = xDocument.Descendants("Identity").FirstOrDefault();
			XElement? xElement3 = xDocument.Descendants("Executable").FirstOrDefault();
			string text4 = xElement?.Attribute("DefaultDisplayName")?.Value ?? Path.GetFileName(gameFolder);
			string? text5 = xElement2?.Attribute("Name")?.Value;
			string? text6 = xElement3?.Attribute("Name")?.Value;
			string? text7 = (string.IsNullOrWhiteSpace(text6) ? null : Path.Combine(text2, text6));
			return new GameEntry
			{
				Id = "xbox:" + (text5 ?? text4),
				Title = text4,
				Platform = GamePlatform.Xbox,
				InstallDirectory = text2,
				TargetRenderDirectory = text2,
				MainExecutablePath = ((text7 != null && File.Exists(text7)) ? text7 : null)
			};
		}
		catch
		{
			return null;
		}
	}
}
