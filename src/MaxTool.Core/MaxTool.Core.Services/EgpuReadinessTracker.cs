using System;
using System.Collections.Generic;
using System.Linq;

namespace MaxTool.Core.Services;

public sealed class EgpuReadinessTracker
{
	public sealed record Value(int? Requested, int? Observed, string State)
	{
		public string Evidence { get; init; } = "none";


		public bool? EvidenceMatchesRequested { get; init; }

		public int? ToleranceMv { get; init; }
	}

	public sealed record RequestedProfile(bool Enabled, int Voltage, int Core, int Memory);

	public sealed record Observation(string Connection, string Target, bool DriverReady, string DeviceName, string Identity, string AttachmentToken, int? Voltage, bool VoltageProven, int? Core, int? Memory, bool AuthoredCurveMatches)
	{
		public bool CompleteCurvePlateauObserved { get; init; }

		public string RequestedProfileIdentity { get; init; } = string.Empty;

	}

	public sealed record Status(string Connection, string Target, bool DriverReady, bool IdentityVerified, long Epoch, long Revision, DateTimeOffset ObservedAtUtc, string DeviceName, string Profile, Value Voltage, Value Core, Value Memory)
	{
		public bool AutoRestoreEnabled { get; init; }

		public string AutoRestore { get; init; } = "off";


		public string ObservedProfile { get; init; } = "none";

	}

	private sealed record PlateauSample(string Signature, long Tick, int EstimatedMv, int RequestedMv);

	private const int CurveEstimateToleranceMv = 15;

	private readonly object _sync = new object();

	private long _generation;

	private long _epoch;

	private long _revision;

	private long _observedTick = long.MinValue;

	private string _signature = string.Empty;

	private string _legacyObservationIdentity = string.Empty;

	private PlateauSample? _precedingPlateau;

	private Status _status = new Status("unknown", "not-ready", DriverReady: false, IdentityVerified: false, 0L, 0L, DateTimeOffset.UnixEpoch, "", "none", new Value(null, null, "not-requested"), new Value(null, null, "not-requested"), new Value(null, null, "not-requested"));

	public long Generation
	{
		get
		{
			lock (_sync)
			{
				return _generation;
			}
		}
	}

	public Status IncrementRevision()
	{
		lock (_sync)
		{
			Status status = _status with
			{
				Revision = ++_revision
			};
			_status = status;
			return status;
		}
	}

	public Status Invalidate(long now, DateTimeOffset utc, string connection, RequestedProfile desired)
	{
		lock (_sync)
		{
			_generation++;
			_epoch++;
			_signature = string.Empty;
			_precedingPlateau = null;
			_observedTick = now;
			return _status = Unavailable(_epoch, ++_revision, utc, connection, desired);
		}
	}

	public Status? Commit(long generation, long tick, DateTimeOffset utc, RequestedProfile desired, Observation obs)
	{
		lock (_sync)
		{
			if (generation != _generation || tick < _observedTick)
			{
				return null;
			}
			string text = string.Join("|", obs.Connection, obs.Target, obs.DriverReady, obs.Identity, obs.AttachmentToken);
			if (!string.Equals(text, _signature, StringComparison.Ordinal))
			{
				if (_signature.Length > 0)
				{
					_epoch++;
				}
				_signature = text;
				_precedingPlateau = null;
			}
			_observedTick = tick;
			bool flag = obs.Connection == "attached" && obs.Target == "ready" && obs.DriverReady && obs.Identity.Length != 0;
			string target = ((obs.Target == "ready" && !flag) ? "not-ready" : obs.Target);
			Value value5 = Compare(desired.Enabled, desired.Voltage, flag ? obs.Voltage : null, flag && obs.VoltageProven, 15);
			Value value6 = Compare(desired.Enabled, desired.Core, flag ? obs.Core : null, flag);
			Value value7 = Compare(desired.Enabled, desired.Memory, flag ? obs.Memory : null, flag);
			Value[] array = new Value[3] { value5, value6, value7 }.Where((Value value4) => value4.State != "not-requested").ToArray();
			string profile = ((!desired.Enabled) ? "none" : ((!flag) ? "desired" : ((array.Length != 0 && array.All((Value value4) => value4.State == "verified")) ? "verified" : (array.Any((Value value4) => value4.State == "mismatch") ? "stale" : (obs.AuthoredCurveMatches ? "applied-unverified" : "desired")))));
			value5 = AnnotatePlateau(flag, text, tick, desired, obs, value5);
			string observedProfile = "none";
			bool? evidenceMatchesRequested = value5.EvidenceMatchesRequested;
			if (evidenceMatchesRequested.HasValue)
			{
				bool valueOrDefault = evidenceMatchesRequested.GetValueOrDefault();
				IEnumerable<Value> source = new Value[2] { value6, value7 }.Where((Value value4) => value4.State != "not-requested");
				observedProfile = ((!valueOrDefault || source.Any((Value value4) => value4.State == "mismatch")) ? "discordant" : (source.All((Value value4) => value4.State == "verified" && value4.Observed.HasValue) ? "matching" : "partial"));
			}
			return _status = new Status(obs.Connection, target, obs.DriverReady, obs.Connection == "attached" && obs.DriverReady && obs.Identity.Length != 0, _epoch, ++_revision, utc, obs.DeviceName, profile, value5, value6, value7)
			{
				ObservedProfile = observedProfile
			};
		}
	}

