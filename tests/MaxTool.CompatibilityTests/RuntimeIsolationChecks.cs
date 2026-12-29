using System.IO.MemoryMappedFiles;
using System.Text;
using MaxTool.App.Native;
using MaxTool.Core.Config;
using MaxTool.Core.Models;
using MaxTool.Core.Services;

internal static class RuntimeIsolationChecks
{
    private const int ArrayOffset = 64;
    private const int Owner = 256;

    internal static void Run(Action<bool, string> verify)
    {
        VerifyFocus(verify);
        VerifyDataOverride(verify);
        VerifyPresent(verify);
        VerifyTraceLifecycle(verify);
        VerifyOverlayMemory(verify);
        verify(GpdV2PacketCodec.ResolveKeyLabel(0x0069).Contains("MaxTool", StringComparison.Ordinal) &&
            GpdV2PacketCodec.ResolveShortKeyLabel(0x0069) == "F14",
            "The GPD F14 display name belongs to MaxTool without changing its protocol code or short label.");
    }

    private static void VerifyFocus(Action<bool, string> verify)
    {
        bool pass = true;
        for (int mask = 0; mask < 256; mask++)
        {
            bool Has(int flag) => (mask & flag) != 0;
            string? expected = Has(64) ? null :
                Has(1) && (Has(2) || Has(16) || Has(32) || Has(128)) ? "qam"
                : Has(4) && (Has(8) || Has(16)) ? "console" : null;
            string? actual = FrontendFocusArbitrator.ResolveActiveUiTarget(
                Has(1), Has(2), Has(4), Has(8), Has(16), Has(32), Has(64), Has(128));
            pass &= expected == actual;
        }
        verify(pass, "All 256 supported controller/overlay visibility and keyboard combinations match the 0.52 route contract.");
        verify(FrontendFocusArbitrator.ShouldEngageCloseFocusShield(false, 350, false) &&
            !FrontendFocusArbitrator.ShouldEngageCloseFocusShield(false, 351, false) &&
            FrontendFocusArbitrator.ShouldEngageCloseFocusShield(false, -1, true),
            "Only held controls, Escape, or a recent close trigger holds game focus during the release drain.");
        verify(FrontendFocusArbitrator.ShouldReassertQamForeground(true, 449, 10, false) &&
            !FrontendFocusArbitrator.ShouldReassertQamForeground(true, 450, 10, false) &&
            !FrontendFocusArbitrator.ShouldReassertQamForeground(true, double.NaN, 10, false),
            "Window focus reassertion ends at the grace window.");
        verify(FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 450, 12, 300, 99, false) &&
            !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 800, 12, 300, 99, false,
                expectedWindow: 12) &&
            !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 800, 12, 300, 99, false,
                activeIsElevated: true),
            "After the grace window, only a verified, unexpected external foreground dismisses the side panel.");
    }

    private static void VerifyTraceLifecycle(Action<bool, string> verify)
    {
        var conflict = new TraceFixture { StartStatus = 183 }; // name conflict; a returned out value has no authority
        using (var tracker = new EtwPresentFpsTracker(conflict))
        {
            tracker.Start();
            verify(!tracker.IsRunning && conflict.Stopped.Length == 0 && conflict.Closed.Length == 0,
                "A trace name conflict never issues stop, even if the native output parameter is nonzero.");
        }

        var noProvider = new TraceFixture { AllowProviders = false };
        using (var tracker = new EtwPresentFpsTracker(noProvider))
        {
            tracker.Start();
            verify(!tracker.IsRunning && noProvider.Stopped.SequenceEqual([44UL]) && noProvider.Closed.Length == 0,
                "Failure to subscribe cleans up only the controller created by this attempt.");
        }

        var noConsumer = new TraceFixture { Consumer = ulong.MaxValue };
        using (var tracker = new EtwPresentFpsTracker(noConsumer))
        {
            tracker.Start();
            verify(!tracker.IsRunning && noConsumer.Stopped.SequenceEqual([44UL]) && noConsumer.Closed.Length == 0,
                "Consumer open failure closes the held controller without touching another consumer.");
        }

        var working = new TraceFixture();
        using (var tracker = new EtwPresentFpsTracker(working))
        {
            tracker.Start();
            bool reading = working.Reading.Wait(TimeSpan.FromSeconds(5));
            tracker.Start(); // idempotent, not a second capture
            tracker.Dispose();
            verify(reading && !tracker.IsRunning && working.Starts == 1 &&
                working.Stopped.SequenceEqual([44UL]) && working.Closed.SequenceEqual([88UL]) &&
                working.StartName == working.StopName,
                "Normal teardown closes the exact created controller and consumer once.");
        }

        var earlyEnd = new TraceFixture { EndImmediately = true };
        using (var tracker = new EtwPresentFpsTracker(earlyEnd))
        {
            tracker.Start();
            bool observedStop = earlyEnd.Ended.Wait(TimeSpan.FromSeconds(5));
            verify(observedStop && !tracker.IsRunning && earlyEnd.Stopped.SequenceEqual([44UL]) &&
                earlyEnd.Closed.SequenceEqual([88UL]),
                "An ended consumer independently retires its session and marks the telemetry unavailable.");
        }
    }

    private sealed class TraceFixture : EtwPresentFpsTracker.ITraceTransport
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<ulong> _stopped = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<ulong> _closed = new();
        internal ulong[] Stopped => _stopped.ToArray();
        internal ulong[] Closed => _closed.ToArray();
        internal uint StartStatus, Starts;
        internal ulong Consumer = 88;
        internal bool AllowProviders = true, EndImmediately;
        internal string? StartName, StopName;
        internal readonly ManualResetEventSlim Reading = new(false), Ended = new(false), _exit = new(false);

        public uint Start(string sessionName, out ulong controller)
        {
            Starts++;
            StartName = sessionName;
            controller = 44;
            return StartStatus;
        }
        public bool Subscribe(ulong controller, Guid provider, ulong keywords) => controller == 44 && AllowProviders;
        public ulong Open(string sessionName, EtwPresentFpsTracker.EventTraceBufferCallback buffer,
            EtwPresentFpsTracker.EventRecordCallback record) => sessionName == StartName ? Consumer : 0;
        public void Read(ulong consumer)
        {
            if (consumer != 88) throw new InvalidOperationException("wrong synthetic consumer");
            Reading.Set();
            if (!EndImmediately) _exit.Wait(TimeSpan.FromSeconds(4));
        }
        public void Stop(ulong controller, string sessionName)
        {
            StopName = sessionName;
            _stopped.Enqueue(controller);
            _exit.Set();
        }
        public void Close(ulong consumer)
        {
            _closed.Enqueue(consumer);
            Ended.Set();
        }
    }

    private static void VerifyDataOverride(Action<bool, string> verify)
    {
        const string current = "MAXTOOL_DATA_ROOT";
        const string previous = "HALODECK_DATA_ROOT";
        var target = EnvironmentVariableTarget.Process;
        string? beforeCurrent = Environment.GetEnvironmentVariable(current, target);
        string? beforePrevious = Environment.GetEnvironmentVariable(previous, target);
        try
        {
            Environment.SetEnvironmentVariable(current, "current-fixture", target);
            Environment.SetEnvironmentVariable(previous, "previous-fixture", target);
            verify(MaxToolPaths.GetAppDataOverride() == "current-fixture", "New launcher data root wins when both env names are present.");
            Environment.SetEnvironmentVariable(current, null, target);
            verify(MaxToolPaths.GetAppDataOverride() == null, "Retired launcher env alias is not accepted; only MAXTOOL_DATA_ROOT is honored.");
            Environment.SetEnvironmentVariable(previous, null, target);
            verify(MaxToolPaths.GetAppDataOverride() == null, "An override lookup does not create a default or legacy directory.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(current, beforeCurrent, target);
            Environment.SetEnvironmentVariable(previous, beforePrevious, target);
        }
    }

    private static void Feed(PresentSamples book, int pid, int source, int count, int delta, long first,
        bool generated = false)
    {
        for (int i = 0; i < count; i++)
            book.Record(pid, source, first + (long)i * delta, generated);
    }

    private static void VerifyPresent(Action<bool, string> verify)
    {
        var firstName = EtwPresentFpsTracker.SessionIdentifier(100, Guid.NewGuid());
        var nextName = EtwPresentFpsTracker.SessionIdentifier(100, Guid.NewGuid());
        verify(firstName.StartsWith("MaxTool-FPS-100-", StringComparison.Ordinal) && firstName != nextName,
            "ETW session identifiers use the MaxTool namespace without sharing an old session name.");

        var data = new PresentSamples(1000);
        Feed(data, 33, 1, 81, 12, 50_000); // faster fallback source under same PID
        Feed(data, 33, 0, 51, 20, 50_000); // authoritative DXGI source
        Feed(data, 57, 2, 101, 10, 50_000);
        Feed(data, 100, 0, 151, 6, 50_000, generated: true);
        verify(data.Pick(51_000, 33, generated: false) is { Pid: 33, Fps: 50, FrameMs: 20.0 },
            "Present sources are not double-counted, and an explicit game PID takes precedence.");
        verify(data.Pick(51_000, 100, generated: false) is { Pid: 57, Fps: 100 } &&
            data.Pick(51_000, 0, generated: true) is { Pid: 100, Fps: 167 },
            "Generated output is measured separately and cannot override game FPS.");
        verify(data.Pick(53_501, 0, generated: false) == null, "A frame stream ages out rather than repeating a stale FPS.");

        var cadence = new PresentSamples(1000);
        Feed(cadence, 42, 0, 99, 20, 20_000);
        cadence.Record(42, 0, 22_010, false);
        cadence.Record(42, 0, 22_110, false);
        cadence.Record(42, 0, 22_110, false); // duplicate
        cadence.Record(42, 0, 22_000, false); // out of order
        verify(cadence.Pick(22_110, 42, false, tailPercent: 1) is { LowFps: 10.0 } &&
            cadence.Pick(22_110, 42, false, tailPercent: 2) is { LowFps: 13.3 },
            "Tail percentage uses real intervals, ignoring duplicate and reordered timestamps.");

        Feed(cadence, 42, 0, 4, 20, 32_000);
        verify(cadence.Pick(32_060, 42, false, tailPercent: 1) is { Fps: 50, LowFps: null },
            "A pause starts a new sequence instead of stitching old lows into recent state.");

        var slow = new PresentSamples(1000);
        Feed(slow, 15, 0, 4, 750, 10_000);
        verify(slow.Pick(12_250, 0, false) is { Pid: 15, Fps: 1, FrameMs: 750.0 },
            "Sparse content uses a measured two-second fallback.");
        var ranked = new PresentSamples(1000);
        Feed(ranked, 19, 0, 600, 20, 1_000);
        Feed(ranked, 21, 0, 600, 20, 1_000);
        verify(ranked.Pick(12_980, 0, false, tailPercent: 1) is { Pid: 19, Fps: 50, LowFps: 50.0 },
            "Ring wrap keeps a bounded sequence and equal choices have a stable tie-breaker.");
        for (int pid = 1000; pid < 1300; pid++)
            ranked.Record(pid, 0, pid + 13_000, false);
        verify(ranked.Count == 128 && ranked.Pick(14_300, 19, false) == null,
            "Old process history is bounded and evicted under churn.");
    }

    private static void VerifyOverlayMemory(Action<bool, string> verify)
    {
        const int small = 512;
        using var map = MemoryMappedFile.CreateNew(null, ArrayOffset + 5 * small);
        using var view = map.CreateViewAccessor();
        Header(view, 0x00020000, small, 5);
        Write(view, Slot(small, 1) + Owner, "HaloDeck");
        Write(view, Slot(small, 1), "other legacy overlay");
        Write(view, Slot(small, 2) + Owner, "MaxTool");
        Write(view, Slot(small, 2), "another MaxTool overlay");

        // Do not dispose these clients through their live RTSS cleanup path.
        // Every claim/release below is routed to this anonymous mapping only.
        var a = new RtssSharedMemoryClient();
        var b = new RtssSharedMemoryClient();
        var c = new RtssSharedMemoryClient();
        verify(a.UpdateMappedOsd(view, "frame A", null, out bool aReady) && aReady &&
            b.UpdateMappedOsd(view, "frame B", null, out bool bReady) && bReady,
            "Two current clients use the same production protocol against their own anonymous mapping slots.");
        var one = Read(view, Slot(small, 3) + Owner);
        var two = Read(view, Slot(small, 4) + Owner);
        verify(one.StartsWith("MaxTool-", StringComparison.Ordinal) && two.StartsWith("MaxTool-", StringComparison.Ordinal) &&
            one != two && Read(view, Slot(small, 3)) == "frame A" && Read(view, Slot(small, 4)) == "frame B" &&
            Read(view, Slot(small, 0) + Owner) == "", "Unique owner tags separate clients and never use RTSS slot zero.");
        verify(!c.UpdateMappedOsd(view, "overflow", null, out bool cReady) && cReady &&
            Read(view, Slot(small, 1)) == "other legacy overlay" && Read(view, Slot(small, 2)) == "another MaxTool overlay",
            "A full mapping does not reclaim legacy, foreign, or generic MaxTool owner slots.");
        Write(view, Slot(small, 3) + Owner, "external reassignment");
        Write(view, Slot(small, 3), "external text");
        verify(!a.ReleaseMappedOsd(view) && Read(view, Slot(small, 3)) == "external text" &&
            b.ReleaseMappedOsd(view) && Read(view, Slot(small, 4) + Owner) == "" &&
            Read(view, Slot(small, 4)) == "" && Read(view, Slot(small, 1)) == "other legacy overlay" &&
            view.ReadUInt32(32) == 3, "A lost claim cannot clear someone else's OSD; release changes only the current owner's frame.");
        Header(view, 0x00020000, small, 65);
        verify(!c.UpdateMappedOsd(view, "bad header", null, out bool initialized) && !initialized,
            "A malformed slot table is not treated as a valid writable mapping.");

        const int richSize = 299520;
        const int primaryExt = 512;
        const int objects = 4608;
        const int secondaryExt = 266752;
        using var rich = MemoryMappedFile.CreateNew(null, ArrayOffset + 2 * richSize);
        using var extended = rich.CreateViewAccessor();
        Header(extended, 0x00020014, richSize, 2);
        long row = Slot(richSize, 1);
        Write(extended, row, "stale");
        Write(extended, row + secondaryExt, "stale second text");
        verify(c.UpdateMappedOsd(extended, "only one text segment", [11,22,33,44], out bool richReady) && richReady &&
            Read(extended, row) == "" && Read(extended, row + primaryExt) == "only one text segment" &&
            Read(extended, row + secondaryExt) == "" && extended.ReadByte(row + objects) == 11,
            "Current RTSS layout publishes one extended text line plus its separate embedded object.");
        verify(c.ReleaseMappedOsd(extended) && Read(extended, row + primaryExt) == "" &&
            extended.ReadUInt32(row + objects) == 0 && Read(extended, row + Owner) == "",
            "Releasing an owned rich slot removes both text and embedded object before making it free.");
    }

    private static long Slot(int size, int index) => ArrayOffset + (long)index * size;

    private static void Header(MemoryMappedViewAccessor view, uint version, uint size, uint count)
    {
        view.Write(0, 0x52545353u);
        view.Write(4, version);
        view.Write(20, size);
        view.Write(24, (uint)ArrayOffset);
        view.Write(28, count);
    }

    private static void Write(MemoryMappedViewAccessor view, long offset, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text + "\0");
        view.WriteArray(offset, bytes, 0, bytes.Length);
    }

    private static string Read(MemoryMappedViewAccessor view, long offset)
    {
        byte[] bytes = new byte[64];
        view.ReadArray(offset, bytes, 0, bytes.Length);
        int stop = Array.IndexOf(bytes, (byte)0);
        return Encoding.ASCII.GetString(bytes, 0, stop >= 0 ? stop : bytes.Length);
    }
}
