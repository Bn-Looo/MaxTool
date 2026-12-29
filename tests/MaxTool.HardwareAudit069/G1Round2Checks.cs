using MaxTool.Core.Services;

internal static class G1Round2Checks
{
    public static void Run(Action<string,bool> check)
    {
        foreach(string version in new[]{"","Default string","Unknown Version","Ver.1.01"})
            check("H01 shared Win4 unsupported revision "+version,GpdBoardHardwareCatalog.Match("GPD","Win4","G1618-04",version)==null);
        check("H01 reject lookalike, board suffix and conflicting variants", GpdBoardHardwareCatalog.Match("OTHER","Win 4","G1618-04","Ver.1.0")==null &&
            GpdBoardHardwareCatalog.Match("GPD","Win 4","G1618-040","Ver.1.0")==null && GpdBoardHardwareCatalog.Match("GPD","6800U","G1618-04","Ver.1.0")==null);
        check("H01 explicit independent board variants keep both port layouts",GpdBoardHardwareCatalog.Match("GPD","Win 4 6800U","G1618-04")?.LpcIoSlot==0 &&
            GpdBoardHardwareCatalog.Match("GPD","Win4","G1618-04","Ver.1.0")?.LpcIoSlot==1);
        check("H01 independent manufacturer+product required for raw EC",HandheldBrandCatalog.Match("OTHER","F1 PRO","board")?.HasVerifiedFanWrite!=true &&
            HandheldBrandCatalog.Match("OTHER","ONEXPLAYER X1 MINI","board")?.HasVerifiedFanWrite!=true &&
            HandheldBrandCatalog.Match("ONEXPLAYER","F1 PRO","board")?.HasVerifiedFanWrite==true);
        check("H01 contradictory known EC layouts do not select first",HandheldBrandCatalog.Match("AYANEO","AYANEO AIR PLUS 6800U","AYANEO AIR 1S")?.HasVerifiedFanWrite!=true);
        check("H01 conflicting known product and unrecognized GPD board blocked",GpdBoardHardwareCatalog.Match("GPD","G1618-05","G1618-099")==null &&
            GpdBoardHardwareCatalog.Match("GPD","Win5","G1618-05-X")==null);
        var domains=new[]{(0,0,"core"),(1,0,"cache"),(2,0,"iGPU")};
        foreach(int d in new[]{-3,-2,-1})
        {
            int writes=0;
            check("H09 nonzero residual "+d+" is never verified zero", !VerifiedUndervoltTransaction.Apply(domains, _=>d,(_,_)=>{writes++;return true;}).Ok && writes>0);
        }
        int[] fake={-3,-2,-1};int calls=0;
        var ok=VerifiedUndervoltTransaction.Apply(domains,i=>fake[i],(i,v)=>{calls++;fake[i]=v;return true;});
        check("H09 each domain exact zero required",ok.Ok && calls==3 && fake.All(x=>x==0));
        check("H09 exact zero already set no write",VerifiedUndervoltTransaction.Apply(domains,i=>fake[i],(_,_)=>throw new Exception()).Ok);
        string folder=Path.Combine(Path.GetTempPath(),"MaxTool-G1Round2-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try{
            var g=new UndervoltSafetyGuard(Path.Combine(folder,"fixture-ledger.json"));
            string key(string b="amd-smu-co",int all=-4,int[]? p=null,int core=-9,int cache=-8,int gpu=-7,bool extended=false)=>
                UndervoltSafetyGuard.ParameterKey(b,all,p??new[]{-2,-1},core,cache,gpu,extended);
            g.BeginPendingWrite("AMD|BOARD|BIOS1","boot","fixture",7,key());
            check("H15 pending proof refuses auto",!UndervoltSafetyGuard.Authorized(g.Load(),"AMD|BOARD|BIOS1",key()) && !g.TryMarkVerified(8,"wrong ticket"));
            check("H15 correct proof same normalized values across reopen",g.TryMarkVerified(7,"fixture") && new UndervoltSafetyGuard(g.LedgerPath).EvaluateOnStartup("AMD|BOARD|BIOS1","boot2",key("  AMD-SMU-CO  ")).CanAutoApply);
            int[] live={-2,-1};string prepared=key(p:live);live[1]=-3;
            check("H15 same mutable options changed after snapshot refuses final send",!UndervoltSafetyGuard.CanSubmit(g.Load(),"AMD|BOARD|BIOS1",prepared,"AMD|BOARD|BIOS1",key(p:live)));
            check("H15 adapter/backend changed before send refuses, unchanged admits",!UndervoltSafetyGuard.CanSubmit(g.Load(),"AMD|BOARD|BIOS1",prepared,"AMD|BOARD|BIOS2",prepared) &&
                !UndervoltSafetyGuard.CanSubmit(g.Load(),"AMD|BOARD|BIOS1",prepared,"AMD|BOARD|BIOS1",key("intel")) && UndervoltSafetyGuard.CanSubmit(g.Load(),"AMD|BOARD|BIOS1",prepared,"AMD|BOARD|BIOS1",prepared));
            foreach(var alt in new[]{key("intel"),key(all:-6),key(p:new[]{-1,-2}),key(core:-1),key(cache:-1),key(gpu:-1),key(extended:true),""})
                check("H15 altered option/order or absent fingerprint refused",!g.EvaluateOnStartup("AMD|BOARD|BIOS1","boot",alt).CanAutoApply);
            check("H15 BIOS change invalidates proof",!g.EvaluateOnStartup("AMD|BOARD|BIOS2","boot",key()).CanAutoApply);
            g.BeginPendingWrite("AMD|BOARD|BIOS2","boot","legacy",9);
            check("H15 legacy unbound proof refused",g.TryMarkVerified(9,"fixture") && !g.EvaluateOnStartup("AMD|BOARD|BIOS2","boot",key()).CanAutoApply);
        }finally{Directory.Delete(folder,true);}
    }
}
