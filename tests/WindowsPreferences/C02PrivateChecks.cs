using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class C02PrivateChecks
{
    private static int checks;
    private static readonly string[] Roster =
    [
        "desktop.dwm-composition", "taskbar.copilot-button", "taskbar.copilot-pwa-pin", "taskbar.small-icons",
        "privacy.preinstalled-apps-history", "privacy.timeline-suggestions", "privacy.copilot-availability"
    ];

    internal static void Run()
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        for (DirectoryInfo? dir = new(root); dir != null; dir = dir.Parent)
            Must((dir.Attributes & FileAttributes.ReparsePoint) == 0, "no reparse in fixture path");
        Must(new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Fixed, "fixed local build fixture");
        string temp = Path.Combine(root, "private-hive-c02-" + Guid.NewGuid().ToString("N"));
        Must(Path.GetDirectoryName(temp) == root && !Directory.Exists(temp) && !File.Exists(temp), "owned fresh temp folder");
        Directory.CreateDirectory(temp);
        SafeRegistryHandle? handle = null;
        try
        {
            int err = RegLoadAppKeyW(Path.Combine(temp, "prefs.dat"), out handle, 0x2001f, 1, 0);
            if (err != 0 || handle.IsInvalid) throw new Win32Exception(err);
            using var hive = RegistryKey.FromHandle(handle);
            var host = new FakeDesktop(hive);
            var service = new WindowsOptimizeService(host, new WindowsOptimizeStore(temp, Path.Combine(temp, "journal")), () => 1);
            Must(Roster.All(id => ById.ContainsKey(id)), "seven C02 rows registered");
            Must(Rows.Count(s => s.Kind == Argument.UserAppearance && Roster.Contains(s.Id)) == 7, "exactly seven C02 user appearance rows");
            int count = 0;
            foreach (string id in Roster)
            {
                Setting setting = ById[id];
                var rule = WindowsOptimizeUserAppearance.Definition(setting);
                Must(PortableChoiceChecks.ExactChoices(setting) && rule.SinceBuild == 22621 && rule.BeforeBuild == 0, id + " explicit Win11 build scope");
                bool optionRule = id != "taskbar.small-icons";
                Must(setting.Choices.Length == 2 && setting.Choices.Any(c => c.Value == "0") &&
                    setting.Choices.Any(c => c.Value == (optionRule ? WindowsOptimizeUserAppearance.Unset : "1")),
                    id + " old storage values");
                Must((setting.Control == "select") == optionRule, id + " control matches choices");
                Must(WindowsOptimizeUserAppearance.GuardLegacy(@"HKEY_CURRENT_USER\" + rule.Key, rule.Field, out string guard) && guard == id,
                    id + " only same owned physical field");
                using var k = hive.CreateSubKey(rule.Key, true);
                k.SetValue("unrelated-fixture-neighbor", 73, RegistryValueKind.DWord);
                string[] priors = ["0", "1", WindowsOptimizeUserAppearance.Unset];
                int failureChoice = Array.FindIndex(setting.Choices, c => c.Value != "0");
                foreach (string prior in priors)
                for (int i = 0; i < setting.Choices.Length; i++)
                {
                    string target = setting.Choices[i].Value; if (target == prior) continue;
                    Set(k, rule, prior);
                    string token = Token(service, id, i);
                    int previous = host.Writes;
                    Must(WindowsOptimizeUserAppearance.ReadAtRoot(hive, rule) == prior &&
                        !Ok(service.ApplyState(id, i, "no-token")) && host.Writes == previous,
                        id + " preview and unapproved write had no side effects");
                    Must(Ok(service.ApplyState(id, i, token)) && WindowsOptimizeUserAppearance.ReadAtRoot(hive, rule) == target &&
                        !Ok(service.ApplyState(id, i, token)), id + " exact typed and one shot");
                    token = Token(service, id, -1);
                    k.SetValue(rule.Field, "fixture-external-value", RegistryValueKind.String);
                    Must(!Ok(service.RevertItem(id, token)) && k.GetValueKind(rule.Field) == RegistryValueKind.String &&
                        (string?)k.GetValue(rule.Field) == "fixture-external-value", id + " external drift not overwritten");
                    Set(k, rule, target);
                    Must(Ok(service.RevertItem(id, Token(service, id, -1))) && WindowsOptimizeUserAppearance.ReadAtRoot(hive, rule) == prior &&
                        k.GetValue("unrelated-fixture-neighbor") is int sibling && sibling == 73,
                        id + " exact rollback, sibling unchanged");
                    if (State(service, id).GetProperty("canRevert").GetBoolean())
                        Must(Ok(service.RevertItem(id, Token(service, id, -1))) &&
                            WindowsOptimizeUserAppearance.ReadAtRoot(hive, rule) == prior, id + " cleared the settled rollback record");
                    Console.WriteLine($"{id} DWORD prior={prior} target/readback={target} exact rollback={prior}; sibling and drift preserved");
                    count++;
                }
                Set(k, rule, "0");
                string bad = Token(service, id, failureChoice);
                host.Denied = true;
                Must(!Ok(service.ApplyState(id, failureChoice, bad)) && WindowsOptimizeUserAppearance.ReadAtRoot(hive, rule) == "0",
                    id + " refused permission mutation");
                host.Denied = false;
                bad = Token(service, id, failureChoice);
                host.Unverified = true;
                Must(!Ok(service.ApplyState(id, failureChoice, bad)) && !State(service, id).GetProperty("canRevert").GetBoolean() &&
                    WindowsOptimizeUserAppearance.ReadAtRoot(hive, rule) == setting.Choices[failureChoice].Value,
                    id + " never blindly retries unknown result");
                host.Unverified = false;
                Set(k, rule, "0");
                Must(Ok(service.RevertItem(id, Token(service, id, -1))) &&
                    WindowsOptimizeUserAppearance.ReadAtRoot(hive, rule) == "0",
                    id + " previous durable record settled only after exact value returns");
            }
            const string masterId = "privacy.ads-promotional-master";
            Setting master = ById[masterId];
            var masterRule = WindowsOptimizeUserAppearance.Definition(master);
            Must(master.Choices.Select(c => c.Value).SequenceEqual(["0", "1", "2"]) && master.Control == "select",
                "ads master keeps its three legacy mode values");
            using (var mk = hive.CreateSubKey(masterRule.Key, true))
            {
                foreach (string prior in new[] { "0", "1", "2" })
                for (int i = 0; i < master.Choices.Length; i++)
                {
                    string target = master.Choices[i].Value; if (target == prior) continue;
                    Set(mk, masterRule, prior);
                    Must(WindowsOptimizeUserAppearance.ReadAtRoot(hive, masterRule) == prior,
                        "ads master reads the legacy private value");
                    string token = Token(service, masterId, i);
                    Must(Ok(service.ApplyState(masterId, i, token)) &&
                        WindowsOptimizeUserAppearance.ReadAtRoot(hive, masterRule) == target &&
                        !Ok(service.ApplyState(masterId, i, token)),
                        "ads master exact typed write, readback and one-use");
                    Set(mk, masterRule, target);
                    Must(Ok(service.RevertItem(masterId, Token(service, masterId, -1))) &&
                        WindowsOptimizeUserAppearance.ReadAtRoot(hive, masterRule) == prior,
                        "ads master exact rollback");
                }
            }
            hive.Flush();
            Console.WriteLine($"PASS C02 {count} exact typed private transactions and {checks} assertions; no actual system/user settings applied.");
        }
        finally { handle?.Close(); PrivateAppearanceHiveChecks.EraseOwnedFixture(temp, root); }
    }

    private sealed class FakeDesktop(RegistryKey hive) : IWindowsPreferenceHost, WindowsOptimizeUserAppearance.IAppearanceApi
    {
        internal bool Denied, Unverified;
        internal int Writes;
        public PreferenceDesktop Desktop() => new("C02-private-snapshot", 1, 2, 3);
        public PreferenceReading Read(Setting s) => s.Kind == Argument.UserAppearance ?
            WindowsOptimizeUserAppearance.Read(s, this) : new("", [], "outside fixture");
        public bool Request(Setting s, string expected, string target, PreferenceDesktop d) => s.Kind == Argument.UserAppearance &&
            d == Desktop() && WindowsOptimizeUserAppearance.Request(s, expected, target, this);
        public string? IsBlocked(WindowsOptimizeUserAppearance.Rule r) => Denied ? "test policy denies" : null;
        public string ReadField(WindowsOptimizeUserAppearance.Rule r) => WindowsOptimizeUserAppearance.ReadAtRoot(hive, r);
        public bool CompareAndWrite(WindowsOptimizeUserAppearance.Rule r, string expected, string target)
        {
            Writes++;
            return WindowsOptimizeUserAppearance.WriteAtRoot(hive, r, expected, target) && !Unverified;
        }
        public bool PageAvailable(string id) => false;
        public void OpenPage(string id) => throw new InvalidOperationException();
    }
    private static void Set(RegistryKey k, WindowsOptimizeUserAppearance.Rule r, string raw)
    {
        if (raw == WindowsOptimizeUserAppearance.Unset) k.DeleteValue(r.Field, false);
        else k.SetValue(r.Field, (int)uint.Parse(raw, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
    }
    private static bool Ok(object o) => JsonSerializer.SerializeToElement(o).GetProperty("ok").GetBoolean();
    private static JsonElement State(WindowsOptimizeService s, string id) =>
        JsonSerializer.SerializeToElement(s.GetAllStates()).GetProperty("states").GetProperty(id);
    private static string Token(WindowsOptimizeService s, string id, int index)
    {
        var x = JsonSerializer.SerializeToElement(s.PreviewItem(id, index, index < 0, State(s, id).GetProperty("observation").GetString()!));
        Must(x.GetProperty("ok").GetBoolean(), id + " preview: " + x);
        return x.GetProperty("token").GetString()!;
    }
    private static void Must(bool x, string message) { if (!x) throw new InvalidOperationException(message); checks++; }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegLoadAppKeyW(string path, out SafeRegistryHandle handle, uint sam, uint scope, uint reserved);
}
