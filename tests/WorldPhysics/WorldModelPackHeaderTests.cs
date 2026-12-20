using System;
using System.IO;
using System.Text;
using Uohd.WorldModels;
using Xunit;

public class WorldModelPackHeaderTests
{
    // A one-graphic pack in the layout of ClassicUO's WorldModelPackTests, after `prefix` junk bytes.
    private static MemoryStream Pack(int prefix = 0, uint graphics = 1, uint vertices = 1, uint indices = 1,
        uint pages = 1, uint boundaries = 1, uint version = 1, string magic = "UOWM", ushort index = 0)
    {
        var s = new MemoryStream();
        using (var w = new BinaryWriter(s, Encoding.UTF8, true))
        {
            w.Write(new byte[prefix]);
            w.Write(Encoding.ASCII.GetBytes(magic)); w.Write(version);
            w.Write(graphics); w.Write(vertices); w.Write(indices); w.Write(pages); w.Write(boundaries); w.Write(0xABCDu);
            for (int g = 0; g < graphics; g++)
            {
                w.Write((ushort)(42 + g)); w.Write((ushort)0); w.Write(0u); w.Write(1u); w.Write(0u); w.Write(1u);
                for (int i = 0; i < 6; i++) w.Write((float)i);
                w.Write(2u);
            }
            for (int v = 0; v < vertices; v++)
            {
                for (int i = 0; i < 5; i++) w.Write((float)i);
                w.Write((sbyte)-127); w.Write((sbyte)0); w.Write((sbyte)127); w.Write((byte)3); w.Write((byte)1); w.Write(new byte[7]);
            }
            for (int i = 0; i < indices; i++) w.Write(index);
            for (int b = 0; b < boundaries; b++)
            {
                w.Write((ushort)42); w.Write((byte)0); w.Write((byte)0);
                w.Write(0f); w.Write(22f); w.Write(0f); w.Write(10f); w.Write(0u); w.Write(1u);
            }
        }
        s.Position = prefix;
        return s;
    }

