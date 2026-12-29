using System.Linq;
using MaxTool.App.Native;
using MaxTool.Core.Models;

internal static class CoreRewriteBatch17Checks
{
    public static void Run(Action<bool, string> verify)
    {
        CurveNormalizationChecks(verify);
        CurveEvaluationChecks(verify);
        ThermalDecoderChecks(verify);
        ButtonNameChecks(verify);
    }

    private static void CurveNormalizationChecks(Action<bool, string> verify)
    {
        var defaults = FanCurveEvaluator.CreateDefaultCurves();
        verify(defaults.Count == 3 && defaults[0].Id == "low_rpm" && defaults[1].Id == "linear_60" && defaults[2].Id == "max_cool",
            "Three factory curves keep their ids.");
        verify(defaults.All(c => c.Points.Select(x=>x.TempC).SequenceEqual(new[]{10,30,50,70,90})) &&
            defaults[0].Points.Select(x=>x.FanPercent).SequenceEqual(new[]{0,10,30,50,70}) &&
            defaults[1].Points.Select(x=>x.FanPercent).SequenceEqual(new[]{0,20,40,60,80}) &&
            defaults[2].Points.Select(x=>x.FanPercent).SequenceEqual(new[]{0,30,50,70,90}),
            "Five editable factory points with the distinct quiet/linear/cooling presets; high emergency anchor remains an independent contract.");

        var clamped = FanCurveEvaluator.NormalizePoints(new[]
        {
            new FanCurvePoint { TempC = 5, FanPercent = 10 },
            new FanCurvePoint { TempC = 20, FanPercent = 80 },
            new FanCurvePoint { TempC = 50, FanPercent = 25 },
            new FanCurvePoint { TempC = 120, FanPercent = 150 }
        });
        verify(clamped.Count == 3 && clamped[0] is { TempC: 10, FanPercent: 10 } && clamped[1] is { TempC: 20, FanPercent: 80 },
            "Editable points retain 0..100% control, clamp low temperature, ignore supplied emergency anchors >=100C.");
        verify(clamped.Select(p => p.FanPercent).SequenceEqual(new[] { 10, 80, 80 }),
            "Normalized fan targets never fall as temperature rises; emergency control is tested independently.");
        var dedup=FanCurveEvaluator.NormalizePoints(new [] { new FanCurvePoint{TempC=30,FanPercent=-4}, new FanCurvePoint{TempC=30,FanPercent=150}, new FanCurvePoint{TempC=100,FanPercent=0} });
        verify(dedup.Count==1 && dedup[0] is { TempC:30,FanPercent:100 } && FanCurveEvaluator.Evaluate(100,dedup)==100,"Duplicate temperature retains larger safe demand; an editable curve cannot suppress the 100C anchor.");
        verify(FanCurveEvaluator.NormalizePoints(Array.Empty<FanCurvePoint>()).Select(p => (p.TempC, p.FanPercent)).SequenceEqual(
                FanCurveEvaluator.CreateDefaultCurves()[1].Points.Select(p => (p.TempC, p.FanPercent))),
            "An empty curve normalizes to the standard linear fallback.");

        var empty = FanCurveEvaluator.NormalizePoints(null);
        verify(empty.Count == 5 && empty[0].TempC == 10 && empty[^1].TempC == 90,
            "A null curve also yields the standard linear fallback.");

        var normalized = FanCurveEvaluator.NormalizeCurves(new FanCurveProfile[]
        {
            new() { Id = "dup", Name = "第一个", Points = [] },
            new() { Id = "DUP", Name = " ", Points = [] },
            new() { Id = "  ", Name = null!, Points = [] }
        });
        verify(normalized.Count == 3 && normalized.Select(c => c.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 3,
            "Duplicate or blank curve ids are made unique.");
        verify(normalized[1].Name == "自定义曲线 2" && normalized[2].Id == "curve_4" && normalized[2].Name == "自定义曲线 3",
            "Blank names and ids get numbered placeholders.");

        var fallback = FanCurveEvaluator.NormalizeCurves(null);
        verify(fallback.Count == 3 && fallback[1].Id == "linear_60",
            "No curves at all falls back to the three factory curves.");

        var active = FanCurveEvaluator.ResolveActiveCurve(defaults, "MAX_COOL");
        verify(active.Id == "max_cool", "Active curve lookup ignores case.");
        verify(FanCurveEvaluator.ResolveActiveCurve(defaults, "missing").Id == "low_rpm",
            "An unknown active id falls back to the first curve.");
        verify(FanCurveEvaluator.ResolveActiveCurve(null, "x").Id == "linear_60",
            "An empty profile list falls back to the standard linear curve.");
    }

    private static void CurveEvaluationChecks(Action<bool, string> verify)
    {
        verify(FanCurveEvaluator.Evaluate(40, (FanCurveProfile?)null) == 30,
            "The default linear interpolation gives 30% at 40C.");
        verify(FanCurveEvaluator.Evaluate(55, FanCurveEvaluator.CreateDefaultCurves()[1]) == 45,
            "Interpolation between 50C/40% and 70C/60% yields 45% at 55C.");
        verify(FanCurveEvaluator.Evaluate(0, FanCurveEvaluator.CreateDefaultCurves()[1]) == 0,
            "Low temperatures allow documented zero-percent editable targets.");
        verify(FanCurveEvaluator.Evaluate(120, FanCurveEvaluator.CreateDefaultCurves()[1]) == 100,
            "Temperatures above the high anchor stay pinned at 100%.");
        verify(FanCurveEvaluator.Evaluate(97, FanCurveEvaluator.CreateDefaultCurves()[0]) < 100,
            "Below 98C no forced full-speed evaluator tier applies.");
        verify(FanCurveEvaluator.Evaluate(98, FanCurveEvaluator.CreateDefaultCurves()[0]) == 100 && FanCurveEvaluator.SafetyCriticalTempC==98 && FanCurveEvaluator.SafetyHardEmergencyTempC==100 && FanCurveEvaluator.SafetyTriggerHoldSeconds==2.5,
            "98C critical evaluator floor is 100%; the runtime hold is 2.5 seconds and 100C is immediate.");
        verify(FanCurveEvaluator.ApplySafetyFloor(98, 0) == 100 && FanCurveEvaluator.ApplySafetyFloor(97,5)==5 && FanCurveEvaluator.ApplySafetyFloor(60,-5)==0,
            "Emergency action cannot be suppressed by user curve; otherwise percentages remain clamped to 0..100.");
    }

    private static void ThermalDecoderChecks(Action<bool, string> verify)
    {
        verify(ZenThermalDecoder.DecodeTctlTempC(0u) == 0 && ZenThermalDecoder.DecodeTctlTempC(uint.MaxValue) == 0,
            "Empty thermal registers decode to zero.");
        verify(ZenThermalDecoder.DecodeTctlTempC(480u << 21) == 60,
            "Bits 31..21 decode in 0.125C steps.");
        verify(ZenThermalDecoder.DecodeTctlTempC((480u << 21) | (1u << 19)) == 11,
            "Bit 19 subtracts 49C when set.");
        verify(ZenThermalDecoder.DecodeTctlTempC(2047u << 21) == 0,
            "Out-of-range readings are rejected.");
    }

    private static void ButtonNameChecks(Action<bool, string> verify)
    {
        verify(XInputInterop.ParseButtonName(" lb ") == XInputButtons.LeftShoulder &&
               XInputInterop.ParseButtonName("View") == XInputButtons.Back &&
               XInputInterop.ParseButtonName("dpad_up") == XInputButtons.DPadUp,
            "Button aliases resolve regardless of case and padding.");
        verify(XInputInterop.ParseButtonName("Guide") == XInputButtons.Guide && XInputInterop.ParseButtonName("HOME")==XInputButtons.Guide && XInputInterop.ParseButtonName("XBOX")==XInputButtons.Guide &&
               XInputInterop.ParseButtonName("unknown") == XInputButtons.None,
            "Guide aliases are supported, unknown names remain rejected.");
        verify(XInputInterop.CombineMask(new[] { "A", "b", "RB" }) == (XInputButtons.A | XInputButtons.B | XInputButtons.RightShoulder),
            "CombineMask merges several button names.");
        var ordered = XInputInterop.ToButtonNames(XInputButtons.A | XInputButtons.Back | XInputButtons.DPadUp);
        verify(ordered.SequenceEqual(new[] { "BACK", "UP", "A" }),
            "ToButtonNames keeps its stable ordering.");
        verify(XInputInterop.ToButtonNames(XInputInterop.KnownNonGuideButtonsMask).Count == 14 &&
               XInputInterop.ToButtonNames(XInputButtons.Guide).SequenceEqual(new[]{ "GUIDE" }),
            "Guide is named and recorded explicitly without expanding the regular fourteen-button mask.");
    }
}
