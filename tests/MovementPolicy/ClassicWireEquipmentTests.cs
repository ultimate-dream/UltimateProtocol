using System;
using Uohd.Movement;
using Xunit;
using static ClassicWireTests;

public class ClassicWireEquipmentTests
{
    private static readonly ClassicFraming NewExt = new ClassicFraming(true, true, true, true, false);
    private static readonly ClassicFraming OldExt = new ClassicFraming(true, true, true, false, false);
    private static readonly ClassicFraming OldClassic = new ClassicFraming(false, true, false, false, false);

    private static readonly MobileIncomingFields Header =
        new MobileIncomingFields(0x00000ABC, 0x0190, 1000, 2000, -3, 0x84, 0x83EA, 0x10, 1, -11, 10, 9);

    // Header, rows and terminator written back to back at offset 2, then finalized.
    private static byte[] Build(ClassicFraming framing, out int length, params EquipmentFields[] rows)
    {
        var buffer = Filled(2 + 22 + rows.Length * 9 + 4 + 3);
        int at = 2;
        Assert.True(ClassicWire.TryWriteMobileIncomingHeader(buffer, at, buffer.Length - at, framing, Header, out int w));
        Assert.Equal(0, buffer[at + 1]);
        Assert.Equal(0, buffer[at + 2]);
        at += w;
        foreach (var row in rows)
        {
            Assert.True(ClassicWire.TryWriteEquipment(buffer, at, buffer.Length - at, framing, row, out w));
            at += w;
        }

        Assert.True(ClassicWire.TryWriteMobileIncomingTerminator(buffer, at, buffer.Length - at, out w));
        at += w;
        length = at - 2;
        Assert.True(ClassicWire.FinalizeMobileIncoming(buffer, 2, length, framing, out w));
        Assert.Equal(length, w);
        var packet = new byte[length];
        Buffer.BlockCopy(buffer, 2, packet, 0, length);
        Assert.Equal(0xCC, buffer[2 + length]);
        return packet;
    }

    [Fact]
    public void NewFormatRowsAlwaysCarryAHueAndTheFullGraphic()
    {
        byte[] packet = Build(NewExt, out int length,
            new EquipmentFields(0x40000010, 0x8204, 2, 0x0455),
            new EquipmentFields(0x40000011, 0x1515, 5, 0));
        byte[] golden = Hex("78 00 2C 00 00 0A BC 01 90 03 E8 07 D0 FD 84 83 EA 10 01 F5 0A 09 " +
                            "40 00 00 10 82 04 02 04 55 " +
                            "40 00 00 11 15 15 05 00 00 " +
                            "00 00 00 00");
        Assert.Equal(golden, packet);
        Assert.Equal(44, length);

        byte[] embedded = Embed(packet);
        Assert.True(ClassicWire.TryValidateMobileIncoming(embedded, 5, 44, NewExt, out int count));
        Assert.Equal(2, count);
        Assert.True(ClassicWire.TryReadMobileIncoming(embedded, 5, 44, NewExt, out var header, out count));
        Assert.Equal(0x00000ABCu, header.Serial);
        Assert.Equal(-3, header.Z);
        Assert.Equal(1, header.Notoriety);
        Assert.Equal(-11, header.SubX);
        Assert.Equal(10, header.SubY);
        Assert.Equal(9, header.Facing);

        int at = 5 + ClassicWire.MobileIncomingEquipmentStart(NewExt);
        Assert.True(ClassicWire.TryReadEquipment(embedded, at, 5 + 44 - at, NewExt, out var row, out int used));
        Assert.Equal(0x8204, row.Graphic);
        Assert.Equal(0x0455, row.Hue);
        Assert.Equal(2, row.Layer);
        at += used;
        Assert.True(ClassicWire.TryReadEquipment(embedded, at, 5 + 44 - at, NewExt, out row, out used));
        Assert.Equal(0x40000011u, row.Serial);
        Assert.Equal(0, row.Hue);
        at += used;
        Assert.True(ClassicWire.TryReadEquipment(embedded, at, 5 + 44 - at, NewExt, out row, out used));
        Assert.True(row.IsTerminator);
        Assert.Equal(4, used);
    }

