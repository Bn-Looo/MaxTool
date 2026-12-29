using System;
using System.CodeDom.Compiler;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using MaxTool.App.Native;
using MaxTool.Core.Models;

namespace MaxTool.App;

public partial class NoticeWindow : Window
{
	private bool _capsule;

	public NoticeWindow()
	{
		InitializeComponent();
		RootCard.SizeChanged += delegate
		{
			if (_capsule)
			{
				RootCard.CornerRadius = new CornerRadius(RootCard.ActualHeight / 2.0);
			}
		};
	}

	protected override void OnSourceInitialized(EventArgs e)
	{
		base.OnSourceInitialized(e);
		ApplyClickThroughStyles();
	}

	private void ApplyClickThroughStyles()
	{
		nint handle = new WindowInteropHelper(this).Handle;
		if (handle != 0)
		{
			int num = Win32Interop.NativeGetWindowLong(handle, -20);
			int num2 = num | 8 | 0x20 | 0x80 | 0x8000000;
			if (num != num2)
			{
				Win32Interop.NativeSetWindowLong(handle, -20, num2);
			}
		}
	}

	private void ForceSizeToContent()
	{
		try
		{
			base.MinWidth = 0.0;
			base.Width = double.NaN;
			base.Height = double.NaN;
			RootCard.ClearValue(FrameworkElement.WidthProperty);
			InvalidateMeasure();
		}
		catch (InvalidOperationException)
		{
		}
	}

	private static Color Rgb(uint rgb, byte alpha = byte.MaxValue)
	{
		return Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
	}

	private static Brush Paint(uint rgb, byte alpha = byte.MaxValue)
	{
		SolidColorBrush solidColorBrush = new SolidColorBrush(Rgb(rgb, alpha));
		solidColorBrush.Freeze();
		return solidColorBrush;
	}

	private static uint Mix(uint a, uint b, double t)
	{
		return (channel(16) << 16) | (channel(8) << 8) | channel(0);
		uint channel(int s)
		{
			return (uint)Math.Round((double)((a >> s) & 0xFFu) * (1.0 - t) + (double)((b >> s) & 0xFFu) * t);
		}
	}

	private static Brush Capsule(uint surface, uint accent, uint secondary)
	{
		LinearGradientBrush linearGradientBrush = new LinearGradientBrush(Rgb(Mix(surface, accent, 0.36), 248), Rgb(Mix(surface, secondary, 0.34), 242), 24.0);
		linearGradientBrush.Freeze();
		return linearGradientBrush;
	}

	private static (uint Surface, uint Ink, uint Accent, uint Secondary) ColorsFor(string? theme)
	{
		switch (theme?.Trim().ToLowerInvariant())
		{
		case "nebula-violet":
			return (Surface: 2233402u, Ink: 16578047u, Accent: 16020150u, Secondary: 3718648u);
		case "emerald-tactical":
			return (Surface: 730664u, Ink: 15532025u, Accent: 3462041u, Secondary: 3718648u);
		case "crimson-forge":
			return (Surface: 2758194u, Ink: 16775406u, Accent: 11031031u, Secondary: 16498468u);
		case "crimson-shadow":
			return (Surface: 2757142u, Ink: 16773875u, Accent: 16478597u, Secondary: 16498468u);
		case "frost":
			return (Surface: 15922943u, Ink: 1318470u, Accent: 4405450u, Secondary: 8141549u);
		case "glass-light":
		case "liquid-light":
			return (Surface: 15530744u, Ink: 931386u, Accent: 1013358u, Secondary: 2450411u);
		case "cocoa-light":
		case "sakura-gold":
		case "oat-honey":
			return (Surface: 16774896u, Ink: 4856868u, Accent: 12456508u, Secondary: 15357964u);
		default:
			return (Surface: 1055544u, Ink: 15923711u, Accent: 2282478u, Secondary: 9133302u);
		}
	}

