using System.Text.Json;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

// Windows 11 24H2+ energy saver: one machine-wide DWORD (1 = always on, 2 = off).
// The production coordinator, receipt store and plan-shaped lookup run against
// a fake adapter; no real registry value or power plan is touched here.
internal static class ModernEnergyChecks
{
    private const string Ac = "power.legacy-energy-saver.plugged";
    private const string Dc = "power.legacy-energy-saver.battery";
    private static int _cases;

    internal static void Run()
    {
        using var world = new Fixture();
        var api = new Api();
        var host = new Host(api);
        var service = new WindowsOptimizeService(host, world.Store, () => world.Clock);

        var state = Observe(service, Ac);
        Must(!state.GetProperty("unsupported").ValueKind.Equals(JsonValueKind.String), "modern must not be blocked");
        Must(state.GetProperty("label").GetString() == "关闭", "off label");
        Must(Options(state).SequenceEqual(new[] { "始终使用节能模式", "关闭" }), "modern options");
        Must(state.GetProperty("canApply").GetBoolean(), "can apply");

        // Off (2) -> Always on (1), readback and restore.
        string obs = state.GetProperty("observation").GetString()!;
        string token = Approve(service, Ac, 0, state);
        Must(api.Writes == 0 && api.State == 2, "preview only");
        Must(!Success(service.ApplyState(Ac, 0, "wrong")) && api.Writes == 0, "approval required");
        Must(Success(service.ApplyState(Ac, 0, token)) && api.State == 1 && api.Writes == 1, "apply on and read back");
        Must(!Success(service.ApplyState(Ac, 0, token)) && api.Writes == 1, "one-use token");
        var on = Observe(service, Ac);
        Must(on.GetProperty("label").GetString() == "始终使用节能模式" && on.GetProperty("canRevert").GetBoolean(), "on label and restore record");
        string undo = Approve(service, Ac, -1, on);
        api.FailWrite = true; // rollback: the restore write itself fails, value stays on
        Must(!Success(service.RevertItem(Ac, undo)) && api.State == 1, "failed restore does not claim success");
        api.FailWrite = false;
        Must(!Observe(service, Ac).GetProperty("canRevert").GetBoolean(), "failed restore waits for manual recovery");
        api.State = 2; // user restores in Windows as instructed, then confirms here
        var recovered = Observe(service, Ac);
        string undo2 = Approve(service, Ac, -1, recovered);
        Must(Success(service.RevertItem(Ac, undo2)) && api.State == 2 && api.Writes == 1, "confirm manual recovery without another write");
        Must(!Observe(service, Ac).GetProperty("canRevert").GetBoolean(), "record cleared");

        // No administrator: the view is blocked and the write is never attempted.
        api.Editable = false;
        var blocked = Observe(service, Ac);
        Must(blocked.GetProperty("canApply").GetBoolean() == false && blocked.GetProperty("unsupported").GetString()!.Contains("管理员"), "admin guard");
        Must(api.Writes == 1, "no write without admin");
        api.Editable = true;

        // No modern storage on an older or unexpected build: blocked, never legacy.
        api.Supported = false;
        var unsupported = Observe(service, Ac);
        Must(!unsupported.GetProperty("canApply").GetBoolean() && unsupported.GetProperty("unsupported").GetString()!.Contains("未提供"), "capability guard");
        api.Supported = true;

        // Write failure: unverified receipt, no false success, current state unchanged.
        api.FailWrite = true;
        string failToken = Approve(service, Ac, 0, Observe(service, Ac));
        Must(!Success(service.ApplyState(Ac, 0, failToken)) && api.State == 2, "failed write stays off");
        Must(Observe(service, Ac).GetProperty("canRevert").GetBoolean(), "failed write can be acknowledged");
        api.FailWrite = false;
        string clear = Approve(service, Ac, -1, Observe(service, Ac));
        Must(Success(service.RevertItem(Ac, clear)) && api.State == 2, "clear unverified receipt");

        // Paired action: one machine value, both AC/DC entries planned and read back together.
        var acView = Observe(service, Ac);
        var dcView = Observe(service, Dc);
        var pairPreview = Obs(service.PreviewItem(Ac, 0, false, acView.GetProperty("observation").GetString()!,
            pair: true, peerObservation: dcView.GetProperty("observation").GetString()!));
        Must(Success(pairPreview), "pair preview: " + pairPreview);
        string pairToken = pairPreview.GetProperty("token").GetString()!;
        int writesBefore = api.Writes;
        var pairApply = Obs(service.ApplyState(Ac, 0, pairToken, pair: true));
        Must(Success(pairApply) && api.State == 1, "pair apply: " + pairApply);
        Must(Observe(service, Dc).GetProperty("label").GetString() == "始终使用节能模式", "paired entry readback");
        Must(Observe(service, Ac).GetProperty("label").GetString() == "始终使用节能模式", "primary entry readback");
        string restoreAc = Approve(service, Ac, -1, Observe(service, Ac));
        Must(Success(service.RevertItem(Ac, restoreAc)) && api.State == 2, "pair restore");
        Must(!Observe(service, Dc).GetProperty("unsupported").ValueKind.Equals(JsonValueKind.String), "no leftover block");
        Console.WriteLine($"PASS {_cases} modern energy-saver checks (options, admin guard, capability guard, write failure, readback, restore, pair). API writes={api.Writes}; no real registry/power write.");
    }


