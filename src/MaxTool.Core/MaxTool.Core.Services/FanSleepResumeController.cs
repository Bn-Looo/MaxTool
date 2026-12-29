using System;

namespace MaxTool.Core.Services;

public sealed class FanSleepResumeController
{
	public const int FallbackTempC = 48;

	public const int MinValidTempC = 1;

	public const int MaxValidTempC = 115;

	public static readonly TimeSpan ClientHeartbeatTimeout = TimeSpan.FromSeconds(4.0);

	public static readonly TimeSpan AutonomousFallbackTimeout = TimeSpan.FromSeconds(20.0);

	public static readonly TimeSpan SuspendIgnoreClientGrace = TimeSpan.FromSeconds(2.0);

	private const string ModeAuto = "auto";

	private const string ModeManual = "manual";

	private const string ModeCurve = "curve";

	private static readonly TimeSpan[] ResumeBurstDelays = new TimeSpan[5]
	{
		TimeSpan.FromMilliseconds(500.0),
		TimeSpan.FromSeconds(2.0),
		TimeSpan.FromSeconds(5.0),
		TimeSpan.FromSeconds(10.0),
		TimeSpan.FromSeconds(16.0)
	};

	private string _desiredMode = "auto";

	private bool _suspended;

	private DateTime _suspendedAtUtc = DateTime.MinValue;

	private DateTime _clientHeartbeatUtc = DateTime.MinValue;

	private int _clientTempC = 48;

	private DateTime _clientTempUtc = DateTime.MinValue;

	private DateTime _graceStartedUtc = DateTime.MinValue;

	private bool _awaitingEcReinit;

	private DateTime _burstStartUtc = DateTime.MinValue;

	private int _nextBurstIndex = ResumeBurstDelays.Length;

	public string DesiredMode => _desiredMode;

	public bool IsSuspended => _suspended;

	public bool HasPendingResumeBurst => _nextBurstIndex < ResumeBurstDelays.Length;

	public static string NormalizeDesiredMode(string? mode)
	{
		switch ((mode ?? string.Empty).Trim().ToLowerInvariant())
		{
		case "manual":
		case "turbo":
			return "manual";
		case "curve":
		case "silent":
		case "balanced":
			return "curve";
		default:
			return "auto";
		}
	}

	public void RecordClientSetFan(string mode, int tempC, DateTime nowUtc)
	{
		string text = NormalizeDesiredMode(mode);
		if (_desiredMode != text)
		{
			_graceStartedUtc = nowUtc;
		}
		_desiredMode = text;
		if (!_suspended && IsUsableTemperature(tempC))
		{
			_clientTempC = tempC;
			_clientTempUtc = nowUtc;
		}
		_clientHeartbeatUtc = nowUtc;
		if (_suspended && (_suspendedAtUtc == DateTime.MinValue || nowUtc - _suspendedAtUtc >= SuspendIgnoreClientGrace))
		{
			_suspended = false;
		}
	}

	public FanWatchdogDecision NotifySuspend(DateTime nowUtc)
	{
		_suspended = true;
		_suspendedAtUtc = nowUtc;
		_clientTempUtc = DateTime.MinValue;
		_nextBurstIndex = ResumeBurstDelays.Length;
		if (!(_desiredMode == "auto"))
		{
			return new FanWatchdogDecision(FanWatchdogActionKind.ReleaseToBiosAutoForSuspend, "auto", _clientTempC, ForceWrite: true, ReinitEcBeforeWrite: false, "SuspendReleaseToBios");
		}
		return new FanWatchdogDecision(FanWatchdogActionKind.SuspendedNoOp, "auto", _clientTempC, ForceWrite: false, ReinitEcBeforeWrite: false, "SuspendAlreadyAuto");
	}

	public void NotifyResume(DateTime nowUtc)
	{
		_suspended = false;
		_suspendedAtUtc = DateTime.MinValue;
		_clientHeartbeatUtc = nowUtc;
		_clientTempUtc = DateTime.MinValue;
		_graceStartedUtc = nowUtc;
		if (!(_desiredMode == "auto"))
		{
			_awaitingEcReinit = true;
			_burstStartUtc = nowUtc;
			_nextBurstIndex = 0;
		}
	}

