using System;
using System.IO;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

internal static class BootMemoryClean
{
	private struct BootEnvironment
	{
		public Guid Id;

		public uint Firmware;

		public ulong Flags;
	}

	internal static int DelayMs(long uptime)
	{
		if (uptime >= 0 && uptime <= 180000)
		{
			return (int)Math.Max(0L, 60000 - uptime);
		}
		return -1;
	}

	[DllImport("ntdll.dll")]
	private static extern int NtQuerySystemInformation(int kind, out BootEnvironment data, int size, out int returned);

	internal static Guid CurrentBoot()
	{
		if (NtQuerySystemInformation(90, out var data, Marshal.SizeOf<BootEnvironment>(), out var returned) < 0 || returned < 16)
		{
			return Guid.Empty;
		}
		return data.Id;
	}

	internal static bool Claim(string folder, Guid boot)
	{
		if (boot == Guid.Empty)
		{
			return false;
		}
		try
		{
			Directory.CreateDirectory(folder);
			using FileStream fileStream = new FileStream(Path.Combine(folder, "memory-clean.boot"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
			Span<byte> span = stackalloc byte[16];
			if (fileStream.Length == 16 && fileStream.Read(span) == 16 && new Guid(span) == boot)
			{
				return false;
			}
			fileStream.Position = 0L;
			fileStream.Write(boot.ToByteArray());
			fileStream.SetLength(16L);
			fileStream.Flush(flushToDisk: true);
			return true;
		}
		catch (IOException)
		{
			return false;
		}
		catch (UnauthorizedAccessException)
		{
			return false;
		}
	}
}
