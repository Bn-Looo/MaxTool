using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MaxTool.App.Native;

internal sealed class WindowsOptimizeStore
{
	private sealed record Document(string Schema, string Account, PreferenceReceipt[] Items);

	[CompilerGenerated]
	private string _003CappRoot_003EP;

	[CompilerGenerated]
	private string _003ClocalRoot_003EP;

	[CompilerGenerated]
	private bool _003Cmachine_003EP;

	[CompilerGenerated]
	private Action<string, bool>? _003CprotectRoot_003EP;

	internal const string Format = "MaxTool.WindowsPreferences/1";

	private const string BookFormat = "MaxTool.WindowsReceipts/1";

	private const int Limit = 131072;

	private static readonly JsonSerializerOptions Strict = new JsonSerializerOptions
	{
		MaxDepth = 12,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
	};

	private string Folder
	{
		get
		{
			if (!_003Cmachine_003EP)
			{
				return Path.Combine(_003ClocalRoot_003EP, "WindowsPreferences");
			}
			return _003ClocalRoot_003EP;
		}
	}

	private string BookFile => Path.Combine(Folder, "receipts.json");

	private string CurrentFile => Path.Combine(Folder, "current.json");

	private string PowerAuditFile => Path.Combine(Folder, "power-pair-last.json");

	private string RecommendedFile => Path.Combine(_003CappRoot_003EP, "WebUI", "recommended-preset.json");

	public WindowsOptimizeStore(string appRoot, string localRoot, bool machine = false, Action<string, bool>? protectRoot = null)
	{
		_003CappRoot_003EP = appRoot;
		_003ClocalRoot_003EP = localRoot;
		_003Cmachine_003EP = machine;
		_003CprotectRoot_003EP = protectRoot;
	}

	private static string Digest(byte[] bytes)
	{
		return Convert.ToHexString(SHA256.HashData(bytes));
	}

	private static bool Exists(string path)
	{
		try
		{
			if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
			{
				throw new InvalidDataException();
			}
			return true;
		}
		catch (FileNotFoundException)
		{
			return false;
		}
		catch (DirectoryNotFoundException)
		{
			return false;
		}
	}

	private void CheckRoot(bool create = false)
	{
		if (!Path.IsPathFullyQualified(_003ClocalRoot_003EP))
		{
			throw new InvalidDataException();
		}
		if (_003Cmachine_003EP)
		{
			(_003CprotectRoot_003EP ?? throw new InvalidDataException())(_003ClocalRoot_003EP, create);
		}
		Exists(_003ClocalRoot_003EP);
		Exists(Folder);
	}

	internal IDisposable Acquire()
	{
		CheckRoot(create: true);
		Directory.CreateDirectory(Folder);
		CheckRoot();
		string path = Path.Combine(Folder, "write.lock");
		Exists(path);
		return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
	}

	private static byte[]? Load(string path, int limit = 131072)
	{
		if (!Exists(path))
		{
			return null;
		}
		using FileStream fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
		if (fileStream.Length < 2 || fileStream.Length > limit)
		{
			throw new InvalidDataException();
		}
		byte[] array = new byte[(int)fileStream.Length];
		fileStream.ReadExactly(array);
		return array;
	}

	private static void Unique(JsonElement value)
	{
		if (value.ValueKind == JsonValueKind.Object)
		{
			HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			{
				foreach (JsonProperty item in value.EnumerateObject())
				{
					if (!hashSet.Add(item.Name))
					{
						throw new InvalidDataException();
					}
					Unique(item.Value);
				}
				return;
			}
		}
		if (value.ValueKind != JsonValueKind.Array)
		{
			return;
		}
		foreach (JsonElement item2 in value.EnumerateArray())
		{
			Unique(item2);
		}
	}

	private static JsonDocument Parse(byte[] raw)
	{
		JsonDocument jsonDocument = JsonDocument.Parse(raw, new JsonDocumentOptions
		{
			MaxDepth = 12
		});
		try
		{
			if (jsonDocument.RootElement.ValueKind != JsonValueKind.Object)
			{
				throw new InvalidDataException();
			}
			Unique(jsonDocument.RootElement);
			return jsonDocument;
		}
		catch
		{
			jsonDocument.Dispose();
			throw;
		}
	}

