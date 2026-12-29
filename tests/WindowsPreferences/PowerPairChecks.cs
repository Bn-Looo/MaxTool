using System.Net.NetworkInformation;
using System.Text.Json;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class PowerPairChecks
{
    private static readonly Guid Plan = new("b0dbd6a9-5523-4a7b-9e3c-c7231541b750");
    private static readonly Guid Other = new("9377dcf0-b9f0-4942-8aeb-00ec15aead44");
    private static readonly (string Old, string Stem, uint Max)[] Rows =
    [
        ("pci-link-state-power-management", "pcie-link", 2),
        ("usb-selective-suspend", "usb-suspend", 1),
        ("desktop-slideshow", "desktop-slideshow", 1),
        ("multimedia-video-playback-quality-bias", "video-bias", 1),
        ("low-battery-notification", "low-battery-warning", 1),
        ("energy-saver-policy", "legacy-energy-saver", 1),
        ("wireless-power-mode", "wifi-power-saving", 3)
    ];

    internal static void Run()
    {
        int tests = 0;
        foreach (var row in Rows)
        for (uint goal = 0; goal <= row.Max; goal++)
        for (uint rotate = 1; rotate <= (row.Stem == "wifi-power-saving" ? row.Max : 1); rotate++)
        {
            uint a = (goal + rotate) % (row.Max + 1);
            uint dcRotation = row.Stem switch
            {
                "wifi-power-saving" => rotate % row.Max + 1,
                "low-battery-warning" or "legacy-energy-saver" => 1, // genuinely writes both warning slots
                _ => 2
            };
            uint d = (goal + dcRotation) % (row.Max + 1);
            string stem = row.Stem;
            using var f = new PairFixture(stem, a, d, row.Max);
            var preview = f.Preview(goal);
            var slots = preview.GetProperty("items").EnumerateArray().ToArray();
            Must(Ok(preview) && preview.GetProperty("paired").GetBoolean() && slots.Length == 2 &&
                 slots[0].GetProperty("id").GetString() == f.Ac.Id &&
                 slots[1].GetProperty("id").GetString() == f.Dc.Id &&
                 slots[0].GetProperty("same").GetBoolean() == (a == goal) &&
                 slots[1].GetProperty("same").GetBoolean() == (d == goal) &&
                 (a == d) == (Choice(slots[0],"from") == Choice(slots[1],"from")) &&
                 Choice(slots[0],"to") == Choice(slots[1],"to") &&
                 f.Slot(false) == a && f.Slot(true) == d && f.Api.Ops.Count == 0 &&
                 !File.Exists(f.Path), "single two-slot preview includes distinct original values");
            Must(!Ok(f.Apply(goal, "no-approval")) &&
                 !Ok(f.Svc.ApplyState(f.Ac.Id,f.Position(goal),Token(preview))) &&
                 !Ok(f.Svc.ApplyState(f.Dc.Id,f.Position(goal),Token(preview),true)) &&
                 f.Api.Ops.Count == 0, "confirmation scope is pair only / not cross-wireable");
            Must(Ok(f.Apply(goal, Token(preview))) && f.Slot(false) == goal && f.Slot(true) == goal &&
                 f.Api.Activations == 1 && f.Api.Ops.Last() == "publish" &&
                 f.Api.Ops.Count == 1 + (a == goal ? 0 : 1) + (d == goal ? 0 : 1) &&
                 !Ok(f.Apply(goal,Token(preview)), expectPair: false), "single confirmed publish; cannot replay");
            using var log = f.Document();
            Must(Outcome(log) == "published" && log.RootElement.GetProperty("schema").GetString() == "MaxTool.PowerPairAudit/1" &&
                 !log.RootElement.GetRawText().Contains(Plan.ToString("D"), StringComparison.OrdinalIgnoreCase) &&
                 f.LogMatches(log, false, a, goal, a == goal ? null : goal, goal, false) &&
                 f.LogMatches(log, true, d, goal, d == goal ? null : goal, goal, false),
                 "persistent structured two-slot readback audit; no scheme IDs");
            f.CheckPersistedOriginal(false, a, goal);
            f.CheckPersistedOriginal(true, d, goal);
            if (a != goal) Must(Ok(f.Restore(false)), "explicit AC undo to original");
            if (d != goal) Must(Ok(f.Restore(true)), "explicit DC undo to original");
            Must(f.Slot(false) == a && f.Slot(true) == d && f.Api.OtherSlotsIntact &&
                 f.Claims.Count == 0, "both exact original values restored, not reset or defaulted");
            Console.WriteLine($"PAIR {row.Old}: one-preview/one-confirm; prior AC={a},DC={d}; target/readback={goal}/{goal}; apply-one-time=yes; separate-durable-priors=yes; restore-exact-previous AC={a},DC={d}; reset-default=no; host=fake");
            tests++;
        }

        using (var f = new PairFixture("pcie-link",1,2))
        {
            f.Api.FailWrite = (battery, _) => battery;
            Must(!Ok(f.Apply(0, Token(f.Preview(0)))) && f.Slot(false) == 1 && f.Slot(true) == 2 &&
                 f.Api.Ops.SequenceEqual(["AC:0","DC:0","AC:1"]) && f.Api.Activations == 0,
                 "DC rejection must compensate confirmed AC only to original index 1");
            using var log = f.Document();
            Must(Outcome(log) == "unconfirmed" && f.LogMatches(log,false,1,0,0,1,true) &&
                 f.LogMatches(log,true,2,0,2,2,false) &&
                 !f.Claims.ContainsKey(f.Ac.Id) && f.Claims[f.Dc.Id] is { Verified:false },
                 "failure audit and conservative DC receipt");
            f.Print("DC setter rejects; AC persisted and read back=0, compensated exact previous=1; DC exact previous=2, no publish; reset-default=no",ref tests);
        }
        using (var f = new PairFixture("pcie-link",1,2))
        {
            f.Api.FailWrite = (battery, _) =>
            {
                if (!battery) return false;
                f.Api.Put(Plan, f.Ac.Power!, 2); // a distinct third value, outside our ownership
                return true;
            };
            Must(!Ok(f.Apply(0,Token(f.Preview(0)))) && f.Slot(false)==2 && f.Slot(true)==2 &&
                 f.Api.Ops.SequenceEqual(["AC:0","DC:0"]) && f.Api.Activations==0,
                 "external AC drift after stage must not be overwritten");
            using var log=f.Document();
            Must(f.LogMatches(log,false,1,0,0,2,false) && f.Claims[f.Ac.Id] is { Verified:true },
                 "external drift retains owned-target history and logs observed value without claiming recovery");
            f.Print("DC rejects; external AC=2 preserved; no restore/no publish; current readback=2",ref tests);
        }
        using (var f = new PairFixture("pcie-link",1,2))
        {
            f.Api.FailWrite = (battery, _) =>
            {
                if (!battery) return false;
                f.Api.ActivePlan = Other;
                return true;
            };
            Must(!Ok(f.Apply(0,Token(f.Preview(0)))) && f.Slot(false)==0 && f.Slot(true)==2 &&
                 f.Api.Ops.SequenceEqual(["AC:0","DC:0"]) && f.Api.OtherSlotsIntact && f.Api.Activations==0,
                 "never publish or compensate onto a changed plan");
            using var log=f.Document();
            Must(f.LogMatches(log,false,1,0,0,null,false) && f.LogMatches(log,true,2,0,null,null,false),
                 "do not log another plan's observed indices as this operation");
            f.Print("DC rejects with external plan change; no write to new plan, no restore/no publish; final readback null",ref tests);
        }
        using (var f = new PairFixture("pcie-link",1,2))
        {
            f.Api.FailWrite = (battery, _) =>
            {
                if (battery) f.Api.ReadBattery = false;
                return false;  // persisted but now unreadable
            };
            Must(!Ok(f.Apply(0,Token(f.Preview(0)))) && f.Slot(false)==1 && f.Slot(true)==0 &&
                 f.Api.Ops.SequenceEqual(["AC:0","DC:0","AC:1"]) && f.Api.Activations==0 &&
                 f.Claims[f.Dc.Id] is { Verified:false },
                 "unreadable second stage may have changed; do not pretend it was undone");
            using var log=f.Document();
            Must(f.LogMatches(log,false,1,0,0,1,true) && f.LogMatches(log,true,2,0,null,null,false),
                 "read failure audit distinguishes recovered AC and indeterminate DC");
            f.Print("DC write reaches fake store but read-back fails; AC restores exact previous=1; DC final unknown, receipt retained; no publish",ref tests);
        }
        using (var f = new PairFixture("pcie-link",1,2))
        {
            f.Api.FailWrite = (battery, value) =>
            {
                if (!battery && value == 0) f.Now = 90_001;
                return false;
            };
            Must(!Ok(f.Apply(0,Token(f.Preview(0)))) && f.Slot(false)==1 && f.Slot(true)==2 &&
                 f.Api.Ops.SequenceEqual(["AC:0","AC:1"]) && f.Api.Activations==0,
                 "expired deadline stops new stage while allowing exact owned recovery");
            using var log=f.Document();
            Must(f.LogMatches(log,false,1,0,0,1,true) && f.LogMatches(log,true,2,0,2,2,false),
                 "expiring commit remains auditable");
            f.Print("timeout after AC: DC not written, AC restore exact previous=1, no activation",ref tests);
        }
        using (var f = new PairFixture("pcie-link",1,2))
        {
            f.Api.FailWrite = (battery, _) =>
            {
                if (battery) return false;
                f.Svc.InvalidatePreviews();
                return false;
            };
            Must(!Ok(f.Apply(0,Token(f.Preview(0)))) && f.Api.Ops.SequenceEqual(["AC:0"]) &&
                 f.Api.Activations==0 && f.Slot(false)==0 && f.Slot(true)==2 &&
                 f.Claims[f.Ac.Id] is { Verified:false },
                 "context generation change fails closed and does not auto-write an unverified receipt");
            f.Print("owner generation invalidated while issuing AC; AC not safely attributable; DC not written; no activation",ref tests);
        }
        using (var f = new PairFixture("pcie-link",1,2))
        {
            f.Api.FailActivate = n => n==1;
            Must(!Ok(f.Apply(0,Token(f.Preview(0)))) && f.Slot(false)==1 && f.Slot(true)==2 &&
                 f.Api.Ops.SequenceEqual(["AC:0","DC:0","publish","DC:2","AC:1","publish"]) &&
                 f.Api.Activations==2 && f.Claims.Count==0,
                 "failed activation then per-slot rollback exactly to distinct originals");
            using var log=f.Document();
            Must(ActivationRequested(log) && f.LogMatches(log,false,1,0,0,1,true) &&
                 f.LogMatches(log,true,2,0,0,2,true), "activation failure audit retains original and final values");
            f.Print("initial activation fails; DC→exact previous=2 then AC→exact previous=1; re-publish only same restored plan; reset-default=no",ref tests);
        }
        using (var f = new PairFixture("pcie-link",1,2))
        {
            var p = f.Preview(0);
            f.Api.Put(Plan, f.Dc.Power!, 1);
            Must(!Ok(f.Apply(0,Token(p))) && f.Api.Ops.Count == 0 && !File.Exists(f.Path), "DC proof changed after preview");
            f.Print("peer drift between preview/confirmation rejected with no side effects",ref tests);
        }
        using (var f = new PairFixture("pcie-link",1,2))
        {
            var p = f.Preview(0);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(f.Path)!);
            File.WriteAllText(f.Path,"{}");
            Must(!Ok(f.Apply(0,Token(p))) && f.Api.Ops.Count == 0 &&
                 File.ReadAllText(f.Path) == "{}", "unrecognized audit cannot be silently replaced before any native call");
            f.Print("unrecognizable prior audit preserved, no call made",ref tests);
        }
        TestLowBatteryWarning(ref tests);
        TestWirelessGuard(ref tests);
        using (var f = new PairFixture("legacy-energy-saver", 0,0,1))
        {
            var proof = f.Preview(1);
            var idx = f.Position(1);
            f.Api.OldEnergySaver = false;
            Must(Ok(proof) && !Ok(f.Svc.ApplyState(f.Ac.Id,idx,Token(proof),true)) && f.Api.Ops.Count==0 &&
                !File.Exists(f.Path), "24H2+ blocks prefetched approval");
            f.Print("legacy energy saver: newer Windows guard blocks both writes after preview",ref tests);
        }
        for (uint prior=0;prior<=1;prior++)
        {
            using var f=new PairFixture("legacy-energy-saver",prior,prior,1);
            var desired=1-prior;
            f.Api.FailWrite=(battery,_)=>battery;
            Must(!Ok(f.Apply(desired,Token(f.Preview(desired)))) &&
                f.Api.Ops.SequenceEqual([$"AC:{desired}",$"DC:{desired}",$"AC:{prior}"]) &&
                f.Slot(false)==prior && f.Slot(true)==prior && f.Api.Activations==0, "exact prior compensation");
            using var log=f.Document();
            Must(f.LogMatches(log,false,prior,desired,desired,prior,true) &&
                f.LogMatches(log,true,prior,desired,prior,prior,false),"legacy power audit exact per slot");
            f.Print($"legacy energy saver from original {prior}, DC rejects; AC exact original readback {prior}",ref tests);
        }
        using (var f = new PairFixture("legacy-energy-saver", 0,0,1))
        {
            f.Api.BlockBatterySlot=true;
            Must(!Ok(f.Preview(1)) && f.Api.Ops.Count==0, "policy blocks both slots");
            f.Print("legacy energy saver: policy on DC rejects pair without writes",ref tests);
        }
        using (var f = new PairFixture("legacy-energy-saver",0,0,1))
        {
            f.Api.BatteryReadable=false;
            Must(!Ok(f.Preview(1)) && f.Api.Ops.Count==0,"unreadable battery blocks both legacy slots");
            f.Print("legacy energy saver: no readable battery; no write",ref tests);
        }
        using (var f = new PairFixture("legacy-energy-saver",0,0,0))
        {
            Must(!Ok(f.Preview(1)) && f.Api.Ops.Count==0,"incomplete legacy energy schema blocks setting");
            f.Print("legacy energy saver: missing official index 1; no write",ref tests);
        }
        for (uint ac=0; ac<=1; ac++)
        {
            uint dc=1-ac;
            using var f=new PairFixture("legacy-energy-saver",ac,dc,1);
            var proof=f.Preview(ac);
            Must(Ok(proof) && proof.GetProperty("items")[0].GetProperty("same").GetBoolean() &&
                !proof.GetProperty("items")[1].GetProperty("same").GetBoolean() &&
                Ok(f.Apply(ac,Token(proof))) && f.Api.Ops.SequenceEqual([$"DC:{ac}","publish"]), "distinct priors; no redundant write");
            using var audit=f.Document();
            Must(f.LogMatches(audit,false,ac,ac,null,ac,false) &&
                f.LogMatches(audit,true,dc,ac,ac,ac,false) &&
                !f.Claims.ContainsKey(f.Ac.Id) && Ok(f.Restore(true)) && f.Slot(false)==ac && f.Slot(true)==dc,
                "distinct prior values recorded and exact earlier DC restored");
            f.Print($"legacy energy saver mixed original AC={ac}/DC={dc}: only DC writes, exact distinct orig restored",ref tests);
        }
        TestLegacyPresetPair(ref tests);
        Console.WriteLine($"PASS {tests} paired option/failure cases against production service, journal and PowrProf coordinator with a fake native adapter. No real power plan or settings read/write.");
    }

    private static void TestLowBatteryWarning(ref int tests)
    {
        Must(WindowsOptimizePower.RecognizeBattery(0, 47) && WindowsOptimizePower.RecognizeBattery(8,100) &&
            !WindowsOptimizePower.RecognizeBattery(128,0) && !WindowsOptimizePower.RecognizeBattery(255,255) &&
            !WindowsOptimizePower.RecognizeBattery(8,255) && !WindowsOptimizePower.RecognizeBattery(16,70),
            "power status must have a recognized battery and meaningful freshness");
        Console.WriteLine("BATTERY flags: recognized synthetic combinations identified; no battery, bad/unknown or reserved status blocked.");
        for(uint prior=0; prior<=1; prior++)
        {
            using var f = new PairFixture("low-battery-warning",prior,prior,max:1);
            uint desired=1-prior;
            var preview=f.Preview(desired);
            Must(Ok(preview) && preview.GetProperty("items").EnumerateArray().All(item=>!item.GetProperty("same").GetBoolean()),
                "warning test genuinely changes both slots");
            f.Api.FailWrite=(battery,_)=>battery;
            Must(!Ok(f.Apply(desired,Token(preview))) && f.Api.Ops.SequenceEqual([$"AC:{desired}",$"DC:{desired}",$"AC:{prior}"]) &&
                f.Slot(false)==prior && f.Slot(true)==prior && f.Api.Activations==0,
                "DC rejection restores exact original warning, independently for initial off and initial on");
            using var log=f.Document();
            Must(f.LogMatches(log,false,prior,desired,desired,prior,true) &&
                f.LogMatches(log,true,prior,desired,prior,prior,false),"per-slot readback and exact first-compensation audit");
            f.Print($"low-battery-notification prior both={prior}: DC rejects; AC restore original={prior}; keep DC original; no activation",ref tests);
        }
        using(var f=new PairFixture("low-battery-warning",0,1,max:1))
        {
            var preview=f.Preview(1);
            Must(Ok(preview) && !preview.GetProperty("items")[0].GetProperty("same").GetBoolean() &&
                preview.GetProperty("items")[1].GetProperty("same").GetBoolean() && Ok(f.Apply(1,Token(preview))) &&
                f.Api.Ops.SequenceEqual(["AC:1","publish"]) && !f.Claims.ContainsKey(f.Dc.Id),
                "already enabled warning remains untouched in the other slot");
            f.Print("low warning AC prior0/DC prior1: only AC writes to1; no duplicate DC write",ref tests);
        }
        using(var f=new PairFixture("low-battery-warning",0,0,max:1))
        {
            var preview=f.Preview(1);
            int index=f.Position(1);
            f.Api.BatteryReadable=false;
            var current=Json(f.Svc.GetAllStates()).GetProperty("states").GetProperty(f.Ac.Id);
            Must(Ok(preview) && !current.GetProperty("canApply").GetBoolean() &&
                current.GetProperty("unsupported").GetString()!.Contains("电池",StringComparison.Ordinal) &&
                !Ok(f.Svc.ApplyState(f.Ac.Id,index,Token(preview),true)) && f.Api.Ops.Count==0 && !File.Exists(f.Path),
                "absence or unknown battery after preview blocks both slots with explicit reason");
            f.Print("low warning battery became unavailable: pending confirmation refused, no write or settings log",ref tests);
        }
        using(var f=new PairFixture("low-battery-warning",0,0,max:1))
        {
            f.Api.BlockBatterySlot=true;
            var preview=f.Preview(1);
            Must(!Ok(preview) && f.Api.Ops.Count==0,"other-slot policy must guard pair");
            f.Print("low warning battery mode locked by policy: no partly applied AC setting",ref tests);
        }
    }

    private static readonly string[] WifiRegistryBytes =
    [
        "4F16ABC14F833D468544A40E93AB5472","CBBC7C784BCD76478BE55F8AE4726F2B",
        "12E42867D140B04A8D15F3C56F303EB5","0FDC12E09783B546A0600DE84F96388E"
    ];

    private static void TestWirelessGuard(ref int tests)
    {
        for(uint n=0;n<WifiRegistryBytes.Length;n++)
        {
            var expected=new Guid(Convert.FromHexString(WifiRegistryBytes[n]));
            var swapped=new Guid(Convert.FromHexString(WifiRegistryBytes[(n+1)%WifiRegistryBytes.Length]));
            Must(WindowsOptimizePower.RecognizeWirelessChoice(n,3,16,expected) &&
                 !WindowsOptimizePower.RecognizeWirelessChoice(n,3,16,swapped) &&
                 !WindowsOptimizePower.RecognizeWirelessChoice(n,4,16,expected) &&
                 !WindowsOptimizePower.RecognizeWirelessChoice(n,3,4,expected),
                "exact Windows public REG_BINARY option witness, not the write value");
        }
        Must(!WindowsOptimizePower.RecognizeWirelessChoice(4,3,16,Guid.Empty) &&
            WindowsOptimizePower.RecognizeWifi(NetworkInterfaceType.Wireless80211,OperationalStatus.Up) &&
            WindowsOptimizePower.RecognizeWifi(NetworkInterfaceType.Wireless80211,OperationalStatus.Down) &&
            !WindowsOptimizePower.RecognizeWifi(NetworkInterfaceType.Wireless80211,OperationalStatus.Unknown) &&
            !WindowsOptimizePower.RecognizeWifi(NetworkInterfaceType.Wireless80211,OperationalStatus.NotPresent) &&
            !WindowsOptimizePower.RecognizeWifi(NetworkInterfaceType.Ethernet,OperationalStatus.Up),
            "wireless status recognized without identifying users, connectors or networks");
        Console.WriteLine("WIRELESS schema: expected indices only, strict type, bytes and fingerprint; known-up/down Wi-Fi, not unknown interface or Ethernet.");

        using(var f=new PairFixture("wifi-power-saving",0,1,max:3))
        {
            var p=f.Preview(3);
            var index=f.Position(3);
            f.Api.ReorderedWirelessSchema=true;
            Must(Ok(p) && !Ok(f.Svc.ApplyState(f.Ac.Id,index,Token(p),true)) && f.Api.Ops.Count==0 &&
                !File.Exists(f.Path),"unchanged selected labels do not authorize after any definition shifts");
            f.Print("wireless mode changed definition order after preview: both writes withheld",ref tests);
        }
        using(var f=new PairFixture("wifi-power-saving",1,2,max:3))
        {
            var p=f.Preview(3);
            var index=f.Position(3);
            f.Api.RecognizedWifi=false;
            Must(Ok(p) && !Ok(f.Svc.ApplyState(f.Ac.Id,index,Token(p),true)) && f.Api.Ops.Count==0 &&
                !File.Exists(f.Path),"network interface availability vanished between preview/confirmation");
            f.Print("wireless interface no longer independently recognized: both writes withheld",ref tests);
        }
        using(var f=new PairFixture("wifi-power-saving",2,1,max:3))
        {
            f.Api.BlockBatterySlot=true;
            Must(!Ok(f.Preview(0)) && f.Api.Ops.Count==0,"wireless policy guard must cover both AC and DC");
            f.Print("wireless DC locked by Windows policy: no AC write, no new slot ownership",ref tests);
        }
        for(uint original=0;original<=3;original++)
        {
            uint priorDc=(original+1)%4, desired=(original+2)%4;
            using var f=new PairFixture("wifi-power-saving",original,priorDc,max:3);
            f.Api.FailWrite=(battery,_)=>battery;
            Must(!Ok(f.Apply(desired,Token(f.Preview(desired)))) && f.Slot(false)==original && f.Slot(true)==priorDc &&
                 f.Api.Activations==0 && f.Api.Ops.SequenceEqual([$"AC:{desired}",$"DC:{desired}",$"AC:{original}"]),
                "second-slot failure restores exact old nondefault independent setting");
            using var log=f.Document();
            Must(f.LogMatches(log,false,original,desired,desired,original,true) &&
                 f.LogMatches(log,true,priorDc,desired,priorDc,priorDc,false),"readback and per-slot compensation remain audit proof");
            f.Print($"wireless failure from AC={original}/DC={priorDc}: DC rejects {desired}, exact AC restore {original}; no default/reset",ref tests);
        }
    }

    // The retired compatibility preset had a special linked transaction. Current imported presets
    // explicitly allow independent AC/DC values. Their batch contract has precise partial receipts,
    // while earlier linked PreviewItem tests still assert all-slot atomic compensation.
    private static void TestLegacyPresetPair(ref int tests)
    {
        const string key="current";
        using (var f=new PairFixture("pcie-link",1,2))
        {
            Must(!Ok(f.Svc.PreviewPreset("legacy-compatible")) &&
                !Ok(f.Svc.ApplyPreset("legacy-compatible","retired")) && f.Api.Ops.Count==0,
                "retired preset has no entry or write path");
            f.ImportCurrentPair(0);
            var p=Json(f.Svc.PreviewPreset(key));
            var ids=p.GetProperty("items").EnumerateArray().Select(row=>row.GetProperty("id").GetString()).ToArray();
            Must(Ok(p) && ids.SequenceEqual([f.Ac.Id,f.Dc.Id]) && p.GetProperty("change").GetInt32()==2 &&
                 f.Api.Ops.Count==0 && !Ok(f.Svc.ApplyPreset("recommended",Token(p))) && !Ok(f.Apply(0,Token(p))) &&
                 f.Api.Ops.Count==0,"only the approved current preset token authorizes these exact slots");
            var got=Json(f.Svc.ApplyPreset(key,Token(p)));
            Must(Ok(got) && got.GetProperty("applied").GetInt32()==2 &&
                 f.Slot(false)==0 && f.Slot(true)==0 &&
                 f.Api.Ops.SequenceEqual(["AC:0","publish","DC:0","publish"]) && f.Api.Activations==2 &&
                 !Ok(f.Svc.ApplyPreset(key,Token(p))),"independent preset slots each read back and publish; token consumed");
            f.CheckPersistedOriginal(false,1,0);
            f.CheckPersistedOriginal(true,2,0);
            var back=Json(f.Svc.PreviewPreset("system-default"));
            Must(Ok(f.Svc.ApplyPreset("system-default",Token(back))) && f.Slot(false)==1 && f.Slot(true)==2,
                "preset undo restores exact original slots, not Windows defaults");
            f.Print("current preset preview 2, apply 2, exact per-slot prior, undo 1+2, no factory reset",ref tests);
        }
        using (var f=new PairFixture("pcie-link",1,2))
        {
            f.ImportCurrentPair(0);
            var p=Json(f.Svc.PreviewPreset(key));
            f.Api.FailWrite=(battery,_)=>battery;
            var failed=Json(f.Svc.ApplyPreset(key,Token(p)));
            Must(!Ok(failed) && failed.GetProperty("applied").GetInt32()==1 &&
                 failed.GetProperty("failed").GetInt32()==1 && failed.GetProperty("remaining").GetInt32()==0 &&
                 f.Slot(false)==0 && f.Slot(true)==2 && f.Api.Ops.SequenceEqual(["AC:0","publish","DC:0"]) && f.Api.Activations==1,
                 "independent batch reports first verified success and second failure, never claims entire preset succeeded");
            f.CheckPersistedOriginal(false,1,0);
            f.Api.FailWrite=null;
            Must(Ok(f.Restore(false)) && f.Slot(false)==1 && f.Slot(true)==2,
                "first verified receipt can restore exact previous AC without touching failed DC");
            f.Print("current preset second slot rejected, first remains individually revertible",ref tests);
        }
        using (var f=new PairFixture("pcie-link",0,2))
        {
            f.ImportCurrentPair(0);
            var p=Json(f.Svc.PreviewPreset(key));
            Must(p.GetProperty("items").GetArrayLength()==1 && p.GetProperty("change").GetInt32()==1 &&
                 p.GetProperty("items")[0].GetProperty("id").GetString()==f.Dc.Id &&
                 p.GetProperty("same").GetInt32()==1 && Ok(f.Svc.ApplyPreset(key,Token(p))) &&
                 f.Api.Ops.SequenceEqual(["DC:0","publish"]) && f.Claims[f.Dc.Id].Prior==WindowsOptimizePower.Value(Plan,2) &&
                 !f.Claims.ContainsKey(f.Ac.Id),"already matching AC excluded from moves; no duplicate write or false receipt");
            f.Print("current preset one slot matches, only DC writes",ref tests);
        }
        using (var f=new PairFixture("pcie-link",1,2))
        {
            f.ImportCurrentPair(0);
            f.Api.ReadBattery=false;
            var p=Json(f.Svc.PreviewPreset(key));
            Must(Ok(p) && p.GetProperty("change").GetInt32()==1 && p.GetProperty("skip").GetInt32()==1 &&
                 p.GetProperty("items")[0].GetProperty("id").GetString()==f.Ac.Id && f.Api.Ops.Count==0,
                 "unknown DC explicitly skipped before consent, available AC remains independent");
            var got=Json(f.Svc.ApplyPreset(key,Token(p)));
            Must(Ok(got) && got.GetProperty("applied").GetInt32()==1 && got.GetProperty("skip").GetInt32()==1 &&
                 f.Slot(false)==0 && f.Slot(true)==2 && f.Api.Ops.SequenceEqual(["AC:0","publish"]),
                 "confirmed readable AC only; no hidden fallback DC write");
            f.Print("current preset unknown DC skip shown and preserved",ref tests);
        }
    }

    private sealed class PairFixture : IDisposable
    {
        private readonly Fixture _dir = new();
        internal readonly Setting Ac;
        internal readonly Setting Dc;
        internal readonly Plans Api;
        internal readonly Host Desktop;
        internal readonly WindowsOptimizeService Svc;
        internal long Now;
        internal PairFixture(string id, uint ac, uint dc, uint max=2)
        {
            Ac=ById["power."+id+".plugged"];
            Dc=ById["power."+id+".battery"];
            Api=new(Ac.Power!,Dc.Power!,ac,dc,max);
            Desktop=new(Api);
            Svc=new WindowsOptimizeService(Desktop,_dir.Store,() => Now);
        }
        internal Dictionary<string,PreferenceReceipt> Claims => _dir.Store.Read(Desktop.Desktop().Account).Claims;
        internal string Path => System.IO.Path.Combine(_dir.LocalPath,"WindowsPreferences","power-pair-last.json");
        internal void ImportCurrentPair(uint goal)
        {
            var file=System.IO.Path.Combine(_dir.AppPath,"pair-fixture.mtcfg");
            File.WriteAllText(file,JsonSerializer.Serialize(new {schema="MaxTool.WindowsPreferences/1",items=new[]{
                new {id=Ac.Id,value=goal.ToString()}, new {id=Dc.Id,value=goal.ToString()}}}));
            Must(Ok(Svc.ImportPreset(file)) && Api.Ops.Count==0,"import only previews later; no host writes");
        }
        internal uint Slot(bool dc) => Api.Get(Plan,dc?Dc.Power!:Ac.Power!);
        internal int Position(uint value) => Array.FindIndex(Desktop.Read(Ac).Options,c=>c.Value==WindowsOptimizePower.Value(Plan,value));
        internal JsonElement Preview(uint value)
        {
            var states=Json(Svc.GetAllStates()).GetProperty("states");
            return Json(Svc.PreviewItem(Ac.Id,Position(value),false,Observation(states,Ac.Id),true,Observation(states,Dc.Id)));
        }
        internal object Apply(uint value,string token) => Svc.ApplyState(Ac.Id,Position(value),token,true);
        internal object Restore(bool dc)
        {
            var id=(dc?Dc:Ac).Id;
            var states=Json(Svc.GetAllStates()).GetProperty("states");
            return Svc.RevertItem(id,Token(Json(Svc.PreviewItem(id,-1,true,Observation(states,id)))));
        }
        internal void CheckPersistedOriginal(bool dc,uint prior,uint requested)
        {
            var id=(dc?Dc:Ac).Id;
            if (prior==requested) Must(!Claims.ContainsKey(id),"no ownership claim for a skipped slot");
            else
            {
                var item=Claims[id];
                Must(item.Verified && item.Prior==WindowsOptimizePower.Value(Plan,prior) &&
                     item.Target==WindowsOptimizePower.Value(Plan,requested),"prior and target persisted per slot");
            }
        }
        internal JsonDocument Document() => JsonDocument.Parse(File.ReadAllBytes(Path));
        internal bool LogMatches(JsonDocument log,bool dc,uint prior,uint requested,uint? after,uint? final,bool restored)
        {
            var row=log.RootElement.GetProperty("details").GetProperty("slots").EnumerateArray()
                .Single(s=>s.GetProperty("id").GetString()==(dc?Dc:Ac).Id);
            return Number(row,"prior")==prior && Number(row,"requested")==requested &&
                Number(row,"readback")==after && Number(row,"final")==final && row.GetProperty("restored").GetBoolean()==restored;
        }
        internal void Print(string s,ref int n) { Console.WriteLine($"PAIR boundary #{++n}: {s}; adapter=fake."); }
        public void Dispose()=>_dir.Dispose();
    }

    private sealed class Plans : WindowsOptimizePower.ISchemeApi
    {
        private readonly Dictionary<(Guid,WindowsOptimizePower.Rule),uint> _slots = new();
        internal readonly List<string> Ops=[];
        internal readonly uint Max;
        private readonly WindowsOptimizePower.Rule _ac, _dc;
        internal Guid ActivePlan=Plan;
        internal int Activations;
        internal bool ReadBattery=true;
        internal bool BatteryReadable=true, BlockBatterySlot, OldEnergySaver=true;
        internal bool RecognizedWifi=true, ReorderedWirelessSchema;
        internal Func<bool,uint,bool>? FailWrite;
        internal Func<int,bool>? FailActivate;
        internal Plans(WindowsOptimizePower.Rule ac,WindowsOptimizePower.Rule dc,uint a,uint d,uint max)
        {
            _ac=ac;_dc=dc;Max=max;
            Put(Plan,ac,a); Put(Plan,dc,d); Put(Other,ac,0); Put(Other,dc,1);
        }
        internal bool OtherSlotsIntact => Get(Other,_ac)==0 && Get(Other,_dc)==1;
        internal uint Get(Guid plan,WindowsOptimizePower.Rule row) => _slots[(plan,row)];
        internal void Put(Guid plan,WindowsOptimizePower.Rule row,uint value)=>_slots[(plan,row)]=value;
        public Guid Active()=>ActivePlan;
        public string Label(Guid scheme)=>"synthetic";
        public bool CanEdit(WindowsOptimizePower.Rule row)=>!row.Battery || !BlockBatterySlot;
        public bool HasReadableBattery()=>BatteryReadable;
        public bool SupportsLegacyEnergySaver()=>OldEnergySaver;
        public bool HasRecognizedWirelessInterface()=>RecognizedWifi;
        public bool WirelessDefinitionMatches(WindowsOptimizePower.Rule row) =>
            row.RequiresWireless && Max==3 && Enumerable.Range(0,WifiRegistryBytes.Length).All(i=>
                WindowsOptimizePower.RecognizeWirelessChoice((uint)i,3,16,
                    new Guid(Convert.FromHexString(WifiRegistryBytes[(i+(ReorderedWirelessSchema?1:0))%WifiRegistryBytes.Length]))));
        public bool DefinesChoice(WindowsOptimizePower.Rule row,uint index)=> index<=Max;
        public bool TryRead(Guid scheme,WindowsOptimizePower.Rule row,out uint value)=>
            _slots.TryGetValue((scheme,row),out value) && (!row.Battery || ReadBattery);
        public bool TryWrite(Guid scheme,WindowsOptimizePower.Rule row,uint value)
        {
            Must(scheme==ActivePlan,"native call must not target a known different active plan");
            Ops.Add((row.Battery?"DC:":"AC:")+value);
            if (FailWrite?.Invoke(row.Battery,value)==true) return false;
            Put(scheme,row,value);
            return true;
        }
        public bool Activate(Guid scheme)
        {
            Must(scheme==ActivePlan,"publish cannot switch plans to make stale confirmation work");
            Ops.Add("publish");
            Activations++;
            return FailActivate?.Invoke(Activations)!=true;
        }
    }

    private sealed class Host(Plans api) : IWindowsPreferenceHost
    {
        private readonly WindowsOptimizePower.Coordinator _power = new(api);
        public PreferenceDesktop Desktop()=>new("fake-pair",1,1,1);
        public PreferenceReading Read(Setting setting)=>setting.Kind==Argument.SchemeValue
            ? _power.Read(setting) : new("",[],"fixture unsupported");
        public bool Request(Setting s,string expected,string value,PreferenceDesktop desktop)=>
            desktop==Desktop() && _power.Request(s,expected,value);
        public bool StagePower(Setting s,string expected,string value,PreferenceDesktop desktop)=>
            desktop==Desktop() && _power.Stage(s,expected,value);
        public bool PublishPowerPair(Setting ac,Setting dc,string a,string d,PreferenceDesktop desktop)=>
            desktop==Desktop() && _power.PublishPair(ac,dc,a,d);
        public bool PageAvailable(string id)=>false;
        public void OpenPage(string id)=>throw new NotSupportedException();
    }

    private static JsonElement Json(object x)=>x is JsonElement je ? je : JsonSerializer.SerializeToElement(x);
    private static bool Ok(object x,bool expectPair=false) =>
        Json(x).GetProperty("ok").GetBoolean() && (!expectPair || Json(x).GetProperty("paired").GetBoolean());
    private static string Token(JsonElement preview)=>preview.GetProperty("token").GetString()!;
    private static string Observation(JsonElement st,string id)=>st.GetProperty(id).GetProperty("observation").GetString()!;
    private static string Choice(JsonElement slot,string which)=>slot.GetProperty(which).GetString()!.Split(" · ")[0];
    private static string? Outcome(JsonDocument log)=>log.RootElement.GetProperty("details").GetProperty("outcome").GetString();
    private static bool ActivationRequested(JsonDocument log)=>log.RootElement.GetProperty("details").GetProperty("activationRequested").GetBoolean();
    private static uint? Number(JsonElement row,string name)=>row.GetProperty(name).ValueKind==JsonValueKind.Null ? null : row.GetProperty(name).GetUInt32();
    private static void Must(bool enough,string reason)
    {
        if (!enough) throw new InvalidOperationException(reason);
    }
}
