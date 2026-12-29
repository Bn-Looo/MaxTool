using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.App.Native;

public sealed class RtssConfigSync : IDisposable
{
	private const int DebounceMs = 1000;

	private const string BackupSuffix = ".bak-maxtool";

	private const int BaseFontHeight = -9;

	private const string DefaultTextColor = "FFE36464";

	private const string DefaultFontFace = "Unispace";

	private const int TargetAppDetectionLevel = 2;

	private readonly RtssSharedMemoryClient _rtss;

	private readonly Action<string> _log;

	private readonly Timer _timer;

	private readonly object _gate = new object();

	private int _pendingAlpha = -1;

	private int _pendingFontHeight;

	private bool _pendingTextShadow;

	private string _pendingColor = "FFE36464";

	internal const string FrameGenHostProfileFileName = "MaxTool.FrameGenHost.exe.cfg";

	private int _pendingTextAlpha = 255;

	private string _pendingBgColor = "000000";

	private string _pendingFace = "Unispace";

	private string _lastAppliedKey;


	private bool _disposed;

	private bool _ownOsdEnabled = true;

	private bool _allowAutoLaunch;

	private string? _journalGlobalPath;

	private readonly Dictionary<string, (string? OriginalValue, string AppliedValue)> _ownedGlobalFields = new Dictionary<string, (string? OriginalValue, string AppliedValue)>(StringComparer.OrdinalIgnoreCase);


	public bool AllowAutoLaunch
	{
		get
		{
			return _allowAutoLaunch;
		}
		set
		{
			_allowAutoLaunch = value;
		}
	}

	public RtssConfigSync(RtssSharedMemoryClient rtss, Action<string> log)
	{
		_rtss = rtss;
		_log = log;
		_lastAppliedKey = string.Empty;
		_timer = new Timer(delegate
		{
			Flush();
		}, null, -1, -1);
	}

	public void Request(double bgOpacity, double textScale, string? textColor, double textOpacity = 1.0, string? fontFamily = null, bool textShadow = false, string? bgColor = null)
	{
		if (_disposed)
		{
			return;
		}
		int value = (int)Math.Round(Math.Clamp(bgOpacity, 0.0, 1.0) * 255.0);
		value = Math.Clamp(value, 0, 255);
		int value2 = (int)Math.Round(Math.Clamp(textOpacity, 0.0, 1.0) * 255.0);
		value2 = Math.Clamp(value2, 0, 255);
		string text = FontFaceForKey(fontFamily);
		double num = Math.Clamp(textScale, 0.8, 1.8);
		int value3 = (int)Math.Round(-9.0 * num, MidpointRounding.AwayFromZero);
		value3 = Math.Clamp(value3, -24, -6);
		string text2 = NormalizeColor(textColor);
		string bgRgb = NormalizeBgRgb(bgColor);
		lock (_gate)
		{
			if (value == _pendingAlpha && value3 == _pendingFontHeight && value2 == _pendingTextAlpha && textShadow == _pendingTextShadow && string.Equals(text, _pendingFace, StringComparison.Ordinal) && string.Equals(text2, _pendingColor, StringComparison.OrdinalIgnoreCase) && string.Equals(bgRgb, _pendingBgColor, StringComparison.OrdinalIgnoreCase))
			{
				return;
			}
			_pendingAlpha = value;
			_pendingFontHeight = value3;
			_pendingTextAlpha = value2;
			_pendingFace = text;
			_pendingColor = text2;
			_pendingTextShadow = textShadow;
			_pendingBgColor = bgRgb;
		}
		try
		{
			_timer.Change(1000, -1);
		}
		catch (ObjectDisposedException)
		{
		}
	}

	public void SetOwnOsdEnabled(bool enabled, bool stopProcess = true)
	{
		if (_disposed || _ownOsdEnabled == enabled)
		{
			return;
		}
		_ownOsdEnabled = enabled;
		// The global switch and the RTSS process belong to the user.
        if (!enabled) { _rtss.ClearOsd(); RestoreOwnedGlobalFields(); return; }
        lock (_gate)
		{
			if (_pendingAlpha < 0)
			{
				_pendingAlpha = (int)Math.Round(219.29999999999998);
				_pendingFontHeight = -9;
				_pendingColor = "FFE36464";
			}
		}
		try
		{
			_timer.Change(0, -1);
		}
		catch (ObjectDisposedException)
		{
		}
	}

