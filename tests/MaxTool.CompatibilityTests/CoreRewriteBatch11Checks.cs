using MaxTool.Core.Models;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch11Checks
{
    public static void Run(Action<bool, string> verify)
    {
        NormalizationChecks(verify);
        TriggerChecks(verify);
        GateAndSourceChecks(verify);
        CalibrationChecks(verify);
        FilterChecks(verify);
        StickAndProfileChecks(verify);
    }

    private static void NormalizationChecks(Action<bool, string> verify)
    {
        verify(GyroSignalProcessor.NormalizeMode(" BOTH ") == "both" &&
            GyroSignalProcessor.NormalizeMode(null) == "off" &&
            GyroSignalProcessor.ComposeMode(true, false) == "mouse" &&
            GyroSignalProcessor.ComposeMode(false, false) == "off" &&
            GyroSignalProcessor.SplitMode("both") == (true, true) &&
            GyroSignalProcessor.SplitMode("dsu") == (false, true),
            "Gyro mode round-tripping keeps mouse/dsu/both/off semantics.");

        verify(GyroSignalProcessor.NormalizeModeOverride("PS4") == "ps4_ds4" &&
            GyroSignalProcessor.NormalizeModeOverride("bogus") == string.Empty &&
            GyroSignalProcessor.NormalizeModeOverride(" right_stick ") == "right_stick" &&
            GyroSignalProcessor.NormalizeAimOutputTarget("LS") == "left_stick" &&
            GyroSignalProcessor.NormalizeAimOutputTarget("anything") == "mouse",
            "Profile mode overrides accept aliases and reject unknown tokens.");

        verify(GyroSignalProcessor.NormalizeActivation("vk:0x41") == "vk:0x41" &&
            GyroSignalProcessor.NormalizeActivation("VK:0X0a") == "vk:0x0A" &&
            GyroSignalProcessor.NormalizeActivation("LT_PAUSE") == "lt_pause" &&
            GyroSignalProcessor.NormalizeActivation("bogus") == "lt" &&
            !GyroSignalProcessor.TryParseVirtualKey("vk:0x07", out _) &&
            !GyroSignalProcessor.TryParseVirtualKey("vk:0xFF", out _) &&
            GyroSignalProcessor.TryParseVirtualKey("vk:0xFE", out int parsed) && parsed == 0xFE,
            "Activation normalization canonicalizes VK codes and clamps the valid VK range.");

        verify(GyroSignalProcessor.FormatVirtualKeyLabel(0x80) == "F17 (背键)" &&
            GyroSignalProcessor.FormatVirtualKeyLabel(0x41) == "A" &&
            GyroSignalProcessor.FormatVirtualKeyLabel(0x70) == "F1" &&
            GyroSignalProcessor.FormatVirtualKeyLabel(0x05) == "VK 0x05" &&
            GyroSignalProcessor.FormatActivationLabel("ls") == "L3" &&
            GyroSignalProcessor.FormatActivationLabel("vk:0x0d") == "Enter" &&
            GyroSignalProcessor.FormatActivationLabel(null) == "LT",
            "Virtual-key and activation labels match the UI captions.");

        var settings = new GyroSettings
        {
            Mode = "bogus",
            Activation = "lt_pause",
            TriggerBehavior = "toggle",
            SensitivityX = 100.0,
            SensitivityY = double.NaN,
            Smoothing = double.NaN,
            DeadzoneDegPerSec = -2.0,
            DsuPort = 80,
            OneEuroMinCutoff = 0.0,
            OneEuroBeta = -1.0,
            GainMultiplier = 0.0,
            GainButton = " l3 "
        };
        GyroSignalProcessor.NormalizeSettings(settings);
        verify(settings.Mode == "off" && settings.Activation == "lt" &&
            settings.TriggerBehavior == "hold_pause" &&
            settings.SensitivityX == 15.0 && settings.SensitivityY == 1.0 &&
            settings.Smoothing == 0.25 && settings.DeadzoneDegPerSec == 0.0 &&
            settings.DsuPort == 1024 && settings.OneEuroMinCutoff == 0.07 &&
            settings.OneEuroBeta == 0.07 && settings.GainMultiplier == 1.5 &&
            settings.GainButton == "ls",
            "NormalizeSettings clamps out-of-range values and migrates lt_pause to hold_pause.");

        verify(GyroSignalProcessor.NormalizeOptionalButton("none") == string.Empty &&
            GyroSignalProcessor.NormalizeOptionalButton("L3") == "ls" &&
            GyroSignalProcessor.NormalizeOptionalButton("vk:0x42") == "vk:0x42" &&
            GyroSignalProcessor.NormalizeOptionalButton("foo") == string.Empty,
            "Optional gain button tokens normalize with aliases and reject unknown names.");
    }

    private static void TriggerChecks(Action<bool, string> verify)
    {
        verify(GyroSignalProcessor.EvaluateRawTriggerPressed("lt", 0, 41, 0) &&
            !GyroSignalProcessor.EvaluateRawTriggerPressed("lt", 0, 40, 0) &&
            GyroSignalProcessor.EvaluateRawTriggerPressed("rt", 0, 0, 60) &&
            GyroSignalProcessor.EvaluateRawTriggerPressed("lb", 0x0100, 0, 0) &&
            GyroSignalProcessor.EvaluateRawTriggerPressed("a", 0x1000, 0, 0) &&
            !GyroSignalProcessor.EvaluateRawTriggerPressed("a", 0x2000, 0, 0) &&
            GyroSignalProcessor.EvaluateRawTriggerPressed("always", 0, 0, 0) &&
            GyroSignalProcessor.EvaluateRawTriggerPressed("vk:0x42", 0, 0, 0, vk => vk == 0x42) &&
            !GyroSignalProcessor.EvaluateRawTriggerPressed("vk:0x42", 0, 0, 0, null) &&
            !GyroSignalProcessor.EvaluateRawTriggerPressed("vk:0x42", 0, 0, 0, _ => false),
            "Raw trigger evaluation covers triggers, buttons and virtual keys.");

        verify(GyroSignalProcessor.EvaluateOptionalButtonPressed("rb", 0x0200, 0, 0) &&
            GyroSignalProcessor.EvaluateOptionalButtonPressed("lt", 0, 60, 0) &&
            !GyroSignalProcessor.EvaluateOptionalButtonPressed(string.Empty, 0xFFFF, 255, 255),
            "Optional button evaluation shares the raw trigger semantics.");

        verify(!GyroSignalProcessor.EvaluateActivation("lt_pause", 0, 60, 0) &&
            GyroSignalProcessor.EvaluateActivation("lt_pause", 0, 0, 0) &&
            GyroSignalProcessor.EvaluateActivation("rt", 0, 0, 60),
            "lt_pause activation inverts the raw trigger state.");

        var processor = new GyroSignalProcessor();
        verify(processor.EvaluateTriggerOutput("rt", "hold", true) &&
            !processor.EvaluateTriggerOutput("rt", "hold", false) &&
            processor.EvaluateTriggerOutput("rt", "hold_pause", false) &&
            !processor.EvaluateTriggerOutput("rt", "hold_pause", true) &&
            processor.EvaluateTriggerOutput("always", "hold_pause", false),
            "hold behavior follows the key while hold_pause and always stay open.");

        var toggler = new GyroSignalProcessor();
        verify(toggler.EvaluateTriggerOutput("rt", "toggle", true) &&
            toggler.EvaluateTriggerOutput("rt", "toggle", false) &&
            !toggler.EvaluateTriggerOutput("rt", "toggle", true) &&
            !toggler.EvaluateTriggerOutput("rt", "toggle", false) &&
            toggler.IsToggleLatched == false,
            "toggle behavior flips once per press and keeps the latched state.");
        toggler.ResetTriggerState();
        verify(!toggler.IsToggleLatched &&
            toggler.EvaluateTriggerOutput("rt", "toggle", true) && toggler.IsToggleLatched,
            "ResetTriggerState clears the toggle latch.");
    }

    private static void GateAndSourceChecks(Action<bool, string> verify)
    {
        verify(GyroSignalProcessor.SelectSampleSource(true, 50, 1000) == SensorSampleSource.UseCallbackCache &&
            GyroSignalProcessor.SelectSampleSource(false, 0, 100) == SensorSampleSource.WaitForCallback &&
            GyroSignalProcessor.SelectSampleSource(false, 0, 150) == SensorSampleSource.PollGetData &&
            GyroSignalProcessor.SelectSampleSource(true, 200, 1000) == SensorSampleSource.PollGetData &&
            GyroSignalProcessor.SelectSampleSource(true, -5, 1000) == SensorSampleSource.PollGetData,
            "Sample source selection honors callback freshness and the initial grace window.");

        verify(GyroSignalProcessor.EvaluateMouseOutputGate(true, true, false, false, "lt", "hold") == new GyroMouseGateResult(true, false) &&
            GyroSignalProcessor.EvaluateMouseOutputGate(true, true, true, false, "lt", "hold") == new GyroMouseGateResult(true, false) &&
            GyroSignalProcessor.EvaluateMouseOutputGate(true, true, true, false, "lt", "toggle") == new GyroMouseGateResult(false, true) &&
            GyroSignalProcessor.EvaluateMouseOutputGate(true, true, true, false, "always", "hold") == new GyroMouseGateResult(false, true) &&
            GyroSignalProcessor.EvaluateMouseOutputGate(false, true, false, false, "lt", "hold") == new GyroMouseGateResult(false, false) &&
            GyroSignalProcessor.EvaluateMouseOutputGate(true, true, false, true, "lt", "hold") == new GyroMouseGateResult(false, false),
            "Mouse output gate pauses continuous modes while the UI is active.");
    }

    private static void CalibrationChecks(Action<bool, string> verify)
    {
        var processor = new GyroSignalProcessor();
        processor.StartCalibration(0.2);
        var progress = processor.FeedCalibrationSample(1.0, 2.0, 3.0, 0.05);
        verify(progress.IsCalibrating && !progress.Completed && Math.Abs(progress.Progress - 0.25) < 1e-9 &&
            progress.SampleCount == 1 && processor.IsCalibrating,
            "Calibration progress tracks elapsed time while collecting samples.");

        GyroCalibrationUpdate last = default;
        for (int i = 0; i < 9; i++)
        {
            last = processor.FeedCalibrationSample(1.0, 2.0, 3.0, 0.05);
        }
        verify(last.Completed && !last.IsCalibrating && last.SampleCount == 10 &&
            last.BiasX == 1.0 && last.BiasY == 2.0 && last.BiasZ == 3.0 && !processor.IsCalibrating,
            "Calibration completes after the duration and enough samples, averaging each axis.");

        var cancelled = new GyroSignalProcessor();
        cancelled.StartCalibration(1.8);
        cancelled.CancelCalibration();
        verify(!cancelled.IsCalibrating && cancelled.FeedCalibrationSample(1, 1, 1, 0.01).SampleCount == 0,
            "CancelCalibration closes the window without emitting a completed update.");

        var noisy = new GyroSignalProcessor();
        noisy.StartCalibration(5.0);
        noisy.FeedCalibrationSample(double.NaN, 1.0, 1.0, 0.02);
        verify(noisy.CalibrationProgress > 0 && !noisy.IsCalibrating.Equals(false),
            "Non-finite calibration samples still advance the timer.");
    }

    private static void FilterChecks(Action<bool, string> verify)
    {
        var settings = new GyroSettings
        {
            Mode = "mouse",
            Smoothing = 0.0,
            DeadzoneDegPerSec = 0.0,
            SwapXY = false,
            UseOneEuroFilter = false,
            SensitivityX = 1.0,
            SensitivityY = 1.0
        };
        var processor = new GyroSignalProcessor();
        var first = processor.ProcessSample(0, -10, 0, 0.01, settings, true);
        var second = processor.ProcessSample(0, -10, 0, 0.01, settings, true);
        var third = processor.ProcessSample(0, -10, 0, 0.01, settings, true);
        verify(first.Dx == 1 && second.Dx == 1 && third.Dx == 2 &&
            first.FilteredYawDegPerSec == 10.0 && first.Dy == 0,
            "Sub-pixel leftovers accumulate so slow turns are not lost.");

        var inverted = new GyroSignalProcessor();
        var invertedSettings = new GyroSettings { Mode = "mouse", Smoothing = 0, DeadzoneDegPerSec = 0, SwapXY = false, InvertX = true, SensitivityX = 1, SensitivityY = 1 };
        verify(inverted.ProcessSample(0, -10, 0, 0.01, invertedSettings, true).Dx == -1,
            "InvertX mirrors the horizontal output.");

        var swapped = new GyroSignalProcessor();
        var swappedSettings = new GyroSettings { Mode = "mouse", Smoothing = 0, DeadzoneDegPerSec = 0, SwapXY = true, SensitivityX = 1, SensitivityY = 1 };
        var swappedOut = swapped.ProcessSample(0, -10, 0, 0.01, swappedSettings, true);
        verify(swappedOut.Dy == -1 && swappedOut.Dx == 0,
            "SwapXY feeds raw Y into pitch and flips its sign for the cursor.");

        var biased = new GyroSignalProcessor();
        var biasedSettings = new GyroSettings { Mode = "mouse", Smoothing = 0, DeadzoneDegPerSec = 0, SwapXY = false, BiasY = -10, SensitivityX = 1, SensitivityY = 1 };
        verify(biased.ProcessSample(0, -10, 0, 0.01, biasedSettings, true).Dx == 0,
            "A learned bias removes the residual angular velocity before filtering.");

        var deadband = new GyroSignalProcessor();
        var deadbandSettings = new GyroSettings { Mode = "mouse", Smoothing = 0, DeadzoneDegPerSec = 5, SwapXY = false, SensitivityX = 1, SensitivityY = 1 };
        verify(deadband.ProcessSample(0, -4, 0, 0.01, deadbandSettings, true).Dx == 0 &&
            deadband.ProcessSample(0, -12, 0, 0.01, deadbandSettings, true).FilteredYawDegPerSec == 7.0,
            "The soft deadzone subtracts its threshold instead of zeroing everything past it.");

        var paused = new GyroSignalProcessor();
        paused.ProcessSample(0, -10, 0, 0.01, settings, true);
        var pausedOut = paused.ProcessSample(0, -10, 0, 0.01, settings, false);
        verify(pausedOut.Dx == 0 && pausedOut.Dy == 0 &&
            paused.ProcessSample(0, -10, 0, 0.01, settings, true).Dx == 1,
            "Disabling mouse output drops the sub-pixel carry and resumes from zero.");

        var euro = new GyroSignalProcessor();
        var euroSettings = new GyroSettings { Mode = "mouse", Smoothing = 0, DeadzoneDegPerSec = 0, SwapXY = false, UseOneEuroFilter = true, OneEuroMinCutoff = 0.07, OneEuroBeta = 0.07, SensitivityX = 1, SensitivityY = 1 };
        var euroFirst = euro.ProcessSample(0, -10, 0, 0.01, euroSettings, true);
        var euroSecond = euro.ProcessSample(0, -20, 0, 0.01, euroSettings, true);
        verify(euroFirst.FilteredYawDegPerSec == 10.0 &&
            euroSecond.FilteredYawDegPerSec > 10.0 && euroSecond.FilteredYawDegPerSec < 20.0,
            "The one-euro filter passes the first sample through and smooths later ones.");

        var slow = new GyroSignalProcessor();
        var slowSettings = new GyroSettings { Mode = "mouse", Smoothing = 0.5, DeadzoneDegPerSec = 0, SwapXY = false, SensitivityX = 1, SensitivityY = 1 };
        var slowFirst = slow.ProcessSample(0, -10, 0, 0.01, slowSettings, true);
        verify(Math.Abs(slowFirst.FilteredYawDegPerSec - 5.0) < 1e-9,
            "Exponential smoothing applies pow(smoothing, dt/10ms) weighting.");
    }

    private static void StickAndProfileChecks(Action<bool, string> verify)
    {
        var settings = new GyroSettings
        {
            Mode = "mouse",
            Smoothing = 0,
            DeadzoneDegPerSec = 0,
            SwapXY = false,
            SensitivityX = 1,
            SensitivityY = 1,
            StickAntiDeadzone = 0.15
        };
        var processor = new GyroSignalProcessor();
        processor.ProcessSample(0, -10, 0, 0.01, settings, false);
        var idleStick = processor.ComputeStickOutput(settings, false);
        verify(idleStick.StickX == 0 && idleStick.StickY == 0 && idleStick.NormalizedX == 0,
            "Stick output stays neutral when stick output is inactive.");

        var stick = processor.ComputeStickOutput(settings, true);
        double nx = 10.0 / 120.0;
        double expected = 0.15 + 0.85 * nx;
        verify(stick.StickX > 0 && stick.StickY == 0 &&
            Math.Abs(stick.NormalizedX - expected) < 1e-9 && stick.NormalizedY == 0,
            "Stick output lifts small tilts past the in-game deadzone radially.");

        verify(GyroSignalProcessor.MergeStickAxis(32000, 1000) == 32767 &&
            GyroSignalProcessor.MergeStickAxis(-32000, -1000) == -32767 &&
            GyroSignalProcessor.MergeStickAxis(1000, -200) == 800,
            "Merging physical and gyro stick axes saturates at +/-32767.");

        var global = new GyroSettings { Mode = "dsu", AimOutputTarget = "mouse", SensitivityX = 2.0, SensitivityY = 2.0 };
        var enabledProfile = new GamePerformanceProfile { Enabled = true, GyroModeOverride = "right_stick", GyroSensitivityScale = 2.0 };
        var resolved = GyroSignalProcessor.ResolveEffectiveSettings(global, enabledProfile);
        verify(resolved.Mode == "both" && resolved.AimOutputTarget == "right_stick" &&
            resolved.SensitivityX == 4.0 && resolved.SensitivityY == 4.0 &&
            global.SensitivityX == 2.0 && global.AimOutputTarget == "mouse",
            "A game profile override upgrades to both-mode and scales sensitivity without mutating the global settings.");

        var mouseProfile = new GamePerformanceProfile { Enabled = true, GyroModeOverride = "mouse", GyroSensitivityScale = 0.1 };
        var resolvedMouse = GyroSignalProcessor.ResolveEffectiveSettings(global, mouseProfile);
        verify(resolvedMouse.Mode == "mouse" && resolvedMouse.AimOutputTarget == "mouse" &&
            resolvedMouse.SensitivityX == 0.6,
            "A mouse override switches the mode and clamps the sensitivity scale.");

        var disabledProfile = new GamePerformanceProfile { Enabled = false, GyroModeOverride = "right_stick", GyroSensitivityScale = 3.0 };
        var plain = GyroSignalProcessor.ResolveEffectiveSettings(global, disabledProfile);
        verify(plain.Mode == "dsu" && plain.SensitivityX == 2.0 &&
            GyroSignalProcessor.ResolveEffectiveSettings(global, null).Mode == "dsu",
            "Disabled profiles and missing profiles leave the global gyro settings alone.");
    }
}