	public FanWatchdogDecision EvaluateWatchdogTick(DateTime nowUtc, int liveSmuCpuTempC, bool requireCurrentThermalEvidence = false)
	{
		if (_suspended)
		{
			return new FanWatchdogDecision(FanWatchdogActionKind.SuspendedNoOp, "auto", _clientTempC, ForceWrite: false, ReinitEcBeforeWrite: false, "SystemSuspended");
		}
		if (_desiredMode == "auto")
		{
			int effectiveTempC = (IsUsableTemperature(liveSmuCpuTempC) ? liveSmuCpuTempC : 0);
			return new FanWatchdogDecision(FanWatchdogActionKind.None, "auto", effectiveTempC, ForceWrite: false, ReinitEcBeforeWrite: false, "DesiredAuto");
		}
		if (requireCurrentThermalEvidence && !IsUsableTemperature(liveSmuCpuTempC))
			return new FanWatchdogDecision(FanWatchdogActionKind.TemporaryThermalFallbackToAuto, "auto", 0, ForceWrite: true, ReinitEcBeforeWrite: false, "NoCurrentInternalGpuThermalEvidence");
		bool flag = TakeBurstSlot(nowUtc);
		bool awaitingEcReinit = _awaitingEcReinit;
		_awaitingEcReinit = false;
		bool flag2 = IsUsableTemperature(liveSmuCpuTempC);
		bool flag3 = IsRecent(_clientHeartbeatUtc, nowUtc, ClientHeartbeatTimeout) && IsRecent(_clientTempUtc, nowUtc, ClientHeartbeatTimeout);
		DateTime sampleUtc = ((_clientTempUtc > _graceStartedUtc) ? _clientTempUtc : _graceStartedUtc);
		if (!flag2 && (_clientTempUtc == DateTime.MinValue || !IsRecent(sampleUtc, nowUtc, AutonomousFallbackTimeout)))
		{
			return new FanWatchdogDecision(FanWatchdogActionKind.TemporaryThermalFallbackToAuto, "auto", 0, ForceWrite: true, ReinitEcBeforeWrite: false, "NoCurrentThermalEvidence");
		}
		if (_desiredMode == "curve")
		{
			if (flag3)
			{
				return ApplyCurve(flag2 ? liveSmuCpuTempC : SanitizeTemp(_clientTempC), flag, awaitingEcReinit, flag ? "ResumeBurstCurve" : "ClientHeartbeatCurve");
			}
			if (flag2)
			{
				return ApplyCurve(liveSmuCpuTempC, flag, awaitingEcReinit, flag ? "ResumeBurstAutonomousSmuCurve" : "AutonomousSmuCurve");
			}
			return ApplyCurve(SanitizeTemp(_clientTempC), flag, awaitingEcReinit, "GraceWindowCurve");
		}
		int effectiveTempC2 = (flag2 ? liveSmuCpuTempC : SanitizeTemp(_clientTempC));
		return new FanWatchdogDecision(FanWatchdogActionKind.ApplyDesiredMode, "manual", effectiveTempC2, flag, awaitingEcReinit, flag ? "ResumeBurstManual" : "WatchdogManual");
	}

	private bool TakeBurstSlot(DateTime nowUtc)
	{
		if (_nextBurstIndex >= ResumeBurstDelays.Length || _burstStartUtc == DateTime.MinValue)
		{
			return false;
		}
		if (nowUtc - _burstStartUtc < ResumeBurstDelays[_nextBurstIndex])
		{
			return false;
		}
		do
		{
			_nextBurstIndex++;
		}
		while (_nextBurstIndex < ResumeBurstDelays.Length && nowUtc - _burstStartUtc >= ResumeBurstDelays[_nextBurstIndex]);
		return true;
	}

	private static FanWatchdogDecision ApplyCurve(int tempC, bool forceWrite, bool reinitEc, string reason)
	{
		return new FanWatchdogDecision(FanWatchdogActionKind.ApplyDesiredMode, "curve", tempC, forceWrite, reinitEc, reason);
	}

	private static bool IsUsableTemperature(int tempC)
	{
		if (tempC >= 1)
		{
			return tempC <= 115;
		}
		return false;
	}

	private static bool IsRecent(DateTime sampleUtc, DateTime nowUtc, TimeSpan window)
	{
		if (sampleUtc != DateTime.MinValue && nowUtc >= sampleUtc)
		{
			return nowUtc - sampleUtc <= window;
		}
		return false;
	}

	private static int SanitizeTemp(int tempC)
	{
		if (!IsUsableTemperature(tempC))
		{
			return 48;
		}
		return tempC;
	}
}
