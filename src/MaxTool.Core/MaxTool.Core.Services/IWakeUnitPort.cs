using System.Collections.Generic;

namespace MaxTool.Core.Services;

public interface IWakeUnitPort
{
	IReadOnlyList<WakeUnit> Read();

	bool TryWrite(WakeUnit expected, bool enabled);
}
