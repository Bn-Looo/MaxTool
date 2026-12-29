namespace MaxTool.App.Native;

internal static class NvApiMaskProxy
{
	public static byte[] Read(nint gpu)
	{
		return NvidiaNvApi.ReadMask(gpu);
	}
}
