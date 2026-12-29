using System.Text.Json;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class PowerContractChecks
{
    private static readonly Guid A = new("4360A0A1-DB6D-41D4-A457-E044E4AE364B");
    private static readonly Guid B = new("4360A0A2-DB6D-41D4-A457-E044E4AE364B");
    private static readonly (string Old, string Target, uint[] Values)[] Checks =
    [
        ("pci-link-state-power-management", "pcie-link", [0,1,2]),
        ("usb-selective-suspend", "usb-suspend", [0,1]),
        ("desktop-slideshow", "desktop-slideshow", [0,1]),
        ("multimedia-video-playback-quality-bias", "video-bias", [0,1]),
        ("low-battery-notification", "low-battery-warning", [0,1]),
        ("energy-saver-policy", "legacy-energy-saver", [0,1]),
        ("wireless-power-mode", "wifi-power-saving", [0,1,2,3])
        ,("internet-explorer-javascript-timer", "javascript-timer", [0,1])
        ,("system-cooling-policy", "system-cooling", [0,1])
        ,("multimedia-when-playing-video", "video-playback", [0,1,2])
        ,("critical-battery-notification", "critical-battery-notification", [0,1])
        ,("critical-battery-action", "critical-battery-action", [0,1,2,3])
        ,("low-battery-action", "low-battery-action", [0,1,2,3])
        ,("intel-graphics-power-plan", "intel-gpu-power-plan", [0,1,2])
        ,("amd-power-slider-overlay", "amd-gpu-power-slider", [0,1,2,3])
        ,("ati-powerplay-setting", "ati-powerplay", [0,1,2])
        ,("switchable-graphics-gpu-preference", "switchable-gpu-preference", [0,1,2,3])
        ,("multimedia-when-sharing-media", "media-sharing-sleep", [0,1,2])
    ];

    internal static void Run()
    {
        using var fixture = new Fixture();
        var api = new Plans();
        var host = new DesktopFixture(api);
        var service = new WindowsOptimizeService(host, fixture.Store, () => 0);
        int cases = 0;
        foreach (var test in Checks)
        foreach (string source in new[] {"plugged","battery"})
        {
            Setting row = ById["power." + test.Target + "." + source];
            var rule = row.Power!;
            Must(row.Choices.Select(c => uint.Parse(c.Value)).Order().SequenceEqual(test.Values), "compile domains " + row.Id);
            var other = rule with { Battery = !rule.Battery };
            foreach (uint selected in test.Values)
            foreach (uint prior in test.Values.Where(v => v != selected))
            {
                // Test every different legal prior, including both Boolean origins.
                if (selected == 0) Must(prior != api.SyntheticDefault, "test checks restore of non-default");
                api.Put(A, rule, prior);
                api.Put(A, other, 9001);
                api.Put(B, rule, 9002);
                api.Defined = test.Values;
                int before = api.Changes.Count;
                var state = Observe(service,row.Id);
                int pos = Array.FindIndex(host.Read(row).Options, x => x.Value == WindowsOptimizePower.Value(A,selected));
                Must(pos >= 0, "known index " + row.Id);
                string lease = Approve(service,row.Id,pos,state);
                Must(api.Changes.Count == before && api.Value(A,rule) == prior, "preview-only " + row.Id);
                Must(!Success(service.ApplyState(row.Id,pos,"wrong")) && api.Changes.Count == before, "explicit approval");
                Must(Success(service.ApplyState(row.Id,pos,lease)) && api.Value(A,rule) == selected,
                    "readback matches selected slot " + row.Id);
                Must(api.Value(A,other) == 9001 && api.Value(B,rule) == 9002 &&
                    api.Changes[before] == new Change(A, rule, selected), "only bound plan/direction was written");
                Must(!Success(service.ApplyState(row.Id,pos,lease)), "one-use token " + row.Id);
                string undo = Approve(service,row.Id,-1,Observe(service,row.Id));
                api.ActivePlan = B; // fake competing OS change
                Must(!Success(service.RevertItem(row.Id,undo)) && api.Changes.Count == before + 1 &&
                    api.Value(B,rule) == 9002 && api.Value(A,rule) == selected, "never restore to a different active plan");
                api.ActivePlan = A;
                Must(Success(service.RevertItem(row.Id,Approve(service,row.Id,-1,Observe(service,row.Id)))) &&
                    api.Value(A,rule) == prior && api.Changes[before+1] == new Change(A, rule, prior) &&
                    api.Changes.Count == before+2 && api.Value(A,other) == 9001 && api.Value(B,rule) == 9002,
                    "restore original exact index and direction " + row.Id);
                Console.WriteLine($"{test.Old} => {row.Id}: preview/confirm=pass; API-slot={(rule.Battery?"DC":"AC")}; expected/readback={selected}; restore-exact-previous={prior}; reset-default=no; competing-plan=no-write.");
                cases++;
            }
        }
        Console.WriteLine($"PASS {cases} option and AC/DC round trips through production receipt and PowrProf coordinator against a fake adapter. No real power plan read/write or activation.");
    }

    private sealed record Change(Guid Scheme,WindowsOptimizePower.Rule Rule,uint Value);
    private sealed class Plans : WindowsOptimizePower.ISchemeApi
    {
        private readonly Dictionary<(Guid Scheme, WindowsOptimizePower.Rule Rule),uint> _slot = new();
        internal uint SyntheticDefault => 0;
        internal Guid ActivePlan = A;
        internal uint[] Defined = [];
        internal List<Change> Changes = [];
        internal void Put(Guid g, WindowsOptimizePower.Rule r,uint v) => _slot[(g,r)]=v;
        internal uint Value(Guid g, WindowsOptimizePower.Rule r) => _slot[(g,r)];
        public Guid Active() => ActivePlan;
        public string Label(Guid scheme) => "synthetic";
        public bool CanEdit(WindowsOptimizePower.Rule row) => true;
        public bool HasReadableBattery() => true;
        public bool SupportsLegacyEnergySaver() => true;
        public bool HasRecognizedWirelessInterface() => true;
        public bool WirelessDefinitionMatches(WindowsOptimizePower.Rule row) => row.RequiresWireless && Defined.SequenceEqual(new uint[] { 0, 1, 2, 3 });
        public bool DefinesChoice(WindowsOptimizePower.Rule row,uint index) => Defined.Contains(index);
        public bool TryRead(Guid scheme,WindowsOptimizePower.Rule row,out uint value) => _slot.TryGetValue((scheme,row),out value);

        public bool TryWrite(Guid scheme,WindowsOptimizePower.Rule row,uint value)
        {
            if (scheme != ActivePlan || !Defined.Contains(value)) return false;
            Changes.Add(new Change(scheme,row,value));
            Put(scheme,row,value);
            return true;
        }
        public bool Activate(Guid scheme) => scheme == ActivePlan;
    }

    private sealed class DesktopFixture(Plans plans) : IWindowsPreferenceHost
    {
        private WindowsOptimizePower.Coordinator Power => new(plans);
        public PreferenceDesktop Desktop() => new("fake-power-contracts",1,7,99);
        public PreferenceReading Read(Setting setting) => setting.Kind == Argument.SchemeValue
            ? Power.Read(setting) : new("",[],"fixture unsupported");

        public bool Request(Setting setting,string expected,string value,PreferenceDesktop desktop) =>
            desktop == Desktop() && setting.Kind == Argument.SchemeValue && Power.Request(setting,expected,value);

        public bool PageAvailable(string id) => false;
        public void OpenPage(string id) => throw new InvalidOperationException();
    }

    private static JsonElement Obs(object output) => JsonSerializer.SerializeToElement(output);
    private static bool Success(object output) => Obs(output).GetProperty("ok").GetBoolean();
    private static JsonElement Observe(WindowsOptimizeService service,string id) =>
        Obs(service.GetAllStates()).GetProperty("states").GetProperty(id);
    private static string Approve(WindowsOptimizeService service,string id,int index,JsonElement view)
    {
        var resp=Obs(service.PreviewItem(id,index,index<0,view.GetProperty("observation").GetString()!));
        Must(Success(resp), id + " preview: " + resp);
        return resp.GetProperty("token").GetString()!;
    }
    private static void Must(bool enough,string reason)
    {
        if (!enough) throw new InvalidOperationException(reason);
    }
}
