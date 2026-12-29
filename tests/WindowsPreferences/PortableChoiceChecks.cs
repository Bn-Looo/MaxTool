using MaxTool.App.Native;
using static MaxTool.App.Native.WindowsOptimizeCatalog;

internal static class PortableChoiceChecks
{
    // Current Export/Import "My Configuration" permits typed values only. The original-device
    // receipt remains separate from portable desired state; invalid literals must not import.
    internal static bool ExactChoices(Setting row) =>
        row.Portable && row.Choices.Length >= 2 &&
        row.Choices.All(c=>AcceptsPortableValue(row,c.Value) &&
            TryPortableEncode(row,c.Value,out string encoded) && encoded==c.Value) &&
        !AcceptsPortableValue(row,null) &&
        AcceptsPortableValue(row,"")==row.Choices.Any(c=>c.Value=="") &&
        !AcceptsPortableValue(row,"__invalid_setting_value__") &&
        !TryPortableEncode(row,"__invalid_setting_value__",out _);
}
