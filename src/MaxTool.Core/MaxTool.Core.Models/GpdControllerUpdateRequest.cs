using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class GpdControllerUpdateRequest
{
	public int RightDeadzone { get; set; }

	public int LeftDeadzone { get; set; }

	public int RumbleLevel { get; set; } = 1;


	public List<ushort>? R4ComboCodes { get; set; }

	public int? R4SingleHidCode { get; set; }

	public List<ushort>? L4ComboCodes { get; set; }

	public int? L4SingleHidCode { get; set; }
}
