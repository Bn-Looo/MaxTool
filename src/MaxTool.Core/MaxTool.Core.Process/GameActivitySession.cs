using System;
using System.Threading;

namespace MaxTool.Core.Process;

internal sealed class GameActivitySession
{
	private GameActivitySnapshot _current = new GameActivitySnapshot(GameActivityState.Idle, null, 0, 0L, null, IsForeground: false, 0L);

	internal GameActivitySnapshot Current => Volatile.Read(ref _current);

	internal void Observe(GameActivityState state, string? gameId = null, int pid = 0, long birth = 0L, string? image = null, bool foreground = false)
	{
		GameActivitySnapshot current = Current;
		bool flag = current.State == state && current.ProcessId == pid && current.StartTimeUtcTicks == birth && Same(current.GameId, gameId) && Same(current.ExecutablePath, image);
		if (!flag || current.IsForeground != foreground)
		{
			Volatile.Write(ref _current, new GameActivitySnapshot(state, gameId, pid, birth, image, foreground, flag ? current.Generation : checked(current.Generation + 1)));
		}
	}

	internal static bool Matches(GameActivitySnapshot current, GameActivitySnapshot expected, long birth, string? image)
	{
		if (current.State == GameActivityState.Verified && expected.State == GameActivityState.Verified && current.Generation == expected.Generation && current.ProcessId == expected.ProcessId && current.StartTimeUtcTicks > 0 && current.StartTimeUtcTicks == birth && expected.StartTimeUtcTicks == birth && Same(current.GameId, expected.GameId) && Same(current.ExecutablePath, expected.ExecutablePath))
		{
			return Same(current.ExecutablePath, image);
		}
		return false;
	}

	private static bool Same(string? left, string? right)
	{
		return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
	}
}
