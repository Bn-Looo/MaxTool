using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MaxTool.Core.Models;
using MaxTool.Core.Services;

namespace MaxTool.Core.Config;

public sealed class SettingsStore
{
	private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = true,
		WriteIndented = true,
		TypeInfoResolver = new DefaultJsonTypeInfoResolver
		{
			Modifiers = { (Action<JsonTypeInfo>)delegate(JsonTypeInfo meta)
			{
				if (meta.Type == typeof(AppSettings))
				{
					meta.CreateObject = () => new AppSettings(existingDocument: true);
				}
			} }
		}
	};

	private static readonly HashSet<string> AllowedSeparators = new HashSet<string>(StringComparer.Ordinal) { "pipe", "slash", "dot", "dash", "space" };

	private static readonly object DiskGate = new object();

	private readonly string _settingsFile;

	private string MirrorFile => _settingsFile + ".bak";

	public string SettingsFilePath => _settingsFile;

	public SettingsStore(string? appDataRoot = null)
	{
		string path = MaxToolPaths.ResolveAppDataRoot(appDataRoot);
		_settingsFile = Path.Combine(path, "settings.json");
	}

	private AppSettings? ReadFrom(string path)
	{
		if (!File.Exists(path))
		{
			return null;
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(path));
		HashSet<string> hashSet = jsonDocument.RootElement.EnumerateObject().Select(delegate(JsonProperty p)
		{
			JsonProperty jsonProperty = p;
			return jsonProperty.Name;
		}).ToHashSet<string>(StringComparer.OrdinalIgnoreCase);
		bool hasCustomTdpPresets = hashSet.Contains("CustomTdpPresets");
		AppSettings appSettings = jsonDocument.RootElement.Deserialize<AppSettings>(SerializerOptions) ?? throw new InvalidDataException("设置文件只有空值");
		if (!hashSet.Contains("BackButtonHotkeysSchemaVersion"))
		{
			if (!hashSet.Contains("EnableBackButtonHotkeys"))
			{
				appSettings.EnableBackButtonHotkeys = false;
			}
			appSettings.BackButtonHotkeysSchemaVersion = 1;
		}
		if (!hashSet.Contains("GuideMenuButtonSchemaVersion"))
		{
			if (!hashSet.Contains("InterceptPhysicalMenuButton"))
			{
				appSettings.InterceptPhysicalMenuButton = true;
			}
			if (!hashSet.Contains("InterceptGuideMenuButton"))
			{
				appSettings.InterceptGuideMenuButton = false;
			}
			appSettings.GuideMenuButtonSchemaVersion = 1;
		}
		if (!hashSet.Contains("SleepTimeoutRetryEnabled"))
		{
			appSettings.SleepTimeoutRetryEnabled = false;
		}
		if (!hashSet.Contains("SleepDarkWakeAutoResleep"))
		{
			appSettings.SleepDarkWakeAutoResleep = false;
		}
		// 老用户升级已有 settings.json 时自动视为已完成新手引导，仅全新安装首开自动弹 1 次
		if (!hashSet.Contains("OnboardingCompleted"))
		{
			appSettings.OnboardingCompleted = true;
		}
		Normalize(appSettings, hasCustomTdpPresets);
		return appSettings;
	}

	/// <summary>
	/// F2-02: 用户主动重载配置时使用严格模式，绝不静默回退到 .bak 或默认配置。
	/// </summary>
	public bool TryLoadStrict(out AppSettings? settings, out string? error)
	{
		settings = null;
		error = null;
		lock (DiskGate)
		{
			if (!File.Exists(_settingsFile))
			{
				error = "未找到 settings.json 配置文件，已保留当前生效设置";
				return false;
			}
			try
			{
				AppSettings? loaded = ReadFrom(_settingsFile);
				if (loaded == null)
				{
					error = "配置文件为空，已保留当前生效设置";
					return false;
				}
				settings = loaded;
				return true;
			}
			catch (Exception ex)
			{
				error = "配置文件格式损坏（" + ex.Message + "），已保留当前生效设置";
				return false;
			}
		}
	}

	public AppSettings Load()
	{
		lock (DiskGate)
		{
			List<string> list = new List<string>();
			string[] array = new string[2] { _settingsFile, MirrorFile };
			foreach (string text in array)
			{
				try
				{
					AppSettings? appSettings = ReadFrom(text);
					if (appSettings == null)
					{
						continue;
					}
					if (list.Count > 0)
					{
						KeepFailedCopies(list);
					}
					if (!string.Equals(text, _settingsFile, StringComparison.OrdinalIgnoreCase))
					{
						// A recovery mirror is an older generation, not a fresh grant of local API access.
						appSettings.UndervoltApplyOnBoot = false;
						appSettings.UndervoltBootPolicyChosen = true;
                        appSettings.SleepTimeoutRetryEnabled = false;
                        appSettings.SleepDarkWakeAutoResleep = false;
                        appSettings.AiApiEnabled = false;
                        appSettings.AiApiPermissionLevel = "read_only";
						appSettings.AiApiToken = string.Empty;
					}
					return appSettings;
				}
				catch
				{
					list.Add(text);
				}
			}
			if (list.Count > 0)
			{
				KeepFailedCopies(list);
			}
			AppSettings appSettings2 = new AppSettings();
			Normalize(appSettings2, hasCustomTdpPresets: false);
			return appSettings2;
		}
	}

	private static string? ComputeFileSha256Safe(string filePath)
	{
		try
		{
			using FileStream fs = File.OpenRead(filePath);
			return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(fs));
		}
		catch
		{
			return null;
		}
	}

	private void KeepFailedCopies(List<string> paths)
	{
		string text = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
		List<string> list = new List<string> { $"[{DateTime.Now:O}] 设置文件解析失败，已保留现场：" };
		bool anyCopied = false;
		foreach (string path in paths)
		{
			try
			{
				if (!File.Exists(path))
				{
					continue;
				}
				string? srcHash = ComputeFileSha256Safe(path);
				string? dir = Path.GetDirectoryName(path);
				string fileName = Path.GetFileName(path);
				string prefix = fileName + ".corrupt.";
				if (!string.IsNullOrEmpty(srcHash) && !string.IsNullOrEmpty(dir) && Directory.Exists(dir))
				{
					string[] existing = Directory.GetFiles(dir, prefix + "*");
					bool duplicate = false;
					foreach (string oldFile in existing)
					{
						string? oldHash = ComputeFileSha256Safe(oldFile);
						if (string.Equals(oldHash, srcHash, StringComparison.OrdinalIgnoreCase))
						{
							duplicate = true;
							break;
						}
					}
					if (duplicate)
					{
						continue;
					}
					// 仅保留最早 1 份现场 + 最近若干份互异坏件，总上限 10 份
					if (existing.Length >= 10)
					{
						Array.Sort(existing, StringComparer.OrdinalIgnoreCase);
						for (int k = 1; k <= existing.Length - 9; k++)
						{
							try { File.Delete(existing[k]); } catch { }
						}
					}
				}
				string text2 = path + ".corrupt." + text;
				File.Copy(path, text2, overwrite: true);
				list.Add(path + " -> " + text2);
				anyCopied = true;
			}
			catch (Exception ex)
			{
				list.Add(path + " 复制失败：" + ex.Message);
				anyCopied = true;
			}
		}
		if (!anyCopied)
		{
			return;
		}
		try
		{
			File.AppendAllLines(Path.Combine(Path.GetDirectoryName(_settingsFile) ?? ".", "settings-corrupt.log"), list);
		}
		catch
		{
		}
	}

	public void Save(AppSettings settings)
	{
		lock (DiskGate)
		{
			Normalize(settings);
			string text = JsonSerializer.Serialize(settings, SerializerOptions);
			string? directoryName = Path.GetDirectoryName(_settingsFile);
			if (!string.IsNullOrEmpty(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			string text2 = _settingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
			try
			{
				WriteDurable(text2, text);
				if (ReadFrom(text2) == null)
				{
					throw new IOException("新设置无法读回");
				}
				bool flag = false;
				if (File.Exists(_settingsFile))
				{
					try
					{
						flag = ReadFrom(_settingsFile) != null;
					}
					catch
					{
					}
				}
				if (flag)
				{
					File.Replace(text2, _settingsFile, MirrorFile, ignoreMetadataErrors: true);
				}
				else
				{
					File.Move(text2, _settingsFile, overwrite: true);
				}
			}
			finally
			{
				try
				{
					File.Delete(text2);
				}
				catch
				{
				}
			}
		}
	}

	private static void WriteDurable(string path, string text)
	{
		using FileStream fileStream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough);
		using StreamWriter streamWriter = new StreamWriter(fileStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
		streamWriter.Write(text);
		streamWriter.Flush();
		fileStream.Flush(flushToDisk: true);
	}

	private static int InRange(int value, int low, int high)
	{
		return Math.Clamp(value, low, high);
	}

	private static int WhenUnset(int value, int fallback)
	{
		if (value > 0)
		{
			return value;
		}
		return fallback;
	}

	public static void Normalize(AppSettings settings, bool hasCustomTdpPresets = true)
	{
		settings.CurrentTdpWatts = InRange(settings.CurrentTdpWatts, 3, 120);
		settings.BatteryTdpWatts = InRange(settings.BatteryTdpWatts, 3, 120);
		settings.AcTdpWatts = InRange(settings.AcTdpWatts, 3, 120);
		settings.SlowPptWatts = InRange(WhenUnset(settings.SlowPptWatts, Math.Min(130, settings.CurrentTdpWatts + 5)), 3, 130);
		settings.FastPptWatts = InRange(WhenUnset(settings.FastPptWatts, Math.Min(140, Math.Max(settings.SlowPptWatts, settings.CurrentTdpWatts + 8))), 3, 140);
		settings.ManualFanPercent = InRange(settings.ManualFanPercent, 0, 100);
		settings.FanRiseDelaySeconds = FanRiseDelayController.ClampDelaySeconds(settings.FanRiseDelaySeconds);
		settings.GamepadKeymap = GamepadKeymapConfig.Normalize(settings.GamepadKeymap);
		settings.IgpuClockMode = IgpuClockCatalog.NormalizeMode(settings.IgpuClockMode);
		settings.IgpuFixedClockMhz = ((settings.IgpuFixedClockMhz > 0) ? InRange(settings.IgpuFixedClockMhz, 300, 3200) : 0);
		settings.IgpuFloatMinMhz = InRange(WhenUnset(settings.IgpuFloatMinMhz, 1000), 300, 3200);
		settings.IgpuFloatMaxMhz = InRange(WhenUnset(settings.IgpuFloatMaxMhz, 2600), settings.IgpuFloatMinMhz, 3200);
		settings.AudioHapticsIntensity = InRange(settings.AudioHapticsIntensity, 0, 100);
		settings.AudioHapticsLowMinHz = InRange(WhenUnset(settings.AudioHapticsLowMinHz, 20), 15, 250);
		settings.AudioHapticsLowMaxHz = InRange(WhenUnset(settings.AudioHapticsLowMaxHz, 100), settings.AudioHapticsLowMinHz + 10, 400);
		settings.AudioHapticsHighMinHz = InRange(WhenUnset(settings.AudioHapticsHighMinHz, 100), 60, 1000);
		settings.AudioHapticsHighMaxHz = InRange(WhenUnset(settings.AudioHapticsHighMaxHz, 350), settings.AudioHapticsHighMinHz + 20, 4000);
		AppSettings appSettings = settings;
		string text = (settings.HybridCoreMode ?? "auto").Trim().ToLowerInvariant();
		string hybridCoreMode = ((text == "prefer_p") ? "prefer_p" : ((!(text == "prefer_e")) ? "auto" : "prefer_e"));
		appSettings.HybridCoreMode = hybridCoreMode;
		appSettings = settings;
		if (appSettings.RsrHotkey == null)
		{
			AppSettings appSettings2 = appSettings;
			HotkeyBinding rsrHotkey = new HotkeyBinding
			{
				Modifiers = 3u,
				VirtualKey = 82u,
				DisplayText = "Ctrl + Alt + R",
				Enabled = false
			};
			appSettings2.RsrHotkey = rsrHotkey;
		}
		List<int> list = (from result in (settings.CustomTdpPresets ?? new List<int>()).Select((int value2) => InRange(value2, 3, 120)).Distinct()
			orderby result
			select result).ToList();
		if (!hasCustomTdpPresets)
		{
			(int, int)[] array = new(int, int)[3]
			{
				(settings.TdpPresetSilent, 18),
				(settings.TdpPresetBalanced, 40),
				(settings.TdpPresetTurbo, 80)
			};
			for (int i = 0; i < array.Length; i++)
			{
				var (num, num2) = array[i];
				if (num >= 8 && num <= 120 && num != num2)
				{
					list.Add(num);
				}
			}
			list = (from result in list.Distinct()
				orderby result
				select result).ToList();
		}
		settings.CustomTdpPresets = ((list.Count > 0) ? list : new List<int> { 15, 25, 35, 45, 60, 80, 100 });
		settings.FanCurves = FanCurveEvaluator.NormalizeCurves(settings.FanCurves);
		string key = (settings.FanMode ?? "auto").Trim().ToLowerInvariant();
		if (new Dictionary<string, (string, string?)>(StringComparer.Ordinal)
		{
			["auto"] = ("auto", null),
			["manual"] = ("manual", null),
			["curve"] = ("curve", null),
			["silent"] = ("curve", "low_rpm"),
			["balanced"] = ("curve", "linear_60"),
			["turbo"] = ("curve", "max_cool")
		}.TryGetValue(key, out var value3))
		{
			(settings.FanMode, _) = value3;
			if (value3.Item2 != null)
			{
				settings.ActiveFanCurveId = value3.Item2;
			}
		}
		else
		{
			settings.FanMode = "auto";
		}
		settings.ActiveFanCurveId = FanCurveEvaluator.ResolveActiveCurve(settings.FanCurves, settings.ActiveFanCurveId).Id;
		string text2 = (settings.ExternalFanMode ?? "").Trim().ToLowerInvariant();
		if (!(text2 == "follow") && !(text2 == "independent"))
		{
			text2 = (settings.ExternalFanControl ? "follow" : "off");
		}
		settings.ExternalFanMode = text2;
		settings.ExternalFanControl = text2 != "off";
		settings.ExternalFanPercent = InRange(WhenUnset(settings.ExternalFanPercent, 50), 0, 100);
		string text3 = (settings.PreferredOskMode ?? "tabtip").Trim().ToLowerInvariant();
		settings.PreferredOskMode = ((text3 == "osk") ? "osk" : "tabtip");
		settings.UiLanguage = UiLanguageResolver.NormalizeUiLanguage(settings.UiLanguage);
		settings.OverlayRenderer = RtssOsdFormatter.NormalizeRendererMode(settings.OverlayRenderer);
		settings.OverlayColorMode = RtssOsdFormatter.NormalizeColorMode(settings.OverlayColorMode);
		appSettings = settings;
		if (appSettings.OverlayItemColors == null)
		{
			Dictionary<string, string> dictionary2 = (appSettings.OverlayItemColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
		}
		string text4 = (settings.OverlaySeparator ?? "pipe").Trim().ToLowerInvariant();
		settings.OverlaySeparator = (AllowedSeparators.Contains(text4) ? text4 : "pipe");
		// 配置表达40–100；实际执行始终由各品牌设备的能力范围再限制（如GPD 50、联想固定阈值）。
		settings.BatteryChargeLimitPercent = InRange(settings.BatteryChargeLimitPercent, 40, 100);
		settings.SmartFpsTargetFps = InRange(WhenUnset(settings.SmartFpsTargetFps, 60), 24, 144);
		settings.SmartFpsMinWatts = InRange(WhenUnset(settings.SmartFpsMinWatts, 10), 5, 100);
		settings.SmartFpsMaxWatts = InRange(WhenUnset(settings.SmartFpsMaxWatts, 45), Math.Max(10, settings.SmartFpsMinWatts + 2), 120);
		appSettings = settings;
		if (appSettings.Gyro == null)
		{
			GyroSettings gyroSettings2 = (appSettings.Gyro = new GyroSettings());
		}
		GyroSignalProcessor.NormalizeSettings(settings.Gyro);
		appSettings = settings;
		if (appSettings.PerGameProfiles == null)
		{
			Dictionary<string, GamePerformanceProfile> dictionary4 = (appSettings.PerGameProfiles = new Dictionary<string, GamePerformanceProfile>(StringComparer.OrdinalIgnoreCase));
		}
		foreach (GamePerformanceProfile value4 in settings.PerGameProfiles.Values)
		{
			if (value4 != null)
			{
				value4.GyroModeOverride = GyroSignalProcessor.NormalizeModeOverride(value4.GyroModeOverride);
				value4.GyroSensitivityScale = ((!double.IsFinite(value4.GyroSensitivityScale) || value4.GyroSensitivityScale <= 0.0) ? 1.0 : Math.Clamp(value4.GyroSensitivityScale, 0.3, 3.0));
			}
		}
	}
}
