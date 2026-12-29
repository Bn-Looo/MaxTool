using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;
using static MaxTool.App.Native.WindowsOptimizeUserAppearance;

internal static class B03AppearanceHiveChecks
{
    private static readonly string[] Ids =
    [
        "desktop.icon.this-pc","desktop.icon.recycle-bin","desktop.icon.users-files","desktop.icon.control-panel",
        "desktop.icon.network","start.shutdown-default","alerts.windows-tips-legacy","privacy.store-search-suggestions-legacy",
        "notepad.classic.word-wrap","notepad.classic.status-bar"
    ];
    private static int _checks, _roundTrips;
    private static void Must(bool condition,string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        _checks++;
    }
    private static JsonElement Json(object obj) => JsonSerializer.SerializeToElement(obj);
    private static bool Ok(object obj) => Json(obj).GetProperty("ok").GetBoolean();
    private static JsonElement State(WindowsOptimizeService s,string id) => Json(s.GetAllStates()).GetProperty("states").GetProperty(id);
    private static string Offer(WindowsOptimizeService s,string id,int index,bool restore=false)
    {
        var lease = Json(s.PreviewItem(id,index,restore,State(s,id).GetProperty("observation").GetString()!));
        Must(lease.GetProperty("ok").GetBoolean(),id + " rejected fixture preview: " + lease);
        return lease.GetProperty("token").GetString()!;
    }