	internal static string NormalizeColor(string? textColor)
	{
		if (string.IsNullOrWhiteSpace(textColor))
		{
			return "FFE36464";
		}
		string text = textColor.Trim().TrimStart('#');
		if (text.Length == 6 && IsHex(text))
		{
			return "FF" + text.ToUpperInvariant();
		}
		if (text.Length == 8 && IsHex(text))
		{
			return text.ToUpperInvariant();
		}
		return "FFE36464";
	}

	internal static string NormalizeBgRgb(string? bgColor)
	{
		if (string.IsNullOrWhiteSpace(bgColor))
		{
			return "000000";
		}
		string s = bgColor.Trim().TrimStart('#');
		if (s.Length == 6 && IsHex(s))
		{
			return s.ToUpperInvariant();
		}
		return "000000";
	}

	internal static string FontFaceForKey(string? fontFamily)
	{
		return (fontFamily ?? "default").Trim().ToLowerInvariant() switch
		{
			"mono" => "Consolas", 
			"yahei" => "Microsoft YaHei UI", 
			"hei" => "SimHei", 
			"rounded" => "YouYuan", 
			_ => "Unispace", 
		};
	}

	private static bool IsHex(string value)
	{
		foreach (char c in value)
		{
			if ((c < '0' || c > '9') && (c < 'a' || c > 'f') && (c < 'A' || c > 'F'))
			{
				return false;
			}
		}
		return true;
	}

	private void Flush()
	{
		int pendingAlpha;
		int pendingFontHeight;
		int pendingTextAlpha;
		string pendingColor;
		string pendingFace;
		lock (_gate)
		{
			pendingAlpha = _pendingAlpha;
			pendingFontHeight = _pendingFontHeight;
			pendingTextAlpha = _pendingTextAlpha;
			pendingColor = _pendingColor;
			pendingFace = _pendingFace;
			if (pendingAlpha < 0)
			{
				return;
			}
		}
		bool ownOsdEnabled;
		bool pendingTextShadow;
		string pendingBgColor;
		lock (_gate)
		{
			ownOsdEnabled = _ownOsdEnabled;
			pendingTextShadow = _pendingTextShadow;
			pendingBgColor = _pendingBgColor;
		}
		string text = pendingAlpha + "|" + pendingFontHeight + "|" + pendingTextAlpha + "|" + pendingFace + "|" + pendingColor + "|" + pendingBgColor + "|" + (ownOsdEnabled ? "1" : "0") + "|" + (pendingTextShadow ? "1" : "0");
		lock (_gate)
		{
			if (string.Equals(text, _lastAppliedKey, StringComparison.Ordinal))
			{
				return;
			}
		}
		try
		{
			string? text2 = _rtss.FindRtssExecutablePath();
			if (string.IsNullOrWhiteSpace(text2))
			{
				_log("RTSS-OSD skip: 找不到 RTSS.exe");
				return;
			}
			string text3 = Path.Combine(Path.GetDirectoryName(text2) ?? throw new IOException("Missing path component."), "Profiles");
			if (!Directory.Exists(text3))
			{
				_log("RTSS-OSD skip: 找不到 " + text3);
				return;
			}
			string detail;
			bool flag = WriteProfiles(text3, pendingAlpha, pendingFontHeight, pendingColor, pendingTextAlpha, pendingFace, ownOsdEnabled, out detail, pendingTextShadow, pendingBgColor, this);
			int num = RtssProcessCount();
			lock (_gate) { _lastAppliedKey=text; }
            if (flag)
			{
				_log("RTSS-OSD wrote " + detail);
			}
			else
			{
				_log("RTSS-OSD noop (" + detail + ")");
            }
            if(num<=0 && _ownOsdEnabled && _allowAutoLaunch && !_disposed) StartRtssQuiet(text2);
        }
        catch (Exception ex)
		{
			_log("RTSS-OSD FAILED " + ex.GetType().Name + ": " + ex.Message);
		}
	}

