namespace MaxTool.Core.Scheduling;

public interface ICoreControlProvider
{
	string ProviderId { get; }

	bool RequiresReboot { get; }

	CoreParkingStatusDto ReadStatus();
}
