using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.Core.Services;

public sealed class MemoryCleanTaskCoordinator
{
	public sealed record StepSummary(int Succeeded, int Total, int GlobalSucceeded, bool GameProtected, string? Detail = null, bool StandbyOnly = false, long FreedBytes = 0, long StandbyFreedBytes = 0, string? ProtectedReason = null);

	public sealed record Status(string Phase, long? RunId, long Revision, long RemainingMs, string? Outcome, string? ReasonCode, StepSummary? Summary);

	public sealed record Result(bool Ok, bool Accepted, string? ReasonCode, Status Status);

	private readonly object _sync;

	private readonly Func<bool> _canRun;

	private readonly Func<long> _cooldownRemaining;

	private readonly Func<bool, MemoryCleanerService.CleanReport> _workWithMode;

	private readonly Action<Status>? _notify;

	private long _sequence;

	private int _startupScheduled;

	private Status _state;

	public MemoryCleanTaskCoordinator(Func<bool> canRun, Func<long> cooldownRemaining, Func<MemoryCleanerService.CleanReport> work, Action<Status>? notify = null)
		: this(canRun, cooldownRemaining, (bool _) => work(), notify)
	{
	}

	public MemoryCleanTaskCoordinator(Func<bool> canRun, Func<long> cooldownRemaining, Func<bool, MemoryCleanerService.CleanReport> work, Action<Status>? notify = null)
	{
		_sync = new object();
		_state = new Status("idle", null, 0L, 0L, null, null, null);
		_canRun = canRun ?? throw new ArgumentNullException("canRun");
		_cooldownRemaining = cooldownRemaining ?? throw new ArgumentNullException("cooldownRemaining");
		_workWithMode = work ?? throw new ArgumentNullException("work");
		_notify = notify;
	}

	public Status Read()
	{
		lock (_sync)
		{
			return ReadLocked();
		}
	}

	private Status ReadLocked()
	{
		if (_state.Phase == "running")
		{
			return _state;
		}
		long num = Math.Max(0L, _cooldownRemaining());
		string text = ((num > 0) ? "cooldown" : "idle");
		if (_state.Phase != text)
		{
			_state = _state with
			{
				Phase = text,
				Revision = ++_sequence
			};
		}
		return _state with
		{
			RemainingMs = num
		};
	}

	public async Task<Result?> RequestStartupOnceAsync(bool enabledOnStart, Func<bool> stillEnabled, Func<CancellationToken, Task> delay, CancellationToken stopping)
	{
		Func<bool> stillEnabled2 = stillEnabled;
		if (Interlocked.Exchange(ref _startupScheduled, 1) != 0 || !enabledOnStart || stopping.IsCancellationRequested)
		{
			return null;
		}
		try
		{
			await delay(stopping);
			return await RequestAsync(() => !stopping.IsCancellationRequested && stillEnabled2(), standbyOnly: true);
		}
		catch (OperationCanceledException) when (stopping.IsCancellationRequested)
		{
			return null;
		}
	}

	public Task<Result> RequestAsync()
	{
		return RequestAsync(null);
	}

	private async Task<Result> RequestAsync(Func<bool>? allowStart, bool standbyOnly = false)
	{
		Status started;
		lock (_sync)
		{
			Status status = ReadLocked();
			if (allowStart != null && !allowStart())
			{
				return new Result(Ok: false, Accepted: false, "startup-cancelled", status);
			}
			if (status.Phase == "running")
			{
				return new Result(Ok: false, Accepted: false, "busy", status);
			}
			if (status.Phase == "cooldown")
			{
				return new Result(Ok: false, Accepted: false, "cooldown", status);
			}
			if (!_canRun())
			{
				return new Result(Ok: false, Accepted: false, "admin-required", status);
			}
			long num = ++_sequence;
			started = (_state = new Status("running", num, num, 0L, null, null, null));
		}
		Notify(started);
		(string, string?, StepSummary?) tuple;
		try
		{
			tuple = Classify(await Task.Run(() => _workWithMode(standbyOnly)).ConfigureAwait(continueOnCapturedContext: false), standbyOnly);
		}
		catch
		{
			tuple = ("failed", "worker-failed", null);
		}
		Status status2;
		lock (_sync)
		{
			long num2 = Math.Max(0L, _cooldownRemaining());
			status2 = (_state = new Status((num2 > 0) ? "cooldown" : "idle", started.RunId, ++_sequence, num2, tuple.Item1, tuple.Item2, tuple.Item3));
		}
		Notify(status2);
		return new Result(tuple.Item1 == "completed", Accepted: true, tuple.Item2, status2);
	}

