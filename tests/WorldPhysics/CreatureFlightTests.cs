// SPDX-License-Identifier: BSD-2-Clause
using Uohd.Physics;
using Xunit;

namespace WorldPhysics.Tests;

[Collection("WorldPhysicsGlobal")]
public class CreatureFlightTests
{
    [Fact]
    public void FlapTapSurvivesOneBeatAndHeldSpaceContinues()
    {
        var input = new FlightInput();
        input.Receive(FlightKeys.Flap);
        input.Receive(FlightKeys.Right);
        Assert.Equal(FlightKeys.Flap | FlightKeys.Right, input.Take());
        Assert.Equal(FlightKeys.Right, input.Take());
        input.Receive(FlightKeys.Flap);
        for (int i = 0; i < 5; i++) Assert.Equal(FlightKeys.Flap, input.Take());
        input.Receive(FlightKeys.None);
        Assert.Equal(FlightKeys.None, input.Take());
    }

    [Theory]
    [InlineData(FlightKeys.Flap)]
    [InlineData(FlightKeys.Down)]
    public void NeutralKeepsLandingButPilotCanPullOut(FlightKeys cancel)
    {
        var input = new FlightInput();
        var motion = new CreatureFlight(new JumpPoint(220, 220, 40), 0);
        input.Receive(FlightKeys.Land);
        input.Receive(FlightKeys.None);
        motion.Advance(input.Take());
        Assert.True(motion.Landing);
        motion.Advance(input.Take());
        Assert.True(motion.Landing);
        input.Receive(cancel);
        motion.Advance(input.Take());
        Assert.False(motion.Landing);
    }

