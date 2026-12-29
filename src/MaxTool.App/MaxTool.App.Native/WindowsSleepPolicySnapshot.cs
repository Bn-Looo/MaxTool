namespace MaxTool.App.Native;

public sealed class WindowsSleepPolicySnapshot
{
	public string SchemeGuid { get; set; } = string.Empty;


	public string SchemeName { get; set; } = string.Empty;


	public int? AcPowerButton { get; set; }

	public int? DcPowerButton { get; set; }

	public int? AcLidAction { get; set; }

	public int? DcLidAction { get; set; }

	public int? AcPcieAspm { get; set; }

	public int? DcPcieAspm { get; set; }

	public int? AcUsbSuspend { get; set; }

	public int? DcUsbSuspend { get; set; }

	public int? AcWakeTimers { get; set; }

	public int? DcWakeTimers { get; set; }

	public int? AcDisplayTimeoutSec { get; set; }

	public int? DcDisplayTimeoutSec { get; set; }

	public int? AcSleepTimeoutSec { get; set; }

	public int? DcSleepTimeoutSec { get; set; }

	public int? AcHibernateTimeoutSec { get; set; }

	public int? DcHibernateTimeoutSec { get; set; }

	public bool? AcRequireWakePassword { get; set; }

	public bool? DcRequireWakePassword { get; set; }

	public int? AcStandbyNetwork { get; set; }

	public int? DcStandbyNetwork { get; set; }

	public string Error { get; set; } = string.Empty;


	public bool Ok
	{
		get
		{
			if (string.IsNullOrEmpty(Error))
			{
				return !string.IsNullOrEmpty(SchemeGuid);
			}
			return false;
		}
	}
}
