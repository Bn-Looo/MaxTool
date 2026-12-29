namespace MaxTool.App.Native;
internal static class Round2InputPolicy
{
    internal static bool CanOwnPairCloak(bool enabled, bool requested, bool paired, string route, bool outputAccepted, bool connected)
        => enabled && requested && paired && route == "gamepad" && outputAccepted && connected;
    internal static bool NeedsRescue(bool isolatedMode, bool ownsPendingLock) => !isolatedMode && ownsPendingLock;
    internal static bool CanUnmute(bool disabled, bool imeOwns, bool qamOwns) => !disabled && !imeOwns && !qamOwns;
    // Known HidHide --dev-list serialization. Unrecognized nonempty output is not evidence
    // of absence: never acquire ownership of an external entry based on an ambiguous read.
    internal static bool TryHiddenSet(string raw, out System.Collections.Generic.HashSet<string> paths)
    {
        paths = new(System.StringComparer.OrdinalIgnoreCase);
        foreach (string value in (raw ?? "").Split(new[]{'\r','\n'},System.StringSplitOptions.RemoveEmptyEntries))
        {
            string line=value.Trim(); if (line.Length==0) continue;
            const string prefix="--dev-hide ";
            if (line.StartsWith(prefix,System.StringComparison.OrdinalIgnoreCase)) line=line.Substring(prefix.Length).Trim();
            line=line.Trim('"');
            if (!(line.StartsWith("HID\\",System.StringComparison.OrdinalIgnoreCase) || line.StartsWith("USB\\",System.StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("BTH",System.StringComparison.OrdinalIgnoreCase) || line.StartsWith(@"\\?\",System.StringComparison.OrdinalIgnoreCase)))
                return false;
            paths.Add(line);
        }
        return true;
    }
}
