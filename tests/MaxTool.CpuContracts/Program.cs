using System.Text.Json;
using MaxTool.Core.Scheduling;

// Only operate on new synthetic files. Never call Service.Save/Sync, registry or process APIs.
var root = Directory.CreateTempSubdirectory("MaxToolCpuContracts-");
var checks = 0;
var failures = 0;
void Require(bool ok, string description)
{
    checks++;
    if (!ok) throw new InvalidOperationException(description);
}
void Run(string name, Action test)
{
    try
    {
        test();
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.Error.WriteLine($"[FAIL] {name}: {ex}");
    }
}
(string Folder, string File) Fixture(string name, string document)
{
    var dir = root.CreateSubdirectory(name);
    var file = Path.Combine(dir.FullName, "cpu-schedules.json");
    File.WriteAllText(file, document);
    return (dir.FullName, file);
}

foreach (var version in new[] { -1, 0, 1, 2, 3 })
{
    Run($"old document v{version} (-1 = absent), retained settings and archive", () =>
    {
        string prefix = version < 0 ? "" : $"\"Version\":{version},";
        var (dir, file) = Fixture($"old-{version}", "{" + prefix + """
            "AutoImport":false, "MembershipRevision":9,
            "Games":{"Case-A":{"priorityClass":"high","coreRangeOn":true,"coreCpus":[0,7],
                      "renderAffinityOn":true,"affinityMode":"manual","affinityPhysicalCpus":[0],
                      "fullCoreAvoid":true,"futureFlag":{"key":77}}},
            "ExcludedGameIds":["Case-B"],"ArchivedGames":{"Case-B":{"priorityClass":"low","archiveTag":42}},
            "untouched":["keep"]}
            """);
        var before = File.ReadAllBytes(file);
        var service = new CpuSchedulerService(dir);
        Require(service.Store.IsReadable && !service.AutoImport, "read old document without defaults");
        Require(File.ReadAllBytes(file).SequenceEqual(before), "read operation must not rewrite old bytes");
        var cfg = service.Get("case-a")!;
        Require(cfg.PriorityClass == "high" && cfg.FullCoreAvoid && cfg.CoreCpus.SequenceEqual(new[] { 0, 7 }),
                "decode old profile");
        Require(service.Store.IsExcluded("CASE-b") && service.Get("case-b") is null, "old exclusions");
        Require(!service.ChangeGameMembership("Case-A", true, 9, _ => false).Ok, "running game is protected");
        Require(File.ReadAllBytes(file).SequenceEqual(before), "blocked operation must not migrate");
        cfg.PriorityClass = "normal";
        Require(service.Store.Save("Case-A", cfg, 8).Ok, "explicit migration");
        var reloaded = new CpuSchedulerService(dir);
        Require(reloaded.Get("CASE-A")?.PriorityClass == "normal", "new store reads updated profile");
        var revision = reloaded.Store.MembershipRevision;
        Require(reloaded.ChangeGameMembership("Case-B", false, revision, _ => true).Ok, "restore archived profile");
        Require(reloaded.Get("Case-B")?.PriorityClass == "low", "old archive remains intact");
        Require(!reloaded.ChangeGameMembership("Case-A", true, revision, _ => true).Ok, "stale action rejected");
        Require(reloaded.ChangeGameMembership("Case-A", true, reloaded.Store.MembershipRevision, _ => true).Ok,
                "exclude configured game");
        Require(reloaded.Get("Case-A") is null && !reloaded.Store.Save("Case-A", cfg, 8).Ok,
                "excluded game cannot be silently added back");
        var again = new CpuSchedulerService(dir);
        Require(again.ChangeGameMembership("Case-A", false, again.Store.MembershipRevision, _ => true).Ok,
                "restore after restart");
        Require(again.Get("case-A")?.FullCoreAvoid == true, "render option survives archive");
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        var doc = json.RootElement;
        Require(doc.GetProperty("untouched")[0].GetString() == "keep", "preserve root extension");
        var games = doc.GetProperty("games");
        Require(games.GetProperty("Case-A").GetProperty("futureFlag").GetProperty("key").GetInt32() == 77,
                "preserve nested profile extension");
        Require(games.GetProperty("Case-B").GetProperty("archiveTag").GetInt32() == 42,
                "preserve archive extension");
    });
}

