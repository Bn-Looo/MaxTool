using MaxTool.Core.Components;
using MaxTool.Core.Config;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;
using MaxTool.Core.Process;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch8Checks
{
    public static void Run(Action<bool, string> verify)
    {
        var scratch = Path.Combine(Path.GetTempPath(), "MaxTool-rewrite8-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            EligibilityChecks(scratch, verify);
            DiagnosticChecks(scratch, verify);
            PowerChecks(verify);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
    }

    private static GameEntry EligibleGame() => new()
    {
        Id = "steam:100",
        Title = "Eligible",
        IsWritable = true,
        Architecture = PeArchitecture.X64,
        NativeUpscalers = new UpscalerCapabilities { HasDlss = true },
    };

    private static void EligibilityChecks(string scratch, Action<bool, string> verify)
    {
        var settings = new AppSettings();
        verify(BackgroundAutoInjector.IsEligibleForAutoPreInject(EligibleGame(), settings),
            "Auto pre-inject accepts a writable x64 game with a known upscaler hook.");

        var blocked = new List<GameEntry>();
        var injected = EligibleGame();
        injected.Injection.IsInjected = true;
        blocked.Add(injected);
        var running = EligibleGame();
        running.IsCurrentlyRunning = true;
        blocked.Add(running);
        var locked = EligibleGame();
        locked.IsWritable = false;
        blocked.Add(locked);
        var x86 = EligibleGame();
        x86.Architecture = PeArchitecture.X86;
        blocked.Add(x86);
        var cheat = EligibleGame();
        cheat.AntiCheat.HasAntiCheat = true;
        blocked.Add(cheat);
        var excluded = EligibleGame();
        excluded.AutoInjectExcluded = true;
        blocked.Add(excluded);
        var noHook = EligibleGame();
        noHook.NativeUpscalers = new UpscalerCapabilities();
        blocked.Add(noHook);
        var frameGenOnly = EligibleGame();
        frameGenOnly.NativeUpscalers = new UpscalerCapabilities { HasDlssG = true };
        blocked.Add(frameGenOnly);
        verify(blocked.All(game => !BackgroundAutoInjector.IsEligibleForAutoPreInject(game, settings)),
            "Auto pre-inject rejects injected, running, locked, x86, anti-cheat, excluded, hookless and frame-gen-only games.");

        var excludedSettings = new AppSettings();
        excludedSettings.ExcludedGameIds.Add("STEAM:100");
        verify(!BackgroundAutoInjector.IsEligibleForAutoPreInject(EligibleGame(), excludedSettings),
            "Excluded game ids match case-insensitively.");

        var variants = new List<GameEntry>();
        foreach (var flag in new[] { 0, 1, 2, 3 })
        {
            var game = EligibleGame();
            game.NativeUpscalers = new UpscalerCapabilities
            {
                HasDlss = flag == 0,
                HasXeSs = flag == 1,
                HasFsr = flag == 2,
                HasStreamline = flag == 3,
            };
            variants.Add(game);
        }
        verify(variants.All(game => BackgroundAutoInjector.IsEligibleForAutoPreInject(game, settings)),
            "Any of the four upscaler or Streamline flags qualifies.");

        var engine = new InjectionEngine(
            new ComponentManager(Path.Combine(scratch, "components")),
            Path.Combine(scratch, "appdata"),
            () => 0);
        var injector = new BackgroundAutoInjector(engine);
        var disabled = new AppSettings();
        var events = injector.RunPassAsync(new[] { EligibleGame() }, disabled).GetAwaiter().GetResult();
        verify(!disabled.BackgroundAutoInjectEnabled && events.Count == 0,
            "A disabled auto pre-inject setting returns an empty pass without touching games.");
    }

    private static void DiagnosticChecks(string scratch, Action<bool, string> verify)
    {
        verify(DiagnosticReportBuilder.SanitizePaths(null) == string.Empty &&
            DiagnosticReportBuilder.SanitizePaths("C:\\Users\\Alice\\AppData\\Roaming\\MaxTool | D:/Users/Bob/App | C:\\Program Files\\MaxTool") ==
                "C:\\Users\\***\\AppData\\Roaming\\MaxTool | D:/Users/***/App | C:\\Program Files\\MaxTool",
            "Path sanitization masks user folders in both slash styles and leaves system paths alone.");

        var appDataA = Path.Combine(scratch, "appdata-a");
        var logPath = MaxToolPaths.ResolveUpdateLogPath(appDataA);
        File.WriteAllLines(logPath, Enumerable.Range(1, 15).Select(n => $"entry-{n}").Append(string.Empty).ToArray());
        verify(DiagnosticReportBuilder.ReadUpdateLogTail(appDataA, 3) == "entry-13\nentry-14\nentry-15",
            "Update log tail keeps the last non-empty lines.");

        var appDataB = Path.Combine(scratch, "appdata-b");
        Directory.CreateDirectory(appDataB);
        File.WriteAllText(Path.Combine(appDataB, "last-update.log"), "legacy-entry\n\nlegacy-second\n");
        verify(DiagnosticReportBuilder.ReadUpdateLogTail(appDataB, 5) == "legacy-entry\nlegacy-second",
            "Update log tail falls back to the legacy root log and drops blank lines.");
        verify(DiagnosticReportBuilder.ReadUpdateLogTail(Path.Combine(scratch, "appdata-none"), 4) == string.Empty,
            "Missing update logs return an empty tail.");

        var input = new DiagnosticReportInput
        {
            AppVersion = "0.53.0",
            IsElevated = true,
            OsVersion = "Windows 11",
            DisplayModel = "GPD WIN Max 3",
            DmiBoard = "G1638-01",
            GpuName = "Radeon 8060S",
            CompatModeLabel = "eGPU",
            CpuName = "Ryzen AI Max+ 395",
            DedicatedVramMb = 24576,
            TotalRamGb = 64,
            ScreenWidth = 2560,
            ScreenHeight = 1600,
            RefreshRateHz = 120,
            IsDynamicRefreshRate = true,
            HardwareServiceRunning = true,
            HardwareDaemonVersion = 7,
            SmuReady = true,
            EcReady = false,
            HardwareControlDegraded = true,
            HardwareControlDegradedReason = "SMBus timeout",
            HardwareConsecutiveControlFailures = 3,
            CurrentTdpWatts = 35,
            HwStapmLimitWatts = 45.0,
            FanMode = "auto",
            FanRpm = 3200,
            GpdConnected = true,
            GpdFirmwareX = "1.2",
            GpdFirmwareK = string.Empty,
            InterceptPhysicalMenuButton = true,
            InterceptGuideMenuButton = false,
            ActiveOptiScalerSlot = "OptiScalerNightly",
            DownloadMirrorPrefix = " https://gh-proxy.com/ ",
            UserDataDirectory = "C:\\Users\\Alice\\AppData\\Roaming\\MaxTool",
            LogsDirectory = "C:\\Users\\Alice\\logs\\MaxTool",
            Components = new[]
            {
                new DiagnosticComponentEntry { Name = "OptiScaler", Installed = true, Version = "0.7.9" },
                new DiagnosticComponentEntry { Name = "OptiPatcher", Installed = false, Version = string.Empty },
            },
            Plugins = new[]
            {
                new DiagnosticPluginEntry { Id = "fan.curve", Name = "Fan Curve", Version = "1.0", Enabled = true, IsValid = true },
                new DiagnosticPluginEntry { Id = "broken", Name = "Broken", Version = "2.0", Enabled = true, IsValid = false },
            },
            HardwareProbeSummary = "  probe-ok  ",
            UpdateLogTail = "line-one\nline-two\nC:\\Users\\Zed\\x.txt",
        };
        var report = DiagnosticReportBuilder.Build(input);
        verify(report.StartsWith("=== MaxTool 环境诊断报告 ===") &&
            report.Contains("版本与权限: MaxTool v0.53.0 (管理员权限)") &&
            report.Contains("操作系统: Windows 11") &&
            report.Contains("机型与主板: GPD WIN Max 3 (Board: G1638-01) | GPU: Radeon 8060S | eGPU") &&
            report.Contains("处理器 / 显存 / 内存: Ryzen AI Max+ 395 | VRAM: 24576 MB (24.0 GB DXGI 物理专用显存) | RAM: 64 GB") &&
            report.Contains("显示输出: 2560x1600 @ 120Hz (DRR/VRR)"),
            "Diagnostic report renders version, machine, memory and display lines.");
        verify(report.Contains("硬件控制通道（内置或独立服务）: 运行中 (协议 v7) | PawnIO/SMU=就绪 | EC=未就绪") &&
            report.Contains("硬件控制告警: 连续 3 个周期失败 —— SMBus timeout") &&
            report.Contains("功耗与散热: 目标 TDP=35W (PM SPL=45W) | 风扇模式=auto (3200 RPM)") &&
            report.Contains("手柄与菜单键: 已连接 (FW X1.2 / K?) | 0xFF00 HID/F13=已启用 | Guide=已关闭"),
            "Diagnostic report renders service, degraded control, power and controller lines.");
        verify(report.Contains("核心组件 (1/2, 默认内核 OptiScalerNightly): OptiScaler(0.7.9)") &&
            report.Contains("社区插件 (1/2 已启用): fan.curve@1.0") &&
            report.Contains("全局下载线路: https://gh-proxy.com/") &&
            report.Contains("用户数据目录: C:\\Users\\***\\AppData\\Roaming\\MaxTool") &&
            report.Contains("运行日志目录: C:\\Users\\***\\logs\\MaxTool") &&
            report.Contains("probe-ok") &&
            report.Contains("--- 最近更新日志摘要 (last-update.log) ---") &&
            report.Contains("line-one") && report.Contains("C:\\Users\\***\\x.txt"),
            "Diagnostic report summarizes components, plugins, paths and sanitized tails.");

        var minimal = DiagnosticReportBuilder.Build(new DiagnosticReportInput());
        verify(!minimal.Contains("机型与主板") && !minimal.Contains("显示输出") && !minimal.Contains("硬件控制告警") &&
            !minimal.Contains("用户数据目录") && !minimal.Contains("最近更新日志摘要") &&
            minimal.Contains("处理器 / 显存 / 内存: AMD Strix Halo | VRAM: 未检测到 DXGI 专用显存 | RAM: 未知") &&
            minimal.Contains("硬件控制通道（内置或独立服务）: 未启动 (标准用户态)") &&
            minimal.Contains("手柄与菜单键: 未检测到手柄 | 0xFF00 HID/F13=已启用 | Guide=已关闭") &&
            minimal.Contains("核心组件 (0/0, 默认内核 OptiScalerNightly): 无") &&
            minimal.Contains("社区插件 (0/0 已启用): 无") &&
            minimal.Contains("全局下载线路: GitHub 官方直连"),
            "Diagnostic report omits optional sections and keeps documented fallbacks when fields are empty.");
    }

    private static bool Close(double? actual, double expected) =>
        actual.HasValue && Math.Abs(actual.Value - expected) < 0.05;

    private static void PowerChecks(Action<bool, string> verify)
    {
        var noBatteryAc = PowerRuntimeEstimator.Compute(true, false, false, 0, null, 0, 20, 50, 0, 0);
        verify(Close(noBatteryAc.SystemDrawWatts, 30.7) && Close(noBatteryAc.ChargerInputWatts, 30.7) &&
            noBatteryAc.ChargeWatts == 0 && noBatteryAc.BatteryDischargeWatts == 0 &&
            noBatteryAc.NextEmaSystemDrawWatts == 0 && Close(noBatteryAc.NextSlowApuWatts, 20) &&
            noBatteryAc.EstimatedStandbyMinutes is null && noBatteryAc.IsBypassPower &&
            noBatteryAc.RuntimeMode == "no_battery",
            "Power estimator returns the modeled draw and bypass state for an AC desktop without a battery.");

        var noBatteryDc = PowerRuntimeEstimator.Compute(false, false, false, 0, null, 0, 20, 50, 0, 0);
        verify(noBatteryDc.ChargerInputWatts is null && !noBatteryDc.IsBypassPower &&
            noBatteryDc.RuntimeMode == "no_battery",
            "Power estimator leaves charger input null when AC is offline.");

        var charging = PowerRuntimeEstimator.Compute(true, true, true, 60, 10, 50, 20, 50, 0, 0);
        verify(Close(charging.SystemDrawWatts, 30.7) && Close(charging.ChargerInputWatts, 40.7) &&
            Close(charging.ChargeWatts, 10) && charging.BatteryDischargeWatts == 0 &&
            charging.EstimatedStandbyMinutes is null && charging.RuntimeMode == "charging",
            "Power estimator adds charge watts to the charger input while charging.");

        var sustained = PowerRuntimeEstimator.Compute(true, true, false, 80, 0, 50, 20, 50, 0, 0);
        verify(Close(sustained.SystemDrawWatts, 30.7) && Close(sustained.ChargerInputWatts, 30.7) &&
            sustained.IsBypassPower && sustained.RuntimeMode == "ac_sustained",
            "Power estimator reports AC sustained mode with bypass when the battery is idle.");

        var weak = PowerRuntimeEstimator.Compute(true, true, false, 60, 15, 50, 20, 50, 0, 0, isBatteryDischarging: true);
        verify(Close(weak.SystemDrawWatts, 30.7) && Close(weak.ChargerInputWatts, 15.7) &&
            Close(weak.BatteryDischargeWatts, 15) && Close(weak.NextEmaSystemDrawWatts, 15) &&
            weak.EstimatedStandbyMinutes == 200 && !weak.IsBypassPower &&
            weak.RuntimeMode == "ac_discharging",
            "Power estimator models a weak charger that keeps discharging the battery on AC.");

        var battery = PowerRuntimeEstimator.Compute(false, true, false, 50, 12, 50, 20, 50, 0, 0, isBatteryDischarging: true);
        verify(Close(battery.SystemDrawWatts, 22.5) && battery.ChargerInputWatts is null &&
            Close(battery.BatteryDischargeWatts, 22.5) && Close(battery.NextEmaSystemDrawWatts, 22.5) &&
            battery.EstimatedStandbyMinutes == 133 && battery.RuntimeMode == "battery",
            "Power estimator anchors battery overhead to the slow APU baseline and reports runtime.");

        var smoothed = PowerRuntimeEstimator.Compute(false, true, false, 50, 12, 50, 20, 50, 0, 20, isBatteryDischarging: true);
        verify(Close(smoothed.NextEmaSystemDrawWatts, 21.05) && smoothed.EstimatedStandbyMinutes == 143,
            "Power estimator applies the slow EMA smoothing to battery discharge readings.");

        var emptyBattery = PowerRuntimeEstimator.Compute(false, true, false, 50, 0, 0.1, 20, 50, 0, 0);
        verify(emptyBattery.EstimatedStandbyMinutes is null && emptyBattery.RuntimeMode == "battery",
            "Power estimator reports no remaining minutes for an empty battery.");

        var dim = PowerRuntimeEstimator.Compute(true, false, false, 0, null, 0, 20, 0, 0, 0);
        var brightFan = PowerRuntimeEstimator.Compute(true, false, false, 0, null, 0, 20, 50, 4500, 0);
        verify(Close(dim.SystemDrawWatts, 29.8) && Close(brightFan.SystemDrawWatts, 32.4),
            "Power estimator clamps screen brightness and scales fan power.");

        var slowApu = PowerRuntimeEstimator.Compute(true, false, false, 0, null, 0, 30, 50, 0, 0, false, 20);
        verify(Close(slowApu.NextSlowApuWatts, 22.2) && slowApu.RuntimeMode == "no_battery",
            "Power estimator advances the slow APU EMA from the provided baseline.");
    }
}
