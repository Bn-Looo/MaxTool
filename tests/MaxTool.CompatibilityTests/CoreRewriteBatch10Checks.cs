using System.Buffers.Binary;
using MaxTool.Core.Models;

internal static class CoreRewriteBatch10Checks
{
    public static void Run(Action<bool, string> verify)
    {
        ChecksumChecks(verify);
        DecodeChecks(verify);
        UpdateChecks(verify);
        MapAndLabelChecks(verify);
        ReportChecks(verify);
        GhostChecks(verify);
    }

    private static byte[] NewConfig() => new byte[GpdV2PacketCodec.ConfigBufferSize];

    private static void PutWord(byte[] buffer, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset, 2), value);

    private static void ChecksumChecks(Action<bool, string> verify)
    {
        var buffer = NewConfig();
        buffer[0] = 0xAA;
        buffer[1] = 0xBB;
        verify(GpdV2PacketCodec.ComputeChecksum(buffer) == 0,
            "Checksum ignores the 12-byte header and starts at the config body.");
        buffer[100] = 7;
        buffer[1023] = 2;
        verify(GpdV2PacketCodec.ComputeChecksum(buffer) == 9 &&
            GpdV2PacketCodec.ComputeBytesSum(new byte[] { 0xFF, 0x02 }) == 0x0101,
            "Checksum sums the whole config body and generic byte sums wrap to 16 bits.");

        var threw = false;
        try
        {
            GpdV2PacketCodec.ComputeChecksum(new byte[10]);
        }
        catch (ArgumentException)
        {
            threw = true;
        }
        verify(threw && !GpdV2PacketCodec.VerifyChecksum(new byte[10]),
            "A wrongly sized buffer throws for checksum computation and fails verification.");

        var signed = NewConfig();
        signed[12] = 0x10;
        GpdV2PacketCodec.UpdateChecksumInPlace(signed);
        verify(GpdV2PacketCodec.VerifyChecksum(signed) &&
            BinaryPrimitives.ReadUInt16LittleEndian(signed.AsSpan(4, 2)) == 0x10 &&
            BinaryPrimitives.ReadUInt16LittleEndian(signed.AsSpan(8, 2)) == 0xFFEF,
            "In-place checksum writes the sum and its one's complement.");
        signed[12] = 0x11;
        verify(!GpdV2PacketCodec.VerifyChecksum(signed), "A modified body invalidates the stored checksum.");

        var headerOnly = NewConfig();
        headerOnly[12] = 0x05;
        GpdV2PacketCodec.UpdateConfigHeaderChecksum(headerOnly);
        verify(GpdV2PacketCodec.VerifyChecksum(headerOnly),
            "Header checksum update also produces a valid stored pair.");
    }

    private static void DecodeChecks(Action<bool, string> verify)
    {
        var buffer = NewConfig();
        buffer[12 + 160] = 2;
        buffer[12 + 161] = 1;
        PutWord(buffer, 12 + 82 * 2, 0x0068);
        buffer[12 + 356] = 2;
        buffer[12 + 357] = 2;
        PutWord(buffer, 12 + 180 * 2, 0x00E1);
        PutWord(buffer, 12 + 180 * 2 + 6, 0x0010);
        buffer[12 + 944] = 2;
        buffer[12 + 949] = unchecked((byte)(sbyte)-5);
        buffer[12 + 951] = 7;
        buffer[12 + 959] = 3;

        var decoded = GpdV2PacketCodec.Decode(buffer, "X3.06", "K1.08");
        verify(decoded.Connected && decoded.FirmwareX == "X3.06" && decoded.FirmwareK == "K1.08" &&
            decoded.L4Mode == 2 && decoded.L4Slots == 1 && decoded.L4KeyCode == 0x0068 &&
            decoded.L4KeyLabel == "F13 (MaxTool 侧栏)" && decoded.L4ComboCodes.Count == 0 &&
            decoded.R4Mode == 2 && decoded.R4Slots == 2 && decoded.R4KeyCode == 0x00E1 &&
            decoded.R4ComboCodes.SequenceEqual(new ushort[] { 0x00E1, 0x0010 }) &&
            decoded.R4KeyLabel == "多键组合宏 (Shift + M)" &&
            decoded.RumbleLevel == 2 && decoded.LeftDeadzone == -5 && decoded.RightDeadzone == 7 &&
            decoded.EmulationMode == 3 && !decoded.ChecksumValid,
            "Decode reads paddle modes, a single key, a single modifier combo, rumble, signed deadzones and emulation mode.");

        GpdV2PacketCodec.UpdateChecksumInPlace(buffer);
        verify(GpdV2PacketCodec.Decode(buffer).ChecksumValid,
            "Decode reports a valid checksum after the stored pair is refreshed.");
    }

    private static void UpdateChecks(Action<bool, string> verify)
    {
        var buffer = NewConfig();
        GpdV2PacketCodec.ApplyUpdateInPlace(buffer, new GpdControllerUpdateRequest
        {
            L4SingleHidCode = 0x0068,
            R4ComboCodes = new List<ushort> { 0x0004, 0x00E0, 0x0015, 0x0019, 0x0009, 0x0008, 0x0007 },
            RumbleLevel = 0,
            LeftDeadzone = -10,
            RightDeadzone = 10,
        });
        var after = GpdV2PacketCodec.Decode(buffer);
        verify(after.L4Mode == 2 && after.L4Slots == 1 && after.L4KeyCode == 0x0068 &&
            after.L4KeyLabel == "F13 (MaxTool 侧栏)" && after.L4ComboCodes.Count == 0,
            "Applying a single HID code writes mode 2 with one key slot.");
        verify(after.R4Mode == 2 && after.R4Slots == 6 &&
            after.R4ComboCodes.SequenceEqual(new ushort[] { 0x00E0, 0x0004, 0x0015, 0x0019, 0x0009, 0x0008 }) &&
            after.R4KeyLabel == "多键组合宏 (Ctrl + A + R + V 等6键)" && after.ChecksumValid,
            "Applying a combo deduplicates, moves modifiers first, caps at six keys and refreshes the checksum.");
        verify(after.RumbleLevel == 0 && after.LeftDeadzone == -10 && after.RightDeadzone == 10,
            "Applying an update clamps rumble and signed deadzones.");

        GpdV2PacketCodec.ApplyUpdateInPlace(buffer, new GpdControllerUpdateRequest
        {
            L4SingleHidCode = -1,
            R4SingleHidCode = null,
            RumbleLevel = 1,
            LeftDeadzone = 0,
            RightDeadzone = 0,
        });
        var preserved = GpdV2PacketCodec.Decode(buffer);
        verify(preserved.L4KeyCode == 0x0068 && preserved.R4Slots == 6 && preserved.RumbleLevel == 1 &&
            preserved.LeftDeadzone == 0 && preserved.RightDeadzone == 0 && preserved.ChecksumValid,
            "Null or negative single-key codes preserve the existing paddle mapping.");

        GpdV2PacketCodec.ApplyUpdateInPlace(buffer, new GpdControllerUpdateRequest
        {
            L4ComboCodes = new List<ushort> { 0, 0, 0x0068 },
        });
        var singleFromCombo = GpdV2PacketCodec.Decode(buffer);
        verify(singleFromCombo.L4Mode == 2 && singleFromCombo.L4Slots == 1 &&
            singleFromCombo.L4KeyCode == 0x0068 && singleFromCombo.L4ComboCodes.Count == 0,
            "A combo list collapsing to one code is written as a single Key.");

        GpdV2PacketCodec.ApplyUpdateInPlace(buffer, new GpdControllerUpdateRequest
        {
            R4SingleHidCode = 0,
        });
        var cleared = GpdV2PacketCodec.Decode(buffer);
        verify(cleared.R4Slots == 0 && cleared.R4KeyCode == 0 && cleared.R4ComboCodes.Count == 0 &&
            cleared.R4KeyLabel == "未映射",
            "A zero single HID code clears the slot and reports it as unmapped.");
    }

    private static void MapAndLabelChecks(Action<bool, string> verify)
    {
        verify(GpdV2PacketCodec.MapWindowsVkToHidUsage(0x41, 0x1E, 0) == 0x0004 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x5A, 0x2C, 0) == 0x001D &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x31, 0x02, 0) == 0x001E &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x39, 0x0A, 0) == 0x0026 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x30, 0x0B, 0) == 0x0027 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x74, 0x3F, 0) == 0x003E &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x7C, 0x64, 0) == 0x0068 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x80, 0x64, 0) == 0x006C &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x0D, 0x1C, 0) == 0x0028 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x5B, 0x5B, 0x01) == 0x00E3 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x11, 0x1D, 0) == 0x00E0 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x11, 0x1D, 0x01) == 0x00E4 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0x12, 0x38, 0) == 0x00E2 &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0xFF, 0x00, 0) == 0,
            "Virtual-key mapping covers letters, digits, F-keys, Win, generic and extended modifiers and unknown keys.");

        verify(GpdV2PacketCodec.IsAltGrSyntheticLeftCtrl(0xA2, 0x21D, 0) &&
            GpdV2PacketCodec.IsAltGrSyntheticLeftCtrl(0xA2, 0x1D, 0x01) &&
            !GpdV2PacketCodec.IsAltGrSyntheticLeftCtrl(0xA2, 0x1D, 0) &&
            GpdV2PacketCodec.MapWindowsVkToHidUsage(0xA2, 0x21D, 0) == 0 &&
            GpdV2PacketCodec.IsKeyboardModifier(0x00E0) && GpdV2PacketCodec.IsKeyboardModifier(0x00E7) &&
            !GpdV2PacketCodec.IsKeyboardModifier(0x00DF) && !GpdV2PacketCodec.IsKeyboardModifier(0x0004),
            "AltGr synthetic Left Ctrl is detected by scan code or extended flag and modifier range stays 0xE0-0xE7.");

        verify(GpdV2PacketCodec.ResolveKeyLabel(0x0068) == "F13 (MaxTool 侧栏)" &&
            GpdV2PacketCodec.ResolveKeyLabel(0x002C) == "Space (跳跃/确认)" &&
            GpdV2PacketCodec.ResolveKeyLabel(0x0069) == "F14（MaxTool 性能 OSD）" &&
            GpdV2PacketCodec.ResolveKeyLabel(0x00E1) == "LShift (冲刺)" &&
            GpdV2PacketCodec.ResolveKeyLabel(0x8000) == "手柄 ↑ (D-Pad Up)" &&
            GpdV2PacketCodec.ResolveKeyLabel(0x002E) == "=" &&
            GpdV2PacketCodec.ResolveKeyLabel(0x002D) == "-" &&
            GpdV2PacketCodec.ResolveKeyLabel(0x1234) == "HID 0x1234" &&
            GpdV2PacketCodec.ResolveShortKeyLabel(0x8007) == "手柄A" &&
            GpdV2PacketCodec.ResolveShortKeyLabel(0x00E4) == "RCtrl" &&
            GpdV2PacketCodec.ResolveShortKeyLabel(0x1234) == "HID 0x1234",
            "Key label tables resolve extended, standard and short names plus unknown HID fallback.");

        verify(GpdV2PacketCodec.DescribeHidKey(0, 0, 0) == "未映射" &&
            GpdV2PacketCodec.DescribeHidKey(0x0068, 2, 1) == "F13 (MaxTool 侧栏)" &&
            GpdV2PacketCodec.DescribeHidKey(0x0068, 2, 4) == "多键组合宏 (4槽: F13 (MaxTool 侧栏)...)" &&
            GpdV2PacketCodec.DescribeHidKey(0x0068, 0, 4) == "F13 (MaxTool 侧栏) (旧格式，请点应用修复)" &&
            GpdV2PacketCodec.DescribeHidKey(0, 2, 4) == "未映射" &&
            GpdV2PacketCodec.DescribeCombo(new ushort[] { 0x0004 }, 2, 1) == "A" &&
            GpdV2PacketCodec.DescribeCombo(new ushort[] { 0x8000, 0x8001, 0x8002, 0x8003, 0x8004, 0x8005 }, 2, 6) ==
                "多键组合宏 (手柄↑ + 手柄↓ + 手柄← + 手柄→ 等6键)",
            "HID key and combo descriptions follow single, macro, legacy and multi-key formats.");
    }

    private static void ReportChecks(Action<bool, string> verify)
    {
        var init1 = GpdV2PacketCodec.BuildV2Init1Report();
        verify(init1.Length == 64 && init1[0] == 0x01 && init1[1] == 0x21 && init1[2] == 56 &&
            init1.Skip(8).Take(56).SequenceEqual(GpdV2PacketCodec.V2Init1Payload) &&
            BinaryPrimitives.ReadUInt16LittleEndian(init1.AsSpan(6, 2)) ==
                GpdV2PacketCodec.ComputeBytesSum(GpdV2PacketCodec.V2Init1Payload),
            "V2 init-1 report carries the 56-byte payload with its checksum.");

        var init2 = GpdV2PacketCodec.BuildV2Init2Report();
        verify(init2.Length == 64 && init2[0] == 0x01 && init2[1] == 0x2B && init2[2] == 4 &&
            init2[6] == 0xD7 && init2[7] == 0x00 && init2[8] == 0xD0 && init2[9] == 0x07,
            "V2 init-2 report carries the 4-byte payload and 0xD7 checksum.");

        var simple = GpdV2PacketCodec.BuildV2SimpleCommand(0x3B, 5, withMagic4: true);
        verify(simple.Length == 64 && simple[0] == 0x01 && simple[1] == 0x3B && simple[2] == 5 &&
            simple[6] == 4 && simple[9] == 4,
            "Simple V2 command sets the command, count and magic bytes.");

        var page = GpdV2PacketCodec.BuildV2WritePageReport(0x0102, new byte[] { 1, 2, 3 });
        verify(page[1] == 0x43 && page[2] == 3 && page[4] == 0x02 && page[5] == 0x01 &&
            page[6] == 6 && page[7] == 0 && page[8] == 1 && page[10] == 3,
            "Write-page report encodes the little-endian offset, count, sum and data.");

        var response = new byte[64];
        response[8] = 0x10;
        response[9] = 0x20;
        PutWord(response, 6, 0x30);
        verify(GpdV2PacketCodec.IsValidV2Response(response), "A checksum-correct response is valid.");
        response[8] = 0xE2;
        PutWord(response, 6, 0xE2);
        verify(!GpdV2PacketCodec.IsValidV2Response(response), "Response byte 0xE2 marks a firmware rejection.");
        PutWord(response, 6, 0x30);
        verify(!GpdV2PacketCodec.IsValidV2Response(response), "A wrong response checksum is rejected.");

        var dataPacket = new byte[64];
        dataPacket[2] = 56;
        dataPacket[8] = 0xE2;
        PutWord(dataPacket, 6, 0xE2);
        verify(GpdV2PacketCodec.IsValidV2DataPacket(dataPacket),
            "A data packet starting with 0xE2 is valid when its checksum matches.");
        dataPacket[2] = 0;
        verify(!GpdV2PacketCodec.IsValidV2DataPacket(dataPacket), "A zero-length data packet is invalid.");
        dataPacket[2] = 57;
        verify(!GpdV2PacketCodec.IsValidV2DataPacket(dataPacket), "An oversized data packet is invalid.");

        var command = GpdV2PacketCodec.BuildCommandReport(0x11, 2, 3);
        verify(command.Length == 64 && command[0] == 0x01 && command[1] == 0xA5 && command[2] == 0x11 &&
            command[3] == 0x5A && command[4] == 0xEE && command[5] == 0 && command[6] == 2 && command[7] == 3,
            "Command report uses the A5 cmd 5A complement header and page bytes.");

        var config = NewConfig();
        for (var i = 0; i < 120; i++)
        {
            config[i] = (byte)(i + 1);
        }
        var chunkReport = GpdV2PacketCodec.BuildWriteChunkReport(config, 1);
        verify(chunkReport[2] == 0x41 && chunkReport[6] == 2 && chunkReport[8] == 53 && chunkReport[59] == 104,
            "Write-chunk report copies the 52-byte packet at the indexed offset.");
    }

    private static void GhostChecks(Action<bool, string> verify)
    {
        var none = GpdV2PacketCodec.ComputeGhostPaddleSuppression(null);
        var disconnected = GpdV2PacketCodec.ComputeGhostPaddleSuppression(new GpdControllerConfig());
        var free = GpdV2PacketCodec.ComputeGhostPaddleSuppression(new GpdControllerConfig
        {
            Connected = true,
            L4Slots = 1,
            L4KeyCode = 0x0068,
        });
        verify(none == (false, false) && disconnected == (false, false) && free == (true, true),
            "Ghost paddle suppression is off without a connected config and on when neither F14 nor F15 is mapped.");

        var usesF14 = GpdV2PacketCodec.ComputeGhostPaddleSuppression(new GpdControllerConfig
        {
            Connected = true,
            L4ComboCodes = new List<ushort> { 0x00E0, 0x0069 },
        });
        var usesF15 = GpdV2PacketCodec.ComputeGhostPaddleSuppression(new GpdControllerConfig
        {
            Connected = true,
            R4Slots = 1,
            R4KeyCode = 0x006A,
        });
        verify(usesF14 == (false, true) && usesF15 == (true, false),
            "An explicitly mapped F14 or F15 ghost key is released while the other stays suppressed.");
    }
}
