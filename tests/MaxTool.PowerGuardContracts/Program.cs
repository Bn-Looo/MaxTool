using MaxTool.Core.Services;
using MaxTool.Core.Scheduling;
using System.Text.Json;

// CPU-only fixtures. The delegates and backend are synthetic; do not use any Windows power or hardware API.
int failures = 0, checks = 0;
void Check(bool pass, string description) { checks++; if (!pass) throw new Exception(description); }
void Run(string title, Action action) { try { action(); Console.WriteLine("PASS " + title); } catch (Exception ex) { failures++; Console.WriteLine("FAIL " + title + ": " + ex.Message); } }

Run("BE10 same APU epoch permits; unknown, old, changed, replaced service and stale after bounce refuse", () => {
    var guard = new ApuTdpWriteContext();
    var ac = guard.Observe(true);
    Check(guard.Allows(true,true,ac.Token),"known same epoch");
    Check(!guard.Allows(null,true,ac.Token),"unknown blocks");
    Check(!guard.Allows(true,true,ac.Token),"known recovery is new epoch");
    var ac2 = guard.Observe(true);
    Check(!guard.Allows(false,true,ac2.Token),"AC to DC blocks");
    var dc = guard.Observe(false);
    Check(guard.Allows(false,false,dc.Token),"real battery request not blocked");
    Check(!guard.Allows(true,false,dc.Token),"DC to AC blocks");
    Check(!guard.Allows(true,true,ac2.Token),"AC/DC/AC old receipt fails");
    var now = guard.Observe(true);
    guard.Invalidate();
    Check(!guard.Allows(true,true,now.Token),"device reset/suspend invalidates");
    Check(!new ApuTdpWriteContext().Allows(true,true,guard.Observe(true).Token),"other service instance rejects");
    Check(!guard.Allows(true,null,guard.Observe(true).Token) && !guard.Allows(true,true,null),"missing binding rejected");
});
Run("BE10 actual wire parser refuses legacy and malformed expected context", () => {
    var guard=new ApuTdpWriteContext(); var current=guard.Observe(false);
    foreach(string body in new[]{"{}", "{\"expectedOnAc\":null,\"expectedPowerContext\":\"x\"}", "{\"expectedOnAc\":1,\"expectedPowerContext\":\"x\"}", "{\"expectedOnAc\":false}", "{\"expectedOnAc\":false,\"expectedPowerContext\":\"bad\"}"}) {
        using var doc=JsonDocument.Parse(body);
        Check(!ApuTdpWriteContext.TryReadExpected(doc.RootElement,out _,out _),"legacy or malformed context rejected");
    }
    using var good=JsonDocument.Parse(JsonSerializer.Serialize(new {expectedOnAc=false,expectedPowerContext=current.Token}));
    Check(ApuTdpWriteContext.TryReadExpected(good.RootElement,out var expected,out var token)&&guard.Allows(false,expected,token),"actual wire parser permits same DC binding");
});
Run("BE10 check every simulated stage, no further writes or stale fallback", () => {
    var guard = new ApuTdpWriteContext();
    var start = guard.Observe(true); bool? live = true; List<string> writes = new();
    foreach (var name in new[]{"sustained","fast","slow","fallback"}) {
        if (!guard.Allows(live,true,start.Token)) break;
        writes.Add(name);
        if (name == "sustained") live = false;
    }
    Check(writes.SequenceEqual(new[]{"sustained"}),"only first committed before actual edge");
    Check(!guard.Allows(live,true,start.Token),"partial transaction cannot claim success");
});
Run("BE09 same selected AC/DC slot skips writes and activation; one changed slot only", () => {
    var service = new CoreParkingService(); var scheme = Guid.NewGuid();
    var topo = new CoreParkingTopologyDto { TopologyValid=true, TotalPhysicalCores=8, TotalLogicalProcessors=16, IsHybrid=false, PCoreCount=8 };
    var values = new Dictionary<(bool,Guid), uint>();
    foreach(bool dc in new[]{false,true}) { values[(dc,CoreParkingService.CpMaxCoresGuid)]=50; values[(dc,CoreParkingService.CpMinCoresGuid)]=50; }
    int writes=0, activates=0;
    bool Read(Guid _,Guid key,bool dc,out uint val) => values.TryGetValue((dc,key),out val);
    bool Write(Guid _,Guid key,bool dc,uint val) {writes++; values[(dc,key)]=val; return true;}
    bool Activate(Guid _) {activates++;return true;}
    var noOp=service.ApplySchemeValuesCore(scheme,false,topo,100,50,Read,Write,Activate);
    Check(noOp.Ok&&writes==0&&activates==0,"equal AC zero write");
    values[(true,CoreParkingService.CpMinCoresGuid)]=25;
    var changed=service.ApplySchemeValuesCore(scheme,true,topo,100,50,Read,Write,Activate);
    Check(changed.Ok&&writes==1&&activates==1,"single changed DC slot");
    Check(values[(false,CoreParkingService.CpMinCoresGuid)]==50,"other AC unchanged");
    var duplicate=service.ApplySchemeValuesCore(scheme,true,topo,100,50,Read,Write,Activate);
    Check(duplicate.Ok&&writes==1&&activates==1,"repeat zero write");
});
Run("BE09 concurrent equal requests serialized, not both repeatedly written", () => {
    var service=new CoreParkingService(); var scheme=Guid.NewGuid();
    var t=new CoreParkingTopologyDto{TopologyValid=true,TotalPhysicalCores=8};
    var values=new Dictionary<Guid,uint>{{CoreParkingService.CpMaxCoresGuid,100},{CoreParkingService.CpMinCoresGuid,100}};
    int writes=0,activations=0;
    bool Read(Guid a,Guid key,bool dc,out uint value)=>values.TryGetValue(key,out value);
    bool Write(Guid a,Guid key,bool dc,uint value){Thread.Sleep(5);writes++;values[key]=value;return true;}
    var result=new bool[2];
    Parallel.For(0,2,i=>result[i]=service.ApplySchemeValuesCore(scheme,false,t,100,50,Read,Write,_=>{activations++;return true;}).Ok);
    Check(result.All(x=>x)&&writes==2&&activations==1,"one transaction then identical zero-write confirmation");
});
Run("BE09 unknown selected slot refuses without write or activation", () => {
    var t=new CoreParkingTopologyDto {TopologyValid=true,TotalPhysicalCores=8}; int writes=0,activates=0;
    bool Read(Guid _,Guid k,bool dc,out uint val){val=0;return false;}
    var x=new CoreParkingService().ApplySchemeValuesCore(Guid.NewGuid(),true,t,100,50,Read,(a,b,c,d)=>{writes++;return true;},_=>{activates++;return true;});
    Check(!x.Ok&&writes==0&&activates==0,"missing original safe");
});
Run("BE11 equal both slots zero writes/activations; changes and rollback differential", () => {
    var dir=Directory.CreateTempSubdirectory("MaxTool-BE11-CPU-"); var fake=new FakeScheme();
    var path=Path.Combine(dir.FullName,"journal.json"); using var opt=new PowerPeripheralOptimizer(fake,path);
    fake.ForCurrent(5,5,3000,3000);
    Check(opt.SetCpuFrequencyOptimization(3000,3000),"same intentional AC/DC mode");
    Check(fake.Writes==0&&fake.Activations==0,"no redundant base plan rewrite");
    Check(opt.SetCpuFrequencyOptimization(3000,2800),"change requested existing split backend API");
    Check(fake.Writes==3&&fake.Activations==1,"only 3 changed frequency properties");
    Check(opt.SetCpuFrequencyOptimization(3000,2800)&&fake.Writes==3&&fake.Activations==1,"second call no extra hardware writes");
    Check(opt.SetCpuFrequencyOptimization(0,0)&&fake.Writes==6&&fake.Activations==2,"restore original values only");
    Check(!File.Exists(path),"completed rollback cleans synthetic journal");
});
Run("BE11 activation failure remains durable debt; retry activates even when values now equal", () => {
    var dir=Directory.CreateTempSubdirectory("MaxTool-BE11-CPU-"); var fake=new FakeScheme(); var path=Path.Combine(dir.FullName,"journal.json");
    fake.ForCurrent(5,5,3000,3000); fake.FailActivation=true;
    var first=new PowerPeripheralOptimizer(fake,path);
    Check(!first.SetCpuFrequencyOptimization(3100,3100),"activation failure explicit");
    int before=fake.Writes;
    using(var doc=JsonDocument.Parse(File.ReadAllText(path))) Check(doc.RootElement.EnumerateObject().Any(p=>p.Name.Equals("activationPending",StringComparison.OrdinalIgnoreCase)&&p.Value.GetBoolean()),"activation debt persisted");
    fake.FailActivation=false;
    // New instance uses persisted synthetic journal after interrupted activation.
    using var second=new PowerPeripheralOptimizer(fake,path);
    Check(second.SetCpuFrequencyOptimization(3100,3100),"retry across new instance");
    Check(fake.Writes==before && fake.Activations==2,"equal retry only activation");
    using(var doc=JsonDocument.Parse(File.ReadAllText(path))) Check(!doc.RootElement.EnumerateObject().Any(p=>p.Name.Equals("activationPending",StringComparison.OrdinalIgnoreCase)&&p.Value.GetBoolean()),"successful activation clears debt");
});
Console.WriteLine($"CPU-only synthetic BE09–11 checks={checks}, fails={failures}"); return failures==0?0:1;

