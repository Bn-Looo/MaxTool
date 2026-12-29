// Test only: Win32Interop.LogDiag goes to stderr instead of starting the desktop bridge.
global using System.IO;
namespace MaxTool.App.Bridge;
internal static class WebUiBridge
{
    public static void LogDiag(string message) => Console.Error.WriteLine(message);
}
