using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class MachineProfileChecks
{
    private static int _checks;
    internal static void Run()
    {
        string stage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        for (DirectoryInfo? d = new(stage);d != null;d = d.Parent)
            Must((d.Attributes&FileAttributes.ReparsePoint)==0,"no reparse in test tree");
        Must(new DriveInfo(Path.GetPathRoot(stage)!).DriveType==DriveType.Fixed,"local test drive only");
        string temp = Path.Combine(stage,"private-hive-machine-"+Guid.NewGuid().ToString("N"));
        Must(!Directory.Exists(temp) && !File.Exists(temp) && Path.GetDirectoryName(temp)==stage,"owned new fixture root");
        Directory.CreateDirectory(temp);
        SafeRegistryHandle? handle = null;
        try
        {
            int rc = RegLoadAppKeyW(Path.Combine(temp,"machine.dat"),out var opened,0x2001f,1,0);
            handle = opened;
            if (rc!=0||handle==null||handle.IsInvalid) throw new Win32Exception(rc);
            using var hive = RegistryKey.FromHandle(handle);
            var host = new Host(hive);
            string machineRoot = Path.Combine(temp,"machine-receipts");
            string userRoot = Path.Combine(temp,"ordinary-receipts");
            bool storageWriteAllowed=true;
            int guardCreate=0;
            var machine = new WindowsOptimizeStore(temp,machineRoot,true,(root,create) =>
            {
                Must(root==machineRoot,"temporary isolated machine store");
                if (create)
                {
                    guardCreate++;
                    if (!storageWriteAllowed) throw new UnauthorizedAccessException();
                }
            });
            var ordinary = new WindowsOptimizeStore(temp,userRoot);
            var service = new WindowsOptimizeService(host,ordinary,()=>1,machine);
            var rows = Rows.Where(s=>s.Kind==Argument.MachineProfile).ToArray();
            Must(rows.Length==36 && rows.All(s=>s.Control=="select" && PortableChoiceChecks.ExactChoices(s)),"36 typed explicit select rows; validated portable choices");
            Must(WindowsOptimizeMachineProfile.SupportsVersion(10,26300,1) &&
                WindowsOptimizeMachineProfile.SupportsVersion(10,22621,1) &&
                !WindowsOptimizeMachineProfile.SupportsVersion(10,26100,3) &&
                !WindowsOptimizeMachineProfile.SupportsVersion(10,22000,1) &&
                !WindowsOptimizeMachineProfile.SupportsVersion(10,26301,1),"client build allowlist excludes untested and Server builds");
            Must(!Get(service.GetAllStates()).GetProperty("states").GetProperty(rows[0].Id).GetProperty("canApply").GetBoolean() &&
                !Directory.Exists(machineRoot) && guardCreate==0,"read-only startup never creates the shared journal or a missing parent");
            var first = rows[0];
            var firstRule = WindowsOptimizeMachineProfile.Definition(first);
            using (var key = hive.CreateSubKey(firstRule.Path,true))
            {
                Seed(hive,firstRule,"38");
                Must(!Ok(service.ExportMachineReceipt(first.Id)) && !Directory.Exists(machineRoot),
                    "export with no owned machine receipt does not create storage");
                string waiting = Token(service,first.Id,1);
                Must(!Directory.Exists(machineRoot),"valid preview creates neither directory nor lock");
                host.Authorized=false;
                Must(!Ok(service.ApplyState(first.Id,1,waiting)) && !Directory.Exists(machineRoot) && guardCreate==0 && host.Writes==0,
                    "revoked authority does not create either journal or issue any provider write");
                host.Authorized=true;
                waiting = Token(service,first.Id,1);
                host.Account = "other-fixture-admin";
                Must(!Ok(service.ApplyState(first.Id,1,waiting)) && host.Writes==0 && !Directory.Exists(machineRoot) && guardCreate==0,
                    "different account cannot consume a machine preview to create journal or write");
                host.Account = "fixture-owner";
                waiting = Token(service,first.Id,1);
                host.FailAfterWrite=true;
                Must(!Ok(service.ApplyState(first.Id,1,waiting)) && WindowsOptimizeMachineProfile.ReadAtRoot(hive,firstRule)=="24" &&
                    !State(service,first.Id).GetProperty("canRevert").GetBoolean() &&
                    !Get(service.ExportMachineReceipt(first.Id)).GetProperty("snapshot").GetProperty("verified").GetBoolean(),
                    "ambiguous native result remains recoverable with recorded original, never pretends successful");
                host.FailAfterWrite=false;
                Seed(hive,firstRule,"38");
                Must(Ok(service.RevertItem(first.Id,Token(service,first.Id,-1))) &&
                    WindowsOptimizeMachineProfile.ReadAtRoot(hive,firstRule)=="38","verified original settles prior unverified receipt");
            }
            foreach (var row in rows)
            {
                var rule=WindowsOptimizeMachineProfile.Definition(row);
                foreach(var extraPath in rule.Paths.Skip(1)) hive.CreateSubKey(extraPath,true).Dispose();
                using var key=hive.CreateSubKey(rule.Path,true);
                string[] extras = row.Id switch
                {
                    "machine.cpu.foreground-quantum" => ["2"],
                    "machine.mmcss.responsiveness" => ["30"],
                    "machine.mmcss.games-priority" => ["7"],
                    "machine.mmcss.games-category" => ["Low"],
                    "machine.mmcss.games-gpu-legacy" => ["31"],
                    "machine.power.hibernation" => ["1"],
                    "machine.installer.coinstallers" => ["0"],
                    "machine.account.netplwiz-autologin" => ["2"],
                    "machine.service.xbox-networking" or "machine.service.sensor-monitoring" or
                        "machine.service.sensor-data" or "machine.service.ai-fabric" or
                        "machine.service.print-spooler" or "machine.service.compatibility-assistant" or
                        "machine.service.error-reporting" or "machine.service.geolocation" or
                        "machine.service.retail-demo" or "machine.service.insider" or "machine.service.phone" or
                        "machine.service.wallet" or "machine.service.maps-broker" or "machine.service.fax" or
                        "machine.service.wmp-network" or "machine.service.mixed-reality" or
                        "machine.service.mobile-hotspot" or "machine.service.sms-router" or
                        "machine.service.payments-nfc" or "machine.service.smart-card" or
                        "machine.service.parental-controls" or "machine.service.spot-verifier" or
                        "machine.service.remote-access-manager" or "machine.service.remote-access-auto" or
                        "machine.service.remote-desktop-configuration" or "machine.service.remote-desktop-port-redirector" or
                        "machine.service.xbox-game-save" or "machine.service.biometric" => ["0","1"],
                    _ => throw new InvalidOperationException()
                };
                foreach(var prior in row.Choices.Select(c=>c.Value).Concat(extras).Append(WindowsOptimizeMachineProfile.Unset))
                for (int index=0;index<row.Choices.Length;index++)
                {
                    string target = row.Choices[index].Value;
                    if (prior==target) continue;
                    Seed(hive,rule,prior);
                    string token=Token(service,row.Id,index);
                    int writes=host.Writes;
                    Must(WindowsOptimizeMachineProfile.ReadAtRoot(hive,rule)==prior &&
                        !Ok(service.ApplyState(row.Id,index,"missing-token")) && host.Writes==writes,row.Id+" preview and bad token read only");
                    if (row.Id.EndsWith("gpu-legacy",StringComparison.Ordinal))
                        Must(Get(service.PreviewItem(row.Id,index,false,Observation(service,row.Id))).GetProperty("to").GetString()!
                            .Contains(WindowsOptimizeMachineProfile.GpuNote),row.Id+" visible no-effect constraint before confirmation");
                    // The additional warning preview above issues a new single-use token.
                    token=Token(service,row.Id,index);
                    var applied=Get(service.ApplyState(row.Id,index,token));
                    Must(applied.GetProperty("ok").GetBoolean() && WindowsOptimizeMachineProfile.ReadAtRoot(hive,rule)==target &&
                        !Ok(service.ApplyState(row.Id,index,token)),row.Id+" exact typed write-readback and one-use: "+applied);
                    if(row.Id.EndsWith("gpu-legacy",StringComparison.Ordinal))
                        Must(applied.GetProperty("message").GetString()!.Contains(WindowsOptimizeMachineProfile.GpuNote),row.Id+" no-effect result");
                    Must(!Directory.Exists(userRoot) && machine.Read("fixture-owner").Claims.ContainsKey(row.Id),
                        row.Id+" journal in separate shared machine store");
                    var backup=Get(service.ExportMachineReceipt(row.Id)).GetProperty("snapshot");
                    var previous=backup.GetProperty("original");
                    Must(backup.GetProperty("kind").GetString()==(rule.Kind==RegistryValueKind.String?"REG_SZ":"REG_DWORD") &&
                        backup.GetProperty("originalExists").GetBoolean()==(prior!=WindowsOptimizeMachineProfile.Unset) &&
                        (prior==WindowsOptimizeMachineProfile.Unset?previous.ValueKind==JsonValueKind.Null:previous.GetString()==prior) &&
                        backup.GetProperty("written").GetString()==target && backup.GetProperty("verified").GetBoolean(),row.Id+" export typed original");
                    host.Account="other-fixture-admin";
                    Must(!Ok(service.ExportMachineReceipt(row.Id)) && !State(service,row.Id).GetProperty("canRevert").GetBoolean() &&
                        !State(service,rows.First(s=>s.Id!=row.Id).Id).GetProperty("canApply").GetBoolean(),row.Id+" other admin cannot acquire shared journal");
                    host.Account="fixture-owner";
                    token=Token(service,row.Id,-1);
                    key.SetValue(rule.Field, 17L, RegistryValueKind.QWord);
                    Must(!Ok(service.RevertItem(row.Id,token)) && key.GetValueKind(rule.Field)==RegistryValueKind.QWord &&
                        key.GetValue(rule.Field) is long other && other==17L,row.Id+" external kind change preserved");
                    Seed(hive,rule,target);
                    Must(Ok(service.RevertItem(row.Id,Token(service,row.Id,-1))) &&
                        WindowsOptimizeMachineProfile.ReadAtRoot(hive,rule)==prior &&
                        !machine.Read("fixture-owner").Claims.ContainsKey(row.Id),row.Id+" exact restore");
                    Must(!machine.Read("other-fixture-admin").Claims.Any(),row.Id+" empty shared journal releasable");
                    Console.WriteLine($"{row.Id}: actual private WIN32 type={rule.Kind}; before={prior}; written/readback={target}; restore-exact={prior}; external QWORD retained; owner-exclusive.");
                }
                Seed(hive,rule,row.Choices[0].Value);
                host.Authorized=false;
                var denied=State(service,row.Id);
                Must(!denied.GetProperty("canApply").GetBoolean() && denied.GetProperty("current").GetInt32()==0 &&
                    !Ok(service.PreviewItem(row.Id,1,false,Observation(service,row.Id))),row.Id+" unauthorized sees real entry read only");
                host.Authorized=true;
                var policyToken=Token(service,row.Id,1);
                host.Permission=false;
                Must(!Ok(service.ApplyState(row.Id,1,policyToken)) && WindowsOptimizeMachineProfile.ReadAtRoot(hive,rule)==row.Choices[0].Value,
                    row.Id+" revoked write permission held");
                host.Permission=true;
                var storeToken=Token(service,row.Id,1);
                storageWriteAllowed=false;
                Must(!Ok(service.ApplyState(row.Id,1,storeToken)) && WindowsOptimizeMachineProfile.ReadAtRoot(hive,rule)==row.Choices[0].Value,
                    row.Id+" never writes native when journal can't be acquired");
                storageWriteAllowed=true;
                host.Supported=false;
                Must(!State(service,row.Id).GetProperty("canApply").GetBoolean(),row.Id+" disabled OS");
                host.Supported=true;
                Seed(hive,rule,row.Id=="machine.mmcss.responsiveness"?"100":row.Choices[0].Value);
                if(row.Id=="machine.mmcss.responsiveness")
                {
                    Must(!State(service,row.Id).GetProperty("canApply").GetBoolean() &&
                        !WindowsOptimizeMachineProfile.Request(row,"100","20",host) &&
                        !WindowsOptimizeMachineProfile.Request(row,"20","100",host), "MMCSS disabling origin and target blocked");
                }
            }
            var smart=rows.First(r=>r.Id=="machine.service.smart-card");
            var smartRule=WindowsOptimizeMachineProfile.Definition(smart);
            Seed(hive,smartRule,"2");
            Must(smartRule.Paths.Length==3 && WindowsOptimizeMachineProfile.ReadAtRoot(hive,smartRule)=="2",
                "smart-card reads all three service keys");
            using(var divergent=hive.OpenSubKey(smartRule.Paths[2],true))
                divergent!.SetValue(smartRule.Field,3,smartRule.Kind);
            Must(WindowsOptimizeMachineProfile.ReadAtRoot(hive,smartRule)=="unsupported" &&
                !WindowsOptimizeMachineProfile.Request(smart,"2","4",host),"smart-card refuses a divergent origin without writing");
            Seed(hive,smartRule,"2");
            Must(WindowsOptimizeMachineProfile.Request(smart,"2","4",host) &&
                smartRule.Paths.All(p=>{ using var k=hive.OpenSubKey(p,false); return k?.GetValue("Start") is int v && v==4; }),
                "smart-card writes and verifies every service key");
            Seed(hive,smartRule,"2");
            hive.Flush();
        }
        finally { handle?.Close(); PrivateAppearanceHiveChecks.EraseOwnedFixture(temp,stage); }
        Console.WriteLine($"PASS machine profile {_checks} assertions; only application-owned test files with process-private REG_PROCESS_APPKEY. No real HKLM, MMCSS, process or ACL changes.");
    }

    private sealed class Host(RegistryKey root):IWindowsPreferenceHost,WindowsOptimizeMachineProfile.IBackend
    {
        internal int Writes;
        internal bool Authorized=true,Permission=true,Supported=true,FailAfterWrite;
        internal string Account="fixture-owner";
        public PreferenceDesktop Desktop()=>new(Account,1,2,3);
        public bool PageAvailable(string id)=>false;
        public void OpenPage(string id)=>throw new InvalidOperationException();
        public PreferenceReading Read(Setting setting)=>setting.Kind==Argument.MachineProfile?
            WindowsOptimizeMachineProfile.Read(setting,this):new("",[],"not in machine test");
        public bool Request(Setting setting,string expected,string value,PreferenceDesktop d)=>
            setting.Kind==Argument.MachineProfile&&d==Desktop()&&WindowsOptimizeMachineProfile.Request(setting,expected,value,this);
        public string? VersionBlock()=>Supported?null:"isolated disallowed version";
        public bool CanWrite(WindowsOptimizeMachineProfile.Rule _)=>Authorized&&Permission;
        public string Read(WindowsOptimizeMachineProfile.Rule rule)=>WindowsOptimizeMachineProfile.ReadAtRoot(root,rule);
        public bool CompareAndWrite(WindowsOptimizeMachineProfile.Rule rule,string expected,string target)
        {
            if(!CanWrite(rule)) return false;
            Writes++;
            var succeeded = WindowsOptimizeMachineProfile.WriteAtRoot(root,rule,expected,target);
            return succeeded && !FailAfterWrite;
        }
    }

    private static void Seed(RegistryKey root,WindowsOptimizeMachineProfile.Rule rule,string raw)
    {
        foreach(var path in rule.Paths)
        {
            using var key=root.CreateSubKey(path,true);
            if(raw==WindowsOptimizeMachineProfile.Unset) key.DeleteValue(rule.Field,false);
            else key.SetValue(rule.Field,rule.Kind==RegistryValueKind.String?(object)raw:
                unchecked((int)uint.Parse(raw,CultureInfo.InvariantCulture)),rule.Kind);
        }
    }
    private static JsonElement Get(object value)=>JsonSerializer.SerializeToElement(value);
    private static bool Ok(object result)=>Get(result).GetProperty("ok").GetBoolean();
    private static JsonElement State(WindowsOptimizeService service,string id)=>Get(service.GetAllStates()).GetProperty("states").GetProperty(id);
    private static string Observation(WindowsOptimizeService service,string id)=>State(service,id).GetProperty("observation").GetString()!;
    private static string Token(WindowsOptimizeService service,string id,int index)
    {
        var preview=Get(service.PreviewItem(id,index,index<0,Observation(service,id)));
        Must(preview.GetProperty("ok").GetBoolean(),id+" preview "+preview);
        return preview.GetProperty("token").GetString()!;
    }
    private static void Must(bool condition,string name) { if(!condition) throw new InvalidOperationException(name);_checks++; }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int RegLoadAppKeyW(string path,out SafeRegistryHandle key,uint rights,uint options,uint reserved);
}
