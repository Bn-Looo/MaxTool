using System.Text.Json;
using MaxTool.App.Native;
using MaxTool.Core.Config;
using MaxTool.Core.Models;

internal static class AppearanceAndLocalChecks
{
    internal static void Run(string root, Action<bool, string> verify)
    {
        string exercise = Path.Combine(root, "profile-roundtrip");
        Directory.CreateDirectory(exercise);
        var destination = new SettingsStore(exercise);
        AppSettings target = destination.Load();
        target.CurrentTdpWatts = 56;
        target.OverlayRenderer = "rtss";
        target.OverlayLevel = 3;
        target.BackgroundImagePath = "existing-only.png";
        var source = new AppSettings
        {
            UiTheme = "frost", UiLayout = "cockpit", UiLanguage = "en-US",
            NoticeStyle = "contrast", NoticePosition = "top-left", NoticeDurationMs = 9999,
            OverlayPosition = "top-right", OverlayOpacity = 0.25, OverlayBgOpacity = 0.25,
            OverlayTextColor = "#af4455", OverlayTextScale = 1.75, OverlaySeparator = "space",
            OverlayFontFamily = "mono", OverlayRenderer = "native", OverlayLevel = 4,
            BackgroundImagePath = @"C:\another-profile\private.png", CurrentTdpWatts = 98,
            RunAsAdministrator = false
        };

        string text = LegacyAppearanceImport.ExportProfile(source);
        using (var doc = JsonDocument.Parse(text))
        {
            var data = doc.RootElement.GetProperty("appearance");
            verify(doc.RootElement.GetProperty("format").GetString() == "maxtool-appearance/v1" &&
                doc.RootElement.EnumerateObject().Count() == 2 && data.EnumerateObject().Count() == 13 &&
                data.GetProperty("noticeDurationMs").GetInt32() == 9999 &&
                data.GetProperty("overlayOpacity").GetDouble() == 0.25 &&
                !text.Contains("private", StringComparison.Ordinal) && !text.Contains("overlayLevel", StringComparison.OrdinalIgnoreCase) &&
                !text.Contains("renderer", StringComparison.OrdinalIgnoreCase) && !text.Contains("Tdp", StringComparison.OrdinalIgnoreCase),
                "Export is versioned 13-scalar data; it excludes paths, devices, status and hardware values.");
        }

        var clock = new FixtureClock();
        var service = new LegacyAppearanceImport(root, clock);
        var first = service.PreviewProfile(target, text);
        verify(first is { SourceName: "MaxTool", Status: "ready", Token.Length: 48 } && first.Changes.Count == 13 &&
            target.UiTheme == "aurora" && !File.Exists(destination.SettingsFilePath),
            "A shipped style is previewed as 13 explicit edits with no filesystem write.");
        verify(service.Apply(target, first.Token, () => destination.Save(target)).Status == "applied",
            "Applying the approved theme uses the official settings persistence route.");
        var saved = destination.Load();
        verify(saved.UiTheme == "frost" && saved.UiLayout == "cockpit" && saved.UiLanguage == "en-US" &&
            saved.NoticeStyle == "contrast" && saved.NoticePosition == "top-left" && saved.NoticeDurationMs == 9999 &&
            saved.OverlayPosition == "top-right" && saved.OverlayOpacity == 0.25 && saved.OverlayBgOpacity == 0.25 &&
            saved.OverlayTextColor == "#AF4455" && saved.OverlayTextScale == 1.75 &&
            saved.OverlaySeparator == "space" && saved.OverlayFontFamily == "mono" &&
            saved.CurrentTdpWatts == 56 && saved.OverlayRenderer == "rtss" && saved.OverlayLevel == 3 &&
            saved.BackgroundImagePath == "existing-only.png",
            "Full profile round-trip reads back every approved scalar and preserves unrelated settings.");
        verify(service.PreviewProfile(saved, text) is { Status: "no_changes", Token: null } &&
            service.Apply(target, first.Token, Unexpected).Status == "expired",
            "A matching profile asks for no permission; a consumed token cannot apply twice.");

        string Single(string inner) => "{\"format\":\"maxtool-appearance/v1\",\"appearance\":{" + inner + "}}";
        var approveFrost = Single("\"uiTheme\":\"aurora\"");
        var later = service.PreviewProfile(target, approveFrost);
        target.UiTheme = "sakura-gold";
        verify(service.Apply(target, later.Token, Unexpected).Status == "changed" &&
            target.UiTheme == "sakura-gold" && destination.Load().UiTheme == "frost",
            "An intervening appearance edit invalidates the ready style rather than replacing the newer choice.");
        var persistFail = service.PreviewProfile(target, approveFrost);
        verify(service.Apply(target, persistFail.Token, () => throw new IOException("fixture")).Status == "failed" &&
            target.UiTheme == "sakura-gold" && destination.Load().UiTheme == "frost" &&
            service.Apply(target, persistFail.Token, Unexpected).Status == "expired",
            "A failed style write rolls back current values and consumes the one-shot token.");
        var dismiss = service.PreviewProfile(target, approveFrost);
        service.Dismiss(dismiss.Token);
        verify(service.Apply(target, dismiss.Token, Unexpected).Status == "expired",
            "Closing the style review revokes that preview without exposing its source.");
        var old = service.PreviewProfile(target, approveFrost);
        var current = service.PreviewProfile(target, Single("\"uiTheme\":\"frost\""));
        verify(old.Token != current.Token && service.Apply(target, old.Token, Unexpected).Status == "expired",
            "A newly pasted style invalidates the prior style ticket.");
        clock.Advance(TimeSpan.FromMinutes(3));
        verify(service.Apply(target, current.Token, Unexpected).Status == "expired", "A pasted style ticket expires.");
        var pending = service.PreviewProfile(target, approveFrost);
        verify(service.PreviewProfile(target, null) is { Status: "invalid", Token: null } &&
            service.Apply(target, pending.Token, Unexpected).Status == "expired",
            "A rejected replacement preview cannot leave an older style ticket live.");

        foreach (var invalid in new (string Text, string Case)[]
        {
            ("""{"format":"maxtool-appearance/v2","appearance":{"uiTheme":"frost"}}""", "unknown version"),
            ("""{"uiTheme":"frost"}""", "legacy JSON as portable profile"),
            ("""{"format":"maxtool-appearance/v1","appearance":[]}""", "array instead of data object"),
            ("""{"format":"maxtool-appearance/v1","appearance":{"uiTheme":"frost"},"extra":false}""", "extra envelope key"),
            ("""{"format":"maxtool-appearance/v1","appearance":{"uiTheme":"frost"},"appearance":{"uiTheme":"aurora"}}""", "duplicate envelope key"),
            (Single(""), "empty appearance"),
            (Single("\"uiTheme\":\"frost\",\"uiTheme\":\"aurora\""), "duplicate appearance key"),
            (Single("\"UiTheme\":\"frost\""), "incorrect key casing"),
            (Single("\"uiTheme\":\"frost\",\"currentTdpWatts\":100"), "unsupported hardware mixed with valid data"),
            (Single("\"backgroundImagePath\":\"https://example.invalid/p.png\""), "image or URL"),
            (Single("\"plugin\":\"fake.dll\""), "plugin payload"),
            (Single("\"uiTheme\":\"--hd-window-backdrop:css\""), "literal CSS"),
            (Single("\"uiTheme\":\"\\ud800\""), "invalid escape"),
            (Single("\"overlayOpacity\":\"0.25\""), "numeric string"),
            (Single("\"noticeDurationMs\":15001"), "out-of-range time"),
            (Single("\"overlayOpacity\":1e999"), "non-finite opacity"),
            (Single("\"overlayTextColor\":\"#1234567\""), "malformed color"),
            (new string('x', LegacyAppearanceImport.ProfileMaxBytes + 1), "over character limit"),
            (Single("\"uiTheme\":\"" + new string('é', 4500) + "\""), "over UTF-8 byte limit")
        })
        {
            verify(service.PreviewProfile(target, invalid.Text) is { Status: "invalid", Token: null, Changes.Count: 0 } &&
                target.CurrentTdpWatts == 56 && target.OverlayRenderer == "rtss", $"Pasted style rejects {invalid.Case}.");
        }

        CheckBackdrop(verify);

        var report = OptiCompatCatalog.Inspect(new GameEntry
        {
            Architecture = PeArchitecture.Unknown,
            MainExecutablePath = @"\\fixture.invalid\do-not-read.exe",
            Title = "Any invented title"
        });
        verify(report.Status == "reference" && report.ProxyDll.Length == 0 && report.FgInput.Length == 0 &&
            report.Checks.Select(x => x.Key).SequenceEqual(["antiCheat", "architecture", "directory", "components", "registration"]) &&
            report.Checks.All(x => x.Status == "unconfirmed") && !report.NextStep.Contains("fixture.invalid", StringComparison.Ordinal),
            "A blank or unresolved game returns five unknown checks, without probing the supplied path or inventing support.");
        string hiddenPath = @"\\fixture.invalid\private\p.dll";
        var actual = new GameEntry
        {
            Architecture = PeArchitecture.X64, TargetRenderDirectory = @"\\fixture.invalid\no-directory-probes",
            MainExecutablePath = @"\\fixture.invalid\do-not-read.exe", IsWritable = true,
            NativeUpscalers = new() { HasXeSs = true, HasFsr = true, DetectedDlls = [hiddenPath] },
            Injection = new() { IsInjected = true, ProxyDllName = hiddenPath, LastLogSnippet = "secret marker" }
        };
        var observations = OptiCompatCatalog.Inspect(actual);
        verify(observations.Status == "installed" && observations.ProxyDll.Length == 0 &&
            observations.Checks.Count(x => x.Status == "observed") == 4 &&
            observations.Checks.Single(x => x.Key == "components").Detail.Contains("FSR、XeSS", StringComparison.Ordinal) &&
            observations.Checks.All(x => !x.Detail.Contains("fixture.invalid", StringComparison.Ordinal) &&
                !x.Detail.Contains("secret marker", StringComparison.Ordinal)),
            "Registered and scanned facts remain separate; paths and raw log excerpts never enter the checklist.");
        actual.NativeUpscalers = new() { DetectedDlls = [hiddenPath] };
        actual.IsWritable = false;
        actual.Injection.ProxyDllName = "dxgi.dll";
        actual.AntiCheat.DetectedSystems.Add("test signal without a flag");
        var blocked = OptiCompatCatalog.Inspect(actual);
        verify(blocked.Status == "not_working" && blocked.ProxyDll.Length == 0 &&
            blocked.Checks.Single(x => x.Key == "antiCheat").Status == "restricted" &&
            blocked.Checks.Single(x => x.Key == "directory").Status == "restricted" &&
            blocked.Checks.Single(x => x.Key == "components").Status == "observed" &&
            blocked.Checks.Single(x => x.Key == "components").Detail.Contains("未分类", StringComparison.Ordinal) &&
            !blocked.NextStep.Contains("dxgi.dll", StringComparison.OrdinalIgnoreCase),
            "Risk evidence outranks registered metadata; blocked cases never present a proxy as the next step.");
    }

