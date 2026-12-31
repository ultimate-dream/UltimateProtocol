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

    [Fact]
    public void SteeringTapsSurviveReleaseBetweenTicksAndReversalsDoNotBrake()
    {
        var input = new FlightInput();
        input.Receive(FlightKeys.Up | FlightKeys.Left);
        input.Receive(FlightKeys.None);
        input.Receive(FlightKeys.Right);
        input.Receive(FlightKeys.None);
        Assert.Equal(FlightKeys.Up | FlightKeys.Right, input.Take());
        Assert.Equal(FlightKeys.None, input.Take());
        input.Receive(FlightKeys.Left | FlightKeys.Right);
        Assert.Equal(FlightKeys.Left | FlightKeys.Right, input.Take());
        input.Receive(FlightKeys.Land);
        input.Receive(FlightKeys.Left);
        Assert.Equal(FlightKeys.Land, input.Take());
        Assert.Equal(FlightKeys.Left, input.Take());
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFullSpeedDiveBrakesBeforeContactFromEveryHeight(bool hermes)
    {
        for (int z = 50; z <= FlightWire.Ceiling; z++)
        {
            var motion = new CreatureFlight(new JumpPoint(2200, 2200, z), 4, hermes);
            for (int i = 0; i < 120 && motion.Frame.Point.Z > 0; i++)
            {
                int previous = motion.Frame.Point.Z;
                var frame = motion.Advance(FlightKeys.Up | FlightKeys.Flap,
                    previous <= motion.ProbeHeight ? 0 : null);
                if (frame.Point.Z <= 0)
                {
                    Assert.Equal(1, previous);
                    Assert.Equal(0, frame.Speed);
                }
            }
            Assert.Equal(0, motion.Frame.Point.Z);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASteepDiveLandsWithinTheApproachTileEvenIfThePilotReleasesDive(bool hermes)
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 300), 4, hermes);
        for (int i = 0; i < 80 && motion.Frame.Point.Z > CreatureFlight.ApproachHeight; i++)
            motion.Advance(FlightKeys.Up | FlightKeys.Flap, 0);
        var approach = motion.Frame.Point;
        Assert.InRange(approach.Z, 1, CreatureFlight.ApproachHeight);
        for (int i = 0; i < 7 && motion.Frame.Point.Z > 0; i++)
            motion.Advance(FlightKeys.None, 0);
        Assert.Equal(0, motion.Frame.Point.Z);
        Assert.Equal(0, motion.Frame.Speed);
        Assert.InRange(motion.Frame.Point.X - approach.X, 0, CharacterJump.TileDistance / 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VerticalHoverDescentLandsInPlaceAndAPullUpCanAbort(bool pullUp)
    {
        var motion = new CreatureFlight(new JumpPoint(2200, 2200, 0), 4);
        for (int i = 0; i < 18; i++)
            motion.Advance(FlightKeys.Left | FlightKeys.Right, 0);
        Assert.Equal(0, motion.Frame.Speed);
        var hover = motion.Frame.Point;
        for (int i = 0; i < 16 && !motion.Landing; i++)
            motion.Advance(FlightKeys.Up, 0);
        Assert.True(motion.Landing);
        Assert.Equal(hover.X, motion.Frame.Point.X);
        if (pullUp)
        {
            motion.Advance(FlightKeys.Down | FlightKeys.Flap, 0);
            Assert.False(motion.Landing);
            Assert.True(motion.Drop().VZ > 0);
        }
        else
        {
            for (int i = 0; i < 7 && motion.Frame.Point.Z > 0; i++)
                motion.Advance(FlightKeys.Up, 0);
            Assert.Equal(new JumpPoint(hover.X, hover.Y, 0), motion.Frame.Point);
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LandingCueSurvivesTheEndOfFlight(bool forced)
    {
        var frame = FlightFrame.Touchdown(new JumpPoint(2200, 2200, -80), 4, forced);
        var bytes = FlightWire.Encode(1, frame);
        Assert.True(FlightWire.TryDecode(bytes[5..], out _, out var contact));
        Assert.False(contact.Active);
        Assert.Equal(forced, contact.ForcedLanding);
        Assert.Equal(frame.Point, contact.Point);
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

    [Fact]
    public void HermesDoublesPoweredAirspeedAndKeepsTheWireInRange()
    {
        var silver = new CreatureFlight(new JumpPoint(2200, 2200, 320), 4);
        var gold = new CreatureFlight(new JumpPoint(2200, 2200, 320), 4, true);
        for (int i = 0; i < 60; i++)
        {
            silver.Advance(FlightKeys.Flap);
            gold.Advance(FlightKeys.Flap);
        }
        Assert.InRange(gold.Frame.Speed - silver.Frame.Speed * 2, -1, 1);
        for (int i = 0; i < 20; i++)
        {
            silver.Advance(FlightKeys.Up | FlightKeys.Flap);
            gold.Advance(FlightKeys.Up | FlightKeys.Flap);
        }
        Assert.Equal(123, silver.Frame.Speed);
        Assert.Equal(245, gold.Frame.Speed);
        var bytes = FlightWire.Encode(1, gold.Frame);
        Assert.True(FlightWire.TryDecode(bytes[5..], out _, out var decoded));
        Assert.Equal(gold.Frame.Speed, decoded.Speed);
    }

    [Theory]
    [InlineData(30, FlightKeys.None, true)]
    [InlineData(60, FlightKeys.None, false)]
    [InlineData(30, FlightKeys.Down, false)]
    public void FencesBrakeOrLiftDependingOnPilotIntent(byte speed, FlightKeys keys, bool brake)
    {
        var terrain = new Barrier { Continuous = true, Obstacle = new SphereStatic
            { Graphic = 0xABCD, Wall = true, Height = 10, Impassable = true } };
        var from = new JumpPoint(-20, 0, 4);
        var frame = new FlightFrame(new JumpPoint(-10, 0, 4), 4, speed, 0, 0, true, false);
        Assert.True(CreatureFlight.TryRoute(terrain, from, frame, keys, out var next, out bool landing));
        Assert.Equal(brake, landing);
        Assert.Equal(brake ? 2 : 7, next.Z);
        Assert.Equal(from.X, next.X);
        terrain.Obstacle.Height = 24;
        Assert.False(CreatureFlight.TryRoute(terrain, from, frame, FlightKeys.Down, out _, out _));
    }

    [Theory]
    [InlineData(false, 10, 0)]
    [InlineData(true, 10, 0)]
    [InlineData(false, 38, 38)]
    [InlineData(true, 54, 0)]
    public void LiftRequiresClearTravelBeyondTheLip(bool roof, int dx, int dy)
    {
        var terrain = new Barrier { Continuous = true, Obstacle = new SphereStatic
            { Graphic = 0xABCD, Wall = !roof, Roof = roof, Height = 10, Impassable = true } };
        var from = new JumpPoint(-20, 0, 4);
        var frame = new FlightFrame(new JumpPoint(from.X + dx, dy, 4), 4, 100, 0, 0, true, false);
        Assert.True(CreatureFlight.TryRoute(terrain, from, frame, FlightKeys.None, out var next, out _));
        Assert.True(next.Z > from.Z);
        terrain.Width = 2;
        Assert.False(CreatureFlight.TryRoute(terrain, from, frame, FlightKeys.None, out _, out _));
    }

    [Fact]
    public void HarnessSteersAroundAPostAndFitsUnderALintel()
    {
        var terrain = new Barrier();
        var from = new JumpPoint(-20, 6, 12);
        var frame = new FlightFrame(new JumpPoint(-7, 6, 12), 4, 60, 0, 0, true, false);
        Assert.True(CreatureFlight.TryRoute(terrain, from, frame, FlightKeys.None, out var next, out bool brake));
        Assert.False(brake);
        Assert.True(next.Y > from.Y);
        var low = new JumpPoint(-22, 0, 7);
        var end = new JumpPoint(22, 0, 7);
        Assert.True(CreatureFlight.Sweep(terrain, low, end, true, true, out _));
        Assert.False(CreatureFlight.Clear(terrain, low, end));
    }

    [Fact]
    public void MalasCaveFloorCarriesFlightUnderMountainButNotThroughCeiling()
    {
        var terrain = new Barrier { Mountain = true, Obstacle = new SphereStatic
            { Graphic = 0x53C, Z = -95, Surface = true } };
        var from = new JumpPoint(-22, 0, -80);
        var to = new JumpPoint(0, 0, -80);
        Assert.Equal(-95, CreatureFlight.Floor(terrain, to, -80));
        Assert.Equal(-95, CreatureFlight.Floor(terrain, to, -62));
        Assert.True(CreatureFlight.Sweep(terrain, from, to, true, true, out _));
        Assert.False(CreatureFlight.Clear(terrain, to, new JumpPoint(0, 0, -40)));
        terrain.Obstacle.Surface = false;
        Assert.False(CreatureFlight.Sweep(terrain, from, to, true, true, out _));
    }

    [Fact]
    public void FallPreservesClimbAndDriftUntilGravityBringsItDown()
    {
        var map = new Barrier { Width = 0 };
        var velocity = new BodyState { VX = SpherePhysics.One / 2, VY = -SpherePhysics.One / 4, VZ = SpherePhysics.ZToQ(2) };
        var fall = new CharacterFall(new JumpPoint(220, 1220, 300), 60, velocity);
        for (int i = 1; i <= 10; i++)
        {
            Assert.True(fall.Advance(map));
            Assert.Equal(220 + 22 * i, fall.Point.X);
            Assert.Equal(1220 - 11 * i, fall.Point.Y);
            double z = 300 + i * 4 - .5 * 9.8 * (70.0 / 9) * i * i / 100;
            Assert.InRange(System.Math.Abs(fall.Point.Z - z), 0, .51);
            Assert.True(FlightWire.TryDecode(FlightWire.Encode(1, fall.Frame)[5..], out _, out var frame));
            Assert.True(frame.Falling);
            Assert.Equal(FlightWire.MobileZLimit, frame.WorldPoint.Z);
        }
        for (int i = 0; i < 45 && !fall.Landed; i++) Assert.True(fall.Advance(map));
        Assert.True(fall.Landed);
        Assert.Equal(0, fall.Point.Z);
        Assert.True(fall.Drop > 300);
        var contact = FlightFrame.Impact(fall.Point, 4);
        Assert.True(FlightWire.TryDecode(FlightWire.Encode(1, contact)[5..], out _, out var decoded));
        Assert.True(decoded.Crash);
        Assert.False(decoded.ForcedLanding);
        Assert.False(decoded.Active);
    }

    [Fact]
    public void MidairCatchSkipsLaunchAndArrestsOnlyTheFall()
    {
        var velocity = new BodyState { VX = SpherePhysics.One / 2, VZ = -SpherePhysics.ZToQ(8) };
        var fall = new CharacterFall(new JumpPoint(220, 1220, 300), 60, velocity);
        var motion = CreatureFlight.Catch(fall, false);
        Assert.Equal(fall.Point, motion.Frame.Point);
        Assert.False(motion.Frame.Flapping);
        Assert.False(motion.Frame.Ballistic);
        Assert.Equal(velocity.VX, motion.Drop().VX);
        Assert.Equal(0, motion.Drop().VZ);
        var next = motion.Advance(FlightKeys.None);
        Assert.True(next.Point.X > fall.Point.X);
        Assert.Equal(fall.Point.Z, next.Point.Z);
    }

    [Theory]
    [InlineData(false, 123)]
    [InlineData(true, 245)]
    public void MidairCatchRespectsTheNewWingsSpeedCap(bool hermes, byte speed)
    {
        var fall = new CharacterFall(new JumpPoint(220, 1220, 300), 63, new BodyState { VX = 2 * SpherePhysics.One });
        var motion = CreatureFlight.Catch(fall, hermes);
        Assert.Equal(63, motion.Frame.HeadingStep);
        Assert.Equal(speed, motion.Frame.Speed);
    }

    [Fact]
    public void WallStopsDriftWithoutStoppingGravity()
    {
        var map = new Barrier { Continuous = true, Obstacle = new SphereStatic { Z = 0, Height = 80, Impassable = true } };
        var fall = new CharacterFall(new JumpPoint(-44, 0, 37), 60, new BodyState { VX = SpherePhysics.One });
        for (int i = 0; i < 20 && !fall.Landed; i++) Assert.True(fall.Advance(map));
        Assert.True(fall.Landed);
        Assert.True(fall.Point.TileX < 0);
        Assert.Equal(0, fall.Point.Z);
    }

    [Theory]
    [InlineData(-88, 0, 400)]
    [InlineData(0, 22, 400)]
    [InlineData(0, 22, 200)]
    [InlineData(100, 0, 400)]
    public void IcarianJumpReachesWorldAltitudeAndKeepsGait(int ground, int dx, int beat)
    {
        var terrain = new Barrier { Width = 0, Ground = ground };
        var start = new JumpPoint(220, 220, ground);
        var flight = CharacterFall.IcarianLaunch(start, 4, dx, 0, beat);
        int peak = ground;
        bool descending = false;
        for (int i = 0; i < 90 && !flight.Landed; ++i)
        {
            Assert.True(FlightWire.TryDecode(FlightWire.Encode(5, flight.Frame)[5..], out _, out var frame));
            Assert.True(frame.Ballistic);
            Assert.Equal(flight.Frame, frame);
            if (frame.Falling) descending = true;
            Assert.Equal(!descending, frame.Ascending);
            Assert.InRange(System.Math.Abs(frame.Point.X - start.X - dx * i * 100.0 / beat), 0, .51);
            peak = System.Math.Max(peak, frame.Point.Z);
            Assert.True(flight.Advance(terrain));
        }
        Assert.True(descending);
        Assert.True(flight.Landed);
        Assert.Equal(400, peak);
        Assert.Equal(ground, flight.Point.Z);
    }

    [Fact]
    public void IcarianFlightHitsACeilingAndFalls()
    {
        var terrain = new Barrier();
        var flight = CharacterFall.IcarianLaunch(new JumpPoint(0, 0, 0), 0, 0, 0, 400);
        Assert.True(flight.Advance(terrain));
        Assert.True(flight.Frame.Falling);
        Assert.InRange(flight.Point.Z, 0, 4);
        for (int i = 0; i < 8 && !flight.Landed; i++) Assert.True(flight.Advance(terrain));
        Assert.True(flight.Landed);
        Assert.Equal(0, flight.Point.Z);
    }

    private class Barrier : IJumpTerrain
    {
        public bool Continuous, Mountain;
        public int Ground;
        public int Width = 1;
        public SphereStatic Obstacle = new SphereStatic { Graphic = 0xABCD, Z = 20, Height = 5, Impassable = true };
        public bool GetLand(int x, int y, out int z, out bool impassable)
        {
            z = Mountain ? (x == 0 ? -49 : -90) : Ground;
            impassable = Mountain && x == 0;
            return true;
        }

        public bool TryGetJumpLandZ(int x, int y, out int z) { z = Mountain ? -90 : Ground; return !Mountain || x != 0; }
        public int GetStatics(int x, int y, SphereStatic[] buffer) => GetProjectileStatics(x, y, buffer);

        public int GetProjectileStatics(int x, int y, SphereStatic[] buffer)
        {
            if (x < 0 || x >= Width || !Continuous && y != 0) return 0;
            buffer[0] = Obstacle;
            return 1;
        }
    }
}