    [Fact]
    public void RejectedLandingRequiresANewPressEvenWithLegacyHeartbeats()
    {
        var input = new FlightInput();
        var motion = new CreatureFlight(new JumpPoint(220, 220, 40), 0);
        var start = motion.Frame.Point;
        input.Receive(FlightKeys.Land);
        motion.Advance(input.Take());
        motion.Deflect(start, start);
        for (int i = 0; i < 4; i++)
        {
            input.Receive(FlightKeys.Land);
            motion.Advance(input.Take());
            Assert.False(motion.Landing);
        }
        input.Receive(FlightKeys.None);
        input.Receive(FlightKeys.Land);
        motion.Advance(input.Take());
        Assert.True(motion.Landing);
    }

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
        Assert.True(motion.Advance(FlightKeys.None).Point.Z < landing.Point.Z);
        Assert.False(motion.Frame.Flapping);
        Assert.True(motion.Advance(FlightKeys.Down | FlightKeys.Flap).Flapping);
        Assert.False(motion.Landing);
    }

    [Theory]
    [InlineData(FlightKeys.None, 40, 20, 85)]
    [InlineData(FlightKeys.Flap, 106, 81, 123)]
    public void DownPullsUpAndUpDivesWithBoundedAirspeed(FlightKeys thrust, int level, int slow, int fast)
    {
        var motion = new CreatureFlight(new JumpPoint(220, 220, 30), 4);
        FlightFrame Hold(FlightKeys key, int ticks)
        {
            for (int i = 0; i < ticks; i++) motion.Advance(key | thrust);
            return motion.Frame;
        }
        var cruise = Hold(FlightKeys.None, 24);
        Assert.Equal(level, cruise.Speed);
        var climb = Hold(FlightKeys.Down, 18);
        Assert.Equal(slow, climb.Speed);
        Assert.True(climb.Pitch > 0 && climb.Point.Z > cruise.Point.Z);
        var dive = Hold(FlightKeys.Up, 30);
        Assert.Equal(fast, dive.Speed);
        Assert.True(dive.Pitch < 0 && dive.Point.Z < climb.Point.Z);
        var neutral = Hold(FlightKeys.Up | FlightKeys.Down, 34);
        Assert.Equal(0, neutral.Pitch);
        Assert.Equal(level, neutral.Speed);
    }

    [Fact]
    public void LevelFlightKeepsFractionalSpeedBetweenPackets()
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 100), 4);
        for (int i = 0; i < 25; i++) motion.Advance(FlightKeys.Flap);
        var start = motion.Frame.Point;
        for (int i = 0; i < 80; i++) motion.Advance(FlightKeys.Flap);
        // Eight seconds at 10.625 tiles/s, despite rounding the HUD speed to 10.6.
        Assert.Equal(85 * CharacterJump.TileDistance, motion.Frame.Point.X - start.X);
        Assert.Equal(start.Y, motion.Frame.Point.Y);
    }

    [Fact]
    public void CoastingLosesOneAndAHalfTilesPerSecondWhileLandingStillBrakes()
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 100), 4);
        for (int i = 0; i < 25; i++) motion.Advance(FlightKeys.Flap);
        var cruise = motion.Frame;
        for (int i = 0; i < 10; i++) motion.Advance(FlightKeys.None);
        Assert.Equal(15, cruise.Speed - motion.Frame.Speed);
        Assert.Equal(cruise.Speed - 15 - FlightWire.BrakeStep, motion.Advance(FlightKeys.Land).Speed);
    }

    [Fact]
    public void HoverNeedsADeliberateBrakeAndAllowsVerticalControl()
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 40), 0);
        const FlightKeys brake = FlightKeys.Left | FlightKeys.Right;
        for (int i = 0; i < 8; i++) motion.Advance(FlightKeys.None);
        motion.Advance(brake);
        Assert.Equal(40, motion.Advance(FlightKeys.None).Speed);
        for (int i = 0; i < 10; i++) motion.Advance(brake);
        var hover = motion.Frame;
        Assert.True(hover.Flapping);
        Assert.Equal(0, hover.Speed);
        for (int i = 0; i < 60; i++) motion.Advance(FlightKeys.None);
        Assert.Equal(hover.Point, motion.Frame.Point);
        Assert.True(motion.Advance(FlightKeys.Down).Point.Z > hover.Point.Z);
        motion.Advance(FlightKeys.Up);
        Assert.True(motion.Advance(FlightKeys.Up).Point.Z < hover.Point.Z);
        Assert.Equal(0, motion.Frame.Pitch);
        Assert.Equal(0, motion.Drop().VX);
        Assert.Equal(0, motion.Drop().VY);
        Assert.True(motion.Advance(FlightKeys.Flap).Speed > 0);
        Assert.False(motion.Advance(FlightKeys.None).Flapping);
    }

    [Fact]
    public void AFullSpeedDiveBrakesBeforeContactFromEveryHeight()
    {
        for (int z = 50; z <= FlightWire.Ceiling; z++)
        {
            var motion = new CreatureFlight(new JumpPoint(2200, 2200, z), 4);
            for (int i = 0; i < 120 && motion.Frame.Point.Z > 0; i++)
            {
                int previous = motion.Frame.Point.Z;
                var frame = motion.Advance(FlightKeys.Up | FlightKeys.Flap,
                    previous <= CreatureFlight.SupportProbeHeight ? 0 : null);
                if (frame.Point.Z <= 0)
                {
                    Assert.Equal(1, previous);
                    Assert.Equal(0, frame.Speed);
                }
            }
            Assert.Equal(0, motion.Frame.Point.Z);
        }
    }

    [Fact]
    public void SteepPitchTradesForwardDistanceForVerticalTravelAndBanksRecover()
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 100), 4);
        for (int i = 0; i < 14; i++) motion.Advance(FlightKeys.Up | FlightKeys.Right);
        Assert.Equal(-70, motion.Frame.Pitch);
        Assert.Equal(45, motion.Frame.Roll);
        var drop = motion.Drop();
        Assert.True(-drop.VZ > System.Math.Abs(drop.VX) + System.Math.Abs(drop.VY));
        for (int i = 0; i < 6; i++) motion.Advance(FlightKeys.None);
        Assert.Equal(0, motion.Frame.Roll);
        Assert.Equal(0, motion.Frame.Pitch);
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
        for (int i = 0; i < 300; i++) motion.Advance(FlightKeys.Down);
        Assert.Equal(FlightWire.Ceiling, motion.Frame.Point.Z);
        Assert.Equal(SpherePhysics.ZToQ(FlightWire.Ceiling), motion.Drop().Z);
        Assert.Equal(0, motion.Drop().VZ);
    }

    [Fact]
    public void ClimbAndLandAcrossSignedHeightBoundary()
    {
        const int ceiling = FlightWire.Ceiling;
        var motion = new CreatureFlight(new JumpPoint(22000, 22000, 0), 4);
        for (int i = 0; i < 240; i++) motion.Advance(FlightKeys.Down | FlightKeys.Flap);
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
    [InlineData(-128)]
    [InlineData(110)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(240)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(480)]
    public void FlightHeightRoundTrips(int height)
    {
        var frame = new FlightFrame(new JumpPoint(100, 200, height), 4, 40, -9, 12, true, false);
        byte[] packet = FlightWire.Encode(1, frame);
        Assert.True(FlightWire.TryDecode(packet[5..], out _, out var decoded));
        Assert.Equal(frame, decoded);
    }

    [Theory]
    [InlineData(-129, true)]
    [InlineData(481, true)]
    [InlineData(128, false)]
    public void RejectsInvalidHeight(int z, bool active)
    {
        var frame = new FlightFrame(new JumpPoint(100, 200, z), 4, 40, 0, 0, active, false);
        Assert.False(FlightWire.TryDecode(FlightWire.Encode(1, frame)[5..], out _, out _));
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
        Assert.Equal(new byte[] { 0xBF, 0, 25, 0, 0x88, 4 }, packet[..6]);
        Assert.True(FlightWire.TryDecode(packet[5..], out uint serial, out var decoded));
        Assert.Equal(0x12345678u, serial);
        Assert.Equal(frame, decoded);
        Assert.True(FlightWire.TryDecode(packet, 5, FlightWire.PayloadLength, out serial, out decoded));
        Assert.Equal(0x12345678u, serial);
        Assert.Equal(frame, decoded);
        Assert.False(FlightWire.TryDecode(packet, 6, FlightWire.PayloadLength, out _, out _));
        Assert.False(FlightWire.TryDecode(packet[6..], out _, out _));
        packet[5] = 0;
        Assert.False(FlightWire.TryDecode(packet[5..], out _, out _));
    }

    [Fact]
    public void HeadingSurvivesShallowTurnsAndDeflection()
    {
        var flight = new CreatureFlight(new JumpPoint(2200, 2200, 50), 15);
        var frame = flight.Advance(FlightKeys.Right);
        Assert.Equal(340.5f, frame.Heading);
        Assert.Equal(15, frame.Facing);
        var blocked = flight.Deflect(frame.Point, frame.Point);
        var bytes = FlightWire.Encode(1, blocked);
        Assert.True(FlightWire.TryDecode(bytes[5..], out _, out var decoded));
        Assert.Equal(frame.Heading, decoded.Heading);
        bytes[20] = 240;
        Assert.False(FlightWire.TryDecode(bytes[5..], out _, out _));
    }

    [Fact]
    public void SweptBodyStopsAtCeilingsAndWallsAndCanClearTheirTops()
    {
        var terrain = new Barrier();
        Assert.False(CreatureFlight.Clear(terrain, new JumpPoint(0, 0, 0), new JumpPoint(0, 0, 20)));
        Assert.False(CreatureFlight.Clear(terrain, new JumpPoint(-22, 0, 15), new JumpPoint(22, 0, 15)));
        Assert.True(CreatureFlight.Clear(terrain, new JumpPoint(-22, 0, 26), new JumpPoint(22, 0, 26)));
    }

    [Theory]
    [InlineData(false, false, 20, 5)] // lamp
    [InlineData(true, false, 5, 20)]  // full-height wall
    [InlineData(false, true, 24, 1)]  // eave
    public void FlyingFeetCanSkimThreeZOverAnEdgeWithoutChangingLandingClearance(bool wall, bool roof, int z, int height)
    {
        var terrain = new Barrier { Obstacle = new SphereStatic
            { Graphic = 0xABCD, Z = z, Height = height, Wall = wall, Roof = roof, Impassable = true } };
        var from = new JumpPoint(-22, 0, 22);
        var to = new JumpPoint(22, 0, 22);
        Assert.True(CreatureFlight.Clear(terrain, from, to, airborne: true));
        Assert.False(CreatureFlight.Clear(terrain, from, to));
        Assert.False(CreatureFlight.Clear(terrain, new JumpPoint(-22, 0, 21), new JumpPoint(22, 0, 21), airborne: true));
    }

    [Fact]
    public void SkimmingKeepsTheSameHeadroomAndSweepsTheWholeDive()
    {
        var terrain = new Barrier();
        Assert.True(CreatureFlight.Clear(terrain, new JumpPoint(-22, 0, 3), new JumpPoint(22, 0, 3), airborne: true));
        Assert.False(CreatureFlight.Clear(terrain, new JumpPoint(-22, 0, 5), new JumpPoint(22, 0, 5), airborne: true));
        Assert.False(CreatureFlight.Clear(terrain, new JumpPoint(-22, 0, 26), new JumpPoint(22, 0, 18), airborne: true));
    }

    private class Barrier : IJumpTerrain
    {
        public SphereStatic Obstacle = new SphereStatic { Graphic = 0xABCD, Z = 20, Height = 5, Impassable = true };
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
            buffer[0] = Obstacle;
            return 1;
        }
    }
}
