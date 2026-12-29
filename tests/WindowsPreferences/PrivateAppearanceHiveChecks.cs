using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class PrivateAppearanceHiveChecks
{
    internal static void Run(bool batch2 = false)
    {
        string stage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        for (DirectoryInfo? d = new(stage); d != null; d = d.Parent)
            if ((d.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Do not run the private-hive test through a reparse point.");
        if (new DriveInfo(Path.GetPathRoot(stage)!).DriveType != DriveType.Fixed)
            throw new InvalidOperationException("Use a local isolated build tree.");
        string home = Path.Combine(stage, "private-hive-" + Guid.NewGuid().ToString("N"));
        if (Path.GetDirectoryName(home) != stage || Directory.Exists(home) || File.Exists(home))
            throw new InvalidOperationException("Private fixture path is not new.");
        Directory.CreateDirectory(home);
        string db = Path.Combine(home, "appearance.dat");
        SafeRegistryHandle? handle = null;
        try
        {
            int error = RegLoadAppKeyW(db, out var opened, 0x2001f, 1 /* REG_PROCESS_APPKEY */, 0);
            handle = opened;
            if (error != 0 || handle == null || handle.IsInvalid)
                throw new Win32Exception(error, "Did not open a new process-private hive.");
            using var hive = RegistryKey.FromHandle(handle);
            Console.WriteLine("Real registry API on a new process-private .dat only; no HKCU/HKLM/provider UI.");
            var backend = new AppearanceApi(hive);
            var service = new WindowsOptimizeService(new Host(backend), new WindowsOptimizeStore(
                Path.Combine(home,"app"), Path.Combine(home, "account")), () => 1);
            if (batch2)
            {
                RunBatch2(hive,backend,service);
                hive.Flush();
                return;
            }
            var ready = new[] { "explorer.translucent-selection", "desktop.icon-label-shadow", "taskbar.animations" };
            int states = 0;
            foreach (string id in ready)
            {
                Setting row = ById[id];
                WindowsOptimizeUserAppearance.Rule rule = WindowsOptimizeUserAppearance.Definition(row);
                using var fixture = hive.CreateSubKey(rule.Key, writable:true);
                fixture.SetValue(rule.Field, 0, RegistryValueKind.DWord);
                string ApplyToken = Preview(service, id, 0, false);
                Must(Value(fixture, rule.Field) is int unchanged && unchanged == 0, id + " preview is read-only");
                Must(!IsOk(service.ApplyState(id, 0, "no-approval")) &&
                    Value(fixture, rule.Field) is int still && still == 0, id + " unapproved commit");
                Must(IsOk(service.ApplyState(id, 0, ApplyToken)) && Value(fixture, rule.Field) is int written && written == 1,
                    id + " actual private-hive write/readback");
                string stale = Preview(service,id,-1,true);
                fixture.SetValue(rule.Field, "third-party-in-fixture", RegistryValueKind.String);
                Must(!IsOk(service.RevertItem(id,stale)) && Value(fixture, rule.Field) is string t && t == "third-party-in-fixture" &&
                    fixture.GetValueKind(rule.Field) == RegistryValueKind.String, id + " stale conflict suppression");
                fixture.SetValue(rule.Field, 1, RegistryValueKind.DWord);
                Must(IsOk(service.RevertItem(id,Preview(service,id,-1,true))) &&
                    Value(fixture,rule.Field) is int original && original == 0 &&
                    fixture.GetValueKind(rule.Field) == RegistryValueKind.DWord, id + " real exact restore");
                Console.WriteLine($"{id}: preview=read-only; confirmation=required; private hive DWORD applied=1; exact previous explicit value=0; reset/default=no; conflict preserved.");
                fixture.DeleteValue(rule.Field, throwOnMissingValue:true);
                Must(IsOk(service.ApplyState(id,0,Preview(service,id,0,false))) && Value(fixture,rule.Field) is int post && post == 1 &&
                    IsOk(service.RevertItem(id,Preview(service,id,-1,true))) && Value(fixture,rule.Field) == null &&
                    !fixture.GetValueNames().Contains(rule.Field, StringComparer.OrdinalIgnoreCase),
                    id + " restore missing field exactly by removing only the value created by the tool");
                Console.WriteLine($"{id}: previous field absence -> private hive DWORD=1 -> original field absence; no default number written.");
                states += 2;
            }
            string[] roster =
            [
                "taskbar.end-task-menu", "taskbar.notification-bell", "taskbar.thumbnail-hover-delay",
                "gaming.gamebar-onboarding", "desktop.wallpaper-import-quality", "privacy.share-app-suggestions",
                "desktop.lock-screen-extra-content", "alerts.startup-app-tip", "explorer.compact-spacing", "accessibility.feedback-activation-sound", "accessibility.feedback-warning", "accessibility.narrator-audio-ducking",
                "explorer.cloud-availability-icons"
            ];
            foreach (var id in roster)
            {
                var row = ById[id];
                var rule = WindowsOptimizeUserAppearance.Definition(row);
                Must(rule.SinceBuild >= 22621 &&
                    !WindowsOptimizeUserAppearance.IsVersionSupported(rule, rule.SinceBuild-1) &&
                    WindowsOptimizeUserAppearance.IsVersionSupported(rule, rule.SinceBuild), id + " build guard");
                using var key = hive.CreateSubKey(rule.Key, writable:true);
                string[] testOrigins = row.Choices.Select(c => c.Value).Append("0").Append("1")
                    .Append(WindowsOptimizeUserAppearance.Unset).Append("4294967295")
                    .Where(raw => WindowsOptimizeUserAppearance.LegalOriginal(rule, raw)).Distinct().ToArray();
                foreach (string prior in testOrigins)
                foreach (int index in Enumerable.Range(0,row.Choices.Length).Where(i => row.Choices[i].Value != prior))
                {
                    string target = row.Choices[index].Value;
                    Seed(key, rule.Field, prior);
                    var token = Preview(service,id,index,false);
                    Must(HasExact(key,rule.Field,prior),id + " preview must be read-only");
                    Must(!IsOk(service.ApplyState(id,index,"no-token")) && HasExact(key,rule.Field,prior),id + " no permission");
                    Must(IsOk(service.ApplyState(id,index,token)) && HasExact(key,rule.Field,target),id + " typed write and readback");
                    Must(!IsOk(service.ApplyState(id,index,token)),id + " one-use");
                    token = Preview(service, id,-1,true);
                    key.SetValue(rule.Field, "external-private-fixture", RegistryValueKind.String);
                    Must(!IsOk(service.RevertItem(id,token)) && key.GetValueKind(rule.Field) == RegistryValueKind.String &&
                        Value(key,rule.Field) is string external && external == "external-private-fixture",id + " external edit preserved");
                    Seed(key,rule.Field,target);
                    Must(IsOk(service.RevertItem(id,Preview(service,id,-1,true))) && HasExact(key,rule.Field,prior),id + " exact original");
                    Console.WriteLine($"B-HIVE {id} : preview={prior}->{target}; apply-readback={target}; external-kind=preserved; restore-previous={prior}; reset-to-default=no");
                    states++;
                }
                if (row.Control == "toggle")
                {
                    key.SetValue(rule.Field, 2, RegistryValueKind.DWord);
                    Must(WindowsOptimizeUserAppearance.Read(row,backend).Guard != null &&
                        !WindowsOptimizeUserAppearance.Request(row,"2","1",backend) &&
                        Value(key,rule.Field) is int rawTwo && rawTwo==2,id + " foreign DWORD kept");
                }
                backend.Deny = id;
                var state = JsonSerializer.SerializeToElement(service.GetAllStates()).GetProperty("states").GetProperty(id);
                Must(!state.GetProperty("canApply").GetBoolean(), id + " policy host denial");
                backend.Deny = null;
            }
            hive.Flush();
            Console.WriteLine($"PASS {states} independently prepared real private registry round trips; Windows desktop behavior not exercised.");
        }
        finally
        {
            handle?.Close();
            if (handle is { IsClosed: false }) throw new InvalidOperationException("Private-hive handle remained open.");
            EraseOwnedFixture(home, stage);
        }
    }

    private static void RunBatch2(RegistryKey hive, AppearanceApi backend,WindowsOptimizeService service)
    {
        int trips=0;
        var rows=Rows.Where(r=>r.Kind==Argument.UserAppearance &&
            WindowsOptimizeUserAppearance.Definition(r).Batch2).ToArray();
        Must(rows.Length==10 && rows.All(r=>PortableChoiceChecks.ExactChoices(r)),"exact B02 roster; only explicit typed portable values");
        foreach(var row in rows)
        {
            string id=row.Id;
            var rule=WindowsOptimizeUserAppearance.Definition(row);
            Must(WindowsOptimizeUserAppearance.GuardLegacy(@"HKEY_CURRENT_USER\"+rule.Key,rule.Field,out var alias) &&
                alias==id, id+" protects exact prior recorded target");
            Must(!WindowsOptimizeUserAppearanceBatch2.Supports(rule,26100,9278,false) &&
                !WindowsOptimizeUserAppearanceBatch2.Supports(rule,22000,0,true),id+" unsupported editions and old builds fail closed");
            if(rule.StartRollout)
            {
                Must(WindowsOptimizeUserAppearanceBatch2.Supports(rule,26100,9278,true) &&
                    WindowsOptimizeUserAppearanceBatch2.Supports(rule,26200,9278,true) &&
                    WindowsOptimizeUserAppearanceBatch2.Supports(rule,28000,3086,true) &&
                    !WindowsOptimizeUserAppearanceBatch2.Supports(rule,26100,9277,true) &&
                    WindowsOptimizeUserAppearanceBatch2.Supports(rule,26300,0,true) &&
                    WindowsOptimizeUserAppearanceBatch2.Supports(rule,28000,0,true) &&
                    !WindowsOptimizeUserAppearanceBatch2.Supports(rule,26200,9277,true) &&
                    !WindowsOptimizeUserAppearanceBatch2.Supports(rule,26301,99999,true) &&
                    !WindowsOptimizeUserAppearanceBatch2.Supports(rule,28001,99999,true) &&
                    !WindowsOptimizeUserAppearanceBatch2.Supports(rule,28000,0,false),id+" explicit known-family code strategy; old 26100/26200 revision floor and unknown builds fail closed, actual new-build feature still requires observed field");
            }
            using var key=hive.CreateSubKey(rule.Key,writable:true);
            Seed(key,rule.Field,WindowsOptimizeUserAppearance.Unset);
            if (rule.StartRollout)
                Must(!B02State(service,id).GetProperty("canApply").GetBoolean() &&
                    !WindowsOptimizeUserAppearance.Request(row,WindowsOptimizeUserAppearance.Unset,"1",backend) &&
                    HasExact(key,rule.Field,WindowsOptimizeUserAppearance.Unset),id+" unknown absence is not proof of rollout, never writes");
            var originals=row.Choices.Select(o=>o.Value).Append(WindowsOptimizeUserAppearance.Unset)
                .Concat(id=="taskbar.acrylic-opacity"?new[]{"127"}:Array.Empty<string>()).Distinct()
                .Where(raw=>!rule.StartRollout || raw!=WindowsOptimizeUserAppearance.Unset);
            foreach (string prior in originals)
            foreach(int index in Enumerable.Range(0,row.Choices.Length).Where(i=>row.Choices[i].Value!=prior))
            {
                string target=row.Choices[index].Value;
                Seed(key,rule.Field,prior);
                string token=Preview(service,id,index,false);
                Must(HasExact(key,rule.Field,prior)&&!IsOk(service.ApplyState(id,index,"not-accepted-b02")),id+" read-only preview, consent mandatory");
                Must(IsOk(service.ApplyState(id,index,token))&&HasExact(key,rule.Field,target) &&
                    !IsOk(service.ApplyState(id,index,token)),id+" typed apply and readback, nonce consumed");
                token=Preview(service,id,-1,true);
                key.SetValue(rule.Field,"external-private",RegistryValueKind.String);
                Must(!IsOk(service.RevertItem(id,token)) && key.GetValueKind(rule.Field)==RegistryValueKind.String &&
                    Value(key,rule.Field) is string preserved && preserved=="external-private",id+" outside write preserved");
                Seed(key,rule.Field,target);
                Must(IsOk(service.RevertItem(id,Preview(service,id,-1,true)))&&HasExact(key,rule.Field,prior),id+" exact restore");
                trips++;
                Console.WriteLine($"B02 {id} REG_DWORD: original={prior}; write/readback={target}; exact-restored={prior}; external-type held; restore!=factory reset.");
            }
            int targetIndex=Array.FindIndex(row.Choices,c=>c.Value=="1");
            if(targetIndex<0) targetIndex=Array.FindIndex(row.Choices,c=>c.Value=="255");
            Must(targetIndex>=0,id+" positive test target");
            Seed(key,rule.Field,"0");
            string operation=Preview(service,id,targetIndex,false);
            backend.Deny=id;
            Must(!IsOk(service.ApplyState(id,targetIndex,operation))&&HasExact(key,rule.Field,"0"),id+" policy change after preview cannot write");
            backend.Deny=null;
            operation=Preview(service,id,targetIndex,false);
            backend.ReportFailureAfterWrite=true;
            Must(!IsOk(service.ApplyState(id,targetIndex,operation))&&HasExact(key,rule.Field,row.Choices[targetIndex].Value) &&
                !B02State(service,id).GetProperty("canRevert").GetBoolean(),id+" unknown readback never claims success or overwrites");
            backend.ReportFailureAfterWrite=false;
            Seed(key,rule.Field,"0"); // only the fixture simulates manual restoration
            Must(IsOk(service.RevertItem(id,Preview(service,id,-1,true)))&&HasExact(key,rule.Field,"0"),id+" verified original settles pending receipt");
            Console.WriteLine($"B02 FAILURE {id}: denied/no write; private write but provider unconfirmed => old value retained in journal, no blind retry; externally restored original 0 then verified.");
        }
        Console.WriteLine($"PASS B02 {trips} exact typed private registry round trips, 10 uncertain and 10 denial paths; real HKCU/HKLM/UI writes 0.");
    }

    private static JsonElement B02State(WindowsOptimizeService service,string id) =>
        JsonSerializer.SerializeToElement(service.GetAllStates()).GetProperty("states").GetProperty(id);

    private static void Seed(RegistryKey key, string name, string raw)
    {
        if (raw == WindowsOptimizeUserAppearance.Unset) key.DeleteValue(name,false);
        else key.SetValue(name, unchecked((int)uint.Parse(raw,System.Globalization.CultureInfo.InvariantCulture)), RegistryValueKind.DWord);
    }

    private static bool HasExact(RegistryKey key, string name, string raw) =>
        raw == WindowsOptimizeUserAppearance.Unset
            ? Value(key,name) == null && !key.GetValueNames().Contains(name,StringComparer.OrdinalIgnoreCase)
            : Value(key,name) is int n && key.GetValueKind(name) == RegistryValueKind.DWord && Number(unchecked((uint)n)) == raw;

    private static object? Value(RegistryKey key, string name) => key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);

    private static string Preview(WindowsOptimizeService service,string id,int index,bool restore)
    {
        var view = JsonSerializer.SerializeToElement(service.GetAllStates()).GetProperty("states").GetProperty(id);
        var lease = JsonSerializer.SerializeToElement(service.PreviewItem(id,index,restore,view.GetProperty("observation").GetString()!));
        Must(lease.GetProperty("ok").GetBoolean(), $"Preview failed for {id}: {lease}");
        if (!restore && (id is "accessibility.feedback-activation-sound" or "accessibility.feedback-warning"))
        {
            var target = WindowsOptimizeCatalog.ById[id].Choices[index].Value;
            var warning = lease.GetProperty("warning");
            Must(target == "0" ? warning.ValueKind == JsonValueKind.String && warning.GetString()!.Contains("提示")
                : warning.ValueKind == JsonValueKind.Null, id + " explicit off warning only");
        }
        return lease.GetProperty("token").GetString()!;
    }

    private static bool IsOk(object result) => JsonSerializer.SerializeToElement(result).GetProperty("ok").GetBoolean();
    private static void Must(bool condition,string error) { if (!condition) throw new InvalidOperationException(error); }

    internal static void EraseOwnedFixture(string path, string stage)
    {
        string owned = Path.GetFullPath(path);
        if (Path.GetDirectoryName(owned) != stage ||
            !Path.GetFileName(owned).StartsWith("private-hive-",StringComparison.Ordinal))
            throw new InvalidOperationException("Unexpected fixture root.");
        void DeleteBelow(string folder)
        {
            if (!Path.GetFullPath(folder).StartsWith(owned + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(folder,owned,StringComparison.Ordinal))
                throw new InvalidOperationException("Fixture containment changed.");
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Fixture path became a link.");
            foreach (string file in Directory.EnumerateFileSystemEntries(folder))
            {
                FileAttributes at = File.GetAttributes(file);
                if ((at & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Fixture child became a link.");
                if ((at & FileAttributes.Directory) != 0) DeleteBelow(file);
                else File.Delete(file);
            }
            Directory.Delete(folder);
        }
        DeleteBelow(owned);
    }

    private sealed class AppearanceApi(RegistryKey hive) : WindowsOptimizeUserAppearance.IAppearanceApi
    {
        internal string? Deny { get; set; }
        internal bool ReportFailureAfterWrite { get; set; }
        public string? IsBlocked(WindowsOptimizeUserAppearance.Rule rule) => rule.Id == Deny ? "isolated policy guard" : null;

        public string ReadField(WindowsOptimizeUserAppearance.Rule rule) =>
            WindowsOptimizeUserAppearance.ReadAtRoot(hive,rule);

        public bool CompareAndWrite(WindowsOptimizeUserAppearance.Rule rule,string expected,string target) =>
            WindowsOptimizeUserAppearance.WriteAtRoot(hive,rule,expected,target) && !ReportFailureAfterWrite;

    }

    private sealed class Host(AppearanceApi api) : IWindowsPreferenceHost
    {
        public PreferenceDesktop Desktop() => new("private-hive-fixture",1,1,1);
        public PreferenceReading Read(Setting setting) => setting.Kind == Argument.UserAppearance
            ? WindowsOptimizeUserAppearance.Read(setting,api) : new("",[],"not-under-test");
        public bool Request(Setting setting,string expected,string value,PreferenceDesktop desktop) =>
            setting.Kind == Argument.UserAppearance && desktop == Desktop() &&
            WindowsOptimizeUserAppearance.Request(setting,expected,value,api);
        public bool PageAvailable(string id) => false;
        public void OpenPage(string id) => throw new InvalidOperationException("No OS page launches in this fixture.");
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegLoadAppKeyW(string file,out SafeRegistryHandle key,uint access,uint options,uint reserved);
}