    [Fact]
    public void RecordSizesAreTheVersionOneLayout()
    {
        Assert.Equal(1u, WorldModelPack.Version);
        Assert.Equal(32, WorldModelPack.HeaderSize);
        Assert.Equal(48, WorldModelPack.GraphicRecordSize);
        Assert.Equal(32, WorldModelPack.VertexRecordSize);
        Assert.Equal(2, WorldModelPack.IndexRecordSize);
        Assert.Equal(28, WorldModelPack.BoundaryRecordSize);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void ReadsCountsAtTheCurrentOffsetAndStopsAfterTheHeader(int prefix)
    {
        using var stream = Pack(prefix);
        var header = WorldModelPack.ReadHeader(stream);
        Assert.Equal(prefix, header.Offset);
        Assert.Equal(1u, header.GraphicCount);
        Assert.Equal(1u, header.VertexCount);
        Assert.Equal(1u, header.IndexCount);
        Assert.Equal(1u, header.PageCount);
        Assert.Equal(1u, header.BoundaryCount);
        Assert.Equal(0xABCDu, header.Reserved);
        Assert.Equal(32 + 48 + 32 + 2 + 28, header.Length);
        Assert.Equal(prefix + 32, stream.Position);
        Assert.Equal(stream.Length - prefix, header.Length);
    }

    [Fact]
    public void LoadStillReadsAPackAfterAPrefix()
    {
        using var stream = Pack(9);
        var data = WorldModelData.Load(stream);
        Assert.Single(data.Graphics);
        Assert.Equal((ushort)42, data.Graphics[0].Id);
        Assert.True(data.TryGetGraphic(42, out var g));
        Assert.Equal(1, g.VertexCount);
        Assert.Equal(stream.Length, stream.Position);
    }

    [Fact]
    public void RejectsBadMagicVersionAndLength()
    {
        using (var s = Pack(magic: "UOWX")) Assert.Throws<InvalidDataException>(() => WorldModelPack.ReadHeader(s));
        using (var s = Pack(version: 2)) Assert.Throws<InvalidDataException>(() => WorldModelPack.ReadHeader(s));
        using (var s = Pack()) { s.SetLength(s.Length - 1); Assert.Throws<InvalidDataException>(() => WorldModelPack.ReadHeader(s)); }
        using (var s = Pack()) { s.SetLength(s.Length + 1); Assert.Throws<InvalidDataException>(() => WorldModelPack.ReadHeader(s)); }
        using (var s = Pack()) { s.SetLength(31); Assert.Throws<InvalidDataException>(() => WorldModelPack.ReadHeader(s)); }
        using (var s = Pack()) { s.Position = s.Length; Assert.Throws<InvalidDataException>(() => WorldModelPack.ReadHeader(s)); }
        Assert.Throws<ArgumentNullException>(() => WorldModelPack.ReadHeader(null));
    }

    [Fact]
    public void HugeUnsignedCountsUseWideArithmetic()
    {
        // 0xFFFFFFFF vertices would wrap a 32-bit product; it must simply mismatch the length.
        using var s = new MemoryStream();
        using (var w = new BinaryWriter(s, Encoding.UTF8, true))
        {
            w.Write(Encoding.ASCII.GetBytes("UOWM")); w.Write(1u);
            w.Write(0u); w.Write(0xFFFFFFFFu); w.Write(0xFFFFFFFFu); w.Write(0u); w.Write(0xFFFFFFFFu); w.Write(0u);
        }
        s.Position = 0;
        var ex = Assert.Throws<InvalidDataException>(() => WorldModelPack.ReadHeader(s));
        Assert.Contains("length", ex.Message);
    }

    [Fact]
    public void RequiresASeekableStream()
    {
        using var inner = Pack();
        using var stream = new ForwardOnly(inner);
        Assert.Throws<InvalidDataException>(() => WorldModelPack.ReadHeader(stream));
    }

    [Fact]
    public void GraphicRecordsAreSortedAndInsideThePack()
    {
        var header = new WorldModelPackHeader(0, 2, 10, 30, 2, 0, 0);
        Assert.True(WorldModelPack.IsValidGraphicRecord(header, 0, 0, 0, 1, 0, 10, 0, 30));
        Assert.True(WorldModelPack.IsValidGraphicRecord(header, 1, 41, 42, 0, 4, 6, 3, 27));
        Assert.False(WorldModelPack.IsValidGraphicRecord(header, 1, 42, 42, 0, 0, 1, 0, 1)); // duplicate id
        Assert.False(WorldModelPack.IsValidGraphicRecord(header, 1, 43, 42, 0, 0, 1, 0, 1)); // descending
        Assert.False(WorldModelPack.IsValidGraphicRecord(header, 0, 0, 42, 2, 0, 1, 0, 1));  // missing page
        Assert.False(WorldModelPack.IsValidGraphicRecord(header, 0, 0, 42, 0, 5, 6, 0, 1));  // vertices past the end
        Assert.False(WorldModelPack.IsValidGraphicRecord(header, 0, 0, 42, 0, 0, 1, 1, 30)); // indices past the end
        Assert.False(WorldModelPack.IsValidGraphicRecord(header, 0, 0, 42, 0, 0xFFFFFFFF, 2, 0, 1)); // no 32-bit wrap
    }

    [Fact]
    public void RelativeIndicesStayInsideTheirGraphic()
    {
        var indices = new ushort[] { 9, 0, 1, 2, 3, 4 };
        Assert.True(WorldModelPack.AreValidRelativeIndices(indices, 1, 3, 3));
        Assert.False(WorldModelPack.AreValidRelativeIndices(indices, 1, 4, 3));
        Assert.False(WorldModelPack.AreValidRelativeIndices(indices, 0, 1, 9));
        Assert.True(WorldModelPack.AreValidRelativeIndices(indices, 6, 0, 0));
        Assert.False(WorldModelPack.AreValidRelativeIndices(indices, 4, 3, 99));
        Assert.False(WorldModelPack.AreValidRelativeIndices(indices, 0xFFFFFFFF, 2, 99));
        Assert.False(WorldModelPack.AreValidRelativeIndices(null, 0, 0, 0));

        using var stream = Pack(index: 1);
        Assert.Throws<InvalidDataException>(() => WorldModelData.Load(stream));
    }

    [Fact]
    public void BoundaryRecordsNameAPlaneAndARangeOfTheirGraphic()
    {
        Assert.True(WorldModelPack.IsValidBoundaryRecord(3, 0, 6, 6));
        Assert.False(WorldModelPack.IsValidBoundaryRecord(4, 0, 6, 6));
        Assert.False(WorldModelPack.IsValidBoundaryRecord(0, 3, 4, 6));
        Assert.False(WorldModelPack.IsValidBoundaryRecord(0, 0xFFFFFFFF, 2, 6));
    }

    private sealed class ForwardOnly : Stream
    {
        private readonly Stream _inner;
        public ForwardOnly(Stream inner) { _inner = inner; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
