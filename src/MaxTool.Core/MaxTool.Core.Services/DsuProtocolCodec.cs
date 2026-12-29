using System;
using System.Buffers.Binary;

namespace MaxTool.Core.Services;

public static class DsuProtocolCodec
{
	public const ushort ProtocolVersion = 1001;

	public const int HeaderSize = 16;

	public const int MinPacketSize = 20;

	public const uint MsgVersionInfo = 1048576u;

	public const uint MsgControllerInfo = 1048577u;

	public const uint MsgControllerData = 1048578u;

	public const int VersionInfoPacketLength = 22;

	public const int ControllerInfoPacketLength = 32;

	public const int ControllerDataPacketLength = 100;

	private const int CrcOffset = 8;

	private const int SlotOffset = 20;

	private const int SlotSize = 11;

	private const int SlotRequestLimit = 4;

	private const uint CrcPoly = 3988292384u;

	private static readonly byte[] ClientMagic = new byte[4] { 68, 83, 85, 67 };

	private static readonly byte[] ServerMagic = new byte[4] { 68, 83, 85, 83 };

	private static readonly uint[] CrcLut = MakeCrcLut();

	private static readonly (ushort Source, int Offset, byte Value)[] ButtonPlan = new(ushort, int, byte)[25]
	{
		(32, 36, 1),
		(64, 36, 2),
		(128, 36, 4),
		(16, 36, 8),
		(1, 36, 16),
		(8, 36, 32),
		(2, 36, 64),
		(4, 36, 128),
		(256, 37, 4),
		(512, 37, 8),
		(32768, 37, 16),
		(8192, 37, 32),
		(4096, 37, 64),
		(16384, 37, 128),
		(1024, 38, 1),
		(4, 44, byte.MaxValue),
		(2, 45, byte.MaxValue),
		(8, 46, byte.MaxValue),
		(1, 47, byte.MaxValue),
		(32768, 48, byte.MaxValue),
		(8192, 49, byte.MaxValue),
		(4096, 50, byte.MaxValue),
		(16384, 51, byte.MaxValue),
		(512, 52, byte.MaxValue),
		(256, 53, byte.MaxValue)
	};

	private static uint[] MakeCrcLut()
	{
		uint[] array = new uint[256];
		for (uint num = 0u; num < 256; num++)
		{
			uint num2 = num;
			for (int i = 0; i < 8; i++)
			{
				num2 = (((num2 & (true ? 1u : 0u)) != 0) ? ((num2 >> 1) ^ 0xEDB88320u) : (num2 >> 1));
			}
			array[num] = num2;
		}
		return array;
	}

	public static uint ComputeCrc32(ReadOnlySpan<byte> data)
	{
		uint num = uint.MaxValue;
		while (!data.IsEmpty)
		{
			num = CrcLut[(byte)num ^ data[0]] ^ (num >> 8);
			data = data.Slice(1, data.Length - 1);
		}
		return ~num;
	}

