using MaxTool.Core.Services;
using MaxTool.App.Native;
using System.Reflection;
using System.Reflection.Emit;

static class Program
{
    private static int _passed,_nativeSetCalls;
    private static void Check(string name,bool pass)
    {
        if(!pass)throw new InvalidOperationException("FAIL "+name);
        Console.WriteLine("PASS "+name);_passed++;
    }
    public static async Task Main()
    {
        var directTicket=BoundedPipeLine.PrepareRequest("{\"op\":\"set_fan\"}",2200,1000);
        using(var ticket=System.Text.Json.JsonDocument.Parse(directTicket.Line))
            Check("B04 direct pipe gets same caller deadline",ticket.RootElement.GetProperty("requestDeadlineTick").GetInt64()==3200 && directTicket.RemainingMs==2200);
        var earlierTicket=BoundedPipeLine.PrepareRequest("{\"op\":\"set_fan\",\"requestDeadlineTick\":1500}",2200,1000);
        using(var ticket=System.Text.Json.JsonDocument.Parse(earlierTicket.Line))
            Check("B04 previous earlier deadline preserved",ticket.RootElement.GetProperty("requestDeadlineTick").GetInt64()==1500 && earlierTicket.RemainingMs==500);
        var laterTicket=BoundedPipeLine.PrepareRequest("{\"op\":\"status\",\"requestDeadlineTick\":9999}",320,1000);
        using(var ticket=System.Text.Json.JsonDocument.Parse(laterTicket.Line))
            Check("B04 later deadline cannot extend caller budget",ticket.RootElement.GetProperty("requestDeadlineTick").GetInt64()==1320 && laterTicket.RemainingMs==320);
        bool expired=false;try{BoundedPipeLine.PrepareRequest("{\"requestDeadlineTick\":1000}",320,1000);}catch(TimeoutException){expired=true;}
        Check("B04 expired request rejected before pipe",expired);
        var unknown=AmdSmuFamilyRouter.ResolveProfile(AmdSmuFamilyRouter.ParseCodeName(999));
        Check("C01 unknown no write",unknown.CodeName==AmdCpuCodeName.Unknown && unknown.Family==AmdSmuFamily.Unknown && unknown.CmdStapmLimit==0 && !AmdSmuFamilyRouter.ResolveCoSpec(unknown.CodeName).SupportsCo);
        var halo=AmdSmuFamilyRouter.ResolveProfile(AmdCpuCodeName.StrixHalo);
        Check("C01 known retained",halo.CodeName==AmdCpuCodeName.StrixHalo && halo.CmdStapmLimit!=0 && AmdSmuFamilyRouter.ResolveCoSpec(halo.CodeName).SupportsCo);
        // Separate absence proof from an unknown GPU or an external GPU.
        Check("C02 combined hotspot",AsusFanThermalSampler.Combine(65,true,100,1000,1100)==(100,true));
        Check("C02 hotter CPU",AsusFanThermalSampler.Combine(105,true,55,1000,1100)==(105,true));
        Check("C02 no internal CPU path",AsusFanThermalSampler.Combine(65,true,null,1000,1100)==(65,false));
        Check("C02 unknown/stale/future samples",AsusFanThermalSampler.Combine(65,false,100,1000,1100)==(0,true) &&
            AsusFanThermalSampler.Combine(65,true,100,1000,5000)==(0,true) && AsusFanThermalSampler.Combine(65,true,100,1200,1100)==(0,true));
        Check("C02 invalid sensors",AsusFanThermalSampler.Combine(65,true,151,1000,1100)==(0,true) &&
            AsusFanThermalSampler.Combine(0,true,100,1000,1100)==(0,true));
        Check("C02 only confirmed onboard NVIDIA",OemHardwareSafety.IsInternalDisplay(1) && !OemHardwareSafety.IsInternalDisplay(2) &&
            !OemHardwareSafety.HasKnownRemovalPolicy(null) && !OemHardwareSafety.OtherDisplayScopeSafe(1,false) &&
            OemHardwareSafety.OtherDisplayScopeSafe(1,true) && OemHardwareSafety.OtherDisplayScopeSafe(3,false));
        var now=DateTime.UtcNow;
        foreach(string mode in new[]{"manual","curve"})
        {
            var ctrl=new FanSleepResumeController();
            ctrl.RecordClientSetFan(mode,65,now);
            var good=ctrl.EvaluateWatchdogTick(now.AddSeconds(1),100,true);
            var protection=new FanThermalProtectionController().Evaluate(now,good.EffectiveTempC,45);
            Check("C02 final "+mode+" hotspot protection",good.EffectiveTempC==100 && protection.ProtectionActive && protection.TargetPct==100 && protection.BypassSmoothing);
            Check("C02 missing "+mode+" releases immediately despite cached value",ctrl.EvaluateWatchdogTick(now.AddSeconds(1),0,true).Action==FanWatchdogActionKind.TemporaryThermalFallbackToAuto);
        }
        using(var entered=new ManualResetEventSlim(false))
        using(var release=new ManualResetEventSlim(false))
        {
            int captures=0;
            var sampler=new AsusFanThermalSampler(()=>{Interlocked.Increment(ref captures);entered.Set();release.Wait(3000);return(true,100);});
            Check("C02 pending is unknown",sampler.Read(65)==(0,true));
            Check("C02 fake capture started",entered.Wait(2000));
            for(int i=0;i<30;i++)sampler.Read(65);
            Check("C02 one capture in flight",captures==1);
            sampler.Invalidate();release.Set();
            await Task.Delay(80);
            Check("C02 stale old epoch cannot publish",sampler.Read(65)==(0,true));
            sampler.Invalidate();
        }
        Check("C03 AYANEO unknown readonly",HandheldBrandCatalog.Match("AYANEO","NOT-A-KNOWN-MODEL","UNKNOWN") is {HasVerifiedFanWrite:false});
        Check("C03 AOKZOE unknown readonly",HandheldBrandCatalog.Match("AOKZOE","NOT-A-KNOWN-MODEL","UNKNOWN") is {HasVerifiedFanWrite:false});
        Check("C03 known AYANEO and A1 retained",HandheldBrandCatalog.Match("AYANEO","AYANEO 2","") is {HasVerifiedFanWrite:true} && HandheldBrandCatalog.Match("AOKZOE","A1 PRO","") is {HasVerifiedFanWrite:true});
        Check("C04 ASUS TUF desktop excluded",HandheldBrandCatalog.Match("ASUSTeK","System Product Name","TUF GAMING B850M-PLUS WIFI")==null);
        Check("C04 ASUS Ally retained",HandheldBrandCatalog.Match("ASUSTeK","RC71L","RC71L") is {HasVerifiedFanWrite:true});
        var regs=new Dictionary<ushort,byte>{{1,1},{2,1},{3,80},{4,30}};
        (bool,byte) Read(ushort reg)=>regs.TryGetValue(reg,out byte v)?(true,v):(false,(byte)0);
        bool Fans()=>OemHardwareSafety.VerifyFanChannels(1,2,3,4,1,80,Read);
        Check("C05 second channel mismatch rejected",!Fans());
        regs[4]=80;Check("C05 both channel confirmed",Fans());
        regs[2]=0;Check("C05 second enable rejected",!Fans());
        regs.Remove(2);Check("C05 read error rejected",!Fans());
        Check("C05 one channel supported",OemHardwareSafety.VerifyFanChannels(1,0,3,0,1,80,Read));
        Check("C06 WMI no instance",!OemHardwareSafety.LenovoAcknowledged(false,false,null));
        Check("C06 WMI provider rejects",!OemHardwareSafety.LenovoAcknowledged(true,true,5));
        Check("C06 WMI missing return versus explicit null",OemHardwareSafety.LenovoAcknowledged(true,false,null) && !OemHardwareSafety.LenovoAcknowledged(true,true,null));
        Check("C06 WMI accepts 0",OemHardwareSafety.LenovoAcknowledged(true,true,0));
        Check("C07 ATK empty/short/zero/other rejected",!OemHardwareSafety.AsusDevsAcknowledged(null) &&
            !OemHardwareSafety.AsusDevsAcknowledged(new byte[2]) && !OemHardwareSafety.AsusDevsAcknowledged(new byte[4]) &&
            !OemHardwareSafety.AsusDevsAcknowledged(BitConverter.GetBytes(2)));
        Check("C07 ATK explicit accepted 1",OemHardwareSafety.AsusDevsAcknowledged(BitConverter.GetBytes(1)));
        Check("C07 actual mode readback",OemHardwareSafety.AsusModeReadback(0x10001,0x10000,1) &&
            !OemHardwareSafety.AsusModeReadback(0x10000,0x10000,1) && !OemHardwareSafety.AsusModeReadback(1,0x10000,1));
        Check("C08 only integrated Intel GPU",IntelGpuClockService.EligibleDevice(0x8086,1,1) &&
            !IntelGpuClockService.EligibleDevice(0x8086,1,0) && !IntelGpuClockService.EligibleDevice(0x1002,1,1) &&
            !IntelGpuClockService.EligibleDevice(0x8086,2,1) && !IntelGpuClockService.EligibleDevice(0x8086,1,3));
        Check("C08 only controllable core domain",IntelGpuClockService.EligibleDomain(0,0,1,300,2400) &&
            !IntelGpuClockService.EligibleDomain(1,0,1,300,2400) && !IntelGpuClockService.EligibleDomain(0,0,0,300,2400) &&
            !IntelGpuClockService.EligibleDomain(0,1,1,300,2400) && !IntelGpuClockService.EligibleDomain(0,0,1,double.NaN,2400));
        // Inject fake callback into the actual service instance. No driver loading,
        // even old code would have only called this managed delegate.
        var intel=new IntelGpuClockService();
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        void Set(string n,object v)=>typeof(IntelGpuClockService).GetField(n,flags)!.SetValue(intel,v);
        Set("_available",true);Set("_initAttempted",true);Set("_gpuFreqDomain",(nint)7);
        var field=typeof(IntelGpuClockService).GetField("_setRange",flags)!;
        var invoke=field.FieldType.GetMethod("Invoke")!;
        var dm=new DynamicMethod("fakeRangeWriter",typeof(uint),invoke.GetParameters().Select(p=>p.ParameterType).ToArray(),typeof(Program),true);
        var il=dm.GetILGenerator();
        var counter=typeof(Program).GetField("_nativeSetCalls",BindingFlags.Static|BindingFlags.NonPublic)!;
        il.Emit(OpCodes.Ldsfld,counter);il.Emit(OpCodes.Ldc_I4_1);il.Emit(OpCodes.Add);il.Emit(OpCodes.Stsfld,counter);
        il.Emit(OpCodes.Ldc_I4_0);il.Emit(OpCodes.Ret);
        field.SetValue(intel,dm.CreateDelegate(field.FieldType));
        intel.Dispose();Check("C09 readonly Dispose performs zero fake writes",_nativeSetCalls==0);
        Check("C10 failed probe retries after bounded delay",!OemHardwareSafety.ShouldReprobeAsus(false,false,true,1000,0)&&OemHardwareSafety.ShouldReprobeAsus(false,false,true,11000,0));
        Check("C10 healthy or disposed skips reprobe",!OemHardwareSafety.ShouldReprobeAsus(false,true,true,11000,0)&&!OemHardwareSafety.ShouldReprobeAsus(true,false,false,0,0));
        Check("C11 OEM ack is not measurement",OemHardwareSafety.ActualDuty(true,80)==null);
        Check("C11 true zero remains valid",OemHardwareSafety.ActualDuty(false,0)==0);
        var state=1;int actionCalls=0,waitCalls=0;
        Check("C12 request failure not success",!OemHardwareSafety.ReachTemporaryServiceState(()=>state,0,()=>{actionCalls++;throw new InvalidOperationException();},()=>waitCalls++));
        Check("C12 unconfirmed final read rejected",!OemHardwareSafety.ReachTemporaryServiceState(()=>state,0,()=>actionCalls++,()=>waitCalls++));
        Check("C12 confirms successful stop",OemHardwareSafety.ReachTemporaryServiceState(()=>state,0,()=>actionCalls++,()=>{waitCalls++;state=0;}));
        int before=actionCalls;
        Check("C12 same desired no write",OemHardwareSafety.ReachTemporaryServiceState(()=>state,0,()=>actionCalls++,()=>waitCalls++)&&before==actionCalls);
        Check("C13 missing independent readback not reset",!OemHardwareSafety.ResetVerified(true,false)&&OemHardwareSafety.ResetVerified(true,true)&&!OemHardwareSafety.ResetVerified(false,true));
        // This ledger is our own per-run temp fixture, never the user path.
        string ledger=Path.Combine(Path.GetTempPath(),"MaxTool-HardwareAudit069-"+Guid.NewGuid().ToString("N")+".json");
        try
        {
            var guard=new UndervoltSafetyGuard(ledger);
            guard.MarkResetUnverified("fixture","accepted, no readback");
            var startup=guard.EvaluateOnStartup("fixture","boot");
            Check("C13 ambiguous reset retains evidence and blocks auto",startup.Record.State=="reset_unverified" && !startup.CanAutoApply);
            guard.BeginPendingWrite("fixture","boot","apply",1);
            guard.MarkFailed("fixture","partial");
            Check("C14 failed write remains blocked",!guard.EvaluateOnStartup("fixture","boot").CanAutoApply && guard.Load().State=="write_failed");
        }
        finally {if(File.Exists(ledger))File.Delete(ledger);}
        var domains=new (int,int,string)[]{(0,-60,"core"),(2,-70,"cache"),(1,-80,"gpu")};
        var fake=new Dictionary<int,int>{{0,-5},{1,-10},{2,-15}};
        var writes=new List<(int,int)>();
        int? ReadOffset(int d)=>fake.ContainsKey(d)?fake[d]:null;
        bool WriteOffset(int d,int offset){writes.Add((d,offset));if(d==2)return false;fake[d]=offset;return true;}
        var partial=VerifiedUndervoltTransaction.Apply(domains,ReadOffset,WriteOffset);
        Check("C14 failed cache restores previously owned core",!partial.Ok && fake[0]==-5 && fake[2]==-15 && writes.SequenceEqual(new[]{(0,-60),(2,-70),(0,-5)}));
        writes.Clear();fake.Remove(2);
        Check("C14 unknown original does zero writes",!VerifiedUndervoltTransaction.Apply(domains,ReadOffset,WriteOffset).Ok && writes.Count==0);
        fake[2]=-15;writes.Clear();int? ReadDrift(int d)=>d==0 && writes.Count>=2 ? -30 : ReadOffset(d);
        partial=VerifiedUndervoltTransaction.Apply(domains,ReadDrift,WriteOffset);
        Check("C14 external drift not overwritten",!partial.Ok && writes.Count==2 && partial.Message.Contains("可能未恢复"));
        fake[0]=-5;writes.Clear();int? ReadLost(int d)=>d==0 && writes.Count>=2 ? null : ReadOffset(d);
        partial=VerifiedUndervoltTransaction.Apply(domains,ReadLost,WriteOffset);
        Check("C14 lost readback no blind rollback",!partial.Ok && writes.Count==2 && partial.Message.Contains("可能未恢复"));
        fake[0]=-5;writes.Clear();
        Check("C14 verified all",VerifiedUndervoltTransaction.Apply(domains,ReadOffset,(d,v)=>{fake[d]=v;writes.Add((d,v));return true;}).Ok && writes.Count==3);
        G1Round2Checks.Run(Check);
        Console.WriteLine($"TOTAL {_passed} passed; real hardware writes=0, service operations=0");
    }
}
