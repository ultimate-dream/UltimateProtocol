using System;
using Uohd.Ships;
using Xunit;

public class ShipTests
{
    [Theory]
    [InlineData(4, -4)]
    [InlineData(4, -5)]
    [InlineData(5, -5)]
    public void RotatedFootprintTracksBowSternAndFractionalContact(int hold, int tiller)
    {
        var hull = new ShipHull();
        hull.Place(hold, tiller, 0, 0, 0);
        Assert.Equal(-1, hull.Left(0));
        Assert.Equal(1, hull.Right(0));
        Assert.Equal(0, hull.Right(-hold - 1));
        Assert.True(hull.Left(-hold - 2) > hull.Right(-hold - 2));
        Assert.True(hull.Left(-tiller + 1) > hull.Right(-tiller + 1));
        hull.Place(hold, tiller, .01, 0, 0);
        Assert.Equal(2, hull.Right(0));
        hull.Place(hold, tiller, 0, 0, 900);
        Assert.Equal(hold + 1, hull.Right(0));
        Assert.Equal(tiller, hull.Left(0));
        hull.Place(hold, tiller, 0, 0, 450);
        Assert.True(hull.Right(-4) >= 4);
        Assert.True(hull.Right(0) < 4);
        for (int angle = 0; angle < 3600; angle += 15)
        {
            hull.Place(hold, tiller, -.65, .65, angle);
            for (int y = -ShipHull.Radius; y <= ShipHull.Radius; ++y)
            {
                Assert.True(hull.Left(y) >= -ShipHull.Radius && hull.Right(y) <= ShipHull.Radius);
            }
        }
    }

    [Fact]
    public void DeckPoseRoundTripsThroughWorldAcrossEveryHeadingAndProxy()
    {
        var local = WorldPose.FromTile(700, 2204, -2, 9, -8, 13);
        Assert.Equal(local, default(EntityFrame).Resolve(local));
        Assert.Equal(local, default(EntityFrame).ToLocal(local));
        for (int heading = 0; heading < 3600; heading += 15)
        {
            int proxy = (heading + 450) / 900 * 900;
            var frame = new ShipFrame { Heading = heading, X = -11008, Y = 32900 };
            var deck = new EntityFrame(1, frame, 700, 2200, proxy);
            var world = deck.Resolve(local);
            var roundTrip = deck.ToLocal(world);
            Assert.InRange(Math.Abs(roundTrip.X - local.X), 0, 1);
            Assert.InRange(Math.Abs(roundTrip.Y - local.Y), 0, 1);
            Assert.Equal((local.Z, local.Heading), (roundTrip.Z, roundTrip.Heading));
            Assert.Equal(ShipFrame.Wrap(local.Heading + heading - proxy), world.Heading);
            var pilot = new EntityFrame(1, frame, 700, 2200, proxy, 4, -5);
            Assert.Equal(pilot.Resolve(local), pilot.Resolve(default));
            Assert.Equal(ShipFrame.Wrap(heading - 450), pilot.Resolve(local).Heading);
        }
    }

    [Fact]
    public void WorldLaunchIsIndependentOfProxyAndUsesTileCentres()
    {
        const int tile = ShipFrame.Tile;
        var frame = new ShipFrame { Heading = 480, X = tile / 4, Y = -tile / 8 };
        frame.ToWorld(100, 200, 0, 101 * tile + 4096, 202 * tile, out long x, out long y);
        frame.ToWorld(100, 200, 900, 98 * tile, 201 * tile + 4096, out long u, out long v);
        Assert.Equal((x, y), (u, v));
        frame.Heading = 900;
        frame.PilotPosition(100, 200, 4, out x, out y);
        Assert.Equal(96 * tile - 3 * 4096 + frame.X, x);
        Assert.Equal(200 * tile + 14 * 4096 + frame.Y, y);
    }

    [Fact]
    public void SnapshotRoundTripsAndRejectsMalformedManifests()
    {
        var s = new ShipSnapshot
        {
            Boat = 0x40123456, Tiller = 0x40781234, Pilot = 0x01020304, X = 2048, Y = 257,
            OffsetX = -22528, OffsetY = 12000, Heading = 3599, Facing = 3, Flags = ShipFlags.Active
        };
        s.Members.AddRange(new uint[] { 7, 0x40000001 });
        var bytes = s.Encode();
        Assert.Equal(40, bytes.Length);
        Assert.Equal(0x87, bytes[4]);
        var decoded = ShipSnapshot.Decode(bytes[5..]);
        Assert.Equal(bytes, decoded.Encode());
        Assert.Null(ShipSnapshot.Decode(bytes[5..^1]));
        bytes[31] = 0xff;
        Assert.Null(ShipSnapshot.Decode(bytes[5..]));
        bytes[5]++;
        Assert.Null(ShipSnapshot.Decode(bytes[5..]));
        Assert.False(ShipSnapshot.Valid(Helm.Aim, 3600));
        Assert.False(ShipSnapshot.Valid(Helm.Manual, 9));
        Assert.False(ShipSnapshot.Valid((Helm)99, 0));
        Assert.True(ShipSnapshot.Valid(Helm.Rename, 0));
        Assert.False(ShipSnapshot.Valid(Helm.Rename, 1));
        Assert.Equal(15, ShipSnapshot.Request(Helm.Rename, s.Tiller)[6]);
        Assert.Equal(new byte[] { 191, 0, 13, 0, 135, 1, 14, 64, 120, 18, 52, 7, 8 },
            ShipSnapshot.Request(Helm.Aim, s.Tiller, 1800));
    }

    [Fact]
    public void ContinuousTurningChangesCourseWithoutLosingDeckDistance()
    {
        var pose = new ShipFrame();
        double x = 0, y = 0;
        int proxy = 0;
        for (int i = 0; i < 80; i++)
        {
            int lastX = pose.X, lastY = pose.Y;
            pose.Advance(1, 0, ShipFrame.TurnStep, out int dx, out int dy);
            double ax = dx + (pose.X - lastX) / (double)ShipFrame.Tile;
            double ay = dy + (pose.Y - lastY) / (double)ShipFrame.Tile;
            Assert.InRange(Math.Sqrt(ax * ax + ay * ay), .19998, .20002);
            x += ax;
            y += ay;
            proxy = ShipFrame.Wrap(proxy + pose.QuarterTurn(proxy) * 900);
            Assert.InRange(ShipFrame.Delta(proxy, pose.Heading), -479, 479);
            ShipFrame.Rotate(1.75, -4.1, pose.Heading, out double u, out double v);
            ShipFrame.Rotate(u, v, -pose.Heading, out u, out v);
            Assert.Equal(1.75, u, 8);
            Assert.Equal(-4.1, v, 8);
        }
        Assert.Equal(0, pose.Heading);
        Assert.Equal(0, x, 7);
        Assert.Equal(0, y, 7);
        Assert.Equal(20, ShipFrame.Delta(3590, 10));
        Assert.Equal(-20, ShipFrame.Delta(10, 3590));
    }
}
