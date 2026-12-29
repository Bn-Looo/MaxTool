using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MaxTool.Core.Config;
using MaxTool.Core.Services;

namespace MaxTool.Core.Diagnostics;

public static class DiagnosticBundle
{
	private static readonly UTF8Encoding Utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

	// 兼容普通路径及日志中双反斜杠表示的 JSON 路径，保留分隔符和后续文件名。
	private static readonly Regex UserPathRegex = new Regex(@"[A-Za-z]:[\\/]+Users[\\/]+[^\\/\r\n""'<>|]+", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

	private static readonly Regex SensitiveKeyRegex = new Regex("password|passwd|secret|token|apikey|api_key|authorization|webdavUsername|webdavPassword", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

	// 混合日志无法保证任意截断 JSON/嵌套值被正确拆分，相关行整体省略，避免保留泄露尾段。
	private static readonly Regex SensitiveLogLineRegex = new Regex(@"(?im)^[^\r\n]*""[^""\r\n]*(?:password|passwd|secret|token|apikey|api_key|authorization|webdavUsername|webdavPassword)[^""\r\n]*""\s*:[^\r\n]*", RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

	private static readonly Regex EmailAddressRegex = new Regex("(?<![A-Z0-9.!#$%&'*+/=?^_{}|~-])[A-Z0-9.!#$%&'*+/=?^_{}|~-]+@[A-Z0-9-]+(?:\\.[A-Z0-9-]+)+", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250.0));

	private static readonly HashSet<string> CommonReservedTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"administrator", "admin", "user", "users", "system", "default", "public", "guest", "desktop", "windows",
		"local", "maxtool", "service", "owner", "game", "steam"
	};

	public static DiagnosticBundleResult Build(DiagnosticBundleRequest request)
	{
		List<(string, bool, string)> list = new List<(string, bool, string)>();
		List<string> list2 = new List<string>();
		string text = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
		string text2 = Path.Combine(ResolveOutputDirectory(request.OutputDirectory, list2), "MaxTool-诊断包-" + text + ".zip");
		string text3 = text2 + ".partial";
		string text4 = Path.Combine(Path.GetTempPath(), "MaxToolDiag-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(text4);
		try
		{
			if (!string.IsNullOrWhiteSpace(request.QuickSummary))
			{
				WriteText(Path.Combine(text4, "00-速览体检.txt"), request.QuickSummary, list, "00-速览体检.txt");
			}
			WriteText(Path.Combine(text4, "01-环境.txt"), request.Report, list, "01-环境.txt");
			WriteText(Path.Combine(text4, "02-硬件探针.txt"), request.HardwareProbe, list, "02-硬件探针.txt");
			WriteText(Path.Combine(text4, "06-适配判定.txt"), request.AdaptationReport, list, "06-适配判定.txt");
			WriteText(Path.Combine(text4, "07-环境报告.txt"), request.EnvironmentReport, list, "07-环境报告.txt");
			if (!string.IsNullOrWhiteSpace(request.ConflictSnapshot))
			{
				WriteText(Path.Combine(text4, "08-冲突软件与驱动.txt"), request.ConflictSnapshot, list, "08-冲突软件与驱动.txt");
			}
			if (!string.IsNullOrWhiteSpace(request.SystemEvents))
			{
				WriteText(Path.Combine(text4, "09-系统事件.txt"), request.SystemEvents, list, "09-系统事件.txt");
			}
			if (!string.IsNullOrWhiteSpace(request.RecentSpikesReport))
			{
				WriteText(Path.Combine(text4, "10-近15分钟卡顿现场.txt"), request.RecentSpikesReport, list, "10-近15分钟卡顿现场.txt");
			}
			WriteText(Path.Combine(text4, "05-前端错误.json"), request.FrontendErrorsJson, list, "05-前端错误.json");
			if (!string.IsNullOrWhiteSpace(request.SettingsJsonPath) && File.Exists(request.SettingsJsonPath))
			{
				string content = File.ReadAllText(request.SettingsJsonPath, Encoding.UTF8);
				WriteText(Path.Combine(text4, "04-settings.json"), content, list, "04-settings.json");
			}
			else
			{
				list.Add(("04-settings.json", false, "未找到 settings.json"));
			}
			string text5 = Path.Combine(text4, "03-运行日志");
			Directory.CreateDirectory(text5);
			int num = 0;
			foreach (DiagnosticBundleLog log in request.Logs)
			{
				string item = "03-运行日志/" + log.EntryName;
				try
				{
					string text6 = ReadTail(log.FilePath, log.MaxBytes);
					if (string.IsNullOrWhiteSpace(text6))
					{
						list.Add((item, false, "无内容"));
						continue;
					}
					File.WriteAllText(Path.Combine(text5, log.EntryName), Sanitize(text6), Utf8Bom);
					num++;
				}
				catch (Exception ex)
				{
					list.Add((item, false, ex.Message));
				}
			}
			list.Add(("03-运行日志/", num > 0, (num > 0) ? $"{num} 个文件" : "无可用日志"));
			File.WriteAllText(Path.Combine(text4, "00-README.txt"), BuildReadme(request, list), Utf8Bom);
			ZipFile.CreateFromDirectory(text4, text3, CompressionLevel.Optimal, includeBaseDirectory: false);
			using (ZipArchive zipArchive = ZipFile.OpenRead(text3))
			{
				if (zipArchive.GetEntry("00-README.txt") == null)
				{
					throw new IOException("诊断包没能读回");
				}
			}
			File.Move(text3, text2, overwrite: false);
			return new DiagnosticBundleResult
			{
				Ok = true,
				Path = text2,
				Bytes = new FileInfo(text2).Length,
				Warnings = list2
			};
		}
		catch (Exception ex2)
		{
			list2.Add(ex2.Message);
			return new DiagnosticBundleResult
			{
				Ok = false,
				Warnings = list2
			};
		}
		finally
		{
			try
			{
				File.Delete(text3);
			}
			catch
			{
			}
			try
			{
				Directory.Delete(text4, recursive: true);
			}
			catch
			{
			}
		}
	}

	public static string Sanitize(string? text)
	{
		if (string.IsNullOrEmpty(text)) return string.Empty;
		try
		{
			// 结构化内容先解析再生成：转义、数组、嵌套字段和非字符串敏感值不能绕过遮盖。
			if (text.TrimStart().StartsWith("{") || text.TrimStart().StartsWith("["))
			{
				try { return SanitizeJson(text); }
				catch (JsonException) { /* 多行普通日志继续保守文本路径。 */ }
			}
			return SanitizeText(text);
		}
		catch (RegexMatchTimeoutException) { return "[内容过长，未能完成脱敏，已省略]"; }
	}

	private static string SanitizeText(string text)
	{
		string input = SensitiveLogLineRegex.Replace(text, "[可能包含敏感字段的日志行已省略]");
		input = UserPathRegex.Replace(input, "%USERPROFILE%");
		input = ScrubIdentifierToken(input, Environment.UserName);
		input = ScrubIdentifierToken(input, Environment.MachineName);
		return EmailAddressRegex.Replace(input, "[邮箱已遮盖]");
	}

	private static string SanitizeJson(string text)
	{
		using var doc = JsonDocument.Parse(text);
		using var stream = new MemoryStream();
		using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
			WriteSanitized(writer, doc.RootElement);
		return Encoding.UTF8.GetString(stream.ToArray());
	}

	private static void WriteSanitized(Utf8JsonWriter writer, JsonElement value)
	{
		switch (value.ValueKind)
		{
			case JsonValueKind.Object:
				writer.WriteStartObject();
				foreach (var property in value.EnumerateObject())
				{
					writer.WritePropertyName(SanitizeText(property.Name));
					if (SensitiveKeyRegex.IsMatch(property.Name)) writer.WriteStringValue("***");
					else WriteSanitized(writer, property.Value);
				}
				writer.WriteEndObject();
				break;
			case JsonValueKind.Array:
				writer.WriteStartArray();
				foreach (var child in value.EnumerateArray()) WriteSanitized(writer, child);
				writer.WriteEndArray();
				break;
			case JsonValueKind.String:
				writer.WriteStringValue(SanitizeText(value.GetString() ?? string.Empty));
				break;
			default:
				value.WriteTo(writer);
				break;
		}
	}

	private static string ScrubIdentifierToken(string input, string token)
	{
		if (string.IsNullOrWhiteSpace(token) || token.Length < 3)
		{
			return input;
		}
		if (CommonReservedTokens.Contains(token.Trim()))
		{
			return input;
		}
		string pattern = "(?<![A-Za-z0-9_])" + Regex.Escape(token) + "(?![A-Za-z0-9_])";
		return Regex.Replace(input, pattern, "***", RegexOptions.IgnoreCase);
	}

	private static void WriteText(string path, string content, List<(string Name, bool Ok, string Detail)> notes, string entry)
	{
		string text;
		if (entry.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(content))
		{
			try { text = SanitizeJson(content); }
			catch (Exception ex) when (ex is JsonException or RegexMatchTimeoutException)
			{
				notes.Add((entry, false, "JSON无法完成结构化脱敏，已省略而非导出原文"));
				return;
			}
		}
		else text = Sanitize(content);
		if (string.IsNullOrWhiteSpace(text))
		{
			notes.Add((entry, false, "无内容"));
			return;
		}
		File.WriteAllText(path, text, Utf8Bom);
		notes.Add((entry, true, $"{text.Length} 字符"));
	}

	private static string ReadTail(string path, int maxBytes)
	{
		if (!File.Exists(path))
		{
			return string.Empty;
		}
		using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
		long length = fileStream.Length;
		if (length == 0L)
		{
			return string.Empty;
		}
		if (maxBytes <= 0 || length <= maxBytes)
		{
			using (StreamReader streamReader = new StreamReader(fileStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
			{
				return streamReader.ReadToEnd();
			}
		}
		fileStream.Seek(-maxBytes, SeekOrigin.End);
		byte[] array = new byte[maxBytes];
		int num = fileStream.Read(array, 0, maxBytes);
		if (num <= 0)
		{
			return string.Empty;
		}
		int i;
		for (i = 0; i < num && (array[i] & 0xC0) == 128; i++)
		{
		}
		return Encoding.UTF8.GetString(array, i, num - i);
	}

	private static string ResolveOutputDirectory(string? requested, List<string> warnings)
	{
		try
		{
			if (!string.IsNullOrWhiteSpace(requested) && Directory.Exists(requested))
			{
				return requested;
			}
			string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
			if (!string.IsNullOrWhiteSpace(folderPath) && Directory.Exists(folderPath))
			{
				return folderPath;
			}
			warnings.Add("桌面路径不可用，已改存数据目录。");
		}
		catch
		{
			warnings.Add("无法解析桌面路径，已改存数据目录。");
		}
		return MaxToolPaths.ResolveAppDataRoot();
	}

	private static string BuildReadme(DiagnosticBundleRequest request, List<(string Name, bool Ok, string Detail)> notes)
	{
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("MaxTool 诊断包");
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder3 = stringBuilder2;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(5, 1, stringBuilder2);
		handler.AppendLiteral("生成时间：");
		handler.AppendFormatted(DateTime.Now, "yyyy-MM-dd HH:mm:ss");
		stringBuilder3.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder4 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(3, 1, stringBuilder2);
		handler.AppendLiteral("版本：");
		handler.AppendFormatted(request.AppVersion);
		stringBuilder4.AppendLine(ref handler);
		stringBuilder.AppendLine();
		stringBuilder.AppendLine("## 包含内容");
		stringBuilder.AppendLine("00-README.txt        本文件");
		stringBuilder.AppendLine("01-环境.txt          机型、系统、版本、配置、最近日志摘要");
		stringBuilder.AppendLine("02-硬件探针.txt      主板/EC/风扇的只读探测结果");
		stringBuilder.AppendLine("03-运行日志/         各模块日志尾部（已脱敏）");
		stringBuilder.AppendLine("04-settings.json     MaxTool 配置（已脱敏）");
		stringBuilder.AppendLine("05-前端错误.json     界面层捕获的错误记录");
		stringBuilder.AppendLine("06-适配判定.txt      机型识别/显卡/能力矩阵/热键注册结果/受限原因");
		if (!string.IsNullOrWhiteSpace(request.SystemEvents))
		{
			stringBuilder.AppendLine("09-系统事件.txt      最近24小时显卡、硬件错误、异常重启及设备事件（不含原始报文）");
		}
		stringBuilder.AppendLine("07-环境报告.txt      系统与 DMI、最近一次探测缓存、风扇日志尾部");
		stringBuilder.AppendLine();
		stringBuilder.AppendLine("## 采集结果");
		foreach (var note in notes)
		{
			string item = note.Name;
			bool item2 = note.Ok;
			string item3 = note.Detail;
			stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder5 = stringBuilder2;
			handler = new StringBuilder.AppendInterpolatedStringHandler(4, 3, stringBuilder2);
			handler.AppendFormatted(item2 ? "[OK]  " : "[MISS]");
			handler.AppendLiteral(" ");
			handler.AppendFormatted(item);
			handler.AppendLiteral(" - ");
			handler.AppendFormatted(item3);
			stringBuilder5.AppendLine(ref handler);
		}
		if (request.Logs.Count == 0)
		{
			stringBuilder.AppendLine("[MISS] 未配置任何日志来源");
		}
		stringBuilder.AppendLine();
		stringBuilder.AppendLine("## 说明");
		stringBuilder.AppendLine("所有文本均已脱敏：用户名替换为 ***，用户目录替换为 %USERPROFILE%。");
		stringBuilder.AppendLine("把本文件直接发给作者即可；如问题与具体操作有关，请附带一段操作录屏。");
		return Sanitize(stringBuilder.ToString());
	}
}
