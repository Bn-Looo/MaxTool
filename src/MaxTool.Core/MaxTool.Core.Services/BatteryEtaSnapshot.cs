namespace MaxTool.Core.Services;

public readonly record struct BatteryEtaSnapshot(int? Minutes, BatteryEtaSource Source)
{
	public static BatteryEtaSnapshot None => new BatteryEtaSnapshot(null, BatteryEtaSource.None);
}
