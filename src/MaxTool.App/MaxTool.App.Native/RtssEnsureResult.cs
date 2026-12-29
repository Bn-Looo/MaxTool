namespace MaxTool.App.Native;

public sealed record RtssEnsureResult(bool Running, bool Installed, bool Launched, bool InstalledNow, string Message);
