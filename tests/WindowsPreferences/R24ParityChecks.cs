using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

// r24: the old 0.52 catalog entries left as partial/candidate. Each check
// pins the compiled rule to the same storage address and the same stored
// choices as 0.52. It proves code-level equivalence only, not rendered effect.
internal static class R24ParityChecks
{
    private static int checks;

    private static void Must(bool ok, string what)
    {
        checks++;
        if (!ok) throw new InvalidOperationException("R24 parity: " + what);
    }

    internal static void Run()
    {
        const string advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string dwm = @"Software\Microsoft\Windows\DWM";
        const string delivery = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        (string Id, string Key, string Field)[] userRows =
        [
            ("taskbar.animations", advanced, "TaskbarAnimations"),
            ("explorer.translucent-selection", advanced, "ListviewAlphaSelect"),
            ("desktop.icon-label-shadow", advanced, "ListviewShadow"),
            ("taskbar.peek-desktop", dwm, "EnableAeroPeek"),
            ("taskbar.cache-thumbnails", dwm, "AlwaysHibernateThumbnails"),
            ("alerts.pane-suggestions", delivery, "SystemPaneSuggestionsEnabled"),
            ("start.track-local-apps", advanced, "Start_TrackProgs"),
            ("explorer.cloud-availability-icons", advanced, "NavPaneShowAllCloudStates"),
        ];
        foreach (var (id, key, field) in userRows)
        {
            Setting row = ById[id];
            var rule = WindowsOptimizeUserAppearance.Definition(row);
            Must(row.Kind == Argument.UserAppearance && rule.Key == key && rule.Field == field,
                id + " is the same 0.52 user preference key and value");
            Must(row.Choices.Select(c => c.Value).SequenceEqual(new[] { "1", "0" }),
                id + " stores the same 1/0 choices as 0.52");
            Must(WindowsOptimizeUserAppearance.LegalOriginal(rule, "1") &&
                WindowsOptimizeUserAppearance.LegalOriginal(rule, "0"),
                id + " accepts the old explicit values");
            foreach (int build in new[] { 22621, 26100, 26300 })
                Must(WindowsOptimizeUserAppearance.IsVersionSupported(rule, build), id + " available on build " + build);
        }
        foreach (string id in new[] { "taskbar.peek-desktop", "taskbar.cache-thumbnails", "alerts.pane-suggestions" })
            Must(WindowsOptimizeUserAppearance.IsVersionSupported(WindowsOptimizeUserAppearance.Definition(ById[id]), 17763) &&
                WindowsOptimizeUserAppearance.Definition(ById[id]).BeforeBuild == 0,
                id + " has no upper build gate; 0.52 exposed it on every supported build");

        // Folder tips: 0.52 enabled = remove the value (system default), disabled = explicit 0.
        Setting tip = ById["explorer.folder-tip-details"];
        Must(tip.Kind == Argument.ShellView &&
            tip.Choices.Select(c => c.Value).SequenceEqual(new[] { "default", "1", "0" }),
            "folder tips keep 0.52 delete-as-enabled plus explicit 1/0");

        // Power rows: same setting GUID, same option index range, AC and DC apart.
        (string Id, string Guid, int Count)[] powerRows =
        [
            ("usb3-link", "d4e98f31-5ffe-4ce1-be31-1b38b384c009", 4),
            ("perf-rise", "465e1f50-b610-473a-ab58-00d1077dc418", 4),
            ("perf-fall", "40fbefc7-2e9d-4d25-a185-0cfd8574bac6", 3),
        ];
        foreach (var (id, guid, count) in powerRows)
        foreach (bool battery in new[] { false, true })
        {
            string rowId = "power." + id + (battery ? ".battery" : ".plugged");
            Setting row = ById[rowId];
            Must(row.Kind == Argument.SchemeValue && row.Power != null &&
                row.Power.Setting.ToString("D") == guid && row.Power.Battery == battery,
                rowId + " is the same 0.52 power setting GUID and AC/DC slot");
            Must(row.Choices.Select(c => c.Value).SequenceEqual(Enumerable.Range(0, count).Select(i => i.ToString())),
                rowId + " keeps the same option index range as 0.52");
            Must(row.Power!.CheckDefinition, rowId + " validates the OS definition instead of stale Attributes metadata");
        }

        Console.WriteLine("R24 PARITY PASSED (" + checks + " assertions; storage/code equivalence only, rendered effect unverified)");
    }
}
