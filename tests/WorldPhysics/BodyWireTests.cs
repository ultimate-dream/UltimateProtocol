// SPDX-License-Identifier: BSD-2-Clause
using Uohd.Physics;
using Xunit;
using static Uohd.Physics.SpherePhysics;

namespace WorldPhysics.Tests;

[Collection("WorldPhysicsGlobal")]
public class BodyWireTests
{
    [Theory]
    [InlineData(0x46A2, 0x21, BodyShape.GiftCube)]
    [InlineData(0x46A5, 0x48F, BodyShape.GiftLong)]
    [InlineData(0x46A6, 0x53, BodyShape.GiftTall)]
    [InlineData(0x46A2, 0, BodyShape.Sphere)]
    [InlineData(0x46A6, 0x48F, BodyShape.Sphere)]
    public void OnlyMatchingWrappedItemsUseGiftShapes(int art, int hue, BodyShape shape) =>
        Assert.Equal(shape, BodyWire.ShapeFor(art, hue));

    [Fact]
    public void BodyPacketPreservesSignedMotionAndOriginalFraming()
    {
        var body = new BodyState
        {
            Shape = BodyShape.GiftLong, X = 0x10203040, Y = 81234, Z = -12345,
            VX = -282, VY = 4371, VZ = -1, Yaw = 0xABCD, YawRate = -2,
            Grounded = true, Upright = true
        };
        var packet = BodyWire.Encode(0x40112233, body);
        Assert.Equal(35, packet.Length);
        Assert.Equal(new byte[] { 0xFE, 0x40, 0x11, 0x22, 0x33, 0x10, 0x20, 0x30, 0x40 }, packet[..9]);
        Assert.Equal(new byte[] { 5, 8, 0xAB, 0xCD, 0xFF, 0xFE }, packet[29..]);
        Assert.True(BodyWire.TryDecode(packet, out uint serial, out var decoded));
        Assert.Equal(0x40112233u, serial);
        Assert.Equal(body, decoded);
        var buffer = new byte[128];
        packet.CopyTo(buffer, 3);
        Assert.True(BodyWire.TryDecode(buffer, 3, packet.Length, out serial, out decoded));
        Assert.Equal(0x40112233u, serial);
        Assert.Equal(body, decoded);
        Assert.False(BodyWire.TryDecode(buffer, 3, packet.Length - 1, out _, out _));
        Assert.False(BodyWire.TryDecode(buffer, int.MaxValue, packet.Length, out _, out _));
        Assert.False(BodyWire.TryDecode(packet[..34], out _, out _));
        packet[30] = (byte)BodyShape.Spark;
        Assert.False(BodyWire.TryDecode(packet, out _, out _));
        packet[30] = 0;
        packet[29] = 8;
        Assert.False(BodyWire.TryDecode(packet, out _, out _));
    }

    [Fact]
    public void LongBoxesTurnTheirFootprintAndTallBoxesHaveMoreClearanceHeight()
    {
        var body = new BodyState { Shape = BodyShape.GiftLong };
        long length = RadiusToward(ref body, One, 0);
        long width = RadiusToward(ref body, 0, One);
        long height = HeightOf(ref body);
        Assert.True(length > width);
        var reach = length + MobileRadius - FineUnit;
        var kicked = body;
        Assert.True(TryKick(ref kicked, -reach, 0, 0, One, 0, true));
        body.Yaw = QuarterTurn;
        Assert.False(TryKick(ref body, -reach, 0, 0, One, 0, true));
        Assert.Equal(width, RadiusToward(ref body, One, 0));
        Assert.Equal(length, RadiusToward(ref body, 0, One));
        body.Shape = BodyShape.GiftCube;
        Assert.True(HeightOf(ref body) > height);
        height = HeightOf(ref body);
        body.Shape = BodyShape.GiftTall;
        Assert.True(HeightOf(ref body) > height);
    }

    [Theory]
    [InlineData(BodyShape.Sphere)]
    [InlineData(BodyShape.GiftCube)]
    [InlineData(BodyShape.GiftLong)]
    [InlineData(BodyShape.GiftTall)]
    public void DropBouncesMovesAlongGroundAndSleepsOnBothPeers(BodyShape shape)
    {
        var motion = new CreatureFlight(new JumpPoint(220, 220, 40), 4);
        for (int i = 0; i < 10; i++) motion.Advance(FlightKeys.Up);
        var body = motion.Drop();
        body.Shape = shape;
        body.YawRate = -1250;
        Assert.True(BodyWire.TryDecode(BodyWire.Encode(0x40000001, body), out _, out var predicted));
        var terrain = new Flat();
        long firstImpact = 0, firstRoll = 0;
        for (int t = 0; t < 400 && !body.Asleep; t++)
        {
            Step(ref body, terrain);
            Step(ref predicted, terrain);
            Assert.Equal(predicted, body);
            Assert.True(body.Z >= 0);
            if (firstImpact == 0 && body.VZ > 0) firstImpact = body.X;
            if (firstRoll == 0 && body.Grounded) firstRoll = body.X;
        }
        Assert.True(firstImpact > motion.Frame.Point.X * FineUnit);
        Assert.True(firstRoll > firstImpact);
        Assert.True(body.Grounded && body.Asleep && body.X > firstRoll);
        Assert.Equal(0, body.VX);
        Assert.Equal(0, body.YawRate);
        Assert.NotEqual(0, body.Yaw);
    }

    [Fact]
    public void AirborneBodiesHitRoofsFromEitherSide()
    {
        var terrain = new Flat { Roof = true };
        var rising = new BodyState { Shape = BodyShape.GiftTall, Z = ZToQ(11), VZ = One / 4 };
        Assert.True(Step(ref rising, terrain));
        Assert.True(rising.VZ < 0);
        Assert.True(rising.Z + HeightOf(ref rising) <= ZToQ(20));

        var falling = new BodyState { Shape = BodyShape.GiftCube, Z = ZToQ(24), VZ = -One };
        Assert.True(Step(ref falling, terrain));
        Assert.Equal(ZToQ(21), falling.Z);
        Assert.True(falling.VZ > 0);
        for (int i = 0; i < 120; i++) Step(ref falling, terrain);
        Assert.True(falling.Asleep);
        Assert.Equal(ZToQ(21), falling.Z);
    }

    [Fact]
    public void WorldItemDoesNotBounceOffItsOwnDynamicRepresentation()
    {
        var body = new BodyState { Shape = BodyShape.Sphere, VX = One / 4, Z = ZToQ(10) };
        Step(ref body, new Flat());
        Assert.Equal(One / 4, body.X);
    }

    private sealed class Flat : IProjectileTerrain
    {
        public bool Roof { get; init; }
        public bool GetLand(int x, int y, out int z, out bool impassable)
        {
            z = 0;
            impassable = false;
            return true;
        }
        public int GetStatics(int x, int y, SphereStatic[] buffer)
        {
            if (!Roof || x != 0 || y != 0) return 0;
            buffer[0] = new SphereStatic { Graphic = 0xABCD, Z = 20, Height = 1, Roof = true };
            return 1;
        }

        public int GetProjectileStatics(int x, int y, SphereStatic[] buffer)
        {
            int count = GetStatics(x, y, buffer);
            if (x != 0 || y != 0) return count;
            buffer[count] = new SphereStatic { Graphic = 0xABCE, Z = 10, Height = 9, Impassable = true };
            return count + 1;
        }
    }
}
