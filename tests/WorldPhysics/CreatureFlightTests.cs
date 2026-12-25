// SPDX-License-Identifier: BSD-2-Clause
using Uohd.Physics;
using Xunit;

namespace WorldPhysics.Tests;

[Collection("WorldPhysicsGlobal")]
public class CreatureFlightTests
{
    [Theory]
    [InlineData(4, true)]
    [InlineData(9, true)]
    [InlineData(12, true)]
    [InlineData(59, true)]
    [InlineData(666, true)]
    [InlineData(667, true)]
    [InlineData(400, false)]
    [InlineData(208, false)]
    [InlineData(694, false)]
    public void OnlyFlyingFormsCanLaunch(int body, bool eligible) => Assert.Equal(eligible, FlightWire.HasWings(body));

    [Fact]
    public void GlideBanksAndRecoversWhileFlappingAccelerates()
    {
        var motion = new CreatureFlight(new JumpPoint(220, 220, -5), 0);
        for (int i = 0; i < 5; i++) motion.Advance(FlightKeys.None);
        var top = motion.Frame;
        Assert.Equal(15, top.Point.Z);
        Assert.True(top.Flapping);
        for (int i = 0; i < 10; i++) motion.Advance(FlightKeys.None);
        var glide = motion.Frame;
        Assert.False(glide.Flapping);
        Assert.Equal(220, glide.Point.X);
        Assert.True(glide.Point.Y < top.Point.Y);
        Assert.True(glide.Point.Z < top.Point.Z);
        for (int i = 0; i < 7; i++) motion.Advance(FlightKeys.Flap | FlightKeys.Left | FlightKeys.Down);
        var climb = motion.Frame;
        Assert.True(climb.Flapping);
        Assert.True(climb.Roll < 0 && climb.Pitch > 0 && climb.Point.Z > glide.Point.Z);
        Assert.True(climb.Speed > glide.Speed && climb.Point.X < glide.Point.X);
        for (int i = 0; i < 5; i++) motion.Advance(FlightKeys.None);
        Assert.Equal(0, motion.Frame.Roll);
        Assert.Equal(0, motion.Frame.Pitch);
        for (int i = 0; i < 7; i++) motion.Advance(FlightKeys.Right | FlightKeys.Up);
        Assert.True(motion.Frame.Roll > 0 && motion.Frame.Pitch < 0);
        var landing = motion.Advance(FlightKeys.Land);
        Assert.True(motion.Advance(FlightKeys.Down | FlightKeys.Flap).Point.Z < landing.Point.Z);
        Assert.False(motion.Frame.Flapping);
    }

    [Theory]
    [InlineData(FlightKeys.None, 40, 20, 85)]
    [InlineData(FlightKeys.Flap, 85, 65, 98)]
    public void DownPullsUpAndUpDivesWithBoundedAirspeed(FlightKeys thrust, int level, int slow, int fast)
    {
        var motion = new CreatureFlight(new JumpPoint(220, 220, 30), 4);
        FlightFrame Hold(FlightKeys key, int ticks)
        {
            for (int i = 0; i < ticks; i++) motion.Advance(key | thrust);
            return motion.Frame;
        }
        var cruise = Hold(FlightKeys.None, 16);
        Assert.Equal(level, cruise.Speed);
        var climb = Hold(FlightKeys.Down, 10);
        Assert.Equal(slow, climb.Speed);
        Assert.True(climb.Pitch > 0 && climb.Point.Z > cruise.Point.Z);
        var dive = Hold(FlightKeys.Up, 30);
        Assert.Equal(fast, dive.Speed);
        Assert.True(dive.Pitch < 0 && dive.Point.Z < climb.Point.Z);
        var neutral = Hold(FlightKeys.Up | FlightKeys.Down, 22);
        Assert.Equal(0, neutral.Pitch);
        Assert.Equal(level, neutral.Speed);
    }

