namespace MaxTool.Core.Services;

public sealed class UndervoltGuardRecord
{
	public string HardwareFingerprintKey { get; set; } = string.Empty;


	public string ParameterFingerprint { get; set; } = string.Empty;

	public string BootId { get; set; } = string.Empty;


	public string State { get; set; } = "idle";


	public string LastAttemptUtc { get; set; } = string.Empty;


	public string LastSummary { get; set; } = string.Empty;


	public int VerifyDurationSeconds { get; set; } = 15;


	public int VerifySeq { get; set; }
}
