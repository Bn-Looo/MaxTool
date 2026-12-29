using System.Buffers.Binary;
using MaxTool.Core.Analysis;
using MaxTool.Core.Models;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch5Checks
{
    public static void Run(Action<bool, string> verify)
    {
        var scratch = Path.Combine(Path.GetTempPath(), "MaxTool-rewrite5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            PeChecks(scratch, verify);
            GuardChecks(verify);
            AntiCheatChecks(scratch, verify);
            ModelChecks(verify);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
    }

    private static string PeFixture(string directory, string name, ushort machine, bool peSignature = true)
    {
        var bytes = new byte[0x100];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0x3C, 4), 0x80);
        bytes[0x80] = (byte)'P';
        bytes[0x81] = (byte)'E';
        if (!peSignature)
        {
            bytes[0x82] = 1;
        }
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x84, 2), machine);
        var path = Path.Combine(directory, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static void PeChecks(string scratch, Action<bool, string> verify)
    {
        verify(PeHeaderReader.ReadArchitecture(PeFixture(scratch, "x64.exe", 0x8664)) == PeArchitecture.X64 &&
            PeHeaderReader.ReadArchitecture(PeFixture(scratch, "x86.exe", 0x014C)) == PeArchitecture.X86 &&
            PeHeaderReader.ReadArchitecture(PeFixture(scratch, "arm.exe", 0xAA64)) == PeArchitecture.Unknown &&
            PeHeaderReader.ReadArchitecture(PeFixture(scratch, "bad.exe", 0x8664, peSignature: false)) == PeArchitecture.Unknown,
            "PE reader recognizes x64 and x86 machines and rejects unknown machines or missing PE signatures.");

        File.WriteAllBytes(Path.Combine(scratch, "short.exe"), new byte[] { 0x4D, 0x5A });
        File.WriteAllBytes(Path.Combine(scratch, "notpe.exe"), new byte[] { 1, 2, 3, 4 });
        verify(PeHeaderReader.ReadArchitecture(Path.Combine(scratch, "short.exe")) == PeArchitecture.Unknown &&
            PeHeaderReader.ReadArchitecture(Path.Combine(scratch, "notpe.exe")) == PeArchitecture.Unknown &&
            PeHeaderReader.ReadArchitecture(Path.Combine(scratch, "missing.exe")) == PeArchitecture.Unknown,
            "PE reader fails closed for short, non-MZ and missing files.");
    }

    private static void GuardChecks(Action<bool, string> verify)
    {
        var guard = new GuideMenuTriggerGuard(450, 350);
        verify(!guard.UpdateGuideState(false, false, 0),
            "Guide guard ignores releases when the button was never down.");
        verify(!guard.UpdateGuideState(true, false, 1000) && guard.UpdateGuideState(false, false, 1200),
            "Guide guard claims a solo short press at release.");
        verify(!guard.UpdateGuideState(true, false, 1300) && !guard.UpdateGuideState(false, false, 1400),
            "Guide guard suppresses a Guide release that belongs to an already claimed press.");
        verify(!guard.UpdateGuideState(true, false, 2000) && guard.UpdateGuideState(false, false, 2200),
            "Guide guard accepts the next press once the debounce window has passed.");
        verify(!guard.UpdateGuideState(true, true, 3000) && !guard.UpdateGuideState(false, false, 3100),
            "Guide guard rejects a press that was chorded with another button.");
        verify(!guard.UpdateGuideState(true, false, 4000) && !guard.UpdateGuideState(false, false, 4460),
            "Guide guard rejects long presses beyond the short-press window.");
        verify(!guard.UpdateGuideState(true, false, 5000) && guard.UpdateGuideState(false, false, 5300),
            "Guide guard accepts a solo press after an earlier rejected one.");
        verify(!guard.TryClaimQamMenuToggle(5400) && guard.TryClaimQamMenuToggle(5700) && !guard.TryClaimQamMenuToggle(5800),
            "Guide guard shares its debounce window with keyboard-triggered toggles.");
        guard.UpdateGuideState(true, false, 7000);
        guard.Reset();
        verify(!guard.UpdateGuideState(false, false, 7100),
            "Guide guard reset clears a held guide state.");

        var clamped = new GuideMenuTriggerGuard(50, 10);
        clamped.UpdateGuideState(true, false, 20000);
        verify(clamped.UpdateGuideState(false, false, 20140) && !clamped.TryClaimQamMenuToggle(20239) && clamped.TryClaimQamMenuToggle(20240),
            "Guide guard clamps the short-press and debounce settings to their minimum bounds.");
    }

    private static void AntiCheatChecks(string scratch, Action<bool, string> verify)
    {
        var game = Path.Combine(scratch, "game");
        Directory.CreateDirectory(Path.Combine(game, "paks"));
        Directory.CreateDirectory(Path.Combine(game, "BattlEye"));
        var render = Path.Combine(scratch, "render");
        Directory.CreateDirectory(render);
        File.WriteAllBytes(Path.Combine(game, "EasyAntiCheat_eos.dll"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(game, "paks", "EasyAntiCheat.txt"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(render, "vgk.sys"), Array.Empty<byte>());

        var report = AntiCheatDetector.Detect(game, render);
        verify(report.HasAntiCheat && report.RiskLevel == AntiCheatRiskLevel.HighRisk &&
            report.DetectedSystems.Contains("Easy Anti-Cheat (EAC)") &&
            report.DetectedSystems.Contains("BattlEye") &&
            report.DetectedSystems.Contains("Riot Vanguard") &&
            !report.DetectedSystems.Contains("XIGNCODE3"),
            "Anti-cheat detector scans install and render roots, matches file and directory names and skips asset folders.");

        File.WriteAllBytes(Path.Combine(game, "notes.txt"), Array.Empty<byte>());
        var empty = AntiCheatDetector.Detect(Path.Combine(scratch, "absent"));
        verify(!empty.HasAntiCheat && empty.RiskLevel == AntiCheatRiskLevel.None && empty.DetectedSystems.Count == 0,
            "Anti-cheat detector reports nothing for a missing install directory.");
    }

    private static void ModelChecks(Action<bool, string> verify)
    {
        var original = new OptiScalerConfig { Dx12Upscaler = "xess", XeFgMultiplier = 3 };
        var copy = original.Clone();
        original.Dx12Upscaler = "fsr3";
        original.XeFgMultiplier = 4;
        verify(copy.Dx12Upscaler == "xess" && copy.XeFgMultiplier == 3 && copy.SrMode == "fsr4_int8",
            "OptiScaler config clone is independent of later changes and keeps defaults.");

        var installed = new ComponentInfo { Slot = ComponentSlot.OptiPatcher, IsInstalled = true, InstalledVersion = "1.0.0", LatestVersion = "1.0.0" };
        var outdated = new ComponentInfo { Slot = ComponentSlot.OptiPatcher, IsInstalled = true, InstalledVersion = "1.0.0", LatestVersion = "1.1.0" };
        var notInstalled = new ComponentInfo { IsInstalled = false, InstalledVersion = "1.0.0", LatestVersion = "1.1.0" };
        var unknownLatest = new ComponentInfo { IsInstalled = true, InstalledVersion = "1.0.0", LatestVersion = "  " };
        verify(installed.Id == "OptiPatcher" && !installed.HasUpdate && outdated.HasUpdate &&
            !notInstalled.HasUpdate && !unknownLatest.HasUpdate,
            "Component update detection requires an install and a different non-empty latest version.");

        var result = new InjectionResult { Success = true };
        var failed = new InjectionResult();
        verify(result.Ok && !failed.Ok,
            "Injection result ok alias mirrors success.");
    }
}