    [Fact]
    public void DropInheritsSubTileVelocityIncludingShallowDescentAndAltitudeLimit()
    {
        var motion = new CreatureFlight(new JumpPoint(220, 220, 80), 4);
        motion.Advance(FlightKeys.None);
        var lifting = motion.Drop();
        Assert.Equal(0, lifting.VX);
        Assert.Equal(0, lifting.VZ);
        for (int i = 0; i < 5; i++) motion.Advance(FlightKeys.None);
        var level = motion.Drop();
        Assert.Equal(motion.Frame.Point.X * SpherePhysics.FineUnit, level.X);
        Assert.Equal(motion.Frame.Point.Y * SpherePhysics.FineUnit, level.Y);
        Assert.Equal(SpherePhysics.ZToQ(motion.Frame.Point.Z), level.Z);
        Assert.Equal(SpherePhysics.One / 5, level.VX);
        Assert.Equal(0, level.VY);
        Assert.InRange(level.VZ, -SpherePhysics.ZToQ(1) / 8 - 1, -SpherePhysics.ZToQ(1) / 8);
        for (int i = 0; i < 4; i++) motion.Advance(FlightKeys.Right | FlightKeys.Down);
        var bank = motion.Drop();
        Assert.True(bank.VX > 0 && bank.VY > 0 && bank.VZ > 0);
        for (int i = 0; i < 100; i++) motion.Advance(FlightKeys.Down);
        Assert.Equal(FlightWire.Ceiling, motion.Frame.Point.Z);
        Assert.Equal(SpherePhysics.ZToQ(FlightWire.Ceiling), motion.Drop().Z);
        Assert.Equal(0, motion.Drop().VZ);
    }

    [Theory]
    [InlineData(false, 110)]
    [InlineData(true, 240)]
    public void ClimbAndLandAcrossSignedHeightBoundary(bool highFlight, int ceiling)
    {
        var motion = new CreatureFlight(new JumpPoint(22000, 22000, 0), 4, highFlight);
        for (int i = 0; i < 120; i++) motion.Advance(FlightKeys.Down | FlightKeys.Flap);
        Assert.Equal(ceiling, motion.Frame.Point.Z);
        Assert.Equal(110, motion.Frame.WorldPoint.Z);
        for (int z = ceiling - 3; z > 0; z -= 3)
        {
            var frame = motion.Advance(FlightKeys.Land);
            Assert.Equal(z, frame.Point.Z);
            Assert.Equal(System.Math.Min(110, z), frame.WorldPoint.Z);
            Assert.True(FlightWire.TryDecode(FlightWire.Encode(1, frame)[5..], out _, out var decoded));
            Assert.Equal(frame, decoded);
        }
    }

