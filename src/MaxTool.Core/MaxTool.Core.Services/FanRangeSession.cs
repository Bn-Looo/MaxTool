using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MaxTool.Core.Services;

public sealed class FanRangeSession
{
	private static readonly int[] Steps = new int[6] { 0, 5, 10, 15, 20, 100 };

	private readonly object _003Cgate_003EP;

	private readonly Func<long> now;

	private readonly Func<TimeSpan, Task> delay;

	private readonly List<FanRangeSample> samples;

	private FanRangeBench? bench;

	private string id;

	private string error;

	private string recovery;

	private bool touched;

	private bool running;

	private bool completed;

	private int step;

	private long started;

	private long heartbeat;

	private long lastGuard;

	public bool Active
	{
		get
		{
			lock (_003Cgate_003EP)
			{
				return running;
			}
		}
	}

	public FanRangeSession(object gate, Func<TimeSpan, Task>? wait = null, Func<long>? clock = null)
	{
		_003Cgate_003EP = gate;
		now = clock ?? ((Func<long>)(() => Environment.TickCount64));
		delay = wait ?? ((Func<TimeSpan, Task>)((TimeSpan t) => Task.Delay(t)));
		samples = new List<FanRangeSample>();
		id = "";
		error = "";
		recovery = "not-needed";
	}

	public FanRangeSnapshot Begin(Func<FanRangeBench> open)
	{
		lock (_003Cgate_003EP)
		{
			if (running)
			{
				throw new InvalidOperationException("已有风扇标定正在运行。");
			}
			FanRangeBench fanRangeBench = open();
			CheckTemperature(fanRangeBench.Temperature(), starting: true);
			id = Guid.NewGuid().ToString("N");
			string owner = id;
			bench = fanRangeBench;
			samples.Clear();
			step = 0;
			touched = (completed = false);
			error = "";
			recovery = "not-needed";
			running = true;
			started = (lastGuard = (heartbeat = now()));
			Task.Run(() => Run(owner));
			return Snapshot();
		}
	}

	public FanRangeSnapshot Inspect(string owner, bool cancel)
	{
		lock (_003Cgate_003EP)
		{
			if (id.Length == 0 || !string.Equals(owner, id, StringComparison.Ordinal))
			{
				throw new InvalidOperationException("标定编号已失效，未改变当前任务。");
			}
			heartbeat = now();
			if (running && cancel)
			{
				Finish("已取消标定", forceAuto: false);
			}
			return Snapshot();
		}
	}

	public void Interrupt(string reason, bool forceAuto)
	{
		lock (_003Cgate_003EP)
		{
			if (running)
			{
				Finish(reason, forceAuto);
			}
		}
	}

	private static void CheckTemperature(int t, bool starting)
	{
		if (t < 1 || t > 115)
		{
			throw new InvalidOperationException("没有有效的实时温度");
		}
		if (t >= (starting ? 85 : 90))
		{
			throw new InvalidOperationException($"实时温度 {t}°C，不允许继续标定");
		}
	}

	private int Guard(bool writing = false)
	{
		long num = now();
		if (num - started > 28000 || num - heartbeat > 5500 || num - lastGuard > 2000)
		{
			throw new InvalidOperationException("标定超时、界面离线或采样中断");
		}
		lastGuard = num;
		int num2 = bench?.Temperature() ?? throw new InvalidOperationException("Fan session inactive.");
		CheckTemperature(num2, writing);
		return num2;
	}

