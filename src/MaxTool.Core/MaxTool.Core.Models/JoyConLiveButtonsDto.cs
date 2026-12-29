using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class JoyConLiveButtonsDto
{
	public List<string> Pressed { get; set; } = new List<string>();


	public double LeftStickX { get; set; }

	public double LeftStickY { get; set; }

	public double RightStickX { get; set; }

	public double RightStickY { get; set; }
}