    [Fact]
    public void LegacyRowsFlagAHueWithTheGraphicHighBit()
    {
        byte[] packet = Build(OldClassic, out int length,
            new EquipmentFields(0x40000010, 0x1F03, 0x16, 0x0021),
            new EquipmentFields(0x40000011, 0x203B, 0x0B, 0));
        byte[] golden = Hex("78 00 27 00 00 0A BC 01 90 03 E8 07 D0 FD 84 83 EA 10 01 " +
                            "40 00 00 10 9F 03 16 00 21 " +
                            "40 00 00 11 20 3B 0B " +
                            "00 00 00 00");
        Assert.Equal(golden, packet);
        Assert.Equal(23 + 9 + 7, length);
        Assert.True(ClassicWire.TryReadMobileIncoming(packet, 0, length, OldClassic, out var header, out int count));
        Assert.Equal(2, count);
        Assert.Equal(0, header.SubX);
        Assert.Equal(FineDirection.None, header.Facing);
        Assert.True(ClassicWire.TryReadEquipment(packet, 19, length - 19, OldClassic, out var row, out int used));
        Assert.Equal(9, used);
        Assert.Equal(0x1F03, row.Graphic);
        Assert.Equal(0x0021, row.Hue);
        Assert.True(ClassicWire.TryReadEquipment(packet, 28, length - 28, OldClassic, out row, out used));
        Assert.Equal(7, used);
        Assert.Equal(0x203B, row.Graphic);
        Assert.Equal(0, row.Hue);
        // The same bytes do not parse as new-format rows.
        Assert.False(ClassicWire.TryValidateMobileIncoming(packet, 0, length, new ClassicFraming(false, true, false, true, false), out count));
    }

    [Fact]
    public void LegacyRowsCannotCarryHighGraphics()
    {
        var row = new EquipmentFields(0x40000010, 0x8204, 2, 0);
        Assert.Equal(0, ClassicWire.EquipmentRowLength(OldExt, row));
        Assert.Equal(9, ClassicWire.EquipmentRowLength(NewExt, row));
        var buffer = Filled(16);
        Assert.False(ClassicWire.TryWriteEquipment(buffer, 0, 16, OldExt, row, out int w));
        Assert.Equal(0, w);
        Assert.All(buffer, b => Assert.Equal(0xCC, b));
        Assert.False(ClassicWire.TryWriteEquipment(buffer, 0, 16, NewExt, new EquipmentFields(0, 0x1515, 2, 0), out w));
        Assert.False(ClassicWire.TryWriteEquipment(buffer, 0, 8, NewExt, new EquipmentFields(1, 0x1515, 2, 0), out w));
        Assert.All(buffer, b => Assert.Equal(0xCC, b));
    }

    [Fact]
    public void RepeatedLayersAreKeptAsSent()
    {
        byte[] packet = Build(OldExt, out int length,
            new EquipmentFields(0x40000010, 0x1F03, 0x16, 0),
            new EquipmentFields(0x40000012, 0x1F04, 0x16, 0x0002),
            new EquipmentFields(0x40000013, 0x1F05, 0x16, 0));
        Assert.True(ClassicWire.TryValidateMobileIncoming(packet, 0, length, OldExt, out int count));
        Assert.Equal(3, count);
    }

    [Fact]
    public void AnEmptyListIsTheMinimumLength()
    {
        byte[] packet = Build(NewExt, out int length);
        Assert.Equal(ClassicWire.MobileIncomingMinLength(NewExt), length);
        Assert.True(ClassicWire.TryValidateMobileIncoming(packet, 0, length, NewExt, out int count));
        Assert.Equal(0, count);
        packet = Build(OldClassic, out length);
        Assert.Equal(23, length);
    }

    [Fact]
    public void ValidationNeedsTheTerminatorExactlyAtTheEnd()
    {
        byte[] packet = Build(NewExt, out int length, new EquipmentFields(0x40000010, 0x1515, 5, 0));

        // Declared length disagrees.
        Assert.False(ClassicWire.TryValidateMobileIncoming(packet, 0, length - 1, NewExt, out int count));
        byte[] trailing = Embed(packet, 0, 2);
        trailing[2] = (byte)(length + 2);
        Assert.False(ClassicWire.TryValidateMobileIncoming(trailing, 0, length + 2, NewExt, out count));

        // No terminator: the last four bytes are a truncated row.
        byte[] unterminated = (byte[])packet.Clone();
        unterminated[length - 1] = 1;
        Assert.False(ClassicWire.TryValidateMobileIncoming(unterminated, 0, length, NewExt, out count));

        // Wrong identifier, truncated header, wrong tail framing.
        byte[] wrongId = (byte[])packet.Clone();
        wrongId[0] = 0x77;
        Assert.False(ClassicWire.TryValidateMobileIncoming(wrongId, 0, length, NewExt, out count));
        Assert.False(ClassicWire.TryValidateMobileIncoming(packet, 0, 2, NewExt, out count));
        Assert.False(ClassicWire.TryValidateMobileIncoming(packet, 0, length, new ClassicFraming(false, true, true, true, false), out count));
        Assert.False(ClassicWire.TryReadMobileIncoming(packet, 0, length - 1, NewExt, out var header, out count));
        Assert.Equal(0u, header.Serial);
        Assert.Equal(0, count);
        Assert.False(ClassicWire.TryValidateMobileIncoming(null, 0, length, NewExt, out count));
        Assert.False(ClassicWire.TryValidateMobileIncoming(packet, 1, int.MaxValue, NewExt, out count));
    }

