using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class JoyConStatusDto
{
	public bool Enabled { get; set; }

	public int ConnectedCount { get; set; }

	public string OutputProfile { get; set; } = "xbox";


	public string RoutingMode { get; set; } = "auto_desktop_mouse";


	public string ActiveRoute { get; set; } = "idle";


	public string ActiveProcessName { get; set; } = string.Empty;


	public bool ViGEmInstalled { get; set; }

	public bool HidHideInstalled { get; set; }

	public bool HidHideCloaked { get; set; }

	public int? AssignedSlot { get; set; }

	public string ErrorText { get; set; } = string.Empty;


	public List<JoyConDeviceDto> Devices { get; set; } = new List<JoyConDeviceDto>();


	public List<JoyConPairDto> Pairs { get; set; } = new List<JoyConPairDto>();


	public List<JoyConAppRule> AppRules { get; set; } = new List<JoyConAppRule>();


	public Dictionary<string, string> DesktopBindings { get; set; } = new Dictionary<string, string>();


	public Dictionary<string, string> GameBindings { get; set; } = new Dictionary<string, string>();


	public JoyConLiveButtonsDto LiveButtons { get; set; } = new JoyConLiveButtonsDto();

}
