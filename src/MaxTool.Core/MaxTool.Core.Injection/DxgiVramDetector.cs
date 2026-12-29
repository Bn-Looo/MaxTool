using System;
using System.Runtime.InteropServices;

namespace MaxTool.Core.Injection;

public static class DxgiVramDetector
{
	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int ScanAdapters(nint factory, uint slot, out nint adapter);

	[UnmanagedFunctionPointer(CallingConvention.StdCall)]
	private delegate int ReadDesc(nint adapter, out AdapterInfo info);

	private struct AdapterToken
	{
		public AdapterToken() { }

		public uint Low = default;

		public int High = default;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct AdapterInfo
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string Name;

		public uint Vendor;

		public uint Device;

		public uint SubSys;

		public uint Revision;

		public nuint DedicatedVideo;

		public nuint DedicatedSystem;

		public nuint SharedSystem;

		public AdapterToken Token;

		public uint Attributes;
	}

	private static readonly Guid Factory1Clsid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");

	private static int _cachedVramMb;

	private static long _cachedVramTick;

	[DllImport("dxgi.dll")]
	private static extern int CreateDXGIFactory1(in Guid riid, out nint factory);

	public static int TryDetectDedicatedVramMb()
	{
		long tickCount = Environment.TickCount64;
		if (_cachedVramTick != 0L && tickCount - _cachedVramTick < 30000)
		{
			return _cachedVramMb;
		}
		nint factory = IntPtr.Zero;
		try
		{
			if (CreateDXGIFactory1(in Factory1Clsid, out factory) < 0 || factory == IntPtr.Zero)
			{
				return 0;
			}
			ScanAdapters delegateForFunctionPointer = Marshal.GetDelegateForFunctionPointer<ScanAdapters>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(factory), 12 * IntPtr.Size));
			nuint num = 0u;
			nint adapter;
			for (uint num2 = 0u; num2 < 8 && delegateForFunctionPointer(factory, num2, out adapter) >= 0; num2++)
			{
				if (adapter == IntPtr.Zero)
				{
					break;
				}
				try
				{
					if (Marshal.GetDelegateForFunctionPointer<ReadDesc>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(adapter), 10 * IntPtr.Size))(adapter, out var info) < 0 || (info.Attributes & 2u) != 0)
					{
						continue;
					}
					if (info.DedicatedVideo > num)
					{
						num = info.DedicatedVideo;
					}
				}
				finally
				{
					Marshal.Release(adapter);
				}
			}
			int result = (_cachedVramMb = ((num != 0) ? ((int)Math.Round((double)num / 1048576.0)) : 0));
			_cachedVramTick = tickCount;
			return result;
		}
		catch
		{
			return 0;
		}
		finally
		{
			if (factory != IntPtr.Zero)
			{
				try
				{
					Marshal.Release(factory);
				}
				catch
				{
				}
			}
		}
	}
}
