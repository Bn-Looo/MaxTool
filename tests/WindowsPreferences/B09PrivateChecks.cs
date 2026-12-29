using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class B09PrivateChecks
{
    private static int checks;
    private const string Id = "privacy.onenote-copilot";
    private static readonly string[] Typed =
    [
        "unset|unset|unset", "0|0|0", "unset|0|unset", "1|unset|1", "0|unset|0"
    ];

    internal static void Run()
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        for (DirectoryInfo? dir = new(root); dir != null; dir = dir.Parent)
            Must((dir.Attributes & FileAttributes.ReparsePoint) == 0, "no reparse in fixture path");
        Must(new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Fixed, "fixed local build fixture");
        string temp = Path.Combine(root, "private-hive-b09-" + Guid.NewGuid().ToString("N"));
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
            Must(ById.ContainsKey(Id), "OneNote Copilot row registered");
            Setting setting = ById[Id];
            var rule = WindowsOptimizeUserAppearance.Definition(setting);
            Must(rule.ExtraFields is { Length: 2 } && rule.Key == @"Software\Microsoft\Office\16.0\OneNote\Options\Other",
                "three same-key DWORD fields");
            Must(setting.Kind == Argument.UserAppearance && PortableChoiceChecks.ExactChoices(setting) && rule.SinceBuild == 22621 && rule.BeforeBuild == 0,
                "explicit Win11 build scope");
            Must(setting.Choices.Select(c => c.Value).SequenceEqual(["unset|unset|unset", "0|0|0"]),
                "old enabled/disabled choices only");
            foreach (string field in new[] { rule.Field, "EnableCopilotNotebooks", "EnableCopilotSkittle" })
                Must(WindowsOptimizeUserAppearance.GuardLegacy(@"HKEY_CURRENT_USER\" + rule.Key, field, out string guard) && guard == Id,
                    "guards only a physically owned field: " + field);
            Must(!WindowsOptimizeUserAppearance.GuardLegacy(@"HKEY_CURRENT_USER\" + rule.Key, "Unrelated", out _),
                "foreign field not claimed");
            Must(setting.Display("unset|0|unset", setting.Choices).Contains("未全部一致"), "mixed originals are described, not normalized");
            Must(setting.Display("unset|unset|unset", setting.Choices) == "已启用（移除禁用值）", "enabled label kept");
            var stored = Mapped(rule);
            using var k = hive.CreateSubKey(stored.Key, true);
            if (!ReferenceEquals(stored, rule)) Console.WriteLine("MIRROR " + Id + " " + rule.Key + " -> " + stored.Key + " (OS path filter)");
            k.SetValue("unrelated-fixture-neighbor", 73, RegistryValueKind.DWord);
            int count = 0;
            foreach (string prior in Typed)
            for (int i = 0; i < setting.Choices.Length; i++)
            {
                string target = setting.Choices[i].Value; if (target == prior) continue;
                Set(k, rule, prior);
                Must(WindowsOptimizeUserAppearance.ReadAtRoot(hive, stored) == prior, Id + " typed original " + prior);
                string token = Token(service, Id, i);
                int previous = host.Writes;
                Must(!Ok(service.ApplyState(Id, i, "no-token")) && host.Writes == previous, Id + " unapproved write had no side effects");
                var applied = Ok(service.ApplyState(Id, i, token));
                var readBack = WindowsOptimizeUserAppearance.ReadAtRoot(hive, stored);
                var again = service.ApplyState(Id, i, token);
                Must(applied && readBack == target && !Ok(again), Id + " exact typed and one shot");
                token = Token(service, Id, -1);
                k.SetValue(rule.Field, "fixture-external-value", RegistryValueKind.String);
                Must(!Ok(service.RevertItem(Id, token)) && k.GetValueKind(rule.Field) == RegistryValueKind.String &&
                    (string?)k.GetValue(rule.Field) == "fixture-external-value", Id + " external drift not overwritten");
                Set(k, rule, target);
                Must(Ok(service.RevertItem(Id, Token(service, Id, -1))) && WindowsOptimizeUserAppearance.ReadAtRoot(hive, stored) == prior &&
                    k.GetValue("unrelated-fixture-neighbor") is int sibling && sibling == 73, Id + " exact rollback, sibling unchanged");
                if (State(service, Id).GetProperty("canRevert").GetBoolean())
                    Must(Ok(service.RevertItem(Id, Token(service, Id, -1))) && WindowsOptimizeUserAppearance.ReadAtRoot(hive, stored) == prior,
                        Id + " cleared the settled rollback record");
                Console.WriteLine($"{Id} prior={prior} target/readback={target} rollback={prior}; sibling and drift preserved");
                count++;
            }
            Set(k, rule, "0|0|0");
            string bad = Token(service, Id, 0);
            host.Denied = true;
            Must(!Ok(service.ApplyState(Id, 0, bad)) && WindowsOptimizeUserAppearance.ReadAtRoot(hive, stored) == "0|0|0",
                Id + " refused permission mutation");
            host.Denied = false;
            bad = Token(service, Id, 0);
            host.Unverified = true;
            Must(!Ok(service.ApplyState(Id, 0, bad)) && !State(service, Id).GetProperty("canRevert").GetBoolean() &&
                WindowsOptimizeUserAppearance.ReadAtRoot(hive, stored) == "unset|unset|unset", Id + " never blindly retries unknown result");
            host.Unverified = false;
            Set(k, rule, "0|0|0");
            Must(Ok(service.RevertItem(Id, Token(service, Id, -1))) && WindowsOptimizeUserAppearance.ReadAtRoot(hive, stored) == "0|0|0",
                Id + " previous durable record settled only after exact value returns");
            hive.Flush();
            Console.WriteLine($"PASS B09 {count} exact typed private transactions and {checks} assertions; no actual OneNote or system/user settings applied.");
        }
        finally { handle?.Close(); PrivateAppearanceHiveChecks.EraseOwnedFixture(temp, root); }
    }

    private sealed class FakeDesktop(RegistryKey hive) : IWindowsPreferenceHost, WindowsOptimizeUserAppearance.IAppearanceApi
    {
        internal bool Denied, Unverified;
        internal int Writes;
        public PreferenceDesktop Desktop() => new("B09-private-snapshot", 1, 2, 3);
        public PreferenceReading Read(Setting s) => s.Kind == Argument.UserAppearance ?
            WindowsOptimizeUserAppearance.Read(s, this) : new("", [], "outside fixture");
        public bool Request(Setting s, string expected, string target, PreferenceDesktop d) => s.Kind == Argument.UserAppearance &&
            d == Desktop() && WindowsOptimizeUserAppearance.Request(s, expected, target, this);
        public string? IsBlocked(WindowsOptimizeUserAppearance.Rule r) => Denied ? "test policy denies" : null;
        public string ReadField(WindowsOptimizeUserAppearance.Rule r) => WindowsOptimizeUserAppearance.ReadAtRoot(hive, Mapped(r));
        public bool CompareAndWrite(WindowsOptimizeUserAppearance.Rule r, string expected, string target)
        {
            Writes++;
            return WindowsOptimizeUserAppearance.WriteAtRoot(hive, Mapped(r), expected, target) && !Unverified;
        }
        public bool PageAvailable(string id) => false;
        public void OpenPage(string id) => throw new InvalidOperationException();
    }
    private static WindowsOptimizeUserAppearance.Rule Mapped(WindowsOptimizeUserAppearance.Rule r) => r;
    private static void Set(RegistryKey k, WindowsOptimizeUserAppearance.Rule r, string raw)
    {
        string[] fields = [r.Field, .. r.ExtraFields!];
        string[] slots = raw.Split('|');
        for (int i = 0; i < fields.Length; i++)
        {
            if (slots[i] == WindowsOptimizeUserAppearance.Unset) k.DeleteValue(fields[i], false);
            else k.SetValue(fields[i], (int)uint.Parse(slots[i], CultureInfo.InvariantCulture), RegistryValueKind.DWord);
        }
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