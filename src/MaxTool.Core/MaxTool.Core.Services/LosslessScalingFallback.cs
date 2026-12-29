using System;
using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class LosslessScalingFallback
{
	public sealed record Game(string Id, string Title, string? Session, bool Restricted);

	public sealed record Availability(bool Installed, string ProcessState);

	public sealed record Status(bool Ok, string? GameId, string? Title, bool Enabled, string Availability, bool Running, string Phase, string? ReasonCode, long Revision);

	public sealed record Preparation(bool Ok, string? Token, long? ExpiresInMs, string? ReasonCode, Status Status);

	public sealed record Request(bool Ok, string? ReasonCode, Status Status);

	private sealed record Ticket(string GameId, string Session, string Key, long Until);

	private readonly object _sync = new object();

	private readonly Func<string, Game?> _lookup;

	private readonly Func<bool, Availability> _probe;

	private readonly Func<string, bool> _enabled;

	private readonly Action<string, bool> _store;

	private readonly Action _launch;

	private readonly Func<long> _clock;

	private readonly Action<string>? _notify;

	private Ticket? _ticket;

	private readonly HashSet<(string, string)> _sent = new HashSet<(string, string)>();

	private readonly Queue<(string, string)> _sentOrder = new Queue<(string, string)>();

	private long _steamPendingUntil;

	private long _revision;

	private const long ConsentMs = 45000L;

	private const long LaunchSettleMs = 15000L;

	public LosslessScalingFallback(Func<string, Game?> lookup, Func<bool, Availability> probe, Func<string, bool> enabled, Action<string, bool> store, Action launch, Func<long> clock, Action<string>? notify = null)
	{
		_lookup = lookup;
		_probe = probe;
		_enabled = enabled;
		_store = store;
		_launch = launch;
		_clock = clock;
		_notify = notify;
	}

	private static bool Match(string? a, string? b)
	{
		return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
	}

	private static (string, string) Key(Game g)
	{
		return (g.Id.ToUpperInvariant(), g.Session ?? "");
	}

	private Game? Find(string? requested)
	{
		if (string.IsNullOrWhiteSpace(requested) || requested.Length > 256)
		{
			return null;
		}
		Game? game = _lookup(requested);
		if ((object?)game == null || !Match(game.Id, requested))
		{
			return null;
		}
		return game;
	}

	public void Observe(string? gameId)
	{
		lock (_sync)
		{
			if ((object?)_ticket != null && !Match(_ticket.GameId, gameId))
			{
				_ticket = null;
			}
		}
	}

	public Status Read(string? id)
	{
		lock (_sync)
		{
			return Snapshot(Find(id), fresh: false);
		}
	}

	public Status Save(string? id, bool enabled)
	{
		string? id2 = null;
		Status result;
		lock (_sync)
		{
			Game? game = Find(id);
			if ((object?)game == null)
			{
				return Snapshot(null, fresh: false);
			}
			if (enabled && game.Restricted)
			{
				return Snapshot(game, fresh: false)with
				{
					Ok = false,
					ReasonCode = "game-restricted"
				};
			}
			if (_enabled(game.Id) != enabled)
			{
				try
				{
					_store(game.Id, enabled);
				}
				catch
				{
					return Snapshot(game, fresh: false)with
					{
						Ok = false,
						ReasonCode = "save-error"
					};
				}
				if (!enabled && (object?)_ticket != null && Match(_ticket.GameId, game.Id))
				{
					_ticket = null;
				}
				_revision++;
				id2 = game.Id;
			}
			result = Snapshot(game, fresh: false);
		}
		Notify(id2);
		return result;
	}

	public Preparation Prepare(string? id)
	{
		lock (_sync)
		{
			Game? game = Find(id);
			Status status = Snapshot(game, fresh: true);
			if (status.ReasonCode != null || (object?)game == null || game.Session == null)
			{
				return new Preparation(Ok: false, null, null, status.ReasonCode ?? "not-running", status);
			}
			if (_steamPendingUntil > _clock())
			{
				return new Preparation(Ok: false, null, null, "already-requested", status);
			}
			_ticket = new Ticket(game.Id, game.Session, Guid.NewGuid().ToString("N"), _clock() + 45000);
			return new Preparation(Ok: true, _ticket.Key, 45000L, null, status);
		}
	}

	public Request Launch(string? id, string? token)
	{
		string? id2 = null;
		Request result;
		lock (_sync)
		{
			Game? game = Find(id);
			Status status = Snapshot(game, fresh: true);
			if (status.ReasonCode != null || (object?)game == null || game.Session == null)
			{
				return new Request(Ok: false, status.ReasonCode ?? "not-running", status);
			}
			if (_steamPendingUntil > _clock())
			{
				return new Request(Ok: false, "already-requested", status);
			}
			Ticket? ticket = _ticket;
			if ((object?)ticket == null || ticket.Until <= _clock() || ticket.Key != token || !Match(ticket.GameId, game.Id) || ticket.Session != game.Session)
			{
				return new Request(Ok: false, "confirmation-expired", status);
			}
			_ticket = null;
			Game? game2 = Find(game.Id);
			if (game2?.Session != ticket.Session)
			{
				return new Request(Ok: false, "confirmation-expired", Snapshot(game2, fresh: false));
			}
			if (game2.Restricted || !_enabled(game2.Id))
			{
				return new Request(Ok: false, game2.Restricted ? "game-restricted" : "disabled", Snapshot(game2, fresh: false));
			}
			try
			{
				_launch();
			}
			catch
			{
				return new Request(Ok: false, "launch-error", Snapshot(game2, fresh: false));
			}
			_steamPendingUntil = _clock() + 15000;
			(string, string) item = Key(game);
			if (_sent.Add(item))
			{
				_sentOrder.Enqueue(item);
			}
			while (_sentOrder.Count > 64)
			{
				_sent.Remove(_sentOrder.Dequeue());
			}
			_revision++;
			id2 = game.Id;
			result = new Request(Ok: true, null, status with
			{
				Phase = "launch-requested",
				ReasonCode = "already-requested",
				Revision = _revision
			});
		}
		Notify(id2);
		return result;
	}

	private Status Snapshot(Game? g, bool fresh)
	{
		if ((object?)g == null)
		{
			return new Status(Ok: false, null, null, Enabled: false, "not-detected", Running: false, "disabled", "invalid-game", _revision);
		}
		Availability availability = _probe(fresh);
		bool flag = _enabled(g.Id);
		bool flag2 = g.Session != null;
		Status status = new Status(Ok: true, g.Id, g.Title, flag, availability.Installed ? "installed" : "not-detected", flag2, flag ? "ready" : "disabled", null, _revision);
		if (!flag)
		{
			return status with
			{
				ReasonCode = "disabled"
			};
		}
		if (g.Restricted)
		{
			return status with
			{
				ReasonCode = "game-restricted"
			};
		}
		if (!flag2)
		{
			return status with
			{
				ReasonCode = "not-running"
			};
		}
		if (_sent.Contains(Key(g)))
		{
			return status with
			{
				Phase = "launch-requested",
				ReasonCode = "already-requested"
			};
		}
		if (!availability.Installed)
		{
			return status with
			{
				ReasonCode = "not-detected"
			};
		}
		if (availability.ProcessState == "open")
		{
			return status with
			{
				Phase = "already-open",
				ReasonCode = "already-open"
			};
		}
		if (availability.ProcessState != "closed")
		{
			return status with
			{
				ReasonCode = "external-state-unknown"
			};
		}
		return status;
	}

	private void Notify(string? id)
	{
		if (id != null)
		{
			try
			{
				_notify?.Invoke(id);
			}
			catch
			{
			}
		}
	}
}
