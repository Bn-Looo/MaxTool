namespace MaxTool.App.Services;

public sealed class BackgroundGovernanceOptions
{
	public bool Enabled { get; set; }

	public GovernanceMode Mode { get; set; } = GovernanceMode.Smart;


	public int SampleIntervalMs { get; set; } = 2000;


	public bool EnableCpuPriority { get; set; } = true;


	public bool EnableEcoQos { get; set; } = true;


	public bool EnableTimerResolutionSuppression { get; set; } = true;


	public bool EnableIoPriority { get; set; } = true;


	public bool EnableMemoryPriority { get; set; } = true;


	public bool EnableDynamicEscalation { get; set; } = true;


	public int BalancedLoadThresholdPercent { get; set; } = 60;


	public int WideLoadThresholdPercent { get; set; } = 85;


	public int EscalationHysteresisPercent { get; set; } = 10;


	public int EscalationConfirmTicks { get; set; } = 3;


	public int MaxApplicationsPerTick { get; set; } = 24;


	public BackgroundGovernanceOptions Clone()
	{
		return (BackgroundGovernanceOptions)MemberwiseClone();
	}
}
