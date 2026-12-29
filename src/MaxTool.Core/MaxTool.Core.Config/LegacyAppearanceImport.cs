using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaxTool.Core.Models;

namespace MaxTool.Core.Config;

public sealed class LegacyAppearanceImport
{
	private sealed record Approval(string Source, byte[]? SourceDigest, IReadOnlyList<LegacyAppearanceChange> Changes, string Token, long CreatedTimestamp);

	private sealed record Source(byte[] Digest, Dictionary<string, string> Values);

	private static readonly string[] Sources = new string[2] { "Max3-Tool", "HandheldOpti" };

	private static readonly string[] Keys = new string[13]
	{
		"uiTheme", "uiLayout", "uiLanguage", "noticeStyle", "noticePosition", "noticeDurationMs", "overlayPosition", "overlayOpacity", "overlayBgOpacity", "overlayTextColor",
		"overlayTextScale", "overlaySeparator", "overlayFontFamily"
	};

	private static readonly TimeSpan ApprovalLifetime = TimeSpan.FromMinutes(3.0);

	private const int MaxBytes = 2097152;

	public const int ProfileMaxBytes = 8192;

	private const string ProfileFormat = "maxtool-appearance/v1";

	private const string ProfileSource = "MaxTool";

	private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

	private readonly object _gate = new object();

	private readonly string _localRoot;

	private readonly TimeProvider _clock;

	private Approval? _approval;

