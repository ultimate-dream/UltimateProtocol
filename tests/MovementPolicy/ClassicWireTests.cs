using System;
using System.Globalization;
using Uohd.Movement;
using Xunit;

public class ClassicWireTests
{
    internal static readonly ClassicFraming Classic = new ClassicFraming(false, true, true, true, false);
    internal static readonly ClassicFraming Ext = new ClassicFraming(true, true, true, true, false);

    internal static byte[] Hex(string text)
    {
        string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var result = new byte[parts.Length];
        for (int i = 0; i < parts.Length; i++) result[i] = byte.Parse(parts[i], NumberStyles.HexNumber);
        return result;
    }

    // The packet placed at offset 5 of a larger buffer with junk on both sides.
    internal static byte[] Embed(byte[] packet, int offset = 5, int padding = 7)
    {
        var buffer = new byte[offset + packet.Length + padding];
        for (int i = 0; i < buffer.Length; i++) buffer[i] = 0xA5;
        Buffer.BlockCopy(packet, 0, buffer, offset, packet.Length);
        return buffer;
    }

    internal static byte[] Filled(int length, byte value = 0xCC)
    {
        var b = new byte[length];
        for (int i = 0; i < length; i++) b[i] = value;
        return b;
    }

    // Writes at offset 3 of a sentinel-filled buffer and returns the written slice, checking the rest is untouched.
    private delegate bool Writer(byte[] data, int offset, int length, out int written);

    private static byte[] WriteAt(Writer write, int capacity)
    {
        var buffer = Filled(capacity + 6);
        Assert.True(write(buffer, 3, capacity, out int written));
        for (int i = 0; i < 3; i++) Assert.Equal(0xCC, buffer[i]);
        for (int i = 3 + written; i < buffer.Length; i++) Assert.Equal(0xCC, buffer[i]);
        var slice = new byte[written];
        Buffer.BlockCopy(buffer, 3, slice, 0, written);
        return slice;
    }

    private static void RefusesWithoutTouching(Writer write, int frame)
    {
        var buffer = Filled(frame + 4);
        Assert.False(write(buffer, 2, frame - 1, out int written));
        Assert.Equal(0, written);
        Assert.All(buffer, b => Assert.Equal(0xCC, b));
        Assert.False(write(null, 0, frame, out written));
        Assert.False(write(buffer, -1, frame, out written));
        Assert.False(write(buffer, 5, frame, out written)); // runs past the end
        Assert.False(write(buffer, 1, int.MaxValue, out written));
        Assert.Equal(0, written);
        Assert.All(buffer, b => Assert.Equal(0xCC, b));
    }

    [Theory]
    [InlineData(0x02, PacketDirection.ClientToServer, false, false, false, false, 7)]
    [InlineData(0x02, PacketDirection.ClientToServer, true, false, false, false, 9)]
    [InlineData(0x08, PacketDirection.ClientToServer, false, false, false, false, 14)]
    [InlineData(0x08, PacketDirection.ClientToServer, true, false, false, false, 14)]
    [InlineData(0x08, PacketDirection.ClientToServer, false, true, false, false, 15)]
    [InlineData(0x08, PacketDirection.ClientToServer, true, true, false, false, 17)]
    [InlineData(0x22, PacketDirection.ClientToServer, false, false, false, false, 3)]
    [InlineData(0x22, PacketDirection.ClientToServer, true, true, true, false, 3)]
    [InlineData(0x22, PacketDirection.ServerToClient, false, false, false, false, 3)]
    [InlineData(0x22, PacketDirection.ServerToClient, true, false, false, false, 5)]
    [InlineData(0x20, PacketDirection.ServerToClient, false, false, false, false, 19)]
    [InlineData(0x20, PacketDirection.ServerToClient, true, false, false, false, 22)]
    [InlineData(0x21, PacketDirection.ServerToClient, false, false, false, false, 8)]
    [InlineData(0x21, PacketDirection.ServerToClient, true, false, false, false, 11)]
    [InlineData(0x77, PacketDirection.ServerToClient, false, false, false, false, 17)]
    [InlineData(0x77, PacketDirection.ServerToClient, true, false, false, false, 20)]
    [InlineData(0x78, PacketDirection.ServerToClient, true, false, false, false, -1)]
    [InlineData(0xF3, PacketDirection.ServerToClient, false, false, false, false, 24)]
    [InlineData(0xF3, PacketDirection.ServerToClient, true, false, false, false, 24)]  // SA has no UOHD tail
    [InlineData(0xF3, PacketDirection.ServerToClient, true, false, false, true, 24)]
    [InlineData(0xF3, PacketDirection.ServerToClient, false, false, true, false, 26)]
    [InlineData(0xF3, PacketDirection.ServerToClient, true, false, true, false, 31)]
    [InlineData(0xF3, PacketDirection.ServerToClient, true, false, true, true, 26)]   // inside 0xF7
    [InlineData(0x20, PacketDirection.ClientToServer, true, false, false, false, 0)]
    [InlineData(0x02, PacketDirection.ServerToClient, true, false, false, false, 0)]
    [InlineData(0xF3, PacketDirection.ClientToServer, true, false, true, false, 0)]
    [InlineData(0x1A, PacketDirection.ServerToClient, true, false, true, false, 0)]
    public void PacketLengthsFollowTheSelectedFraming(int id, PacketDirection direction, bool extended, bool grid,
        bool highSeas, bool bundled, int expected)
    {
        var framing = new ClassicFraming(extended, grid, highSeas, true, bundled);
        Assert.Equal(expected, ClassicWire.PacketLength((byte)id, direction, framing));
    }