	internal static bool WriteProfiles(string profilesDir, int alpha, int fontHeight, string textColor, int textAlpha, string face, bool osdEnabled, out string detail, bool textShadow = false, string? bgColorRgb = null, RtssConfigSync? journalOwner = null)
	{
		string bgColor = alpha.ToString("X2", CultureInfo.InvariantCulture) + NormalizeBgRgb(bgColorRgb);
		string text2;
		if (textColor.Length < 6)
		{
			string text = "FFE36464";
			text2 = text.Substring(2, text.Length - 2);
		}
		else
		{
			int length = textColor.Length;
			int num = length - 6;
			text2 = textColor.Substring(num, length - num);
		}
		string text3 = text2;
		string text4 = textAlpha.ToString("X2", CultureInfo.InvariantCulture) + text3;
		int num2 = 0;
		if (osdEnabled)
		{
			if (EnsureFrameGenHostExcludedProfile(profilesDir))
			{
				num2++;
			}
			string globalPath = Path.Combine(profilesDir, "Global");
			if (PatchOwnedGlobalAppearanceOnly(globalPath, bgColor, text4, fontHeight, face, textShadow, journalOwner))
			{
				num2++;
			}
		}
		// Never touch third-party game *.cfg, ProfileTemplates\Global, EnableOSD or [Hooking] detection/delay keys.
		detail = "alpha=" + alpha + " fill=" + ((alpha > 0) ? 1 : 0) + " height=" + fontHeight + " base=" + text4 + " face=" + face + " files=" + num2;
		return num2 > 0;
	}

	private static bool PatchOwnedGlobalAppearanceOnly(string globalPath, string bgColor, string baseColor, int fontHeight, string face, bool textShadow, RtssConfigSync? journalOwner)
	{
		bool existed = File.Exists(globalPath);
		string text = (existed ? Encoding.Latin1.GetString(File.ReadAllBytes(globalPath)) : string.Empty);
		List<string> lines = ((text.Length == 0) ? new List<string>() : new List<string>(text.Split("\r\n")));
		bool enableFill = !bgColor.StartsWith("00", StringComparison.OrdinalIgnoreCase);
		var osdPairs = new (string Key, string Value)[]
		{
			("EnableFill", enableFill ? "1" : "0"),
			("FillColor", bgColor),
			("EnableBgnd", textShadow ? "1" : "0"),
			("BgndColor", textShadow ? "C8000000" : "00000000"),
			("BaseColor", baseColor)
		};
		var fontPairs = new (string Key, string Value)[]
		{
			("Height", fontHeight.ToString(CultureInfo.InvariantCulture)),
			("Face", face)
		};
		if (journalOwner != null)
		{
			lock (journalOwner._gate)
			{
				journalOwner._journalGlobalPath = globalPath;
				RecordOriginalFieldsIfUnrecorded(journalOwner._ownedGlobalFields, lines, "[OSD]", osdPairs);
				RecordOriginalFieldsIfUnrecorded(journalOwner._ownedGlobalFields, lines, "[Font]", fontPairs);
			}
		}
		bool changed = PatchSection(lines, "[OSD]", osdPairs, createIfMissing: true)
			| PatchSection(lines, "[Font]", fontPairs, createIfMissing: true);
		if (!changed)
		{
			return false;
		}
		Commit(globalPath, existed, lines);
		return true;
	}

	private static void RecordOriginalFieldsIfUnrecorded(Dictionary<string, (string? OriginalValue, string AppliedValue)> journal, List<string> lines, string section, (string Key, string Value)[] pairs)
	{
		foreach (var (key, value) in pairs)
		{
			string id = section + "|" + key;
			if (!journal.TryGetValue(id, out var existing))
			{
				string? orig = TryReadKeyInSection(lines, section, key);
				journal[id] = (orig, value);
			}
			else
			{
				journal[id] = (existing.OriginalValue, value);
			}
		}
	}