    [Fact]
    public void FinalizeValidatesEverythingBeforeWritingTheLength()
    {
        byte[] packet = Build(NewExt, out int length, new EquipmentFields(0x40000010, 0x1515, 5, 0));
        packet[1] = 0xEE;
        packet[2] = 0xEE;
        byte[] unterminated = (byte[])packet.Clone();
        unterminated[length - 2] = 7;
        Assert.False(ClassicWire.FinalizeMobileIncoming(unterminated, 0, length, NewExt, out int w));
        Assert.Equal(0, w);
        Assert.Equal(0xEE, unterminated[1]);
        Assert.Equal(0xEE, unterminated[2]);
        Assert.False(ClassicWire.FinalizeMobileIncoming(packet, 0, length - 1, NewExt, out w));
        Assert.Equal(0xEE, packet[1]);
        Assert.True(ClassicWire.FinalizeMobileIncoming(packet, 0, length, NewExt, out w));
        Assert.Equal(0, packet[1]);
        Assert.Equal(length, packet[2]);
    }

    [Fact]
    public void FinalizeRefusesPacketsLongerThanTheLengthField()
    {
        const int rows = 7279; // 22 + 9 * rows + 4 = 65,537 bytes
        var buffer = new byte[22 + rows * 9 + 4];
        Assert.True(ClassicWire.TryWriteMobileIncomingHeader(buffer, 0, buffer.Length, NewExt, Header, out int at));
        for (int i = 0; i < rows; i++)
        {
            Assert.True(ClassicWire.TryWriteEquipment(buffer, at, buffer.Length - at, NewExt,
                new EquipmentFields((uint)(0x40000000 + i + 1), 0x1515, 5, 0), out int w));
            at += w;
        }

        Assert.True(ClassicWire.TryWriteMobileIncomingTerminator(buffer, at, buffer.Length - at, out int t));
        Assert.Equal(buffer.Length, at + t);
        Assert.False(ClassicWire.FinalizeMobileIncoming(buffer, 0, buffer.Length, NewExt, out int written));
        Assert.Equal(0, written);
        Assert.Equal(0, buffer[1]);
        Assert.Equal(0, buffer[2]);
        // One row fewer fits.
        int shorter = buffer.Length - 9;
        Assert.True(ClassicWire.TryWriteMobileIncomingTerminator(buffer, shorter - 4, 4, out t));
        Assert.True(ClassicWire.FinalizeMobileIncoming(buffer, 0, shorter, NewExt, out written));
        Assert.Equal(0xFF, buffer[1]);
        Assert.Equal(0xF8, buffer[2]);
    }

    [Fact]
    public void HeaderAndTerminatorWritesRefuseWithoutTouching()
    {
        var buffer = Filled(30);
        Assert.False(ClassicWire.TryWriteMobileIncomingHeader(buffer, 10, 21, NewExt, Header, out int w));
        Assert.False(ClassicWire.TryWriteMobileIncomingHeader(buffer, 10, 22, NewExt, Header, out w));
        Assert.False(ClassicWire.TryWriteMobileIncomingTerminator(buffer, 27, 3, out w));
        Assert.False(ClassicWire.TryWriteMobileIncomingTerminator(buffer, 28, 4, out w));
        Assert.Equal(0, w);
        Assert.All(buffer, b => Assert.Equal(0xCC, b));
        Assert.True(ClassicWire.TryWriteMobileIncomingHeader(buffer, 0, 19, OldClassic, Header, out w));
        Assert.Equal(19, w);
        Assert.Equal(0xCC, buffer[19]);
    }
}
