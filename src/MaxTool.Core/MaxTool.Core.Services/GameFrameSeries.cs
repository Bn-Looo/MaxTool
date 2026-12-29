using System.Collections.Generic;

namespace MaxTool.Core.Services;

public sealed class GameFrameSeries
{
	private readonly object _gate = new object();

	private readonly Queue<int> _history = new Queue<int>();

	private (int Target, int Renderer, string Source, string Stream) _key;

	private long? _stamp;

	public int[] Observe(int target, int renderer, string source, string stream, long stamp, int fps)
	{
		lock (_gate)
		{
			if (target <= 4 || _key.Target != target)
			{
				goto IL_005e;
			}
			if (fps > 0)
			{
				(int, int, string, string) key = _key;
				if (key.Item1 != target || key.Item2 != renderer || key.Item3 != source || key.Item4 != stream)
				{
					goto IL_005e;
				}
			}
			goto IL_0085;
			IL_005e:
			_history.Clear();
			_stamp = null;
			_key = (Target: target, Renderer: renderer, Source: source, Stream: stream);
			goto IL_0085;
			IL_0085:
			if (target > 4 && renderer > 4 && fps > 0 && !string.IsNullOrEmpty(source) && _stamp != stamp)
			{
				_stamp = stamp;
				if (_history.Count >= 72)
				{
					_history.Dequeue();
				}
				_history.Enqueue(fps);
			}
			return _history.ToArray();
		}
	}
}
