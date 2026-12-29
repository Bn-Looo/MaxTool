using System.Buffers.Binary;
using System.Text;
using MaxTool.Core.Config;
using MaxTool.Core.Discovery;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch4Checks
{
    public static void Run(Action<bool, string> verify)
    {
        DsuChecks(verify);
        IniChecks(verify);
        VdfChecks(verify);
    }

    private static bool HasValidCrc(byte[] frame)
    {
        var expected = BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(8, 4));
        var copy = (byte[])frame.Clone();
        copy.AsSpan(8, 4).Clear();
        return DsuProtocolCodec.ComputeCrc32(copy) == expected;
    }

    private static byte[] ClientPacket(uint clientId, uint messageType, ReadOnlySpan<byte> body)
    {
        var packet = new byte[20 + body.Length];
        Encoding.ASCII.GetBytes("DSUC").CopyTo(packet, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), DsuProtocolCodec.ProtocolVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), (ushort)(4 + body.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(12, 4), clientId);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(16, 4), messageType);
        body.CopyTo(packet.AsSpan(20));
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8, 4), DsuProtocolCodec.ComputeCrc32(packet));
        return packet;
    }

    private static void DsuChecks(Action<bool, string> verify)
    {
        verify(DsuProtocolCodec.ComputeCrc32("123456789"u8) == 0xCBF43926u,
            "DSU CRC32 matches the standard check vector.");

        var versionReply = DsuProtocolCodec.BuildVersionResponse(0x11223344u);
        verify(versionReply.Length == 22 &&
            Encoding.ASCII.GetString(versionReply, 0, 4) == "DSUS" &&
            BinaryPrimitives.ReadUInt16LittleEndian(versionReply.AsSpan(4, 2)) == 1001 &&
            BinaryPrimitives.ReadUInt16LittleEndian(versionReply.AsSpan(6, 2)) == 6 &&
            BinaryPrimitives.ReadUInt32LittleEndian(versionReply.AsSpan(12, 4)) == 0x11223344u &&
            BinaryPrimitives.ReadUInt32LittleEndian(versionReply.AsSpan(16, 4)) == DsuProtocolCodec.MsgVersionInfo &&
            BinaryPrimitives.ReadUInt16LittleEndian(versionReply.AsSpan(20, 2)) == 1001 &&
            HasValidCrc(versionReply),
            "DSU version response carries magic, protocol version, ids and a valid CRC.");

        var infoReply = DsuProtocolCodec.BuildControllerInfoResponse(9u, 3, true, 0x0e, new byte[] { 1, 2, 3, 4, 5, 6 });
        verify(infoReply.Length == 32 && infoReply[20] == 3 && infoReply[21] == 2 && infoReply[22] == 2 &&
            infoReply[23] == 1 && infoReply[24] == 1 && infoReply[29] == 6 && infoReply[30] == 0x0e && infoReply[31] == 0 &&
            HasValidCrc(infoReply),
            "DSU controller info response encodes slot, connection, USB type, MAC, battery and CRC.");

        var motion = new DsuMotionSample(0x0102030405060708ul, 1.5f, -2.5f, 0.25f, 10, 20, 30);
        var pad = new DsuPadState(0x1000 | 0x0001 | 0x0400, 30, 31, -32768, 0, 32767, 1234);
        var data = DsuProtocolCodec.BuildControllerDataPacket(5u, 1, 0xAABBCCDDu, in motion, in pad);
        verify(data.Length == 100 && data[31] == 1 &&
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(32, 4)) == 0xAABBCCDDu &&
            data[36] == 0x10 && data[37] == 0x42 && data[38] == 1 &&
            data[40] == 0 && data[41] == 127 && data[42] == 255,
            "DSU controller data encodes packet number, button bytes, guide flag and scaled sticks.");

        verify(data[46] == 0 && data[47] == 255 && data[50] == 255 && data[52] == 0 && data[54] == 31 && data[55] == 30 &&
            BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(68, 8)) == motion.TimestampMicroseconds &&
            BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(76, 4)) == 1.5f &&
            BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(96, 4)) == 30f &&
            HasValidCrc(data),
            "DSU controller data encodes triggers, analog channels, motion and CRC.");

        var connected = DsuProtocolCodec.BuildControllerDataPacket(5u, 2, 1u, in motion, in pad, connected: false, battery: 0x0e);
        verify(connected[21] == 0 && connected[22] == 0 && connected[23] == 0 && connected[30] == 0 && connected[31] == 0 &&
            HasValidCrc(connected),
            "DSU disconnected slot clears connection fields and battery but keeps a valid CRC.");

        var threw = false;
        try { DsuProtocolCodec.WriteControllerDataPacket(new byte[99], 1, 1, 1, motion, pad); }
        catch (ArgumentException) { threw = true; }
        verify(threw, "DSU write rejects a buffer shorter than the fixed packet length.");

        var parsedVersion = DsuProtocolCodec.TryParseClientPacket(ClientPacket(7u, DsuProtocolCodec.MsgVersionInfo, ReadOnlySpan<byte>.Empty), out var versionPacket);
        verify(parsedVersion && versionPacket.ClientId == 7u && versionPacket.RequestedSlots.Length == 0,
            "DSU client parser accepts a version-info request.");

        var badCrc = ClientPacket(7u, DsuProtocolCodec.MsgVersionInfo, ReadOnlySpan<byte>.Empty);
        badCrc[^1] ^= 0xFF;
        verify(!DsuProtocolCodec.TryParseClientPacket(badCrc, out _),
            "DSU client parser rejects a packet whose CRC does not match.");

        var infoBody = new byte[] { 2, 0, 0, 0, 4, 9 };
        var parsedInfo = DsuProtocolCodec.TryParseClientPacket(ClientPacket(1u, DsuProtocolCodec.MsgControllerInfo, infoBody), out var infoPacket);
        var badCount = new byte[] { 5, 0, 0, 0, 1, 2, 3, 4, 5 };
        var parsedBadCount = DsuProtocolCodec.TryParseClientPacket(ClientPacket(1u, DsuProtocolCodec.MsgControllerInfo, badCount), out _);
        verify(parsedInfo && infoPacket.RequestedSlots.SequenceEqual(new byte[] { 4, 9 }) && !parsedBadCount,
            "DSU client parser decodes requested slots and caps them at four.");

        var dataBody = new byte[] { 0x0c, 2, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66 };
        var parsedData = DsuProtocolCodec.TryParseClientPacket(ClientPacket(3u, DsuProtocolCodec.MsgControllerData, dataBody), out var dataPacket);
        verify(parsedData && dataPacket.DataRequestFlags == 0x0c && dataPacket.DataRequestSlot == 2 &&
            dataPacket.DataRequestMac == 0x665544332211ul,
            "DSU client parser decodes data request flags, slot and little-endian MAC.");

        var unsupported = ClientPacket(7u, 0x00100009u, ReadOnlySpan<byte>.Empty);
        var wrongVersion = (byte[])ClientPacket(7u, DsuProtocolCodec.MsgVersionInfo, ReadOnlySpan<byte>.Empty).Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(wrongVersion.AsSpan(4, 2), 1002);
        verify(!DsuProtocolCodec.TryParseClientPacket(unsupported, out _) &&
            !DsuProtocolCodec.TryParseClientPacket(wrongVersion, out _) &&
            !DsuProtocolCodec.TryParseClientPacket(new byte[19], out _),
            "DSU client parser rejects unknown message types, newer versions and short packets.");
    }

    private static void IniChecks(Action<bool, string> verify)
    {
        var document = IniDocument.Parse(string.Join("\r\n", new[]
        {
            "[Screen]",
            "; comment",
            "Dx12Upscaler=fsr3 ; trailing",
            "Hash=0x1234;keep",
            "name = value",
            "",
            "[Other]",
            "X=2",
        }));
        verify(document.Get("screen", "DX12UPSCALER") == "fsr3" &&
            document.Get("Screen", "hash") == "0x1234;keep" &&
            document.Get("Screen", "name") == "value" &&
            document.Get("Screen", "X") is null && document.Get("Missing", "name") is null,
            "INI get is case-insensitive per section and key, trims values and strips only spaced inline comments.");

        document.Set("Screen", "Dx12Upscaler", "xess");
        verify(document.Get("Screen", "Dx12Upscaler") == "xess" &&
            document.Get("Screen", "Hash") == "0x1234;keep",
            "INI set replaces an existing key in place and leaves neighbours untouched.");

        var template = IniDocument.Parse("[S]\n;AutoKey=old\nExisting=1\n\n[Other]\nX=2\n");
        template.Set("S", "AutoKey", "new");
        template.Set("S", "Added", "3");
        var lines = template.ToIniString().Split("\r\n");
        verify(lines[0] == "[S]" && lines[1] == "AutoKey=new" && lines[2] == "Existing=1" &&
            lines[3] == "Added=3" && lines[4] == "" && lines[5] == "[Other]" && lines[6] == "X=2" &&
            lines[^1] == "",
            "INI set uncomments template keys, inserts before trailing blank lines and writes CRLF output.");

        template.Set("Brand", "K", "V");
        verify(template.Get("Brand", "K") == "V" &&
            template.ToIniString().Contains("X=2\r\n\r\n[Brand]\r\nK=V\r\n"),
            "INI set appends a missing section separated by a blank line.");

        var empty = new IniDocument();
        empty.Set("One", "Key", "Value");
        verify(empty.ToIniString() == "[One]\r\nKey=Value\r\n" && empty.Get("one", "key") == "Value",
            "INI set on an empty document starts directly with the new section.");
    }

    private static void VdfChecks(Action<bool, string> verify)
    {
        var vdf = VdfParser.Parse(string.Join("\n", new[]
        {
            "// leading comment",
            "\"AppState\"",
            "{",
            "  \"name\" \"My \\\"Game\\\"\"",
            "  \"path\" \"C:\\\\Games\\\\X\"",
            "  \"tab\" \"A\\tB\"",
            "  \"odd\" \"x\\qy\"",
            "  nested { \"k\" \"v\" }",
            "}",
        }));
        var app = vdf.Get("appstate");
        verify(app is not null && app.GetString("name") == "My \"Game\"" &&
            app.GetString("path") == "C:\\Games\\X" && app.GetString("tab") == "A\tB" &&
            app.GetString("odd") == "xqy" && app.Get("nested")?.GetString("k") == "v",
            "VDF parser handles quoted escapes, backslashes, comments, bare tokens and nested blocks.");

        var merged = VdfParser.Parse("\"a\" { \"x\" \"1\" } \"a\" { \"y\" \"2\" }");
        var group = merged.Get("a");
        verify(group is not null && group.GetString("x") == "1" && group.GetString("y") == "2",
            "VDF parser merges repeated blocks under one key instead of dropping earlier children.");
    }
}