var invalid = new Dictionary<string, string> {
    ["broken"] = "{",
    ["future"] = """{"version":99999,"games":{}}""",
    ["ambiguous-field"] = """{"version":3,"Version":3,"games":{}}""",
    ["ambiguous-id"] = """{"version":3,"games":{"Demo":{},"demo":{}}}""",
    ["ambiguous-profile"] = """{"games":{"Demo":{"priorityClass":"low","PriorityClass":"high"}}}""",
    ["bad-shape"] = """{"games":[{}]}"""
};
foreach (var (name, content) in invalid)
{
    Run($"do not overwrite: {name}", () =>
    {
        var (dir, file) = Fixture(name, content);
        var original = File.ReadAllBytes(file);
        var store = new CpuScheduleStore(dir);
        Require(!store.IsReadable, "invalid file was accepted");
        Require(!store.Save("Demo", new(), 8).Ok, "write accepted");
        Require(!store.TrySetAutoImport(false), "auto-import accepted");
        Require(original.SequenceEqual(File.ReadAllBytes(file)), "old file changed on failure");
    });
}

Run("stale writer and object isolation", () =>
{
    var (dir, file) = Fixture("race", """{"version":3,"games":{"x":{"priorityClass":"low"}}}""");
    var left = new CpuScheduleStore(dir);
    var right = new CpuScheduleStore(dir);
    var changed = left.Get("x")!;
    changed.PriorityClass = "high";
    Require(left.Get("x")!.PriorityClass == "low", "Get must not return a writable reference");
    Require(left.Save("x", changed, 8).Ok, "first writer failed");
    var bytes = File.ReadAllBytes(file);
    Require(!right.Save("x", right.Get("x")!, 8).Ok, "stale writer accepted");
    Require(bytes.SequenceEqual(File.ReadAllBytes(file)), "stale writer changed disk");
});

Run("locked source survives migration failure", () =>
{
    var (dir, file) = Fixture("locked", """{"version":1,"games":{"x":{"priorityClass":"low"}}}""");
    var store = new CpuScheduleStore(dir);
    var bytes = File.ReadAllBytes(file);
    var changed = store.Get("x")!;
    changed.PriorityClass = "high";
    using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        Require(!store.Save("x", changed, 8).Ok, "locked target overwritten");
    Require(bytes.SequenceEqual(File.ReadAllBytes(file)), "locked source changed");
    Require(new CpuScheduleStore(dir).Get("x")!.PriorityClass == "low", "could not reopen original profile");
});

Run("non-adjacent SMT, unavailable processors and full-core avoidance", () =>
{
    var topology = CpuTopology.FromCpuSets(new CpuLogicalProcessor[] {
        new(0,0,0,101), new(0,7,0,102), new(0,1,1,103), new(0,3,1,104),
        new(0,5,2,105), new(0,6,3,106), new(0,2,4,107,Available:false)
    });
    var cfg = new CpuScheduleSettings {
        CoreRangeOn = true, CoreCpus = [0,1,7], RenderAffinityOn = true,
        AffinityMode = "manual", AffinityPhysicalCpus = [0], FullCoreAvoid = true
    };
    var reason = topology.Plan(cfg, topology.SystemMask, out var plan);
    Require(reason is null, $"cannot plan: {reason}");
    Require(plan.ProcessMask == 131 && plan.RenderMask == 129 && plan.AvoidMask == 2, "incorrect SMT masks");
    Require(topology.Plan(cfg, 3, out _) is not null, "bypassed process restrictions");
    cfg.CoreCpus = [0, 7];
    Require(topology.Plan(cfg, topology.SystemMask, out _) is not null, "empty avoidance mask accepted");
    cfg.CoreCpus = [0, 2, 7];
    Require(topology.Plan(cfg, topology.SystemMask, out _) is not null, "unavailable CPU selected");
});

