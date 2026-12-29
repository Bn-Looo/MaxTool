namespace MaxTool.Core.Models;

public sealed class JoyConPairConfig
{
	public string PairId { get; set; } = string.Empty;


	public string LeftDeviceId { get; set; } = string.Empty;


	public string RightDeviceId { get; set; } = string.Empty;


	public JoyConPairMode Mode { get; set; }
}
