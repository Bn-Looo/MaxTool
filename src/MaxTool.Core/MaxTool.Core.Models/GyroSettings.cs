using System.Text.Json.Serialization;

namespace MaxTool.Core.Models;

public sealed class GyroSettings
{
	public string Mode { get; set; } = "off";


	public string AimOutputTarget { get; set; } = "mouse";


	public string TriggerBehavior { get; set; } = "hold";


	public string Activation { get; set; } = "lt";


	public string HorizontalAxis { get; set; } = "yaw";


	public double SensitivityX { get; set; } = 1.0;


	public double SensitivityY { get; set; } = 1.0;


	public double DeadzoneDegPerSec { get; set; } = 0.8;


	public double StickAntiDeadzone { get; set; } = 0.15;


	public bool StickPassthrough { get; set; } = true;


	public double Smoothing { get; set; } = 0.25;


	public bool InvertX { get; set; }

	public bool InvertY { get; set; }

	public bool SwapXY { get; set; } = true;


	public int DsuPort { get; set; } = 26760;


	public double BiasX { get; set; }

	public double BiasY { get; set; }

	public double BiasZ { get; set; }

	public bool UseOneEuroFilter { get; set; }

	public double OneEuroMinCutoff { get; set; } = 0.07;


	public double OneEuroBeta { get; set; } = 0.07;


	public string GainButton { get; set; } = "";


	public double GainMultiplier { get; set; } = 1.5;


	[JsonIgnore]
	public bool MouseEnabled
	{
		get
		{
			string mode = Mode;
			if (mode == "mouse" || mode == "both")
			{
				return true;
			}
			return false;
		}
	}

	[JsonIgnore]
	public bool StickEnabled
	{
		get
		{
			bool flag = MouseEnabled;
			if (flag)
			{
				string aimOutputTarget = AimOutputTarget;
				flag = ((aimOutputTarget == "right_stick" || aimOutputTarget == "left_stick") ? true : false);
			}
			return flag;
		}
	}

	[JsonIgnore]
	public bool Ps4Ds4Enabled
	{
		get
		{
			if (MouseEnabled)
			{
				return AimOutputTarget == "ps4_ds4";
			}
			return false;
		}
	}

	[JsonIgnore]
	public bool VirtualPadEnabled
	{
		get
		{
			if (!StickEnabled)
			{
				return Ps4Ds4Enabled;
			}
			return true;
		}
	}

	[JsonIgnore]
	public bool DsuEnabled
	{
		get
		{
			string mode = Mode;
			if (mode == "dsu" || mode == "both")
			{
				return true;
			}
			return false;
		}
	}
}