Run("logical bit 63 does not alias CPU 0", () =>
{
    var topology = CpuTopology.FromCpuSets(new CpuLogicalProcessor[] { new(0,0,0,1), new(0,63,1,2) });
    Require(topology.MaskOf(new[] { 63 }) == long.MinValue, "bit 63 lost");
    Require(topology.CpusOfMask(long.MinValue).SequenceEqual(new[] { 63 }), "sign bit counted incorrectly");
    var reason = topology.Plan(new() { CoreRangeOn = true, CoreCpus = [63] }, topology.SystemMask, out var plan);
    Require(reason is null && plan.ProcessMask == long.MinValue, $"sign-bit plan failed: {reason}");
});
Run("reject cross-group flattening", () =>
{
    var topology = CpuTopology.FromCpuSets(new CpuLogicalProcessor[] { new(0,0,0,1), new(1,0,0,2) });
    Require(!topology.CanSetAffinity, "multiple processor groups collapsed");
    Require(topology.Plan(new() { CoreRangeOn = true, CoreCpus = [0] }, -1, out _) is not null,
            "ambiguous logical CPU flattened");
});

Run("MT-12: failed topology detection reports invalid topology instead of fabricating 1-core CPU", () =>
{
    bool threwEmpty = false;
    try { _ = CpuTopology.FromCpuSets(Array.Empty<CpuLogicalProcessor>()); }
    catch (InvalidDataException) { threwEmpty = true; }
    Require(threwEmpty, "empty CpuSets must still throw InvalidDataException");

    var failedTopo = new CpuTopology { CpuName = "Mock Failed CPU", LogicalCount = 8 };
    Require(!failedTopo.IsDetected && failedTopo.PhysicalCoreCount == 0, "failed topology must be marked undetected");
    var eff = CoreParkingService.AnalyzeEfficiencyClasses(failedTopo);
    Require(!eff.IsHybrid && eff.PCores == 0 && eff.ECores == 0, "undetected topology must not fabricate 1 P-core");
    var svc = new CoreParkingService();
    var dto = svc.BuildTopologyDto(failedTopo, includeLiveParking: false);
    Require(!dto.TopologyValid && dto.TotalPhysicalCores == 0 && dto.PCoreCount == 0, "BuildTopologyDto must set TopologyValid=false");
    var plan = CoreParkingService.ComputeTargetPercentages(dto, 4, 0, 0, "custom");
    Require(!plan.Ok, "ComputeTargetPercentages must reject invalid topology");

    var realSingleCore = CpuTopology.FromCpuSets(new CpuLogicalProcessor[] { new(0, 0, 0, 1) });
    Require(realSingleCore.IsDetected && realSingleCore.PhysicalCoreCount == 1, "real 1-core CPU must remain detected");
    var singleDto = svc.BuildTopologyDto(realSingleCore, includeLiveParking: false);
    Require(singleDto.TopologyValid && singleDto.TotalPhysicalCores == 1, "real 1-core CPU must have TopologyValid=true");
    var singlePlan = CoreParkingService.ComputeTargetPercentages(singleDto, 1, 0, 0, "all");
    Require(singlePlan.Ok && singlePlan.TargetCoresOrEPct == 100, "real 1-core CPU must remain supported");
});

