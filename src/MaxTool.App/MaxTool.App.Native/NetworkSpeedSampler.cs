using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;

namespace MaxTool.App.Native;

public sealed class NetworkSpeedSampler
{
	private readonly object _sync = new object();

	private readonly Dictionary<string, (long Rx, long Tx, long Time)> _last = new Dictionary<string, (long, long, long)>();

	private long _sampleTime;

	private string _adapterSetSignature = string.Empty;

	private (double DownBps, double UpBps) _speed;

	public (double DownBps, double UpBps) Sample()
	{
		lock (_sync)
		{
			long tickCount = Environment.TickCount64;
			if (tickCount - _sampleTime < 200)
			{
				return _speed;
			}
			Dictionary<string, (long, long)> dictionary = new Dictionary<string, (long, long)>();
			try
			{
				NetworkInterface[] allNetworkInterfaces = NetworkInterface.GetAllNetworkInterfaces();
				foreach (NetworkInterface networkInterface in allNetworkInterfaces)
				{
					if (networkInterface.OperationalStatus == OperationalStatus.Up && networkInterface.NetworkInterfaceType != NetworkInterfaceType.Loopback && networkInterface.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
					{
						try
						{
							IPInterfaceStatistics iPStatistics = networkInterface.GetIPStatistics();
							dictionary[networkInterface.Id] = (iPStatistics.BytesReceived, iPStatistics.BytesSent);
						}
						catch
						{
						}
					}
				}
			}
			catch
			{
				dictionary.Clear();
			}
			return Calculate(dictionary, tickCount);
		}
	}

	internal (double DownBps, double UpBps) Calculate(Dictionary<string, (long Rx, long Tx)> current, long now)
	{
		string[] ids = new string[current.Count];
		current.Keys.CopyTo(ids, 0);
		Array.Sort(ids, StringComparer.OrdinalIgnoreCase);
		string sig = string.Join("|", ids);
		bool topologyChanged = !string.IsNullOrEmpty(_adapterSetSignature) && !string.Equals(_adapterSetSignature, sig, StringComparison.OrdinalIgnoreCase);
		double num = 0.0;
		double num2 = 0.0;
		string key;
		(long, long) value;
		if (!topologyChanged)
		{
			foreach (KeyValuePair<string, (long, long)> item in current)
			{
				item.Deconstruct(out key, out value);
				string key2 = key;
				(long, long) tuple = value;
				if (_last.TryGetValue(key2, out (long, long, long) value2) && now > value2.Item3)
				{
					double num3 = 1000.0 / (double)(now - value2.Item3);
					num += (double)Math.Max(0L, tuple.Item1 - value2.Item1) * num3;
					num2 += (double)Math.Max(0L, tuple.Item2 - value2.Item2) * num3;
				}
			}
		}
		_adapterSetSignature = sig;
		_last.Clear();
		foreach (KeyValuePair<string, (long, long)> item2 in current)
		{
			item2.Deconstruct(out key, out value);
			string key3 = key;
			(long, long) tuple2 = value;
			_last[key3] = (tuple2.Item1, tuple2.Item2, now);
		}
		_sampleTime = now;
		return _speed = (DownBps: num, UpBps: num2);
	}
}
