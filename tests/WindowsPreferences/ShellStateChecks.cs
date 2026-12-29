using System.Runtime.InteropServices;
using System.Text.Json;
using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;
using static MaxTool.App.Native.WindowsOptimizeShellState;

internal static class ShellStateChecks
{
    internal static void Run()
    {
        int checks = 0;
        void Pass(bool condition, string assertion)
        {
            if (!condition) throw new InvalidOperationException("FAILED: " + assertion);
            Console.WriteLine($"PASS Shell options [{++checks}] {assertion}");
        }

        Pass(Marshal.SizeOf<ShellState>() == 32 && Marshal.OffsetOf<ShellState>(nameof(ShellState.ExtendedFlags)).ToInt32() == 28,
            "Win32 SHELLSTATE layout includes both DWORD packs");
        var caps = new Fake();
        foreach (var mature in CreateRows())
            Pass(ById.ContainsKey(mature.Id), "first-phase production dispatch includes " + mature.Id);

        // The standalone fixture never opens the real registry, Shell or desktop.
        var active = CreateRows().Concat(CreateNavigationRows()).Where(s => ById.ContainsKey(s.Id)).ToArray();
        const string account = "AAAA0000AAAA0000AAAA0000AAAA0000AAAA0000AAAA0000AAAA0000AAAA0000";
        foreach (var spec in active)
        foreach (string prior in spec.Get == 0 ? new[] { "default", "1", "0" } : new[] { "0", "1" })
        {
            using var owned = new Fixture();
            caps = new Fake();
            if (spec.Get == 0) caps.Tip = prior;
            else caps.Force(spec.Get, prior == "1");
            var host = new Host(caps, new(account, 1, 3, 4));
            var s = new WindowsOptimizeService(host, owned.Store, () => 10);
            string id = spec.Id;
            string initial = Read(spec, caps).Raw;
            int initialIndex = Array.FindIndex(spec.Choices, c => c.Value == initial);
            Pass(initialIndex >= 0 && initial == prior, id + " initial raw value verified: " + initial);
            int next = (initialIndex + 1) % spec.Choices.Length;
            string target = spec.Choices[next].Value;
            var original = Status(s, id);
            var pending = ToJson(s.PreviewItem(id, next, false, Token(original, "observation")));
            Pass(Ok(pending) && caps.Writes == 0, id + " current proof + preview, no write");
            string lease = Token(pending, "token");

            // ApplyState reads the observed value and owns the one-use lease.
            var applied = ToJson(s.ApplyState(id, next, lease));
            string afterWrite = Read(spec, caps).Raw;
            Pass(Ok(applied) && afterWrite == target && caps.Writes == 1,
                $"{id} selected slot write: prior={initial}; requested={target}; readback={afterWrite}");
            Pass(!Ok(ToJson(s.ApplyState(id, next, lease))) && caps.Writes == 1, id + " cannot replay confirmation");
            var confirmed = Status(s, id);
            var reverting = ToJson(s.PreviewItem(id, -1, true, Token(confirmed, "observation")));
            Pass(Ok(reverting), id + " readback file/lease permits restore");
            string restore = Token(reverting, "token");
            if (id == "explorer.folder-tip-details")
                caps.Tip = "0" == spec.Choices[next].Value ? "1" : "0";
            else
                caps.Force(spec.Get, initial == "1");
            Pass(!Ok(ToJson(s.RevertItem(id, restore))) && caps.Writes == 1, id + " changed after preview: does not overwrite");
            if (id == "explorer.folder-tip-details") caps.Tip = spec.Choices[next].Value;
            else caps.Force(spec.Get, spec.Choices[next].Value == "1");
            var fresh = ToJson(s.PreviewItem(id, -1, true, Token(Status(s, id), "observation")));
            var restored = ToJson(s.RevertItem(id, Token(fresh, "token")));
            string afterRestore = Read(spec, caps).Raw;
            Pass(Ok(restored) && afterRestore == initial && caps.Writes == 2 &&
                (caps.Lower & 0x80000000) != 0 && (caps.Upper & 0x80000000) != 0,
                $"{id} restored exact original (not a factory reset): requested-prior={initial}; readback={afterRestore}; neighbor bits preserved");

            caps.Blocked = true;
            var blocked = Status(s, id);
            Pass(!blocked.GetProperty("canApply").GetBoolean() &&
                !Request(spec, initial, spec.Choices[next].Value, caps) && caps.Writes == 2,
                id + " user/organization policy guard");
            if (spec.Get != 0)
            {
                caps.Blocked = false;
                caps.IgnoredRead = true;
                Pass(!Status(s, id).GetProperty("canApply").GetBoolean(), id + " ignored void getter never counts as confirmed");
            }
        }
        Console.WriteLine($"{checks} Shell preference assertions. {active.Length} production settings through isolated fake host, no registry or real GUI touched.");
    }

