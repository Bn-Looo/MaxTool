using MaxTool.App.Bridge;
using MaxTool.App.Native;
internal static class G3Round2Checks
{
    internal static void Run()
    {
        static void Expect(bool value, string name)
        { if (!value) throw new Exception("G3Round2 " + name); Console.WriteLine("PASS G3Round2 " + name); }
        var sleep = new SleepRequestOwnership(); bool suspended = false; int undo = 0;
        bool Begin() { if (suspended) return false; suspended=true; return true; }
        bool Rollback() { undo++; suspended=false; return true; }
        var now = new DateTime(2030,1,1,0,0,0,DateTimeKind.Utc);
        long first = sleep.Prepare(true, Begin);
        Expect(first>0 && !sleep.OffSince.HasValue && sleep.Reject(first, Rollback) && undo==1 && !suspended && !sleep.OffSince.HasValue,
            "ST04 ordinary OS refusal rolls back its own pending state without manufacturing a dark screen");
        long second=sleep.Prepare(true,Begin); sleep.ObserveDisplay(false,now);
        Expect(sleep.Reject(second,Rollback) && sleep.OffSince==now && !suspended,"ST04 newer real dark evidence survives refused manual sleep");
        sleep.ObserveDisplay(true,now.AddSeconds(1)); long past=sleep.Prepare(true,Begin);
        sleep.Prepare(false,Begin); // independent real suspend while manual OS request still pending
        Expect(!sleep.Reject(past,Rollback) && undo==2 && suspended && !sleep.OffSince.HasValue,"ST04 stale manual refusal cannot resume a real generation");
        Expect(sleep.Resume(()=>{suspended=false;return true;}),"ST04 independent OS resume acknowledged");
        long next=sleep.Prepare(true,Begin); Expect(!sleep.Reject(past,Rollback) && sleep.Reject(next,Rollback),"ST04 old rejection cannot undo next manual generation");
        var g=new OverlayReleaseEpoch(); var trail=new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var entered=new ManualResetEventSlim(); using var letComplete=new ManualResetEventSlim();
        g.Request(current=>{entered.Set(); if (!letComplete.Wait(2000)) throw new TimeoutException(); if (current()) trail.Enqueue("stale"); trail.Enqueue("late-ack");});
        Expect(entered.Wait(2000),"IT02 callback started on mock transport");
        g.Close(()=>trail.Enqueue("release"));
        g.Request(current=>{if(current()) trail.Enqueue("new-open");});
        letComplete.Set(); Expect(g.Drain().Wait(3000) && trail.SequenceEqual(new[]{"late-ack","release","new-open"}),"IT02 close-after-late-ack before fresh open; no stale next operation");
        g.Close(()=>trail.Enqueue("closed")); g.End(()=>trail.Enqueue("end")); g.Request(_=>trail.Enqueue("forbidden"));
        Expect(g.Drain().Wait(2000) && trail.Last()=="end","IT02 shutdown rejects new work");
        foreach(bool d in new[]{false,true}) foreach(bool i in new[]{false,true}) foreach(bool q in new[]{false,true})
            Expect(Round2InputPolicy.CanUnmute(d,i,q)==(!d && !i && !q),$"I01 disabled={d} ime={i} qam={q}");
        int myLeases=0, otherLeases=1;
        foreach(var pair in new[]{(false,true,"gamepad"),(true,true,"desktop_mouse"),(true,true,"gamepad"),(true,false,"gamepad")})
        { bool claim=Round2InputPolicy.CanOwnPairCloak(true,true,true,pair.Item3,pair.Item1,pair.Item2); myLeases=claim?1:0;
          Expect(myLeases==(pair.Item1 && pair.Item2 && pair.Item3=="gamepad"?1:0) && otherLeases==1,"I02 connection/route, other lease preserved"); }
        Expect(Round2InputPolicy.TryHiddenSet("--dev-hide \"HID\\Other\"\r\n--dev-hide \"USB\\Joy2\"",out var prior) && prior.Contains(@"hid\other")
            && !prior.Contains(@"HID\Joy") && !Round2InputPolicy.TryHiddenSet("ambiguous", out _),"I02 exact preexisting path and unreadable list");
        Expect(Round2InputPolicy.NeedsRescue(false,true) && !Round2InputPolicy.NeedsRescue(false,false)
            && !Round2InputPolicy.NeedsRescue(true,true),"IT04 production pending lock requests rescue, isolated or restored does not");
    }
}
