using System;
using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using MaxTool.Core.Models;
using MaxTool.Core.Services;

namespace MaxTool.App;

public sealed class NoticeService : IDisposable
{
	private readonly Func<AppSettings> _settingsProvider;

	private readonly DispatcherTimer _hideTimer;

	private NoticeWindow? _window;

	private DateTime _lastBatteryNoticeUtc;

	private DateTime _lastChargingNoticeUtc;

	private DateTime _lastCapsUtc;

	private bool _disposed;

	private AppSettings Settings => _settingsProvider();

	private bool English => UiLanguageResolver.ResolveEffectiveLanguage(Settings.UiLanguage, CultureInfo.CurrentUICulture.Name) == "en-US";

	public NoticeService(AppSettings settings)
		: this(() => settings)
	{
	}

	public NoticeService(Func<AppSettings> settingsProvider)
	{
		_lastBatteryNoticeUtc = DateTime.MinValue;
		_lastChargingNoticeUtc = DateTime.MinValue;
		_lastCapsUtc = DateTime.MinValue;
		_settingsProvider = settingsProvider;
		_hideTimer = new DispatcherTimer(DispatcherPriority.Normal)
		{
			Interval = TimeSpan.FromMilliseconds(2000.0)
		};
		_hideTimer.Tick += delegate
		{
			_hideTimer.Stop();
			HideCore();
		};
	}

	public void ShowPower(int watts, string? prefix = null)
	{
		if (Settings.NoticePowerChangeEnabled)
		{
			string message = (string.IsNullOrEmpty(prefix) ? NoticeCopy.Power(null, watts, verified: true, English) : $"{prefix} · {watts}W");
			Show(message, "⚡");
		}
	}

	public void ShowBatteryLow(int percent, bool charging)
	{
		if (Settings.NoticeBatteryLowEnabled && percent >= 0 && percent <= 100)
		{
			ref DateTime reference = ref charging ? ref _lastChargingNoticeUtc : ref _lastBatteryNoticeUtc;
			if (!(DateTime.UtcNow - reference < TimeSpan.FromMinutes(5.0)))
			{
				reference = DateTime.UtcNow;
				Show(NoticeCopy.Battery(percent, charging, English), "\ud83d\udd0b");
			}
		}
	}

	public void ShowBatteryPreview(int percent)
	{
		Show(NoticeCopy.Battery(percent, charging: false, English), "\ud83d\udd0b");
	}

	public void ShowCapsLock(bool on)
	{
		if (Settings.NoticeCapsLockEnabled && !(DateTime.UtcNow - _lastCapsUtc < TimeSpan.FromMilliseconds(300.0)))
		{
			_lastCapsUtc = DateTime.UtcNow;
			Show(NoticeCopy.Caps(on, English), "⇪");
		}
	}

	public void Preview(string kind, string? style = null)
	{
		switch (kind)
		{
		case "caps":
			Show(NoticeCopy.Caps(on: true, English), "⇪", style);
			break;
		case "battery":
			Show(NoticeCopy.Battery(18, charging: false, English), "\ud83d\udd0b", style);
			break;
		case "appearance":
			Show(English ? "Memory cleanup complete" : "内存清理完成", "\ud83e\uddf9", style);
			break;
		default:
			Show(NoticeCopy.Power(true, 45, verified: true, English), "⚡", style);
			break;
		}
	}

	internal static double ResolveNoticeOpacity(AppSettings? settings)
	{
		int pct = Math.Clamp(settings?.UiCardOpacityPercent ?? 72, 0, 100);
		return Math.Clamp(0.45 + 0.55 * ((double)pct / 100.0), 0.45, 1.0);
	}

	public void RefreshAppearance()
	{
		if (!_disposed)
		{
			NoticeWindow? window = _window;
			if (window != null && window.IsVisible)
			{
				AppSettings settings = Settings;
				_window?.RefreshAppearance(settings.NoticeStyle, settings.UiTheme, settings.NoticePosition, settings.NoticeScalePercent, ResolveNoticeOpacity(settings));
			}
		}
	}

	public void ShowScreenshot(string receipt)
	{
		Show(NoticeCopy.Screenshot(receipt, English), "\ud83d\udcf7");
	}

	public void Show(string message, string icon = "", string? styleOverride = null)
	{
		string message2 = message;
		string icon2 = icon;
		string? styleOverride2 = styleOverride;
		if (_disposed || string.IsNullOrWhiteSpace(message2))
		{
			return;
		}
		Dispatcher? dispatcher = Application.Current?.Dispatcher;
		if (dispatcher == null)
		{
			return;
		}
		if (!dispatcher.CheckAccess())
		{
			dispatcher.BeginInvoke((Action)delegate
			{
				Show(message2, icon2, styleOverride2);
			});
			return;
		}
		try
		{
			AppSettings settings = Settings;
			if (_window == null)
			{
				_window = new NoticeWindow();
			}
			_window.ApplyNotice(message2, icon2, settings.NoticePosition, ResolveNoticeOpacity(settings), styleOverride2 ?? settings.NoticeStyle, settings.UiTheme, settings.NoticeScalePercent);
			_hideTimer.Stop();
			_hideTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(settings.NoticeDurationMs, 600, 15000));
			_hideTimer.Start();
		}
		catch
		{
		}
	}

	private void HideCore()
	{
		try
		{
			_window?.Hide();
		}
		catch
		{
		}
	}

	public void Dispose()
	{
		_disposed = true;
		_hideTimer.Stop();
		try
		{
			_window?.Close();
		}
		catch
		{
		}
		_window = null;
	}
}
