using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class ExplorerNodeChecks
{
    private const string DesktopPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\MyComputer\NameSpace\{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}";
    private static int _checks;
    private static readonly string[] Ids =
    [
        "devices.numlock-at-startup", "explorer.thumbnail-cache-cleanup",
        "explorer.thispc-folder-desktop", "explorer.thispc-folder-documents", "explorer.thispc-folder-downloads",
        "explorer.thispc-folder-music", "explorer.thispc-folder-pictures", "explorer.thispc-folder-videos",
        "explorer.duplicate-removable-drives", "explorer.3d-objects"
    ];

    internal static void Run()
    {
        string stage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        for (DirectoryInfo? d = new(stage); d != null; d = d.Parent)
            Must((d.Attributes & FileAttributes.ReparsePoint) == 0, "no reparse in test tree");
        Must(new DriveInfo(Path.GetPathRoot(stage)!).DriveType == DriveType.Fixed, "local test drive only");
        string temp = Path.Combine(stage, "private-hive-c3-" + Guid.NewGuid().ToString("N"));
        Must(!Directory.Exists(temp) && Path.GetDirectoryName(temp) == stage, "owned new fixture root");
        Directory.CreateDirectory(temp);
        try
        {
            var rows = Rows.Where(s => s.Kind == Argument.GameTuning && Ids.Contains(s.Id)).ToArray();
            Must(rows.Length == 10, "10 explorer/numlock rows registered");
            Must(rows.All(s => s.Machine && s.Control == "select" && PortableChoiceChecks.ExactChoices(s)), "all 10 are machine-scoped select rows");
            RunFake(temp, rows);
            RunHive(temp, rows);
        }
        finally { PrivateAppearanceHiveChecks.EraseOwnedFixture(temp, stage); }
        Console.WriteLine("PASS explorer node logic " + _checks + " assertions (fake backend + private hive, isolated stores)");
    }

    private static void RunFake(string temp, Setting[] rows)
    {
        var io = new Backend(rows);
        var host = new Host(io);
        string machineRoot = Path.Combine(temp, "machine-receipts");
        string userRoot = Path.Combine(temp, "ordinary-receipts");
        var machine = new WindowsOptimizeStore(temp, machineRoot, true, (root, create) =>
        {
            Must(root == machineRoot, "temporary isolated machine store");
        });
        var ordinary = new WindowsOptimizeStore(temp, userRoot);
        var service = new WindowsOptimizeService(host, ordinary, () => 1, machine);
        var all = Get(service.GetAllStates()).GetProperty("states");
        Must(!Directory.Exists(machineRoot) && !Directory.Exists(userRoot) && io.Writes == 0,
            "read-only startup never creates stores or writes");
        Must(rows.All(s => !all.GetProperty(s.Id).GetProperty("canRevert").GetBoolean() &&
            all.GetProperty(s.Id).GetProperty("canApply").GetBoolean()), "all 10 readable and applicable at startup");
        foreach (var row in rows)
        {
            string initial = io.Raw[row.Id];
            var reading = WindowsOptimizeGameTuning.Read(row, io);
            Must(reading.Guard == null && reading.Raw == initial, row.Id + " initial read");
            int index = Array.FindIndex(reading.Options, c => c.Value != initial);
            Must(index >= 0, row.Id + " has a different option");
            string target = reading.Options[index].Value;
            Must(WindowsOptimizeGameTuning.AcceptsOriginal(WindowsOptimizeGameTuning.Definition(row), target),
                row.Id + " option accepted");
            int before = io.Writes;
            string token = Token(service, row.Id, index);
            Must(io.Writes == before && io.Raw[row.Id] == initial, row.Id + " preview is read-only");
            Must(Ok(service.ApplyState(row.Id, index, token)), row.Id + " apply");
            Must(io.Writes == before + 1 && io.Raw[row.Id] == target, row.Id + " readback equals target");
            Must(!Ok(service.ApplyState(row.Id, index, token)), row.Id + " token is one-use");
            Must(Ok(service.RevertItem(row.Id, Token(service, row.Id, -1))), row.Id + " revert");
            Must(io.Raw[row.Id] == initial, row.Id + " exact original restored");
        }
        var numlock = rows.Single(s => s.Id == "devices.numlock-at-startup");
        var thumb = rows.Single(s => s.Id == "explorer.thumbnail-cache-cleanup");
        string numlockInitial = io.Raw[numlock.Id];
        io.Authorized = false;
        Must(WindowsOptimizeGameTuning.Read(numlock, io).Guard != null &&
            !WindowsOptimizeGameTuning.Request(numlock, numlockInitial, WindowsOptimizeGameTuning.Definition(numlock).Choices[1].Value, io),
            "unprivileged HKU item is read-only");
        Must(!State(service, numlock.Id).GetProperty("canApply").GetBoolean(), "unprivileged preview blocked");
        io.Authorized = true;
        string thumbInitial = io.Raw[thumb.Id];
        io.Raw[thumb.Id] = "garbage";
        Must(WindowsOptimizeGameTuning.Read(thumb, io).Guard != null &&
            !State(service, thumb.Id).GetProperty("canApply").GetBoolean(), "malformed paired storage is read-only");
        io.Raw[thumb.Id] = thumbInitial;
        Must(WindowsOptimizeGameTuning.GuardLegacy(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache", "Autorun", out string legacyThumb) &&
            legacyThumb == "explorer.thumbnail-cache-cleanup" &&
            WindowsOptimizeGameTuning.GuardLegacy(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\MyComputer\NameSpace\{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}", "HiddenByDefault", out string legacyFolder) &&
            legacyFolder == "explorer.thispc-folder-desktop" &&
            WindowsOptimizeGameTuning.GuardLegacy(@"HKEY_USERS\.DEFAULT\Control Panel\Keyboard", "InitialKeyboardIndicators", out string legacyNum) &&
            legacyNum == "devices.numlock-at-startup", "legacy backup paths map to the new ids");
    }

    private static void RunHive(string temp, Setting[] rows)
    {
        SafeRegistryHandle? handle = null;
        int rc = RegLoadAppKeyW(Path.Combine(temp, "c3.dat"), out var opened, 0x2001f, 1, 0);
        handle = opened;
        if (rc != 0 || handle == null || handle.IsInvalid) throw new Win32Exception(rc);
        try
        {
            using var hive = RegistryKey.FromHandle(handle);
            using var r64 = hive.CreateSubKey("v64", true);
            using var r32 = hive.CreateSubKey("v32", true);
            using var hku = hive.CreateSubKey("hku", true);
            var roots = new WindowsOptimizeGameTuning.RootSet(r64, r32, hku);
            foreach (var row in rows)
            {
                var rule = WindowsOptimizeGameTuning.Definition(row);
                SeedRule(rule, r64, r32, hku);
                string raw = WindowsOptimizeGameTuning.ReadRule(roots, rule);
                Must(WindowsOptimizeGameTuning.AcceptsOriginal(rule, raw), row.Id + " private hive original accepted");
                Must(WindowsOptimizeGameTuning.Describe(row, raw).Length > 0, row.Id + " private hive raw described");
                var options = WindowsOptimizeGameTuning.Options(rule, raw);
                int index = Array.FindIndex(options, c => c.Value != raw);
                Must(index >= 0, row.Id + " private hive has a different option");
                string target = options[index].Value;
                Must(WindowsOptimizeGameTuning.WriteRule(roots, rule, raw, target), row.Id + " private hive write");
                Must(WindowsOptimizeGameTuning.ReadRule(roots, rule) == target, row.Id + " private hive readback");
                Must(!WindowsOptimizeGameTuning.WriteRule(roots, rule, raw, target), row.Id + " private hive stale expectation rejected");
                Must(WindowsOptimizeGameTuning.WriteRule(roots, rule, target, raw), row.Id + " private hive restore");
                Must(WindowsOptimizeGameTuning.ReadRule(roots, rule) == raw, row.Id + " private hive exact original restored");
            }
            using (var key = r64.OpenSubKey(DesktopPath, false))
            {
                Must(key != null && key.GetValue("") as string == "CLSID_ThisPCDesktopRegFolder" &&
                    key.GetValue("HiddenByDefault") is int hidden && hidden == 1,
                    "desktop node default value and HiddenByDefault survived hide/show restore");
            }
            foreach (var view in new[] { r64, r32 })
            {
                using var key = view.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache", false);
                Must(key != null && key.GetValue("ReserveIDHint") is int hint && hint == 2 &&
                    key.GetValue("Autorun") is int run && run == 3, "thumbnail cache other values preserved");
            }
            using (var key = r32.OpenSubKey(DesktopPath, true))
            {
                Must(key != null, "r32 desktop node exists before tamper");
                using var sub = key!.CreateSubKey("extra", true);
            }
            Must(WindowsOptimizeGameTuning.ReadRule(roots, WindowsOptimizeGameTuning.Definition(rows.Single(s => s.Id == "explorer.thispc-folder-desktop"))) == "unsupported",
                "node with subkey is read-only");
        }
        finally { handle?.Close(); }
    }

    private static void SeedRule(WindowsOptimizeGameTuning.Rule rule, RegistryKey r64, RegistryKey r32, RegistryKey hku)
    {
        if (rule.Id == "devices.numlock-at-startup")
        {
            using var a = r64.CreateSubKey(rule.Path, true);
            a.SetValue(rule.Fields[0], "2", RegistryValueKind.String);
            using var b = hku.CreateSubKey(@".DEFAULT\" + rule.Path, true);
            b.SetValue(rule.Fields[0], "2147483648", RegistryValueKind.String);
            return;
        }
        foreach (var root in new[] { r64, r32 })
        {
            if (rule.Id == "explorer.thumbnail-cache-cleanup")
            {
                using var k = root.CreateSubKey(rule.Path, true);
                k.SetValue("", "{889900c3-59f3-4c2f-ae21-a409ea01e605}", RegistryValueKind.String);
                k.SetValue("Autorun", 3, RegistryValueKind.DWord);
                k.SetValue("ReserveIDHint", 2, RegistryValueKind.DWord);
            }
            else if (rule.Shape == WindowsOptimizeGameTuning.Shape.ViewsKey)
            {
                using var k = root.CreateSubKey(rule.Path, true);
                k.SetValue("", rule.Fields.Length == 0 ? "Removable Drives" : "CLSID_ThisPCDesktopRegFolder", RegistryValueKind.String);
                if (rule.Fields.Length > 0) k.SetValue(rule.Fields[0], 1, RegistryValueKind.DWord);
            }
        }
    }

    private sealed class Backend : WindowsOptimizeGameTuning.IGameBackend
    {
        internal readonly Dictionary<string, string> Raw = new(StringComparer.Ordinal);
        internal int Writes;
        internal bool Authorized = true;
        internal Backend(Setting[] rows)
        {
            foreach (var row in rows) Raw[row.Id] = Initial(WindowsOptimizeGameTuning.Definition(row));
        }
        private static string Initial(WindowsOptimizeGameTuning.Rule rule) => rule.Id switch
        {
            "devices.numlock-at-startup" => WindowsOptimizeGameTuning.Pack("r1:", "=2", "=2147483648"),
            "explorer.thumbnail-cache-cleanup" => WindowsOptimizeGameTuning.Pack("v1:", "3", "1"),
            "explorer.duplicate-removable-drives" => WindowsOptimizeGameTuning.Pack("k1:",
                WindowsOptimizeGameTuning.KeyPack(("", 's', "Removable Drives")), "absent"),
            _ when rule.Shape == WindowsOptimizeGameTuning.Shape.ViewsKey => WindowsOptimizeGameTuning.Pack("k1:",
                WindowsOptimizeGameTuning.KeyPack(("", 's', "CLSID_ThisPCDesktopRegFolder"), ("HiddenByDefault", 'd', "1")), "absent"),
            _ => rule.Choices[0].Value
        };
        public string? VersionBlock(WindowsOptimizeGameTuning.Rule rule) => null;
        public bool CanWrite(WindowsOptimizeGameTuning.Rule rule) => Authorized || rule.Hive == "HKCU";
        public string Read(WindowsOptimizeGameTuning.Rule rule) => Raw[rule.Id];
        public bool CompareAndWrite(WindowsOptimizeGameTuning.Rule rule, string expected, string target)
        {
            if (!CanWrite(rule) || Raw[rule.Id] != expected) return false;
            Writes++;
            Raw[rule.Id] = target;
            return true;
        }
    }

    private sealed class Host(Backend io) : IWindowsPreferenceHost
    {
        public PreferenceDesktop Desktop() => new("fixture-owner", 1, 2, 3);
        public bool PageAvailable(string id) => false;
        public void OpenPage(string id) => throw new InvalidOperationException();
        public PreferenceReading Read(Setting setting) => setting.Kind == Argument.GameTuning
            ? WindowsOptimizeGameTuning.Read(setting, io) : new("", [], "not in explorer node test");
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

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegLoadAppKeyW(string path, out SafeRegistryHandle key, uint rights, uint options, uint reserved);
}
