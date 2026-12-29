using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json;
using MaxTool.Core.Config;
using MaxTool.Core.Saves;
using MaxTool.Core.Services;
using MaxTool.Core.Diagnostics;
using MaxTool.Core.Models;
using MaxTool.Core.Components;
using MaxTool.App.Services;

string root = Path.Combine(Path.GetTempPath(), "MaxTool-G2-fixtures-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
Environment.SetEnvironmentVariable("MAXTOOL_DATA_ROOT", Path.Combine(root, "default"), EnvironmentVariableTarget.Process);
int count = 0, failed = 0;
void Check(string name, bool ok)
{
    count++; if (!ok) failed++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}");
}
string Dir(string rel)
{
    string path = Path.Combine(root, rel); Directory.CreateDirectory(path); return path;
}
bool Throws<T>(Action action) where T:Exception
{
    try { action(); return false; }
    catch (T) { return true; }
    catch (TargetInvocationException e) when(e.InnerException is T) { return true; }
}
async Task<bool> ThrowsAsync<T>(Func<Task> action) where T:Exception
{
    try { await action(); return false; } catch(T) { return true; }
}
try
{
    await G2Round2.Run(root, Check);
    var saves = new SaveGameService(Dir("saves"));
    string old = Dir(@"old\GameData"), migrated = Dir(@"migrated\slot");
    Directory.CreateDirectory(Path.Combine(old,"slot"));
    Directory.CreateDirectory(Path.Combine(migrated,"slot"));
    File.WriteAllText(Path.Combine(old,@"slot\state.sav"),"original-nested");
    Check("A01 setup old root", saves.SetTarget("fixture","Fixture",new[]{old},true,false,false,false).Ok);
    var backup = saves.CreateBackup("fixture", "manual", "baseline", false);
    Check("A01 backup created",backup.Ok);
    File.WriteAllText(Path.Combine(old,"state.sav"),"unrelated");
    File.WriteAllText(Path.Combine(old,@"slot\state.sav"),"modified");
    var p = saves.PreviewRestore("fixture",backup.Backup!.Id);
    Check("A01 same root preview preserves slot",p.Ok && p.Preview!.SampleFiles!.Single()==@"slot\state.sav");
    Check("A01 same root restore",saves.RestoreBackup("fixture",backup.Backup.Id,p.Preview!.Token,_=>true).Ok &&
        File.ReadAllText(Path.Combine(old,"state.sav"))=="unrelated" && File.ReadAllText(Path.Combine(old,@"slot\state.sav"))=="original-nested");
    File.WriteAllText(Path.Combine(migrated,@"slot\state.sav"),"new-nested");
    File.WriteAllText(Path.Combine(migrated,"state.sav"),"different-root-slot");
    Check("A01 migrate roots",saves.SetTarget("fixture","Fixture",new[]{migrated},true,false,false,false).Ok);
    p=saves.PreviewRestore("fixture",backup.Backup.Id);
    Check("A01 renamed root preview correct target",p.Ok && p.Preview!.SampleTargetPaths!.Single()==Path.Combine(migrated,@"slot\state.sav") && p.Preview.RootMappings!.Single().Contains(old) && File.ReadAllText(Path.Combine(migrated,"state.sav"))=="different-root-slot");
    string token=p.Preview!.Token;
    File.WriteAllText(Path.Combine(migrated,@"slot\state.sav"),"changed-after-preview");
    Check("A01 stale preview blocks all writes",!saves.RestoreBackup("fixture",backup.Backup.Id,token,_=>true).Ok &&
        File.ReadAllText(Path.Combine(migrated,@"slot\state.sav"))=="changed-after-preview" && File.ReadAllText(Path.Combine(migrated,"state.sav"))=="different-root-slot");
    p=saves.PreviewRestore("fixture",backup.Backup.Id);
    Check("A01 actual rename restore correct and preserves sibling",saves.RestoreBackup("fixture",backup.Backup.Id,p.Preview!.Token,_=>true).Ok &&
        File.ReadAllText(Path.Combine(migrated,@"slot\state.sav"))=="original-nested" && File.ReadAllText(Path.Combine(migrated,"state.sav"))=="different-root-slot" && File.Exists(backup.Backup.ZipPath));
    SaveGameService.ResolveEntryPrefixAdjustment(@"C:\Users\OldFixture\AppData\Local\Game",@"D:\Users\NewFixture\AppData\Local\Game\slot",new[]{"slot/a.sav"},out var strip,out var prepend);
    Check("A01 proven cross-user parent child legacy",strip=="slot/" && prepend==null);
    SaveGameService.ResolveEntryPrefixAdjustment(@"C:\Users\OldFixture\AppData\Local\Game\slot",@"D:\Users\NewFixture\AppData\Local\Game",new[]{"slot/a.sav"},out strip,out prepend);
    Check("A01 proven child parent preserves legitimate nested slot",strip==null && prepend=="slot/");
    SaveGameService.ResolveEntryPrefixAdjustment("",migrated,new[]{"slot/a.sav"},out strip,out prepend);
    Check("A01 unknown root never silently flatten",strip==null && prepend==null);
    Check("A01 partial source root cannot map to narrower destination",Throws<IOException>(()=>SaveGameService.ResolveEntryPrefixAdjustment(old,Path.Combine(old,"slot"),new[]{"slot/a.sav","other.sav"},out _,out _)));
    var raw=Path.Combine(root,"ordinary.zip");
    using(var zip=ZipFile.Open(raw,ZipArchiveMode.Create)) { using var w=new StreamWriter(zip.CreateEntry("slot/raw.sav").Open()); w.Write("fixture"); }
    Check("A01 raw candidate visible",saves.GetRawWrapperCandidate(raw,"fixture")==migrated);
    var imported=saves.ImportBundle(raw,"fixture");
    Check("A01 raw default preserves structure",imported.Ok);
    var rows=saves.ListBackups("fixture");
    var rawRec=rows.First(x=>x.Label=="导入普通压缩包");
    var rp=saves.PreviewRestore("fixture",rawRec.Id);
    Check("A01 raw default nested preview",rp.Ok && rp.Preview!.SampleFiles!.Single()==@"slot\raw.sav");
    imported=saves.ImportBundle(raw,"fixture",migrated);
    Check("A01 raw explicit wrapper consent preserves old import option",imported.Ok && saves.ListBackups("fixture").Where(x=>x.Label=="导入普通压缩包").Any(x=>saves.PreviewRestore("fixture",x.Id).Preview?.SampleFiles?.Contains("raw.sav")==true));
    Check("A01 stale wrapper consent blocked",!saves.ImportBundle(raw,"fixture",old).Ok);
    string beforeLib=saves.BackupRoot;
    Check("A03 rejects child backup root under save",!saves.SetBackupRoot(Path.Combine(migrated,"backups")).Ok && !Directory.Exists(Path.Combine(migrated,"backups")) && saves.BackupRoot==beforeLib);
    Check("A03 rejects parent backup root",!saves.SetBackupRoot(Path.GetDirectoryName(migrated)).Ok && saves.BackupRoot==beforeLib);
    Check("A03 rejects setting save under lib",!saves.SetTarget("bad","Bad",new[]{Path.Combine(beforeLib,"bad")},true,false,false,false).Ok);
    Check("A03 ordinary backup still succeeds",saves.CreateBackup("fixture","manual","after rejection",false).Ok);
    var cfg = new SettingsStore(Dir("settings"));
    var settings=new AppSettings();
    foreach(int pct in new[]{40,45,50,80,100,15,110})
    {
        settings.BatteryChargeLimitPercent=pct; cfg.Save(settings);
        Check($"A02 persisted threshold {pct}",cfg.Load().BatteryChargeLimitPercent==Math.Clamp(pct,40,100));
    }
    string fakePage="https://example.invalid/";
    var absent=WorkBuddyUpdateClient.ParseUpdatePage("<h1>Maintenance</h1>",fakePage,"0.69","1228-2002");
    Check("A08 maintenance not latest",Throws<InvalidDataException>(()=>WorkBuddyUpdateClient.RequireRecognizedUpdatePage(absent,"1228-2002")));
    var valid=WorkBuddyUpdateClient.ParseUpdatePage("<a href='MaxTool-0.69-Setup-1228-2002.exe'>下载</a>",fakePage,"0.69","1228-2002");
    WorkBuddyUpdateClient.RequireRecognizedUpdatePage(valid,"1228-2002");
    Check("A08 known same build latest",!valid.HasUpdate);
    var newer=WorkBuddyUpdateClient.ParseUpdatePage("<a href='MaxTool-0.69-Setup-1228-2003.exe'>下载</a>",fakePage,"0.69","1228-2002");
    WorkBuddyUpdateClient.RequireRecognizedUpdatePage(newer,"1228-2002");
    Check("A08 same version newer build",newer.HasUpdate);
    var next=new AppUpdateInfo {CurrentVersion="0.69",LatestVersion="0.70"};
    Check("A08 newer version missing download is indeterminate",Throws<InvalidDataException>(()=>WorkBuddyUpdateClient.RequireRecognizedUpdatePage(next,"1228-2002")));
    using var stall=new StallStream();
    Check("A07 stalled stream finite",await ThrowsAsync<TimeoutException>(()=>WorkBuddyUpdateClient.ReadWithStallTimeoutAsync(stall,new byte[4],TimeSpan.FromMilliseconds(30),default)));
    using var cts=new CancellationTokenSource(30);
    Check("A07 cancellation propagates",await ThrowsAsync<OperationCanceledException>(()=>WorkBuddyUpdateClient.ReadWithStallTimeoutAsync(stall,new byte[4],TimeSpan.FromSeconds(5),cts.Token)));
    var cancellationGate = new UpdateDownloadCancellation();
    using var ownedA = new CancellationTokenSource();
    cancellationGate.Begin(1,ownedA);
    Check("A07 stale cancel denied",!cancellationGate.TryCancel(9) && !ownedA.IsCancellationRequested);
    Check("A07 current cancel stops only its download",cancellationGate.TryCancel(1) && ownedA.IsCancellationRequested);
    Check("A07 cancellation winning blocks installer handoff",Throws<OperationCanceledException>(()=>cancellationGate.SealForInstaller(1,ownedA)));
    cancellationGate.End(ownedA);
    using var ownedB = new CancellationTokenSource();
    cancellationGate.Begin(2,ownedB);
    cancellationGate.End(ownedA);
    cancellationGate.SealForInstaller(2,ownedB);
    Check("A07 installer handoff disarms late cancel",!cancellationGate.TryCancel(2) && !ownedB.IsCancellationRequested);
    cancellationGate.End(ownedB);
    var payload=new MemoryStream(new byte[]{1,2,3});
    Check("A07 read progress works",await WorkBuddyUpdateClient.ReadWithStallTimeoutAsync(payload,new byte[4],TimeSpan.FromSeconds(1),default)==3);
    string synthetic=JsonSerializer.Serialize(new { file=@"C:\Users\Demo Learner\folder\fake", password="fake\"suffix-marker", nested=new[] {new { apiToken="no-token-remain" }} });
    string sanitized=DiagnosticBundle.Sanitize(synthetic);
    using var doc=JsonDocument.Parse(sanitized);
    Check("A09 JSON escapes and nested sensitive field",!sanitized.Contains("suffix-marker") && !sanitized.Contains("no-token-remain") && doc.RootElement.GetProperty("password").GetString()=="***");
    Check("A09 decoded spaces in user path",!doc.RootElement.GetProperty("file").GetString()!.Contains("Learner") && doc.RootElement.GetProperty("file").GetString()!.Contains("folder"));
    Check("A09 mixed text escaped password",!DiagnosticBundle.Sanitize("event {\"password\":\"fake\\\"suffix-marker\"}").Contains("suffix-marker"));
    var method=typeof(ComponentManager).GetMethod("TrustedDigest",BindingFlags.Static|BindingFlags.NonPublic)!;
    string url="https://github.com/optiscaler/OptiPatcher/releases/download/rolling/OptiPatcher.asi";
    Check("A12 missing rolling digest rejected",Throws<InvalidDataException>(()=>method.Invoke(null,new object[]{new ComponentReleaseAsset{DownloadUrl=url,SizeBytes=100}})));
    var digest=new string('a',64);
    Check("A12 official trusted digest permits safe download path",(string?)method.Invoke(null,new object[]{new ComponentReleaseAsset{DownloadUrl=url,Digest="sha256:"+digest}})==digest);
    Check("A12 absent size and digest on HTML fallback rejected",Throws<InvalidDataException>(()=>method.Invoke(null,new object[]{new ComponentReleaseAsset{DownloadUrl="https://github.com/optiscaler/OptiScaler/releases/download/vfixture/x.7z"}})));
    Check("A12 unrelated origin rejected despite digest",Throws<InvalidDataException>(()=>method.Invoke(null,new object[]{new ComponentReleaseAsset{DownloadUrl="https://example.invalid/x.7z",Digest="sha256:"+digest}})));
    string fixedUrl="https://github.com/optiscaler/OptiScaler/releases/download/v0.9.5/Optiscaler_0.9.5-final.20261116.7z";
    Check("A12 pinned source mirror verified fallback",((string?)method.Invoke(null,new object[]{new ComponentReleaseAsset{DownloadUrl=fixedUrl}}))?.Length==64);
    using var noNetwork = new NoNetworkHandler();
    var components = new ComponentManager(Dir("component-fixture"),noNetwork);
    components.GetComponent(ComponentSlot.OptiPatcher).LatestAsset = new ComponentReleaseAsset { DownloadUrl=url,Name="OptiPatcher.asi",SizeBytes=100 };
    Check("A12 public install refusal before any mirror download",await ThrowsAsync<InvalidDataException>(()=>components.InstallOrUpdateAsync(ComponentSlot.OptiPatcher,null,"https://example.invalid/",CancellationToken.None)) && noNetwork.Calls==0);
    var read=typeof(LocalAiApiService).GetMethod("ReadWithDeadlineAsync",BindingFlags.NonPublic|BindingFlags.Static)!;
    var pending=(Task)read.Invoke(null,new object[]{new StallStream(),TimeSpan.FromMilliseconds(30),CancellationToken.None})!;
    Check("A11 idle request deadline without listener",await ThrowsAsync<OperationCanceledException>(()=>pending));
    var complete=(Task)read.Invoke(null,new object[]{new MemoryStream(Encoding.ASCII.GetBytes("POST /mcp HTTP/1.1\r\nContent-Length: 2\r\n\r\n{}")),TimeSpan.FromSeconds(1),CancellationToken.None})!;
    await complete;
    Check("A11 valid complete request accepted",complete.GetType().GetProperty("Result")!.GetValue(complete)!=null);
    var incomplete=(Task)read.Invoke(null,new object[]{new MemoryStream(Encoding.ASCII.GetBytes("POST /mcp HTTP/1.1\r\nContent-Length: 3\r\n\r\n{}")),TimeSpan.FromSeconds(1),CancellationToken.None})!;
    await incomplete;
    Check("A11 incomplete body never dispatched",incomplete.GetType().GetProperty("Result")!.GetValue(incomplete)==null);
    using var local=new LocalAiApiService((_,_)=>Task.FromResult(new AiApiCallResult(true,new{})),()=>"fixture",_=>{});
    var budget=(SemaphoreSlim)typeof(LocalAiApiService).GetField("_connectionBudget",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(local)!;
    int acquired=0;while(budget.Wait(0)) acquired++;
    Check("A11 capacity bounded without sockets",acquired==16 && !budget.Wait(0));
    budget.Release(acquired);Check("A11 slots reusable",budget.CurrentCount==16);
    var watchSaves=new SaveGameService(Dir("watchapp"));
    string watchPath=Dir("watch-game");
    watchSaves.SetTarget("watch","Watch",new[]{watchPath},true,false,false,true);
    watchSaves.SetAutoSettings(false,0,false,30,true,60);
    int attempts=0;
    DateTimeOffset time=DateTimeOffset.Now;
    using var watcher=new SaveAutoBackupService(watchSaves,path=> { if (++attempts==1)throw new IOException("fixture");return new FileSystemWatcher(path); });
    watcher.Tick(time);
    Check("E08 initial failure counted and bounded", attempts==1);
    watcher.Tick(time.AddSeconds(5));Check("E08 retry interval avoids storm",attempts==1);
    watcher.Tick(time.AddSeconds(31));Check("E08 same desired directory recovered",attempts==2 && JsonSerializer.Serialize(watcher.GetStatus()).Contains("\"watcherCount\":1"));
    var watchDict=(Dictionary<string,FileSystemWatcher>)typeof(SaveAutoBackupService).GetField("_watchers",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(watcher)!;
    typeof(SaveAutoBackupService).GetMethod("MarkWatcherFault",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(watcher,new object[]{watchPath,watchDict[watchPath]});
    watcher.Tick(time.AddSeconds(32));watcher.Tick(time.AddSeconds(35));
    Check("E08 synthetic overflow retries later",attempts==2 && watchDict.Count==0);
    watcher.Tick(time.AddSeconds(63));Check("E08 overflow watcher rebuilt",attempts==3 && watchDict.Count==1 && JsonSerializer.Serialize(watcher.GetStatus()).Contains("pendingWatch"));
}
catch(Exception ex) { failed++; Console.WriteLine("EXCEPTION "+ex); }
Console.WriteLine($"G2 result {count-failed}/{count}, failed={failed}; fixture root={root}");
return failed==0?0:1;
class StallStream : MemoryStream
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken cancellationToken=default)
    { await Task.Delay(Timeout.Infinite,cancellationToken); return 0; }
}

class NoNetworkHandler:HttpMessageHandler
{
    public int Calls;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
    { Calls++; throw new InvalidOperationException("fixture forbids network"); }
}
