using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class GpdControllerConfig
{
	public bool ChecksumValid { get; set; }

	public string StatusMessage { get; set; } = string.Empty;


	public string FirmwareK { get; set; } = string.Empty;


	public string FirmwareX { get; set; } = string.Empty;


	public bool Connected { get; set; }

	public int EmulationMode { get; set; }

	public int LeftDeadzone { get; set; }

	public int RightDeadzone { get; set; }

	public int RumbleLevel { get; set; } = 1;


	public List<ushort> L4ComboCodes { get; set; } = new List<ushort>();


	public string L4KeyLabel { get; set; } = string.Empty;


	public ushort L4KeyCode { get; set; }

	public int L4Slots { get; set; }

	public int L4Mode { get; set; }

	public List<ushort> R4ComboCodes { get; set; } = new List<ushort>();


	public string R4KeyLabel { get; set; } = string.Empty;


	public ushort R4KeyCode { get; set; }

	public int R4Slots { get; set; }

	public int R4Mode { get; set; }
}
