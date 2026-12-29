using MaxTool.Core.Services;

internal static class CoreRewriteBatch1Checks
{
    public static void Run(Action<bool, string> verify)
    {
        // ThrottledProgress: first value, invalid values, delta/interval gates, boundaries.
        {
            long now = 0;
            var seen = new List<double>();
            var throttle = new ThrottledProgress(v => seen.Add(v), minDeltaPercent: 1.0, minIntervalMs: 120, clockMs: () => now);
            throttle.Report(0);
            throttle.Report(double.NaN);
            throttle.Report(double.PositiveInfinity);
            throttle.Report(0.25);
            throttle.Report(1.5);
            now += 120;
            throttle.Report(1.5);
            throttle.Report(150);
            throttle.Report(100);
            throttle.Report(-5);
            verify(seen.Count == 5 && seen[0] == 0 && seen[1] == 1.5 && seen[2] == 1.5 && seen[3] == 100 && seen[4] == 0,
                "Throttled progress emits first, delta, interval, clamped boundaries and ignores non-finite values.");
        }

        // UiLanguageResolver: normalization and OS fallback.
        verify(UiLanguageResolver.NormalizeUiLanguage(null) == UiLanguageResolver.Auto &&
            UiLanguageResolver.NormalizeUiLanguage("  ") == UiLanguageResolver.Auto &&
            UiLanguageResolver.NormalizeUiLanguage("EN") == UiLanguageResolver.EnUs &&
            UiLanguageResolver.NormalizeUiLanguage("en_gb") == UiLanguageResolver.EnUs &&
            UiLanguageResolver.NormalizeUiLanguage("zh_hk") == UiLanguageResolver.ZhCn &&
            UiLanguageResolver.NormalizeUiLanguage("zh-Hans-CN") == UiLanguageResolver.ZhCn &&
            UiLanguageResolver.NormalizeUiLanguage("fr-FR") == UiLanguageResolver.Auto,
            "UI language normalization accepts Chinese/English variants and returns auto for unknown values.");
        verify(UiLanguageResolver.ResolveEffectiveLanguage("auto", "zh-CN") == UiLanguageResolver.ZhCn &&
            UiLanguageResolver.ResolveEffectiveLanguage("auto", "en-GB") == UiLanguageResolver.EnUs &&
            UiLanguageResolver.ResolveEffectiveLanguage("en-US", "zh-CN") == UiLanguageResolver.EnUs &&
            UiLanguageResolver.ResolveEffectiveLanguage(null, "zh") == UiLanguageResolver.ZhCn,
            "Effective language follows explicit settings and falls back to OS culture.");

        // DisplayRefreshModeResolver: CCD fixed/boost and dynamic ceiling.
        {
            var fixedMode = DisplayRefreshModeResolver.ResolveFromCcd(DisplayRefreshModeResolver.PathActive, 60000, 1000, 120000, 1000, 120);
            verify(fixedMode is { RefreshRateHz: 60, BaseRefreshRateHz: 60, IsDynamicRefreshRate: false },
                "Fixed refresh rate prefers the active target rate over the panel ceiling.");
            var fallbackMode = DisplayRefreshModeResolver.ResolveFromCcd(DisplayRefreshModeResolver.PathActive, 0, 0, 0, 0, 75);
            verify(fallbackMode is { RefreshRateHz: 75, BaseRefreshRateHz: 75, IsDynamicRefreshRate: false },
                "Fixed refresh rate falls back to the GDI mode rate.");
            var boostMode = DisplayRefreshModeResolver.ResolveFromCcd(
                DisplayRefreshModeResolver.PathActive | DisplayRefreshModeResolver.PathBoostRefreshRate, 60000, 1000, 120000, 1000, 60);
            verify(boostMode is { RefreshRateHz: 120, BaseRefreshRateHz: 60, IsDynamicRefreshRate: true },
                "Boost refresh rate uses the panel ceiling and active base rate.");
            verify(DisplayRefreshModeResolver.ResolveDynamicCeilingHz([60, 120, 240], false, 60) == 240 &&
                DisplayRefreshModeResolver.ResolveDynamicCeilingHz([60, 75, 120], false, 60) == 120 &&
                DisplayRefreshModeResolver.ResolveDynamicCeilingHz([90, 120], false, 60) == 0 &&
                DisplayRefreshModeResolver.ResolveDynamicCeilingHz([90, 120], true, 120) == 120,
                "Dynamic ceiling prefers the largest supported double-rate pair, then the active dynamic rate.");
        }

        // QamKeyLearnValidator: rejections, acceptance and display formatting.
        verify(QamKeyLearnValidator.IsModifierVirtualKey(0x10) && QamKeyLearnValidator.IsModifierVirtualKey(0xA5) &&
            !QamKeyLearnValidator.IsModifierVirtualKey(0xA6) && QamKeyLearnValidator.IsSafeBareVirtualKey(0x70) &&
            QamKeyLearnValidator.IsSafeBareVirtualKey(0xE0) && !QamKeyLearnValidator.IsSafeBareVirtualKey(0x41),
            "Modifier and safe bare key classification matches the documented ranges.");
        verify(!QamKeyLearnValidator.TryValidateLearnedKey(0, 0, out _, out _) &&
            !QamKeyLearnValidator.TryValidateLearnedKey(0, 0x10, out _, out _) &&
            !QamKeyLearnValidator.TryValidateLearnedKey(0, 0x1B, out _, out _) &&
            !QamKeyLearnValidator.TryValidateLearnedKey(QamKeyLearnValidator.ModAlt, 0x73, out _, out _) &&
            !QamKeyLearnValidator.TryValidateLearnedKey(QamKeyLearnValidator.ModControl | QamKeyLearnValidator.ModAlt, 0x2E, out _, out _) &&
            !QamKeyLearnValidator.TryValidateLearnedKey(0, 0x41, out _, out _),
            "Unsafe shortcut bindings are rejected with the documented rules.");
        verify(QamKeyLearnValidator.TryValidateLearnedKey(QamKeyLearnValidator.ModControl, 0x41, out string combo, out _) && combo == "Ctrl + A" &&
            QamKeyLearnValidator.TryValidateLearnedKey(0, 0x71, out string bare, out _) && bare == "F2" &&
            QamKeyLearnValidator.FormatHotkeyDisplay(QamKeyLearnValidator.ModWin | QamKeyLearnValidator.ModAlt |
                QamKeyLearnValidator.ModControl | QamKeyLearnValidator.ModShift, 0x41) == "Ctrl + Alt + Shift + Win + A" &&
            QamKeyLearnValidator.FormatVirtualKeyName(0x13) == "Pause" &&
            QamKeyLearnValidator.FormatVirtualKeyName(0xB7) == "LaunchApp2",
            "Learned shortcut labels use Ctrl/Alt/Shift/Win order and stable key names.");
        // AccessibilityOskStateCleaner: removes only osk, preserves other entries and untouched input.
        verify(AccessibilityOskStateCleaner.RemoveOskFromConfiguration(null, out bool changedNull) == string.Empty && !changedNull &&
            AccessibilityOskStateCleaner.RemoveOskFromConfiguration("narrator,magnifier", out bool changedSame) == "narrator,magnifier" && !changedSame,
            "Empty or osk-free accessibility configuration is returned unchanged.");
        verify(AccessibilityOskStateCleaner.RemoveOskFromConfiguration("narrator, OSK ,, magnifier,osk", out bool changedRemoved) == "narrator,magnifier" && changedRemoved &&
            AccessibilityOskStateCleaner.RemoveOskFromConfiguration(" OSK ", out bool changedOnly) == string.Empty && changedOnly,
            "OSK tokens are removed case-insensitively while other entries are trimmed and kept.");

        // OskToggleStateGuard: cached visibility, auto-dismiss grace, close/open intents and suppression.
        {
            var guard = new OskToggleStateGuard();
            verify(!guard.CachedVisible && !guard.ShouldCloseFromSnapshot(10),
                "A fresh OSK guard neither reports visible nor requests a close.");
            guard.RecordSample(true, 100);
            verify(guard.CachedVisible && guard.ShouldCloseFromSnapshot(100),
                "A visible sample marks the OSK visible and requests close.");
            guard.RecordSample(false, 110);
            verify(!guard.CachedVisible && guard.ShouldCloseFromSnapshot(200, 550) && !guard.ShouldCloseFromSnapshot(700, 550),
                "Snapshot close honors the auto-dismiss grace window after a visible sample.");
            verify(guard.ShouldCloseWithLiveQuery(false, 300, 750),
                "Live query keeps requesting close within its grace window after auto-dismiss.");
            guard.BeginIntentionalClose(400);
            verify(!guard.CachedVisible && guard.ShouldCloseWithLiveQuery(false, 410),
                "An intentional close suppresses visibility refresh and still requests close.");
            guard.CompleteIntentionalClose(500, 350);
            guard.RecordSample(true, 600);
            bool suppressed = !guard.CachedVisible;
            guard.RecordSample(true, 900);
            verify(suppressed && guard.CachedVisible && guard.ShouldCloseWithLiveQuery(true, 900),
                "Post-close suppression blocks early visible samples, then later samples are accepted as visible.");
            var reopened = new OskToggleStateGuard();
            reopened.BeginIntentionalClose(100);
            reopened.BeginIntentionalOpen();
            reopened.RecordSample(true, 100);
            verify(reopened.CachedVisible && reopened.ShouldCloseFromSnapshot(100),
                "An intentional open clears the pending close and accepts visible samples immediately.");
        }
        // OskRawFallbackGuard: chord detection, leaked-OSK resolution, watchdog cooldown and reset.
        {
            var guard = new OskRawFallbackGuard();
            verify(!guard.ProcessRawKeyDown(OskRawFallbackGuard.VkControl, 100) &&
                guard.ProcessRawKeyDown(OskRawFallbackGuard.VkLWin, 250) &&
                !guard.ProcessRawKeyDown(OskRawFallbackGuard.VkRWin, 260) &&
                guard.ProcessRawKeyDown(OskRawFallbackGuard.VkRControl, 410),
                "Raw input detects a Ctrl+Win chord within 150 ms in either order and clears both sides.");
            var late = new OskRawFallbackGuard();
            verify(!late.ProcessRawKeyDown(OskRawFallbackGuard.VkControl, 0) &&
                !late.ProcessRawKeyDown(OskRawFallbackGuard.VkLWin, 151) &&
                late.ProcessRawKeyDown(OskRawFallbackGuard.VkRControl, 200),
                "A chord older than the configured window falls back to the most recent key press.");
            var fallback = new OskRawFallbackGuard();
            verify(fallback.EvaluateLeakedOskAction(100, 0) == LeakedOskResolution.DismissLegacyOskAndTriggerTabTip &&
                fallback.EvaluateLeakedOskAction(200, 0) == LeakedOskResolution.DismissLegacyOskOnly &&
                fallback.EvaluateLeakedOskAction(1000, 950) == LeakedOskResolution.DismissLegacyOskOnly &&
                fallback.EvaluateLeakedOskAction(800, 0) == LeakedOskResolution.DismissLegacyOskAndTriggerTabTip,
                "Leaked OSK resolves once per cooldown and defers to a recent keyboard-hook trigger.");
            verify(fallback.ShouldScheduleWatchdogCheck(100, 0) &&
                !fallback.ShouldScheduleWatchdogCheck(500, 100) &&
                fallback.ShouldScheduleWatchdogCheck(501, 100) &&
                fallback.TryClaimWatchdogReinstall(501, 100, false) &&
                !fallback.TryClaimWatchdogReinstall(600, 0, true) &&
                !fallback.ShouldScheduleWatchdogCheck(2500, 0) &&
                fallback.ShouldScheduleWatchdogCheck(3001, 0),
                "Watchdog scheduling and reinstall claims honor stale thresholds, uiAccess foregrounds and cooldown.");
            var reset = new OskRawFallbackGuard();
            reset.ProcessRawKeyDown(OskRawFallbackGuard.VkControl, 0);
            reset.EvaluateLeakedOskAction(100, 0);
            reset.Reset();
            verify(!reset.ProcessRawKeyDown(OskRawFallbackGuard.VkLWin, 50) &&
                reset.EvaluateLeakedOskAction(150, 0) == LeakedOskResolution.DismissLegacyOskAndTriggerTabTip,
                "Reset clears held chord keys and fallback cooldown state.");
        }
        // PhysicalOskChordTracker: physical/async chord interception and lifecycle.
        {
            var tracker = new PhysicalOskChordTracker();
            tracker.ProcessKeyEvent(PhysicalOskChordTracker.VkLControl, true, false, 0, false, true, false, false, 0);
            tracker.ProcessKeyEvent(PhysicalOskChordTracker.VkLWin, true, false, 0, false, true, false, false, 0);
            verify(tracker.IsCtrlWinActive(0) &&
                tracker.ProcessKeyEvent(PhysicalOskChordTracker.VkO, true, false, 0, false, true, false, false, 10) == PhysicalOskChordAction.SwallowKeyDownAndTrigger &&
                tracker.IsSwallowedODown &&
                tracker.ProcessKeyEvent(PhysicalOskChordTracker.VkO, true, false, 0, false, true, false, false, 20) == PhysicalOskChordAction.SwallowKeyDownRepeat &&
                tracker.ProcessKeyEvent(PhysicalOskChordTracker.VkO, false, true, 0, false, true, false, false, 30) == PhysicalOskChordAction.SwallowKeyUp &&
                !tracker.IsSwallowedODown &&
                tracker.ProcessKeyEvent(PhysicalOskChordTracker.VkO, false, true, 0, false, true, false, false, 40) == PhysicalOskChordAction.PassThrough,
                "Physical OSK chord intercepts O down, keeps repeats swallowed, then swallows exactly one key-up.");
            var asyncChord = new PhysicalOskChordTracker();
            verify(asyncChord.ProcessKeyEvent(PhysicalOskChordTracker.VkO, true, false, 0, true, true, true, true, 50) == PhysicalOskChordAction.SwallowKeyDownAndTrigger &&
                asyncChord.ProcessKeyEvent(PhysicalOskChordTracker.VkO, true, false, 0, false, true, true, true, 60) == PhysicalOskChordAction.SwallowKeyDownRepeat,
                "Async modifier state and injected events still trigger the chord and repeat swallow.");
            var pass = new PhysicalOskChordTracker();
            verify(pass.ProcessKeyEvent(PhysicalOskChordTracker.VkO, true, false, 0, false, false, true, true, 70) == PhysicalOskChordAction.PassThrough &&
                !pass.IsSwallowedODown,
                "Disabled interception passes new presses through without swallowing them.");
            var synthetic = new PhysicalOskChordTracker();
            synthetic.ProcessKeyEvent(PhysicalOskChordTracker.VkLControl, true, false, PhysicalOskChordTracker.SyntheticChordBreakExtraInfo, false, true, false, false, 0);
            synthetic.ProcessKeyEvent(PhysicalOskChordTracker.VkLWin, true, false, 0, false, true, false, false, 0);
            verify(!synthetic.IsCtrlWinActive(0) &&
                synthetic.ProcessKeyEvent(PhysicalOskChordTracker.VkO, true, false, PhysicalOskChordTracker.SyntheticChordBreakExtraInfo, false, true, true, true, 0) == PhysicalOskChordAction.PassThrough,
                "Synthetic chord-break events never change modifier state or trigger interception.");
            var expiry = new PhysicalOskChordTracker();
            expiry.ProcessKeyEvent(PhysicalOskChordTracker.VkLControl, true, false, 0, false, true, false, false, 0);
            expiry.ProcessKeyEvent(PhysicalOskChordTracker.VkLWin, true, false, 0, false, true, false, false, 10);
            verify(expiry.IsCtrlWinActive(4000) && !expiry.IsCtrlWinActive(4001),
                "Stale modifiers expire strictly after the 4000 ms timeout.");
            var forget = new PhysicalOskChordTracker();
            forget.ProcessKeyEvent(PhysicalOskChordTracker.VkLControl, true, false, 0, false, true, false, false, 0);
            forget.ProcessKeyEvent(PhysicalOskChordTracker.VkLWin, true, false, 0, false, true, false, false, 0);
            forget.Reset();
            verify(!forget.IsCtrlWinActive(1),
                "Reset clears every tracked modifier.");
        }

        // MenuButtonSignalParser: GPD HID report parsing, raw F13 matching and diagnostic report.
        {
            byte[] report = new byte[9];
            report[0] = GpdVendorHidMenuParser.ReportId;
            report[1] = GpdVendorHidMenuParser.MagicA5;
            report[8] = GpdVendorHidMenuParser.MenuHidUsageF13;
            verify(GpdVendorHidMenuParser.TryExtractMenuKeyByte(report, out byte extracted) && extracted == 0x68 &&
                !GpdVendorHidMenuParser.TryExtractMenuKeyByte(new byte[8], out _),
                "GPD vendor HID parser requires 9 bytes, report id, known magic and returns byte 8.");
            report[1] = GpdVendorHidMenuParser.MagicB4;
            var menuParser = new GpdVendorHidMenuParser();
            verify(menuParser.ProcessReport(report) && !menuParser.ProcessReport(report),
                "Menu key detection reports only the rising edge and suppresses held reports.");
            menuParser.Reset();
            report[8] = 0;
            verify(!menuParser.ProcessReport(report),
                "A released key report clears the held state.");
            verify(RawKeyboardMenuMatcher.IsF13KeyDown(RawKeyboardMenuMatcher.VkF13, 0, 0) &&
                RawKeyboardMenuMatcher.IsF13KeyDown(0x00FF, RawKeyboardMenuMatcher.ScanF13, 0) &&
                !RawKeyboardMenuMatcher.IsF13KeyDown(RawKeyboardMenuMatcher.VkF13, 0, RawKeyboardMenuMatcher.RiKeyBreak) &&
                !RawKeyboardMenuMatcher.IsF13KeyDown(0x00FF, 0x65, 0),
                "Raw input matches F13 directly or the unmapped extended scancode, ignoring key-break flags.");
            var session = new KeyCaptureDiagnosticSession(1000);
            session.Record(1150, "CH", "summary", "01", true);
            session.Record(900, "CH", "early", "", false);
            var env = new KeyCaptureEnvironmentInfo(true, true, 0, true, "dev", "", "XInput", 1, false, false, false, "1.0", "2.0", true, false);
            var built = session.BuildReport(env, 2000);
            verify(built.Events.Count == 2 && built.Events[0].OffsetMs == 150 && built.Events[1].OffsetMs == 0 &&
                built.CopyableReport.Contains("抓包时长: 2000 ms | 捕获事件数: 2") &&
                built.CopyableReport.Contains("CH") && built.CopyableReport.Contains("RAW=01") &&
                built.CopyableReport.Contains("[可触发侧栏]") && built.CopyableReport.Contains("XInput"),
                "Diagnostic session keeps insertion order, clamps negative offsets and renders the report format.");
        }
    }
}