	internal PreferenceBook Read(string account)
	{
		CheckRoot();
		byte[]? array = Load(BookFile);
		Dictionary<string, PreferenceReceipt> dictionary = new Dictionary<string, PreferenceReceipt>(StringComparer.Ordinal);
		if (array == null)
		{
			return new PreferenceBook(account, dictionary, null);
		}
		return DecodeBook(account, array, allowLegacyNoOp: true);
	}

	private PreferenceBook DecodeBook(string account, byte[] array, bool allowLegacyNoOp)
	{
		// Legacy interrupted/no-op receipts never authorize a write. They may only be
		// explicitly cleared when the actual value is the prior value, via Preview/Commit.
		var dictionary = new Dictionary<string, PreferenceReceipt>(StringComparer.Ordinal);
		using JsonDocument jsonDocument = Parse(array);
		Document? document = jsonDocument.RootElement.Deserialize<Document>(Strict);
		if (document?.Schema != "MaxTool.WindowsReceipts/1" || document.Items == null || document.Items.Length > WindowsOptimizeCatalog.Rows.Length)
		{
			throw new InvalidDataException();
		}
		if (document.Account != account && (!_003Cmachine_003EP || document.Items.Length != 0))
		{
			throw new UnauthorizedAccessException("Outstanding machine receipts belong to a different Windows account.");
		}
		PreferenceReceipt[] items = document.Items;
		foreach (PreferenceReceipt preferenceReceipt in items)
		{
			if (preferenceReceipt == null || string.IsNullOrEmpty(preferenceReceipt.Id) || !WindowsOptimizeCatalog.ById.TryGetValue(preferenceReceipt.Id, out WindowsOptimizeCatalog.Setting? value) || value == null || value.Machine != _003Cmachine_003EP || !value.Accepts(preferenceReceipt.Prior, original: true) || !value.Accepts(preferenceReceipt.Target) || preferenceReceipt.Stamp == Guid.Empty ||
				(preferenceReceipt.PairTopologyBound.HasValue && (preferenceReceipt.PairTopologyBound != true || !WindowsOptimizeUserAppearance.IsPairSetting(value))) ||
				(preferenceReceipt.Prior == preferenceReceipt.Target && (preferenceReceipt.Verified || !allowLegacyNoOp)) || !value.SameScope(preferenceReceipt.Prior, preferenceReceipt.Target) || !dictionary.TryAdd(preferenceReceipt.Id, preferenceReceipt))
			{
				throw new InvalidDataException();
			}
		}
		return new PreferenceBook(account, dictionary, Digest(array));
	}