    [Fact]
    public void MobileIncomingBoundsDependOnTheTail()
    {
        Assert.Equal(19, ClassicWire.MobileIncomingEquipmentStart(Classic));
        Assert.Equal(22, ClassicWire.MobileIncomingEquipmentStart(Ext));
        Assert.Equal(23, ClassicWire.MobileIncomingMinLength(Classic));
        Assert.Equal(26, ClassicWire.MobileIncomingMinLength(Ext));
    }

    // ------------------------------------------------------------------ 0x02

    [Fact]
    public void MoveRequestCarriesDistanceAndFacingAtSevenAndEight()
    {
        var fields = new MoveRequestFields(0x83, 7, 0xDEADBEEF, 6, 7);
        byte[] golden = Hex("02 83 07 DE AD BE EF 06 07");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMoveRequest(d, o, l, Ext, fields, out w), 9));
        Assert.True(ClassicWire.TryReadMoveRequest(Embed(golden), 5, 9, Ext, out var read));
        Assert.Equal(0x83, read.Direction);
        Assert.Equal(7, read.Sequence);
        Assert.Equal(0xDEADBEEFu, read.FastWalkKey);
        Assert.Equal(6, read.Distance);
        Assert.Equal(7, read.Facing);
    }

    [Fact]
    public void ClassicMoveRequestIsAWholeTileInTheLegacyHeading()
    {
        var fields = new MoveRequestFields(0x83, 7, 0x01020304, 6, 7);
        byte[] golden = Hex("02 83 07 01 02 03 04");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMoveRequest(d, o, l, Classic, fields, out w), 9));
        Assert.True(ClassicWire.TryReadMoveRequest(golden, 0, 7, Classic, out var read));
        Assert.Equal(22, read.Distance);
        Assert.Equal(6, read.Facing);
        Assert.False(ClassicWire.TryReadMoveRequest(golden, 0, 7, Ext, out read));
        Assert.Equal(default(MoveRequestFields).FastWalkKey, read.FastWalkKey);
    }

    [Fact]
    public void MoveRequestWritesRefuseWithoutTouching()
    {
        var fields = new MoveRequestFields(1, 2, 3, 4, 5);
        RefusesWithoutTouching((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMoveRequest(d, o, l, Ext, fields, out w), 9);
    }

    // ------------------------------------------------------------------ 0x08

    [Fact]
    public void PreGridDropHasItsDestinationAtTen()
    {
        var fields = new DropRequestFields(0x40000001, 0x0102, 0x0304, -5, 9, 0xFFFFFFFF, 3, 4);
        byte[] golden = Hex("08 40 00 00 01 01 02 03 04 FB FF FF FF FF");
        var preGrid = new ClassicFraming(true, false, true, true, false);
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteDropRequest(d, o, l, preGrid, fields, out w), 17));
        Assert.True(ClassicWire.TryReadDropRequest(Embed(golden), 5, 14, preGrid, out var read));
        Assert.Equal(0xFFFFFFFFu, read.Destination);
        Assert.Equal(0, read.Grid);
        Assert.Equal(-5, read.Z);
        Assert.Equal(0, read.SubX);
        Assert.Equal(0, read.SubY);
    }

    [Fact]
    public void GridDropAppendsSignedSubPositionsAfterTheDestination()
    {
        var fields = new DropRequestFields(0x40000001, 0x0102, 0x0304, -5, 3, 0x40000099, -11, 10);
        Assert.Equal(Hex("08 40 00 00 01 01 02 03 04 FB 03 40 00 00 99"),
            WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteDropRequest(d, o, l, Classic, fields, out w), 17));
        byte[] golden = Hex("08 40 00 00 01 01 02 03 04 FB 03 40 00 00 99 F5 0A");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteDropRequest(d, o, l, Ext, fields, out w), 17));
        Assert.True(ClassicWire.TryReadDropRequest(Embed(golden, 1), 1, 17, Ext, out var read));
        Assert.Equal(0x40000001u, read.Serial);
        Assert.Equal(0x0102, read.X);
        Assert.Equal(0x0304, read.Y);
        Assert.Equal(3, read.Grid);
        Assert.Equal(0x40000099u, read.Destination);
        Assert.Equal(-11, read.SubX);
        Assert.Equal(10, read.SubY);
        Assert.False(ClassicWire.TryReadDropRequest(golden, 0, 15, Ext, out read));
    }

    // ------------------------------------------------------------------ 0x22 asymmetry

    [Fact]
    public void ResyncRequestStaysThreeBytesWhileTheAcknowledgeGrows()
    {
        Assert.Equal(Hex("22 00 00"), WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteResyncRequest(d, o, l, out w), 5));
        Assert.True(ClassicWire.TryReadResyncRequest(Embed(Hex("22 00 00")), 5, 3));
        Assert.False(ClassicWire.TryReadResyncRequest(Hex("22 00 00 00 00"), 0, 5));
        Assert.False(ClassicWire.TryReadResyncRequest(Hex("21 00 00"), 0, 3));

        var ack = new MoveAckFields(5, 1, -11, 10);
        byte[] golden = Hex("22 05 01 F5 0A");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMoveAck(d, o, l, Ext, ack, out w), 5));
        Assert.Equal(Hex("22 05 01"), WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMoveAck(d, o, l, Classic, ack, out w), 5));
        Assert.True(ClassicWire.TryReadMoveAck(Embed(golden), 5, 5, Ext, out var read));
        Assert.Equal(5, read.Sequence);
        Assert.Equal(1, read.Notoriety);
        Assert.Equal(-11, read.SubX);
        Assert.Equal(10, read.SubY);
        Assert.True(ClassicWire.TryReadMoveAck(Hex("22 05 01"), 0, 3, Classic, out read));
        Assert.Equal(0, read.SubX);
        Assert.False(ClassicWire.TryReadMoveAck(Hex("22 05 01"), 0, 3, Ext, out read));
    }

    // ------------------------------------------------------------------ 0x20

    [Fact]
    public void PlayerUpdateTailFollowsZAndKeepsSignedLimits()
    {
        var fields = new PlayerUpdateFields(0x00000ABC, 0x0190, 0, 0x83EA, 0x10, 1000, 2000, 0x1234, 0x04, -128, -128, 127, 15);
        byte[] golden = Hex("20 00 00 0A BC 01 90 00 83 EA 10 03 E8 07 D0 12 34 04 80 80 7F 0F");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWritePlayerUpdate(d, o, l, Ext, fields, out w), 22));
        Assert.True(ClassicWire.TryReadPlayerUpdate(Embed(golden), 5, 22, Ext, out var read));
        Assert.Equal(0x00000ABCu, read.Serial);
        Assert.Equal(0x0190, read.Body);
        Assert.Equal(0x83EA, read.Hue);
        Assert.Equal(0x10, read.Flags);
        Assert.Equal(1000, read.X);
        Assert.Equal(2000, read.Y);
        Assert.Equal(0x1234, read.ServerId);
        Assert.Equal(4, read.Direction);
        Assert.Equal(-128, read.Z);
        Assert.Equal(-128, read.SubX);
        Assert.Equal(127, read.SubY);
        Assert.Equal(15, read.Facing);

        byte[] classic = Hex("20 00 00 0A BC 01 90 00 83 EA 10 03 E8 07 D0 12 34 04 80");
        Assert.Equal(classic, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWritePlayerUpdate(d, o, l, Classic, fields, out w), 22));
        Assert.True(ClassicWire.TryReadPlayerUpdate(classic, 0, 19, Classic, out read));
        Assert.Equal(0, read.SubX);
        Assert.Equal(0, read.SubY);
        Assert.Equal(FineDirection.None, read.Facing);
        RefusesWithoutTouching((byte[] d, int o, int l, out int w) => ClassicWire.TryWritePlayerUpdate(d, o, l, Ext, fields, out w), 22);
    }

    // ------------------------------------------------------------------ 0x21

    [Fact]
    public void MoveRejectTailFollowsZ()
    {
        var fields = new MoveRejectFields(9, 1000, 2000, 2, 10, -11, 10, 5);
        byte[] golden = Hex("21 09 03 E8 07 D0 02 0A F5 0A 05");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMoveReject(d, o, l, Ext, fields, out w), 11));
        Assert.True(ClassicWire.TryReadMoveReject(Embed(golden), 5, 11, Ext, out var read));
        Assert.Equal(9, read.Sequence);
        Assert.Equal(1000, read.X);
        Assert.Equal(2000, read.Y);
        Assert.Equal(2, read.Direction);
        Assert.Equal(10, read.Z);
        Assert.Equal(-11, read.SubX);
        Assert.Equal(10, read.SubY);
        Assert.Equal(5, read.Facing);
        Assert.Equal(Hex("21 09 03 E8 07 D0 02 0A"),
            WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMoveReject(d, o, l, Classic, fields, out w), 11));
        RefusesWithoutTouching((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMoveReject(d, o, l, Ext, fields, out w), 11);
    }

    // ------------------------------------------------------------------ 0x77

    [Fact]
    public void MobileMovingTailFollowsNotoriety()
    {
        var fields = new MobileMovingFields(0x1234, 0x0191, 0x0100, 0x0200, 5, 0x86, 0x0021, 0x40, 3, -1, 1, 12);
        byte[] golden = Hex("77 00 00 12 34 01 91 01 00 02 00 05 86 00 21 40 03 FF 01 0C");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteMobileMoving(d, o, l, Ext, fields, out w), 20));
        Assert.True(ClassicWire.TryReadMobileMoving(Embed(golden), 5, 20, Ext, out var read));
        Assert.Equal(0x1234u, read.Serial);
        Assert.Equal(0x0191, read.Body);
        Assert.Equal(0x0100, read.X);
        Assert.Equal(0x0200, read.Y);
        Assert.Equal(5, read.Z);
        Assert.Equal(0x86, read.Direction);
        Assert.Equal(0x0021, read.Hue);
        Assert.Equal(0x40, read.Flags);
        Assert.Equal(3, read.Notoriety);
        Assert.Equal(-1, read.SubX);
        Assert.Equal(1, read.SubY);
        Assert.Equal(12, read.Facing);
        Assert.True(ClassicWire.TryReadMobileMoving(Hex("77 00 00 12 34 01 91 01 00 02 00 05 86 00 21 40 03"), 0, 17, Classic, out read));
        Assert.Equal(FineDirection.None, read.Facing);
    }

    // ------------------------------------------------------------------ 0xF3

    private static readonly WorldObjectFields Lantern =
        new WorldObjectFields(0, 0x40000002, 0x0A15, 0, 5, 5, 1500, 1700, -3, 0x1D, 0x0455, 0x20, 0x0000, -5, 6, 4, 10);

    [Fact]
    public void StygianAbyssWorldObjectIsTwentyFourBytesAndDefaultsTheTail()
    {
        byte[] golden = Hex("F3 00 01 00 40 00 00 02 0A 15 00 00 05 00 05 05 DC 06 A4 FD 1D 04 55 20");
        var sa = new ClassicFraming(true, true, false, true, false);
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteWorldObject(d, o, l, sa, Lantern, out w), 31));
        Assert.True(ClassicWire.TryReadWorldObject(Embed(golden), 5, 24, sa, out var read));
        Assert.Equal(0x40000002u, read.Serial);
        Assert.Equal(0x0A15, read.Graphic);
        Assert.Equal(1500, read.X);
        Assert.Equal(1700, read.Y);
        Assert.Equal(-3, read.Z);
        Assert.Equal(0x1D, read.Direction);
        Assert.Equal(0x0455, read.Hue);
        Assert.Equal(0x20, read.Flags);
        Assert.Equal(0, read.HighSeasWord);
        Assert.Equal(0, read.SubX);
        Assert.Equal(0, read.SubY);
        Assert.Equal(0, read.ModelId);
        Assert.Equal(FineDirection.None, read.Facing);
        // A 24-byte packet is never read as High Seas: offset 24 is past its end.
        Assert.False(ClassicWire.TryReadWorldObject(golden, 0, 24, Ext, out read));
    }

    [Fact]
    public void StandaloneHighSeasWorldObjectCarriesTheTail()
    {
        byte[] golden = Hex("F3 00 01 00 40 00 00 02 0A 15 00 00 05 00 05 05 DC 06 A4 FD 1D 04 55 20 00 00 FB 06 00 04 0A");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteWorldObject(d, o, l, Ext, Lantern, out w), 31));
        Assert.True(ClassicWire.TryReadWorldObject(Embed(golden), 5, 31, Ext, out var read));
        Assert.Equal(-5, read.SubX);
        Assert.Equal(6, read.SubY);
        Assert.Equal(4, read.ModelId);
        Assert.Equal(10, read.Facing);
        Assert.Equal(0x0455, read.Hue);
    }

    [Fact]
    public void BundledHighSeasWorldObjectKeepsTheStandardSize()
    {
        var bundled = Ext.WithBundled(true);
        byte[] golden = Hex("F3 00 01 00 40 00 00 02 0A 15 00 00 05 00 05 05 DC 06 A4 FD 1D 04 55 20 00 00");
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteWorldObject(d, o, l, bundled, Lantern, out w), 31));
        Assert.Equal(golden, WriteAt((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteWorldObject(d, o, l, Classic, Lantern, out w), 31));
        Assert.True(ClassicWire.TryReadWorldObject(Embed(golden), 5, 26, bundled, out var read));
        Assert.Equal(0, read.ModelId);
        Assert.Equal(FineDirection.None, read.Facing);
        Assert.False(ClassicWire.TryReadWorldObject(golden, 0, 26, Ext, out read));
        RefusesWithoutTouching((byte[] d, int o, int l, out int w) => ClassicWire.TryWriteWorldObject(d, o, l, Ext, Lantern, out w), 31);
    }

    // ------------------------------------------------------------------ decoder failures

    [Fact]
    public void FixedDecodersRequireTheExactFrameAndIdentifier()
    {
        byte[] golden = Hex("77 00 00 12 34 01 91 01 00 02 00 05 86 00 21 40 03 FF 01 0C");
        byte[] longer = Embed(golden, 0, 1);
        Assert.False(ClassicWire.TryReadMobileMoving(golden, 0, 19, Ext, out var read));
        Assert.Equal(0u, read.Serial);
        Assert.False(ClassicWire.TryReadMobileMoving(longer, 0, 21, Ext, out read));
        Assert.False(ClassicWire.TryReadMobileMoving(golden, 1, 20, Ext, out read));
        Assert.False(ClassicWire.TryReadMobileMoving(null, 0, 20, Ext, out read));
        Assert.False(ClassicWire.TryReadMobileMoving(golden, -1, 20, Ext, out read));
        Assert.False(ClassicWire.TryReadMobileMoving(golden, 1, int.MaxValue, Ext, out read));
        Assert.False(ClassicWire.TryReadMobileMoving(golden, int.MaxValue, 20, Ext, out read));
        byte[] corrupt = (byte[])golden.Clone();
        corrupt[0] = 0x78;
        Assert.False(ClassicWire.TryReadMobileMoving(corrupt, 0, 20, Ext, out read));
        Assert.Equal(0, read.Facing);
        Assert.False(ClassicWire.TryReadPlayerUpdate(golden, 0, 20, Ext, out var update));
        Assert.Equal(0u, update.Serial);
    }
}
