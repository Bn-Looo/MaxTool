using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class HardwareCompatProbeResult
{
	public string AppVersion { get; set; } = "";


	public string OsVersion { get; set; } = "";


	public string DmiManufacturer { get; set; } = "";


	public string DmiProductName { get; set; } = "";


	public string DmiBaseBoardProduct { get; set; } = "";


	public string DmiBaseBoardVersion { get; set; } = "";


	public string DmiBiosVersion { get; set; } = "";


	public string CpuName { get; set; } = "";


	public string GpuName { get; set; } = "";


	public bool PawnIoInstalled { get; set; }

	public bool HardwareServiceRunning { get; set; }

	public int HardwareDaemonVersion { get; set; }

	public bool SmuReady { get; set; }

	public double? HwStapmLimitWatts { get; set; }

	public bool GyroSensorAvailable { get; set; }

	public string GyroSensorDetail { get; set; } = "";


	public string GpdFirmwareX { get; set; } = "";


	public string GpdFirmwareK { get; set; } = "";


	public HardwareEcProbeSnapshot EcProbe { get; set; } = new HardwareEcProbeSnapshot();


	public List<GpdHidProbeEntry> HidDevices { get; set; } = new List<GpdHidProbeEntry>();

}
