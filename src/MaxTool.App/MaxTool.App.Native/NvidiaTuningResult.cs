using System;

namespace MaxTool.App.Native;

public sealed class NvidiaTuningResult
{
	public bool Ok { get; set; }

	public string Message { get; set; } = string.Empty;


	public bool Verified { get; set; }

	public bool RolledBack { get; set; }

	public string VerifiedAdapterIdentity { get; set; } = string.Empty;


	public int GraphicsDeltaKhz { get; set; }

	public int MemoryDeltaKhz { get; set; }

	public int[] AnchorVoltages { get; set; } = Array.Empty<int>();
    public int[] AppliedDeltasKhz { get; set; } = Array.Empty<int>();


	internal bool CustomCurve { get; set; }

	internal string OriginalStockFingerprint { get; set; } = string.Empty;

}