sealed class FakeScheme : IPowerSchemeBackend {
    public Guid Scheme {get;}=Guid.NewGuid(); public Guid Overlay=Guid.Empty; public int Writes,Activations; public bool FailActivation;
    readonly Dictionary<Guid,(uint A,uint D)> values=new();
    public void ForCurrent(uint amin,uint dmin,uint ac,uint dc) {
        values[PowerPeripheralOptimizer.MinimumProcessorThrottleSetting]=(amin,dmin);
        foreach(var key in new[]{PowerPeripheralOptimizer.MaxFrequencySetting0,PowerPeripheralOptimizer.MaxFrequencySetting1,PowerPeripheralOptimizer.MaxFrequencySetting2})values[key]=(ac,dc);
    }
    public Guid GetActiveScheme()=>Scheme;
    public bool TryReadAcDcValues(Guid scheme, Guid sub, Guid key,out uint ac,out uint dc){bool ok=values.TryGetValue(key,out var v);ac=v.A;dc=v.D;return ok;}
    public bool TryWriteAcDcValues(Guid scheme,Guid sub,Guid key,uint ac,uint dc){Writes++;values[key]=(ac,dc);return true;}
    public bool ActivateScheme(Guid scheme){Activations++;return !FailActivation;}
    public bool TryGetOverlayScheme(out Guid overlay){overlay=Overlay;return true;}
    public bool TrySetOverlayScheme(Guid overlay){Overlay=overlay;return true;}
}
