using System;
using System.IO;
using System.Linq;

namespace MaxTool.Core.Services;

public static class SleepGamePausePolicy
{
	private static readonly string[] NonGameNames = new string[42]
	{
		"chrome", "chromeproxy", "chromium", "edge", "msedge", "msedgeproxy", "msedgewebview2", "firefox", "opera", "brave",
		"vivaldi", "browser", "electron", "qq", "qqnt", "qqbrowser", "tim", "wechat", "weixin", "wechatappex",
		"wxwork", "discord", "slack", "teams", "msteams", "telegram", "signal", "whatsapp", "chatgpt", "claude",
		"copilot", "cursor", "lmstudio", "ollama", "code", "codex", "doubao", "deepseek", "qwen", "perplexity",
		"steam", "steamwebhelper"
	};

	public static bool MayPause(bool catalogGame, string? expectedExe, string? actualExe, string? imageName, string? productIdentity, bool browserRuntime)
	{
		if (!catalogGame || browserRuntime || string.IsNullOrWhiteSpace(imageName) || string.IsNullOrWhiteSpace(actualExe) || string.IsNullOrWhiteSpace(expectedExe))
		{
			return false;
		}
		try
		{
			if (!Path.IsPathFullyQualified(expectedExe) || !Path.IsPathFullyQualified(actualExe) || !Path.GetExtension(actualExe).Equals(".exe", StringComparison.OrdinalIgnoreCase) || !Path.GetFullPath(expectedExe).Equals(Path.GetFullPath(actualExe), StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			string source2 = (imageName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? imageName.Substring(0, imageName.Length - 4) : imageName);
			string image = Normalize(source2);
			string text = Normalize(Path.GetFileNameWithoutExtension(actualExe));
			if (image != text || NonGameNames.Any((string n) => image == n || image.StartsWith(n + "helper", StringComparison.Ordinal)))
			{
				return false;
			}
			string @object = Normalize(productIdentity ?? "");
			return !new string[13]
			{
				"electron", "chromium", "googlechrome", "microsoftedge", "mozilla", "wechat", "weixin", "tencentqq", "chatgpt", "openai",
				"anthropic", "microsoftteams", "visualstudiocode"
			}.Any(@object.Contains);
		}
		catch (Exception)
		{
			return false;
		}
		static string Normalize(string source)
		{
			return string.Concat(source.Where(char.IsLetterOrDigit)).ToLowerInvariant();
		}
	}

	public static bool HasBrowserRuntime(string imagePath)
	{
		string? directoryName = Path.GetDirectoryName(imagePath);
		if (string.IsNullOrWhiteSpace(directoryName))
		{
			return true;
		}
		if (!File.Exists(Path.Combine(directoryName, "xul.dll")) && !File.Exists(Path.Combine(directoryName, "chrome_elf.dll")) && !File.Exists(Path.Combine(directoryName, "chrome.dll")) && !File.Exists(Path.Combine(directoryName, "resources", "electron.asar")) && !File.Exists(Path.Combine(directoryName, "resources", "app.asar")))
		{
			return Directory.Exists(Path.Combine(directoryName, "resources", "app"));
		}
		return true;
	}
}
