namespace MaxTool.Core.Services;

public sealed record SleepRecoveryReport(string Fan, string Charge, string Dock)
{
	public static SleepRecoveryReport Planned(bool fan, bool charge, bool dock)
	{
		return new SleepRecoveryReport(fan ? "pending" : "not-requested", charge ? "pending" : "not-requested", dock ? "pending" : "not-requested");
	}

	public SleepRecoveryReport AwaitDockPresence()
	{
		if (!(Dock == "pending"))
		{
			return this;
		}
		return this with
		{
			Dock = "detecting"
		};
	}

	public SleepRecoveryReport WithDockPresence(string state)
	{
		if (!(state == "absent"))
		{
			if (state == "ready" && Dock == "detecting")
			{
				return this with
				{
					Dock = "pending"
				};
			}
			if (Dock == "detecting")
			{
				return this with
				{
					Dock = "not-confirmed"
				};
			}
			return this;
		}
		return this with
		{
			Dock = "disconnected"
		};
	}

	public SleepRecoveryReport AcknowledgeDaemon(bool accepted)
	{
		if (!accepted)
		{
			return this;
		}
		return this with
		{
			Fan = ((Fan == "pending") ? "daemon-notified" : Fan),
			Charge = ((Charge == "pending") ? "daemon-notified" : Charge)
		};
	}

	public SleepRecoveryReport RecordCharge(bool accepted)
	{
		if (!(Charge == "not-requested"))
		{
			return this with
			{
				Charge = (accepted ? "vendor-ack" : "not-confirmed")
			};
		}
		return this;
	}

	public SleepRecoveryReport RecordDock(string proof)
	{
		string dock = Dock;
		bool flag = ((dock == "not-requested" || dock == "disconnected") ? true : false);
		if (!flag)
		{
			flag = (!(proof == "readback-matched") && !(proof == "restored-readback")) || 1 == 0;
		}
		if (!flag)
		{
			return this with
			{
				Dock = proof
			};
		}
		return this;
	}
}
