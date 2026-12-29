using System;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch21Checks
{
    public static void Run(Action<bool, string> verify)
    {
        verify(FanSleepResumeController.NormalizeDesiredMode(" turbo ") == "manual" &&
               FanSleepResumeController.NormalizeDesiredMode("Balanced") == "curve" &&
               FanSleepResumeController.NormalizeDesiredMode(null) == "auto" &&
               FanSleepResumeController.NormalizeDesiredMode("silent") == "curve",
            "Fan mode aliases normalize to the three supported modes.");

        var clock = new DateTime(2026, 12, 18, 3, 0, 0, DateTimeKind.Utc);
        var ctl = new FanSleepResumeController();
        ctl.RecordClientSetFan("manual", 65, clock);
        verify(ctl.DesiredMode == "manual" && !ctl.IsSuspended && !ctl.HasPendingResumeBurst,
            "Recording a manual client request updates the desired mode.");

        var suspend = ctl.NotifySuspend(clock.AddSeconds(1));
        verify(ctl.IsSuspended && suspend.Action == FanWatchdogActionKind.ReleaseToBiosAutoForSuspend &&
               suspend.EffectiveMode == "auto" && suspend.ForceWrite && suspend.Reason == "SuspendReleaseToBios",
            "Suspending a manual fan releases EC to BIOS auto with a forced write.");
        verify(ctl.EvaluateWatchdogTick(clock.AddSeconds(2), 70).Action == FanWatchdogActionKind.SuspendedNoOp,
            "A suspended controller never writes the fan.");
        verify(ctl.EvaluateWatchdogTick(clock.AddSeconds(3), 70).Reason == "SystemSuspended",
            "Suspended ticks are labelled SystemSuspended.");

        // A client write inside the 2 s ignore window must not wake the controller.
        ctl.RecordClientSetFan("manual", 65, clock.AddSeconds(1));
        verify(ctl.IsSuspended, "A client write within the suspend grace does not mark the system awake.");
        ctl.RecordClientSetFan("manual", 66, clock.AddSeconds(5));
        verify(!ctl.IsSuspended, "A client write after the suspend grace clears the suspended flag.");

        ctl.NotifyResume(clock.AddSeconds(6));
        verify(!ctl.IsSuspended && ctl.HasPendingResumeBurst,
            "Resuming a non-auto mode arms the post-resume burst.");
        var early = ctl.EvaluateWatchdogTick(clock.AddSeconds(6.2), 60);
        verify(!early.ForceWrite && early.ReinitEcBeforeWrite && early.Action == FanWatchdogActionKind.ApplyDesiredMode,
            "The first post-resume tick re-initializes EC once without forcing a burst write.");
        var burst = ctl.EvaluateWatchdogTick(clock.AddSeconds(6.6), 60);
        verify(burst.ForceWrite && !burst.ReinitEcBeforeWrite && burst.Reason == "ResumeBurstManual",
            "The 500 ms burst slot forces a write and consumes no extra re-init.");
        verify(!ctl.EvaluateWatchdogTick(clock.AddSeconds(7.0), 60).ForceWrite,
            "Ticks between burst slots stay non-forced.");
        verify(ctl.EvaluateWatchdogTick(clock.AddSeconds(8.1), 60).ForceWrite,
            "The 2 s burst slot fires on schedule.");

        ctl.EvaluateWatchdogTick(clock.AddSeconds(30), 60);
        verify(!ctl.HasPendingResumeBurst, "The burst queue drains after the final 16 s slot.");

        var auto = new FanSleepResumeController();
        var autoSuspend = auto.NotifySuspend(clock);
        verify(autoSuspend.Action == FanWatchdogActionKind.SuspendedNoOp &&
               autoSuspend.Reason == "SuspendAlreadyAuto",
            "Suspending an auto controller is a no-op.");
        auto.NotifyResume(clock.AddSeconds(1));
        verify(!auto.HasPendingResumeBurst, "An auto controller arms no resume burst.");
        verify(auto.EvaluateWatchdogTick(clock.AddSeconds(2), 72).Action == FanWatchdogActionKind.None,
            "Auto mode needs no watchdog write.");

        var stale = new FanSleepResumeController();
        stale.RecordClientSetFan("curve", 60, clock);
        var fallback = stale.EvaluateWatchdogTick(clock.AddSeconds(21), 0);
        verify(fallback.Action == FanWatchdogActionKind.TemporaryThermalFallbackToAuto &&
               fallback.EffectiveTempC == 0 && fallback.ForceWrite,
            "Stale thermal evidence forces a temporary fallback to BIOS auto.");

        var dirty = new FanSleepResumeController();
        dirty.RecordClientSetFan("curve", 34069, clock);
        verify(dirty.EvaluateWatchdogTick(clock.AddSeconds(1), 0).Action ==
               FanWatchdogActionKind.TemporaryThermalFallbackToAuto,
            "An out-of-range client temperature is not accepted as thermal evidence.");
        dirty.RecordClientSetFan("curve", 58, clock.AddSeconds(2));
        var curveTick = dirty.EvaluateWatchdogTick(clock.AddSeconds(3), 64);
        verify(curveTick.Action == FanWatchdogActionKind.ApplyDesiredMode &&
               curveTick.EffectiveMode == "curve" && curveTick.EffectiveTempC == 64,
            "A live SMU temperature overrides the client temperature for curve control.");
    }
}