	private Value AnnotatePlateau(bool ready, string signature, long tick, RequestedProfile desired, Observation obs, Value voltage)
	{
		PlateauSample? precedingPlateau = _precedingPlateau;
		_precedingPlateau = null;
		if (ready && desired.Enabled && desired.Voltage > 0 && !string.IsNullOrWhiteSpace(obs.AttachmentToken) && obs.CompleteCurvePlateauObserved)
		{
			int? voltage2 = obs.Voltage;
			if (voltage2.HasValue)
			{
				int valueOrDefault = voltage2.GetValueOrDefault();
				if (valueOrDefault > 0)
				{
					string text = obs.RequestedProfileIdentity ?? string.Empty;
					if (text.Length == 0 && _legacyObservationIdentity.Length == 0)
					{
						_legacyObservationIdentity = obs.Identity;
					}
					if (!string.Equals((text.Length != 0) ? text : _legacyObservationIdentity, obs.Identity, StringComparison.Ordinal))
					{
						return voltage;
					}
					if ((object?)precedingPlateau != null && precedingPlateau.Tick == tick)
					{
						_precedingPlateau = precedingPlateau;
						return voltage;
					}
					_precedingPlateau = new PlateauSample(signature, tick, valueOrDefault, desired.Voltage);
					if ((object?)precedingPlateau == null || precedingPlateau.Signature != signature || precedingPlateau.Tick >= tick || tick - precedingPlateau.Tick > 10000 || precedingPlateau.RequestedMv != desired.Voltage || Math.Abs((long)valueOrDefault - (long)precedingPlateau.EstimatedMv) > 15)
					{
						return voltage;
					}
					bool flag = Math.Abs((long)valueOrDefault - (long)desired.Voltage) <= 15;
					if (flag != Math.Abs((long)precedingPlateau.EstimatedMv - (long)desired.Voltage) <= 15)
					{
						return voltage;
					}
					return voltage with
					{
						Evidence = "vf-plateau-estimate",
						EvidenceMatchesRequested = flag,
						ToleranceMv = 15
					};
				}
			}
		}
		return voltage;
	}

	public Status Get(long now, DateTimeOffset utc, RequestedProfile desired)
	{
		lock (_sync)
		{
			if (_observedTick != long.MinValue && (now < _observedTick || now - _observedTick > 10000))
			{
				_generation++;
				_epoch++;
				_signature = string.Empty;
				_precedingPlateau = null;
				_observedTick = long.MinValue;
				_status = Unavailable(_epoch, ++_revision, utc, "unknown", desired);
			}
			return _status;
		}
	}

	private static Status Unavailable(long epoch, long revision, DateTimeOffset utc, string connection, RequestedProfile desired)
	{
		return new Status(connection, "not-ready", DriverReady: false, IdentityVerified: false, epoch, revision, utc, "", desired.Enabled ? "stale" : "none", Compare(desired.Enabled, desired.Voltage, null, actual: false, 0, stale: true), Compare(desired.Enabled, desired.Core, null, actual: false, 0, stale: true), Compare(desired.Enabled, desired.Memory, null, actual: false, 0, stale: true));
	}

	private static Value Compare(bool enabled, int requested, int? observed, bool actual, int tolerance = 0, bool stale = false)
	{
		if (!enabled || requested == 0)
		{
			return new Value(enabled ? new int?(requested) : null, observed, "not-requested");
		}
		if (stale)
		{
			return new Value(requested, null, "stale");
		}
		if (!actual || !observed.HasValue)
		{
			return new Value(requested, observed, "unverified");
		}
		return new Value(requested, observed, (Math.Abs((long)observed.Value - (long)requested) <= tolerance) ? "verified" : "mismatch");
	}

	public static int? ObserveCoreOffset(IReadOnlyList<(int Mv, int Mhz)> curve, int[] deltas, int voltageCapMv)
	{
		IReadOnlyList<(int Mv, int Mhz)> curve2 = curve;
		int[] deltas2 = deltas;
		if (curve2.Count != deltas2.Length || curve2.Count < 5)
		{
			return null;
		}
		int[] array = (from index in Enumerable.Range(1, curve2.Count - 1)
			where voltageCapMv <= 0 || curve2[index].Mv < voltageCapMv - 15
			select deltas2[index]).Order().ToArray();
		if (array.Length < 4)
		{
			return null;
		}
		int median = array[array.Length / 2];
		if (array.Any((int value) => Math.Abs((long)value - (long)median) > 15000))
		{
			return null;
		}
		return (int)Math.Round((double)median / 1000.0);
	}

	public static string PreserveOriginalStockFingerprint(string? previousIdentity, string? previousFingerprint, string? currentIdentity, string? observedFingerprint)
	{
		string? text;
		if (string.IsNullOrWhiteSpace(observedFingerprint))
		{
			if (!string.Equals(previousIdentity ?? string.Empty, currentIdentity ?? string.Empty, StringComparison.Ordinal))
			{
				return string.Empty;
			}
			text = previousFingerprint;
			if (text == null)
			{
				return string.Empty;
			}
		}
		else
		{
			text = observedFingerprint;
		}
		return text;
	}

	public static bool IsEpochAuthorized(Status current, long? supplied)
	{
		if (supplied.HasValue && supplied.Value == current.Epoch)
		{
			if ((object)current != null && current.Connection == "attached" && current.Target == "ready" && current.DriverReady)
			{
				return current.IdentityVerified;
			}
			return false;
		}
		return false;
	}

	public static bool CanUseBoundTarget(string? expectedIdentity, string? observedIdentity, bool ready, bool competingWriter, long expectedGeneration, long observedGeneration)
	{
		if (!string.IsNullOrWhiteSpace(expectedIdentity) && ready && !competingWriter && expectedGeneration == observedGeneration)
		{
			return string.Equals(expectedIdentity, observedIdentity, StringComparison.Ordinal);
		}
		return false;
	}
}
