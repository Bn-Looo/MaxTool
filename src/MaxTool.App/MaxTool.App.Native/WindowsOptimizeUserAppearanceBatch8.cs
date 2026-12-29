namespace MaxTool.App.Native;

internal static class WindowsOptimizeUserAppearanceBatch8
{
	private const string Word = "Software\\Microsoft\\Office\\16.0\\Word\\Options";

	private const string Excel = "Software\\Microsoft\\Office\\16.0\\Excel\\Options";

	internal static WindowsOptimizeUserAppearance.Rule[] Rows()
	{
		return new WindowsOptimizeUserAppearance.Rule[2]
		{
			new WindowsOptimizeUserAppearance.Rule("privacy.word-copilot", "Word Copilot", "Software\\Microsoft\\Office\\16.0\\Word\\Options", "EnableCopilot", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset", "已启用（移除禁用值）"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			}),
			new WindowsOptimizeUserAppearance.Rule("privacy.excel-copilot", "Excel Copilot", "Software\\Microsoft\\Office\\16.0\\Excel\\Options", "EnableCopilot", 0, TrackApps: false, Suggestions: false, 22621, new WindowsOptimizeCatalog.Choice[2]
			{
				new WindowsOptimizeCatalog.Choice("unset", "已启用（移除禁用值）"),
				new WindowsOptimizeCatalog.Choice("0", "已禁用")
			})
		};
	}
}
