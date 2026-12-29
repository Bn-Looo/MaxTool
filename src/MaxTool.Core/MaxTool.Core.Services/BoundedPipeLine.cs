using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json.Nodes;

namespace MaxTool.Core.Services;

public static class BoundedPipeLine
{
	public static Task Respond(Stream stream, Func<string, string> dispatch, int ms, CancellationToken stop)
		=> Respond(stream, (line, _) => dispatch(line), ms, stop);

	public static async Task Respond(Stream stream, Func<string, CancellationToken, string> dispatch, int ms, CancellationToken stop, Func<string,int>? responseBudget = null)
	{
		using CancellationTokenSource timer = CancellationTokenSource.CreateLinkedTokenSource(stop);
		timer.CancelAfter(ms);
		CancellationToken ct = timer.Token;
		using StreamReader reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, -1, leaveOpen: true);
		string? text = await reader.ReadLineAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		if (!string.IsNullOrWhiteSpace(text))
		{
			ct.ThrowIfCancellationRequested();
			if (responseBudget != null) timer.CancelAfter(responseBudget(text));
			ct.ThrowIfCancellationRequested();
			// A begun transaction cannot safely be forcibly cancelled. Deadline blocks
			// admission and response only; the dispatch layer checks it before writes.
			string text2 = dispatch(text, ct);
			await stream.WriteAsync(Encoding.UTF8.GetBytes(text2 + "\n"), ct).ConfigureAwait(continueOnCapturedContext: false);
			await stream.FlushAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		}
	}

	// A single admission ticket covers all callers, including legacy direct pipe calls.
	// An already-stamped request can only shorten, never extend, the deadline.
	public static (string Line, int RemainingMs) PrepareRequest(string line, int milliseconds, long nowTick)
	{
		if (milliseconds <= 0) throw new TimeoutException("硬件请求已过期");
		var root = JsonNode.Parse(line) as JsonObject ?? throw new ArgumentException("硬件请求格式错误");
		long deadline = checked(nowTick + milliseconds);
		if (root.TryGetPropertyValue("requestDeadlineTick", out var supplied))
		{
			if (supplied is not JsonValue value || !value.TryGetValue<long>(out long prior))
				throw new ArgumentException("硬件请求截止时间格式错误");
			deadline = Math.Min(deadline, prior);
		}
		if (deadline <= nowTick) throw new TimeoutException("硬件请求已过期，未发送");
		long remaining = deadline - nowTick;
		if (remaining <= 0) throw new TimeoutException("硬件请求已过期，未发送");
		root["requestDeadlineTick"] = deadline;
		return (root.ToJsonString(), (int)Math.Min(milliseconds, remaining));
	}

	public static async Task<string?> Request(string pipe, string line, int milliseconds)
	{
		var prepared = PrepareRequest(line, milliseconds, Environment.TickCount64);
		line = prepared.Line;
		using CancellationTokenSource timer = new CancellationTokenSource(TimeSpan.FromMilliseconds(prepared.RemainingMs));
		CancellationToken ct = timer.Token;
		using NamedPipeClientStream client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
		_ = 3;
		try
		{
			await client.ConnectAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			await client.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), ct).ConfigureAwait(continueOnCapturedContext: false);
			await client.FlushAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
			using StreamReader reader = new StreamReader(client, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, -1, leaveOpen: true);
			return await reader.ReadLineAsync(ct).ConfigureAwait(continueOnCapturedContext: false);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested)
		{
			throw new TimeoutException("硬件服务通信超时，结果未确认");
		}
	}
}
