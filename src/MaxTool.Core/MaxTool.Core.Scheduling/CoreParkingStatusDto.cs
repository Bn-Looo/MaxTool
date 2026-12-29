namespace MaxTool.Core.Scheduling;

public sealed class CoreParkingStatusDto
{
	public bool Supported { get; set; } = true;


	public string ActiveSchemeGuid { get; set; } = string.Empty;


	public string ActivePowerSource { get; set; } = "ac";


	public string Preset { get; set; } = "all";


	public bool Enabled { get; set; }

	public CoreParkingTopologyDto Topology { get; set; } = new CoreParkingTopologyDto();


	public CoreParkingPowerValues Ac { get; set; } = new CoreParkingPowerValues();


	public CoreParkingPowerValues Dc { get; set; } = new CoreParkingPowerValues();


	public string Message { get; set; } = string.Empty;

	public bool HasPendingRollback { get; set; }

	public string[] UnrestoredSlots { get; set; } = System.Array.Empty<string>();
}
