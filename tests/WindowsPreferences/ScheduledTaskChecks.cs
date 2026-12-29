using System.Diagnostics;
using System.Text.Json;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class ScheduledTaskChecks
{
    private static int _checks;
    internal static void Run()
    {
        string stage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        for (DirectoryInfo? d = new(stage); d != null; d = d.Parent)
            Must((d.Attributes & FileAttributes.ReparsePoint) == 0, "no reparse in test tree");
        Must(new DriveInfo(Path.GetPathRoot(stage)!).DriveType == DriveType.Fixed, "local test drive only");
        string temp = Path.Combine(stage, "task-checks-" + Guid.NewGuid().ToString("N"));
        Must(!Directory.Exists(temp), "owned new fixture root");
        Directory.CreateDirectory(temp);
        try
        {
            var rows = Rows.Where(s => s.Kind == Argument.ScheduledTask).ToArray();
            Must(rows.Length == 17 && rows.All(s => s.Machine && s.Control == "select" && PortableChoiceChecks.ExactChoices(s)),
                "17 machine-scoped task rows, select control and validated portable choices");
            var ai = ById["task.windows-ai"];
            var aiRule = WindowsOptimizeScheduledTasks.Definition(ai);
            Must(aiRule.Tasks.Length == 2 && ai.Choices[0].Value == "11" && ai.Choices[1].Value == "00",
                "windows-ai has two tasks and full-width choices");
            var single = ById["task.autochk-proxy"];
            var singleRule = WindowsOptimizeScheduledTasks.Definition(single);
            Must(singleRule.Tasks.Length == 1 && single.Choices[0].Value == "1" && single.Choices[1].Value == "0",
                "single task choices are 1/0");
            Must(WindowsOptimizeScheduledTasks.AcceptsOriginal(singleRule, "1") &&
                WindowsOptimizeScheduledTasks.AcceptsOriginal(singleRule, "0") &&
                WindowsOptimizeScheduledTasks.AcceptsOriginal(singleRule, "x") &&
                !WindowsOptimizeScheduledTasks.AcceptsOriginal(singleRule, "10") &&
                !WindowsOptimizeScheduledTasks.AcceptsOriginal(singleRule, "2"), "single task original validation");
            Must(WindowsOptimizeScheduledTasks.AcceptsOriginal(aiRule, "10") &&
                WindowsOptimizeScheduledTasks.AcceptsOriginal(aiRule, "x1") &&
                !WindowsOptimizeScheduledTasks.AcceptsOriginal(aiRule, "1"), "multi task original validation");
            Must(WindowsOptimizeScheduledTasks.Describe(ai, "11") == "已启用" &&
                WindowsOptimizeScheduledTasks.Describe(ai, "00") == "已禁用" &&
                WindowsOptimizeScheduledTasks.Describe(ai, "10") == "混合状态（1/2 项启用）" &&
                WindowsOptimizeScheduledTasks.Describe(ai, "xx") == "当前系统没有此计划任务" &&
                WindowsOptimizeScheduledTasks.Describe(ai, "x1") == "部分计划任务不存在", "task display labels");
            Must(WindowsOptimizeScheduledTasks.SameScope(aiRule, "10", "00") &&
                WindowsOptimizeScheduledTasks.SameScope(aiRule, "x1", "x0") &&
                !WindowsOptimizeScheduledTasks.SameScope(aiRule, "10", "x0"), "same scope keeps presence");
            Must(WindowsOptimizeScheduledTasks.GuardLegacy(@"\Microsoft\Windows\Autochk\Proxy", out string legacyId) &&
                legacyId == "task.autochk-proxy", "legacy task backup matches new id");

            var host = new Host(rows);
            string machineRoot = Path.Combine(temp, "machine-receipts");
            string userRoot = Path.Combine(temp, "ordinary-receipts");
            bool storageWriteAllowed = true;
            int guardCreate = 0;
            var machine = new WindowsOptimizeStore(temp, machineRoot, true, (root, create) =>
            {
                Must(root == machineRoot, "temporary isolated machine store");
                if (create)
                {
                    guardCreate++;
                    if (!storageWriteAllowed) throw new UnauthorizedAccessException();
                }
            });
            var ordinary = new WindowsOptimizeStore(temp, userRoot);
            var service = new WindowsOptimizeService(host, ordinary, () => 1, machine);

            // read-only startup never writes receipts or the registry
            Must(!Get(service.GetAllStates()).GetProperty("states").GetProperty(single.Id).GetProperty("canRevert").GetBoolean() &&
                !Directory.Exists(machineRoot) && !Directory.Exists(userRoot) && guardCreate == 0,
                "read-only startup never creates stores");

            // single task disable, revert, export
            string obs = Observation(service, single.Id);
            Must(State(service, single.Id).GetProperty("canApply").GetBoolean(), "enabled task can apply");
            var applied = Get(service.ApplyState(single.Id, 1, Token(service, single.Id, 1)));
            Must(applied.GetProperty("ok").GetBoolean() && host.Writes == 1 &&
                host.Read(singleRule) == "0" &&
                !host.Enabled[singleRule.Tasks[0]], "disable writes and reads back");
            var backup = Get(service.ExportMachineReceipt(single.Id)).GetProperty("snapshot");
            Must(backup.GetProperty("tasks").GetArrayLength() == 1 &&
                backup.GetProperty("originalPattern").GetString() == "1" &&
                backup.GetProperty("written").GetString() == "0" &&
                backup.GetProperty("verified").GetBoolean(), "export task receipt");
            Must(State(service, single.Id).GetProperty("canRevert").GetBoolean(), "disable can revert");
            var reverted = Get(service.RevertItem(single.Id, Token(service, single.Id, -1)));
            Must(reverted.GetProperty("ok").GetBoolean() && host.Enabled[singleRule.Tasks[0]] &&
                !machine.Read("fixture-owner").Claims.ContainsKey(single.Id), "revert restores exactly and clears receipt");
            Must(!Ok(service.RevertItem(single.Id, "missing-token")), "bad token rejected");

            // multi task: mixed original is restorable
            var t1 = aiRule.Tasks[0]; var t2 = aiRule.Tasks[1];
            host.Enabled[t1] = true; host.Enabled[t2] = false;
            var mixed = State(service, ai.Id);
            Must(mixed.GetProperty("current").GetInt32() == -1 &&
                mixed.GetProperty("label").GetString()!.Contains("混合") &&
                mixed.GetProperty("canApply").GetBoolean(), "mixed task state visible");
            Must(Ok(service.ApplyState(ai.Id, 1, Token(service, ai.Id, 1))) &&
                host.Read(aiRule) == "00", "mixed to all-disabled");
            Must(Ok(service.RevertItem(ai.Id, Token(service, ai.Id, -1))) &&
                host.Read(aiRule) == "10", "mixed original restored exactly");

            // missing, unauthorized, unsupported, legacy conflict
            host.Missing.Add(singleRule.Tasks[0]);
            Must(State(service, single.Id).GetProperty("unsupported").GetString() == WindowsOptimizeScheduledTasks.Missing &&
                !State(service, single.Id).GetProperty("canApply").GetBoolean() &&
                !WindowsOptimizeScheduledTasks.Request(single, "1", "0", host), "missing task read only");
            host.Missing.Clear();
            host.Authorized = false;
            Must(!State(service, single.Id).GetProperty("canApply").GetBoolean() &&
                !WindowsOptimizeScheduledTasks.Request(single, "1", "0", host), "unauthorized read only");
            host.Authorized = true;
            host.Supported = false;
            Must(!State(service, single.Id).GetProperty("canApply").GetBoolean(), "unsupported OS read only");
            host.Supported = true;
            host.Enabled[singleRule.Tasks[0]] = true;
            host.Enabled[t1] = true; host.Enabled[t2] = true;
            Directory.CreateDirectory(Path.Combine(temp, "data"));
            File.WriteAllText(Path.Combine(temp, "data", "optimize-backup.json"),
                "{\"task|\\\\Microsoft\\\\Windows\\\\Autochk\\\\Proxy\":{\"Kind\":\"Task\",\"Exists\":true}}");
            Must(State(service, single.Id).GetProperty("unsupported").GetString()!.Contains("旧版还原记录"),
                "legacy task backup blocks the item");
            Console.WriteLine("PASS scheduled task logic " + _checks + " assertions (fake Task Scheduler backend, isolated stores)");
        }
        finally { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }
    }

    internal static void RunReal()
    {
        string name = "MaxToolProbe-" + Guid.NewGuid().ToString("N")[..8];
        string path = "\\" + name;
        bool created = false;
        try
        {
            var create = Run("schtasks.exe", "/Create /TN \"" + name + "\" /TR \"cmd /c exit 0\" /SC DAILY /ST 23:59 /F");
            Must(create == 0, "probe task created: " + create);
            created = true;
            Must(WindowsOptimizeScheduledTasks.ReadPaths([path]) == "1", "real task reads enabled");
            Must(WindowsOptimizeScheduledTasks.WritePaths([path], "1", "0") &&
                WindowsOptimizeScheduledTasks.ReadPaths([path]) == "0", "real task disable reads back");
            Must(!WindowsOptimizeScheduledTasks.WritePaths([path], "1", "0"), "stale expected rejected");
            Must(WindowsOptimizeScheduledTasks.WritePaths([path], "0", "1") &&
                WindowsOptimizeScheduledTasks.ReadPaths([path]) == "1", "real task restore reads back");
            var missing = "\\MaxToolProbe-Missing-" + Guid.NewGuid().ToString("N")[..8];
            Must(WindowsOptimizeScheduledTasks.ReadPaths([missing]) == "x" &&
                !WindowsOptimizeScheduledTasks.WritePaths([missing], "1", "0"), "real missing task read only");
            Console.WriteLine("PASS real task COM smoke: create/read/disable/enable/restore verified");
        }
        finally
        {
            if (created) Run("schtasks.exe", "/Delete /TN \"" + name + "\" /F");
        }
    }
    private static int Run(string file, string args)
    {
        var p = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true })!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(30000);
        if (!p.HasExited) { try { p.Kill(true); } catch { } }
        if (p.ExitCode != 0) Console.WriteLine("schtasks failed: " + output.Trim());
        return p.ExitCode;
    }
    private sealed class Host : IWindowsPreferenceHost, WindowsOptimizeScheduledTasks.ITaskBackend
    {
        internal int Writes;
        internal bool Authorized = true, Supported = true;
        internal string Account = "fixture-owner";
        internal readonly Dictionary<string, bool> Enabled = new(StringComparer.OrdinalIgnoreCase);
        internal readonly HashSet<string> Missing = new(StringComparer.OrdinalIgnoreCase);
        internal Host(Setting[] rows)
        {
            foreach (var s in rows)
                foreach (var task in WindowsOptimizeScheduledTasks.Definition(s).Tasks) Enabled[task] = true;
        }
        public PreferenceDesktop Desktop() => new(Account, 1, 2, 3);
        public bool PageAvailable(string id) => false;
        public void OpenPage(string id) => throw new InvalidOperationException();
        public PreferenceReading Read(Setting setting) => setting.Kind == Argument.ScheduledTask
            ? WindowsOptimizeScheduledTasks.Read(setting, this) : new("", [], "not in task test");
        public bool Request(Setting setting, string expected, string value, PreferenceDesktop d) =>
            setting.Kind == Argument.ScheduledTask && d == Desktop() &&
            WindowsOptimizeScheduledTasks.Request(setting, expected, value, this);
        public string? VersionBlock() => Supported ? null : "isolated disallowed version";
        public bool CanWrite(WindowsOptimizeScheduledTasks.Rule rule) => Authorized;
        public string Read(WindowsOptimizeScheduledTasks.Rule rule) => string.Concat(rule.Tasks.Select(p =>
            Missing.Contains(p) ? "x" : Enabled[p] ? "1" : "0"));
        public bool CompareAndWrite(WindowsOptimizeScheduledTasks.Rule rule, string expected, string target)
        {
            if (!CanWrite(rule) || Read(rule) != expected) return false;
            Writes++;
            for (int i = 0; i < rule.Tasks.Length; i++) Enabled[rule.Tasks[i]] = target[i] == '1';
            return Read(rule) == target;
        }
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
}
