namespace MaxTool.App;

public sealed class ChargingNoticeEdge
{
	private bool? _charging;

	public bool Observe(bool hasBattery, bool validPercent, bool ac, bool charging)
	{
		if (!hasBattery || !validPercent)
		{
			_charging = null;
			return false;
		}
		bool flag = ac && charging;
		bool result = _charging == false && flag;
		_charging = flag;
		return result;
	}
}
