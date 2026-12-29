using System;

namespace MaxTool.Core.Services;

public interface IWakeBookStore
{
	IDisposable Lease();

	WakeBook Load();

	void Save(WakeBook value);
}
