using System;
using System.Text.Json;

namespace MaxTool.Core.Services;

public sealed class PowerWriteEpoch
{
	private readonly object _sync = new object();

	private PowerWriteScope _scope;

	private long _epoch;

	private long _latest;

	private bool _suspended;

	public long Generation
	{
		get
		{
			lock (_sync)
			{
				return _epoch;
			}
		}
	}

	public static bool MatchesManualPreview(JsonElement payload, PowerWriteScope scope, long generation)
	{
		JsonElement value = default(JsonElement);
		bool flag = payload.ValueKind == JsonValueKind.Object && scope.OnAc.HasValue && payload.TryGetProperty("expectedOnAc", out value);
		if (flag)
		{
			flag = (int)(value.ValueKind - 5) <= 1;
		}
		if (flag && scope.OnAc.HasValue && value.GetBoolean() == scope.OnAc.Value && SameLong(payload, "expectedDeviceGeneration", scope.DeviceGeneration) && SameLong(payload, "expectedGameGeneration", scope.GameGeneration))
		{
			return SameLong(payload, "expectedPowerEpoch", generation);
		}
		return false;
		static bool SameLong(JsonElement obj, string key, long num)
		{
			if (obj.TryGetProperty(key, out var value2) && value2.ValueKind == JsonValueKind.Number && value2.TryGetInt64(out var value3))
			{
				return value3 == num;
			}
			return false;
		}
	}

	public bool Observe(PowerWriteScope scope)
	{
		lock (_sync)
		{
			if (_scope == scope)
			{
				return false;
			}
			_scope = scope;
			_epoch++;
			return true;
		}
	}

	public void Invalidate(bool? suspended = null)
	{
		lock (_sync)
		{
			_epoch++;
			if (suspended.HasValue)
			{
				_suspended = suspended.Value;
			}
		}
	}

	public PowerWriteTicket Issue(TdpPowerTarget target)
	{
		lock (_sync)
		{
			return new PowerWriteTicket(++_latest, _epoch, _scope, target);
		}
	}

	public bool IsCurrent(PowerWriteTicket ticket)
	{
		lock (_sync)
		{
			return !_suspended && ticket.Epoch == _epoch && ticket.Sequence == _latest && ticket.Scope == _scope;
		}
	}

	public static int AdjustWatts(int current, int delta, int min, int max)
	{
		return (int)Math.Clamp((long)current + (long)delta, min, max);
	}
}