	private void Notify(Status value)
	{
		try
		{
			_notify?.Invoke(value);
		}
		catch
		{
		}
	}

	private static string BuildDetail(MemoryCleanerService.CleanReport report, bool standbyOnly)
	{
		if (report.GameProtected)
		{
			string who = string.IsNullOrWhiteSpace(report.ProtectedReason) ? "" : $"（{report.ProtectedReason}）";
			if (!standbyOnly)
			{
				return $"游戏保护{who}：停止系统清理，仅请求自身回收。";
			}
			return $"游戏保护{who}：跳过本次开机清理。";
		}
		MemoryCleanerService.MemorySnapshot? before = report.Before;
		if (before != null)
		{
			MemoryCleanerService.MemorySnapshot? after = report.After;
			if (after != null)
			{
				string value = "可用内存 " + Mb((long)before.AvailableBytes) + " → " + Mb((long)after.AvailableBytes);
				if (!standbyOnly)
				{
					return $"手动清理结果；{value}；清掉待机缓存 {Mb(report.StandbyFreedBytes)}（待机缓存原本已算可用，不是新增物理内存）";
				}
				return $"清掉待机缓存 {Mb(report.StandbyFreedBytes)}；{value}（待机缓存原本已算可用，不是新增物理内存）";
			}
		}
		return report.Message;
		static string Mb(long bytes)
		{
			return ((double)Math.Max(0L, bytes) / 1048576.0).ToString("0.0") + " MB";
		}
	}

	private static (string, string?, StepSummary?) Classify(MemoryCleanerService.CleanReport report, bool standbyOnly)
	{
		if (report.Busy)
		{
			return ("not-run", "busy", null);
		}
		if (!report.Elevated)
		{
			return ("not-run", "admin-required", null);
		}
		if (!report.Ok && report.CooldownRemainingMs > 0)
		{
			return ("not-run", "cooldown", null);
		}
		HashSet<MemoryCleanerService.StepKind> intended = ((standbyOnly || report.StandbyOnly) ? new HashSet<MemoryCleanerService.StepKind> { MemoryCleanerService.StepKind.StandbyLists } : new HashSet<MemoryCleanerService.StepKind>
		{
			MemoryCleanerService.StepKind.CombinePages,
			MemoryCleanerService.StepKind.StandbyLists
		});
		if (!standbyOnly && !report.StandbyOnly && report.Steps.Any((MemoryCleanerService.StepResult s) => s.Step == MemoryCleanerService.StepKind.WorkingSets))
		{
			intended.Add(MemoryCleanerService.StepKind.WorkingSets);
		}
		MemoryCleanerService.StepResult[] array = (from g in (from x in report.Steps
				where intended.Contains(x.Step)
				group x by x.Step).ToArray()
			where g.Count() == 1
			select g.Single()).ToArray();
		int num = array.Count((MemoryCleanerService.StepResult x) => x.State == MemoryCleanerService.StepState.Succeeded);
		StepSummary item = new StepSummary(num, intended.Count, num, report.GameProtected, BuildDetail(report, standbyOnly || report.StandbyOnly), standbyOnly || report.StandbyOnly, report.FreedBytes, report.StandbyFreedBytes, report.ProtectedReason);
		if (report.GameProtected)
		{
			return ((num == 0) ? "not-run" : "partial", "game-protected", item);
		}
		if (report.Ok && num == intended.Count)
		{
			return ("completed", null, item);
		}
		if (num > 0)
		{
			return ("partial", "steps-incomplete", item);
		}
		if (array.Any((MemoryCleanerService.StepResult x) => x.State == MemoryCleanerService.StepState.PermissionDenied))
		{
			return ("failed", "step-permissions", item);
		}
		if (array.Any((MemoryCleanerService.StepResult x) => x.State == MemoryCleanerService.StepState.Failed) || !report.Ok)
		{
			return ("failed", "worker-failed", item);
		}
		if (array.Length != 0 && array.All((MemoryCleanerService.StepResult x) => x.State == MemoryCleanerService.StepState.Unsupported))
		{
			return ("not-run", "unsupported", item);
		}
		return ("not-run", "not-confirmed", item);
	}
}
