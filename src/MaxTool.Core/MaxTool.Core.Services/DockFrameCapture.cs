using System.Runtime.CompilerServices;

namespace MaxTool.Core.Services;

public sealed class DockFrameCapture
{
	[CompilerGenerated]
	private int _003CgamePid_003EP;

	[CompilerGenerated]
	private long _003CstartedAtMs_003EP;

	private (string Source, string Stream)? _scope;

	private long _stamp;

	public DockFrameCapture(int gamePid, long startedAtMs)
	{
		_003CgamePid_003EP = gamePid;
		_003CstartedAtMs_003EP = startedAtMs;
	}

	public DockFrameAdmission Observe(int targetPid, int rendererPid, string source, string stream, long stamp, long producedAtMs, long nowMs, bool fresh, bool hasLowFps)
	{
		if (!fresh || producedAtMs < _003CstartedAtMs_003EP || producedAtMs > nowMs || nowMs - producedAtMs > 2500)
		{
			return DockFrameAdmission.Wait;
		}
		(string, string) tuple = (source, stream);
		if (targetPid == _003CgamePid_003EP && rendererPid == _003CgamePid_003EP)
		{
			if (_scope.HasValue)
			{
				(string, string) value = _scope.Value;
				(string, string) tuple2 = tuple;
				if (value.Item1 != tuple2.Item1 || value.Item2 != tuple2.Item2)
				{
					goto IL_00ea;
				}
			}
			if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(stream) || stamp <= 0 || !hasLowFps)
			{
				return DockFrameAdmission.Wait;
			}
			if (_scope.HasValue && stamp < _stamp)
			{
				return DockFrameAdmission.ScopeChanged;
			}
			if (_scope.HasValue && stamp == _stamp)
			{
				return DockFrameAdmission.Wait;
			}
			_scope = tuple;
			_stamp = stamp;
			return DockFrameAdmission.Accepted;
		}
		goto IL_00ea;
		IL_00ea:
		return DockFrameAdmission.ScopeChanged;
	}
}
