using MaxTool.Core.Models;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch9Checks
{
    public static void Run(Action<bool, string> verify)
    {
        PolicyChecks(verify);
        ReconcilerChecks(verify);
        ModelChecks(verify);
    }

    private static void PolicyChecks(Action<bool, string> verify)
    {
        var normal = TdpLockPolicy.ComputeStageLimits(40, false, false, 45, 50);
        verify(normal.StapmWatts == 40 && normal.SlowWatts == 40 && normal.FastWatts == 42,
            "Stage limits default to SPL=S@PPT=TDP and boost fast PPT by two watts.");

        var high = TdpLockPolicy.ComputeStageLimits(130, false, false, 45, 50);
        verify(high.StapmWatts == 120 && high.SlowWatts == 120 && high.FastWatts == 122,
            "Stage limits clamp STAPM to the upper bound before deriving the other stages.");

        var low = TdpLockPolicy.ComputeStageLimits(2, true, false, 45, 50);
        verify(low is { StapmWatts: 3, SlowWatts: 3, FastWatts: 3 },
            "Stage limits clamp below the minimum and honor the flat power lock.");

        var unlocked = TdpLockPolicy.ComputeStageLimits(40, false, true, 200, 10);
        verify(unlocked is { StapmWatts: 40, SlowWatts: 130, FastWatts: 10 },
            "Three-stage unlock clamps slow and fast PPT to their own ceilings.");

        var unlockedFlat = TdpLockPolicy.ComputeStageLimits(40, true, true, 60, 70);
        verify(unlockedFlat is { StapmWatts: 40, SlowWatts: 60, FastWatts: 70 },
            "Three-stage unlock overrides the flat lock for PPT stages.");

        var settings = new AppSettings();
        var defaults = TdpLockPolicy.ResolveEffectiveTarget(settings, null, true);
        verify(defaults is { StapmWatts: 40, SlowWatts: 40, FastWatts: 42 },
            "Effective target uses the global TDP when no game profile applies.");

        settings.FlatPowerLock = true;
        settings.PerGameProfiles["steam:5"] = new GamePerformanceProfile { Enabled = true, TdpWatts = 28 };
        var running = new GameEntry { Id = "Steam:5", IsCurrentlyRunning = true };
        var profiled = TdpLockPolicy.ResolveEffectiveTarget(settings, running, true);
        verify(profiled is { StapmWatts: 28, SlowWatts: 28, FastWatts: 28 },
            "An enabled per-game profile for the running game overrides the global TDP case-insensitively.");

        settings.PerGameProfiles["steam:5"].Enabled = false;
        var disabledProfile = TdpLockPolicy.ResolveEffectiveTarget(settings, running, true);
        verify(disabledProfile.StapmWatts == 40, "A disabled profile falls back to the global TDP.");

        settings.PerGameProfiles["steam:5"].Enabled = true;
        settings.PerGameProfiles["steam:5"].TdpWatts = 999;
        var invalidProfile = TdpLockPolicy.ResolveEffectiveTarget(settings, running, true);
        verify(invalidProfile.StapmWatts == 40, "An out-of-range profile TDP falls back to the global TDP.");

        settings.PerGameProfiles["steam:5"].TdpWatts = 28;
        running.IsCurrentlyRunning = false;
        var idle = TdpLockPolicy.ResolveEffectiveTarget(settings, running, true);
        verify(idle.StapmWatts == 40, "A game that is not running cannot apply its profile.");

        var linkage = new AppSettings { PowerLinkageEnabled = true, AcTdpWatts = 55, BatteryTdpWatts = 25 };
        verify(TdpLockPolicy.ResolveStartupPowerLinkageWatts(linkage, true, false) == 55 &&
            TdpLockPolicy.ResolveStartupPowerLinkageWatts(linkage, false, false) == 25,
            "Startup power linkage returns the configured AC or battery TDP for a fresh power state.");
        linkage.LastAcOnlineState = true;
        verify(TdpLockPolicy.ResolveStartupPowerLinkageWatts(linkage, true, false) is null,
            "Startup power linkage stays silent when the power source did not change.");
        linkage.LastAcOnlineState = true;
        verify(TdpLockPolicy.ResolveStartupPowerLinkageWatts(linkage, false, true) is null,
            "Startup power linkage yields to an active game profile.");
        linkage.PowerLinkageEnabled = false;
        verify(TdpLockPolicy.ResolveStartupPowerLinkageWatts(linkage, true, false) is null,
            "Power linkage does nothing when the feature is off.");
        var clampSettings = new AppSettings { PowerLinkageEnabled = true, AcTdpWatts = 999, BatteryTdpWatts = 1 };
        verify(TdpLockPolicy.ResolveStartupPowerLinkageWatts(clampSettings, true, false) == 120 &&
            TdpLockPolicy.ResolveStartupPowerLinkageWatts(clampSettings, false, false) == 3,
            "Startup power linkage clamps both ends to the STAPM range.");

        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        verify(!TdpLockPolicy.IsSleepTimeGap(DateTime.MinValue, t0) &&
            !TdpLockPolicy.IsSleepTimeGap(t0, t0 + TimeSpan.FromSeconds(9)) &&
            TdpLockPolicy.IsSleepTimeGap(t0, t0 + TimeSpan.FromSeconds(10)) &&
            !TdpLockPolicy.IsSleepTimeGap(t0, t0 + TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(20)),
            "Sleep gap detection honors the default and custom thresholds and ignores an unset baseline.");
        verify(TdpLockPolicy.IsDisplayWakeTransition(0, 1) &&
            !TdpLockPolicy.IsDisplayWakeTransition(1, 1) &&
            !TdpLockPolicy.IsDisplayWakeTransition(1, 0),
            "Display wake transition triggers only on off-to-on.");
    }

    private static void ReconcilerChecks(Action<bool, string> verify)
    {
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var target = new TdpPowerTarget(40, 40, 42);

        var fresh = new TdpLockReconciler();
        var idle = fresh.Evaluate(t0, target, null, null, null);
        verify(!idle.ShouldApply && idle.Reason == TdpReapplyReason.None && idle.Diagnostic == string.Empty,
            "A fresh reconciler with no hardware readings is a no-op.");
        var forced = fresh.Evaluate(t0, target, null, null, null, forceSyncRequired: true);
        verify(forced.ShouldApply && forced.Reason == TdpReapplyReason.InitialSync &&
            forced.Diagnostic == "initial_or_service_sync",
            "A forced sync always requests an initial sync pass.");

        fresh.RequestInitialSync();
        verify(fresh.Evaluate(t0, target, null, null, null).Reason == TdpReapplyReason.InitialSync,
            "RequestInitialSync schedules one initial sync pass.");
        fresh.RecordApplied(t0, target);
        verify(!fresh.Evaluate(t0 + TimeSpan.FromSeconds(1), target, null, null, null).ShouldApply,
            "Recording an apply clears the pending initial sync.");

        var burst = new TdpLockReconciler();
        burst.NotifyPowerResume(t0, "lid-open");
        verify(!burst.Evaluate(t0 + TimeSpan.FromMilliseconds(1499), target, null, null, null).ShouldApply,
            "The first resume burst waits for its offset.");
        var first = burst.Evaluate(t0 + TimeSpan.FromMilliseconds(1500), target, null, null, null);
        verify(first.ShouldApply && first.Reason == TdpReapplyReason.PowerResumeBurst &&
            first.Diagnostic == "resume_burst:lid-open",
            "The first resume burst fires at 1.5 seconds and names the resume source.");
        verify(!burst.Evaluate(t0 + TimeSpan.FromSeconds(2), target, null, null, null).ShouldApply &&
            burst.Evaluate(t0 + TimeSpan.FromSeconds(4), target, null, null, null).ShouldApply &&
            !burst.Evaluate(t0 + TimeSpan.FromSeconds(5), target, null, null, null).ShouldApply &&
            burst.Evaluate(t0 + TimeSpan.FromSeconds(8), target, null, null, null).ShouldApply &&
            !burst.Evaluate(t0 + TimeSpan.FromSeconds(9), target, null, null, null).ShouldApply,
            "Resume bursts fire at 4 and 8 seconds and stop after the third shot.");

        var drift = new TdpLockReconciler();
        drift.RecordApplied(t0, target);
        verify(!drift.Evaluate(t0 + TimeSpan.FromSeconds(1), target, 45, 50, 60).ShouldApply,
            "The post-apply grace period suppresses drift detection.");
        drift.RecordApplied(t0 + TimeSpan.FromSeconds(4), target, TdpReapplyReason.HardwareDrift, 45, 40, 42);
        var suppressed = drift.Evaluate(t0 + TimeSpan.FromSeconds(8), target, 45, 40, 42);
        verify(!suppressed.ShouldApply && suppressed.Diagnostic == "bios_clamped_suppressed",
            "A drifted reading that repeats the observed clamp is suppressed as a BIOS clamp.");
        var stillSuppressed = drift.Evaluate(t0 + TimeSpan.FromSeconds(9), target, 45, 40, 42);
        verify(!stillSuppressed.ShouldApply && stillSuppressed.Diagnostic == "bios_clamped_suppressed",
            "Clamp suppression persists while the clamped reading is unchanged.");
        var cooling = drift.Evaluate(t0 + TimeSpan.FromSeconds(10), target, 43, 40, 42);
        verify(!cooling.ShouldApply && cooling.Diagnostic == "drift_cooldown",
            "A changed reading leaves suppression but waits for the drift cooldown.");
        var applied = drift.Evaluate(t0 + TimeSpan.FromSeconds(16), target, 43, 40, 42);
        verify(applied.ShouldApply && applied.Reason == TdpReapplyReason.HardwareDrift &&
            applied.Diagnostic.StartsWith("drift:spl=43.0/40", StringComparison.Ordinal),
            "After the cooldown the drift triggers a hardware re-apply with a diagnostic.");

        drift.RecordApplied(t0 + TimeSpan.FromSeconds(17), target, TdpReapplyReason.HardwareDrift, 43, 40, 42);
        verify(!drift.Evaluate(t0 + TimeSpan.FromSeconds(21), target, 45, 40, 42).ShouldApply,
            "Repeating the latest drift observation keeps the BIOS clamp suppressed for the same target.");

        var changedTarget = new TdpPowerTarget(30, 30, 30);
        drift.RecordApplied(t0 + TimeSpan.FromSeconds(22), changedTarget);
        var afterTargetChange = drift.Evaluate(t0 + TimeSpan.FromSeconds(30), changedTarget, 45, 40, 42);
        verify(afterTargetChange.ShouldApply && afterTargetChange.Reason == TdpReapplyReason.HardwareDrift,
            "Changing the TDP target clears clamp suppression.");
    }

    private static void ModelChecks(Action<bool, string> verify)
    {
        var defaults = new GameEntry();
        verify(defaults.NativeUpscalers.HasAnyUpscaler == false &&
            defaults.NativeUpscalers.DetectedDlls is not null &&
            new UpscalerCapabilities { DetectedDlls = new List<string> { "nvngx.dll" } }.HasAnyUpscaler &&
            new UpscalerCapabilities { HasDlssG = true }.HasAnyUpscaler,
            "Upscaler capabilities report any flag or detected DLL as available.");
        verify(new AntiCheatInfo().Summary == "尚无有效检查记录" &&
            new AntiCheatInfo { ScanAttempted = true }.Summary == "可读范围内未发现已知标记，不代表可安全操作" &&
            new AntiCheatInfo { ScanAttempted = true, ScanReadLimited = true }.Summary == "部分目录不可读，风险状态待核验" &&
            new AntiCheatInfo { DetectedSystems = new List<string> { "EAC", "BattlEye" } }.Summary ==
                "检测到反作弊: EAC, BattlEye",
            "Anti-cheat summary lists detected systems or reports none.");
        verify((int)GamePlatform.Steam == 0 && (int)GamePlatform.RunningProcess == 5 &&
            (int)GameEngine.Native == 5 && (int)PeArchitecture.X86 == 2 &&
            (int)AntiCheatRiskLevel.HighRisk == 2 &&
            defaults.Platform == GamePlatform.Steam && defaults.Engine == GameEngine.Unknown &&
            defaults.Architecture == PeArchitecture.Unknown && defaults.IsWritable &&
            defaults.IsCurrentlyRunning == false && defaults.RunningPid is null &&
            defaults.AntiCheat.RiskLevel == AntiCheatRiskLevel.None && defaults.Injection is not null,
            "Game entry and enum defaults keep their stable numeric and object defaults.");
    }
}
