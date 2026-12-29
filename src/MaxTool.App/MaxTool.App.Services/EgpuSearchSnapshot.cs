using System.Collections.Generic;

namespace MaxTool.App.Services;

public sealed class EgpuSearchSnapshot
{
	public bool Running { get; set; }

	public string Stage { get; set; } = string.Empty;


	public string Detail { get; set; } = string.Empty;


	public double Percent { get; set; }

	public int? AnchorMv { get; set; }

	public double? AnchorMhz { get; set; }

	public double? PowerW { get; set; }

	public int? TempC { get; set; }

	public string SessionId { get; set; } = string.Empty;


	public string Result { get; set; } = string.Empty;


	public List<EgpuProposal> Plans { get; set; } = new List<EgpuProposal>();

}