	private async Task Run(string owner)
	{
		try
		{
			for (int i = 0; i < Steps.Length; i++)
			{
				int percent = Steps[i];
				lock (_003Cgate_003EP)
				{
					if (!running || owner != id)
					{
						return;
					}
					Guard(writing: true);
					step = i + 1;
					touched = true;
					if (bench == null || !bench.SetAndReadBack(percent))
					{
						throw new InvalidOperationException($"第 {step} 档写入或读回失败");
					}
				}
				int ticks = ((percent == 0) ? 8 : 5);
				for (int j = 0; j < ticks; j++)
				{
					await delay(TimeSpan.FromMilliseconds(500.0)).ConfigureAwait(continueOnCapturedContext: false);
					lock (_003Cgate_003EP)
					{
						if (!running || owner != id)
						{
							return;
						}
						int tempC = Guard();
						if (j != ticks - 1)
						{
							continue;
						}
						var (num, num2) = bench.Tachometers();
						bool flag;
						if (num.HasValue)
						{
							int valueOrDefault = num.GetValueOrDefault();
							if (valueOrDefault >= 0 && valueOrDefault <= 12000)
							{
								flag = false;
								goto IL_02c9;
							}
						}
						flag = true;
						goto IL_02c9;
						IL_021e:
						bool flag2;
						if (flag2 || !num.HasValue)
						{
							throw new InvalidOperationException("转速读回不完整");
						}
						if (percent == 100 && (num == 0 || (bench.Dual && num2 == 0)))
						{
							throw new InvalidOperationException("满档未测到有效转速，无法证明低档停转");
						}
						samples.Add(new FanRangeSample(percent, tempC, num.Value, bench.Dual ? num2 : null));
						goto end_IL_0189;
						IL_02c9:
						flag2 = flag;
						if (flag2)
						{
							goto IL_021e;
						}
						bool flag3 = bench.Dual;
						bool flag4;
						if (flag3)
						{
							if (num2.HasValue)
							{
								int valueOrDefault2 = num2.GetValueOrDefault();
								if (valueOrDefault2 >= 0 && valueOrDefault2 <= 12000)
								{
									flag4 = false;
									goto IL_02c3;
								}
							}
							flag4 = true;
							goto IL_02c3;
						}
						goto IL_030f;
						IL_02c3:
						flag3 = flag4;
						goto IL_030f;
						IL_030f:
						flag2 = flag3;
						goto IL_021e;
						end_IL_0189:;
					}
				}
			}
			lock (_003Cgate_003EP)
			{
				if (running && owner == id)
				{
					Finish("", forceAuto: false);
				}
			}
		}
		catch (Exception ex)
		{
			lock (_003Cgate_003EP)
			{
				if (running && owner == id)
				{
					Finish(ex.Message, forceAuto: true);
				}
			}
		}
	}

	private void Finish(string reason, bool forceAuto)
	{
		if (touched)
		{
			try
			{
				recovery = bench?.Restore(forceAuto) ?? "unconfirmed";
			}
			catch
			{
				recovery = "unconfirmed";
			}
		}
		completed = reason.Length == 0 && recovery == "original";
		string text;
		if (completed)
		{
			text = "";
		}
		else
		{
			string text2 = ((reason.Length == 0) ? "标定未通过" : reason);
			text = text2 + "；" + recovery switch
			{
				"original" => "原方案已读回", 
				"bios" => "已读回 BIOS 自动模式", 
				"not-needed" => "未写入风扇", 
				_ => "风扇恢复未确认，请检查散热状态", 
			};
		}
		error = text;
		running = false;
		bench = null;
	}

	private FanRangeSnapshot Snapshot()
	{
		string jobId = id;
		bool flag = running;
		bool ok = completed;
		int num = step;
		string text = error;
		string restoreState = recovery;
		bool flag2 = completed && samples.Count == Steps.Length && samples[0].Fan1Rpm == 0;
		if (flag2)
		{
			int? fan2Rpm = samples[0].Fan2Rpm;
			flag2 = ((!fan2Rpm.HasValue || fan2Rpm.GetValueOrDefault() == 0) ? true : false);
		}
		return new FanRangeSnapshot(jobId, flag, ok, num, text, restoreState, flag2, (samples.Count == 0) ? null : new int?(samples.Min((FanRangeSample x) => x.Fan1Rpm)), (samples.Count == 0) ? null : new int?(samples.Max((FanRangeSample x) => x.Fan1Rpm)), samples.Min((FanRangeSample x) => x.Fan2Rpm), samples.Max((FanRangeSample x) => x.Fan2Rpm), samples.ToArray());
	}
}
