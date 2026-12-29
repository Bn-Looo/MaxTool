using MaxTool.Core.Process;
using MaxTool.Core.Scheduling;

internal static class G1aRound2
{
    internal static void Run(Action<bool, string> check)
    {
        Parking(check);
        Isolation(check);
        // Execute the same ledger loop as RestoreAll; the only injected boundary is a pure fake receipt.
        var loop = typeof(BackgroundEcoIsolator).GetMethod("RestoreRecordedFields",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var records = new Dictionary<int, IsolatedProcessRecord>();
        for (int i=1;i<=3;i++) records.Add(i,new IsolatedProcessRecord{Pid=i,CreationTime=5000+i});
        Func<IsolatedProcessRecord, IsolatedProcessRecord.RestoreOutcome> mixed =
            r => r.Pid switch {1 => IsolatedProcessRecord.RestoreOutcome.Pending,
                2 => IsolatedProcessRecord.RestoreOutcome.Restored, _ => IsolatedProcessRecord.RestoreOutcome.Released};
        int verified=(int)loop.Invoke(null,new object[]{records,mixed})!;
        check(verified==1 && records.Count==1 && records.ContainsKey(1),
            "STT01 actual restore loop retains denied/Pending only; exited PID does not count as a successful writeback");
        Func<IsolatedProcessRecord,IsolatedProcessRecord.RestoreOutcome> recovered = _=>IsolatedProcessRecord.RestoreOutcome.Restored;
        check((int)loop.Invoke(null,new object[]{records,recovered})! ==1 && records.Count==0,
            "STT01 later granted retry actually closes remaining receipt");
    }

    private static void Parking(Action<bool, string> check)
    {
        var scheme = Guid.NewGuid();
        var active = scheme;
        var topo = new CoreParkingTopologyDto { TopologyValid = true, TotalPhysicalCores = 8 };
        var max = CoreParkingService.CpMaxCoresGuid;
        var min = CoreParkingService.CpMinCoresGuid;
        var values = new Dictionary<Guid, uint> { [max] = 100, [min] = 10 };
        bool Read(Guid s, Guid key, bool dc, out uint value) => values.TryGetValue(key, out value);
        bool Active(Guid s) => active == s;
        int activateCount = 0, writes = 0;
        bool Activate(Guid s) { ++activateCount; return Active(s); }
        bool FirstReject(Guid s, Guid key, bool dc, uint value)
        {
            ++writes;
            active = Guid.NewGuid();
            values[min] = 37; // another application's write, not ours.
            return false;
        }
        var svc = new CoreParkingService();
        var a = svc.ApplySchemeValuesCore(scheme,false,topo,100,50,Read,FirstReject,Activate,isCurrentScheme:Active);
        check(!a.Ok && !a.HasPendingRollback && writes == 1 && activateCount == 0 && values[min] == 37,
            "H05 first rejected write cannot authorize restoring untouched values or the old scheme");

        // Some adapters store a value and nevertheless return failure. Never blind-write
        // that slot back; hold explicit ambiguity until the original can be independently verified.
        active=scheme;values[max]=100;values[min]=10;writes=activateCount=0;
        var uncertainSvc=new CoreParkingService();
        bool Ambiguous(Guid s,Guid k,bool dc,uint value){++writes;values[k]=value;return false;}
        var unknown=uncertainSvc.ApplySchemeValuesCore(scheme,false,topo,100,50,Read,Ambiguous,Activate,isCurrentScheme:Active);
        check(!unknown.Ok && unknown.HasPendingRollback && writes==1 && activateCount==0 && values[max]==50 &&
            unknown.UnrestoredSlots.Any(x=>x.Contains("归属待核对")), "H05 rejected write that changed value has an explicit unowned pending receipt");
        var blocked=uncertainSvc.ApplySchemeValuesCore(scheme,false,topo,100,60,Read,Ambiguous,Activate,isCurrentScheme:Active);
        check(!blocked.Ok && blocked.HasPendingRollback && writes==1 && activateCount==0,"H05 retry cannot assume ownership from matching rejected target");
        values[max]=100; values[min]=100;
        var cleared=uncertainSvc.ApplySchemeValuesCore(scheme,false,topo,100,100,Read,Ambiguous,Activate,isCurrentScheme:Active);
        check(cleared.Ok && !cleared.HasPendingRollback && writes==1,"H05 independently verified original clears ambiguous debt without a write");

        // A compensation can commit even when its adapter returns a failed ACK.
        // The fake plan must be activated, or a stale in-effect policy could survive.
        values[max]=100;values[min]=10;active=scheme;writes=activateCount=0;
        var commitSvc=new CoreParkingService();
        bool RestoreWithBadAck(Guid s,Guid k,bool dc,uint value)
        {
            writes++;
            if(k==min)return false;
            values[k]=value;
            return value!=100;
        }
        var committed=commitSvc.ApplySchemeValuesCore(scheme,false,topo,100,50,Read,RestoreWithBadAck,Activate,isCurrentScheme:Active);
        check(!committed.Ok && !committed.HasPendingRollback && writes==3 && activateCount==1 &&
            values[max]==100, "H05 failed compensation ACK still requires readback and activation if original was written");

        // A lost readback/activation on the attempt must survive until retry,
        // even if the next retry sees the original values without another write.
        values[max]=100;values[min]=10;active=scheme;writes=activateCount=0;
        var lostSvc=new CoreParkingService();
        bool readUnavailable=false;
        bool ReadTransient(Guid s,Guid k,bool dc,out uint value)
        {
            if(!values.TryGetValue(k,out value))return false;
            return !(readUnavailable && k==max);
        }
        bool RestoreLost(Guid s,Guid k,bool dc,uint value)
        {
            bool ok=RestoreWithBadAck(s,k,dc,value);
            if(k==max && value==100){readUnavailable=true;active=Guid.NewGuid();}
            return ok;
        }
        var lost=lostSvc.ApplySchemeValuesCore(scheme,false,topo,100,50,ReadTransient,RestoreLost,Activate,isCurrentScheme:Active);
        check(!lost.Ok && lost.HasPendingRollback && writes==3 && activateCount==0 &&
            lost.UnrestoredSlots.Any(x=>x.Contains("电源方案激活未确认")),
            "H05 compensation read lost during scheme change retains activation debt");
        active=scheme;readUnavailable=false;values[min]=100;
        var activatedRetry=lostSvc.ApplySchemeValuesCore(scheme,false,topo,100,100,ReadTransient,RestoreLost,Activate,isCurrentScheme:Active);
        check(activatedRetry.Ok && !activatedRetry.HasPendingRollback && writes==3 && activateCount==1 &&
            values[max]==100, "H05 restored value read on retry still needs activation before clearing debt");

        values[max]=100; values[min]=10; active=scheme;writes=activateCount=0;
        bool ForeignSlot(Guid s,Guid key,bool dc,uint value)
        {
            ++writes;
            if (key==min) { values[max]=64; return false; }
            values[key]=value;return true;
        }
        var b=svc.ApplySchemeValuesCore(scheme,false,topo,100,50,Read,ForeignSlot,Activate,isCurrentScheme:Active);
        check(!b.Ok && writes==2 && activateCount==0 && values[max]==64 && values[min]==10 &&
            b.Message.Contains("其他程序"), "H05 external takeover is left intact, never reported as our full restore");

        values[max]=100; values[min]=10; active=scheme;writes=activateCount=0;
        bool SwitchAfterFirst(Guid s,Guid key,bool dc,uint value)
        {
            ++writes;values[key]=value;active=Guid.NewGuid();return true;
        }
        var c=svc.ApplySchemeValuesCore(scheme,false,topo,100,50,Read,SwitchAfterFirst,Activate,isCurrentScheme:Active);
        check(!c.Ok && c.HasPendingRollback && writes==1 && activateCount==0 && values[min]==10,
            "H05 scheme change stops remaining writes, keeps exact owed slot, never activates old plan");
        // Returning to the plan must clear the original debt before accepting a new change.
        active=scheme;
        var history=new List<(Guid,uint)>();
        bool Good(Guid s,Guid key,bool dc,uint value) {history.Add((key,value));values[key]=value;return true;}
        var d=svc.ApplySchemeValuesCore(scheme,false,topo,100,70,Read,Good,Activate,isCurrentScheme:Active);
        check(d.Ok && !d.HasPendingRollback && history.First()==(max,100u) && !history.Contains((min,10u))
            && values[max]==70 && values[min]==70, "H05 retry only restores the one owned slot");
    }

    private static void Isolation(Action<bool,string> check)
    {
        var lease = new IsolatedProcessRecord { Pid=701, CreationTime=1000, ProcessName="fixture" };
        uint[] sets={9,3}; (uint Control,uint State) eco=(4,4);
        int cpuWrites=0,ecoWrites=0;
        bool rejectCpu=false,noOp=false;
        (uint,uint)? RE()=>eco;
        bool WE(uint c,uint s){ ++ecoWrites;eco=(c,s);return true; }
        uint[]? RC()=>sets.ToArray();
        bool WC(uint[] s){ ++cpuWrites;if(rejectCpu)return false;if(!noOp)sets=s.ToArray();return true; }
        lease.ApplyFields(new uint[]{6,5},RE,WE,RC,WC);
        check(lease.HasOwnedFields && lease.EcoQosApplied && lease.CpuSetsApplied &&
            eco==(5u,5u) && sets.SequenceEqual(new uint[]{5,6}),"STT01 records both slots without disturbing unrelated Eco bits");
        int w=cpuWrites+ecoWrites;
        check(lease.RestoreFields(0,RE,WE,RC,WC)==IsolatedProcessRecord.RestoreOutcome.Pending &&
            lease.RestoreFields(1001,RE,WE,RC,WC)==IsolatedProcessRecord.RestoreOutcome.Released && w==cpuWrites+ecoWrites,
            "STT01 unknown birth retained, reused PID released, neither causes a write");
        eco=(9,9);rejectCpu=true;
        var a=lease.RestoreFields(1000,RE,WE,RC,WC);
        check(a==IsolatedProcessRecord.RestoreOutcome.Pending && !lease.EcoQosApplied && lease.CpuSetsApplied && eco==(8u,8u),
            "STT01 partial failure keeps only failed CPU slot; preserves newer unrelated Eco bits");
        rejectCpu=false;noOp=true;
        check(lease.RestoreFields(1000,RE,WE,RC,WC)==IsolatedProcessRecord.RestoreOutcome.Pending && lease.CpuSetsApplied,
            "STT01 success ACK without actual CPU readback cannot clear ownership");
        int ew=ecoWrites;noOp=false;
        check(lease.RestoreFields(1000,RE,WE,RC,WC)==IsolatedProcessRecord.RestoreOutcome.Restored &&
            !lease.HasOwnedFields && sets.SequenceEqual(new uint[]{9,3}) && ecoWrites==ew,
            "STT01 retry only restores outstanding field, including original nonempty CPU set");
        var foreign=new IsolatedProcessRecord{ Pid=701, CreationTime=1001 };
        foreign.ApplyFields(new uint[]{1},RE,WE,RC,WC);
        sets=new uint[]{99};eco=(1,0);w=cpuWrites+ecoWrites;
        check(foreign.RestoreFields(1001,RE,WE,RC,WC)==IsolatedProcessRecord.RestoreOutcome.Released &&
            w==cpuWrites+ecoWrites && sets[0]==99 && eco==(1u,0u),"STT01 never overwrites later external CPU or explicit Eco off");
        var unknown=new IsolatedProcessRecord{Pid=702,CreationTime=1002};w=cpuWrites+ecoWrites;
        unknown.ApplyFields(new uint[]{1},()=>null,WE,()=>null,WC);
        check(!unknown.HasOwnedFields && w==cpuWrites+ecoWrites,"STT01 no readable original = no write/no invented baselines");
        eco=(1,1); sets=new uint[]{7,8};w=cpuWrites+ecoWrites;
        unknown.ApplyFields(new uint[]{8,7},RE,WE,RC,WC);
        check(!unknown.HasOwnedFields && w==cpuWrites+ecoWrites,"STT01 preexisting matching state grants no ownership");
    }
}
