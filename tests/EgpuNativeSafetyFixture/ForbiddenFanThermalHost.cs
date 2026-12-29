// CPU fixture only: the new internal-GPU thermal classifier would query
// real PnP/DXGI/DXCore. Do not link that host path into this fixture.
// A call must stop here before either native identity or NVML sampling.
namespace MaxTool.App.Native;
internal static class FanIntegratedGpuProof
{
    internal static string? CaptureOtherTopology()
        => throw new InvalidOperationException("Fan thermal host operations prohibited in CPU fixture");
}
