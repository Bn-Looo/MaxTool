using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using MaxTool.App.Native;
using MaxTool.Core.Models;
using MaxTool.Core.Services;
using Microsoft.Win32;

namespace MaxTool.App;

public partial class OverlayHudWindow : Window
{
	private struct RECTI
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private struct MONITORINFOI
	{
		public int cbSize;

		public RECTI rcMonitor;

		public RECTI rcWork;

		public uint dwFlags;
	}

	private readonly struct CustomCell
	{
		public string Label { get; }

		public string Prefix { get; }

		public string Value { get; }

		public string ItemId { get; }

		public CustomCell(string label, string prefix, string value, string itemId = "")
		{
			Label = label;
			Prefix = prefix;
			Value = value;
			ItemId = itemId;
		}

		public string ToInline()
		{
			if (Value.Length == 0)
			{
				return Label;
			}
			if (string.IsNullOrEmpty(Label))
			{
				return string.IsNullOrEmpty(Prefix) ? Value : (Prefix + Value);
			}
			if (!string.IsNullOrEmpty(Prefix))
			{
				return Label + " " + Prefix + Value;
			}
			return Label + " " + Value;
		}
	}

	private int _level;

	private volatile bool _closingOrClosed;

	private int _lastSizedLevel = -1;

	private int _lastCustomLines = -1;

	private string? _lastGridSignature;

	private string? _lastInlineSignature;

	private string _colorMode = "single";

	private Dictionary<string, string> _itemColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	private Dictionary<string, string> _itemLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