    private static void CheckBackdrop(Action<bool, string> verify)
    {
        string[] light = ["frost", "liquid-light", "sakura-gold", "oat-honey", "cocoa-light", "glass-light"];
        string?[] dark = ["aurora", "liquid-dark", "cyber-cyan", "crimson-forge", "nebula-violet",
            "emerald-tactical", "glass-dark", "unknown", null];
        verify(light.All(theme => UiThemeCatalog.ResolveBackdropMode(theme) == WindowBackdropMode.AcrylicLight) &&
            dark.All(theme => UiThemeCatalog.ResolveBackdropMode(theme) == WindowBackdropMode.AcrylicDark),
            "Every built-in theme and established light/dark fallback keeps its prior window backdrop.");
#pragma warning disable CS0618 // Explicit legacy ABI regression.
        verify(UiThemeCatalog.ResolveBackdropMode("frost", new Dictionary<string, string> { ["--hd-window-backdrop"] = "none" }) ==
            WindowBackdropMode.AcrylicLight && UiThemeCatalog.ResolveBackdropMode("aurora",
                new Dictionary<string, string> { ["--hd-window-backdrop"] = "mica-light" }) == WindowBackdropMode.AcrylicDark,
            "The legacy public overload still resolves but cannot use external theme dictionaries.");
#pragma warning restore CS0618
    }

    private static void Unexpected() => throw new InvalidOperationException("Synthetic fixture must not persist.");
}
