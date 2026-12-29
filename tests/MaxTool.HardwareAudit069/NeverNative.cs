namespace MaxTool.App.Native;
// Only the injected _capture delegate is exercised. Any unintended native path
// is made impossible in this isolated runner.
internal sealed class NvidiaGpuService
{
    internal bool TryReadInternalFanTemperature(out int? peak) => throw new InvalidOperationException("Native path forbidden");
    internal void Dispose() {}
}