Run("NEW-02 & NEW-07: hybrid E-core 0/1/2/3/4 mapping and eco_6/battery_4 budget enforcement", () =>
{
    Require(CoreParkingService.ECoresToPercent(0, 4) == 0, "0 E-core -> 0%");
    Require(CoreParkingService.ECoresToPercent(1, 4) == 25, "1 E-core -> 25% (not clamped to 2)");
    Require(CoreParkingService.ECoresToPercent(2, 4) == 50, "2 E-core -> 50%");
    Require(CoreParkingService.ECoresToPercent(3, 4) == 75, "3 E-core -> 75%");
    Require(CoreParkingService.ECoresToPercent(4, 4) == 100, "4 E-core -> 100%");
    Require(CoreParkingService.PercentToECores(0, 4) == 0 && CoreParkingService.PercentToECores(25, 4) == 1, "25% -> 1 E-core");

    var hybrid8P4E = new CoreParkingTopologyDto
    {
        TopologyValid = true,
        TotalPhysicalCores = 12,
        TotalLogicalProcessors = 20,
        IsHybrid = true,
        PCoreCount = 8,
        ECoreCount = 4
    };
    var oneE = CoreParkingService.ComputeTargetPercentages(hybrid8P4E, 0, 8, 1, "custom");
    Require(oneE.Ok && oneE.TargetPPct == 100 && oneE.TargetCoresOrEPct == 25, "custom 8P+1E must write 25% E-core");

    var eco6 = CoreParkingService.ComputeTargetPercentages(hybrid8P4E, 6, 0, 0, "eco_6");
    Require(eco6.Ok && eco6.TargetPPct == 50 && eco6.TargetCoresOrEPct == 50, "eco_6 on 8P+4E must allocate 4P(50%)+2E(50%)=6 cores");

    var bat4 = CoreParkingService.ComputeTargetPercentages(hybrid8P4E, 4, 0, 0, "battery_4");
    Require(bat4.Ok && bat4.TargetPPct == 25 && bat4.TargetCoresOrEPct == 50, "battery_4 on 8P+4E must allocate 2P(25%)+2E(50%)=4 cores");

    var overBudget = CoreParkingService.ComputeTargetPercentages(hybrid8P4E, 6, 6, 2, "custom");
    Require(!overBudget.Ok, "custom P+E exceeding maxCores budget must be rejected");
});

Run("NEW-08: core parking rollback verifies readback and retains retryable pending state on partial failure", () =>
{
    var svc = new CoreParkingService();
    var scheme = Guid.NewGuid();
    var hybrid = new CoreParkingTopologyDto
    {
        TopologyValid = true,
        TotalPhysicalCores = 12,
        TotalLogicalProcessors = 20,
        IsHybrid = true,
        PCoreCount = 8,
        ECoreCount = 4
    };
    var store = new Dictionary<Guid, uint>
    {
        [CoreParkingService.CpMinCoresGuid] = 100,
        [CoreParkingService.CpMaxCoresGuid] = 100,
        [CoreParkingService.CpMinCores1Guid] = 100,
        [CoreParkingService.CpMaxCores1Guid] = 100
    };
    bool failMinRollback = true;
    bool ReadSim(Guid s, Guid k, bool dc, out uint v) => store.TryGetValue(k, out v);
    bool WriteSim(Guid s, Guid k, bool dc, uint v)
    {
        // Fail initial write of P-core min (50%) to trigger rollback, and fail restoring E-core min back to 100%
        if (k == CoreParkingService.CpMinCores1Guid && v == 50) return false;
        if (failMinRollback && k == CoreParkingService.CpMinCoresGuid && v == 100) return false;
        store[k] = v;
        return true;
    }

    var failedRollback = svc.ApplySchemeValuesCore(scheme, isDc: true, hybrid, targetPPct: 50, targetCoresOrEPct: 25, ReadSim, WriteSim, _ => true);
    Require(!failedRollback.Ok && failedRollback.HasPendingRollback, "failed rollback must flag HasPendingRollback=true");
    Require(!failedRollback.Message.Contains("已自动恢复原设置") && failedRollback.Message.Contains("自动恢复未完成"),
            "failed rollback must never falsely claim automatic recovery");
    Require(failedRollback.UnrestoredSlots.Any(s => s.Contains("E核下限") && s.Contains("25%") && s.Contains("100%")),
            "failed rollback must report exact unrestored slot");

    // Now allow full writes and verify pending rollback clears on subsequent verified apply
    var okApply = svc.ApplySchemeValuesCore(scheme, isDc: true, hybrid, targetPPct: 75, targetCoresOrEPct: 50,
        ReadSim, (s, k, dc, v) => { store[k] = v; return true; }, _ => true);
    Require(okApply.Ok && !okApply.HasPendingRollback && okApply.UnrestoredSlots.Length == 0,
            "verified apply must clear pending rollback state");
});

Run("G1aRound2: H05 & STT01 owned-state compensation", () => G1aRound2.Run(Require));
Run("IT01Round2: completed lease admission receipt", () => IT01Round2.Run(Require));

Console.WriteLine($"Synthetic CPU contracts: checks={checks}; failed cases={failures}");
return failures == 0 ? 0 : 1;
