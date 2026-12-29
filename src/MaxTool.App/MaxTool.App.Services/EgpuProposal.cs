namespace MaxTool.App.Services;

public sealed class EgpuProposal
{
	public string Proposal { get; set; } = string.Empty;


	public int CapMv { get; set; }

	public double CapMhz { get; set; }

	public double PowerW { get; set; }

	public double PerfPercent { get; set; }

	public bool Validated { get; set; }

	public string SessionId { get; set; } = string.Empty;

}