    // Real Windows 11 24H2+ check with administrator rights. Writes once and
    // always restores the exact prior value; prints raw numbers only.

    internal static void RunLive()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
            throw new InvalidOperationException("This live check requires Windows 11 24H2 or later.");
        if (!WindowsOptimizeMachineProfile.IsAuthorizedAdministrator())
            throw new InvalidOperationException("This live check requires an elevated interactive administrator.");
        Setting setting = ById[Ac];
        var api = new WindowsOptimizePower.NativeApi(
            () => throw new InvalidOperationException("The modern path must not touch the active power plan."),
            _ => throw new InvalidOperationException("The modern path must not read a plan label."));
        var power = new WindowsOptimizePower.Coordinator(api);
        var before = power.Read(setting);
        if (before.Guard != null) throw new InvalidOperationException(before.Guard);
        if (!WindowsOptimizePower.TryValue(before.Raw, out var scope, out uint prior) ||
            scope != WindowsOptimizePower.ModernEnergySaverScope || prior is not (1 or 2))
            throw new InvalidOperationException("Unexpected EnergySaverState value.");
        uint target = prior == 1 ? 2u : 1u;
        string targetRaw = WindowsOptimizePower.Value(WindowsOptimizePower.ModernEnergySaverScope, target);
        bool wrote = false, restored = false;
        try
        {
            if (power.Request(setting, targetRaw, before.Raw))
                throw new InvalidOperationException("A stale expected value was not rejected.");
            Console.WriteLine($"LIVE before={prior} target={target} flagBefore={Flag()}");
            wrote = power.Request(setting, before.Raw, targetRaw);
            var after = power.Read(setting);
            Console.WriteLine($"LIVE write={wrote} readback={(WindowsOptimizePower.TryValue(after.Raw, out _, out uint seen) ? seen : 99)} flagAfter={Flag()}");
            if (!wrote || after.Raw != targetRaw) throw new InvalidOperationException("Live write or readback failed.");
        }
        finally
        {
            if (wrote)
            {
                var current = power.Read(setting);
                if (current.Raw == targetRaw) restored = power.Request(setting, targetRaw, before.Raw);
                var final = power.Read(setting);
                Console.WriteLine($"LIVE restore={restored} final={(WindowsOptimizePower.TryValue(final.Raw, out _, out uint end) ? end : 99)} flagFinal={Flag()}");
            }
            if (wrote)
            {
                var finalCheck = power.Read(setting);
                bool isPrior = WindowsOptimizePower.TryValue(finalCheck.Raw, out _, out uint finalState) && finalState == prior;
                if (!restored || !isPrior) throw new InvalidOperationException("Live restore did not return to the original value.");
            }
        }
        Console.WriteLine("PASS live modern energy saver: prior value restored exactly.");
    }

    private static int Flag()
    {
        if (!GetSystemPowerStatus(out var status)) return -1;
        return status.SystemStatusFlag;
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct PowerStatus
    {
        internal byte AcStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        internal uint BatteryLifeTime, BatteryFullLifeTime;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    private static string[] Options(JsonElement state) =>
        state.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("label").GetString()!).ToArray();

    private sealed class Api : WindowsOptimizePower.ISchemeApi
    {
        internal uint State = 2;
        internal bool Editable = true, FailWrite, Supported = true;
        internal int Writes;
        public Guid Active() => throw new InvalidOperationException("modern path must not touch a power plan");
        public string Label(Guid scheme) => throw new InvalidOperationException();
        public bool CanEdit(WindowsOptimizePower.Rule row) => throw new InvalidOperationException();
        public bool SupportsLegacyEnergySaver() => false;
        public bool SupportsModernEnergySaver() => Supported;
        public bool CanEditModernEnergySaver() => Editable;
        public bool TryReadModernEnergySaver(out uint state) { state = State; return Supported; }
        public bool TryWriteModernEnergySaver(uint state)
        {
            if (FailWrite || !Editable || state is not (1 or 2)) return false;
            Writes++;
            State = state;
            return true;
        }
        public bool TryRead(Guid scheme, WindowsOptimizePower.Rule row, out uint value) => throw new InvalidOperationException();
        public bool TryWrite(Guid scheme, WindowsOptimizePower.Rule row, uint value) => throw new InvalidOperationException();
        public bool Activate(Guid scheme) => throw new InvalidOperationException();
    }

    private sealed class Host(Api api) : IWindowsPreferenceHost
    {
        private WindowsOptimizePower.Coordinator Power => new(api);
        public PreferenceDesktop Desktop() => new("fake-modern-energy", 1, 7, 99);
        public PreferenceReading Read(Setting setting) => setting.Kind == Argument.SchemeValue
            ? Power.Read(setting) : new("", [], "fixture unsupported");
        public bool Request(Setting setting, string expected, string value, PreferenceDesktop desktop) =>
            desktop == Desktop() && setting.Kind == Argument.SchemeValue && Power.Request(setting, expected, value);
        public bool StagePower(Setting setting, string expected, string value, PreferenceDesktop desktop) =>
            desktop == Desktop() && setting.Kind == Argument.SchemeValue && Power.Stage(setting, expected, value);
        public bool PublishPowerPair(Setting ac, Setting dc, string acValue, string dcValue, PreferenceDesktop desktop) =>
            desktop == Desktop() && Power.PublishPair(ac, dc, acValue, dcValue);
        public bool PageAvailable(string id) => false;
        public void OpenPage(string id) => throw new InvalidOperationException();
    }

    private static JsonElement Obs(object output) => JsonSerializer.SerializeToElement(output);
    private static bool Success(object output) => Obs(output).GetProperty("ok").GetBoolean();
    private static JsonElement Observe(WindowsOptimizeService service, string id) =>
        Obs(service.GetAllStates()).GetProperty("states").GetProperty(id);
    private static string Approve(WindowsOptimizeService service, string id, int index, JsonElement view)
    {
        var resp = Obs(service.PreviewItem(id, index, index < 0, view.GetProperty("observation").GetString()!));
        Must(Success(resp), id + " preview: " + resp);
        return resp.GetProperty("token").GetString()!;
    }
    private static void Must(bool enough, string reason)
    {
        _cases++;
        if (!enough) throw new InvalidOperationException(reason);
    }
}