	public void ApplyItemLabels(IReadOnlyDictionary<string, string>? labels)
	{
		var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (labels != null)
		{
			foreach (KeyValuePair<string, string> kv in labels)
			{
				if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value == null || kv.Value.Length == 0)
				{
					continue;
				}
				if (string.IsNullOrWhiteSpace(kv.Value))
				{
					// 纯空格视为隐藏名称（仅保留数值）
					next[kv.Key.Trim()] = string.Empty;
				}
				else
				{
					string val = kv.Value.Trim();
					if (val.Length > 12) val = val.Substring(0, 12);
					next[kv.Key.Trim()] = val;
				}
			}
		}
		bool changed = next.Count != _itemLabels.Count;
		if (!changed)
		{
			foreach (var kv in next)
			{
				if (!_itemLabels.TryGetValue(kv.Key, out string? oldVal) || !string.Equals(oldVal, kv.Value, StringComparison.Ordinal))
				{
					changed = true;
					break;
				}
			}
		}
		_itemLabels = next;
		if (changed)
		{
			_lastGridSignature = null;
			_lastInlineSignature = null;
		}
	}

	private string ResolveItemLabel(string itemId, string fallback)
	{
		if (!string.IsNullOrWhiteSpace(itemId) && _itemLabels.TryGetValue(itemId, out string? custom))
		{
			return custom;
		}
		return fallback;
	}

	public static double ResolveDisplayFrameTimeMs(SystemControlState sys)
	{
		if (sys.HardwareService.HasFreshGameFps(Environment.TickCount64) && sys.FrameTimeMs > 0.0)
		{
			return sys.FrameTimeMs;
		}
		int fps = (sys.ScreenOutputFps > 0 && sys.ScreenOutputExpiresMs >= Environment.TickCount64)
			? sys.ScreenOutputFps
			: sys.CurrentFps;
		if (fps > 0)
		{
			return 1000.0 / fps;
		}
		return 0.0;
	}

	private readonly Dictionary<string, SolidColorBrush> _brushCache = new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);

	private static readonly SolidColorBrush SeparatorBrush = FreezeBrush("#94A3B8");

	private static readonly SolidColorBrush SoftSeparatorBrush = FreezeBrush("#46576B");

	private string _position = "top-center";

	private double _opacity = 0.86;

	private int _lastFps;

	private nint _renderWindow;

	private long _raiseUntil;

	private long _lastFpsExpiresMs = -1L;

	private long _screenOutputSequence;

	private string _customIds = "fps,cpu_usage,cpu_temp,gpu_usage,gpu_temp";

	private string _separator = "pipe";

	private const int ChartSampleMax = 64;

	private readonly List<int> _chartApu = new List<int>(64);

	private readonly List<int> _chartGpu = new List<int>(64);

	private string _fontFamilyKey = "default";

	private static readonly SolidColorBrush DefaultTextBrush = FreezeBrush("#F2F6FC");

	private SolidColorBrush _textBrush = DefaultTextBrush;

	private double _backgroundOpacity = 0.86;

	private Color? _customBgColor;

	private static readonly Color SoftCardColor = (Color)ColorConverter.ConvertFromString("#F2F6F9");

	private static readonly Color BaseCardColor = Color.FromRgb(11, 17, 27);

	private static readonly Color BaseBorderColor = Color.FromArgb(64, 77, 166, byte.MaxValue);

	private double _lastReposWidth = -1.0;

	private const int CustomGridMaxColumns = 3;

	private const double CustomGridCellGap = 16.0;

	private const double CustomGridLabelGap = 6.0;

	private bool CanPresent
	{
		get
		{
			if (!_closingOrClosed && !base.Dispatcher.HasShutdownStarted)
			{
				return !base.Dispatcher.HasShutdownFinished;
			}
			return false;
		}
	}

	internal bool EnglishLabels { get; set; }

	private string PowerLabel
	{
		get
		{
			if (!EnglishLabels)
			{
				return "实时功耗";
			}
			return "Live Power";
		}
	}

	private string FpsLabel
	{
		get
		{
			if (!EnglishLabels)
			{
				return "帧率";
			}
			return "FPS";
		}
	}

	private bool HasFreshNativeFps()
	{
		if (_lastFps > 0)
		{
			return Environment.TickCount64 <= _lastFpsExpiresMs;
		}
		return false;
	}

	private string FpsText()
	{
		if (!HasFreshNativeFps())
		{
			return " --";
		}
		return CenterNum(_lastFps, 3);
	}

	private string FpsSegment()
	{
		string lbl = ResolveItemLabel("fps", FpsLabel);
		return string.IsNullOrEmpty(lbl) ? FpsText() : (lbl + " " + FpsText());
	}

	public OverlayHudWindow()
	{
		InitializeComponent();
		base.SizeChanged += OnOverlaySizeChanged;
		SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
	}

	private void OnOverlaySizeChanged(object sender, SizeChangedEventArgs e)
	{
		RepositionWindow();
	}

	private void OnDisplaySettingsChanged(object? sender, EventArgs e)
	{
		_raiseUntil = Environment.TickCount64 + 2500;
		QueueRefit();
	}

	protected override void OnClosing(CancelEventArgs e)
	{
		_closingOrClosed = true;
		try
		{
			base.OnClosing(e);
		}
		finally
		{
			if (e.Cancel)
			{
				_closingOrClosed = false;
			}
		}
	}

	protected override void OnClosed(EventArgs e)
	{
		_closingOrClosed = true;
		base.SizeChanged -= OnOverlaySizeChanged;
		SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
		base.OnClosed(e);
	}

	protected override void OnSourceInitialized(EventArgs e)
	{
		base.OnSourceInitialized(e);
		ApplyClickThroughStyles();
		base.LayoutUpdated += delegate
		{
			if (RootCard != null && !(Math.Abs(RootCard.ActualWidth - _lastReposWidth) < 0.5))
			{
				_lastReposWidth = RootCard.ActualWidth;
				RepositionWindow();
			}
		};
	}

	public void ApplyClickThroughStyles()
	{
		if (!CanPresent)
		{
			return;
		}
		nint handle = new WindowInteropHelper(this).Handle;
		if (handle != 0)
		{
			int num = Win32Interop.NativeGetWindowLong(handle, -20);
			int num2 = num | 8 | 0x20 | 0x80000 | 0x80 | 0x8000000;
			if (num != num2)
			{
				Win32Interop.NativeSetWindowLong(handle, -20, num2);
			}
		}
	}

	public void HideTemporarilyForExternalRenderer()
	{
		if (CanPresent && base.IsVisible)
		{
			Hide();
		}
	}

	public void EnsureTopmostZOrder(bool forceReband = false)
	{
		if (CanPresent && _level > 0 && base.IsVisible)
		{
			nint handle = new WindowInteropHelper(this).Handle;
			if (handle != 0)
			{
				ApplyClickThroughStyles();
				Win32Interop.RaiseTopmostNoActivate(handle);
			}
		}
	}

	public void ApplySettings(int level, string position, double opacity)
	{
		if (!CanPresent)
		{
			return;
		}
		int num = Math.Clamp(level, 0, 5);
		string text = (string.IsNullOrWhiteSpace(position) ? "top-center" : position);
		bool flag = num != _level || !string.Equals(text, _position, StringComparison.OrdinalIgnoreCase);
		_level = num;
		_position = text;
		_opacity = Math.Clamp(opacity, 0.0, 1.0);
		ApplyTextOpacity(_opacity);
		ApplyEdgeDockStyle();
		if (_level <= 0)
		{
			if (base.IsVisible)
			{
				Hide();
			}
			return;
		}
		if (flag || _lastSizedLevel != _level)
		{
			ResetLatchedWidthForLevel(_level);
		}
		if (!base.IsVisible)
		{
			Show();
			ApplyClickThroughStyles();
		}
		RepositionWindow();
		EnsureTopmostZOrder();
	}

	private void ApplyEdgeDockStyle()
	{
		string position = (_position ?? "top-center").Trim().ToLowerInvariant();
		bool isBottom = position.StartsWith("bottom-", StringComparison.Ordinal);
		bool isLeft = position.EndsWith("-left", StringComparison.Ordinal);
		bool isRight = position.EndsWith("-right", StringComparison.Ordinal);
		RootCard.CornerRadius = isBottom
			? (isLeft ? new CornerRadius(0.0, 8.0, 0.0, 0.0) : (isRight ? new CornerRadius(8.0, 0.0, 0.0, 0.0) : new CornerRadius(8.0, 8.0, 0.0, 0.0)))
			: (isLeft ? new CornerRadius(0.0, 0.0, 8.0, 0.0) : (isRight ? new CornerRadius(0.0, 0.0, 0.0, 8.0) : new CornerRadius(0.0, 0.0, 8.0, 8.0)));
		RootCard.BorderThickness = isBottom
			? (isLeft ? new Thickness(0.0, 1.0, 1.0, 0.0) : (isRight ? new Thickness(1.0, 1.0, 0.0, 0.0) : new Thickness(1.0, 1.0, 1.0, 0.0)))
			: (isLeft ? new Thickness(0.0, 0.0, 1.0, 1.0) : (isRight ? new Thickness(1.0, 0.0, 0.0, 1.0) : new Thickness(1.0, 0.0, 1.0, 1.0)));
	}

	private void ResetLatchedWidthForLevel(int level)
	{
		_lastSizedLevel = level;
		RootCard.MinWidth = 0.0;
		RootCard.MinHeight = 0.0;
	}

	public void ApplySeparator(string? style)
	{
		string text = (style ?? "pipe").Trim().ToLowerInvariant();
		bool flag;
		switch (text)
		{
		case "pipe":
		case "slash":
		case "dot":
		case "dash":
		case "space":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		_separator = (flag ? text : "pipe");
	}

	public void ApplyFontFamily(string? key)
	{
		string text = (key ?? "default").Trim().ToLowerInvariant();
		string familyName = text switch
		{
			"mono" => "Consolas, Cascadia Code, Courier New", 
			"yahei" => "Microsoft YaHei UI, Segoe UI", 
			"hei" => "SimHei, Microsoft YaHei UI", 
			"rounded" => "YouYuan, Microsoft YaHei UI", 
			_ => "Cascadia Code, Consolas, Segoe UI, Microsoft YaHei UI", 
		};
		_fontFamilyKey = text;
		_lastGridSignature = null;
		try
		{
			FontFamily fontFamily = new FontFamily(familyName);
			if (CompactLineText != null)
			{
				CompactLineText.FontFamily = fontFamily;
			}
			if (RichPanel != null)
			{
				RichPanel.SetValue(TextElement.FontFamilyProperty, fontFamily);
			}
			if (ItemGridPanel != null)
			{
				ItemGridPanel.SetValue(TextElement.FontFamilyProperty, fontFamily);
			}
		}
		catch (ArgumentException)
		{
		}
	}

	private static SolidColorBrush FreezeBrush(string hex)
	{
		SolidColorBrush solidColorBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
		solidColorBrush.Freeze();
		return solidColorBrush;
	}

	public void ApplyTextColor(string? hex)
	{
		if (string.IsNullOrWhiteSpace(hex) || hex.Length != 7 || hex[0] != '#')
		{
			return;
		}
		try
		{
			_textBrush = FreezeBrush(hex);
		}
		catch (FormatException)
		{
			_textBrush = DefaultTextBrush;
		}
		CompactLineText.Foreground = _textBrush;
		_lastGridSignature = null;
		_lastInlineSignature = null;
		if (ItemGridPanel == null || !(_colorMode == "single"))
		{
			return;
		}
		foreach (TextBlock item in EnumerateTextBlocks(ItemGridPanel))
		{
			item.Foreground = _textBrush;
		}
	}

	public void ApplyColorScheme(string? mode, IReadOnlyDictionary<string, string>? itemColors)
	{
		string text = RtssOsdFormatter.NormalizeColorMode(mode);
		bool flag = !string.Equals(_colorMode, text, StringComparison.Ordinal);
		_colorMode = text;
		if (flag)
		{
			ApplyBackgroundOpacity(_backgroundOpacity);
		}
		Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		if (itemColors != null)
		{
			foreach (KeyValuePair<string, string> itemColor in itemColors)
			{
				if (!string.IsNullOrWhiteSpace(itemColor.Key) && !string.IsNullOrWhiteSpace(itemColor.Value) && itemColor.Value.Length == 7 && itemColor.Value[0] == '#')
				{
					string text2 = itemColor.Value.ToUpperInvariant();
					dictionary[itemColor.Key] = text2;
					if (!_itemColors.TryGetValue(itemColor.Key, out string? value) || value != text2)
					{
						flag = true;
					}
				}
			}
		}
		if (dictionary.Count != _itemColors.Count)
		{
			flag = true;
		}
		_itemColors = dictionary;
		if (flag)
		{
			_lastGridSignature = null;
			_lastInlineSignature = null;
		}
	}

	public void ApplyTextShadow(bool enabled)
	{
		if (LineHalo != null)
		{
			LineHalo.HaloEnabled = enabled;
		}
		if (GridHalo != null)
		{
			GridHalo.HaloEnabled = enabled;
		}
	}

	private SolidColorBrush ResolveItemBrush(string? itemId)
	{
		if (_colorMode == "single" || string.IsNullOrWhiteSpace(itemId))
		{
			return _textBrush;
		}
		string text = RtssOsdFormatter.ResolveItemColorHex(itemId, _colorMode, null, _itemColors);
		if (!_brushCache.TryGetValue(text, out SolidColorBrush? value))
		{
			try
			{
				value = FreezeBrush(text);
			}
			catch (FormatException)
			{
				value = _textBrush;
			}
			_brushCache[text] = value;
		}
		return value;
	}

	private void RenderColoredSegments(IReadOnlyList<(string ItemId, string Text)> segments, string separator)
	{
		StringBuilder stringBuilder = new StringBuilder(128);
		stringBuilder.Append(_colorMode).Append('#').Append(separator)
			.Append('#');
		for (int i = 0; i < segments.Count; i++)
		{
			if (i > 0)
			{
				stringBuilder.Append('|');
			}
			stringBuilder.Append(segments[i].ItemId).Append(':').Append(segments[i].Text);
			if (_colorMode != "single")
			{
				stringBuilder.Append('=').Append(RtssOsdFormatter.ResolveItemColorHex(segments[i].ItemId, _colorMode, null, _itemColors));
			}
		}
		string text = stringBuilder.ToString();
		if (text == _lastInlineSignature)
		{
			return;
		}
		_lastInlineSignature = text;
		CompactLineText.Inlines.Clear();
		SolidColorBrush foreground = ((_colorMode == "single") ? _textBrush : (RtssOsdFormatter.UsesLightBacking(_colorMode) ? SoftSeparatorBrush : SeparatorBrush));
		for (int j = 0; j < segments.Count; j++)
		{
			if (j > 0)
			{
				CompactLineText.Inlines.Add(new Run(separator)
				{
					Foreground = foreground
				});
			}
			CompactLineText.Inlines.Add(new Run(segments[j].Text)
			{
				Foreground = ResolveItemBrush(segments[j].ItemId)
			});
		}
	}

	public void ApplyTextScale(double scale)
	{
		double num = Math.Clamp(scale, 0.8, 1.8);
		if (!(Math.Abs(CompactLineText.FontSize - 12.0 * num) < 0.0001))
		{
			CompactLineText.FontSize = 12.0 * num;
			_lastGridSignature = null;
		}
	}

	public void SetCustomItemIds(string? csv)
	{
		_customIds = (csv ?? string.Empty).Trim();
	}

	private string[] CustomItemIdList()
	{
		return _customIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}

	private CustomCell FpsCell()
	{
		return new CustomCell(ResolveItemLabel("fps", FpsLabel), "", FpsText(), "fps");
	}

	private List<CustomCell> BuildCustomCells(SystemControlState sys, int shownTargetWatts)
	{
		List<CustomCell> list = new List<CustomCell>();
		double num = (double)sys.VramUsedMb / 1024.0;
		double num2 = ((sys.VramTotalMb > 0) ? ((double)sys.VramTotalMb / 1024.0) : 0.0);
		double num3 = ((sys.TotalRamGb > 0.0) ? (sys.UsedRamGb / sys.TotalRamGb * 100.0) : 0.0);
		string value = sys.CpuBoostMode switch
		{
			"off" => " 关", 
			"efficient" => "平衡", 
			"aggressive" => "满血", 
			_ => " -", 
		};
		string[] array = _customIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		for (int i = 0; i < array.Length; i++)
		{
			CustomCell? customCell = null;
			switch (array[i])
			{
			case "clock":
				customCell = new CustomCell("时间", "", DateTime.Now.ToString("HH:mm:ss"));
				break;
			case "fps":
				customCell = FpsCell();
				break;
			case "frame_ms":
			{
				double ftMs = ResolveDisplayFrameTimeMs(sys);
				customCell = new CustomCell(ResolveItemLabel("frame_ms", "帧时"), "", ftMs > 0.0 ? CenterNum(ftMs, 7, "F1", "ms") : " --.-ms");
				break;
			}
			case "apu_pwr":
				customCell = new CustomCell(PowerLabel, "", (sys.ApuPowerWatts > 0) ? CenterNum(sys.ApuPowerWatts, 4, "", "W") : "--W");
				break;
			case "cpu_pwr":
				customCell = new CustomCell("CPU功耗", "", CenterNum(sys.CpuPowerEstimateWatts, 6, "F1", "W"));
				break;
			case "cpu_usage":
				customCell = new CustomCell("CPU占用", "", CenterNum(sys.CpuUsagePercent, 4, "", "%"));
				break;
			case "cpu_temp":
				customCell = new CustomCell("CPU温度", "", (sys.CpuTempC > 0) ? CenterNum(sys.CpuTempC, 5, "", "°C") : "--°C");
				break;
			case "cpu_clk":
				customCell = new CustomCell("CPU频率", "", (sys.CpuClockMhz > 0) ? CenterNum(sys.CpuClockMhz, 7, "", "MHz") : "--MHz");
				break;
			case "cpu_boost":
				customCell = new CustomCell("睿频", "", value);
				break;
			case "gpu_pwr":
				customCell = (sys.GpuPowerMeasured ? new CustomCell("GPU功耗", "", CenterNum(sys.GpuPowerMeasuredWatts, 6, "F1", "W")) : new CustomCell("GPU功耗", "", CenterNum(sys.GpuPowerEstimateWatts, 6, "F1", "W")));
				break;
			case "gpu_usage":
				customCell = new CustomCell("GPU占用", "", CenterNum(sys.GpuUsagePercent, 4, "", "%"));
				break;
			case "gpu_temp":
				customCell = new CustomCell("GPU温度", "", (sys.GpuTempC > 0) ? CenterNum(sys.GpuTempC, 5, "", "°C") : "--°C");
				break;
			case "gpu_clk":
				customCell = new CustomCell("GPU频率", "", (sys.GfxClockMhz > 0) ? CenterNum(sys.GfxClockMhz, 7, "", "MHz") : "--MHz");
				break;
			case "gpu_mem_clk":
				customCell = new CustomCell("显存频率", "", (sys.MemClockMhz > 0) ? CenterNum(sys.MemClockMhz, 7, "", "MHz") : "--MHz");
				break;
			case "vram":
				customCell = new CustomCell("显存占用", "", (num2 > 0.0) ? (CenterNum(num, 4, "F1") + "/" + CenterNum(num2, 4, "F1", " GB")) : "—");
				break;
			case "ram_pct":
				customCell = new CustomCell("内存占用", "", CenterNum(num3, 4, "F0", "%"));
				break;
			case "ram_used":
				customCell = new CustomCell("已用内存", "", CenterNum(sys.UsedRamGb, 5, "F1", "G"));
				break;
			case "fan_rpm":
				customCell = new CustomCell("风扇转速", "", CenterNum(sys.HardwareService.FanRpm, 4));
				break;
			case "bat_pct":
				customCell = new CustomCell("电量", "", (sys.HasBattery && sys.BatteryPercent >= 0) ? CenterNum(sys.BatteryPercent, 4, "", "%") : "--%");
				break;
			case "bat_pwr":
				customCell = (sys.BatteryPowerWatts.HasValue ? new CustomCell?(new CustomCell("电池功耗", "", CenterNum(sys.BatteryPowerWatts.GetValueOrDefault(), 6, "F1", "W"))) : null);
				break;
			case "eta":
				customCell = (sys.HasBattery ? new CustomCell?(new CustomCell("续航", "", EtaText(sys))) : null);
				break;
			case "net_down":
				customCell = new CustomCell("下载", "", NetSpeedFormatter.Format(sys.NetDownBytesPerSec).PadLeft(8));
				break;
			case "net_up":
				customCell = new CustomCell("上传", "", NetSpeedFormatter.Format(sys.NetUpBytesPerSec).PadLeft(8));
				break;
			case "sys_pwr":
				customCell = new CustomCell("整机功耗", "", CenterNum(sys.SystemDrawWatts, 6, "F1", "W"));
				break;
			case "refresh_hz":
				customCell = new CustomCell("刷新率", "", CenterNum(sys.RefreshRateHz, 5, "", "Hz"));
				break;
			case "disk_temp":
				customCell = new CustomCell("磁盘", "", sys.DiskTempC.HasValue ? CenterNum(sys.DiskTempC.GetValueOrDefault(), 5, "F0", "°C") : "   --");
				break;
			case "fps_low":
				customCell = new CustomCell("LOW", "", (sys.HardwareService.HasFreshGameFps(Environment.TickCount64) && sys.FpsLow1.HasValue) ? CenterNum(sys.FpsLow1.GetValueOrDefault(), 5, "F0", "FPS") : "   --");
				break;
			}
			if (customCell.HasValue)
			{
				CustomCell value2 = customCell.Value;
				string idKey = string.IsNullOrEmpty(value2.ItemId) ? array[i] : value2.ItemId;
				list.Add(new CustomCell(ResolveItemLabel(idKey, value2.Label), value2.Prefix, value2.Value, idKey));
			}
		}
		if (list.Count == 0)
		{
			list.Add(new CustomCell("未选择监控项", "", ""));
		}
		return list;
	}

	private static string EtaText(SystemControlState sys)
	{
		switch (sys.PowerRuntimeMode)
		{
		case "charging":
			return "充电中";
		case "ac_sustained":
			return "插电";
		case "no_battery":
			return "--";
		default:
		{
			string text = FormatMinutesShort(sys.EstimatedStandbyMinutes);
			if (!string.IsNullOrEmpty(text))
			{
				return text;
			}
			return "--";
		}
		}
	}

	private void FillItemGrid(List<CustomCell> cells)
	{
		Grid itemGridPanel = ItemGridPanel;
		if (itemGridPanel == null)
		{
			return;
		}
		if (cells.Count == 0)
		{
			itemGridPanel.Visibility = Visibility.Collapsed;
			_lastGridSignature = null;
			return;
		}
		new Typeface(CompactLineText.FontFamily, CompactLineText.FontStyle, CompactLineText.FontWeight, CompactLineText.FontStretch);
		double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		double fontSize = CompactLineText.FontSize;
		string text = pixelsPerDip.ToString("F4", CultureInfo.InvariantCulture) + "#" + _fontFamilyKey + "#" + fontSize.ToString("F2", CultureInfo.InvariantCulture) + "#" + _colorMode + "#" + string.Join("|", cells.Select((CustomCell c) => c.Label + "\u0001" + c.Prefix + "\u0001" + c.Value + "\u0001" + ((_colorMode == "single") ? "" : RtssOsdFormatter.ResolveItemColorHex(c.ItemId, _colorMode, null, _itemColors))));
		if (text == _lastGridSignature && itemGridPanel.Children.Count > 0)
		{
			itemGridPanel.Visibility = Visibility.Visible;
			return;
		}
		int num = Math.Min(3, cells.Count);
		int num2 = (cells.Count + num - 1) / num;
		itemGridPanel.Children.Clear();
		itemGridPanel.ColumnDefinitions.Clear();
		itemGridPanel.RowDefinitions.Clear();
		itemGridPanel.Visibility = Visibility.Visible;
		TextOptions.SetTextFormattingMode(itemGridPanel, TextFormattingMode.Ideal);
		for (int i = 0; i < num; i++)
		{
			itemGridPanel.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = GridLength.Auto
			});
			itemGridPanel.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = GridLength.Auto
			});
			itemGridPanel.ColumnDefinitions.Add(new ColumnDefinition
			{
				Width = GridLength.Auto
			});
			if (i < num - 1)
			{
				itemGridPanel.ColumnDefinitions.Add(new ColumnDefinition
				{
					Width = new GridLength(16.0)
				});
			}
		}
		for (int j = 0; j < num2; j++)
		{
			itemGridPanel.RowDefinitions.Add(new RowDefinition
			{
				Height = GridLength.Auto
			});
		}
		TextBlock[] array = new TextBlock[cells.Count];
		TextBlock[] array2 = new TextBlock[cells.Count];
		TextBlock[] array3 = new TextBlock[cells.Count];
		for (int k = 0; k < cells.Count; k++)
		{
			int row = k / num;
			int num3 = k % num * 4;
			SolidColorBrush foreground = ResolveItemBrush(cells[k].ItemId);
			array[k] = CreateGridText(cells[k].Label, TextAlignment.Left, foreground);
			array2[k] = CreateGridText(cells[k].Prefix, TextAlignment.Left, foreground);
			array3[k] = CreateGridText(cells[k].Value, TextAlignment.Right, foreground);
			PlaceInGrid(itemGridPanel, array[k], row, num3);
			PlaceInGrid(itemGridPanel, array2[k], row, num3 + 1);
			PlaceInGrid(itemGridPanel, array3[k], row, num3 + 2);
		}
		itemGridPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		for (int l = 0; l < num; l++)
		{
			int num4 = l * 4;
			double num5 = 0.0;
			double num6 = 0.0;
			double num7 = 0.0;
			for (int m = l; m < cells.Count; m += num)
			{
				num5 = Math.Max(num5, array[m].DesiredSize.Width);
				num6 = Math.Max(num6, array2[m].DesiredSize.Width);
				num7 = Math.Max(num7, array3[m].DesiredSize.Width);
			}
			itemGridPanel.ColumnDefinitions[num4].Width = new GridLength(Math.Ceiling(num5 + 6.0));
			itemGridPanel.ColumnDefinitions[num4 + 1].Width = new GridLength(Math.Ceiling(num6));
			itemGridPanel.ColumnDefinitions[num4 + 2].Width = new GridLength(Math.Ceiling(num7));
		}
		itemGridPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		_lastGridSignature = text;
	}

	private TextBlock CreateGridText(string text, TextAlignment alignment, SolidColorBrush? foreground = null)
	{
		TextBlock obj = new TextBlock
		{
			Text = text,
			TextAlignment = alignment,
			TextWrapping = TextWrapping.NoWrap,
			TextTrimming = TextTrimming.None,
			Foreground = (foreground ?? _textBrush),
			FontFamily = CompactLineText.FontFamily,
			FontSize = CompactLineText.FontSize,
			FontWeight = CompactLineText.FontWeight,
			FontStyle = CompactLineText.FontStyle,
			FontStretch = CompactLineText.FontStretch,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0.0),
			Opacity = Math.Clamp(_opacity, 0.0, 1.0)
		};
		TextOptions.SetTextFormattingMode(obj, TextFormattingMode.Ideal);
		return obj;
	}

	private static void PlaceInGrid(Grid grid, UIElement element, int row, int column)
	{
		Grid.SetRow(element, row);
		Grid.SetColumn(element, column);
		grid.Children.Add(element);
	}

	private void FitWindowToGrid()
	{
		try
		{
			if (base.SizeToContent != 0)
			{
				base.SizeToContent = SizeToContent.Manual;
			}
			RootCard.MinWidth = 0.0;
			RootCard.MinHeight = 0.0;
			ItemGridPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			Size desiredSize = ItemGridPanel.DesiredSize;
			FitNaturalSize(desiredSize.Width + RootCard.Padding.Left + RootCard.Padding.Right + RootCard.BorderThickness.Left + RootCard.BorderThickness.Right + 2.0, desiredSize.Height + RootCard.Padding.Top + RootCard.Padding.Bottom + RootCard.BorderThickness.Top + RootCard.BorderThickness.Bottom + 2.0);
		}
		catch
		{
		}
	}

	public void ApplyBackgroundColor(string? hex)
	{
		if (string.IsNullOrWhiteSpace(hex))
		{
			_customBgColor = null;
		}
		else
		{
			string s = hex.Trim();
			if (s.Length == 7 && s[0] == '#')
			{
				try
				{
					_customBgColor = (Color)ColorConverter.ConvertFromString(s);
				}
				catch (FormatException)
				{
					_customBgColor = null;
				}
			}
			else
			{
				_customBgColor = null;
			}
		}
		ApplyBackgroundOpacity(_backgroundOpacity);
	}

	public void ApplyBackgroundOpacity(double opacity)
	{
		double num = (_backgroundOpacity = Math.Clamp(opacity, 0.0, 1.0));
		Color color = _customBgColor ?? (RtssOsdFormatter.UsesLightBacking(_colorMode) ? SoftCardColor : BaseCardColor);
		byte a = (byte)Math.Round(num * 255.0);
		RootCard.Background = new SolidColorBrush(Color.FromArgb(a, color.R, color.G, color.B));
		byte a2 = (byte)Math.Round(num * (double)(int)BaseBorderColor.A);
		RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(a2, BaseBorderColor.R, BaseBorderColor.G, BaseBorderColor.B));
	}

	private void ApplyTextOpacity(double opacity)
	{
		double opacity2 = Math.Clamp(opacity, 0.0, 1.0);
		foreach (TextBlock item in EnumerateTextBlocks(RootCard))
		{
			item.Opacity = opacity2;
		}
	}

	private static IEnumerable<TextBlock> EnumerateTextBlocks(DependencyObject root)
	{
		int count = VisualTreeHelper.GetChildrenCount(root);
		for (int i = 0; i < count; i++)
		{
			DependencyObject child = VisualTreeHelper.GetChild(root, i);
			if (child is TextBlock textBlock)
			{
				yield return textBlock;
			}
			foreach (TextBlock item in EnumerateTextBlocks(child))
			{
				yield return item;
			}
		}
	}

	private string SeparatorText()
	{
		return _separator switch
		{
			"slash" => " / ", 
			"dot" => " · ", 
			"dash" => " - ", 
			"space" => "   ", 
			_ => " | ", 
		};
	}

	private void RenderCustomInline(SystemControlState sys, int shownTargetWatts)
	{
		RootCard.Padding = new Thickness(4.0, 2.0, 4.0, 2.0);
		CompactLineText.Visibility = Visibility.Visible;
		List<(string, string)> segments = BuildCustomCells(sys, shownTargetWatts).Select(delegate(CustomCell c)
		{
			CustomCell customCell = c;
			string itemId = customCell.ItemId;
			customCell = c;
			return (ItemId: itemId, customCell.ToInline());
		}).ToList();
		RenderColoredSegments(segments, SeparatorText());
		FitWindowToText();
	}

	internal static double FitFactor(double width, double height, double workWidth, double workHeight)
	{
		return Math.Min(1.0, Math.Min(Math.Max(1.0, workWidth - 8.0) / Math.Max(1.0, width), Math.Max(1.0, workHeight - 8.0) / Math.Max(1.0, height)));
	}

	private void FitNaturalSize(double width, double height)
	{
		if (width > 0.0 && height > 0.0)
		{
			Rect workArea = SystemParameters.WorkArea;
			double workWidth = workArea.Width;
			double workHeight = workArea.Height;
			MONITORINFOI mONITORINFOI = default(MONITORINFOI);
			mONITORINFOI.cbSize = Marshal.SizeOf<MONITORINFOI>();
			MONITORINFOI lpmi = mONITORINFOI;
			nint handle = new WindowInteropHelper(this).Handle;
			if (handle != 0 && GetMonitorInfo(MonitorFromWindow(handle, 2u), ref lpmi))
			{
				DpiScale dpi = VisualTreeHelper.GetDpi(this);
				workWidth = (double)(lpmi.rcWork.Right - lpmi.rcWork.Left) / dpi.DpiScaleX;
				workHeight = (double)(lpmi.rcWork.Bottom - lpmi.rcWork.Top) / dpi.DpiScaleY;
			}
			double num = FitFactor(width, height, workWidth, workHeight);
			if (Math.Abs(RootCard.LayoutTransform.Value.M11 - num) > 1E-06)
			{
				RootCard.LayoutTransform = ((num == 1.0) ? Transform.Identity : new ScaleTransform(num, num));
			}
			double num2 = Math.Ceiling(width * num);
			double num3 = Math.Ceiling(height * num);
			if (base.Width != num2)
			{
				base.Width = num2;
			}
			if (base.Height != num3)
			{
				base.Height = num3;
			}
		}
	}

	protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
	{
		base.OnDpiChanged(oldDpi, newDpi);
		QueueRefit();
	}

	private void QueueRefit()
	{
		if (!CanPresent)
		{
			return;
		}
		base.Dispatcher.BeginInvoke((Action)delegate
		{
			if (CanPresent && base.IsVisible)
			{
				_lastGridSignature = null;
				if (_level == 3)
				{
					FitWindowToGrid();
				}
				else if (_level > 0)
				{
					FitWindowToText();
				}
				RepositionWindow();
			}
		});
	}

	private string BuildCustomVertical(SystemControlState sys, int shownTargetWatts)
	{
		return string.Join("\n", BuildCustomParts(sys, shownTargetWatts).ToArray());
	}

	private List<string> BuildCustomParts(SystemControlState sys, int shownTargetWatts)
	{
		List<string> list = new List<string>();
		double num = (double)sys.VramUsedMb / 1024.0;
		double num2 = ((sys.VramTotalMb > 0) ? ((double)sys.VramTotalMb / 1024.0) : 0.0);
		double num3 = ((sys.TotalRamGb > 0.0) ? (sys.UsedRamGb / sys.TotalRamGb * 100.0) : 0.0);
		string text = sys.CpuBoostMode switch
		{
			"off" => " 关", 
			"efficient" => "平衡", 
			"aggressive" => "满血", 
			_ => " -", 
		};
		string[] array = _customIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		for (int i = 0; i < array.Length; i++)
		{
			string? text2;
			switch (array[i])
			{
			case "clock":
				text2 = "时间 " + DateTime.Now.ToString("HH:mm:ss");
				break;
			case "fps":
				text2 = FpsSegment();
				break;
			case "frame_ms":
			{
				double ftMs = ResolveDisplayFrameTimeMs(sys);
				text2 = ResolveItemLabel("frame_ms", "帧时") + " " + (ftMs > 0.0 ? CenterNum(ftMs, 7, "F1", "ms") : " --.-ms");
				break;
			}
			case "apu_pwr":
				text2 = PowerLabel + " " + CenterNum(sys.ApuPowerWatts, 4, "", "W");
				break;
			case "cpu_pwr":
				text2 = "CPU功耗 " + CenterNum(sys.CpuPowerEstimateWatts, 6, "F1", "W");
				break;
			case "cpu_usage":
				text2 = "CPU占用 " + CenterNum(sys.CpuUsagePercent, 4, "", "%");
				break;
			case "cpu_temp":
				text2 = "CPU温度 " + CenterNum(sys.CpuTempC, 5, "", "°C");
				break;
			case "cpu_clk":
				text2 = "CPU频率 " + CenterNum(sys.CpuClockMhz, 7, "", "MHz");
				break;
			case "cpu_boost":
				text2 = "睿频 " + text;
				break;
			case "gpu_pwr":
				text2 = (sys.GpuPowerMeasured ? ("GPU功耗 " + CenterNum(sys.GpuPowerMeasuredWatts, 6, "F1", "W")) : ("GPU功耗 " + CenterNum(sys.GpuPowerEstimateWatts, 6, "F1", "W")));
				break;
			case "gpu_usage":
				text2 = "GPU占用 " + CenterNum(sys.GpuUsagePercent, 4, "", "%");
				break;
			case "gpu_temp":
				text2 = "GPU温度 " + CenterNum(sys.GpuTempC, 5, "", "°C");
				break;
			case "gpu_clk":
				text2 = "GPU频率 " + CenterNum(sys.GfxClockMhz, 7, "", "MHz");
				break;
			case "gpu_mem_clk":
				text2 = "显存频率 " + CenterNum(sys.MemClockMhz, 7, "", "MHz");
				break;
			case "vram":
				text2 = ((num2 > 0.0) ? ("显存占用 " + CenterNum(num, 4, "F1") + "/" + CenterNum(num2, 4, "F1", " GB")) : "显存占用 —");
				break;
			case "ram_pct":
				text2 = "内存占用 " + CenterNum(num3, 4, "F0", "%");
				break;
			case "ram_used":
				text2 = "已用内存 " + CenterNum(sys.UsedRamGb, 5, "F1", "G");
				break;
			case "fan_rpm":
				text2 = "风扇转速 " + CenterNum(sys.HardwareService.FanRpm, 4);
				break;
			case "bat_pct":
				text2 = "电量 " + CenterNum(sys.BatteryPercent, 4, "", "%");
				break;
			case "bat_pwr":
			{
				double? batteryPowerWatts = sys.BatteryPowerWatts;
				string? text3;
				if (batteryPowerWatts.HasValue)
				{
					double valueOrDefault = batteryPowerWatts.GetValueOrDefault();
					text3 = "电池功耗 " + CenterNum(valueOrDefault, 6, "F1", "W");
				}
				else
				{
					text3 = null;
				}
				text2 = text3;
				break;
			}
			case "eta":
				text2 = (sys.HasBattery ? ("续航 " + EtaText(sys)) : string.Empty);
				break;
			case "net_down":
				text2 = "下载 " + NetSpeedFormatter.Format(sys.NetDownBytesPerSec).PadLeft(8);
				break;
			case "net_up":
				text2 = "上传 " + NetSpeedFormatter.Format(sys.NetUpBytesPerSec).PadLeft(8);
				break;
			case "sys_pwr":
				text2 = "整机功耗 " + CenterNum(sys.SystemDrawWatts, 6, "F1", "W");
				break;
			case "refresh_hz":
				text2 = "刷新率 " + CenterNum(sys.RefreshRateHz, 5, "", "Hz");
				break;
			case "disk_temp":
				text2 = (sys.DiskTempC.HasValue ? ("磁盘 " + CenterNum(sys.DiskTempC.GetValueOrDefault(), 5, "F0", "°C")) : "磁盘    --");
				break;
			case "fps_low":
				text2 = ((sys.HardwareService.HasFreshGameFps(Environment.TickCount64) && sys.FpsLow1.HasValue) ? ("LOW " + CenterNum(sys.FpsLow1.GetValueOrDefault(), 5, "F0", "FPS")) : "LOW    --");
				break;
			default:
				text2 = null;
				break;
			}
			string? text4 = text2;
			if (!string.IsNullOrEmpty(text4))
			{
				if (_itemLabels.TryGetValue(array[i], out string? customLbl))
				{
					int sp = text4.IndexOf(' ');
					if (sp > 0)
					{
						text4 = string.IsNullOrEmpty(customLbl) ? text4.Substring(sp + 1).TrimStart() : (customLbl + text4.Substring(sp));
					}
				}
				list.Add(text4);
			}
		}
		if (list.Count == 0)
		{
			list.Add("未选择监控项");
		}
		return list;
	}

	private static string JoinSegments(params string?[] parts)
	{
		List<string> list = new List<string>(parts.Length);
		foreach (string? text in parts)
		{
			if (!string.IsNullOrWhiteSpace(text))
			{
				list.Add(text);
			}
		}
		return string.Join(" | ", list.ToArray());
	}

	private static string PadNum(object value, int width, string unit = "")
	{
		string text = Convert.ToString(value, CultureInfo.InvariantCulture) + unit;
		if (text.Length < width)
		{
			return text.PadRight(width);
		}
		return text;
	}

	internal static string CenterNum(IFormattable value, int width, string format = "", string unit = "")
	{
		string text = value.ToString(format, CultureInfo.InvariantCulture) + unit;
		return text.Length >= width ? text : text.PadLeft(width);
	}

	public void UpdateMetrics(SystemControlState sys, GameEntry? runningGame, int targetTdpWatts)
	{
		if (!CanPresent)
		{
			return;
		}
		PushChartSample(sys);
		if (_level <= 0)
		{
			if (base.IsVisible)
			{
				Hide();
			}
			return;
		}
		_ = sys.HardwareService;
		nint num = Win32Interop.NativeGetForegroundWindow();
		if (num != 0 && _renderWindow != num)
		{
			_renderWindow = num;
			_raiseUntil = Environment.TickCount64 + 2000;
		}
		if (sys.ScreenOutputSequence >= _screenOutputSequence)
		{
			_screenOutputSequence = sys.ScreenOutputSequence;
			_lastFps = ((sys.ScreenOutputExpiresMs >= Environment.TickCount64) ? sys.ScreenOutputFps : 0);
			_lastFpsExpiresMs = sys.ScreenOutputExpiresMs;
		}
		bool flag = !base.IsVisible;
		if (flag)
		{
			Show();
			ApplyClickThroughStyles();
		}
		string text = FormatMinutesShort(sys.EstimatedStandbyMinutes);
		if (!sys.HasBattery)
		{
			_ = $"整机 {sys.SystemDrawWatts:F1}W   AC 直连";
		}
		else
		{
			switch (sys.PowerRuntimeMode)
			{
			case "charging":
				_ = $"整机 {sys.SystemDrawWatts:F1}W   正在充电 电量 {sys.BatteryPercent}% (+{sys.BatteryPowerWatts.GetValueOrDefault():F1}W)";
				break;
			case "ac_sustained":
				_ = $"整机 {sys.SystemDrawWatts:F1}W   插电持续供电 (电量 {sys.BatteryPercent}%)";
				break;
			case "ac_discharging":
				_ = $"整机 {sys.SystemDrawWatts:F1}W   供电不足 补电-{sys.BatteryDischargeWatts:F1}W{((text != "") ? (" (" + text + ")") : "")}";
				break;
			default:
				_ = $"电量 {sys.BatteryPercent}% (-{sys.SystemDrawWatts:F1}W{((text != "") ? ("   " + text) : "")})";
				break;
			}
		}
		int num2 = ((sys.HardwareService.ServiceRunning && sys.HardwareService.AppliedTdpWatts > 0) ? sys.HardwareService.AppliedTdpWatts : targetTdpWatts);
		if (_level >= 3 && CustomItemIdList().Length == 0)
		{
			if (base.IsVisible)
			{
				Hide();
			}
			return;
		}
		ItemGridPanel.Visibility = Visibility.Collapsed;
		if (_level == 1)
		{
			CompactLineText.Visibility = Visibility.Visible;
			RichPanel.Visibility = Visibility.Collapsed;
			RootCard.Padding = new Thickness(8.0, 4.0, 8.0, 4.0);
			bool num3 = sys.HardwareService.EcReady && sys.HardwareService.FanRpm > 0;
			double num4 = ((sys.TotalRamGb > 0.0) ? (sys.UsedRamGb / sys.TotalRamGb * 100.0) : 0.0);
			List<(string, string)> list = new List<(string, string)>
			{
				("fps", FpsSegment()),
				("apu_pwr", PowerLabel + " " + CenterNum(sys.ApuPowerWatts, 4, "", "W")),
				("cpu_temp", "CPU温度 " + CenterNum(sys.CpuTempC, 5, "", "°C")),
				("gpu_temp", "GPU温度 " + CenterNum(sys.GpuTempC, 5, "", "°C"))
			};
			if (num3)
			{
				list.Add(("fan_rpm", "风扇转速 " + CenterNum(sys.HardwareService.FanRpm, 4)));
			}
			if (num4 > 0.0)
			{
				list.Add(("ram_pct", "内存占用 " + CenterNum(num4, 4, "F0", "%")));
			}
			if (sys.HasBattery)
			{
				list.Add(("bat_pct", "电量 " + CenterNum(sys.BatteryPercent, 4, "", "%")));
			}
			RenderColoredSegments(list, SeparatorText());
		}
		else if (_level == 2)
		{
			CompactLineText.Visibility = Visibility.Visible;
			RichPanel.Visibility = Visibility.Collapsed;
			RootCard.Padding = new Thickness(8.0, 4.0, 8.0, 4.0);
			bool num5 = sys.HardwareService.EcReady && sys.HardwareService.FanRpm > 0;
			double num6 = ((sys.TotalRamGb > 0.0) ? (sys.UsedRamGb / sys.TotalRamGb * 100.0) : 0.0);
			List<(string, string)> list2 = new List<(string, string)>
			{
				("fps", FpsSegment()),
				("apu_pwr", $"{PowerLabel} {CenterNum(sys.ApuPowerWatts, 4, "", "W")}/{CenterNum(num2, 4, "", "W")}"),
				("cpu_usage", "CPU占用 " + CenterNum(sys.CpuUsagePercent, 4, "", "%")),
				("cpu_temp", "CPU温度 " + CenterNum(sys.CpuTempC, 5, "", "°C")),
				("gpu_usage", "GPU占用 " + CenterNum(sys.GpuUsagePercent, 4, "", "%")),
				("gpu_temp", "GPU温度 " + CenterNum(sys.GpuTempC, 5, "", "°C"))
			};
			if (num6 > 0.0)
			{
				list2.Add(("ram_pct", "内存占用 " + CenterNum(num6, 4, "F0", "%")));
			}
			if (num5)
			{
				list2.Add(("fan_rpm", "风扇转速 " + CenterNum(sys.HardwareService.FanRpm, 4)));
			}
			if (sys.HasBattery)
			{
				list2.Add(("bat_pct", "电量 " + CenterNum(sys.BatteryPercent, 4, "", "%")));
			}
			RenderColoredSegments(list2, SeparatorText());
		}
		else if (_level == 5)
		{
			RichPanel.Visibility = Visibility.Collapsed;
			RenderCustomInline(sys, num2);
		}
		else if (_level == 3)
		{
			CompactLineText.Visibility = Visibility.Collapsed;
			RichPanel.Visibility = Visibility.Collapsed;
			RootCard.Padding = new Thickness(8.0, 4.0, 8.0, 4.0);
			FillItemGrid(BuildCustomCells(sys, num2));
			FitWindowToGrid();
		}
		else
		{
			CompactLineText.Visibility = Visibility.Visible;
			RichPanel.Visibility = Visibility.Collapsed;
			RootCard.Padding = new Thickness(8.0, 4.0, 8.0, 4.0);
			List<CustomCell> list3 = BuildCustomCells(sys, num2);
			RenderColoredSegments(list3.Select((CustomCell c) => (ItemId: c.ItemId, c.ToInline())).ToList(), "\n");
			FitWindowToText();
			int count = list3.Count;
			if (count != _lastCustomLines)
			{
				_lastCustomLines = count;
				if (Environment.GetEnvironmentVariable("MAXTOOL_DEBUG_HUD") == "1")
				{
					try
					{
						string text2 = $"[hud] level={_level} lines={count} winW={base.Width:F1} winH={base.Height:F1} left={base.Left:F1} top={base.Top:F1} rootW={RootCard.ActualWidth:F1} rootH={RootCard.ActualHeight:F1} textH={CompactLineText.ActualHeight:F1}";
						File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "hud-debug.log"), text2 + Environment.NewLine);
					}
					catch
					{
					}
				}
				CompactLineText.InvalidateMeasure();
				RootCard.InvalidateMeasure();
				UpdateLayout();
			}
		}
		if ((uint)(_level - 1) <= 1u)
		{
			FitWindowToText();
		}
		if (flag || Environment.TickCount64 < _raiseUntil)
		{
			UpdateLayout();
			RepositionWindow();
			EnsureTopmostZOrder(forceReband: true);
		}
		else
		{
			base.Dispatcher.BeginInvoke(new Action(RepositionWindow), DispatcherPriority.Background);
		}
	}

	private void PushChartSample(SystemControlState sys)
	{
		if (_chartApu.Count >= 64)
		{
			_chartApu.RemoveAt(0);
		}
		if (_chartGpu.Count >= 64)
		{
			_chartGpu.RemoveAt(0);
		}
		_chartApu.Add(Math.Max(0, sys.ApuPowerWatts));
		_chartGpu.Add(Math.Clamp(sys.CpuTempC, 0, 110));
	}

	private static string FormatMinutesShort(int? minutes)
	{
		if (!minutes.HasValue || minutes.GetValueOrDefault() <= 0)
		{
			return "";
		}
		int num = minutes.Value / 60;
		int value = minutes.Value % 60;
		if (num <= 0)
		{
			return $"{value}m";
		}
		return $"{num}h{value:D2}m";
	}

	private static PointCollection BuildPolylinePoints(int[] samples, double width, double height, double maxY)
	{
		PointCollection pointCollection = new PointCollection();
		if (samples == null || samples.Length == 0)
		{
			return pointCollection;
		}
		if (samples.Length == 1)
		{
			double y = height - Math.Clamp((double)samples[0] / maxY, 0.0, 1.0) * (height - 4.0) - 2.0;
			pointCollection.Add(new Point(0.0, y));
			pointCollection.Add(new Point(width, y));
			return pointCollection;
		}
		double num = width / (double)Math.Max(1, samples.Length - 1);
		for (int i = 0; i < samples.Length; i++)
		{
			double x = (double)i * num;
			double y2 = height - Math.Clamp((double)samples[i] / maxY, 0.0, 1.0) * (height - 4.0) - 2.0;
			pointCollection.Add(new Point(x, y2));
		}
		return pointCollection;
	}

	[DllImport("user32.dll")]
	private static extern nint MonitorFromWindow(nint hwnd, uint flags);

	[DllImport("user32.dll")]
	private static extern bool GetMonitorInfo(nint hMonitor, ref MONITORINFOI lpmi);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hwnd, out RECTI rect);

	private void RepositionWindow()
	{
		if (!CanPresent)
		{
			return;
		}
		nint handle = new WindowInteropHelper(this).Handle;
		if (handle == 0)
		{
			return;
		}
		MONITORINFOI mONITORINFOI = default(MONITORINFOI);
		mONITORINFOI.cbSize = Marshal.SizeOf<MONITORINFOI>();
		MONITORINFOI lpmi = mONITORINFOI;
		if (!GetMonitorInfo(MonitorFromWindow((_renderWindow != 0 && _renderWindow == Win32Interop.NativeGetForegroundWindow()) ? _renderWindow : handle, 2u), ref lpmi))
		{
			return;
		}
		double num = VisualTreeHelper.GetDpi(this).DpiScaleX;
		if (num <= 0.0)
		{
			num = 1.0;
		}
		double dpiY = VisualTreeHelper.GetDpi(this).DpiScaleY;
		if (dpiY <= 0.0)
		{
			dpiY = num;
		}
		double num2 = ((double.IsFinite(base.Width) && base.Width > 0.0) ? base.Width : Math.Max(1.0, base.ActualWidth));
		double winH = ((double.IsFinite(base.Height) && base.Height > 0.0) ? base.Height : Math.Max(1.0, base.ActualHeight));
		double num3 = lpmi.rcWork.Left;
		double num4 = lpmi.rcWork.Top;
		double num5 = Math.Max(1.0, lpmi.rcWork.Right - lpmi.rcWork.Left);
		double workH = Math.Max(1.0, lpmi.rcWork.Bottom - lpmi.rcWork.Top);
		double num6 = num2 * num;
		string position = (_position ?? "top-center").Trim().ToLowerInvariant();
		bool isBottom = position.StartsWith("bottom-", StringComparison.Ordinal);
		bool isLeft = position.EndsWith("-left", StringComparison.Ordinal);
		bool isRight = position.EndsWith("-right", StringComparison.Ordinal);
		double num7 = (isBottom ? ((num4 + Math.Max(0.0, workH - winH * dpiY)) / dpiY) : (num4 / dpiY));
		double num8 = (num3 + Math.Max(0.0, num5 - num6) * (isLeft ? 0.0 : (isRight ? 1.0 : 0.5))) / num;
		if (Math.Abs(base.Top - num7) >= 0.5)
		{
			base.Top = num7;
		}
		if (Math.Abs(base.Left - num8) >= 0.5)
		{
			base.Left = num8;
		}
		if (!(Environment.GetEnvironmentVariable("MAXTOOL_DEBUG_HUD") == "1"))
		{
			return;
		}
		try
		{
			string text = $"[repos] pos={_position} scale={num:F2} w={num2:F1} work={num3},{num4} {num5:F0} target={num8:F1},{num7:F1} now={base.Left:F1},{base.Top:F1} aw={base.ActualWidth:F1}x{base.ActualHeight:F1} rootAct={RootCard?.ActualWidth ?? 0.0:F1}x{RootCard?.ActualHeight ?? 0.0:F1} rootDes={RootCard?.DesiredSize.Width ?? 0.0:F1}x{RootCard?.DesiredSize.Height ?? 0.0:F1} textAct={CompactLineText?.ActualWidth ?? 0.0:F1}x{CompactLineText?.ActualHeight ?? 0.0:F1} textDes={CompactLineText?.DesiredSize.Width ?? 0.0:F1}x{CompactLineText?.DesiredSize.Height ?? 0.0:F1} level={_level}";
			File.AppendAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "hud-debug.log"), text + Environment.NewLine);
		}
		catch
		{
		}
	}

	private void FitWindowToText(double unusedWidthFactor = 1.0)
	{
		try
		{
			TextOptions.SetTextFormattingMode(CompactLineText, TextFormattingMode.Ideal);
			CompactLineText.UpdateLayout();
			CompactLineText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			double width = CompactLineText.DesiredSize.Width;
			CompactLineText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			Size size = CompactLineText.DesiredSize;
			if (width > size.Width)
			{
				size = new Size(width, size.Height);
			}
			string text = CompactLineText.Text ?? string.Empty;
			if (!(size.Width <= 0.0) && !(size.Height <= 0.0) && text.Length != 0)
			{
				if (base.SizeToContent != 0)
				{
					base.SizeToContent = SizeToContent.Manual;
				}
				RootCard.MinWidth = 0.0;
				RootCard.MinHeight = 0.0;
				string[] array = text.Split('\n');
				Typeface typeface = new Typeface(CompactLineText.FontFamily, CompactLineText.FontStyle, CompactLineText.FontWeight, CompactLineText.FontStretch);
				double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
				double num = size.Width;
				double num2 = 0.0;
				string[] array2 = array;
				foreach (string text2 in array2)
				{
					FormattedText formattedText = new FormattedText((text2.Length == 0) ? " " : text2, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, CompactLineText.FontSize, Brushes.White, pixelsPerDip);
					num = Math.Max(num, formattedText.WidthIncludingTrailingWhitespace);
					num2 = Math.Max(num2, formattedText.Height);
				}
				double num3 = Math.Max(size.Height, num2 * (double)array.Length);
				double num4 = RootCard.Padding.Left + RootCard.Padding.Right + RootCard.BorderThickness.Left + RootCard.BorderThickness.Right;
				double width2 = Math.Ceiling(QuantizeToCharCell(num + num4, typeface, pixelsPerDip) + 2.0);
				double height = Math.Ceiling(num3 + RootCard.Padding.Top + RootCard.Padding.Bottom + RootCard.BorderThickness.Top + RootCard.BorderThickness.Bottom + 1.0);
				FitNaturalSize(width2, height);
			}
		}
		catch
		{
		}
	}

	private double QuantizeToCharCell(double width, Typeface typeface, double pixelsPerDip)
	{
		try
		{
			double widthIncludingTrailingWhitespace = new FormattedText("0", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, CompactLineText.FontSize, Brushes.White, pixelsPerDip).WidthIncludingTrailingWhitespace;
			if (widthIncludingTrailingWhitespace <= 0.5)
			{
				return width;
			}
			return Math.Ceiling(width / widthIncludingTrailingWhitespace) * widthIncludingTrailingWhitespace;
		}
		catch
		{
			return width;
		}
	}

	}
