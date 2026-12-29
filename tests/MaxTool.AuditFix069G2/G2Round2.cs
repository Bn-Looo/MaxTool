using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaxTool.Core.Config;
using MaxTool.Core.Injection;
using MaxTool.Core.Models;
using MaxTool.Core.Saves;
using MaxTool.App.Services;

internal static class G2Round2
{
    public static async Task Run(string fixtureRoot, Action<string,bool> check)
    {
        string r=Directory.CreateDirectory(Path.Combine(fixtureRoot,"Round2")).FullName;
        string Dir(string name) => Directory.CreateDirectory(Path.Combine(r,name)).FullName;
        const string game="g";
        string data=Dir("fake-game");
        File.WriteAllText(Path.Combine(data,"slot.sav"),"original");
        string app=Dir("src");
        var source=new SaveGameService(app);
        check("G2Round2 fixture source",source.SetTarget(game,"Game",new[]{data},true,true,false,false).Ok);
        var created=source.CreateBackup(game,"manual","original",false);
        check("G2Round2 fixture backup",created.Ok);
        string original=created.Backup!.ZipPath, id=created.Backup.Id;
        string bundle=Path.Combine(r,"full.mtsave");
        check("G2Round2 fixture complete bundle",source.ExportBundle(game,bundle).Ok);
        byte[] originalZip=File.ReadAllBytes(original);
        // ST02: hold exactly the production transaction gate on another thread; no fake timing inference.
        var gate=typeof(SaveGameService).GetField("_gate",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(source)!;
        using var entered=new ManualResetEventSlim();using var unlock=new ManualResetEventSlim();
        var held=Task.Run(()=>{lock(gate){entered.Set();unlock.Wait(TimeSpan.FromSeconds(10));}});
        if(!entered.Wait(5000)) throw new Exception("fixture gate unavailable");
        try {
            var snapshotTask=Task.Run(()=>source.GetAutoState());
            check("ST02 committed snapshot accessible while archive lock held", await Task.WhenAny(snapshotTask,Task.Delay(3000))==snapshotTask && (await snapshotTask).Games.Single().GameId==game);
            var mutation=Task.Run(()=>source.SetTarget(game,"Game",new[]{data},true,true,false,false));
            check("ST02 mutation stays serialized",await Task.WhenAny(mutation,Task.Delay(100))!=mutation);
            unlock.Set();check("ST02 mutation resumes", (await mutation).Ok);
        } finally { unlock.Set();await held; }
        source.SetTarget(game,"Game",new[]{data},true,true,false,true);source.SetAutoSettings(true,120,false,30,true,60);
        using var watchEntered=new ManualResetEventSlim();using var watchRelease=new ManualResetEventSlim();
        using(var auto=new SaveAutoBackupService(source,path=>{watchEntered.Set();watchRelease.Wait(TimeSpan.FromSeconds(10));return new FileSystemWatcher(path);}))
        {
            auto.QueueTick(new[]{(game,true)},DateTimeOffset.Now);
            if(!watchEntered.Wait(5000)) throw new Exception("fixture watcher did not start");
            try {
                var submit=Task.Run(()=>{for(int i=0;i<100;i++)auto.QueueTick(Array.Empty<(string,bool)>(),DateTimeOffset.Now);auto.QueueTick(new[]{(game,false)},DateTimeOffset.Now);});
                check("ST02 hung watcher cannot obstruct 101 poll submissions",await Task.WhenAny(submit,Task.Delay(2000))==submit);
            } finally {watchRelease.Set();}
            check("ST03 coalesced watcher work retains exit",SpinWait.SpinUntil(()=>JsonSerializer.SerializeToElement(auto.GetStatus()).GetProperty("pendingExit").GetArrayLength()==1,4000));
            auto.QueueTick(new[]{(game,true)},DateTimeOffset.Now);
            check("ST03 restart cancels pending exit",SpinWait.SpinUntil(()=>JsonSerializer.SerializeToElement(auto.GetStatus()).GetProperty("pendingExit").GetArrayLength()==0,4000));
        }
        var tracker=new SaveRunEdgeTracker();var gone=new HashSet<(int,long)>();
        (string,bool)[] Obs(string? g,int p,long b)=>tracker.Observe(g,p,b,(pid,birth)=>gone.Contains((pid,birth))).ToArray();
        check("ST03 first verified start",Obs("a",51,10).SequenceEqual(new[]{("a",true)}));
        check("ST03 unfocused or unknown read is not an exit",Obs(null,0,0).Length==0);
        check("ST03 foreground switch while A lives adds only B",Obs("b",52,20).SequenceEqual(new[]{("b",true)}));
        gone.Add((51,10));check("ST03 background A exits exactly once",Obs("b",52,20).SequenceEqual(new[]{("a",false)})&&Obs("b",52,20).Length==0);
        check("ST03 reused PID for another game emits bound exit and start",Obs("c",52,30).SequenceEqual(new[]{("b",false),("c",true)}));
        gone.Add((52,30));check("ST03 normal end after mutable selection cleared",Obs(null,0,0).SequenceEqual(new[]{("c",false)}));

        // Real backup and registration in fixture only: simulate disconnected custom library via directory rename.
        var off=new SaveGameService(Dir("offline"));string lib=Dir("selected");
        check("BE2-01 select external library",off.SetBackupRoot(lib).Ok && off.SetTarget(game,"Game",new[]{data},true,true,false,false).Ok);
        var pre=off.CreateBackup(game,"manual","pre",false);
        if(!pre.Ok) throw new Exception(pre.Message);
        Directory.Move(lib,lib+".unplugged");
        off=new SaveGameService(Dir("offline"));
        check("BE2-01 retains unavailable chosen directory",off.IsBackupRootCustom && off.BackupRoot==lib && !JsonSerializer.SerializeToElement(off.GetConfigPayload()).GetProperty("backupRootAvailable").GetBoolean());
        check("BE2-01 offline manual/auto request both blocked",!off.CreateBackup(game,"manual","x",false).Ok && !off.CreateBackup(game,"auto","x",true).Ok && !Directory.Exists(lib) && !Directory.EnumerateFiles(Path.Combine(off.RootDirectory,"backups"),"*",SearchOption.AllDirectories).Any());
        Directory.Move(lib+".unplugged",lib);
        check("BE2-01 reconnect uses original archive",off.VerifyBackup(game,pre.Backup!.Id).Ok);

        var dest=new SaveGameService(Dir("dest"));var imported=dest.ImportBundle(bundle);
        check("BE2-02 normal import and same-content dedup",imported.Ok && imported.Imported==1 && dest.ImportBundle(bundle).SkippedExisting==1);
        var first=dest.ListBackups(game).Single();File.WriteAllBytes(first.ZipPath,new byte[]{1,2,3});
        var recovered=dest.ImportBundle(bundle);var other=dest.ListBackups(game).Single(x=>x.Id!=first.Id);
        check("BE2-02 damaged same ID original preserved new independently selectable",recovered.Ok && recovered.Imported==1 && File.ReadAllBytes(first.ZipPath).SequenceEqual(new byte[]{1,2,3}) && dest.VerifyBackup(game,other.Id).Ok && dest.PreviewRestore(game,other.Id).Ok);
        check("BE2-02 stable suffix retry idempotent",dest.ImportBundle(bundle).SkippedExisting==1 && dest.ListBackups(game).Count==2);
        var different=new SaveGameService(Dir("different"));different.ImportBundle(bundle);
        var existing=different.ListBackups(game).Single();FixZip(existing.ZipPath,data,encoding:"different",marker:"ok");byte[] otherBytes=File.ReadAllBytes(existing.ZipPath);
        check("BE2-02 healthy same ID differing content preserves both",different.ImportBundle(bundle).Imported==1 && different.ListBackups(game).Count==2 && File.ReadAllBytes(existing.ZipPath).SequenceEqual(otherBytes));
        var remap=new SaveGameService(Dir("remap"));string mapped=Dir("different-root");
        remap.SetTarget("remap","Game",new[]{mapped},true,false,false,false);
        check("BE2-02 explicit game remap repeat idempotent",remap.ImportBundle(bundle,"remap").Imported==1 && remap.ImportBundle(bundle,"remap").SkippedExisting==1 && remap.VerifyBackup("remap",remap.ListBackups("remap").Single().Id).Ok);
        foreach (var inp in new[]{bundle,original})
        {
            var fails=new SaveGameService(Dir("bad-conf"+Path.GetExtension(inp)));Directory.CreateDirectory(fails.ConfigPath);
            var bad=fails.ImportBundle(inp);
            check("BE2-03 "+Path.GetExtension(inp)+" config persist failure leaves no published archive",!bad.Ok && !Directory.EnumerateFiles(fails.BackupRoot,"*.zip",SearchOption.AllDirectories).Any() && !fails.ListBackups(null).Any());
            Directory.Delete(fails.ConfigPath);
            check("BE2-03 "+Path.GetExtension(inp)+" retry then cold global enumeration/preview",fails.ImportBundle(inp).Ok &&
                new SaveGameService(Path.GetDirectoryName(fails.RootDirectory)).ListBackups(null).Single() is var recoveredRec && fails.PreviewRestore(game,recoveredRec.Id).Ok);
        }
        foreach(var inp in new[]{bundle,original})
        {
            string indexData=Dir("indexfail"+Path.GetExtension(inp));var fails=new SaveGameService(indexData);
            string index=Path.Combine(fails.BackupRoot,game,"index.json");Directory.CreateDirectory(index);
            var bad=fails.ImportBundle(inp);check("BE2-03 "+Path.GetExtension(inp)+" index persist failure visible",!bad.Ok && bad.Message.Contains("索引") && new SaveGameService(indexData).ListBackups(null).Count==1);
            Directory.Delete(index);var retried=fails.ImportBundle(inp);
            check("BE2-03 "+Path.GetExtension(inp)+" retry repairs index and cold preview", retried.Ok && File.Exists(index) && new SaveGameService(indexData).PreviewRestore(game,fails.ListBackups(null).Single().Id).Ok);
        }
        foreach (string marker in new[]{"empty","only","badjson","count","length","badpath","crc","legacy","ok"})
        {
            FixZip(original,data,encoding:"raw-body-abc",marker:marker);
            check("BE2-05 manifest/content gate "+marker,source.VerifyBackup(game,id).Ok==(marker=="ok"||marker=="legacy"));
        }
        File.WriteAllBytes(original,originalZip);
        check("BE2-05 original backup still verifies and previews",source.VerifyBackup(game,id).Ok && source.PreviewRestore(game,id).Ok);

        string cfgDir=Dir("auth");var cfg=new SettingsStore(cfgDir);
        var latest=new AppSettings{AiApiEnabled=true,AiApiPermissionLevel="full",AiApiToken="fixture-old"};cfg.Save(latest);
        latest.AiApiEnabled=false;latest.AiApiPermissionLevel="read_only";latest.AiApiToken="";cfg.Save(latest);
        check("BT-01 healthy main remains revoked",!cfg.Load().AiApiEnabled);
        File.WriteAllText(cfg.SettingsFilePath,"{");var fallback=cfg.Load();
        check("BT-01 previous mirror never reauthorizes stale token",!fallback.AiApiEnabled && fallback.AiApiPermissionLevel=="read_only" && fallback.AiApiToken=="");
        latest=new AppSettings{AiApiEnabled=true,AiApiPermissionLevel="read_only",AiApiToken="fixture-new"};cfg.Save(latest);
        check("BT-01 valid explicitly enabled main is retained",cfg.Load().AiApiEnabled && cfg.Load().AiApiToken=="fixture-new");
        var calls=new List<AiApiSaveSnapshot>();
        string? Apply(bool en,string perm,string token,bool listener)=>LocalAiApiService.ApplyReloadedAuthorization(new(en,perm,8081,token),s=>{calls.Add(s);return s.Enabled && listener;});
        check("BE2-07 loaded disabled stops old listener",Apply(false,"full","fixture",true)==null && !calls.Last().Enabled && calls.Last().Token=="");
        check("BE2-07 loaded lower permission applied",Apply(true,"read_only","fixture",true)==null && calls.Last().Enabled && calls.Last().PermissionLevel=="read_only");
        check("BE2-07 simulated port conflict reports failure and closes old runtime",Apply(true,"full","fixture",false)!=null && !calls.Last().Enabled && calls.Last().Token=="");
        check("BE2-07 contradictory close acknowledgement is never success",LocalAiApiService.ApplyReloadedAuthorization(new(false,"read_only",8081,""),_=>true)?.Contains("未能确认")==true);
        int before=calls.Count;
        check("BE2-07 missing token never starts listener",Apply(true,"full","",true)!=null && calls.Count==before+1 && !calls.Last().Enabled);
        File.WriteAllText(cfg.SettingsFilePath,"{");before=calls.Count;
        check("BE2-07 strict failed reload yields no authorized replacement",!cfg.TryLoadStrict(out var noSettings,out var error)&&noSettings==null&&error!=null&&before==calls.Count);

        string target=Dir("inj"),legacy=Path.Combine(target,".handheldopti_backup"),canon=Path.Combine(target,".maxtool_backup","originals");
        string alien=Path.Combine(target,"other_backup");Directory.CreateDirectory(alien);
        File.WriteAllText(Path.Combine(alien,"pendingManifest.json"),"{}");File.WriteAllText(Path.Combine(alien,"KEEP"),"private");
        var pick=typeof(InjectionEngine).GetMethod("PickBackupFolder",BindingFlags.NonPublic|BindingFlags.Static)!;
        var copy=typeof(InjectionEngine).GetMethod("CopyOwnedLegacyOriginals",BindingFlags.NonPublic|BindingFlags.Static)!;
        check("INJ-I03 unrelated manifest directory never selected",(string)pick.Invoke(null,new object[]{target})! == Path.Combine(target,".maxtool_backup"));
        string orig=Directory.CreateDirectory(Path.Combine(legacy,"originals")).FullName;Directory.CreateDirectory(canon);
        File.WriteAllText(Path.Combine(orig,"keep.bin"),"fixture");File.WriteAllText(Path.Combine(orig,"untracked"),"untracked");
        string hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(orig,"keep.bin"))));
        var m=new InjectionManifest{GameId="fake",TargetRenderDirectory=target,BackedUpFiles=new(){new(){RelativePath="fake.sav",BackupFileName="keep.bin",Sha256=hash}}};
        string mf=Path.Combine(legacy,"pendingManifest.json");File.WriteAllText(mf,JsonSerializer.Serialize(m,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase}));
        var reads=new InjectionEngine(null!,Dir("inj-app"),()=>0);
        check("INJ-I03 explicit valid manifest recognized",reads.ReadManifest(target)?.GameId=="fake" && (string)pick.Invoke(null,new object[]{target})! == legacy);
        void Copy(string gid, Action<string>? remember=null) => copy.Invoke(null,new object[]{target,gid,legacy,canon,m,remember ?? (_=>{})});
        bool Rejected(Action op){try {op();return false;}catch(TargetInvocationException ex) when(ex.InnerException is IOException){return true;}}
        check("INJ-I03 game ownership mismatch refuses migration",Rejected(()=>Copy("foreign")));
        check("INJ-I03 simulated copy failure leaves legacy untouched",Rejected(()=>Copy("fake",_=>throw new IOException("fixture"))) && !File.Exists(Path.Combine(canon,"keep.bin")) && File.Exists(Path.Combine(orig,"keep.bin")));
        File.WriteAllText(Path.Combine(canon,"keep.bin"),"untouched");
        check("INJ-I03 unequal colliding backup not overwritten",Rejected(()=>Copy("fake")) && File.ReadAllText(Path.Combine(canon,"keep.bin"))=="untouched");
        File.Delete(Path.Combine(canon,"keep.bin"));Copy("fake");
        check("INJ-I03 only manifest-listed data copied, unrelated and legacy retained",File.ReadAllText(Path.Combine(canon,"keep.bin"))=="fixture" && !File.Exists(Path.Combine(canon,"untracked")) && File.Exists(Path.Combine(alien,"KEEP")) && File.Exists(Path.Combine(orig,"untracked")));
        string receipt=Path.Combine(target,".maxtool_backup","legacy-migrated.sha256");
        File.WriteAllText(receipt,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(mf))));
        check("INJ-I03 retained legacy does not reactivate after canonical restore",reads.ReadManifest(target)==null && File.Exists(mf));
        m.TargetRenderDirectory="";File.WriteAllText(mf,JsonSerializer.Serialize(m,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase}));check("INJ-I03 ambiguous legacy target untrusted",reads.ReadManifest(target)==null);
        File.WriteAllText(mf,"{");check("INJ-I03 malformed legacy untrusted",reads.ReadManifest(target)==null && File.Exists(Path.Combine(alien,"KEEP")));
    }
    private static void FixZip(string path,string root,string encoding,string marker)
    {
        File.Delete(path);
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create))
        {
            if(marker=="empty")return;
            if(marker!="only") {
                using var st=zip.CreateEntry(marker=="badpath"?"p12/a.sav":"p0/a.sav",CompressionLevel.NoCompression).Open();
                st.Write(Encoding.ASCII.GetBytes(encoding));
            }
            string meta=marker=="badjson"?"{":marker=="legacy"?JsonSerializer.Serialize(new {gameId="g",sourcePaths=new[]{root}}):
                JsonSerializer.Serialize(new{gameId="g",sourcePaths=new[]{root},fileCount=marker=="count"?3:1,totalBytes=Encoding.ASCII.GetByteCount(encoding)+(marker=="length"?1:0)});
            using var ms=zip.CreateEntry("_manifest.json",CompressionLevel.NoCompression).Open();ms.Write(Encoding.UTF8.GetBytes(meta));
        }
        if(marker=="crc"){
            byte[] bytes=File.ReadAllBytes(path);int idx=bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(encoding));if(idx<0)throw new IOException("fixture raw marker missing");bytes[idx]^=1;File.WriteAllBytes(path,bytes);
        }
    }
}
