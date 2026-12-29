namespace MaxTool.App.Native;

internal sealed record PreferenceReading(string Raw, WindowsOptimizeCatalog.Choice[] Options, string? Guard = null, string? Scope = null);