	public void ApplyAppearance(string? style, string? theme, int scalePercent = 100)
	{
		double s = Math.Clamp(scalePercent <= 0 ? 100 : scalePercent, 50, 200) / 100.0;
		string text = NoticeStyleCatalog.Normalize(style);
		(uint Surface, uint Ink, uint Accent, uint Secondary) tuple = ColorsFor(theme);
		uint item = tuple.Surface;
		uint item2 = tuple.Ink;
		uint item3 = tuple.Accent;
		uint item4 = tuple.Secondary;
		bool flag = text == "outline";
		bool flag2 = text == "contrast";
		bool num = item >> 16 > 160;
		uint num2 = (num ? 1184274u : 16777215u);
		uint a = (num ? 16777215u : 526860u);
		Border rootCard = RootCard;
		rootCard.Background = text switch
		{
			"glass" => Paint(item, 174), 
			"outline" => Paint(item, 44), 
			"simple" => Paint(item, 246), 
			"contrast" => Paint(Mix(a, item, 0.08)), 
			_ => Capsule(item, item3, item4), 
		};
		_capsule = text == "capsule";
		rootCard.Padding = new Thickness(12.0 * s, 6.0 * s, 12.0 * s, 6.0 * s);
		rootCard.CornerRadius = new CornerRadius(text switch
		{
			"capsule" => (RootCard.ActualHeight > 0.0) ? (RootCard.ActualHeight / 2.0) : (16.0 * s), 
			"simple" => 5.0 * s, 
			"glass" => 13.0 * s, 
			_ => 9.0 * s, 
		});
		RootCard.BorderThickness = new Thickness((!flag2) ? 1 : 2);
		uint a2 = ((text == "glass" || text == "capsule") ? Mix(item3, item4, 0.46) : item3);
		RootCard.BorderBrush = Paint(Mix(a2, item2, (text == "capsule") ? 0.28 : 0.06), (byte)((text == "simple") ? 72u : ((flag || flag2) ? 255u : 165u)));
		MessageText.Foreground = Paint(flag2 ? num2 : item2);
		MessageText.FontSize = 13.5 * s;
		MessageText.FontWeight = (flag2 ? FontWeights.Bold : FontWeights.SemiBold);
		IconText.Foreground = Paint((flag || _capsule) ? item2 : item3);
		IconText.FontSize = 14.0 * s;
		IconText.Margin = new Thickness(0.0, 0.0, 5.0 * s, 0.0);
		AccentBar.Background = Paint(item3);
		AccentBar.Width = Math.Max(2.0, 3.0 * s);
		AccentBar.Height = 14.0 * s;
		AccentBar.Margin = new Thickness(0.0, 0.0, 7.0 * s, 0.0);
		AccentBar.Visibility = ((!(text == "simple")) ? Visibility.Collapsed : Visibility.Visible);
		TextPlate.Background = (flag ? Paint(item, 232) : null);
		TextPlate.Padding = (flag ? new Thickness(3.0 * s, 0.0, 3.0 * s, 0.0) : new Thickness(0.0));
	}

	public void RefreshAppearance(string? style, string? theme, string position, int scalePercent = 100, double opacity = double.NaN)
	{
		ApplyAppearance(style, theme, scalePercent);
		if (!double.IsNaN(opacity) && opacity > 0.0)
		{
			base.Opacity = Math.Clamp(opacity, 0.25, 1.0);
		}
		ForceSizeToContent();
		UpdateLayout();
		RepositionWindow(position);
	}

	public void ApplyNotice(string message, string icon, string position, double opacity, string? style = null, string? theme = null, int scalePercent = 100)
	{
		MessageText.Text = message ?? string.Empty;
		IconText.Text = icon ?? "";
		IconText.Visibility = (string.IsNullOrWhiteSpace(icon) ? Visibility.Collapsed : Visibility.Visible);
		ApplyAppearance(style, theme, scalePercent);
		if (!double.IsNaN(opacity) && opacity > 0.0)
		{
			base.Opacity = Math.Clamp(opacity, 0.25, 1.0);
		}
		if (!base.IsVisible)
		{
			Show();
		}
		ForceSizeToContent();
		UpdateLayout();
		RepositionWindow(position);
		nint handle = new WindowInteropHelper(this).Handle;
		if (handle != 0)
		{
			Win32Interop.RaiseTopmostNoActivate(handle, forceReband: true);
		}
	}

	private void RepositionWindow(string position)
	{
		nint handle = new WindowInteropHelper(this).Handle;
		if (handle != 0)
		{
			nint num = ScreenPlacement.ResolveAnchor(Win32Interop.NativeGetForegroundWindow(), handle);
			if (num != 0 && ScreenPlacement.TryGetMonitor(num, out var _, out var work, out var dpi) && Win32Interop.NativeGetWindowRect(handle, out var rect))
			{
				int ownWidthPx = Math.Max(1, rect.Right - rect.Left);
				int ownHeightPx = Math.Max(1, rect.Bottom - rect.Top);
				var (x, y) = ScreenPlacement.PlaceInWorkArea(this, work, dpi, position, ownWidthPx, ownHeightPx);
				Win32Interop.NativeSetWindowPos(handle, Win32Interop.TopmostWindowOrder, x, y, 0, 0, 529u);
			}
		}
	}

	}