    internal static void Run()
    {
        string stage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory));
        for (DirectoryInfo? d = new(stage); d != null; d = d.Parent)
            if (d.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Private test path is not literal.");
        if (new DriveInfo(Path.GetPathRoot(stage)!).DriveType != DriveType.Fixed) throw new IOException("Private fixture requires a local fixed volume.");
        string home = Path.Combine(stage,"private-hive-"+Guid.NewGuid().ToString("N"));
        if (Directory.Exists(home) || File.Exists(home)) throw new IOException("Private root already exists.");
        Directory.CreateDirectory(home);
        string file = Path.Combine(home,"b03-private.dat");
        try
        {
            int status=RegLoadAppKeyW(file,out var opened,0x2001f,1,0);
            using var handle = opened;
            if (status!=0 || handle.IsInvalid) throw new Win32Exception(status);
            using var hive=RegistryKey.FromHandle(handle);
            var api=new PrivateAccess(hive);
            var host=new PrivateHost(api);
            var store=new WindowsOptimizeStore(Path.Combine(home,"app"),Path.Combine(home,"account"));
            WindowsOptimizeService Service() => new(host,store,()=>1);
            var service=Service();
            Must(ById.Values.Count(r=>r.Kind==Argument.UserAppearance && Definition(r).B03Note!=null)==10,"exactly ten B03 registered rows");
            Must(Ids.Distinct().Count()==10,"no duplicate B03 IDs");
            Console.WriteLine("B03 real Win32 registry I/O only to new REG_PROCESS_APPKEY fixture; no live HKCU/HKLM or Windows component changes.");
            foreach (var id in Ids)
            {
                Setting row=ById[id];
                var rule=Definition(row);
                using var first=hive.CreateSubKey(rule.Key,true);
                using var second=rule.SecondKey==null?null:hive.CreateSubKey(rule.SecondKey,true);
                using var untouched=hive.CreateSubKey(@"TestProof\DoNotWrite",true);
                untouched.SetValue("marker",12,RegistryValueKind.DWord);
                string[] priorVals=second==null?row.Choices.Select(x=>x.Value).Append(Unset).Distinct().ToArray():
                    (from a in new[]{"0","1",Unset} from b in new[]{"0","1",Unset} select a+"|"+b).ToArray();
                Must(row.Control=="select" && PortableChoiceChecks.ExactChoices(row) && !row.UsesPower && !row.Machine,id+" existing personal, portable explicit select");
                Must(IsVersionSupported(rule,rule.SinceBuild) && !IsVersionSupported(rule,rule.SinceBuild-1) &&
                    !IsVersionSupported(rule,27000),id+" conservative Windows builds");
                Must(GuardLegacy(@"HKEY_CURRENT_USER\"+rule.Key,rule.Field,out var guard) && guard==id,id+" first exact old backup guard");
                if(second!=null)
                {
                    Must(GuardLegacy(@"HKEY_CURRENT_USER\"+rule.SecondKey,rule.Field,out guard)&&guard==id,id+" second exact old backup guard");
                    Must(!row.Accepts("1|0") && row.Accepts("1|0",original:true) && !row.Accepts("0|0|0",true),id+" only coherent applied states, mixed original with exact grammar");
                }

                foreach (string original in priorVals)
                foreach (int pick in Enumerable.Range(0,row.Choices.Length).Where(n=>row.Choices[n].Value!=original))
                {
                    string target=row.Choices[pick].Value;
                    Seed(first,second,rule.Field,original);
                    Must(ReadAtRoot(hive,rule)==original,id+" capture exact starting value(s) and existence");
                    var view=State(service,id);
                    if(second!=null&&original.Contains('|')&&row.Choices.All(c=>c.Value!=original))
                        Must(view.GetProperty("current").GetInt32()==-1 && view.GetProperty("label").GetString()!.Contains("经典："), id+" mixed values have no false uniform UI state");
                    string lease=Offer(service,id,pick);
                    Must(ReadAtRoot(hive,rule)==original,id+" preview stays read-only");
                    Must(!Ok(service.ApplyState(id,pick,"invalid")) && ReadAtRoot(hive,rule)==original,id+" requires one-use confirmation");
                    Must(Ok(service.ApplyState(id,pick,lease)) && ReadAtRoot(hive,rule)==target,id+" real typed write and independent values read back");
                    var claim=store.Read(host.Desktop().Account).Claims[id];
                    Must(claim.Prior==original && claim.Target==target && claim.Verified,id+" durable exact prior and full verified target");
                    Must(!Ok(service.ApplyState(id,pick,lease)),id+" consumed confirmation");
                    var restarted=Service(); // An independent coordinator reads the durable receipts again.
                    string undo=Offer(restarted,id,-1,true);
                    (second??first).SetValue(rule.Field,"foreign-fixture-type",RegistryValueKind.String);
                    Must(!Ok(restarted.RevertItem(id,undo)) && (second??first).GetValueKind(rule.Field)==RegistryValueKind.String,
                        id+" never replaces concurrent foreign fixture value");
                    Seed(first,second,rule.Field,target);
                    Must(Ok(restarted.RevertItem(id,Offer(restarted,id,-1,true))) && ReadAtRoot(hive,rule)==original,
                        id+" restore exact value(s), never guess absent or mixed state");
                    Must(!store.Read(host.Desktop().Account).Claims.ContainsKey(id), id+" settled receipt cleared");
                    Console.WriteLine($"B03-PRIVATE {id}: prior={original}; native-dword-readback={target}; restored={original}; external-type-preserved.");
                    _roundTrips++;
                }

                if(id=="start.shutdown-default")
                {
                    first.SetValue(rule.Field,0,RegistryValueKind.DWord);
                    Must(!State(service,id).GetProperty("canApply").GetBoolean() && !WriteAtRoot(hive,rule,"0","2") &&
                        first.GetValue(rule.Field) is int original && original==0,id+" rejects unfamiliar original DWORD");
                }
                Seed(first,second,rule.Field,second!=null?"0|0":id=="start.shutdown-default"?"1":"0");
                api.Denied=id;
                Must(!State(service,id).GetProperty("canApply").GetBoolean(),id+" policy block must be read-only");
                api.Denied=null;
                Must((int)untouched.GetValue("marker")! ==12,id+" unrelated value and key never touched");
                if(second==null)
                {
                    string original=id=="start.shutdown-default"?"1":"0", goal=row.Choices.First(c=>c.Value!=original).Value;
                    int probe=0;
                    bool applied=WriteAtRoot(hive,rule,original,goal,()=>++probe!=3);
                    Must(!applied && probe>=4 && ReadAtRoot(hive,rule)==original,id+" injected verification failure restored real private value");
                    Console.WriteLine($"B03-SINGLE-FAULT {id}: attempted {original}->{goal}, one deliberate post-write check denial; exact prior {original} confirmed.");
                }
                else
                {
                    api.FailSecond=id;
                    string pairLease=Offer(service,id,1);
                    Must(!Ok(service.ApplyState(id,1,pairLease)) && ReadAtRoot(hive,rule)=="0|0",
                        id+" injected second-slot refusal compensates first in real private hive");
                    api.FailSecond=null;
                    var pending=store.Read(host.Desktop().Account).Claims[id];
                    Must(!pending.Verified && pending.Prior=="0|0"&&pending.Target=="1|1",id+" failure leaves exact durable unverified proof");
                    var resumed=Service();
                    Must(Ok(resumed.RevertItem(id,Offer(resumed,id,-1,true))) && ReadAtRoot(hive,rule)=="0|0",
                        id+" clearing confirmed original after compensate performs no extra write");
                    api.ForeignSecond=id;
                    pairLease=Offer(service,id,1);
                    Must(!Ok(service.ApplyState(id,1,pairLease)) && first.GetValue(rule.Field) is int mine && mine==0 &&
                        second.GetValue(rule.Field) is string other && other=="outside-during-second",id+" second foreign type survives; first our write compensated");
                    api.ForeignSecond=null;
                    Seed(first,second,rule.Field,"0|0");
                    Must(Ok(service.RevertItem(id,Offer(service,id,-1,true))),id+" deliberate fixture restoration and record removal");
                    Console.WriteLine($"B03-PAIR-FAULT {id}: first changed through private hive and compensated; second policy-failure and external REG_SZ preserved.");
                }
            }
            MissingClassicTopologyChecks(hive,home);
            hive.Flush();
            Console.WriteLine($"PASS B03 ten exact rows, {_roundTrips} private-hive native round trips and {_checks} assertions.");
        }
        finally { PrivateAppearanceHiveChecks.EraseOwnedFixture(home,stage); }
    }

    // Separate application-owned logical hive per case; no writes outside the process-private .dat.
    private static void MissingClassicTopologyChecks(RegistryKey hive,string home)
    {
        var id="desktop.icon.this-pc";
        var row=ById[id];
        var rule=Definition(row);
        using var incomplete=hive.CreateSubKey(@"TestProof\MissingClassic",true);
        using var first=incomplete.CreateSubKey(rule.Key,true);
        first.SetValue(rule.Field,0,RegistryValueKind.DWord);
        using var marker=incomplete.CreateSubKey(@"TestProof\Neighbor",true);
        marker.SetValue("sentinel",91,RegistryValueKind.DWord);
        var ownApi=new PrivateAccess(incomplete);
        var host=new PrivateHost(ownApi);
        var store=new WindowsOptimizeStore(Path.Combine(home,"topology-app"),Path.Combine(home,"topology-account"));
        WindowsOptimizeService Service() => new(host,store,()=>1);
        int hidden=Array.FindIndex(row.Choices,c=>c.Value=="1|1");
        Must(hidden>=0,"fixture chooses hide desktop icon");
        var service=Service();
        Must(TryPortableEncode(row,ReadAtRoot(incomplete,rule),out string portable) && portable=="0|0" &&
             !AcceptsPortableValue(row,"1|missing_key"),
             "single-key readback exports normal generic preference, never a portable machine-topology marker");
        var presetFile=Path.Combine(home,"single-key-portable.mtcfg");
        File.WriteAllText(presetFile,JsonSerializer.Serialize(new {schema="MaxTool.WindowsPreferences/1",items=new[]{new{id,value="1|1"}}}));
        Must(Ok(service.ImportPreset(presetFile)) && (int)first.GetValue(rule.Field)! ==0,"portable import itself is passive");
        var presetPreview=Json(service.PreviewPreset("current"));
        Must(presetPreview.GetProperty("change").GetInt32()==1 && presetPreview.GetProperty("skip").GetInt32()==0 &&
             Ok(service.ApplyPreset("current",presetPreview.GetProperty("token").GetString()!)) &&
             (int)first.GetValue(rule.Field)! ==1 && incomplete.OpenSubKey(rule.SecondKey!)==null,
             "ordinary portable preference maps onto known existing slot, does not create the absent slot");
        Must(Ok(service.RevertItem(id,Offer(service,id,-1,true))) && (int)first.GetValue(rule.Field)! ==0,
             "portable single-key action produces exact local recovery evidence");
        Must(Ok(service.ApplyState(id,hidden,Offer(service,id,hidden))) && first.GetValue(rule.Field) is int v && v==1 && incomplete.OpenSubKey(rule.SecondKey!)==null,
            "recognized one-key machine may change existing key; no missing classic key is created");
        var reopen=Service();
        Must(Ok(reopen.RevertItem(id,Offer(reopen,id,-1,true))) && first.GetValue(rule.Field) is int restored && restored==0 &&
             incomplete.OpenSubKey(rule.SecondKey!)==null,
             "exact single-key restore works while topology stays one-key");
        service=Service();
        Must(Ok(service.ApplyState(id,hidden,Offer(service,id,hidden))) && (int)first.GetValue(rule.Field)! ==1,
             "one-key fixture created another actual receipt");
        var claim=store.Read(host.Desktop().Account).Claims[id];
        using var second=incomplete.CreateSubKey(rule.SecondKey!,true);
        second.SetValue(rule.Field,1,RegistryValueKind.DWord); // represents independent later Windows state
        reopen=Service();
        var st=State(reopen,id);
        var preview=Json(reopen.PreviewItem(id,-1,true,st.GetProperty("observation").GetString()!));
        bool wrote=preview.GetProperty("ok").GetBoolean() && Ok(reopen.RevertItem(id,preview.GetProperty("token").GetString()!));
        int primary=(int)first.GetValue(rule.Field)!;int classic=(int)second.GetValue(rule.Field)!;
        Console.WriteLine($"B03-TOPOLOGY prior={claim.Prior}; target={claim.Target}; restorePreview={preview.GetProperty("ok").GetBoolean()}; restoreOk={wrote}; first={primary}; externalSecond={classic}");
        Must(!wrote && primary==1 && classic==1 && (int)marker.GetValue("sentinel")! ==91 &&
             store.Read(host.Desktop().Account).Claims.ContainsKey(id),
             "when an unowned classic slot appears later with identical value, old one-key receipt may not undo either key or discard its recovery evidence");
        // A separate private test root simulates concurrent Classic key creation immediately after
        // our first-key write. Disallow successful feedback and compensate only the value we own.
        using(var race=hive.CreateSubKey(@"TestProof\ClassicAppearedDuringWrite",true))
        using(var raceFirst=race.CreateSubKey(rule.Key,true))
        {
            raceFirst.SetValue(rule.Field,0,RegistryValueKind.DWord);
            var oldRaw=ReadAtRoot(race,rule);
            var raceOption=Read(row,new PrivateAccess(race)).Options[hidden].Value;
            int probes=0;
            bool accepted=WriteAtRoot(race,rule,oldRaw,raceOption,()=>{
                if(++probes==3)
                {
                    using var added=race.CreateSubKey(rule.SecondKey!,true);
                    added.SetValue(rule.Field,1,RegistryValueKind.DWord);
                }
                return true;
            });
            using var emerged=race.OpenSubKey(rule.SecondKey!);
            Must(!accepted && (int)raceFirst.GetValue(rule.Field)! ==0 && emerged?.GetValue(rule.Field) is int newClassic && newClassic==1,
                 "if classic slot emerges mid-write, compensate only the owned first slot and leave external value intact");
        }

        // Simulate a receipt written by the previous storage schema, not a newly created current receipt.
        // Equal prior/target cannot reveal whether the classic key existed at the time.
        var legacyStore=new WindowsOptimizeStore(Path.Combine(home,"legacy-topology-app"),Path.Combine(home,"legacy-topology-account"));
        using (legacyStore.Acquire())
        {
            var oldBook=legacyStore.Read(host.Desktop().Account);
            oldBook.Claims[id]=new PreferenceReceipt(id,"0|0","1|1",Guid.NewGuid(),Verified:true);
            legacyStore.Save(oldBook);
        }
        var legacy=new WindowsOptimizeService(host,legacyStore,()=>1);
        var oldState=State(legacy,id);
        var oldPreview=Json(legacy.PreviewItem(id,-1,true,oldState.GetProperty("observation").GetString()!));
        bool oldUndo=oldPreview.GetProperty("ok").GetBoolean() && Ok(legacy.RevertItem(id,oldPreview.GetProperty("token").GetString()!));
        Must(!oldUndo && (int)first.GetValue(rule.Field)! ==1 && (int)second.GetValue(rule.Field)! ==1 &&
             legacyStore.Read(host.Desktop().Account).Claims.ContainsKey(id),
             "legacy equal-pair receipt without topology evidence is retained but cannot silently restore both keys");

    }

    private static void Put(RegistryKey key,string name,string val)
    {
        if(val==Unset)key.DeleteValue(name,false);
        else key.SetValue(name,int.Parse(val,System.Globalization.CultureInfo.InvariantCulture),RegistryValueKind.DWord);
    }
    private static void Seed(RegistryKey first,RegistryKey? second,string name,string value)
    {
        if(second==null)Put(first,name,value);
        else { var parts=value.Split('|');Put(first,name,parts[0]);Put(second,name,parts[1]); }
    }

    private sealed class PrivateAccess(RegistryKey root):IAppearanceApi
    {
        public string? Denied,FailSecond,ForeignSecond;
        public string? IsBlocked(Rule rule)=>rule.Id==Denied?"isolated B03 policy":null;
        public string ReadField(Rule rule)=>ReadAtRoot(root,rule);
        public bool CompareAndWrite(Rule rule,string expected,string target)
        {
            if(rule.Id!=FailSecond && rule.Id!=ForeignSecond)return WriteAtRoot(root,rule,expected,target);
            using var first=root.OpenSubKey(rule.Key,true)!;
            using var second=root.OpenSubKey(rule.SecondKey!,true)!;
            RegistryKey[] owned=[first,second];
            return RunPair(expected,target,i=>owned[i].GetValue(rule.Field) switch
            {
                null=>Unset,int d=>d.ToString(System.Globalization.CultureInfo.InvariantCulture),_=>"external"
            },(i,val)=>
            {
                if(i==1 && val=="1")
                {
                    if(rule.Id==ForeignSecond)owned[i].SetValue(rule.Field,"outside-during-second",RegistryValueKind.String);
                    throw new IOException("Deliberate fixture second-slot failure");
                }
                Put(owned[i],rule.Field,val);
            },()=>true);
        }
    }
    private sealed class PrivateHost(PrivateAccess api):IWindowsPreferenceHost
    {
        public PreferenceDesktop Desktop()=>new("b03-private-isolated",1,1,1);
        public PreferenceReading Read(Setting row)=>row.Kind==Argument.UserAppearance && Definition(row).B03Note!=null
            ? WindowsOptimizeUserAppearance.Read(row,api) : new("",[],"outside B03 isolation");
        public bool Request(Setting row,string expected,string value,PreferenceDesktop desktop)=>
            row.Kind==Argument.UserAppearance && Definition(row).B03Note!=null && desktop==Desktop() &&
            WindowsOptimizeUserAppearance.Request(row,expected,value,api);
        public bool PageAvailable(string id)=>false;
        public void OpenPage(string id)=>throw new InvalidOperationException("No Windows launch is allowed in this fixture.");
    }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int RegLoadAppKeyW(string file,out SafeRegistryHandle handle,uint access,uint options,uint reserved);
}
