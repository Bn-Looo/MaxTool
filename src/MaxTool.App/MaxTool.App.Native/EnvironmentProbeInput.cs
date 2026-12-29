namespace MaxTool.App.Native;

public sealed class EnvironmentProbeInput
{
	public bool Elevated { get; init; }

	public bool ServiceRunning { get; init; }

	public bool EcReady { get; init; }

	public bool SmuReady { get; init; }

	public bool PawnIoInstalled { get; init; }

	public string DmiBoard { get; init; } = string.Empty;


	public string PmTableVersion { get; init; } = string.Empty;


	public string Manufacturer { get; init; } = string.Empty;


	public string ProductName { get; init; } = string.Empty;


	public string GpuName { get; init; } = string.Empty;


	public string CpuName { get; init; } = string.Empty;


	public bool GpdDeviceConnected { get; init; }

	public int ScreenWidth { get; init; }

	public int ScreenHeight { get; init; }

	public int ScreenDpi { get; init; }
}
