using MaxTool.Core.Analysis;
using MaxTool.Core.Models;
using MaxTool.Core.Process;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch6Checks
{
    public static void Run(Action<bool, string> verify)
    {
        CpuChecks(verify);
        IsolatorChecks(verify);
        var scratch = Path.Combine(Path.GetTempPath(), "MaxTool-rewrite6-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            ResolverChecks(scratch, verify);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
    }

    private static CpuSetCoreDescriptor Core(uint id, ushort group, byte logical, byte core, byte llc, byte eff)
        => new(id, group, logical, core, llc, eff);

    private static void CpuChecks(Action<bool, string> verify)
    {
        var hybrid = CpuTopologyInspector.Analyze(new[]
        {
            Core(1, 0, 0, 0, 0, 1), Core(2, 0, 0, 1, 0, 1),
            Core(3, 0, 0, 2, 1, 0), Core(4, 0, 0, 3, 1, 0),
        }, new[] { 32768, 16384 });
        verify(hybrid.Kind == CpuTopologyKind.HybridBigLittle && hybrid.PhysicalCoreCount == 4 &&
            hybrid.LogicalProcessorCount == 4 && hybrid.PerformanceCoreCount == 2 && hybrid.EfficiencyCoreCount == 2 &&
            hybrid.L3ClusterCount == 2 && hybrid.TotalL3SizeMb == 48 &&
            hybrid.SummaryBadge == "异构 2大+2能效核 · 48MB L3" &&
            hybrid.BackgroundCpuSetIds.SequenceEqual(new uint[] { 3, 4 }) &&
            hybrid.PrimaryGameCpuSetIds.SequenceEqual(new uint[] { 1, 2 }) &&
            hybrid.AllCpuSetIds.SequenceEqual(new uint[] { 1, 2, 3, 4 }),
            "CPU topology detects hybrid big/little cores and splits game and background ids by efficiency class.");

        var dual = new List<CpuSetCoreDescriptor>();
        for (byte core = 0; core < 12; core++)
        {
            dual.Add(Core((uint)(10 + core), 0, core, core, (byte)(core < 6 ? 0 : 1), 1));
        }
        var dualResult = CpuTopologyInspector.Analyze(dual);
        verify(dualResult.Kind == CpuTopologyKind.DualCcdHomogeneous && dualResult.PhysicalCoreCount == 12 &&
            dualResult.L3ClusterCount == 2 && dualResult.SummaryBadge == "2CCD 12核" &&
            dualResult.PrimaryGameCpuSetIds.SequenceEqual(new uint[] { 10, 11, 12, 13, 14, 15 }) &&
            dualResult.BackgroundCpuSetIds.SequenceEqual(new uint[] { 16, 17, 18, 19, 20, 21 }),
            "CPU topology detects dual CCD by cache domains and assigns the first domain to games.");

        var dualBySize = new List<CpuSetCoreDescriptor>();
        for (byte core = 0; core < 12; core++)
        {
            dualBySize.Add(Core((uint)(30 + core), 0, core, core, 0, 1));
        }
        var dualSizeResult = CpuTopologyInspector.Analyze(dualBySize, new[] { 32768, 32768 });
        verify(dualSizeResult.Kind == CpuTopologyKind.DualCcdHomogeneous && dualSizeResult.TotalL3SizeMb == 64 &&
            dualSizeResult.SummaryBadge == "2CCD 12核 · 64MB L3" &&
            dualSizeResult.PrimaryGameCpuSetIds.Length == 6 && dualSizeResult.BackgroundCpuSetIds.Length == 6 &&
            dualSizeResult.PrimaryGameCpuSetIds[0] == 30 && dualSizeResult.BackgroundCpuSetIds[0] == 36,
            "CPU topology falls back to first-half/second-half assignment for large dual-cache CPUs without LLC indices.");

        var single = new List<CpuSetCoreDescriptor>();
        for (byte core = 0; core < 8; core++)
        {
            single.Add(Core((uint)(core + 1), 0, core, core, 0, 1));
        }
        var singleResult = CpuTopologyInspector.Analyze(single, new[] { 32768 });
        verify(singleResult.Kind == CpuTopologyKind.SingleCcdHomogeneous && singleResult.TotalL3SizeMb == 32 &&
            singleResult.SummaryBadge == "单CCD 8核 · 32MB L3" &&
            singleResult.StrategyHint == "闲置核 CC6 深睡 + EPP 稳压 · 后台收敛末尾 2 核" &&
            singleResult.BackgroundCpuSetIds.SequenceEqual(new uint[] { 7, 8 }) &&
            singleResult.PrimaryGameCpuSetIds.SequenceEqual(new uint[] { 1, 2, 3, 4, 5, 6 }),
            "CPU topology reserves the last two cores of an 8-core single CCD for background work.");

        var tiny = CpuTopologyInspector.Analyze(new[] { Core(1, 0, 0, 0, 0, 1), Core(2, 0, 0, 1, 0, 1) }, new[] { 512 });
        verify(tiny.Kind == CpuTopologyKind.SingleCcdHomogeneous && tiny.TotalL3SizeMb == 0 &&
            tiny.SummaryBadge == "单CCD 2核" &&
            tiny.StrategyHint == "闲置核 CC6 深睡 + EPP 稳压" &&
            tiny.BackgroundCpuSetIds.Length == 0 && tiny.PrimaryGameCpuSetIds.SequenceEqual(new uint[] { 1, 2 }),
            "CPU topology leaves small single-CCD CPUs unpartitioned and hides sub-megabyte L3 totals.");

        var smt = CpuTopologyInspector.Analyze(new[]
        {
            Core(1, 0, 0, 0, 0, 1), Core(2, 0, 1, 0, 0, 1),
            Core(3, 0, 0, 1, 0, 1), Core(4, 0, 1, 1, 0, 1),
        });
        verify(smt.PhysicalCoreCount == 2 && smt.LogicalProcessorCount == 4 &&
            smt.SummaryBadge == "单CCD 2核" && smt.AllCpuSetIds.SequenceEqual(new uint[] { 1, 2, 3, 4 }),
            "CPU topology counts physical cores by group and core index while keeping all logical processors.");

        var ordered = CpuTopologyInspector.Analyze(new[]
        {
            Core(9, 1, 0, 0, 0, 1), Core(5, 0, 0, 1, 0, 1), Core(3, 0, 0, 0, 0, 1),
        });
        verify(ordered.AllCpuSetIds.SequenceEqual(new uint[] { 3, 5, 9 }),
            "CPU topology orders descriptors by group, core and logical index.");

        var empty = CpuTopologyInspector.Analyze(Array.Empty<CpuSetCoreDescriptor>());
        var logical = Math.Max(1, Environment.ProcessorCount);
        verify(empty.Kind == CpuTopologyKind.SingleCcdHomogeneous && empty.LogicalProcessorCount == logical &&
            empty.PhysicalCoreCount == Math.Max(1, logical / 2) && empty.TotalL3SizeMb == 0 &&
            empty.SummaryBadge == $"{Math.Max(1, logical / 2)}核 {logical}线程" &&
            empty.StrategyHint == "闲置核休眠 + EPP 稳压",
            "CPU topology falls back to processor count when Windows exposes no CPU set table.");
    }

    private static void IsolatorChecks(Action<bool, string> verify)
    {
        var self = Environment.ProcessId;
        verify(!BackgroundEcoIsolator.ShouldIsolateProcess(4, "chrome", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(self, "chrome", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome", null, 500, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "  ", null, 0, null, null),
            "Eco isolator never picks system, self, active-game or nameless processes.");

        verify(BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome", null, 0, null, null) &&
            BackgroundEcoIsolator.ShouldIsolateProcess(500, "CHROME.EXE", null, 0, null, null) &&
            BackgroundEcoIsolator.ShouldIsolateProcess(500, "OneDrive.exe", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "explorer", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "explorer.exe", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "steam.exe", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "msedgewebview2.exe", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "MaxTool.App.exe", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome.exe.exe", null, 0, null, null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "notepad", null, 0, null, null),
            "Eco isolator accepts only known background clutter and rejects protected or unknown names.");

        verify(!BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome", @"C:\Games\A\chrome.exe", 0, @"C:\Games\A", null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome", @"C:\Games\A\tools\chrome.exe", 0, @"C:\Games\A", null) &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome", @"C:\Games\B\chrome.exe", 0, @"C:\Games\A", @"C:\Games\B") &&
            !BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome", @"C:\Games\A\..\B\chrome.exe", 0, @"C:\Games\A", @"C:\Games\B") &&
            BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome", @"C:\Games\AB\chrome.exe", 0, @"C:\Games\A", null) &&
            BackgroundEcoIsolator.ShouldIsolateProcess(500, "chrome", @"C:\Games\A\..\B\chrome.exe", 0, @"C:\Games\A", null),
            "Eco isolator skips executables inside game install and render trees without prefix false positives.");
    }

    private static void Write(string path, int bytes = 16)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    private static void ResolverChecks(string scratch, Action<bool, string> verify)
    {
        var unityRoot = Path.Combine(scratch, "unity");
        Write(Path.Combine(unityRoot, "UnityPlayer.dll"));
        Write(Path.Combine(unityRoot, "Game.exe"), 100);
        Write(Path.Combine(unityRoot, "launcher.exe"), 900);
        Write(Path.Combine(unityRoot, "unins000.exe"), 900);
        Write(Path.Combine(unityRoot, "nvngx_dlss.dll"));
        Write(Path.Combine(unityRoot, "libxess.dll"));
        Write(Path.Combine(unityRoot, "ffx_fsr2_api_x64.dll"));
        Write(Path.Combine(unityRoot, "sl.interposer.dll"));
        Write(Path.Combine(unityRoot, "unrelated.dll"));

        var layout = ExecutableResolver.Resolve(unityRoot);
        verify(layout.Engine == GameEngine.Unity && layout.MainExecutablePath is not null &&
            Path.GetFileName(layout.MainExecutablePath) == "Game.exe" &&
            layout.TargetRenderDirectory == unityRoot && layout.IsWritable &&
            layout.Upscalers.HasDlss && !layout.Upscalers.HasDlssG && layout.Upscalers.HasXeSs &&
            layout.Upscalers.HasFsr && layout.Upscalers.HasStreamline &&
            layout.Upscalers.DetectedDlls.Count == 4 &&
            layout.Upscalers.DetectedDlls.SequenceEqual(new[] { "ffx_fsr2_api_x64.dll", "libxess.dll", "nvngx_dlss.dll", "sl.interposer.dll" }),
            "Resolver finds the Unity game executable, ignores excluded helper exes and reports upscaler DLLs.");

        var redRoot = Path.Combine(scratch, "red");
        Directory.CreateDirectory(Path.Combine(redRoot, "r6"));
        Write(Path.Combine(redRoot, "bin", "x64", "RDR2.exe"), 80);
        Write(Path.Combine(redRoot, "bin", "x64", "updater.exe"), 400);
        var red = ExecutableResolver.Resolve(redRoot);
        verify(red.Engine == GameEngine.RedEngine && red.MainExecutablePath is not null &&
            Path.GetFileName(red.MainExecutablePath) == "RDR2.exe" &&
            red.TargetRenderDirectory == Path.Combine(redRoot, "bin", "x64"),
            "Resolver detects Red Engine by bin/x64 plus r6 and targets bin/x64.");

        var unrealRoot = Path.Combine(scratch, "unreal");
        Directory.CreateDirectory(Path.Combine(unrealRoot, "Engine", "Binaries"));
        verify(ExecutableResolver.DetectEngine(unrealRoot) == GameEngine.Unreal &&
            ExecutableResolver.DetectEngine(Path.Combine(scratch, "empty")) == GameEngine.Native,
            "Engine detection recognizes Unreal by Engine/Binaries and defaults to native otherwise.");

        var knownRoot = Path.Combine(scratch, "known");
        var knownExe = Path.Combine(knownRoot, "nested", "launcher.exe");
        Write(knownExe);
        var knownLayout = ExecutableResolver.Resolve(knownRoot, knownExe);
        verify(knownLayout.MainExecutablePath == knownExe &&
            knownLayout.TargetRenderDirectory == Path.GetDirectoryName(knownExe),
            "Resolver falls back to the caller-provided executable directory when no scored exe exists.");

        var missing = ExecutableResolver.Resolve(Path.Combine(scratch, "absent"), "C:\\nowhere\\game.exe");
        verify(missing.Engine == GameEngine.Unknown && missing.Architecture == PeArchitecture.Unknown &&
            !missing.IsWritable && missing.MainExecutablePath == "C:\\nowhere\\game.exe" &&
            missing.Upscalers.DetectedDlls.Count == 0,
            "Resolver returns an unknown non-writable layout for missing directories.");

        verify(ExecutableResolver.CheckDirectoryWritable(unityRoot) &&
            !ExecutableResolver.CheckDirectoryWritable(Path.Combine(scratch, "absent")) &&
            !ExecutableResolver.CheckDirectoryWritable(" ") &&
            Directory.GetFiles(unityRoot, ".maxtool_probe_*").Length == 0,
            "Directory writability probe succeeds, cleans up and fails closed for missing directories.");
    }
}
