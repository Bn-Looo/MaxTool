using System.Linq;
using MaxTool.Core.Components;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;

internal static class CoreRewriteBatch18Checks
{
    public static void Run(Action<bool, string> verify)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "maxtool-b18-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            verify(InjectionEngine.AutoProxyPriority.SequenceEqual(new[] { "dxgi.dll", "winmm.dll", "version.dll", "dbghelp.dll", "winhttp.dll" }),
                "Auto proxy priority keeps its five-candidate order.");
            verify(InjectionEngine.SupportedProxyNames.Length == 8 && InjectionEngine.SupportedProxyNames[0] == "auto",
                "Supported proxy list keeps auto plus seven DLL names.");

            var engine = new InjectionEngine(
                new ComponentManager(Path.Combine(scratch, "components")),
                Path.Combine(scratch, "appdata"),
                () => 0);
            verify(engine.ReadManifest(Path.Combine(scratch, "missing")) is null,
                "A directory without a manifest reads as null.");
            verify(engine.ReadManifest("   ") is null, "A blank directory reads as null.");
            verify(engine.GetAllTrackedInjections().Count == 0,
                "An empty index exposes no tracked injections.");

            string gameDir = Path.Combine(scratch, "game");
            Directory.CreateDirectory(gameDir);
            verify(InjectionEngine.ReadOptiScalerLogSnippet(gameDir, 3) is null,
                "A missing OptiScaler log yields no snippet.");
            File.WriteAllLines(Path.Combine(gameDir, "OptiScaler.log"),
                Enumerable.Range(1, 10).Select(n => $"line-{n}").ToArray());
            string expected = string.Join(Environment.NewLine, "line-8", "line-9", "line-10");
            verify(InjectionEngine.ReadOptiScalerLogSnippet(gameDir, 3) == expected,
                "The log snippet returns the last requested lines.");
            verify(InjectionEngine.ReadOptiScalerLogSnippet(gameDir, 50)?.Split(Environment.NewLine).Length == 10,
                "A larger request returns every log line.");
            verify(InjectionEngine.ReadOptiScalerLogSnippet("   ", 3) is null,
                "A blank target directory yields no snippet.");

            var missingDir = Path.Combine(scratch, "not-there");
            var missingResult = engine.InjectAsync(
                new GameEntry { Id = "missing", Title = "Missing", InstallDirectory = missingDir, TargetRenderDirectory = missingDir },
                new OptiScalerConfig(), "OptiScalerStable", "preset").GetAwaiter().GetResult();
            verify(!missingResult.Success && missingResult.Message.Contains("不存在") && missingResult.Warnings.Count == 0,
                "A missing render directory fails cleanly before touching files.");

            var blocked = new GameEntry
            {
                Id = "ac", Title = "AC Game", InstallDirectory = gameDir, TargetRenderDirectory = gameDir,
                AntiCheat = new AntiCheatInfo { HasAntiCheat = true, DetectedSystems = new List<string> { "EAC" } }
            };
            var blockedResult = engine.InjectAsync(blocked, new OptiScalerConfig(), "OptiScalerStable", "preset").GetAwaiter().GetResult();
            verify(!blockedResult.Success && blockedResult.Message.Contains("EAC"),
                "Anti-cheat titles are refused with the detected system name.");

            var x86 = new GameEntry { Id = "x86", Title = "Old Game", InstallDirectory = gameDir, TargetRenderDirectory = gameDir, Architecture = PeArchitecture.X86 };
            var x86Result = engine.InjectAsync(x86, new OptiScalerConfig(), "OptiScalerStable", "preset").GetAwaiter().GetResult();
            verify(!x86Result.Success && x86Result.Message.Contains("x86"),
                "32-bit games are refused before component lookup.");

            var locked = new GameEntry { Id = "ro", Title = "Read Only", InstallDirectory = gameDir, TargetRenderDirectory = gameDir, IsWritable = false };
            var lockedResult = engine.InjectAsync(locked, new OptiScalerConfig(), "OptiScalerStable", "preset").GetAwaiter().GetResult();
            verify(!lockedResult.Success && lockedResult.Message.Contains("写入权限"),
                "Non-writable targets are refused.");
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); } catch { }
        }
    }
}
