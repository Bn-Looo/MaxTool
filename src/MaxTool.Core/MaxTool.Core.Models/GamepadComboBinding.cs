using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class GamepadComboBinding
{
	public bool Enabled { get; set; }

	public List<string> Buttons { get; set; } = new List<string>();


	public string DisplayText
	{
		get
		{
			if (Buttons.Count != 0)
			{
				return string.Join(" + ", Buttons);
			}
			return "未绑定";
		}
	}
}
