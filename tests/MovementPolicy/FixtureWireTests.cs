using Uohd.Movement;
using Xunit;

public class FixtureWireTests
{
    [Fact]
    public void FixturesUseFixedExtendedRecordsAndRejectStaleOrPartialBatches()
    {
        var door = new WorldObjectFields(0, 0x40000011, 0x6A6, 0, 1, 1, 1600, 1712, -4, 5, 7, 0, 0, -5, 3, 300, 42);
        var removed = new WorldObjectFields(0, 0x40000012, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var records = new[] { door, removed };
        var data = FixtureWire.Encode(1, records, 2);
        Assert.Equal(new byte[] { 0xBF, 0, 69, 0, 0x89, 1, 1 }, data[..7]);
        var embedded = ClassicWireTests.Embed(data);
        var result = new WorldObjectFields[2];
        int Read(int map = 1, int length = 64) => FixtureWire.Decode(embedded, 10, length, map, result);
        Assert.Equal(2, Read());
        Assert.Equal(records, result);
        Assert.Equal(0, Read(0));
        Assert.Equal(0, Read(length: 63));
        Assert.Equal(0, Read(length: int.MaxValue));
        embedded[10]++;
        Assert.Equal(0, Read());
        embedded[10]--;
        embedded[12 + FixtureWire.Record + 4] = 0; // mobile serial in the second record
        Assert.Equal(0, Read());
        Assert.Null(FixtureWire.Encode(0, records, 3));
        Assert.Null(FixtureWire.Encode(0, new WorldObjectFields[129], 129));
    }
}