    private static JsonElement Status(WindowsOptimizeService service, string id) => ToJson(service.GetAllStates()).GetProperty("states").GetProperty(id);
    private static JsonElement ToJson(object value) => JsonSerializer.SerializeToElement(value);
    private static bool Ok(JsonElement r) => r.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True;
    private static string Token(JsonElement r, string name) => r.GetProperty(name).GetString() ?? throw new InvalidOperationException(name);

    private sealed class Host(Fake fake, PreferenceDesktop desk) : IWindowsPreferenceHost
    {
        public PreferenceDesktop Desktop() => desk;
        public PreferenceReading Read(Setting setting) => WindowsOptimizeShellState.Read(setting, fake);
        public bool Request(Setting setting, string expected, string value, PreferenceDesktop desktop) =>
            desktop == desk && WindowsOptimizeShellState.Request(setting, expected, value, fake);
        public void OpenPage(string id) => throw new InvalidOperationException("No GUI in this fixture.");
    }

    private sealed class Fake : IAccess
    {
        public uint Lower = 0x80000000, Upper = 0x80000000;
        public string Tip = "default";
        public bool Blocked, IgnoredRead;
        public int Writes;
        private static (bool Upper, uint Bit) Position(uint selector) => selector switch
        {
            0x02000000 => (true, 1u << 5),
            0x01000000 => (true, 1u << 4),
            0x00000002 => (false, 1u << 1),
            0x00000001 => (false, 1),
            0x00040000 => (false, 1u << 15),
            0x00080000 => (true, 1),
            0x00002000 => (false, 1u << 11),
            0x00000008 => (false, 1u << 4),
            0x04000000 => (true, 1u << 6),
            0x00800000 => (true, 1u << 3),
            _ => throw new InvalidOperationException("Fixture received unapproved selector.")
        };
        public string? Block(bool thumbnails) => Blocked ? "policy" : null;
        public void Transfer(ref ShellState state, uint selector, bool write)
        {
            var (upper, bit) = Position(selector);
            ref uint store = ref (upper ? ref Upper : ref Lower);
            ref uint wire = ref (upper ? ref state.ExtendedFlags : ref state.Flags);
            if (write)
            {
                if (Blocked || (wire & ~bit) != 0)
                    throw new InvalidOperationException("Unexpected write or nonselected field.");
                store = (store & ~bit) | (wire & bit);
                ++Writes;
            }
            else if (!IgnoredRead)
                wire = (wire & ~bit) | (store & bit);
        }
        public void Force(uint selector, bool enabled)
        {
            var (upper, bit) = Position(selector);
            ref uint field = ref (upper ? ref Upper : ref Lower);
            field = (field & ~bit) | (enabled ? bit : 0);
        }
        public string ReadTipSize() => Tip;
        public bool WriteTipSize(string expected, string value)
        {
            if (Blocked || Tip != expected) return false;
            Tip = value;
            ++Writes;
            return true;
        }
    }
}