	internal void Save(PreferenceBook book)
	{
		CheckRoot();
		string account = book.Account;
		Dictionary<string, PreferenceReceipt>.ValueCollection values = book.Claims.Values;
		int num = 0;
		PreferenceReceipt[] array = new PreferenceReceipt[values.Count];
		foreach (PreferenceReceipt item in values)
		{
			array[num] = item;
			num++;
		}
		byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Document("MaxTool.WindowsReceipts/1", account, array), Strict);
		bool hasLegacy = array.Any(item => item.Prior == item.Target);
		if (hasLegacy)
		{
			// Never create/rewrite an equal receipt. Retain an unrelated existing orphan
			// byte-for-value while another preference is changed; let the UI preview its cleanup.
			var prior = Read(account);
			foreach (var item in array.Where(item => item.Prior == item.Target))
				if (!prior.Claims.TryGetValue(item.Id, out var recorded) || recorded != item)
					throw new InvalidDataException("不能创建无有效差异的还原记录。");
		}
		_ = DecodeBook(account, bytes, allowLegacyNoOp: hasLegacy);
		SaveAtomic(BookFile, bytes, book.Digest);
		book.Digest = Digest(bytes);
	}

	internal void SavePowerPairAudit(object details)
	{
		CheckRoot();
		byte[]? array = Load(PowerAuditFile);
		if (array != null)
		{
			using JsonDocument jsonDocument = Parse(array);
			if (!jsonDocument.RootElement.TryGetProperty("schema", out var value) || value.GetString() != "MaxTool.PowerPairAudit/1")
			{
				throw new InvalidDataException();
			}
		}
		byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
		{
			schema = "MaxTool.PowerPairAudit/1",
			details = details
		}, Strict);
		SaveAtomic(PowerAuditFile, bytes, (array == null) ? null : Digest(array));
	}

	internal PreferenceLegacy Legacy()
	{
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		List<string> list = new List<string>();
		try
		{
			byte[]? array = Load(Path.Combine(_003CappRoot_003EP, "data", "optimize-backup.json"), 4194304);
			if (array != null)
			{
				using JsonDocument jsonDocument = Parse(array);
				int i = 0;
				using (JsonElement.ObjectEnumerator objectEnumerator = jsonDocument.RootElement.EnumerateObject().GetEnumerator())
				{
					JsonElement value = default(JsonElement);
					for (; objectEnumerator.MoveNext(); i++)
					{
						JsonProperty current = objectEnumerator.Current;
						JsonElement value2;
						bool flag = current.Value.ValueKind != JsonValueKind.Object || !current.Value.TryGetProperty("Kind", out value2) || string.IsNullOrEmpty(value2.GetString()) || !current.Value.TryGetProperty("Exists", out value);
						if (!flag)
						{
							flag = (int)(value.ValueKind - 5) > 1;
						}
						if (flag)
						{
							throw new InvalidDataException();
						}
						string[] array2 = current.Name.Split('|');
						switch (array2[0].ToLowerInvariant())
						{
						case "powerplan":
							if (array2.Length == 2)
							{
								hashSet.Add("native.power.active-plan");
								continue;
							}
							break;
						case "powercfg":
							if (array2.Length == 3)
							{
								if (!Guid.TryParse(array2[1], out var group) || !Guid.TryParse(array2[2], out var setting))
								{
									throw new InvalidDataException();
								}
								hashSet.UnionWith(from r in WindowsOptimizeCatalog.Rows.Where(delegate(WindowsOptimizeCatalog.Setting r)
									{
										WindowsOptimizePower.Rule? power = r.Power;
										return (object?)power != null && power.Group == @group && power.Setting == setting;
									})
									select r.Id);
								continue;
							}
							break;
						case "task":
							if (array2.Length == 2)
							{
								if (WindowsOptimizeScheduledTasks.GuardLegacy(array2[1], out string id4))
								{
									hashSet.Add(id4);
								}
								continue;
							}
							break;
						case "reg":
						{
							if (array2.Length < 3)
							{
								break;
							}
							if (array2[1].Contains("\\Control Panel\\", StringComparison.OrdinalIgnoreCase))
							{
								GuardAlias(array2[1], array2[^1], hashSet);
							}
							if (WindowsOptimizeUserAppearance.GuardLegacy(array2[1], array2[^1], out string id))
							{
								hashSet.Add(id);
							}
							if (WindowsOptimizeMachineProfile.GuardLegacy(array2[1], array2[^1], out string id2))
							{
								hashSet.Add(id2);
							}
							if (WindowsOptimizeGameTuning.GuardLegacy(array2[1], array2[^1], out string id3))
							{
								hashSet.Add(id3);
							}
							if (array2[1].EndsWith("\\Explorer\\StuckRects3", StringComparison.OrdinalIgnoreCase) && array2[^1].Equals("Settings", StringComparison.OrdinalIgnoreCase))
							{
								hashSet.Add("taskbar.auto-hide");
							}
							if (array2[1].EndsWith("\\Explorer\\Advanced", StringComparison.OrdinalIgnoreCase))
							{
								string? text = array2[^1].ToUpperInvariant() switch
								{
									"FOLDERCONTENTSINFOTIP" => "explorer.folder-tip-details", 
									"SHOWTYPEOVERLAY" => "explorer.file-icon-on-thumbnail", 
									"ICONSONLY" => "explorer.folder-thumbnails", 
									"HIDEFILEEXT" => "explorer.show-file-ext", 
									"HIDDEN" => "explorer.show-hidden-items", 
									"SHOWSUPERHIDDEN" => "explorer.show-protected-items", 
									"SEPARATEPROCESS" => "explorer.open-folders-separately", 
									"SHOWINFOTIP" => "explorer.file-popups", 
									"SHOWSTATUSBAR" => "explorer.show-status-bar", 
									"AUTOCHECKSELECT" => "explorer.select-checkboxes", 
									"SHOWENCRYPTCOMPRESSEDCOLOR" => "explorer.color-compressed-files", 
									_ => null, 
								};
								if (text != null)
								{
									hashSet.Add(text);
								}
							}
							continue;
						}
						}
						throw new InvalidDataException();
					}
				}
				if (i != 0)
				{
					list.Add($"旧版还原记录 {i} 条，仅保留；需还原旧设置时请用原版本。");
				}
			}
		}
		catch
		{
			hashSet.UnionWith(WindowsOptimizeCatalog.ById.Keys);
			list.Add("旧版还原记录无法核对，系统设置仅供查看。");
		}
		try
		{
			byte[]? array3 = Load(Path.Combine(_003ClocalRoot_003EP, "presets", "current.json"), 4194304);
			if (array3 != null)
			{
				using JsonDocument jsonDocument2 = Parse(array3);
				int arrayLength = jsonDocument2.RootElement.GetProperty("items").GetArrayLength();
				list.Add($"旧版个人配置 {arrayLength} 项原样保留，不自动套用。");
			}
		}
		catch
		{
			list.Add("旧版个人配置无法识别，未改动原文件。");
		}
		return new PreferenceLegacy(hashSet, (list.Count == 0) ? null : string.Join(" ", list));
	}

	private static void GuardAlias(string path, string name, HashSet<string> held)
	{
		string? text;
		switch (name.ToLowerInvariant())
		{
		case "wheelscrolllines":
			text = "wheel.vertical";
			break;
		case "wheelscrollchars":
			text = "wheel.horizontal";
			break;
		case "keyboarddelay":
			text = "keys.repeat-delay";
			break;
		case "mousehovertime":
			text = "native.input.mouse-hover-default-ms";
			break;
		case "mousesensitivity":
			text = "mouse.pointer-speed";
			break;
		case "menushowdelay":
			text = "menu.open-delay";
			break;
		case "minanimate":
			text = "window.transition-min-restore";
			break;
		case "dragfullwindows":
			text = "window.drag-content";
			break;
		case "messageduration":
			text = "alerts.duration";
			break;
		case "fontsmoothing":
			text = "window.font-smoothing";
			break;
		case "windowarrangementactive":
			text = "window.snap";
			break;
		case "keyboardspeed":
			text = "keys.repeat-speed";
			break;
		case "mousespeed":
		case "mousethreshold1":
		case "mousethreshold2":
			text = "mouse.acceleration";
			break;
		case "sshortdate":
			text = "locale.short-date";
			break;
		case "ifirstdayofweek":
			text = "locale.week-start";
			break;
		case "imeasure":
			text = "locale.measurement";
			break;
		case "sdecimal":
		case "sthousand":
			text = "locale.decimal-separator";
			break;
		case "smondecimalsep":
		case "smonthousandsep":
			text = "locale.currency-separator";
			break;
		case "slist":
			text = "locale.list-separator";
			break;
		case "tilewallpaper":
		case "wallpaperstyle":
			text = "desktop.wallpaper-fit";
			break;
		case "interval":
			if (path.EndsWith("\\Desktop Slideshow", StringComparison.OrdinalIgnoreCase))
			{
				text = "desktop.slideshow-interval";
				break;
			}
			goto default;
		case "shuffle":
			if (path.EndsWith("\\Desktop Slideshow", StringComparison.OrdinalIgnoreCase))
			{
				text = "desktop.slideshow-shuffle";
				break;
			}
			goto default;
		case "flags":
			if (path.EndsWith("\\Accessibility\\StickyKeys", StringComparison.OrdinalIgnoreCase))
			{
				text = "keys.sticky-shortcut";
				break;
			}
			if (path.EndsWith("\\Accessibility\\Keyboard Response", StringComparison.OrdinalIgnoreCase))
			{
				text = "keys.filter-shortcut";
				break;
			}
			if (path.EndsWith("\\Accessibility\\ToggleKeys", StringComparison.OrdinalIgnoreCase))
			{
				text = "keys.toggle-shortcut";
				break;
			}
			if (path.EndsWith("\\Accessibility\\MouseKeys", StringComparison.OrdinalIgnoreCase))
			{
				text = "keys.mouse-shortcut";
				break;
			}
			goto default;
		default:
			text = null;
			break;
		}
		string? text2 = text;
		if (text2 != null)
		{
			held.Add(text2);
		}
		if (name.Equals("UserPreferencesMask", StringComparison.OrdinalIgnoreCase))
		{
			held.UnionWith(from r in WindowsOptimizeCatalog.Rows
				where r.Kind == WindowsOptimizeCatalog.Argument.Pv
				select r.Id);
		}
	}

	internal PreferenceSet? Preset(string id)
	{
		CheckRoot();
		string path;
		if (!(id == "current"))
		{
			if (!(id == "recommended"))
			{
				throw new InvalidDataException();
			}
			path = RecommendedFile;
		}
		else
		{
			path = CurrentFile;
		}
		byte[]? array = Load(path);
		if (array != null)
		{
			return ValidPreset(array);
		}
		return null;
	}

	private static PreferenceSet ValidPreset(byte[] bytes)
	{
		using JsonDocument jsonDocument = Parse(bytes);
		PreferenceSet? preferenceSet = jsonDocument.RootElement.Deserialize<PreferenceSet>(Strict);
		if (preferenceSet?.Schema != "MaxTool.WindowsPreferences/1" || preferenceSet.Items == null || preferenceSet.Items.Length == 0 || preferenceSet.Items.Length > WindowsOptimizeCatalog.Rows.Length)
		{
			throw new InvalidDataException();
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
		PreferenceValue[] items = preferenceSet.Items;
		foreach (PreferenceValue preferenceValue in items)
		{
			if (preferenceValue == null || string.IsNullOrEmpty(preferenceValue.Id) || !hashSet.Add(preferenceValue.Id) || !WindowsOptimizeCatalog.ById.TryGetValue(preferenceValue.Id, out WindowsOptimizeCatalog.Setting? value) || !value.Portable || !WindowsOptimizeCatalog.AcceptsPortableValue(value, preferenceValue.Value))
			{
				throw new InvalidDataException();
			}
		}
		return preferenceSet;
	}

	internal void StorePreset(PreferenceSet set)
	{
		CheckRoot();
		byte[]? array = Load(CurrentFile);
		if (array != null)
		{
			ValidPreset(array);
		}
		byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(set, Strict);
		ValidPreset(bytes);
		SaveAtomic(CurrentFile, bytes, (array == null) ? null : Digest(array));
	}

	internal string? CurrentStamp()
	{
		if (!Exists(CurrentFile))
		{
			return null;
		}
		return File.GetLastWriteTime(CurrentFile).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
	}

	private static string TransferPath(string path, bool export)
	{
		if (!Path.IsPathFullyQualified(path))
		{
			throw new InvalidDataException();
		}
		string fullPath = Path.GetFullPath(path);
		string text = Path.GetExtension(fullPath).ToLowerInvariant();
		if (fullPath.StartsWith("\\\\", StringComparison.Ordinal) || fullPath.AsSpan(2).Contains(':') || (text != ".mtcfg" && (export || text != ".json")))
		{
			throw new InvalidDataException();
		}
		return fullPath;
	}

	internal void Import(string path)
	{
		StorePreset(ValidPreset(Load(TransferPath(path, export: false)) ?? throw new InvalidDataException()));
	}

	internal void Export(string name, string path)
	{
		PreferenceSet value = Preset(name) ?? throw new InvalidDataException();
		string text = TransferPath(path, export: true);
		byte[]? array = Load(text);
		if (array != null)
		{
			ValidPreset(array);
		}
		SaveAtomic(text, JsonSerializer.SerializeToUtf8Bytes(value, Strict), (array == null) ? null : Digest(array));
	}

	private static void SaveAtomic(string target, byte[] bytes, string? expected)
	{
		string text = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
		bool flag = false;
		try
		{
			using (FileStream fileStream = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
			{
				flag = true;
				fileStream.Write(bytes);
				fileStream.Flush(flushToDisk: true);
			}
			if (expected == null)
			{
				File.Move(text, target);
			}
			else
			{
				if (Digest(Load(target) ?? throw new InvalidDataException()) != expected)
				{
					throw new InvalidDataException();
				}
				File.Replace(text, target, null);
			}
			flag = false;
			if (!bytes.AsSpan().SequenceEqual(Load(target)))
			{
				throw new IOException();
			}
		}
		finally
		{
			if (flag)
			{
				try
				{
					File.Delete(text);
				}
				catch (IOException)
				{
				}
			}
		}
	}
}
