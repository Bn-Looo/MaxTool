namespace MaxTool.Core.Services;

public sealed record HardwareFingerprint(string CpuVendor, int Family, int Model, int Stepping, string CpuIdentifier, string PlatformFamily, string PlatformKind, string Board, string SmuVersion, string PmTableVersion)
{
	public string Key => $"{CpuVendor}-{Family:X2}{Model:X2}-{(string.IsNullOrWhiteSpace(Board) ? "noboard" : Board)}";
}