    [Fact]
    public void LaunchPushesOffAndApproachSlowsBeforeFootContact()
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 0), 4);
        foreach (int z in new[] { 0, 0, 6, 14, CreatureFlight.LiftHeight })
            Assert.Equal(z, motion.Advance(FlightKeys.None, 0).Point.Z);
        for (int i = 0; i < 10; i++) motion.Advance(FlightKeys.Flap, 0);
        int previous = motion.Frame.Point.Z;
        for (int i = 0; i < 20 && previous > 0; i++)
        {
            var next = motion.Advance(FlightKeys.Land, 0);
            Assert.InRange(previous - next.Point.Z, 1, previous <= 5 ? 1 : 3);
            previous = next.Point.Z;
        }
        Assert.Equal(0, previous);
        Assert.Equal(0, motion.Frame.Speed);
    }

    [Fact]
    public void LowGlideFlaresOnlyOverSupportAndCanPullAway()
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 0), 4);
        for (int i = 0; i < 5; i++) motion.Advance(FlightKeys.None);
        // A roof level with the feet is an obstruction, not ground below us.
        Assert.Equal(40, motion.Advance(FlightKeys.None, motion.Frame.Point.Z).Speed);
        int floor = motion.Frame.Point.Z - 1;
        var flare = motion.Advance(FlightKeys.None, floor);
        Assert.Equal(20, flare.Speed);
        Assert.True(flare.Point.Z > floor);
        var climb = motion.Advance(FlightKeys.Down | FlightKeys.Flap, floor);
        Assert.True(climb.Flapping && climb.Speed > flare.Speed && motion.Drop().VZ > 0);
        Assert.False(motion.Landing);
    }

    [Theory]
    [InlineData(FlightKeys.None)]
    [InlineData(FlightKeys.Up | FlightKeys.Flap)]
    public void AutomaticTouchdownSlowsBeforeTheFeetReachTheFloor(FlightKeys keys)
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 0), 4);
        for (int i = 0; i < 5; i++) motion.Advance(FlightKeys.None);
        for (int i = 0; i < 120; i++)
        {
            var previous = motion.Frame;
            var next = motion.Advance(keys, 0);
            if (next.Point.Z <= 0)
            {
                Assert.Equal(1, previous.Point.Z);
                Assert.Equal(0, next.Point.Z);
                Assert.Equal(0, next.Speed);
                return;
            }
        }
        Assert.Fail("The flyer never made contact.");
    }

    [Fact]
    public void BlockedMovementPreservesTurningAndDoesNotAccumulateVelocity()
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 0), 4);
        for (int i = 0; i < 5; i++) motion.Advance(FlightKeys.None);
        var start = motion.Frame.Point;
        for (int i = 0; i < 12; i++)
        {
            motion.Advance(FlightKeys.Right);
            motion.Deflect(start, start);
        }
        var drop = motion.Drop();
        Assert.Equal((0L, 0L, 0L), (drop.VX, drop.VY, drop.VZ));
        Assert.Equal(start, motion.Frame.Point);
        Assert.NotEqual(4, motion.Frame.Facing);
        var next = motion.Advance(FlightKeys.Flap);
        Assert.InRange(next.Point.Y - start.Y, 1, CharacterJump.TileDistance);
    }

    [Theory]
    [InlineData(-128, 1)]
    [InlineData(110, 1)]
    [InlineData(127, 1)]
    [InlineData(128, 2)]
    [InlineData(240, 2)]
    public void FlightHeightRoundTrips(int height, int version)
    {
        var frame = new FlightFrame(new JumpPoint(100, 200, height), 4, 40, -9, 12, true, false);
        byte[] packet = FlightWire.Encode(1, frame);
        Assert.Equal(version, packet[5]);
        Assert.True(FlightWire.TryDecode(packet[5..], out _, out var decoded));
        Assert.Equal(frame, decoded);
        packet[5] = 2;
        packet[18] = 241;
        Assert.False(FlightWire.TryDecode(packet[5..], out _, out _));
        packet[18] = 127;
        Assert.False(FlightWire.TryDecode(packet[5..], out _, out _));
        packet[18] = 240;
        packet[23] = 0;
        Assert.False(FlightWire.TryDecode(packet[5..], out _, out _));
    }

    [Fact]
    public void InputIsStrictAndFramesPreserveSignedValues()
    {
        for (int i = 0; i <= 32; i++)
        {
            Assert.True(FlightWire.TryControl(FlightWire.Control((FlightKeys)i), out var keys));
            Assert.Equal((FlightKeys)i, keys);
        }
        foreach (string bad in new[] { "fly:33", "fly:-1", "fly:1", "fly:00x", "fly: 1", "jump" })
            Assert.False(FlightWire.TryControl(bad, out _));
        var frame = new FlightFrame(new JumpPoint(102321, 54321, -30), 15, 65, -36, 24, true, true);
        byte[] packet = FlightWire.Encode(0x12345678, frame);
        Assert.Equal(new byte[] { 0xBF, 0, 24, 0, 0x88, 1 }, packet[..6]);
        Assert.True(FlightWire.TryDecode(packet[5..], out uint serial, out var decoded));
        Assert.Equal(0x12345678u, serial);
        Assert.Equal(frame, decoded);
        Assert.True(FlightWire.TryDecode(packet, 5, FlightWire.PayloadLength, out serial, out decoded));
        Assert.Equal(0x12345678u, serial);
        Assert.Equal(frame, decoded);
        Assert.False(FlightWire.TryDecode(packet, 6, FlightWire.PayloadLength, out _, out _));
        Assert.False(FlightWire.TryDecode(packet[6..], out _, out _));
        packet[5] = 3;
        Assert.False(FlightWire.TryDecode(packet[5..], out _, out _));
    }

    [Fact]
    public void SweptBodyStopsAtCeilingsAndWallsAndCanClearTheirTops()
    {
        var terrain = new Barrier();
        Assert.False(CreatureFlight.Clear(terrain, new JumpPoint(0, 0, 0), new JumpPoint(0, 0, 20)));
        Assert.False(CreatureFlight.Clear(terrain, new JumpPoint(-22, 0, 15), new JumpPoint(22, 0, 15)));
        Assert.True(CreatureFlight.Clear(terrain, new JumpPoint(-22, 0, 26), new JumpPoint(22, 0, 26)));
    }

    private class Barrier : IJumpTerrain
    {
        public bool GetLand(int x, int y, out int z, out bool impassable)
        {
            z = 0;
            impassable = false;
            return true;
        }

        public bool TryGetJumpLandZ(int x, int y, out int z) { z = 0; return true; }
        public int GetStatics(int x, int y, SphereStatic[] buffer) => GetProjectileStatics(x, y, buffer);

        public int GetProjectileStatics(int x, int y, SphereStatic[] buffer)
        {
            if (x != 0 || y != 0) return 0;
            buffer[0] = new SphereStatic { Graphic = 0xABCD, Z = 20, Height = 5, Impassable = true };
            return 1;
        }
    }
}