	private static string? TryReadKeyInSection(List<string> lines, string header, string key)
	{
		int num = lines.FindIndex((string l) => l.Trim().Equals(header, StringComparison.OrdinalIgnoreCase));
		if (num < 0) return null;
		for (int i = num + 1; i < lines.Count; i++)
		{
			string t = lines[i].Trim();
			if (t.Length > 1 && t[0] == '[' && t[t.Length - 1] == ']') break;
			int eq = lines[i].IndexOf('=');
			if (eq > 0 && MemoryExtensions.Equals(lines[i].AsSpan(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
			{
				return lines[i].Substring(eq + 1).Trim();
			}
		}
		return null;
	}

	private static bool RemoveKeyInSection(List<string> lines, string header, string key)
	{
		int num = lines.FindIndex((string l) => l.Trim().Equals(header, StringComparison.OrdinalIgnoreCase));
		if (num < 0) return false;
		for (int i = num + 1; i < lines.Count; i++)
		{
			string t = lines[i].Trim();
			if (t.Length > 1 && t[0] == '[' && t[t.Length - 1] == ']') break;
			int eq = lines[i].IndexOf('=');
			if (eq > 0 && MemoryExtensions.Equals(lines[i].AsSpan(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
			{
				lines.RemoveAt(i);
				return true;
			}
		}
		return false;
	}

	internal bool RestoreOwnedGlobalFields()
	{
		string? globalPath;
		List<KeyValuePair<string, (string? OriginalValue, string AppliedValue)>> snapshot;
		lock (_gate)
		{
			globalPath = _journalGlobalPath;
			if (string.IsNullOrWhiteSpace(globalPath) || _ownedGlobalFields.Count == 0)
			{
				return false;
			}
			snapshot = _ownedGlobalFields.ToList();
			_ownedGlobalFields.Clear();
			_lastAppliedKey = string.Empty;
		}
		try
		{
			if (!File.Exists(globalPath)) return false;
			string text = Encoding.Latin1.GetString(File.ReadAllBytes(globalPath));
			List<string> lines = new List<string>(text.Split("\r\n"));
			bool changed = false;
			foreach (var kv in snapshot)
			{
				int sep = kv.Key.IndexOf('|');
				if (sep <= 0) continue;
				string section = kv.Key.Substring(0, sep);
				string key = kv.Key.Substring(sep + 1);
				string? current = TryReadKeyInSection(lines, section, key);
				// Only restore if the field still holds our applied value (never overwrite user edits).
				if (!string.Equals(current, kv.Value.AppliedValue, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				if (kv.Value.OriginalValue == null)
				{
					changed |= RemoveKeyInSection(lines, section, key);
				}
				else
				{
					changed |= PatchSection(lines, section, new (string, string)[] { (key, kv.Value.OriginalValue) }, createIfMissing: false);
				}
			}
			if (changed)
			{
				File.WriteAllBytes(globalPath, Encoding.Latin1.GetBytes(string.Join("\r\n", lines)));
			}
			return changed;
		}
		catch
		{
			return false;
		}
	}

	private static bool EnsureFrameGenHostExcludedProfile(string profilesDir)
	{
		string path = Path.Combine(profilesDir, "MaxTool.FrameGenHost.exe.cfg");
		if (File.Exists(path) && string.Equals(Encoding.Latin1.GetString(File.ReadAllBytes(path)), "[Hooking]\r\nEnableHooking=0\r\nDetectionLevel=0\r\nAppDetectionLevel=0\r\n\r\n[OSD]\r\nEnableOSD=0\r\n", StringComparison.Ordinal))
		{
			return false;
		}
		File.WriteAllBytes(path, Encoding.Latin1.GetBytes("[Hooking]\r\nEnableHooking=0\r\nDetectionLevel=0\r\nAppDetectionLevel=0\r\n\r\n[OSD]\r\nEnableOSD=0\r\n"));
		return true;
	}

	private static bool PatchProfileFile(string path, string bgColor, string baseColor, int fontHeight, string face, bool osdEnabled, bool createIfMissing, bool textShadow = false)
	{
		bool flag = File.Exists(path);
		string text = (flag ? Encoding.Latin1.GetString(File.ReadAllBytes(path)) : string.Empty);
		List<string> lines = ((text.Length == 0) ? new List<string>() : new List<string>(text.Split("\r\n")));
		bool flag2 = !bgColor.StartsWith("00", StringComparison.OrdinalIgnoreCase);
		bool num = PatchSection(lines, "[OSD]", new(string, string)[6]
		{
			("EnableOSD", osdEnabled ? "1" : "0"),
			("EnableFill", flag2 ? "1" : "0"),
			("FillColor", bgColor),
			("EnableBgnd", textShadow ? "1" : "0"),
			("BgndColor", textShadow ? "C8000000" : "00000000"),
			("BaseColor", baseColor)
		}, createIfMissing);
		List<(string, string)> list = new List<(string, string)> { ("Height", fontHeight.ToString(CultureInfo.InvariantCulture)) };
		list.Add(("Face", face));
		if (!(num | PatchSection(lines, "[Font]", list.ToArray(), createIfMissing) | PatchSection(lines, "[Hooking]", new(string, string)[2]
		{
			("AppDetectionLevel", 2.ToString(CultureInfo.InvariantCulture)),
			("InjectionDelay", "0")
		}, createIfMissing)))
		{
			return false;
		}
		Commit(path, flag, lines);
		return true;
	}

	private static bool PatchSection(List<string> lines, string header, (string Key, string Value)[] pairs, bool createIfMissing)
	{
		string header2 = header;
		int num = lines.FindIndex((string l) => l.Trim().Equals(header2, StringComparison.OrdinalIgnoreCase));
		bool flag = false;
		(string, string)[] array;
		if (num < 0)
		{
			if (!createIfMissing)
			{
				return false;
			}
			while (lines.Count > 0 && lines[lines.Count - 1].Length == 0)
			{
				lines.RemoveAt(lines.Count - 1);
			}
			lines.Add(header2);
			array = pairs;
			for (int i = 0; i < array.Length; i++)
			{
				var (text, text2) = array[i];
				lines.Add(text + "=" + text2);
			}
			lines.Add(string.Empty);
			return true;
		}
		int end = lines.Count;
		for (int j = num + 1; j < lines.Count; j++)
		{
			string text3 = lines[j].Trim();
			if (text3.Length > 1 && text3[0] == '[' && text3[text3.Length - 1] == ']')
			{
				end = j;
				break;
			}
		}
		array = pairs;
		for (int k = 0; k < array.Length; k++)
		{
			(string, string) tuple2 = array[k];
			string item = tuple2.Item1;
			string item2 = tuple2.Item2;
			flag |= SetKeyInSection(lines, num + 1, ref end, item, item2);
		}
		return flag;
	}

	private static bool SetKeyInSection(List<string> lines, int start, ref int end, string key, string value)
	{
		for (int i = start; i < end && i < lines.Count; i++)
		{
			string text = lines[i];
			int num = text.IndexOf('=');
			if (num > 0 && MemoryExtensions.Equals(text.AsSpan(0, num).Trim(), key, StringComparison.OrdinalIgnoreCase))
			{
				string text2 = text;
				int num2 = num + 1;
				if (string.Equals(text2.Substring(num2, text2.Length - num2).Trim(), value, StringComparison.OrdinalIgnoreCase))
				{
					return false;
				}
				lines[i] = key + "=" + value;
				return true;
			}
		}
		lines.Insert(end, key + "=" + value);
		end++;
		return true;
	}

	private static void Commit(string path, bool existed, List<string> lines)
	{
		if (existed)
		{
			string text = path + ".bak-maxtool";
			if (!File.Exists(text))
			{
				File.Copy(path, text, overwrite: false);
			}
		}
		File.WriteAllBytes(path, Encoding.Latin1.GetBytes(string.Join("\r\n", lines)));
	}

	private static int RtssProcessCount()
	{
		try
		{
			return Process.GetProcessesByName("RTSS").Length;
		}
		catch
		{
			return 0;
		}
	}

	private bool StartRtssQuiet(string exe)
	{

		for (int i = 0; i < 2; i++)
		{
			_log("RTSS-OSD start attempt " + (i + 1) + " before=" + RtssProcessCount());
			try
			{
				RtssWindowHider.StartQuiet(exe);
			}
			catch (Exception ex)
			{
				_log("RTSS-OSD start failed: " + ex.Message);
				return false;
			}
			for (int j = 0; j < 16; j++)
			{
				Thread.Sleep(250);
				if (RtssProcessCount() > 0)
				{
					break;
				}
			}
			int num = RtssProcessCount();
			_log("RTSS-OSD after start count=" + num);
			if (num <= 0)
			{
				Thread.Sleep(2000);
				continue;
			}
			Thread.Sleep(1200);
			int num2 = RtssProcessCount();
			_log("RTSS-OSD alive after 1.2s=" + num2);
			if (num2 > 0)
			{
				_log("RTSS-OSD 已拉起 RTSS (pid=" + string.Join(",", from p in Process.GetProcessesByName("RTSS")
					select p.Id) + ")");
				return true;
			}
		}
		return false;
	}

	public void EnsureDetectionLevel()
    {
        // Read only: changing the shared detection level would affect unrelated games.
        if (!_disposed) _ = _rtss.GetRuntimeDetectionLevel();
    }

    public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			_timer.Dispose();
			try { _rtss.ClearOsd(); } catch { }
			RestoreOwnedGlobalFields();
		}
	}
}
