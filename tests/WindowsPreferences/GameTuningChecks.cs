using Microsoft.Win32;
using System.Text.Json;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class GameTuningChecks
{
    private static int _checks;
    internal static void Run()
    {
        string stage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        for (DirectoryInfo? d = new(stage); d != null; d = d.Parent)
            Must((d.Attributes & FileAttributes.ReparsePoint) == 0, "no reparse in test tree");
        Must(new DriveInfo(Path.GetPathRoot(stage)!).DriveType == DriveType.Fixed, "local test drive only");
        string temp = Path.Combine(stage, "game-checks-" + Guid.NewGuid().ToString("N"));
        Must(!Directory.Exists(temp), "owned new fixture root");
        Directory.CreateDirectory(temp);
        try
        {
            var rows = Rows.Where(s => s.Kind == Argument.GameTuning).ToArray();
            Must(rows.Length == 30, "30 game tuning rows");
            Must(rows.Count(s => s.Machine) == 28 && rows.Count(s => !s.Machine) == 2,
                "28 machine-scoped rows and 2 current-user rows");
            Must(rows.Count(s => s.Control == "select") == 28 && rows.Count(s => s.Control == "toggle") == 2,
                "machine rows use select, current-user rows use toggle");
            foreach(var row in rows)
            {
                var shape=WindowsOptimizeGameTuning.Definition(row).Shape;
                if ((shape is not WindowsOptimizeGameTuning.Shape.Interface and not WindowsOptimizeGameTuning.Shape.Monitor)
                    && !PortableChoiceChecks.ExactChoices(row))
                    Console.WriteLine($"G6 portable contract mismatch {row.Id}: declared choices accepted={row.Choices.All(c=>AcceptsPortableValue(row,c.Value))}; malformed accepted={AcceptsPortableValue(row,"__invalid_setting_value__")}");
            }
            // Device-bound adapter/interface collections must not enter portable backup; supported typed choices may.
            Must(rows.All(s => (WindowsOptimizeGameTuning.Definition(s).Shape is WindowsOptimizeGameTuning.Shape.Interface or WindowsOptimizeGameTuning.Shape.Monitor)
                ? !s.Portable && !s.Choices.Any(c=>AcceptsPortableValue(s,c.Value))
                : PortableChoiceChecks.ExactChoices(s)), "typed portable choices only; no device-bound interface/monitor migration");
            var web = rows.Single(s => s.Id == "gaming.webview2-search");
            var webRule = WindowsOptimizeGameTuning.Definition(web);
            Must(webRule.Fields.Length == 5 && WindowsOptimizeGameTuning.AcceptsOriginal(webRule, "absent") &&
                WindowsOptimizeGameTuning.AcceptsOriginal(webRule, "2|-|-|-|-") &&
                WindowsOptimizeGameTuning.AcceptsOriginal(webRule, "1|0|0|0|0") &&
                !WindowsOptimizeGameTuning.AcceptsOriginal(webRule, "1|0") &&
                !WindowsOptimizeGameTuning.AcceptsOriginal(webRule, "x"), "webview multi-value original validation");
            var svc = rows.Single(s => s.Id == "gaming.svchost-split-threshold");
            var svcRule = WindowsOptimizeGameTuning.Definition(svc);
            Must(svc.Control == "select" && svcRule.Choices.Length == 10 &&
                svcRule.Choices[0].Value == "3670016" && svcRule.Choices[^1].Value == "134217728" &&
                WindowsOptimizeGameTuning.AcceptsOriginal(svcRule, "absent") &&
                !WindowsOptimizeGameTuning.AcceptsOriginal(svcRule, "03670016"), "svchost choices canonical");
            var dx = rows.Single(s => s.Id == "gaming.directx-flip-model");
            var dxRule = WindowsOptimizeGameTuning.Definition(dx);
            Must(!dx.Machine && WindowsOptimizeGameTuning.AcceptsOriginal(dxRule, "0") &&
                WindowsOptimizeGameTuning.AcceptsOriginal(dxRule, "absent") &&
                !WindowsOptimizeGameTuning.AcceptsOriginal(dxRule, "2"), "directx original validation");
            Must(WindowsOptimizeGameTuning.CompositeState("SwapEffectUpgradeEnable=1;GpuPreference=2;") == "1" &&
                WindowsOptimizeGameTuning.CompositeState("GpuPreference=2;") == "absent" &&
                WindowsOptimizeGameTuning.CompositeState("SwapEffectUpgradeEnable=2;") == "unsupported" &&
                WindowsOptimizeGameTuning.CompositeApply("SwapEffectUpgradeEnable=1;GpuPreference=2;", "0") ==
                    "GpuPreference=2;SwapEffectUpgradeEnable=0;" &&
                WindowsOptimizeGameTuning.CompositeState(WindowsOptimizeGameTuning.CompositeApply(
                    "SwapEffectUpgradeEnable=1;GpuPreference=2;", "0")) == "0" &&
                WindowsOptimizeGameTuning.CompositeState(WindowsOptimizeGameTuning.CompositeApply(
                    "SwapEffectUpgradeEnable=1;GpuPreference=2;", "absent")) == "absent",
                "composite DirectX string preserves other entries and round-trips");
            Must(WindowsOptimizeGameTuning.GuardLegacy(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", out string legacyMpo) &&
                legacyMpo == "gaming.disable-mpo" &&
                WindowsOptimizeGameTuning.GuardLegacy(@"HKEY_CURRENT_USER\Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", out string legacyDx) &&
                legacyDx == "gaming.directx-flip-model" &&
                WindowsOptimizeGameTuning.GuardLegacy(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{abc}", "TCPNoDelay", out string legacyNic) &&
                legacyNic == "gaming.nagle-algorithm", "legacy registry backup keys map to new ids");

            var io = new Backend(rows);
            var host = new Host(io);
            string machineRoot = Path.Combine(temp, "machine-receipts");
            string userRoot = Path.Combine(temp, "ordinary-receipts");
            var machine = new WindowsOptimizeStore(temp, machineRoot, true, (root, create) =>
            {
                Must(root == machineRoot, "temporary isolated machine store");
                if (create) { /* isolated fixture root */ }
            });
            var ordinary = new WindowsOptimizeStore(temp, userRoot);
            var service = new WindowsOptimizeService(host, ordinary, () => 1, machine);

            var all = Get(service.GetAllStates()).GetProperty("states");
            Must(!Directory.Exists(machineRoot) && !Directory.Exists(userRoot) && io.Writes == 0,
                "read-only startup never creates stores or writes");
            string unavailable = string.Join(",", rows.Where(s => !all.GetProperty(s.Id).GetProperty("canRevert").GetBoolean() &&
                all.GetProperty(s.Id).GetProperty("canApply").GetBoolean() == false).Select(s => s.Id + ":" +
                all.GetProperty(s.Id).GetProperty("unsupported").GetString()));
            Must(unavailable.Length == 0, "all rows readable and applicable at startup: " + unavailable);

            foreach (var row in rows)
            {
                var rule = WindowsOptimizeGameTuning.Definition(row);
                string initial = io.Raw[row.Id];
                var reading = WindowsOptimizeGameTuning.Read(row, io);
                int index = Array.FindIndex(reading.Options, c => c.Value != initial);
                Must(index >= 0, row.Id + " has a different option");
                string expected = reading.Options[index].Value;
                int before = io.Writes;
                string token = Token(service, row.Id, index);
                Must(io.Writes == before && io.Raw[row.Id] == initial, row.Id + " preview is read-only");
                Must(Ok(service.ApplyState(row.Id, index, token)), row.Id + " apply");
                Must(io.Writes == before + 1 && io.Raw[row.Id] == expected, row.Id + " readback equals target");
                Must(!Ok(service.ApplyState(row.Id, index, token)), row.Id + " token is single-use");
                var st = State(service, row.Id);
                Must(st.GetProperty("canRevert").GetBoolean(), row.Id + " can revert after apply");
                if (row.Machine)
                {
                    var snapshot = Get(service.ExportMachineReceipt(row.Id)).GetProperty("snapshot");
                    Must(snapshot.GetProperty("path").GetString() == rule.Path &&
                        snapshot.GetProperty("originalRaw").GetString() == initial &&
                        snapshot.GetProperty("written").GetString() == expected &&
                        snapshot.GetProperty("verified").GetBoolean(), row.Id + " exports machine backup");
                    Must(st.GetProperty("canExportBackup").GetBoolean(), row.Id + " exposes export flag");
                }
                else
                {
                    Must(!Ok(service.ExportMachineReceipt(row.Id)), row.Id + " user item has no machine backup");
                }
                Must(Ok(service.RevertItem(row.Id, Token(service, row.Id, -1))), row.Id + " revert");
                Must(io.Raw[row.Id] == initial && io.Writes == before + 2, row.Id + " exact rollback");
                var store = row.Machine ? machine : ordinary;
                Must(!store.Read(host.Desktop().Account).Claims.ContainsKey(row.Id), row.Id + " receipt cleared");
            }

            // Known empty-string choices are meaningful (a blocked marker), not malformed or absent.
            // End-to-end current-config import + approval + readback + precise restore; all uses Backend above.
            foreach (var id in new[]{"context-menu.block-ask-copilot","context-menu.block-windows-terminal"})
            {
                io.Raw[id]="absent";
                var file=Path.Combine(temp,"portable-empty-"+id+".mtcfg");
                File.WriteAllText(file,JsonSerializer.Serialize(new {schema="MaxTool.WindowsPreferences/1",items=new[]{new{id,value=""}}}));
                int before=io.Writes;
                Must(Ok(service.ImportPreset(file)) && io.Writes==before,id+" explicit empty option imports, but does not yet write");
                var preview=Get(service.PreviewPreset("current"));
                Must(preview.GetProperty("ok").GetBoolean() && preview.GetProperty("change").GetInt32()==1 &&
                    preview.GetProperty("skip").GetInt32()==0 && io.Writes==before,id+" empty target is a real previewed explicit setting");
                Must(Ok(service.ApplyPreset("current",preview.GetProperty("token").GetString()!)) && io.Raw[id]=="" && io.Writes==before+1,
                    id+" confirmed empty target written and read back");
                Must(Ok(service.RevertItem(id,Token(service,id,-1))) && io.Raw[id]=="absent",id+" exact absence restored");
            }
            {
                var file=Path.Combine(temp,"portable-invalid.mtcfg");
                File.WriteAllText(file,JsonSerializer.Serialize(new {schema="MaxTool.WindowsPreferences/1",items=new[]{new{id="explorer.shortcut-arrow",value="__invalid_setting_value__"}}}));
                int before=io.Writes;
                Must(!Ok(service.ImportPreset(file)) && io.Writes==before,"unlisted original text cannot be imported as a portable desired option");
            }

            // mixed / custom originals must be restored byte-for-byte, not merely to a known preset.
            var customWeb = "1|-|0|-|0";
            io.Raw[web.Id] = customWeb;
            Must(Ok(service.ApplyState(web.Id, 1, Token(service, web.Id, 1))), "webview mixed to disabled");
            Must(io.Raw[web.Id] == "1|0|0|0|0", "webview disabled pattern written");
            Must(Ok(service.RevertItem(web.Id, Token(service, web.Id, -1))) && io.Raw[web.Id] == customWeb,
                "webview mixed original restored exactly");
            var fse = rows.Single(s => s.Id == "gaming.fullscreen-optimizations");
            io.Raw[fse.Id] = "2|-";
            Must(Ok(service.ApplyState(fse.Id, 0, Token(service, fse.Id, 0))) && io.Raw[fse.Id] == "2|0",
                "fse writes enabled pair");
            Must(Ok(service.RevertItem(fse.Id, Token(service, fse.Id, -1))) && io.Raw[fse.Id] == "2|-",
                "fse partial original restored exactly");

            var nic = rows.Single(s => s.Id == "gaming.nagle-algorithm");
            var nicRule = WindowsOptimizeGameTuning.Definition(nic);
            string customNic = WindowsOptimizeGameTuning.BuildInterface(["ethernet", "wi-fi"], ["-", "1"], ["-", "0"]);
            io.Raw[nic.Id] = customNic;
            var nicReading = WindowsOptimizeGameTuning.Read(nic, io);
            Must(nicReading.Options.Length == 2 &&
                nicReading.Options[1].Value == WindowsOptimizeGameTuning.BuildInterface(["ethernet", "wi-fi"], ["1", "1"], ["1", "1"]),
                "nagle disabled target covers every observed interface");
            Must(Ok(service.ApplyState(nic.Id, 1, Token(service, nic.Id, 1))) && io.Raw[nic.Id] == nicReading.Options[1].Value,
                "nagle disabled reads back");
            Must(Ok(service.RevertItem(nic.Id, Token(service, nic.Id, -1))) && io.Raw[nic.Id] == customNic,
                "nagle custom per-interface values restored exactly");
            Must(WindowsOptimizeGameTuning.AcceptsOriginal(nicRule, nicReading.Options[0].Value) &&
                WindowsOptimizeGameTuning.AcceptsOriginal(nicRule, nicReading.Options[1].Value) &&
                !WindowsOptimizeGameTuning.SameScope(nicRule, customNic,
                    WindowsOptimizeGameTuning.BuildInterface(["ethernet", "usb"], ["-", "-"], ["-", "-"])),
                "nagle canonical targets accepted and interface-set change is out of scope");

            var color = rows.Single(s => s.Id == "gaming.auto-color-management");
            string customColor = WindowsOptimizeGameTuning.BuildMonitor(["DISPLAY-A", "DISPLAY-B"], ["-", "1"]);
            io.Raw[color.Id] = customColor;
            var colorReading = WindowsOptimizeGameTuning.Read(color, io);
            Must(colorReading.Options.Length == 2 &&
                colorReading.Options[0].Value == WindowsOptimizeGameTuning.BuildMonitor(["DISPLAY-A", "DISPLAY-B"], ["1", "1"]) &&
                colorReading.Options[1].Value == WindowsOptimizeGameTuning.BuildMonitor(["DISPLAY-A", "DISPLAY-B"], ["0", "0"]),
                "auto color targets enumerate supported monitors");
            Must(Ok(service.ApplyState(color.Id, 1, Token(service, color.Id, 1))) && io.Raw[color.Id] == colorReading.Options[1].Value,
                "auto color disabled reads back");
            Must(Ok(service.RevertItem(color.Id, Token(service, color.Id, -1))) && io.Raw[color.Id] == customColor,
                "auto color custom monitor values restored exactly");

            // guards: unsupported OS, unauthorized HKLM, malformed storage, external drift
            var mpo = rows.Single(s => s.Id == "gaming.disable-mpo");
            io.Supported = false;
            Must(!State(service, mpo.Id).GetProperty("canApply").GetBoolean() &&
                !WindowsOptimizeGameTuning.Request(mpo, "5", "absent", io), "unsupported OS is read-only");
            io.Supported = true;
            io.Authorized = false;
            Must(!State(service, mpo.Id).GetProperty("canApply").GetBoolean() &&
                !WindowsOptimizeGameTuning.Request(mpo, "5", "absent", io), "unauthorized machine item is read-only");
            Must(WindowsOptimizeGameTuning.Request(dx, io.Raw[dx.Id], io.Raw[dx.Id] == "1" ? "0" : "1", io),
                "current-user item needs no administrator");
            io.Authorized = true;
            io.Raw[web.Id] = "garbage";
            Must(State(service, web.Id).GetProperty("unsupported").GetString()!.Contains("格式") &&
                !State(service, web.Id).GetProperty("canApply").GetBoolean(), "malformed storage is read-only");
            io.Raw[web.Id] = customWeb;

            io.Raw[mpo.Id] = "5";
            Must(Ok(service.ApplyState(mpo.Id, 0, Token(service, mpo.Id, 0))) && io.Raw[mpo.Id] == "absent",
                "mpo disable to enable");
            int writesBeforeDrift = io.Writes;
            io.Raw[mpo.Id] = "7";
            Must(!State(service, mpo.Id).GetProperty("canRevert").GetBoolean() &&
                !Ok(service.RevertItem(mpo.Id, "drift-token")) && io.Writes == writesBeforeDrift,
                "external drift blocks restore without writing");
            io.Raw[mpo.Id] = "absent"; // external observer restores what our last write produced
            Must(Ok(service.RevertItem(mpo.Id, Token(service, mpo.Id, -1))) && io.Raw[mpo.Id] == "5",
                "restore after external confirmation writes prior value");

            Directory.CreateDirectory(Path.Combine(temp, "data"));
            File.WriteAllText(Path.Combine(temp, "data", "optimize-backup.json"),
                "{\"reg|HKEY_LOCAL_MACHINE\\\\SOFTWARE\\\\Microsoft\\\\Windows\\\\Dwm|OverlayTestMode\":{\"Kind\":\"reg\",\"Exists\":true}}");
            Must(State(service, mpo.Id).GetProperty("unsupported").GetString()!.Contains("旧版还原记录"),
                "legacy registry backup blocks the same item");
            Console.WriteLine("PASS game tuning logic " + _checks + " assertions (fake registry backend, isolated stores)");
        }
        finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }
    }

    private sealed class Backend : WindowsOptimizeGameTuning.IGameBackend
    {
        internal readonly Dictionary<string, string> Raw = new(StringComparer.Ordinal);
        internal int Writes;
        internal bool Authorized = true, Supported = true;
        internal Backend(Setting[] rows)
        {
            foreach (var row in rows) Raw[row.Id] = Initial(WindowsOptimizeGameTuning.Definition(row));
        }
        private static string Initial(WindowsOptimizeGameTuning.Rule rule) => rule.Shape switch
        {
            WindowsOptimizeGameTuning.Shape.Interface =>
                WindowsOptimizeGameTuning.BuildInterface(["ethernet", "wi-fi"], ["-", "1"], ["-", "0"]),
            WindowsOptimizeGameTuning.Shape.Monitor =>
                WindowsOptimizeGameTuning.BuildMonitor(["DISPLAY-A", "DISPLAY-B"], ["-", "1"]),
            WindowsOptimizeGameTuning.Shape.Composite => "1",
            WindowsOptimizeGameTuning.Shape.Multi => rule.Id == "gaming.webview2-search" ? "1|-|0|-|0" : "2|-",
            _ => rule.Choices[0].Value == "absent" ? rule.Choices[1].Value : rule.Choices[0].Value
        };
        public string? VersionBlock(WindowsOptimizeGameTuning.Rule rule) => Supported ? null : "isolated disallowed version";
        public bool CanWrite(WindowsOptimizeGameTuning.Rule rule) => Authorized || rule.Hive == "HKCU";
        public string Read(WindowsOptimizeGameTuning.Rule rule) => Raw[rule.Id];
        public bool CompareAndWrite(WindowsOptimizeGameTuning.Rule rule, string expected, string target)
        {
            if (!CanWrite(rule) || Raw[rule.Id] != expected) return false;
            Writes++;
            Raw[rule.Id] = target;
            return Raw[rule.Id] == target;
        }
    }

    private sealed class Host(Backend io) : IWindowsPreferenceHost
    {
        public PreferenceDesktop Desktop() => new("fixture-owner", 1, 2, 3);
        public bool PageAvailable(string id) => false;
        public void OpenPage(string id) => throw new InvalidOperationException();
        public PreferenceReading Read(Setting setting) => setting.Kind == Argument.GameTuning
            ? WindowsOptimizeGameTuning.Read(setting, io) : new("", [], "not in game test");
        public bool Request(Setting setting, string expected, string value, PreferenceDesktop d) =>
            setting.Kind == Argument.GameTuning && d == Desktop() &&
            WindowsOptimizeGameTuning.Request(setting, expected, value, io);
    }

    private static JsonElement Get(object value) => JsonSerializer.SerializeToElement(value);
    private static bool Ok(object result) => Get(result).GetProperty("ok").GetBoolean();
    private static JsonElement State(WindowsOptimizeService service, string id) =>
        Get(service.GetAllStates()).GetProperty("states").GetProperty(id);
    private static string Observation(WindowsOptimizeService service, string id) =>
        State(service, id).GetProperty("observation").GetString()!;
    private static string Token(WindowsOptimizeService service, string id, int index)
    {
        var preview = Get(service.PreviewItem(id, index, index < 0, Observation(service, id)));
        Must(preview.GetProperty("ok").GetBoolean(), id + " preview " + preview);
        return preview.GetProperty("token").GetString()!;
    }
    private static void Must(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        _checks++;
    }

    internal static void RunRealRead()
    {
        foreach (var row in Rows.Where(s => s.Kind == Argument.GameTuning))
        {
            var rule = WindowsOptimizeGameTuning.Definition(row);
            var reading = WindowsOptimizeGameTuning.Read(row);
            Must(reading.Guard != null || WindowsOptimizeGameTuning.AcceptsOriginal(rule, reading.Raw),
                row.Id + " real read produced a recognized value or an explicit guard");
            Console.WriteLine("READ " + row.Id + " raw=" + reading.Raw + " label=" +
                row.Display(reading.Raw, reading.Options) + " guard=" + (reading.Guard ?? "-"));
        }
        Console.WriteLine("PASS game tuning real read-only snapshot " + _checks + " assertions");
    }

    // Real registry I/O against a throwaway HKCU probe root that mirrors each rule's
    // compiled path. No live Windows setting is touched; the probe tree is deleted.
    internal static void RunRealRegistry()
    {
        string probe = "Software\\MaxTool-Verify-GameTuning-" + Guid.NewGuid().ToString("N");
        using var root = Registry.CurrentUser.CreateSubKey(probe, writable: true)!;
        try
        {
            foreach (var row in Rows.Where(s => s.Kind == Argument.GameTuning))
            {
                var rule = WindowsOptimizeGameTuning.Definition(row);
                using (var key = root.CreateSubKey(rule.Path, writable: true)!)
                {
                    switch (rule.Shape)
                    {
                        case WindowsOptimizeGameTuning.Shape.Single:
                        {
                            string seed = rule.Choices[1].Value;
                            if (seed != "absent") key.SetValue(rule.Fields[0], unchecked((int)uint.Parse(seed)), RegistryValueKind.DWord);
                            break;
                        }
                        case WindowsOptimizeGameTuning.Shape.Multi:
                        {
                            if (rule.Id == "gaming.webview2-search")
                            {
                                key.SetValue(rule.Fields[0], 1, RegistryValueKind.DWord);
                                key.SetValue(rule.Fields[2], 0, RegistryValueKind.DWord);
                                key.SetValue(rule.Fields[4], 0, RegistryValueKind.DWord);
                            }
                            else key.SetValue(rule.Fields[0], 2, RegistryValueKind.DWord);
                            break;
                        }
                        case WindowsOptimizeGameTuning.Shape.Composite:
                            key.SetValue(rule.Fields[0], "GpuPreference=2;SwapEffectUpgradeEnable=1;", RegistryValueKind.String);
                            break;
                        case WindowsOptimizeGameTuning.Shape.Interface:
                        {
                            using var a = key.CreateSubKey("probe-a", writable: true)!;
                            a.SetValue(rule.Fields[0], 2, RegistryValueKind.DWord);
                            using var b = key.CreateSubKey("probe-b", writable: true)!;
                            b.SetValue(rule.Fields[1], 0, RegistryValueKind.DWord);
                            break;
                        }
                        case WindowsOptimizeGameTuning.Shape.Monitor:
                        {
                            using var a = key.CreateSubKey("probe-a", writable: true)!;
                            a.SetValue("AutoColorManagementSupported", 1, RegistryValueKind.DWord);
                            a.SetValue(rule.Fields[0], 1, RegistryValueKind.DWord);
                            using var b = key.CreateSubKey("probe-b", writable: true)!;
                            b.SetValue("AutoColorManagementSupported", 1, RegistryValueKind.DWord);
                            break;
                        }
                    }
                }
                string initial = WindowsOptimizeGameTuning.ReadRule(root, rule);
                Must(WindowsOptimizeGameTuning.AcceptsOriginal(rule, initial), row.Id + " real registry original recognized");
                var options = WindowsOptimizeGameTuning.Options(rule, initial);
                string? target = options.Select(c => c.Value).FirstOrDefault(v => v != initial);
                Must(target != null, row.Id + " real registry has a different target");
                Must(WindowsOptimizeGameTuning.WriteRule(root, rule, initial, target!), row.Id + " real registry write");
                Must(WindowsOptimizeGameTuning.ReadRule(root, rule) == target, row.Id + " real registry readback");
                Must(!WindowsOptimizeGameTuning.WriteRule(root, rule, initial, target!), row.Id + " stale expectation rejected");
                Must(WindowsOptimizeGameTuning.WriteRule(root, rule, target!, initial), row.Id + " real registry restore");
                Must(WindowsOptimizeGameTuning.ReadRule(root, rule) == initial, row.Id + " real registry restored exactly");
                Console.WriteLine("REG " + row.Id + " " + initial + " -> " + target + " -> restored");
            }
            Console.WriteLine("PASS game tuning real registry probe " + _checks + " assertions (temporary HKCU probe key)");
        }
        finally
        {
            root.Dispose();
            try { Registry.CurrentUser.DeleteSubKeyTree(probe, throwOnMissingSubKey: false); } catch { }
        }
    }
}