	private static ushort ReadU16(ReadOnlySpan<byte> buffer, int offset)
	{
		return BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(offset, 2));
	}

	private static uint ReadU32(ReadOnlySpan<byte> buffer, int offset)
	{
		return BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset, 4));
	}

	private static int ReadI32(ReadOnlySpan<byte> buffer, int offset)
	{
		return BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(offset, 4));
	}

	private static void PutU16(Span<byte> buffer, int offset, ushort value)
	{
		BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(offset, 2), value);
	}

	private static void PutU32(Span<byte> buffer, int offset, uint value)
	{
		BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(offset, 4), value);
	}

	private static void PutU64(Span<byte> buffer, int offset, ulong value)
	{
		BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(offset, 8), value);
	}

	private static void PutF32(Span<byte> buffer, int offset, float value)
	{
		BinaryPrimitives.WriteSingleLittleEndian(buffer.Slice(offset, 4), value);
	}

	public static bool TryParseClientPacket(ReadOnlySpan<byte> packet, out DsuClientPacket parsed)
	{
		parsed = default(DsuClientPacket);
		if (packet.Length < 20 || !packet.Slice(0, 4).SequenceEqual(ClientMagic))
		{
			return false;
		}
		if (ReadU16(packet, 4) > 1001)
		{
			return false;
		}
		int num = ReadU16(packet, 6);
		int num2 = 16 + num;
		if (num < 4 || num2 > packet.Length)
		{
			return false;
		}
		if (!ChecksumMatches(packet.Slice(0, num2)))
		{
			return false;
		}
		uint clientId = ReadU32(packet, 12);
		uint num3 = ReadU32(packet, 16);
		switch (num3)
		{
		case 1048576u:
			parsed = new DsuClientPacket(clientId, num3, Array.Empty<byte>(), 0, 0, 0uL);
			return true;
		case 1048577u:
		{
			if (num2 < 24)
			{
				return false;
			}
			int num4 = ReadI32(packet, 20);
			if (num4 < 0 || num4 > 4 || 24 + num4 > num2)
			{
				return false;
			}
			parsed = new DsuClientPacket(clientId, num3, packet.Slice(24, num4).ToArray(), 0, 0, 0uL);
			return true;
		}
		case 1048578u:
			if (num2 < 28)
			{
				return false;
			}
			parsed = new DsuClientPacket(clientId, num3, Array.Empty<byte>(), packet[20], packet[21], ReadMac(packet.Slice(22, 6)));
			return true;
		default:
			return false;
		}
	}

	public static byte[] BuildVersionResponse(uint serverId)
	{
		byte[] array = new byte[22];
		WriteHead(array, serverId, 1048576u);
		PutU16(array, 20, 1001);
		Sign(array);
		return array;
	}

	public static byte[] BuildControllerInfoResponse(uint serverId, byte slot, bool connected, byte battery = 5, ReadOnlySpan<byte> mac = default(ReadOnlySpan<byte>))
	{
		byte[] array = new byte[32];
		WriteHead(array, serverId, 1048577u);
		WriteSlot(array.AsSpan(20, 11), slot, connected, battery, mac);
		array[31] = 0;
		Sign(array);
		return array;
	}

	public static byte[] BuildControllerDataPacket(uint serverId, byte slot, uint packetNumber, in DsuMotionSample motion, in DsuPadState pad, bool connected = true, byte battery = 5, ReadOnlySpan<byte> mac = default(ReadOnlySpan<byte>))
	{
		byte[] array = new byte[100];
		WriteControllerDataPacket(array, serverId, slot, packetNumber, in motion, in pad, connected, battery, mac);
		return array;
	}

	public static void WriteControllerDataPacket(Span<byte> buffer, uint serverId, byte slot, uint packetNumber, in DsuMotionSample motion, in DsuPadState pad, bool connected = true, byte battery = 5, ReadOnlySpan<byte> mac = default(ReadOnlySpan<byte>))
	{
		if (buffer.Length < 100)
		{
			throw new ArgumentException($"Buffer must be at least {100} bytes.", "buffer");
		}
		Span<byte> span = buffer.Slice(0, 100);
		span.Clear();
		WriteHead(span, serverId, 1048578u);
		WriteSlot(span.Slice(20, 11), slot, connected, battery, mac);
		span[31] = (connected ? ((byte)1) : ((byte)0));
		PutU32(span, 32, packetNumber);
		ushort buttonsMask = pad.ButtonsMask;
		for (int i = 0; i < ButtonPlan.Length; i++)
		{
			(ushort, int, byte) tuple = ButtonPlan[i];
			if ((buttonsMask & tuple.Item1) != 0)
			{
				span[tuple.Item2] |= tuple.Item3;
			}
		}
		if (pad.LeftTrigger > 30)
		{
			span[37] |= 1;
		}
		if (pad.RightTrigger > 30)
		{
			span[37] |= 2;
		}
		span[40] = ScaleStick(pad.ThumbLX);
		span[41] = ScaleStick(pad.ThumbLY);
		span[42] = ScaleStick(pad.ThumbRX);
		span[43] = ScaleStick(pad.ThumbRY);
		span[54] = pad.RightTrigger;
		span[55] = pad.LeftTrigger;
		PutU64(span, 68, motion.TimestampMicroseconds);
		PutF32(span, 76, motion.AccelX);
		PutF32(span, 80, motion.AccelY);
		PutF32(span, 84, motion.AccelZ);
		PutF32(span, 88, motion.GyroPitchDegPerSec);
		PutF32(span, 92, motion.GyroYawDegPerSec);
		PutF32(span, 96, motion.GyroRollDegPerSec);
		Sign(span);
	}

	private static bool ChecksumMatches(ReadOnlySpan<byte> frame)
	{
		uint num = ReadU32(frame, 8);
		Span<byte> span = ((frame.Length <= 512) ? stackalloc byte[frame.Length] : ((Span<byte>)new byte[frame.Length]));
		Span<byte> span2 = span;
		frame.CopyTo(span2);
		span2.Slice(8, 4).Clear();
		return ComputeCrc32(span2) == num;
	}

	private static ulong ReadMac(ReadOnlySpan<byte> bytes)
	{
		ulong num = 0uL;
		for (int num2 = 5; num2 >= 0; num2--)
		{
			num = (num << 8) | bytes[num2];
		}
		return num;
	}

	private static byte ScaleStick(short axis)
	{
		return (byte)Math.Clamp((axis + 32768) * 255 / 65535, 0, 255);
	}

	private static void WriteHead(Span<byte> frame, uint serverId, uint messageType)
	{
		ServerMagic.CopyTo(frame);
		PutU16(frame, 4, 1001);
		PutU16(frame, 6, (ushort)(frame.Length - 16));
		frame.Slice(8, 4).Clear();
		PutU32(frame, 12, serverId);
		PutU32(frame, 16, messageType);
	}

	private static void WriteSlot(Span<byte> block, byte slot, bool connected, byte battery, ReadOnlySpan<byte> mac)
	{
		block[0] = slot;
		block[1] = (byte)(connected ? 2u : 0u);
		block[2] = (byte)(connected ? 2u : 0u);
		block[3] = (connected ? ((byte)1) : ((byte)0));
		if (mac.Length >= 6)
		{
			mac.Slice(0, 6).CopyTo(block.Slice(4, 6));
		}
		else
		{
			block[4] = 72;
			block[5] = 68;
			block[6] = 87;
			block[7] = 53;
			block[8] = 0;
			block[9] = slot;
		}
		block[10] = (byte)(connected ? battery : 0);
	}

	private static void Sign(Span<byte> frame)
	{
		frame.Slice(8, 4).Clear();
		PutU32(frame, 8, ComputeCrc32(frame));
	}
}
