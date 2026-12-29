namespace MaxTool.App.Native;

internal interface IWindowsPreferenceHost
{
	PreferenceDesktop Desktop();

	PreferenceReading Read(WindowsOptimizeCatalog.Setting setting);

	bool Request(WindowsOptimizeCatalog.Setting setting, string expected, string value, PreferenceDesktop desktop);

	bool StagePower(WindowsOptimizeCatalog.Setting setting, string expected, string value, PreferenceDesktop desktop)
	{
		return false;
	}

	bool PublishPowerPair(WindowsOptimizeCatalog.Setting ac, WindowsOptimizeCatalog.Setting dc, string acValue, string dcValue, PreferenceDesktop desktop)
	{
		return false;
	}

	bool PageAvailable(string id)
	{
		return true;
	}

	void OpenPage(string id);
}
