using System;
using System.Collections.Generic;

namespace MaxTool.App.Native;

public sealed class NvidiaTuningProbe
{
	public bool NvApiAvailable { get; set; }

	public int GpuIndex { get; set; } = -1;


	public string GpuName { get; set; } = string.Empty;


	public uint? Architecture { get; set; }

	public int AnchorCount { get; set; }

	public bool CurveReadable { get; set; }

	public string StatusText { get; set; } = "未检测";


	public string ErrorText { get; set; } = string.Empty;


	public List<(int Mv, int Mhz)> Curve { get; set; } = new List<(int, int)>();


	public int[] DeltasKhz { get; set; } = Array.Empty<int>();


	public int GraphicsDeltaKhz { get; set; }

	public int MemoryDeltaKhz { get; set; }

	public int CoreVoltDeltaUv { get; set; }

    // Explicit hardware evidence; default numeric zero is not an observation.
    internal bool P0OffsetsVerified { get; set; }
    internal int? P0MemoryDeltaKhz { get; set; }

	public long SampledAt { get; set; }

	public int? VerifiedMemoryOffsetKhz { get; set; }

	public bool FullCurveDeltaRead { get; set; }

	public string VerifiedAdapterIdentity { get; set; } = string.Empty;


	internal NvidiaExternalAttachment.Snapshot Attachment { get; set; } = new NvidiaExternalAttachment.Snapshot("unknown", "not-ready", DriverReady: false);


	internal bool LastAuthoredCurveMatches { get; set; }

	internal bool HasMemorySlots { get; set; }

	internal string StockFingerprint { get; set; } = string.Empty;


	internal long AdapterGeneration { get; set; }
}
