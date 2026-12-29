using System;
using System.Buffers.Binary;
using System.IO;
using MaxTool.Core.Models;

namespace MaxTool.Core.Analysis;

public static class PeHeaderReader
{
	private const int DosHeaderSize = 64;

	private const int PePrefixSize = 6;

	public static PeArchitecture ReadArchitecture(string executablePath)
	{
		try
		{
			using FileStream fileStream = new FileStream(executablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			if (fileStream.Length < 64)
			{
				return PeArchitecture.Unknown;
			}
			Span<byte> destination = stackalloc byte[64];
			if (!ReadExactly(fileStream, destination) || destination[0] != 77 || destination[1] != 90)
			{
				return PeArchitecture.Unknown;
			}
			ref Span<byte> reference = ref destination;
			int num = BinaryPrimitives.ReadInt32LittleEndian(reference.Slice(60, reference.Length - 60));
			if (num <= 0 || num + 6 > fileStream.Length)
			{
				return PeArchitecture.Unknown;
			}
			fileStream.Position = num;
			Span<byte> destination2 = stackalloc byte[6];
			if (!ReadExactly(fileStream, destination2) || destination2[0] != 80 || destination2[1] != 69 || destination2[2] != 0 || destination2[3] != 0)
			{
				return PeArchitecture.Unknown;
			}
			reference = ref destination2;
			return BinaryPrimitives.ReadUInt16LittleEndian(reference.Slice(4, reference.Length - 4)) switch
			{
				34404 => PeArchitecture.X64, 
				332 => PeArchitecture.X86, 
				_ => PeArchitecture.Unknown, 
			};
		}
		catch
		{
			return PeArchitecture.Unknown;
		}
	}

	private static bool ReadExactly(Stream stream, Span<byte> destination)
	{
		int num2;
		for (int i = 0; i < destination.Length; i += num2)
		{
			int num = i;
			num2 = stream.Read(destination.Slice(num, destination.Length - num));
			if (num2 == 0)
			{
				return false;
			}
		}
		return true;
	}
}