	public LegacyAppearanceImport()
		: this(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
	{
	}

	public LegacyAppearanceImport(string localRoot, TimeProvider? clock = null)
	{
		_localRoot = localRoot;
		_clock = clock ?? TimeProvider.System;
	}

	public LegacyAppearancePreview Preview(AppSettings settings)
	{
		ArgumentNullException.ThrowIfNull(settings, "settings");
		lock (_gate)
		{
			_approval = null;
			bool flag = false;
			string[] sources = Sources;
			foreach (string source in sources)
			{
				try
				{
					using FileStream input = OpenSource(source);
					Source source2 = ReadSource(input);
					if (source2.Values.Count == 0)
					{
						flag = true;
						continue;
					}
					return Prepare(settings, source, source2.Digest, source2.Values);
				}
				catch (FileNotFoundException)
				{
				}
				catch (DirectoryNotFoundException)
				{
				}
				catch (Exception ex3) when (IsInputFailure(ex3))
				{
					flag = true;
				}
			}
			return new LegacyAppearancePreview(flag ? "invalid" : "absent", null, Array.Empty<LegacyAppearanceChange>(), null);
		}
	}

	public static string ExportProfile(AppSettings settings)
	{
		ArgumentNullException.ThrowIfNull(settings, "settings");
		ArrayBufferWriter<byte> arrayBufferWriter = new ArrayBufferWriter<byte>();
		using (Utf8JsonWriter utf8JsonWriter = new Utf8JsonWriter(arrayBufferWriter, new JsonWriterOptions
		{
			Indented = true
		}))
		{
			utf8JsonWriter.WriteStartObject();
			utf8JsonWriter.WriteString("format", "maxtool-appearance/v1");
			utf8JsonWriter.WriteStartObject("appearance");
			string[] keys = Keys;
			foreach (string text in keys)
			{
				string? text2 = Get(settings, text);
				if (text2 == null)
				{
					continue;
				}
				string? text3 = Canonical(text, text2);
				if (text3 != null)
				{
					switch (text)
					{
					case "noticeDurationMs":
						utf8JsonWriter.WriteNumber(text, int.Parse(text3, CultureInfo.InvariantCulture));
						break;
					case "overlayOpacity":
					case "overlayBgOpacity":
					case "overlayTextScale":
						utf8JsonWriter.WriteNumber(text, double.Parse(text3, CultureInfo.InvariantCulture));
						break;
					default:
						utf8JsonWriter.WriteString(text, text3);
						break;
					}
				}
			}
			utf8JsonWriter.WriteEndObject();
			utf8JsonWriter.WriteEndObject();
		}
		return StrictUtf8.GetString(arrayBufferWriter.WrittenSpan);
	}

	public LegacyAppearancePreview PreviewProfile(AppSettings settings, string? text)
	{
		ArgumentNullException.ThrowIfNull(settings, "settings");
		lock (_gate)
		{
			_approval = null;
			if (string.IsNullOrWhiteSpace(text) || text.Length > 8192)
			{
				return new LegacyAppearancePreview("invalid", "MaxTool", Array.Empty<LegacyAppearanceChange>(), null);
			}
			try
			{
				byte[] bytes = StrictUtf8.GetBytes(text);
				if (bytes.Length > 8192)
				{
					return new LegacyAppearancePreview("invalid", "MaxTool", Array.Empty<LegacyAppearanceChange>(), null);
				}
				using JsonDocument jsonDocument = JsonDocument.Parse(bytes, new JsonDocumentOptions
				{
					MaxDepth = 4
				});
				RequireObject(jsonDocument.RootElement);
				string? a = null;
				JsonElement element = default(JsonElement);
				HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
				foreach (JsonProperty item in jsonDocument.RootElement.EnumerateObject())
				{
					if (!hashSet.Add(item.Name))
					{
						throw new InvalidDataException("Duplicate appearance profile field.");
					}
					string name = item.Name;
					if (!(name == "format"))
					{
						if (name == "appearance" && item.Value.ValueKind == JsonValueKind.Object)
						{
							element = item.Value;
							continue;
						}
					}
					else if (item.Value.ValueKind == JsonValueKind.String)
					{
						a = item.Value.GetString();
						continue;
					}
					throw new InvalidDataException("Unknown or invalid appearance profile field.");
				}
				if (!string.Equals(a, "maxtool-appearance/v1", StringComparison.Ordinal) || element.ValueKind != JsonValueKind.Object)
				{
					throw new InvalidDataException("Unknown appearance profile version.");
				}
				Dictionary<string, string> dictionary = ReadValues(element, strict: true);
				if (dictionary.Count == 0)
				{
					throw new InvalidDataException("Empty appearance profile.");
				}
				return Prepare(settings, "MaxTool", null, dictionary);
			}
			catch (Exception ex2) when (((Func<bool>)delegate
			{
				// Could not convert BlockContainer to single expression
				Exception ex = ex2;
				return ((Func<bool>)delegate
				{
					bool flag = IsInputFailure(ex);
					if (!flag)
					{
						flag = ((ex is InvalidOperationException || ex is FormatException) ? true : false);
					}
					return flag;
				})();
			}).Invoke())
			{
				return new LegacyAppearancePreview("invalid", "MaxTool", Array.Empty<LegacyAppearanceChange>(), null);
			}
		}
	}

	private LegacyAppearancePreview Prepare(AppSettings settings, string source, byte[]? digest, IReadOnlyDictionary<string, string> values)
	{
		List<LegacyAppearanceChange> list = new List<LegacyAppearanceChange>(Keys.Length);
		string[] keys = Keys;
		foreach (string key in keys)
		{
			if (!values.TryGetValue(key, out string? value))
			{
				continue;
			}
			string? text = Get(settings, key);
			if (text != null)
			{
				string? text2 = Canonical(key, text);
				if (text2 != null && !string.Equals(text2, value, StringComparison.Ordinal))
				{
					list.Add(new LegacyAppearanceChange(key, text, value));
				}
			}
		}
		ReadOnlyCollection<LegacyAppearanceChange> readOnlyCollection = list.AsReadOnly();
		if (readOnlyCollection.Count == 0)
		{
			return new LegacyAppearancePreview("no_changes", source, readOnlyCollection, null);
		}
		string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
		_approval = new Approval(source, digest, readOnlyCollection, token, _clock.GetTimestamp());
		return new LegacyAppearancePreview("ready", source, readOnlyCollection, token);
	}

	public LegacyAppearanceResult Apply(AppSettings settings, string? token, Action persist)
	{
		AppSettings settings2 = settings;
		ArgumentNullException.ThrowIfNull(settings2, "settings");
		ArgumentNullException.ThrowIfNull(persist, "persist");
		lock (_gate)
		{
			Approval? approval = _approval;
			if ((object?)approval == null || !string.Equals(token, approval.Token, StringComparison.Ordinal))
			{
				return new LegacyAppearanceResult("expired", Array.Empty<LegacyAppearanceChange>());
			}
			_approval = null;
			if (_clock.GetElapsedTime(approval.CreatedTimestamp) >= ApprovalLifetime)
			{
				return new LegacyAppearanceResult("expired", Array.Empty<LegacyAppearanceChange>());
			}
			if (approval.Changes.Any((LegacyAppearanceChange change) => Get(settings2, change.Key) != change.Before))
			{
				return new LegacyAppearanceResult("changed", Array.Empty<LegacyAppearanceChange>());
			}
			byte[]? sourceDigest = approval.SourceDigest;
			if (sourceDigest == null)
			{
				return ApplyChanges(settings2, approval.Changes, persist);
			}
			FileStream fileStream;
			try
			{
				fileStream = OpenSource(approval.Source);
			}
			catch (Exception ex) when (IsInputFailure(ex))
			{
				return new LegacyAppearanceResult("changed", Array.Empty<LegacyAppearanceChange>());
			}
			using (fileStream)
			{
				byte[] digest;
				try
				{
					digest = ReadSource(fileStream).Digest;
				}
				catch (Exception ex2) when (IsInputFailure(ex2))
				{
					return new LegacyAppearanceResult("changed", Array.Empty<LegacyAppearanceChange>());
				}
				if (!CryptographicOperations.FixedTimeEquals(sourceDigest, digest))
				{
					return new LegacyAppearanceResult("changed", Array.Empty<LegacyAppearanceChange>());
				}
				return ApplyChanges(settings2, approval.Changes, persist);
			}
		}
	}

	private static LegacyAppearanceResult ApplyChanges(AppSettings settings, IReadOnlyList<LegacyAppearanceChange> changes, Action persist)
	{
		foreach (LegacyAppearanceChange change in changes)
		{
			Set(settings, change.Key, change.After);
		}
		try
		{
			persist();
		}
		catch (Exception ex)
		{
			foreach (LegacyAppearanceChange change2 in changes)
			{
				Set(settings, change2.Key, change2.Before);
			}
			if (!IsInputFailure(ex))
			{
				throw;
			}
			return new LegacyAppearanceResult("failed", Array.Empty<LegacyAppearanceChange>());
		}
		return new LegacyAppearanceResult("applied", changes);
	}

	public void Dismiss(string? token)
	{
		lock (_gate)
		{
			Approval? approval = _approval;
			if ((object?)approval != null && string.Equals(token, approval.Token, StringComparison.Ordinal))
			{
				_approval = null;
			}
		}
	}

	private FileStream OpenSource(string source)
	{
		if (string.IsNullOrWhiteSpace(_localRoot) || !Path.IsPathFullyQualified(_localRoot) || _localRoot.StartsWith('\\') || _localRoot.StartsWith("//", StringComparison.Ordinal))
		{
			throw new DirectoryNotFoundException();
		}
		string fullPath = Path.GetFullPath(_localRoot);
		string text = Path.Combine(fullPath, source);
		string path = Path.Combine(text, "settings.json");
		RequirePlainPath(fullPath, directory: true);
		RequirePlainPath(text, directory: true);
		RequirePlainPath(path, directory: false);
		return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
	}

	private static void RequirePlainPath(string path, bool directory)
	{
		FileAttributes attributes = File.GetAttributes(path);
		if ((attributes & FileAttributes.ReparsePoint) != 0 || (attributes & FileAttributes.Directory) != 0 != directory)
		{
			throw new InvalidDataException("The legacy settings path is not a plain file or directory.");
		}
	}

	private static Source ReadSource(FileStream input)
	{
		long length = input.Length;
		if (length <= 0 || length > 2097152)
		{
			throw new InvalidDataException("Legacy settings file size is outside the supported range.");
		}
		byte[] array = new byte[(int)length];
		input.ReadExactly(array);
		if (input.ReadByte() != -1)
		{
			throw new InvalidDataException("The legacy settings changed while they were read.");
		}
		ReadOnlyMemory<byte> utf8Json = array;
		if (array.AsSpan().StartsWith("\ufeff"u8))
		{
			utf8Json = array.AsMemory(3);
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(utf8Json, new JsonDocumentOptions
			{
				MaxDepth = 32
			});
			return new Source(SHA256.HashData(array), ReadValues(jsonDocument.RootElement, strict: false));
		}
		catch (Exception ex) when (((ex is InvalidOperationException || ex is FormatException) ? 1 : 0) != 0)
		{
			throw new InvalidDataException("Legacy setting names and values must contain valid Unicode.", ex);
		}
	}

	private static void RequireObject(JsonElement element)
	{
		if (element.ValueKind != JsonValueKind.Object)
		{
			throw new InvalidDataException("Appearance values must be an object.");
		}
	}

	private static Dictionary<string, string> ReadValues(JsonElement element, bool strict)
	{
		RequireObject(element);
		Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
		HashSet<string> hashSet = new HashSet<string>(strict ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
		StringComparison match = (strict ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
		foreach (JsonProperty property in element.EnumerateObject())
		{
			string? text = Keys.FirstOrDefault((string candidate) => string.Equals(candidate, property.Name, match));
			if (text == null)
			{
				if (strict)
				{
					throw new InvalidDataException("Unsupported appearance field.");
				}
				continue;
			}
			if (!hashSet.Add(text))
			{
				throw new InvalidDataException("A supported appearance field appears more than once.");
			}
			JsonElement value = property.Value;
			string? text2;
			switch (text)
			{
			case "noticeDurationMs":
			{
				if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var value2))
				{
					text2 = value2.ToString(CultureInfo.InvariantCulture);
					break;
				}
				goto IL_0154;
			}
			case "overlayOpacity":
			case "overlayBgOpacity":
			case "overlayTextScale":
			{
				if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var value3))
				{
					text2 = FormatNumber(value3);
					break;
				}
				goto IL_0154;
			}
			default:
				{
					text2 = ((value.ValueKind != JsonValueKind.String) ? null : value.GetString());
					break;
				}
				IL_0154:
				text2 = null;
				break;
			}
			string? text3 = text2;
			if (text3 != null)
			{
				string? text4 = Canonical(text, text3);
				if (text4 != null)
				{
					dictionary.Add(text, text4);
					continue;
				}
			}
			if (strict)
			{
				throw new InvalidDataException("Wrong type or invalid appearance value.");
			}
		}
		return dictionary;
	}

	private static string? Canonical(string key, string input)
	{
		if (input.Length > 64)
		{
			return null;
		}
		string text = input.Trim().ToLowerInvariant();
		switch (key)
		{
		case "uiTheme":
			switch (text)
			{
			case "aurora":
			case "default":
				return "aurora";
			case "liquid":
			case "frost":
			case "glass":
			case "liquid-dark":
			case "sakura-gold":
			case "cocoa-light":
			case "glass-light":
			case "cyber-cyan":
			case "glass-dark":
			case "crimson-forge":
			case "nebula-violet":
			case "liquid-light":
			case "crimson-shadow":
			case "emerald-tactical":
			case "oat-honey":
				return UiThemeCatalog.Normalize(text);
			default:
				return null;
			}
		case "uiLayout":
			if (!(text == "bento") && !(text == "cockpit") && 0 == 0)
			{
				return null;
			}
			return text;
		case "uiLanguage":
			switch (text.Replace('_', '-'))
			{
			case "zh":
			case "zh-cn":
			case "zh-tw":
			case "zh-hk":
			case "zh-sg":
			case "chinese":
			case "zh-hans":
				return "zh-CN";
			case "en":
			case "en-us":
			case "en-gb":
			case "en-au":
			case "en-ca":
			case "en-nz":
			case "english":
				return "en-US";
			case "auto":
				return "auto";
			default:
				return null;
			}
		case "noticeStyle":
			if (!NoticeStyleCatalog.IsKnown(text))
			{
				return null;
			}
			return text;
		case "noticePosition":
		{
			bool flag2;
			switch (text)
			{
			case "top-left":
			case "top-center":
			case "top-right":
			case "bottom-center":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			if (!flag2)
			{
				return null;
			}
			return text;
		}
		case "noticeDurationMs":
		{
			if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) || result < 600 || result > 15000)
			{
				return null;
			}
			return result.ToString(CultureInfo.InvariantCulture);
		}
		case "overlayPosition":
		{
			bool flag4;
			switch (text)
			{
			case "top-left":
			case "top-center":
			case "top-right":
			case "bottom-left":
			case "bottom-center":
			case "bottom-right":
				flag4 = true;
				break;
			default:
				flag4 = false;
				break;
			}
			if (!flag4)
			{
				return null;
			}
			return text;
		}
		case "overlayOpacity":
		case "overlayBgOpacity":
			return FormatWithin(text, 0.0, 1.0);
		case "overlayTextScale":
			return FormatWithin(text, 0.8, 1.8);
		case "overlayTextColor":
			if (text.Length != 7 || text[0] != '#' || text.AsSpan(1).IndexOfAnyExcept("0123456789abcdef") >= 0)
			{
				return null;
			}
			return text.ToUpperInvariant();
		case "overlaySeparator":
		{
			bool flag3;
			switch (text)
			{
			case "pipe":
			case "slash":
			case "dot":
			case "dash":
			case "space":
				flag3 = true;
				break;
			default:
				flag3 = false;
				break;
			}
			if (!flag3)
			{
				return null;
			}
			return text;
		}
		case "overlayFontFamily":
		{
			bool flag;
			switch (text)
			{
			case "default":
			case "mono":
			case "yahei":
			case "hei":
			case "rounded":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (!flag)
			{
				return null;
			}
			return text;
		}
		default:
			return null;
		}
	}

	private static string? FormatWithin(string raw, double min, double max)
	{
		if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) || !double.IsFinite(result) || !(min <= result) || !(result <= max))
		{
			return null;
		}
		return FormatNumber(result);
	}

	private static string FormatNumber(double value)
	{
		return ((value == 0.0) ? 0.0 : value).ToString("R", CultureInfo.InvariantCulture);
	}

	private static string? Get(AppSettings settings, string key)
	{
		return key switch
		{
			"uiTheme" => settings.UiTheme, 
			"uiLayout" => settings.UiLayout, 
			"uiLanguage" => settings.UiLanguage, 
			"noticeStyle" => settings.NoticeStyle, 
			"noticePosition" => settings.NoticePosition, 
			"noticeDurationMs" => settings.NoticeDurationMs.ToString(CultureInfo.InvariantCulture), 
			"overlayPosition" => settings.OverlayPosition, 
			"overlayOpacity" => FormatNumber(settings.OverlayOpacity), 
			"overlayBgOpacity" => FormatNumber(settings.OverlayBgOpacity), 
			"overlayBgColor" => settings.OverlayBgColor, 
			"overlayTextColor" => settings.OverlayTextColor, 
			"overlayTextScale" => FormatNumber(settings.OverlayTextScale), 
			"overlaySeparator" => settings.OverlaySeparator, 
			"overlayFontFamily" => settings.OverlayFontFamily, 
			_ => throw new ArgumentOutOfRangeException("key"), 
		};
	}

	private static void Set(AppSettings settings, string key, string value)
	{
		switch (key)
		{
		case "uiTheme":
			settings.UiTheme = value;
			break;
		case "uiLayout":
			settings.UiLayout = value;
			break;
		case "uiLanguage":
			settings.UiLanguage = value;
			break;
		case "noticeStyle":
			settings.NoticeStyle = value;
			break;
		case "noticePosition":
			settings.NoticePosition = value;
			break;
		case "noticeDurationMs":
			settings.NoticeDurationMs = int.Parse(value, CultureInfo.InvariantCulture);
			break;
		case "overlayPosition":
			settings.OverlayPosition = value;
			break;
		case "overlayOpacity":
			settings.OverlayOpacity = double.Parse(value, CultureInfo.InvariantCulture);
			break;
		case "overlayBgOpacity":
			settings.OverlayBgOpacity = double.Parse(value, CultureInfo.InvariantCulture);
			break;
		case "overlayBgColor":
			settings.OverlayBgColor = (string.IsNullOrWhiteSpace(value) || value.Trim().Length != 7 || value.Trim()[0] != '#') ? string.Empty : value.Trim().ToUpperInvariant();
			break;
		case "overlayTextColor":
			settings.OverlayTextColor = value;
			break;
		case "overlayTextScale":
			settings.OverlayTextScale = double.Parse(value, CultureInfo.InvariantCulture);
			break;
		case "overlaySeparator":
			settings.OverlaySeparator = value;
			break;
		case "overlayFontFamily":
			settings.OverlayFontFamily = value;
			break;
		default:
			throw new ArgumentOutOfRangeException("key");
		}
	}

	private static bool IsInputFailure(Exception ex)
	{
		if (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException || ex is JsonException || ex is SecurityException || ex is ArgumentException || ex is NotSupportedException)
		{
			return true;
		}
		return false;
	}
}
