using MaxTool.App.Native;
using MaxTool.Core.Config;
using MaxTool.Core.Models;

const string ScratchPrefix = "MaxTool-compatibility-tests-";
string parent = Path.GetFullPath(Path.GetTempPath());
string root = Path.GetFullPath(Path.Combine(parent, ScratchPrefix + Guid.NewGuid().ToString("N")));
if (Directory.Exists(root) || !string.Equals(Path.GetDirectoryName(root), Path.TrimEndingDirectorySeparator(parent),
        StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(root).StartsWith(ScratchPrefix, StringComparison.Ordinal))
    throw new InvalidOperationException("Unexpected fixture root.");

Directory.CreateDirectory(root);
int assertions = 0;
string legacy = Path.Combine(root, "Max3-Tool");
string json = Path.Combine(legacy, "settings.json");
string destination = Path.Combine(root, "MaxTool-profile");
var clock = new FixtureClock();
var migration = new LegacyAppearanceImport(root, clock);
var store = new SettingsStore(destination);
var settings = store.Load();

void Verify(bool passed, string name)
{
    if (!passed)
        throw new InvalidOperationException(name);
    assertions++;
    Console.WriteLine($"[PASS] {name}");
}

try
{
    Verify(migration.Preview(settings).Status == "absent" && !File.Exists(store.SettingsFilePath),
        "No old settings: no writable ticket and no new settings file.");

    Directory.CreateDirectory(legacy);
    Directory.CreateDirectory(Path.Combine(legacy, "plugins"));
    File.WriteAllText(Path.Combine(legacy, "plugins", "do-not-import.txt"), "fixture");
    string input = """
        {
          "UiTheme": "glass-light",
          "uiLayout": "cockpit",
          "uiLanguage": "en_us",
          "noticeStyle": "contrast",
          "runAsAdministrator": false,
          "currentTdpWatts": 99,
          "backgroundAutoInjectEnabled": true,
          "backgroundImagePath": "do-not-import",
          "privateValue": "not disclosed"
        }
        """;
    File.WriteAllText(json, input, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    byte[] original = File.ReadAllBytes(json);

    var approval = migration.Preview(settings);
    Verify(approval is { Status: "ready", SourceName: "Max3-Tool", Token: { Length: 48 } } && approval.Changes.Count == 4,
        "Recognized settings include four appearance deltas and a one-time ticket.");
    Verify(approval.Changes.Select(change => change.Key).SequenceEqual(["uiTheme", "uiLayout", "uiLanguage", "noticeStyle"]),
        "No unrecognized, hardware, external-file or elevated-startup values enter the preview.");
    Verify(!File.Exists(store.SettingsFilePath) && settings.UiTheme == UiThemeCatalog.Aurora,
        "Preview is read-only for current settings and persisted profile.");
    Verify(migration.Apply(settings, "unknown", () => throw new InvalidOperationException()).Status == "expired",
        "A wrong ticket cannot write or consume the correct approval.");

    bool previousElevation = settings.RunAsAdministrator;
    int previousTdp = settings.CurrentTdpWatts;
    var result = migration.Apply(settings, approval.Token, () => store.Save(settings));
    var saved = store.Load();
    Verify(result.Status == "applied" && result.Changes.Count == 4 &&
        saved.UiTheme == UiThemeCatalog.LiquidLight && saved.UiLayout == "cockpit" &&
        saved.UiLanguage == "en-US" && saved.NoticeStyle == NoticeStyleCatalog.Contrast,
        "Explicit approval persists only validated current MaxTool appearance options.");
    Verify(saved.RunAsAdministrator == previousElevation && saved.CurrentTdpWatts == previousTdp &&
        !saved.BackgroundAutoInjectEnabled && saved.BackgroundImagePath.Length == 0,
        "Unsafe and unrelated values are preserved.");
    Verify(File.ReadAllBytes(json).SequenceEqual(original) && !Directory.Exists(Path.Combine(destination, "plugins")),
        "Old file bytes and executable plugin directories are left alone.");
    Verify(migration.Apply(settings, approval.Token, () => throw new InvalidOperationException()).Status == "expired",
        "A used ticket cannot be replayed.");
    Verify(migration.Preview(settings) is { Status: "no_changes", Token: null },
        "Identical values do not create an approval.");

    string otherLegacy = Path.Combine(root, "HandheldOpti");
    Directory.CreateDirectory(otherLegacy);
    File.WriteAllText(Path.Combine(otherLegacy, "settings.json"), """{"uiTheme":"frost"}""");
    Verify(migration.Preview(settings) is { Status: "no_changes", SourceName: "Max3-Tool" },
        "A valid Max3-Tool profile does not silently fall back to a different legacy source.");
    File.Delete(json);
    var fallback = migration.Preview(settings);
    Verify(fallback is { Status: "ready", SourceName: "HandheldOpti" },
        "A previously recognized legacy root remains usable if Max3-Tool is absent.");
    migration.Dismiss(fallback.Token);
    File.Delete(Path.Combine(otherLegacy, "settings.json"));

    File.WriteAllText(json, """{"uiTheme":"frost"}""");
    var staleSource = migration.Preview(settings);
    File.WriteAllText(json, """{"uiTheme":"aurora"}""");
    Verify(migration.Apply(settings, staleSource.Token, () => throw new InvalidOperationException()).Status == "changed" &&
        settings.UiTheme == UiThemeCatalog.LiquidLight, "Changed legacy contents invalidate older confirmations.");

    var malformedSource = migration.Preview(settings);
    File.WriteAllText(json, """{"uiTheme":"\ud800"}""");
    Verify(migration.Apply(settings, malformedSource.Token, () => throw new InvalidOperationException()).Status == "changed",
        "A source that becomes malformed invalidates approval without an exception or write.");
    File.WriteAllText(json, """{"uiTheme":"aurora"}""");

    var staleLocal = migration.Preview(settings);
    settings.UiTheme = UiThemeCatalog.SakuraGold;
    Verify(migration.Apply(settings, staleLocal.Token, () => throw new InvalidOperationException()).Status == "changed" &&
        store.Load().UiTheme == UiThemeCatalog.LiquidLight, "A later edit to an affected setting invalidates the approval.");

    var fail = migration.Preview(settings);
    Verify(migration.Apply(settings, fail.Token, () => throw new IOException("fixture")).Status == "failed" &&
        settings.UiTheme == UiThemeCatalog.SakuraGold &&
        store.Load().UiTheme == UiThemeCatalog.LiquidLight, "Persistence failure rolls back the in-memory change.");

    var dismissed = migration.Preview(settings);
    migration.Dismiss(dismissed.Token);
    Verify(migration.Apply(settings, dismissed.Token, () => throw new InvalidOperationException()).Status == "expired",
        "Closing the review revokes its ticket.");

    var replaced = migration.Preview(settings);
    var timer = migration.Preview(settings);
    Verify(migration.Apply(settings, replaced.Token, () => throw new InvalidOperationException()).Status == "expired",
        "A replacement preview cannot be applied from the old dialog.");
    clock.Advance(TimeSpan.FromMinutes(3));
    Verify(migration.Apply(settings, timer.Token, () => throw new InvalidOperationException()).Status == "expired",
        "Unconfirmed migration expires.");

    foreach (string invalid in new[]
    {
        "{\"uiTheme\":", "[]", """{"uiTheme":"custom-old-skin","runAsAdministrator":false}""",
        """{"uiTheme":"aurora","UiTheme":"frost"}""", """{"uiTheme":{"bad":"shape"}}""",
        """{"uiTheme":"\ud800"}""", """{"\ud800":"unknown","uiTheme":"frost"}""",
        """{"uiLanguage":"en-!link"}"""
    })
    {
        File.WriteAllText(json, invalid);
        Verify(migration.Preview(settings) is { Status: "invalid", Token: null }, "Invalid or unsupported input fails closed.");
    }

    using (var large = File.Create(json))
        large.SetLength(2 * 1024 * 1024 + 1);
    Verify(migration.Preview(settings).Status == "invalid", "Oversized legacy settings fail closed.");

    File.Delete(json);
    string unrelated = Path.Combine(root, "unrelated.json");
    File.WriteAllText(unrelated, """{"uiTheme":"frost"}""");
    bool linkCreated = false;
    try
    {
        File.CreateSymbolicLink(json, unrelated);
        linkCreated = true;
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
    {
        Console.WriteLine($"[SKIP] Symbolic links unavailable on this account: {ex.GetType().Name}.");
    }
    if (linkCreated)
    {
        try
        {
            Verify(migration.Preview(settings).Status == "invalid" && File.Exists(unrelated),
                "Legacy settings symlink is refused, without following its target.");
        }
        finally { File.Delete(json); }
    }

    var game = new GameEntry { Architecture = PeArchitecture.X64, MainExecutablePath = "fixture.exe" };
    Verify(OptiCompatCatalog.Inspect(game) is { Status: "reference", ProxyDll: "", FgInput: "" },
        "A recognized executable does not earn an untested proxy recommendation.");
    game.NativeUpscalers.HasDlssG = true;
    Verify(OptiCompatCatalog.Inspect(game) is { Status: "reference", ProxyDll: "", FgInput: "dlssg" },
        "Detection labels a local DLSS-G file without claiming verified compatibility.");
    game.Injection.IsInjected = true;
    game.Injection.ProxyDllName = "dxgi.dll";
    Verify(OptiCompatCatalog.Inspect(game) is { Status: "installed", ProxyDll: "dxgi.dll", FgInput: "" },
        "An existing registered proxy is displayed as installed, not running.");
    game.Injection.ProxyDllName = @"C:\private\dxgi.dll";
    Verify(OptiCompatCatalog.Inspect(game).ProxyDll.Length == 0, "An invalid proxy display path is suppressed.");
    game.AntiCheat.RiskLevel = AntiCheatRiskLevel.Warning;
    Verify(OptiCompatCatalog.Inspect(game) is { Status: "not_working", ProxyDll: "", FgInput: "" },
        "An anti-cheat warning outranks a prior install or input suggestion.");
    game.AntiCheat.RiskLevel = AntiCheatRiskLevel.None;
    game.Architecture = PeArchitecture.X86;
    Verify(OptiCompatCatalog.Inspect(game) is { Status: "not_working", ProxyDll: "" },
        "32-bit target never receives a 64-bit recommendation.");
    game.Architecture = PeArchitecture.X64;
    game.Injection.IsInjected = false;
    game.IsWritable = false;
    Verify(OptiCompatCatalog.Inspect(game) is { Status: "caution", ProxyDll: "" },
        "A read-only game path is not recommended for installing a proxy.");

    string style = """
        {
          "noticePosition":"top-left", "noticeDurationMs":4200,
          "overlayPosition":"top-right","overlayOpacity":0.64,"overlayBgOpacity":0,
          "overlayTextColor":"#abc123","overlayTextScale":1.4,
          "overlaySeparator":"dash","overlayFontFamily":"mono",
          "OverlayLevel":5, "OverlayRenderer":"rtss", "RtssFpsLimit":120,
          "BackgroundImagePath":"not imported", "PreferredOskMode":"osk"
        }
        """;
    File.WriteAllText(json, style);
    var stylePreview = migration.Preview(settings);
    Verify(stylePreview is { Status: "ready" } && stylePreview.Changes.Count == 9 &&
        stylePreview.Changes.All(c => c.Key.StartsWith("overlay", StringComparison.Ordinal) ||
            c.Key.StartsWith("notice", StringComparison.Ordinal)) &&
        stylePreview.Changes.Single(c => c.Key == "overlayOpacity").After == "0.64",
        "Expansion previews nine verified HUD and notification values with culture-invariant receipts.");
    var styleApply = migration.Apply(settings, stylePreview.Token, () => store.Save(settings));
    var appearance = store.Load();
    Verify(styleApply.Status == "applied" && appearance.NoticePosition == "top-left" && appearance.NoticeDurationMs == 4200 &&
        appearance.OverlayPosition == "top-right" && appearance.OverlayOpacity == 0.64 && appearance.OverlayBgOpacity == 0.0 &&
        appearance.OverlayTextColor == "#ABC123" && appearance.OverlayTextScale == 1.4 &&
        appearance.OverlaySeparator == "dash" && appearance.OverlayFontFamily == "mono" && File.ReadAllText(json) == style,
        "Confirmed appearance preferences run through MaxTool settings storage; original file bytes are unchanged.");
    Verify(appearance.OverlayLevel == 0 && appearance.OverlayRenderer == "native" && appearance.RtssFpsLimit == 0 &&
        appearance.BackgroundImagePath.Length == 0 && appearance.PreferredOskMode == "tabtip",
        "Renderer/activation, executable paths, OS shortcuts, and external controls are outside the import.");
    File.WriteAllText(json, """
        {"noticePosition":"unknown","noticeDurationMs":599,"overlayPosition":"not-a-position","overlayOpacity":"0.4",
         "overlayBgOpacity":5,"overlayTextColor":"#aa[123","overlayTextScale":100,"overlaySeparator":"unknown",
         "overlayFontFamily":"C:\\Private\\Some Font","runAsAdministrator":false}
        """);
    Verify(migration.Preview(settings) is { Status: "invalid", Token: null },
        "Invalid types, ranges, colors, routes and local font paths cannot enter a migration approval.");
    int suiteFailures = 0;
    void RunSuite(string suiteName, Action run)
    {
        try
        {
            run();
        }
        catch (Exception ex)
        {
            suiteFailures++;
            Console.Error.WriteLine($"[FAIL] {suiteName}: {ex.Message}");
        }
    }

    RunSuite("RuntimeIsolationChecks", () => RuntimeIsolationChecks.Run(Verify));
    RunSuite("AppearanceAndLocalChecks", () => AppearanceAndLocalChecks.Run(root, Verify));
    RunSuite("CoreRewriteBatch1Checks", () => CoreRewriteBatch1Checks.Run(Verify));
    RunSuite("CoreRewriteBatch4Checks", () => CoreRewriteBatch4Checks.Run(Verify));
    RunSuite("CoreRewriteBatch5Checks", () => CoreRewriteBatch5Checks.Run(Verify));
    RunSuite("CoreRewriteBatch6Checks", () => CoreRewriteBatch6Checks.Run(Verify));
    RunSuite("CoreRewriteBatch7Checks", () => CoreRewriteBatch7Checks.Run(Verify));
    RunSuite("CoreRewriteBatch8Checks", () => CoreRewriteBatch8Checks.Run(Verify));
    RunSuite("CoreRewriteBatch9Checks", () => CoreRewriteBatch9Checks.Run(Verify));
    RunSuite("CoreRewriteBatch10Checks", () => CoreRewriteBatch10Checks.Run(Verify));
    RunSuite("CoreRewriteBatch11Checks", () => CoreRewriteBatch11Checks.Run(Verify));
    RunSuite("CoreRewriteBatch12Checks", () => CoreRewriteBatch12Checks.Run(Verify));
    RunSuite("CoreRewriteBatch16Checks", () => CoreRewriteBatch16Checks.Run(Verify));
    RunSuite("CoreRewriteBatch17Checks", () => CoreRewriteBatch17Checks.Run(Verify));
    RunSuite("CoreRewriteBatch18Checks", () => CoreRewriteBatch18Checks.Run(Verify));
    RunSuite("CoreRewriteBatch20Checks", () => CoreRewriteBatch20Checks.Run(Verify));
    RunSuite("CoreRewriteBatch21Checks", () => CoreRewriteBatch21Checks.Run(Verify));
    RunSuite("CoreRewriteBatch22Checks", () => CoreRewriteBatch22Checks.Run(Verify));
    RunSuite("CoreRewriteBatch23Checks", () => CoreRewriteBatch23Checks.Run(Verify));
    RunSuite("CoreRewriteBatch24Checks", () => CoreRewriteBatch24Checks.Run(Verify));
    RunSuite("CoreRewriteBatch25Checks", () => CoreRewriteBatch25Checks.Run(Verify));

    Console.WriteLine($"Verified {assertions} assertions; suiteFailures={suiteFailures} (temporary fixtures only).");
    if (suiteFailures > 0) Environment.ExitCode = 1;
}
finally
{
    if (Directory.Exists(root) && !File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
        Directory.Delete(root, recursive: true);
}

sealed class FixtureClock : TimeProvider
{
    private long _timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _timestamp;
    public void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;
}
