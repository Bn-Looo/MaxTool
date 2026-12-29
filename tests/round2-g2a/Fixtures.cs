using System.Reflection;
using System.Security.Cryptography;
using MaxTool.App.Services;
using MaxTool.SetupLifecycle;

namespace MaxTool.Core.Models
{
    // Test-only DTO: no registry, process, service, hardware or network provider is constructed.
    public sealed class AppSettings { public string AppStoreDownloadDir {get;set;}=""; public List<CustomStoreApp> CustomStoreApps {get;set;}=new(); }
    public sealed class CustomStoreApp { public string Id="",Name="",Cat="",Version="",Size="",Source="",WingetId="",Url="",Desc=""; }
}
internal class G2aFixtures
{
    static int n;
    static void Check(bool ok,string what){if(!ok)throw new Exception("FAIL "+what);Console.WriteLine("PASS "+what);n++;}
    static bool Ok(object o)=>(bool)o.GetType().GetProperty("ok")!.GetValue(o)!;
    static BindingFlags bf=BindingFlags.Instance|BindingFlags.NonPublic;
    static (AppDownloadService,StoreQueueItem) Queue(string id="a",string mode="silent")
    {
        var service=new AppDownloadService(_=>{}); var item=new StoreQueueItem {Id=id,Status="downloading",Mode=mode};
        ((List<StoreQueueItem>)typeof(AppDownloadService).GetField("_queue",bf)!.GetValue(service)!).Add(item);
        typeof(AppDownloadService).GetField("_activeItem",bf)!.SetValue(service,item);
        return(service,item);
    }
    static void WrongTask(AppDownloadService service,StoreQueueItem old)
    {
        var next=new StoreQueueItem {Id=old.Id,Status="downloading"};
        ((List<StoreQueueItem>)typeof(AppDownloadService).GetField("_queue",bf)!.GetValue(service)!).Add(next);
        typeof(AppDownloadService).GetField("_activeItem",bf)!.SetValue(service,next);
        ((HashSet<string>)typeof(AppDownloadService).GetField("_seenRequeued",bf)!.GetValue(service)!).Add(old.Id);
        Check(!Ok(service.Cancel(old.Id,old.TaskId)) && next.Status=="downloading","BX03 stale task cannot cancel replacement");
        Check(!Ok(service.Cancel(old.Id)) && next.Status=="downloading","BX03 legacy delayed cancel refused after requeue");
        Check(Ok(service.Cancel(next.Id,next.TaskId)) && next.Status=="cancelled","BX03 targeted replacement cancellation");
    }
    static async Task Store(string dir)
    {
        string file=Path.Combine(dir,"non-executable-fixture.exe");File.WriteAllText(file,"A benign text fixture. Never launch.");
        string sha=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));int launches=0;
        Func<StoreAppDef,string,bool,Task<int>> fake=(a,p,i)=>{launches++;return Task.FromResult(0);};
        foreach(bool interactive in new[]{false,true})
        {
            var d=new StoreAppDef{Id="a",PackageSha256=sha,InteractiveOnly=interactive};
            var(s,it)=Queue();int before=launches;Check(Ok(s.Cancel("a",it.TaskId)),"BX03 cancel wins "+interactive);
            try{await s.HandleDirectAsync(it,d,file,fake);throw new Exception("expected cancellation");}catch(OperationCanceledException){}
            Check(launches==before && it.Status=="cancelled","BX03 no handoff after cancellation "+interactive);
            var(q,t)=Queue();await q.HandleDirectAsync(t,d,file,(a,p,ui)=>{
                Check(!Ok(q.Cancel("a",t.TaskId)) && t.Status=="installing","BX03 handoff wins "+interactive);
                Check(ui==interactive,"BX04 silent/interactive policy "+interactive);return fake(a,p,ui);});
            Check(t.Status==(interactive?"manual":"done"),"BX04 confirmed digest reaches exactly one authorized handoff "+interactive);
        }
        var(u,unknown)=Queue();int prev=launches;
        await u.HandleDirectAsync(unknown,new StoreAppDef{Id="a"},file,fake);
        Check(unknown.Status=="manual" && !unknown.InstalledByTask && launches==prev,"BX04 missing metadata: only save and request manual check");
        var(m,bad)=Queue();
        try{await m.HandleDirectAsync(bad,new StoreAppDef{Id="a",PackageSha256=new string('0',64)},file,fake);throw new Exception("expected digest rejection");}catch(InvalidDataException){}
        Check(launches==prev,"BX04 mismatching digest rejected without launching");
        var(b,badMeta)=Queue();
        try{await b.HandleDirectAsync(badMeta,new StoreAppDef{Id="a",PackageSha256="bad"},file,fake);throw new Exception("expected malformed digest rejection");}catch(InvalidDataException){}
        Check(launches==prev,"BX04 malformed release metadata rejects without launching");
        var(c,custom)=Queue();await c.HandleDirectAsync(custom,new StoreAppDef{Id="a",PackageSha256=sha,IsCustom=true},file,fake);
        Check(custom.Status=="manual" && launches==prev,"BX04 custom ID cannot inherit a release pin");
        var(v,it2)=Queue();Check(Ok(v.Cancel("a",it2.TaskId)),"BX03 old task cancelled");WrongTask(v,it2);
        var(h,download)=Queue("a","download");await h.HandleDirectAsync(download,new StoreAppDef{Id="a",PackageSha256=sha},file,fake);
        Check(download.Status=="done" && !download.InstalledByTask && launches==prev,"BX04 download-only never invokes installer");
    }
    // The callbacks below are just counters/strings, never production SCM/COM/IFEO adapters.
    static void Uninstall()
    {
        foreach(string fail in new[]{"preflight","close","restoreMgr","tasks","stop","delete","success","foreign","alreadyStopped","recoverFail","postLog"})
        {
            bool owned=fail!="foreign",running=owned&&fail!="alreadyStopped",exists=owned;
            bool orig=running;var calls=new List<string>();var journal=new List<string>();
            void act(string n){calls.Add(n);if(fail==n)throw new Exception("stage unavailable");}
            void run(string bad)
            {
                OwnedUninstallTransaction.Run(()=>act("preflight"),()=>act("close"),()=>act("restoreMgr"),()=>act("tasks"),()=>owned,()=>orig,
                  ()=>{running=false;act("stop");},()=>{act("delete");if(fail=="recoverFail")throw new Exception("delete refused");exists=false;},
                  ()=>{act("compensate");if(fail=="recoverFail")throw new Exception("owner changed");running=orig;},
                  j=>{if(fail=="postLog" && j=="complete")throw new IOException();journal.Add(j);});
            }
            bool failed=false;try{run(fail);}catch(InvalidOperationException){failed=true;}
            if(fail=="success" || fail=="postLog" || fail=="alreadyStopped")
                Check(!failed && !exists && calls.IndexOf("tasks")<calls.IndexOf("delete"),"BE2-15 service deletion last / "+fail);
            else if(fail=="foreign")Check(!failed&&!calls.Contains("stop")&&!calls.Contains("delete"),"BE2-15 foreign service never touched");
            else {
                Check(failed&&exists,"BE2-15 files/service retained on "+fail);
                Check(journal.Any(x=>x.StartsWith("failed:")),"BE2-15 partial outcome recorded on "+fail);
                if(fail=="recoverFail")Check(journal.Last().Contains("unconfirmed"),"BE2-15 recovery failure reported honestly");
                else Check(running==orig,"BE2-15 running state restored on "+fail);
                if(fail is "preflight" or "tasks")Check(!calls.Contains("stop"),"BE2-15 failures before touching service "+fail);
            }
        }
        // Partial failure is retryable: preflight/inspection use real current observations, not old receipt authority.
        bool taskA=true,taskB=true,service=true; int deletes=0;
        for(int pass=0;pass<2;pass++)try{
            int round=pass;
            OwnedUninstallTransaction.Run(()=>{},()=>{},()=>{},()=>{if(taskA)taskA=false;if(round==0)throw new IOException();taskB=false;},()=>service,()=>true,()=>{},()=>{service=false;deletes++;},()=>{},_=>{});
        }catch(InvalidOperationException) when(pass==0){}
        Check(!taskA&&!taskB&&!service&&deletes==1,"BE2-15 retry safely completes previously partial task removal");
    }
    public static async Task Main(string[] args){await Store(args[0]);Uninstall();
        string first=MaxTool.SetupLifecycle.Program.SaveFailureReceipt(args[0],new[]{"done: fake task","failed: simulated SCM"});
        string second=MaxTool.SetupLifecycle.Program.SaveFailureReceipt(args[0],new[]{"failed: simulated retry"});
        Check(first!=second && File.ReadAllLines(first).SequenceEqual(new[]{"done: fake task","failed: simulated SCM"}) &&
              File.ReadAllLines(second).SequenceEqual(new[]{"failed: simulated retry"}),"BE2-15 durable failure receipts preserve steps across retries without overwriting");
        Check(MaxTool.SetupLifecycle.Program.TrySaveFailureReceipt(Path.Combine(args[0],"missing","parent"),new[]{"failed"}).StartsWith("durable receipt failed:"),
              "BE2-15 unavailable receipt path reports unconfirmed persistence without masking uninstall failure");
        Console.WriteLine($"TOTAL {n} passed");}
}
