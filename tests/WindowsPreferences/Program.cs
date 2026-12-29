using System.Text.Json;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

// The production coordinator and disk protocol run against a fake desktop.
// No DesktopPreferences instance is created. No installed data is opened.
internal static class Program
{
    private const string Wheel = "wheel.vertical", Delay = "keys.repeat-delay", Menu = "native.ui.menu-animation",
        Plan = "native.power.active-plan", Drag = "window.drag-content";
    private static int _checks;

    public static void Main(string[] args)
    {
        if (args is ["--probe-readonly"])
        {
            Probe();
            return;
        }
        if (args is ["--probe-system-battery"])
        {
            Console.WriteLine("GetSystemPowerStatus (read only): known readable battery = " +
                (WindowsOptimizePower.ReadableSystemBattery() ? "yes" : "no or unknown"));
            return;
        }
        if (args is ["--probe-private-appearance-hive"])
        {
            PrivateAppearanceHiveChecks.Run();
            return;
        }
        if (args is ["--verify-b02-private"])
        {
            PrivateAppearanceHiveChecks.Run(batch2:true);
            return;
        }
        if (args is ["--verify-b05-private"])
        {
            B05PrivateChecks.Run();
            return;
        }
        if (args is ["--verify-b06-private"])
        {
            B06PrivateChecks.Run();
            return;
        }
        if (args is ["--verify-b07-private"])
        {
            B07PrivateChecks.Run();
            return;
        }
        if (args is ["--verify-b08-private"])
        {
            B08PrivateChecks.Run();
            return;
        }
        if (args is ["--verify-b09-private"])
        {
            B09PrivateChecks.Run();
            return;
        }
        if (args is ["--verify-machine-profile-private"])
        {
            MachineProfileChecks.Run();
            return;
        }
        if (args is ["--verify-b10-private"])
        {
            MachineProfileChecks.Run();
            return;
        }
        if (args is ["--verify-b11-private"])
        {
            ScheduledTaskChecks.Run();
            return;
        }
        if (args is ["--verify-b12-private"])
        {
            GameTuningChecks.Run();
            return;
        }
        if (args is ["--verify-c01-private"])
        {
            MachineProfileChecks.Run();
            GameTuningChecks.Run();
            return;
        }
        if (args is ["--verify-c3-private"])
        {
            ExplorerNodeChecks.Run();
            return;
        }
        if (args is ["--verify-c02-private"])
        {
            MachineProfileChecks.Run();
            ExplorerNodeChecks.Run();
            C02PrivateChecks.Run();
            return;
        }
        if (args is ["--verify-game-read-real"])
        {
            GameTuningChecks.RunRealRead();
            return;
        }
        if (args is ["--verify-game-registry-real"])
        {
            GameTuningChecks.RunRealRegistry();
            return;
        }
        if (args is ["--verify-tasks-real"])
        {
            ScheduledTaskChecks.RunReal();
            return;
        }
        if (args is ["--verify-power-contracts"])
        {
            PowerContractChecks.Run();
            return;
        }
        if (args is ["--verify-modern-energy"])
        {
            ModernEnergyChecks.Run();
            return;
        }
        if (args is ["--verify-modern-energy-live"])
        {
            try { ModernEnergyChecks.RunLive(); }
            catch (Exception error) { Console.WriteLine("FAIL live: " + error.Message); Environment.ExitCode = 1; }
            return;
        }
        if (args is ["--verify-b03-private-appearance"])
        {
            B03AppearanceHiveChecks.Run();
            return;
        }
        if (args is ["--verify-power-pair"])
        {
            PowerPairChecks.Run();
            return;
        }
        if (args is ["--verify-r24-parity"])
        {
            R24ParityChecks.Run();
            return;
        }
        if (args.Length != 0) throw new ArgumentException("Use no arguments for isolated tests.");
        G3Round2Checks.Run();
        G3Round2ReceiptChecks();
        using var world = new Fixture();
        var host = world.Host;
        var service = world.Service();
        var isolated = new WindowsOptimizeService(world.LocalPath, isolated: true);
        Check(!Ok(isolated.GetAllStates()) && !Ok(isolated.CapturePreset("current", "")) &&
              !Ok(isolated.ApplyState(Menu, 0, "none")) && !Directory.Exists(world.LocalPath),
            "Verify mode never reads live settings or creates user data");
        var initial = State(service, Wheel);
        Check(!Directory.Exists(world.LocalPath), "Observation does not create a preferences directory");
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "WebUI", "optimize-catalog.json")));
        var items = json.RootElement.GetProperty("items").EnumerateArray().ToDictionary(i => Str(i, "id"));
        Check(items.Count == Rows.Length + Links.Count && Links.Values.Distinct().Count() == Links.Count,
            $"Catalog: {Rows.Length} native settings, {Links.Count} unique navigation entries");
        Check(Rows.All(r => items.TryGetValue(r.Id, out var item) && Str(item, "name") == r.Name &&
            Str(item, "control") == r.Control) &&
            Links.All(l => Str(items[l.Key], "control") == "link" &&
                (l.Value.StartsWith("ms-settings:", StringComparison.Ordinal) || l.Value.StartsWith("control:Microsoft.", StringComparison.Ordinal))),
            "Compiled native IDs, controls and WebUI labels agree");
        var spi = Rows.Where(r => r.Kind is Argument.Ui or Argument.Pv or Argument.Animation or Argument.MouseAccel or Argument.AccessKey).ToArray();
        Check(spi.Select(r => r.Set).Distinct().Count() == spi.Length &&
              Rows.Where(r => r.Power != null).Select(r => r.Power).Distinct().Count() == Rows.Count(r => r.Power != null),
            "No duplicate SPI actions or plan/AC/DC slot targets");
        var control = DesktopPreferences.NavigationCommand("native.settings.power-buttons");
        var uri = DesktopPreferences.NavigationCommand("native.settings.app-camera");
        Check(!control.UseShellExecute && control.FileName.EndsWith("control.exe",StringComparison.OrdinalIgnoreCase) &&
            control.ArgumentList.SequenceEqual(new[] { "/name", "Microsoft.PowerOptions", "/page", "pageGlobalSettings" }) &&
            uri.UseShellExecute && uri.FileName == "ms-settings:privacy-webcam" && string.IsNullOrEmpty(uri.Arguments) &&
            Links.Keys.All(id => DesktopPreferences.NavigationCommand(id).FileName.Length > 0),
            "Navigation builds only fixed system requests; no browser or process was started");
        Check(!Ok(service.OpenSettings("ms-settings:other")) && host.Opened == null &&
            Ok(service.OpenSettings("native.settings.game-mode")) && host.Opened == "native.settings.game-mode" &&
            host.Writes == 0, "Navigation accepts only a built-in key and never sets preferences");
        host.HiddenPage = "native.settings.graphics-defaults";
        Check(!Ok(service.OpenSettings(host.HiddenPage)) && host.Opened == "native.settings.game-mode" &&
            State(service, host.HiddenPage).GetProperty("unsupported").ValueKind == JsonValueKind.String,
            "Unavailable page is reported and never dispatched");
        foreach (var row in Rows.Where(row => !row.Machine))
        {
            var first = host.Values[row.Id];
            var available = host.Options(row);
            var choice = available.Select(c => c.Value).ToList().FindIndex(v => v != first);
            string expected = available[choice].Value;
            int beforeRow = host.Writes;
            var token = Offer(service, row.Id, choice);
            Must(host.Writes == beforeRow && host.Values[row.Id] == first, "preview must be read-only " + row.Id);
            Must(!Ok(service.ApplyState(row.Id, choice, "unconfirmed")) && host.Writes == beforeRow, "require token " + row.Id);
            Must(Ok(service.ApplyState(row.Id, choice, token)), "apply " + row.Id);
            string observed = host.Read(row).Raw;
            Must(observed == expected, "value " + row.Id);
            Must(!Ok(service.ApplyState(row.Id, choice, token)), "reuse " + row.Id);
            var restarted = world.Service();
            var restore = Offer(restarted, row.Id, -1);
            string drift = available.FirstOrDefault(c => c.Value != first && c.Value != expected)?.Value ?? "outside-known-state";
            host.Values[row.Id] = drift;
            Must(!Ok(restarted.RevertItem(row.Id, restore)) && host.Writes == beforeRow + 1, "external change preserved " + row.Id);
            host.Values[row.Id] = expected; // external observer puts it back, not an app setter
            Must(Ok(restarted.RevertItem(row.Id, Offer(restarted, row.Id, -1))), "restore " + row.Id);
            string restored = host.Read(row).Raw;
            Must(restored == first && host.Writes == beforeRow + 2, "rollback " + row.Id);
            Console.WriteLine($"ROW {row.Id} preview/confirmation=pass; expected={expected}; simulated-readback={observed}; external-drift=no-write; restored={restored}");
        }
        Check(host.Writes == Rows.Count(row=>!row.Machine) * 2, "Each personal native row applies, rejects replay and restores exactly after restart; machine rows require separate fixtures");

        host.Values[Wheel] = "0";
        ApplyAndUndo(service, host, Wheel, 30);
        host.Values[Wheel] = "4294967295";
        ApplyAndUndo(service, host, Wheel, 2);
        host.Values[Wheel] = "100";
        ApplyAndUndo(service, host, Wheel, 29);
        host.Values[Wheel] = "101";
        Check(!State(service, Wheel).GetProperty("canApply").GetBoolean(),
            "Vertical wheel: zero, page and 100 restored; 101 read-only");
        host.Values[Wheel] = "3";
        host.Values[Delay] = "4";
        Check(!State(service, Delay).GetProperty("canApply").GetBoolean(), "Only four repeat-delay levels");
        host.Values[Delay] = "1";
        const string hover = "native.input.mouse-hover-default-ms";
        host.Values[hover] = "51";
        ApplyAndUndo(service, host, hover, 0);
        host.Values[hover] = "2050";
        Check(!State(service, hover).GetProperty("canApply").GetBoolean(), "Custom hover baseline restored or retained read-only");
        host.Values[hover] = "400";
        host.Values[Drag] = "2";
        Check(!State(service, Drag).GetProperty("canApply").GetBoolean(), "Non-canonical BOOL is not normalized or overwritten");
        host.Values[Drag] = "1";
        int before = host.Writes;
        var stale = Offer(service, Delay, 0);
        host.Values[Delay] = "2";
        Check(!Ok(service.ApplyState(Delay, 0, stale)) && host.Writes == before, "Stale source does not write");
        host.Values[Delay] = "1";
        var other = Offer(service, Wheel, 0);
        var firstOffer = Offer(service, Delay, 0);
        var fresh = Offer(service, Delay, 0);
        Check(!Ok(service.ApplyState(Delay, 0, firstOffer)) && !Ok(service.ApplyState(Wheel, 0, fresh)) &&
              Ok(service.ApplyState(Delay, 0, fresh)) && Ok(service.ApplyState(Wheel, 0, other)),
              "Replacement and cross-key tokens cannot authorize writes; peer offer survives");
        var oldUndo = Offer(service, Delay, -1);
        var peer = world.Service();
        Must(Ok(peer.RevertItem(Delay, Offer(peer, Delay, -1))), "peer restore");
        Must(Ok(peer.ApplyState(Delay, 0, Offer(peer, Delay, 0))), "peer replacement");
        Check(!Ok(service.RevertItem(Delay, oldUndo)), "Same values, different receipt: reject stale undo");
        host.Values[Delay] = "2";
        Check(!State(service, Delay).GetProperty("canRevert").GetBoolean() &&
              Ok(service.RevertItem(Wheel, Offer(service, Wheel, -1))), "External changes held; independent rollback still works");
        host.Values[Delay] = "1";
        before = host.Writes;
        Check(Ok(service.RevertItem(Delay, Offer(service, Delay, -1))) && before == host.Writes, "External restoration retires receipt without a setter");
        var late = Offer(service, Menu, 1);
        world.Clock += 90_000;
        Check(!Ok(service.ApplyState(Menu, 1, late)), "Expiry during review blocks commit");
        var canceled = Offer(service, Menu, 1);
        var peerToken = Offer(service, Delay, 0);
        service.DismissPreview(canceled);
        Check(!Ok(service.ApplyState(Menu, 1, canceled)) && Ok(service.ApplyState(Delay, 0, peerToken)),
            "Explicit preview dismissal revokes exactly one key");
        Must(Ok(service.RevertItem(Delay, Offer(service, Delay, -1))), "restore peer");
        before = host.Writes;
        var closed = Offer(service, Menu, 1);
        service.InvalidatePreviews();
        Check(!Ok(service.ApplyState(Menu, 1, closed)), "Closing a view revokes its approvals");
        var unavailable = Offer(service, Menu, 1);
        host.Motion = false;
        Check(!Ok(service.ApplyState(Menu, 1, unavailable)) &&
              !State(service, Menu).GetProperty("canApply").GetBoolean() && State(service, Drag).GetProperty("canApply").GetBoolean(),
              "System motion is checked separately from ordinary drag preference");
        host.Motion = true;
        var switched = Offer(service, Menu, 1);
        host.Generation++;
        Check(!Ok(service.ApplyState(Menu, 1, switched)), "Shell session replacement rejects a pending request");
        var busy = Offer(service, Plan, 1);
        service.PowerPlanInUse = () => true;
        Check(!Ok(service.ApplyState(Plan, 1, busy)), "Active efficiency management prevents power switch");
        service.PowerPlanInUse = () => false;
        var remap = Offer(service, Plan, 1);
        Array.Reverse(host.Plans);
        Check(!Ok(service.ApplyState(Plan, 1, remap)) && before == host.Writes, "Plan order cannot redirect a confirmed selection");
        Array.Reverse(host.Plans);
        var locked = Offer(service, Delay, 0);
        using (world.Store.Acquire())
            Check(!Ok(service.ApplyState(Delay, 0, locked)) && before == host.Writes, "Exclusive storage claim must precede a native request");
        host.FailReadback = true;
        Check(!Ok(service.ApplyState(Delay, 0, Offer(service, Delay, 0))) &&
              !State(service, Delay).GetProperty("canRevert").GetBoolean(), "Unverified write stays pending and cannot force restore");
        host.FailReadback = false;
        host.Values[Delay] = "1";
        before = host.Writes;
        Check(Ok(service.RevertItem(Delay, Offer(service, Delay, -1))) && before == host.Writes, "Explicit recovery only after confirming original");
        Check(!Ok(service.PreviewItem(Delay, 1, false, Str(initial,"observation"))) &&
              !Ok(service.PreviewItem(Delay, 4, false, Str(State(service, Delay), "observation"))), "Reject invalid target and stale observation");
        var legacy = Path.Combine(world.AppPath, "data", "optimize-backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
        string old = """{"reg|HKEY_CURRENT_USER\\Control Panel\\Keyboard|KeyboardDelay":{"Kind":"String","Exists":true,"Value":"1"},"powerplan|old":{"Kind":"PowerPlan","Exists":true}}""";
        File.WriteAllText(legacy,old);
        Check(!State(service, Plan).GetProperty("canApply").GetBoolean() &&
              !State(service, Delay).GetProperty("canApply").GetBoolean() &&
              State(service, Wheel).GetProperty("canApply").GetBoolean() && File.ReadAllText(legacy) == old,
            "Read-only legacy alias protection leaves unrelated values usable");
        File.WriteAllText(legacy, "{");
        Check(!State(service, Wheel).GetProperty("canApply").GetBoolean() && File.ReadAllText(legacy) == "{", "Malformed legacy journal blocks rather than overwrites");
        File.Delete(legacy);
        string record = Path.Combine(world.LocalPath, "WindowsPreferences", "receipts.json");
        File.WriteAllText(record, """{"schema":"future","schema":"future"}""");
        Check(!State(service, Menu).GetProperty("canApply").GetBoolean() &&
              File.ReadAllText(record).Contains("future"), "Ambiguous or unknown receipts preserved");
        int groupFailures = 0;
        void RunGroup(string name, Action run)
        {
            try { run(); }
            catch (Exception ex)
            {
                groupFailures++;
                Console.Error.WriteLine($"[FAIL] {name}: {ex.Message}");
            }
        }
        RunGroup(nameof(TestPresets), TestPresets);
        RunGroup(nameof(TestScopedPreferences), TestScopedPreferences);
        RunGroup(nameof(TestPowerBackend), TestPowerBackend);
        RunGroup(nameof(TestWallpaperAndAccess), TestWallpaperAndAccess);
        RunGroup(nameof(TestUserAppearance), TestUserAppearance);
        RunGroup(nameof(ShellStateChecks), ShellStateChecks.Run);
        RunGroup(nameof(TestShellLegacyAliases), TestShellLegacyAliases);
        Console.WriteLine($"PASS {_checks} groups; groupFailures={groupFailures}; synthetic desktop only, zero real preference writes.");
        if (groupFailures > 0) Environment.ExitCode = 1;
    }

    // Separate, explicit and read-only. No application files or user profile
    // stores are loaded. Do not log account identifiers, plan names or values.
    private static void Probe()
    {
        var host = new DesktopPreferences();
        bool scope;
        try { _ = host.Desktop(); scope = true; }
        catch { scope = false; }
        int supported = 0, guarded = 0, unknown = 0;
        foreach (var item in Rows)
        {
            try
            {
                var read = host.Read(item);
                if (read.Guard != null || !item.Accepts(read.Raw, original: true)) guarded++;
                else supported++;
            }
            catch { unknown++; }
        }
        Console.WriteLine($"Read-only: desktop scope verified={scope}; supported={supported}, guarded={guarded}, unknown={unknown}; zero setters.");
        if (unknown != 0 || !scope) Environment.ExitCode = 2;
    }

    private static void TestPresets()
    {
        using var world = new Fixture();
        var service = world.Service();
        var host = world.Host;
        string old = Path.Combine(world.LocalPath, "presets", "current.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        File.WriteAllText(old, """{"items":[{"id":"oldonly","index":1}]}""");
        Check(Ok(service.CapturePreset("current","ignored")) && File.ReadAllText(old).Contains("oldonly") &&
              !Ok(service.ImportPreset(old)), "Legacy personal preset never replaced or applied");
        var path = Path.Combine(world.AppPath, "transfer.mtcfg");
        Check(Ok(service.ExportPreset("current", path)) && Ok(service.ImportPreset(path)) && host.Writes == 0 &&
              !File.ReadAllText(path).Contains("native.power.active-plan"), "Portable preset export and import without machine-specific plan or setters");
        string malformed = Path.Combine(world.AppPath, "bad.mtcfg");
        File.WriteAllText(malformed, """{"schema":"MaxTool.WindowsPreferences/1","items":[{"id":"command","value":"0"}]}""");
        Check(!Ok(service.ImportPreset(malformed)) && !Ok(service.ExportPreset("current",malformed)) && File.ReadAllText(malformed).Contains("command"),
            "Unknown import and overwrite fail closed");
        string Review(string id) => Str(Json(service.PreviewPreset(id)), "token");
        foreach (string id in new[]{Menu,"menu.selection-fade","window.combo-animation","window.tooltip-animation","window.transition-min-restore"})
            host.Values[id] = "1";
        // "recommended" now refers to the full handheld preset. Import the five-value fixture explicitly.
        Check(Ok(service.ImportPreset(Path.Combine(world.AppPath, "WebUI", "recommended-preset.json"))), "Imported motion fixture");
        var first = Review("current");
        host.Values[Menu] = "0";
        Check(!Ok(service.ApplyPreset("current",first)) && host.Writes == 0, "Changed preset target rejects entire stale preview");
        host.Values[Menu] = "1";
        int last = 0;
        Check(Ok(service.ApplyPreset("current", Review("current"), (n,_,_) => last=n)) && last == 5 && host.Writes == 5,
            "Approved five-item motion preset and truthful progress");
        Check(Ok(service.ApplyPreset("system-default", Review("system-default"))) && host.Writes == 10 &&
              host.Values[Menu] == "1", "Recovery preset uses the five recorded original values");
        host.FailAt = 12;
        var failed = Json(service.ApplyPreset("current",Review("current")));
        Check(!Ok(failed) && failed.GetProperty("applied").GetInt32()==1 && failed.GetProperty("remaining").GetInt32()==3 &&
              host.Writes==12, "Batch stops after an uncertain write and reports partial success");

        using var separate = new Fixture();
        var curatedService = separate.Service();
        var curatedHost = separate.Host;
        var listedPresets = Json(curatedService.ListPresets()).GetProperty("presets").EnumerateArray().ToArray();
        Check(!listedPresets.Any(p => Str(p, "id") == "legacy-compatible") && !Ok(curatedService.PreviewPreset("legacy-compatible")),
            "Retired legacy-compatible preset is absent and rejected");
        var balancedNamed = listedPresets.Single(p => Str(p, "id") == "rec-handheld-balanced");
        Check(balancedNamed.GetProperty("count").GetInt32() == 27 && balancedNamed.GetProperty("exists").GetBoolean(),
            "Curated handheld-balanced preset exposes its 27 verified items");
        curatedHost.Values["explorer.show-file-ext"] = "0";
        curatedHost.Values["menu.open-delay"] = "400";
        curatedHost.Values["power.display-idle.battery"] = WindowsOptimizePower.Value(FakeHost.A, 600);
        var balancedPreview = Json(curatedService.PreviewPreset("rec-handheld-balanced"));
        string token = Str(balancedPreview, "token");
        Check(curatedHost.Writes == 0 && !Ok(curatedService.ApplyPreset("rec-gaming-extreme", token)),
            "Curated preview is passive and its token cannot confirm a different preset");
        Check(Ok(curatedService.ApplyPreset("rec-handheld-balanced", token)) &&
            curatedHost.Values["explorer.show-file-ext"] == "1" &&
            curatedHost.Values["menu.open-delay"] == "100" &&
            curatedHost.Values["power.display-idle.battery"] == WindowsOptimizePower.Value(FakeHost.A, 300),
            "Curated handheld-balanced preset applies verified shell, UI and DC power targets");
        string undo = Str(Json(curatedService.PreviewPreset("system-default")), "token");
        Check(Ok(curatedService.ApplyPreset("system-default", undo)) &&
            curatedHost.Values["explorer.show-file-ext"] == "0" &&
            curatedHost.Values["menu.open-delay"] == "400" &&
            curatedHost.Values["power.display-idle.battery"] == WindowsOptimizePower.Value(FakeHost.A, 600),
            "Exact original shell, UI and DC power values restored");
        var portable = Path.Combine(separate.AppPath, "portable.mtcfg");
        Check(Ok(curatedService.CapturePreset("current", "")) && Ok(curatedService.ExportPreset("current", portable)),
            "Capture/export current explicit portable values succeeds");
        using var portableJson=JsonDocument.Parse(File.ReadAllText(portable));
        var actual=portableJson.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Check(actual.Length>0 && actual.All(item=>ById.TryGetValue(Str(item,"id"),out var setting) &&
                AcceptsPortableValue(setting,Str(item,"value"))) &&
            !File.ReadAllText(portable).Contains("locale.",StringComparison.Ordinal) &&
            !File.ReadAllText(portable).Contains(FakeHost.A.ToString(),StringComparison.OrdinalIgnoreCase) &&
            !Ok(curatedService.ExportPreset("legacy-compatible",portable)),
            "Portable backup has only typed values, no device-specific scheme ID or locale data; retired preset remains rejected");
        var portableBad=Path.Combine(separate.AppPath,"bad-portable.mtcfg");
        File.WriteAllText(portableBad,JsonSerializer.Serialize(new {schema="MaxTool.WindowsPreferences/1",items=new[]{new {id="taskbar.auto-hide",value="__invalid_setting_value__"}}}));
        Check(!Ok(curatedService.ImportPreset(portableBad)), "An unrecognized literal cannot become a portable taskbar setting");
    }

    private static void TestScopedPreferences()
    {
        using var world = new Fixture();
        var service = world.Service();
        var host = world.Host;
        const string power = "power.display-idle.plugged", powerDc = "power.display-idle.battery";
        host.Values[power] = WindowsOptimizePower.Value(FakeHost.A, 602);
        ApplyAndUndo(service, host, power, 1);
        host.Values[power] = WindowsOptimizePower.Value(FakeHost.A, 300);
        var stale = Offer(service, power, 0);
        host.Values[power] = WindowsOptimizePower.Value(FakeHost.B, 300);
        Check(!Ok(service.ApplyState(power, 0, stale)), "Observed plan identity prevents writing a different active plan with the same numeric value");
        host.Values[power] = WindowsOptimizePower.Value(FakeHost.A, 300);
        service.PowerPlanInUse = () => true;
        Check(!State(service, power).GetProperty("canApply").GetBoolean(), "Automation owns both AC and DC slots while active");
        service.PowerPlanInUse = () => false;
        Must(Ok(service.ApplyState(power, 0, Offer(service, power, 0))), "Power apply");
        host.Values[power] = WindowsOptimizePower.Value(FakeHost.B, 0);
        Check(!State(service, power).GetProperty("canRevert").GetBoolean() &&
             State(service, power).GetProperty("canApply").GetBoolean() && State(service, powerDc).GetProperty("canApply").GetBoolean() &&
             Str(State(service,power),"notice").Contains("旧记录属于已切换的电源计划"),
             "A stale receipt cannot revert against another plan; explicit new approved selection is allowed, opposite slot remains independent");
        var bBefore=host.Writes;
        Check(!Ok(service.PreviewItem(power,-1,true,Str(State(service,power),"observation"))) &&
            !Ok(service.RevertItem(power,"no-approval-for-new-scheme")) && host.Writes==bBefore &&
             host.Values[power]==WindowsOptimizePower.Value(FakeHost.B,0),
             "Attempting old receipt rollback in new scheme never writes to scheme B");
        host.Values[power] = WindowsOptimizePower.Value(FakeHost.A, 0);
        Must(Ok(service.RevertItem(power, Offer(service, power, -1))), "Restore same plan");
        var legacy = Path.Combine(world.AppPath, "data", "optimize-backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
        var rule = ById[power].Power!;
        File.WriteAllText(legacy, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [$"powercfg|{rule.Group:D}|{rule.Setting:D}"] = new { Kind = "PowerCfg", Exists = true }
        }));
        Check(!State(service, power).GetProperty("canApply").GetBoolean() && !State(service,powerDc).GetProperty("canApply").GetBoolean() &&
              State(service,"power.sleep-idle.plugged").GetProperty("canApply").GetBoolean(), "An old AC/DC receipt blocks both new matching slots only");

        const string locale = "locale.short-date", accel = "mouse.acceleration", tray = "taskbar.auto-hide";
        host.Values[locale] = "ja-JP|yyyy年MM月dd日";
        ApplyAndUndo(service, host, locale, 0);
        var localePreview = Offer(service, locale, 0);
        host.Values[locale] = "zh-CN|yyyy年MM月dd日";
        Check(!Ok(service.ApplyState(locale,0,localePreview)), "Region changes revoke an exact preview with the same display format");
        Check(ById[accel].Accepts("6:10:2") && !ById[accel].SameScope("6:10:2","6:11:0") &&
              !ById[accel].Accepts("6:102400:2"), "Mouse acceleration never drags in a different threshold");
        Check(ById[tray].SameScope("3","2") && !ById[tray].SameScope("3","0") && !ById[tray].Accepts("4"),
            "Auto-hide preserves the orthogonal topmost flag");
        Check(!ById[power].Accepts("ffffffff-ffff-ffff-ffff-ffffffffffff:0300") &&
              !ById[power].Accepts("ffffffff-ffff-ffff-ffff-ffffffffffff:4294967295", original:true),
            "Power receipts reject non-canonical or out-of-domain timing values");
    }

    private static void TestPowerBackend()
    {
        var api = new FakePowerApi();
        var coordinator = new WindowsOptimizePower.Coordinator(api);
        Setting ac = ById["power.display-idle.plugged"], dc = ById["power.display-idle.battery"];
        var start = coordinator.Read(ac);
        string from = WindowsOptimizePower.Value(FakeHost.A,300), to = WindowsOptimizePower.Value(FakeHost.A,600);
        Check(start.Raw == from && start.Scope!.Contains(FakeHost.A.ToString("D"),StringComparison.Ordinal) &&
              coordinator.Request(ac,from,to) && api.Ac == 600 && api.Dc == 300 && api.Activations == 1,
            "Injected PowrProf adapter updates one exact AC value and re-activates only the observed plan");
        Check(coordinator.Request(dc,from,to) && api.Ac == 600 && api.Dc == 600 && api.Activations == 2,
            "Separate DC direction uses its own slot rather than broadcasting a value");
        api.Allowed = false;
        Check(coordinator.Read(ac).Guard != null && !coordinator.Request(ac,to,from) && api.Writes == 2,
            "Group policy rejection causes zero write requests");
        api.Allowed = true;
        api.ActiveScheme = FakeHost.B;
        Check(!coordinator.Request(ac,to,from) && api.Writes == 2, "Power API boundary rejects a new active scheme");
        api.ActiveScheme = FakeHost.A;
        api.SwitchOnWrite = true;
        Check(!coordinator.Request(ac,to,from) && api.Writes == 3 && api.Activations == 2,
            "If an external switch happens after a write request, do not re-activate the old scheme or report success");

        var pcie = ById["power.pcie-link.plugged"];
        api = new FakePowerApi { Ac = 0, Dc = 2, UnsupportedIndex = 2 };
        coordinator = new WindowsOptimizePower.Coordinator(api);
        string off = WindowsOptimizePower.Value(FakeHost.A, 0), middle = WindowsOptimizePower.Value(FakeHost.A, 1),
            high = WindowsOptimizePower.Value(FakeHost.A, 2);
        Check(coordinator.Read(pcie).Options.Length == 2 && !coordinator.Request(pcie,off,high) && api.Writes == 0 &&
              coordinator.Request(pcie,off,middle) && api.Dc == 2 && coordinator.Request(pcie,middle,off) && api.Writes == 2,
            "Power definition omits unmapped choice and independently restores its exact AC slot");
        api.UnsupportedIndex = 0;
        Check(coordinator.Read(pcie).Guard != null && !coordinator.Request(pcie,off,middle) && api.Writes == 2,
            "Unexpected OS enum definition makes current setting read-only");
    }

    private static void TestWallpaperAndAccess()
    {
        var shell = new FakeWallpaper();
        var fit = ById["desktop.wallpaper-fit"];
        var interval = ById["desktop.slideshow-interval"];
        var order = ById["desktop.slideshow-shuffle"];
        Check(WindowsOptimizeWallpaper.Inspect(interval,shell).Guard != null &&
            !WindowsOptimizeWallpaper.Apply(interval,"60000:0","600000:0",shell) && shell.Writes == 0,
            "Slideshow cannot be enabled implicitly or edited while not configured");
        shell.Enabled = true;
        Check(WindowsOptimizeWallpaper.Inspect(fit,shell).Raw == "4" &&
            WindowsOptimizeWallpaper.Apply(fit,"4","5",shell) && shell.Layout == 5 && shell.Interval == 60000,
            "Wallpaper layout changes only position in the injected COM adapter");
        Check(WindowsOptimizeWallpaper.Apply(interval,"60000:0","600000:0",shell) && shell.Interval == 600000 &&
            WindowsOptimizeWallpaper.Apply(order,"600000:0","600000:1",shell) && shell.Options == 1 &&
            !WindowsOptimizeWallpaper.Apply(interval,"600000:0","60000:0",shell),
            "Slideshow timing and order preserve each other and block incompatible restore");
        Check(!WindowsOptimizeWallpaper.Apply(order,"600000:1","1800000:0",shell) &&
            WindowsOptimizeWallpaper.Apply(order,"600000:1","600000:0",shell) &&
            WindowsOptimizeWallpaper.Apply(interval,"600000:0","60000:0",shell),
            "Independent slideshow restores cannot overwrite the paired setting");
        var filter = ById["keys.filter-shortcut"];
        string fields = "24:18:100:200:50:0";
        Choice[] choices = WindowsOptimizeAccessKeys.Choices(filter,fields);
        Check(choices[0].Value == "24:22:100:200:50:0" && choices[1].Value == fields &&
            WindowsOptimizeAccessKeys.SameScope(filter,fields,choices[0].Value) &&
            !WindowsOptimizeAccessKeys.SameScope(filter,fields,"24:22:101:200:50:0") &&
            WindowsOptimizeAccessKeys.Reason(3) != null && WindowsOptimizeAccessKeys.Reason(0) != null,
            "Shortcut adapter changes only its trigger flag, preserving active accessibility and all timing values");
    }

    private static void TestShellLegacyAliases()
    {
        (string Raw,string New)[] aliases =
        [
            ("FolderContentsInfoTip","explorer.folder-tip-details"), ("ShowTypeOverlay","explorer.file-icon-on-thumbnail"),
            ("IconsOnly","explorer.folder-thumbnails"), ("HideFileExt","explorer.show-file-ext"),
            ("Hidden","explorer.show-hidden-items"), ("ShowSuperHidden","explorer.show-protected-items"),
            ("SeparateProcess","explorer.open-folders-separately"), ("ShowInfoTip","explorer.file-popups"),
            ("ShowStatusBar","explorer.show-status-bar"), ("AutoCheckSelect","explorer.select-checkboxes"),
            ("ShowEncryptCompressedColor","explorer.color-compressed-files")
        ];
        using var world = new Fixture();
        var file = Path.Combine(world.AppPath,"data","optimize-backup.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var service = world.Service();
        foreach (var (old,id) in aliases)
        {
            string legacy = JsonSerializer.Serialize(new Dictionary<string,object>
            {
                [@"reg|HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced|"+old] =
                    new {Kind="DWord", Exists=true}
            });
            File.WriteAllText(file,legacy);
            var held = world.Store.Legacy().Held;
            var item = State(service,id);
            Must(held.SetEquals([id]) && !item.GetProperty("canApply").GetBoolean() &&
                 !Ok(service.PreviewItem(id,1,false,Str(item,"observation"))) &&
                 State(service,Wheel).GetProperty("canApply").GetBoolean() &&
                 world.Host.Writes==0 && File.ReadAllText(file)==legacy,
                 "read-only old record aliases protect precisely one new target");
            Console.WriteLine($"SHELL LEGACY GUARD {old} -> {id}: old record preserved; withheld only matching new action");
        }
        Check(true,"11 Shell aliases verify guard and no rewriting of legacy records");
    }

    private static void TestUserAppearance()
    {
        // The r6 compatibility rows are exercised by --probe-private-appearance-hive,
        // with actual typed readback and every allowed original in a private test file.
        var entries = Rows.Where(row => row.Kind == Argument.UserAppearance &&
            WindowsOptimizeUserAppearance.Definition(row).SinceBuild == 0).ToArray();
        using var world = new Fixture();
        var service = world.Service();
        foreach (var entry in entries)
        {
            var api = new FakeAppearance();
            var off = WindowsOptimizeUserAppearance.Read(entry, api);
            Must(off.Raw == "0" && off.Guard == null && WindowsOptimizeUserAppearance.Request(entry, "0", "1", api) &&
                 WindowsOptimizeUserAppearance.Read(entry, api).Raw == "1", "adapter exact write/read " + entry.Id);
            var stale = api.Writes;
            api.Value = "unsupported";
            Must(!WindowsOptimizeUserAppearance.Request(entry, "1", "0", api) && api.Writes == stale,
                "adapter holds unexpected type " + entry.Id);
            api.Value = "1";
            Must(WindowsOptimizeUserAppearance.Request(entry, "1", "0", api) && api.Value == "0", "adapter exact prior value " + entry.Id);
            Console.WriteLine($"ADAPTER {entry.Id} expected=1; synthetic-readback=1; rollback=exact-previous-value(0); reset-default=not-requested; third-party-type-change=preserved");
            world.Host.Values[entry.Id] = WindowsOptimizeUserAppearance.Unset;
            ApplyAndUndo(service, world.Host, entry.Id, 0);
            Must(world.Host.Values[entry.Id] == WindowsOptimizeUserAppearance.Unset, "service restores originally missing field " + entry.Id);
            api.Value = WindowsOptimizeUserAppearance.Unset;
            Must(WindowsOptimizeUserAppearance.Request(entry, api.Value, "1", api) &&
                 WindowsOptimizeUserAppearance.Request(entry, "1", WindowsOptimizeUserAppearance.Unset, api) &&
                 api.Value == WindowsOptimizeUserAppearance.Unset, "adapter exact prior absence " + entry.Id);
            Console.WriteLine($"ADAPTER {entry.Id} rollback=exact-previous-absence; reset-to-guessed-number=no");
            api.Deny = true;
            Must(WindowsOptimizeUserAppearance.Read(entry, api).Guard != null &&
                 !WindowsOptimizeUserAppearance.Request(entry, WindowsOptimizeUserAppearance.Unset, "1", api), "managed gate " + entry.Id);
        }
        Check(entries.Length > 0 && entries.All(e => !e.Accepts(WindowsOptimizeUserAppearance.Unset) &&
            e.Accepts(WindowsOptimizeUserAppearance.Unset,true) && PortableChoiceChecks.ExactChoices(e) &&
            !AcceptsPortableValue(e,WindowsOptimizeUserAppearance.Unset)),
            "Missing value is a verified previous-state receipt only; explicit supported portable choices are not guessed reset values");
    }

    // Isolated exercise of the actual coordinator/store, not a duplicate ledger model.
    private static void G3Round2ReceiptChecks()
    {
        using var w = new Fixture(); var srv = w.Service();
        var h = w.Host;
        int Idx(string id,string value) => Array.FindIndex(h.Options(ById[id]), v => v.Value == value);
        void Select(string id,string value)
        {
            int index = Idx(id,value);
            Must(index >= 0 && Ok(srv.ApplyState(id,index,Offer(srv,id,index))),"G3Round2 select " + id + ":" + value);
        }
        string m0=h.Values[Menu], m1=h.Options(ById[Menu]).First(v=>v.Value!=m0).Value;
        Select(Wheel,"4"); Select(Menu,m1); Select(Menu,m0);
        Must(!w.Store.Read("fixture").Claims.ContainsKey(Menu) && w.Store.Read("fixture").Claims.ContainsKey(Wheel),
            "G3Round2 W01 ordinary reverse clears only its own receipt");
        Select(Delay,"2"); h.Values[Delay]="3"; Select(Delay,"1");
        Must(w.Store.Read("fixture").Claims[Delay].Prior=="3" &&
            Ok(srv.RevertItem(Delay,Offer(srv,Delay,-1))) && h.Values[Delay]=="3",
            "G3Round2 W01 external drift preserved as new prior");
        Must(Ok(srv.RevertItem(Wheel,Offer(srv,Wheel,-1))) && h.Values[Wheel]=="3",
            "G3Round2 W01 unrelated receipt remains restorable");
        Check(true,"G3Round2 W01 ordinary reverse / external drift / unrelated receipt / explicit restore");
    }

    private static void ApplyAndUndo(WindowsOptimizeService service, FakeHost host, string id, int choice)
    {
        string raw = host.Values[id];
        Must(Ok(service.ApplyState(id, choice, Offer(service,id,choice))), "apply");
        Must(Ok(service.RevertItem(id, Offer(service,id,-1))) && host.Values[id] == raw, "undo");
    }
    private static JsonElement State(WindowsOptimizeService service,string id) =>
        Json(service.GetAllStates()).GetProperty("states").GetProperty(id);
    private static string Offer(WindowsOptimizeService service,string id,int index)
    {
        var view = State(service,id);
        var response = Json(service.PreviewItem(id,index,index < 0,Str(view,"observation")));
        Must(Ok(response), id + " preview: " + response);
        return Str(response, "token");
    }
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
    private static string Str(JsonElement value,string key) => value.GetProperty(key).GetString()!;
    private static bool Ok(object value) => Json(value).GetProperty("ok").GetBoolean();
    private static void Must(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    private static void Check(bool ok,string why) { Must(ok,why); _checks++; Console.WriteLine("PASS: "+why); }
}

internal sealed class Fixture : IDisposable
{
    private readonly string _base = Path.Combine(AppContext.BaseDirectory, "test-" + Guid.NewGuid().ToString("N"));
    internal string LocalPath => Path.Combine(_base, "account");
    internal string AppPath => Path.Combine(_base, "app");
    internal readonly FakeHost Host = new();
    internal readonly WindowsOptimizeStore Store;
    internal long Clock;
    internal Fixture()
    {
        Directory.CreateDirectory(Path.Combine(AppPath, "WebUI"));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"WebUI","recommended-preset.json"),
            Path.Combine(AppPath, "WebUI", "recommended-preset.json"));
        Store = new WindowsOptimizeStore(AppPath, LocalPath);
    }
    internal WindowsOptimizeService Service() => new(Host, Store, () => Clock);
    public void Dispose()
    {
        if (Directory.GetParent(_base)?.FullName == Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)
            && Path.GetFileName(_base).StartsWith("test-",StringComparison.Ordinal))
            Directory.Delete(_base, recursive:true);
    }
}

internal sealed class FakeHost : IWindowsPreferenceHost
{
    internal static readonly Guid A = new("11111111-1111-1111-1111-111111111111"), B = new("22222222-2222-2222-2222-222222222222");
    internal readonly Choice[] Plans = [new(A.ToString("D"),"A"), new(B.ToString("D"),"B")];
    internal readonly Dictionary<string,string> Values = new(StringComparer.Ordinal);
    internal int Writes, Generation, FailAt;
    internal bool Motion = true, FailReadback;
    internal string? Opened, HiddenPage;
    internal FakeHost()
    {
        foreach (var setting in Rows) Values[setting.Id] = Options(setting)[0].Value;
        Values["wheel.vertical"] = "3";
        Values["keys.repeat-delay"] = "1";
    }
    internal Choice[] Options(Setting item)
    {
        if (item.IsPlan) return Plans;
        string raw = Values.GetValueOrDefault(item.Id) ?? "";
        if (item.Kind == Argument.SchemeValue)
        {
            Guid active = WindowsOptimizePower.TryValue(raw, out var scope, out _) ? scope : A;
            return item.Choices.Select(c => c with { Value = WindowsOptimizePower.Value(active,uint.Parse(c.Value)) }).ToArray();
        }
        if (item.Kind == Argument.Locale)
        {
            string loc = WindowsOptimizeDesktopOptions.TryLocale(raw, out var scope, out _) ? scope : "en-US";
            return item.Choices.Select(c => c with { Value = loc + "|" + c.Value }).ToArray();
        }
        if (item.Kind == Argument.MouseAccel)
            return item.Choices.Select(c => c with { Value = "6:10:" + c.Value }).ToArray();
        if (item.Kind == Argument.Taskbar)
            return [new("3","on"),new("2","off")];
        if (item.Kind == Argument.AccessKey)
            return WindowsOptimizeAccessKeys.Choices(item, raw.Length != 0 ? raw : item.Get switch
            {
                0x0032 => "24:2:100:200:50:0",
                0x0036 => "28:2:80:2000:10:0:0",
                _ => "8:2"
            });
        if (item.Kind is Argument.SlideInterval or Argument.SlideShuffle)
        {
            if (!WindowsOptimizeWallpaper.TryValue(raw, out uint ms, out uint shuffle)) { ms = 60000; shuffle = 0; }
            return item.Choices.Select(c => c with
                { Value = item.Kind == Argument.SlideInterval ? WindowsOptimizeWallpaper.Value(uint.Parse(c.Value),shuffle)
                    : WindowsOptimizeWallpaper.Value(ms,uint.Parse(c.Value)) }).ToArray();
        }
        return item.Choices;
    }
    public PreferenceDesktop Desktop() => new("fixture",1,5,Generation);
    public PreferenceReading Read(Setting setting) => new(Values[setting.Id], Options(setting),
        !Motion && setting.Motion ? "blocked" : null);
    public bool PageAvailable(string id) => id != HiddenPage;
    public void OpenPage(string id) => Opened = id;
    public bool Request(Setting setting,string expected,string target,PreferenceDesktop desktop)
    {
        if (expected != Values[setting.Id] || desktop != Desktop()) return false;
        Writes++;
        Values[setting.Id] = target;
        if (FailReadback) Values[setting.Id] = "3";
        return Writes != FailAt;
    }
}

internal sealed class FakeAppearance : WindowsOptimizeUserAppearance.IAppearanceApi
{
    internal string Value = "0";
    internal int Writes;
    internal bool Deny;
    public string? IsBlocked(WindowsOptimizeUserAppearance.Rule rule) => Deny ? "policy" : null;
    public string ReadField(WindowsOptimizeUserAppearance.Rule rule) => Value;
    public bool CompareAndWrite(WindowsOptimizeUserAppearance.Rule rule, string expected, string target)
    {
        if (Deny || Value != expected) return false;
        Writes++;
        Value = target;
        return true;
    }
}

internal sealed class FakeWallpaper : WindowsOptimizeWallpaper.IWallpaperOptions
{
    internal bool Enabled;
    internal int Writes;
    internal uint Layout = 4, Interval = 60000, Options;
    public uint Position() => Layout;
    public bool SetPosition(uint position) { Layout = position; Writes++; return true; }
    public (uint, uint)? Slideshow() => Enabled ? (Options, Interval) : null;
    public bool SetSlideshow(uint options, uint interval)
    {
        if (!Enabled) return false;
        Options = options;
        Interval = interval;
        Writes++;
        return true;
    }
}

internal sealed class FakePowerApi : WindowsOptimizePower.ISchemeApi
{
    internal Guid ActiveScheme = FakeHost.A;
    internal bool Allowed = true, SwitchOnWrite;
    internal uint? UnsupportedIndex;
    internal uint Ac = 300, Dc = 300;
    internal int Activations, Writes;
    public Guid Active() => ActiveScheme;
    public string Label(Guid scheme) => "Synthetic plan";
    public bool CanEdit(WindowsOptimizePower.Rule row) => Allowed;
    public bool DefinesChoice(WindowsOptimizePower.Rule row, uint index) => index != UnsupportedIndex;
    public bool TryRead(Guid scheme, WindowsOptimizePower.Rule row,out uint value)
    {
        value = row.Battery ? Dc : Ac;
        return scheme == ActiveScheme;
    }
    public bool TryWrite(Guid scheme, WindowsOptimizePower.Rule row, uint value)
    {
        if (scheme != ActiveScheme) return false;
        Writes++;
        if (row.Battery) Dc = value; else Ac = value;
        if (SwitchOnWrite) ActiveScheme = FakeHost.B;
        return true;
    }
    public bool Activate(Guid scheme)
    {
        Activations++;
        ActiveScheme = scheme;
        return true;
    }
}
