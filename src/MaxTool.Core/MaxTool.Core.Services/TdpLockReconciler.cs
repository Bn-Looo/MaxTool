using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class TdpLockReconciler
{
	private readonly record struct ChannelReading(double? Stapm, double? Slow, double? Fast);

	private readonly record struct DriftFlags(bool Stapm, bool Slow, bool Fast)
	{
		public bool Any
		{
			get
			{
				if (!Stapm && !Slow)
				{
					return Fast;
				}
				return true;
			}
		}
	}

	public static readonly TimeSpan[] BurstOffsets = new TimeSpan[3]
	{
		TimeSpan.FromMilliseconds(1500.0),
		TimeSpan.FromMilliseconds(4000.0),
		TimeSpan.FromMilliseconds(8000.0)
	};

	public static readonly TimeSpan PostApplyGracePeriod = TimeSpan.FromSeconds(3.0);

	public static readonly TimeSpan DriftReapplyCooldown = TimeSpan.FromSeconds(12.0);

	public const double StapmDriftToleranceWatts = 2.0;

	public const double PptDriftToleranceWatts = 3.0;

	public const double ClampMatchToleranceWatts = 1.5;

	private readonly object _sync = new object();

	private readonly Queue<DateTime> _scheduledBursts = new Queue<DateTime>();

	private bool _syncNeeded;

	private string _wakeReason = string.Empty;

	private TdpPowerTarget? _appliedTarget;

	private DateTime _appliedAtUtc = DateTime.MinValue;

	private DateTime _driftAppliedAtUtc = DateTime.MinValue;

	private bool _verifyClampAfterDrift;

	private ChannelReading _driftReading;

	private TdpPowerTarget? _clampedTarget;

	private ChannelReading _clampedReading;

	public void InvalidateContext()
	{
		lock (_sync)
		{
			_scheduledBursts.Clear();
			_syncNeeded = false;
			_verifyClampAfterDrift = false;
			_driftAppliedAtUtc = DateTime.MinValue;
			ForgetClampSuppression();
		}
	}

	public void RecordDriftAttempt(DateTime attemptedUtc, double? measuredStapm, double? measuredSlow, double? measuredFast)
	{
		lock (_sync)
		{
			_driftAppliedAtUtc = attemptedUtc;
			_driftReading = new ChannelReading(measuredStapm, measuredSlow, measuredFast);
			_verifyClampAfterDrift = true;
		}
	}

	public void RequestInitialSync()
	{
		lock (_sync)
		{
			_syncNeeded = true;
			_verifyClampAfterDrift = false;
			ForgetClampSuppression();
		}
	}

	public void NotifyPowerResume(DateTime resumeUtc, string source)
	{
		lock (_sync)
		{
			_scheduledBursts.Clear();
			TimeSpan[] burstOffsets = BurstOffsets;
			foreach (TimeSpan timeSpan in burstOffsets)
			{
				_scheduledBursts.Enqueue(resumeUtc + timeSpan);
			}
			_wakeReason = source ?? string.Empty;
			_verifyClampAfterDrift = false;
			ForgetClampSuppression();
		}
	}

	public void RecordApplied(DateTime appliedUtc, TdpPowerTarget target, TdpReapplyReason reason = TdpReapplyReason.None, double? measuredStapm = null, double? measuredSlow = null, double? measuredFast = null)
	{
		lock (_sync)
		{
			if (_appliedTarget != target)
			{
				_verifyClampAfterDrift = false;
				ForgetClampSuppression();
			}
			_appliedTarget = target;
			_appliedAtUtc = appliedUtc;
			_syncNeeded = false;
			if (reason == TdpReapplyReason.HardwareDrift)
			{
				_driftAppliedAtUtc = appliedUtc;
				_driftReading = new ChannelReading(measuredStapm, measuredSlow, measuredFast);
				_verifyClampAfterDrift = true;
			}
		}
	}

	public TdpReconcileDecision Evaluate(DateTime nowUtc, TdpPowerTarget target, double? hwStapmWatts, double? hwSlowWatts, double? hwFastWatts, bool forceSyncRequired = false, bool allowDrift = true)
	{
		lock (_sync)
		{
			TdpReconcileDecision? tdpReconcileDecision = TryHandleScheduledPass(nowUtc, forceSyncRequired);
			if (tdpReconcileDecision.HasValue)
			{
				return tdpReconcileDecision.Value;
			}
			if (!allowDrift)
			{
				return NoChange();
			}
			if (!hwStapmWatts.HasValue && !hwSlowWatts.HasValue && !hwFastWatts.HasValue)
			{
				return NoChange();
			}
			if (_appliedAtUtc != DateTime.MinValue && nowUtc - _appliedAtUtc < PostApplyGracePeriod)
			{
				return NoChange();
			}
			ChannelReading measured = new ChannelReading(hwStapmWatts, hwSlowWatts, hwFastWatts);
			DriftFlags drifted = BuildDriftFlags(measured, target);
			if (!drifted.Any)
			{
				_verifyClampAfterDrift = false;
				ForgetClampSuppression();
				return NoChange();
			}
			TdpReconcileDecision? tdpReconcileDecision2 = TrySuppressClamp(drifted, measured, target);
			if (tdpReconcileDecision2.HasValue)
			{
				return tdpReconcileDecision2.Value;
			}
			if (_driftAppliedAtUtc != DateTime.MinValue && nowUtc - _driftAppliedAtUtc < DriftReapplyCooldown)
			{
				return Decision(apply: false, TdpReapplyReason.None, "drift_cooldown");
			}
			return Decision(apply: true, TdpReapplyReason.HardwareDrift, $"drift:spl={FormatWatts(hwStapmWatts)}/{target.StapmWatts},slow={FormatWatts(hwSlowWatts)}/{target.SlowWatts},fast={FormatWatts(hwFastWatts)}/{target.FastWatts}");
		}
	}

	private TdpReconcileDecision? TryHandleScheduledPass(DateTime nowUtc, bool forceSyncRequired)
	{
		if (_syncNeeded || forceSyncRequired)
		{
			return Decision(apply: true, TdpReapplyReason.InitialSync, "initial_or_service_sync");
		}
		if (_scheduledBursts.Count == 0)
		{
			return null;
		}
		if (_scheduledBursts.Peek() > nowUtc)
		{
			return NoChange();
		}
		_scheduledBursts.Dequeue();
		while (_scheduledBursts.Count > 0 && _scheduledBursts.Peek() <= nowUtc)
		{
			_scheduledBursts.Dequeue();
		}
		return Decision(apply: true, TdpReapplyReason.PowerResumeBurst, "resume_burst:" + _wakeReason);
	}

	private static DriftFlags BuildDriftFlags(ChannelReading measured, TdpPowerTarget target)
	{
		bool stapm = measured.Stapm.HasValue && Math.Abs(measured.Stapm.Value - (double)target.StapmWatts) >= 2.0;
		bool slow = measured.Slow.HasValue && Math.Abs(measured.Slow.Value - (double)target.SlowWatts) >= 3.0;
		bool fast = measured.Fast.HasValue && Math.Abs(measured.Fast.Value - (double)target.FastWatts) >= 3.0;
		return new DriftFlags(stapm, slow, fast);
	}

	private TdpReconcileDecision? TrySuppressClamp(DriftFlags drifted, ChannelReading measured, TdpPowerTarget target)
	{
		if (_verifyClampAfterDrift)
		{
			_verifyClampAfterDrift = false;
			if (MatchesDrift(drifted, measured, _driftReading))
			{
				RememberClamp(target, measured);
				return Decision(apply: false, TdpReapplyReason.None, "bios_clamped_suppressed");
			}
		}
		if (_clampedTarget == target)
		{
			if (MatchesDrift(drifted, measured, _clampedReading))
			{
				return Decision(apply: false, TdpReapplyReason.None, "bios_clamped_suppressed");
			}
			ForgetClampSuppression();
		}
		return null;
	}

	private void RememberClamp(TdpPowerTarget target, ChannelReading reading)
	{
		_clampedTarget = target;
		_clampedReading = reading;
	}

	private void ForgetClampSuppression()
	{
		_clampedTarget = null;
		_clampedReading = default(ChannelReading);
	}

	private static bool MatchesDrift(DriftFlags drift, ChannelReading observed, ChannelReading reference)
	{
		if ((!drift.Stapm || CloseReading(observed.Stapm, reference.Stapm)) && (!drift.Slow || CloseReading(observed.Slow, reference.Slow)))
		{
			if (drift.Fast)
			{
				return CloseReading(observed.Fast, reference.Fast);
			}
			return true;
		}
		return false;
	}

	private static bool CloseReading(double? left, double? right)
	{
		if (left.HasValue && right.HasValue)
		{
			return Math.Abs(left.Value - right.Value) <= 1.5;
		}
		return false;
	}

	private static string FormatWatts(double? value)
	{
		if (!value.HasValue)
		{
			return "na";
		}
		return value.Value.ToString("0.0");
	}

	private static TdpReconcileDecision NoChange()
	{
		return Decision(apply: false, TdpReapplyReason.None, string.Empty);
	}

	private static TdpReconcileDecision Decision(bool apply, TdpReapplyReason reason, string diagnostic)
	{
		return new TdpReconcileDecision(apply, reason, diagnostic);
	}
}
