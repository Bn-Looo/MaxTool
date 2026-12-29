namespace MaxTool.Core.Models;

public sealed class TrainerProgressInfo
{
	public string Phase { get; set; } = string.Empty;


	public double Percent { get; set; }

	public string Message { get; set; } = string.Empty;


	public long BytesReceived { get; set; }

	public long BytesTotal { get; set; }

	public TrainerProgressInfo()
	{
	}

	public TrainerProgressInfo(string phase, double percent, string message, long received = 0L, long total = 0L)
	{
		Phase = phase;
		Percent = percent;
		Message = message;
		BytesReceived = received;
		BytesTotal = total;
	}
}
