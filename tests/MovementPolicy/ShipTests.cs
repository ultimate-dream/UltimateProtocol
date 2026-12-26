using System;
using Uohd.Ships;
using Xunit;

public class ShipTests
{
    [Theory]
    [InlineData(0, 35)]
    [InlineData(4, 35)]
    [InlineData(8, 32)]
    [InlineData(12, 32)]
    [InlineData(16, 30)]
    [InlineData(20, 30)]
    public void SailSettingsSetHullPaceAcrossTileBoundaries(int northID, int full)
    {
        foreach (var (setting, tenths) in new[]
        {
            (SailSetting.Slow, 10), (SailSetting.Cruise, 20), (SailSetting.Full, full)
        })
        {
            var previous = new ShipFrame { X = ShipFrame.Tile / 2 - 100, Heading = 450 };
            var next = previous;
            next.Advance(ManualHelm.Throttle(setting, northID), 0, 0, out int dx, out int dy);
            Assert.Equal(1, dx);
            Assert.Equal(tenths, ManualHelm.GroundSpeed(previous, next, dx, dy, out var motion));
            Assert.Equal(ShipMotion.Ahead, motion);
        }
    }

    [Theory]
    [InlineData(0, 0, 0, ShipMotion.Stopped)]
    [InlineData(0, 0, 45, ShipMotion.Turning)]
    [InlineData(1, 0, 45, ShipMotion.Ahead)]
    [InlineData(-1, 0, 45, ShipMotion.Astern)]
    [InlineData(0, -1, 45, ShipMotion.Port)]
    [InlineData(0, 1, 45, ShipMotion.Starboard)]
    public void MotionUsesCommittedDisplacementRelativeToTheBow(int thrust, int side, int yaw, ShipMotion expected)
    {
        var previous = new ShipFrame { Heading = 2610 };
        var next = previous;
        next.Advance(thrust, side, yaw, out int dx, out int dy);
        int speed = ManualHelm.GroundSpeed(previous, next, dx, dy, out var motion);
        Assert.Equal(expected, motion);
        Assert.Equal(thrust == 0 && side == 0 ? 0 : 20, speed);
    }

    [Fact]
    public void SailInstrumentsAreOptInAndValidateTheExtendedManifest()
    {
        var s = new ShipSnapshot
        {
            Boat = 2, Tiller = 8, Flags = ShipFlags.Active, Sail = SailSetting.Full, Speed = 32, Motion = ShipMotion.Port
        };
        for (uint i = 0; i < ShipSnapshot.MaxMembers; i++) s.Members.Add(i + 1);
        var old = ShipClientMath.TryDecodeSnapshot(s.Encode()[5..]);
        Assert.False(old.HasSailTelemetry);
        Assert.Equal(SailSetting.Cruise, old.Sail);
        Assert.Equal(s.Members, old.Members);
        s.HasSailTelemetry = true;
        var bytes = s.Encode();
        var decoded = ShipClientMath.TryDecodeSnapshot(bytes[5..]);
        Assert.True(decoded.HasSailTelemetry);
        Assert.Equal(SailSetting.Full, decoded.Sail);
        Assert.Equal(32, decoded.Speed);
        Assert.Equal(ShipMotion.Port, decoded.Motion);
        Assert.Equal(s.Members, decoded.Members);
        Assert.Null(ShipSnapshot.Decode(bytes[5..^3]));
        bytes[34] = 6;
        Assert.Null(ShipSnapshot.Decode(bytes[5..]));
        bytes[34] = (byte)ShipMotion.Port;
        bytes[32] = 3;
        Assert.Null(ShipSnapshot.Decode(bytes[5..]));
        Assert.False(ShipSnapshot.Valid(Helm.SetSail, 3));
        Assert.False(ShipSnapshot.Valid(Helm.SetSail, -1));
        Assert.False(ShipSnapshot.Valid(Helm.Instruments, 1));
        Assert.True(ShipSnapshot.Valid(Helm.Instruments, 0));
    }

    [Fact]
    public void AManualRudderTapSumsToOneTurnStepAndDecaysToRest()
    {
        var helm = new ManualHelm();
        var frame = new ShipFrame { Heading = 3590 };
        int Step(int turn) => helm.Advance(ref frame, 0, 0, turn, false, out _, out _);
        Assert.Equal(21, Step(ShipFrame.TurnStep));
        Assert.True(helm.Turning);
        Assert.Equal(15, Step(0));
        Assert.Equal(9, Step(0));
        Assert.False(helm.Turning);
        Assert.Equal(35, frame.Heading);
        Assert.Equal(0, Step(0));
        Assert.Equal(0, frame.X);
        Assert.Equal(0, frame.Y);
    }

    [Fact]
    public void TakingOverAnExistingCoursePreservesCruisingSpeed()
    {
        var frame = new ShipFrame { Heading = 900 };
        var helm = new ManualHelm(frame.Heading, 1, 0);
        helm.Advance(ref frame, 1, 0, 0, false, out _, out _);
        Assert.Equal((int)Math.Round(ShipFrame.Tile / (double)ShipFrame.StepsPerTile), frame.X);
        Assert.Equal(0, frame.Y);
    }

    [Fact]
    public void AimingSettlesAtTheBearingAndMomentumTrailsTheBow()
    {
        var helm = new ManualHelm();
        var frame = new ShipFrame();
        for (int i = 0; i < 10; i++) helm.Advance(ref frame, 1, 0, 0, false, out _, out _);
        int before = frame.X;
        int yaw = helm.Advance(ref frame, 1, 0, 45, true, out int dx, out _);
        double east = (frame.X - before) / (double)ShipFrame.Tile + dx;
        Assert.InRange(east, .001, Math.Sin(yaw * Math.PI / 1800) / ShipFrame.StepsPerTile - .0001);
        for (int i = 0; i < 10; i++)
        {
            helm.Advance(ref frame, 1, 0, 47 - frame.Heading, true, out _, out _);
            Assert.InRange(frame.Heading, 0, 47);
        }
        Assert.Equal(47, frame.Heading);
        Assert.False(helm.Turning);
        var stop = frame;
        helm.Advance(ref frame, 0, 0, 0, false, out _, out _);
        Assert.Equal(stop, frame);
    }

    [Fact]
    public void ShipNamesAreBoundedAndDoNotReplaceMovementState()
    {
        var fleet = new Fleet();
        fleet.Receive(new ShipSnapshot { Flags = ShipFlags.Enabled });
        fleet.Receive(new ShipSnapshot { Flags = ShipFlags.Active, Boat = 2, Tiller = 8, Pilot = 7 });
        var reply = new ShipSnapshot { Flags = ShipFlags.Name, Tiller = 8, ShipName = new string('A', 39) + "🚢" };
        var bytes = reply.Encode();
        var decoded = ShipSnapshot.Decode(bytes[5..]);
        Assert.Equal(new string('A', 39), decoded.ShipName);
        Assert.Equal(8u, decoded.Tiller);
        Assert.Null(ShipSnapshot.Decode(bytes[5..^1]));
        fleet.Receive(decoded);
        Assert.True(fleet.Piloting);
        Assert.True(fleet.Enabled);
    }

    private sealed class Fleet : ShipClientFleet<ShipClientTrack>
    {
        public uint Clock;
        public int Handoffs;
        protected override uint PlayerSerial => 7;
        protected override uint Now => Clock;
        protected override void FinishMovement(uint boat) => Handoffs++;
        protected override void UpdateHelm(ShipSnapshot state, bool pilot, bool aboard) { }
        protected override void CloseHelm(uint tiller) { }
        public (int X, int Y, int Z)? Walk;
        public Helm Sent;
        public int Value;
        protected override void WalkToDeck(int x, int y, int z) => Walk = (x, y, z);
        protected override void SendControl(Helm op, uint tiller, int value) => (Sent, Value) = (op, value);
        public uint BoatOf(uint id) => FindMember(id)?.State.Boat ?? 0;
        public void Expire() => ExpireTracks(Clock);
    }

    [Fact]
    public void ReverseThrustKeepsTheRudderIndependent()
    {
        var fleet = new Fleet();
        fleet.Receive(new() { Flags = ShipFlags.Enabled });
        fleet.Receive(new() { Boat = 1, Tiller = 2, Pilot = 7, Flags = ShipFlags.Active });
        fleet.ControlKeys(false, true, 0);
        Assert.Equal((Helm.Manual, 1), (fleet.Sent, fleet.Value));
        fleet.ControlKeys(false, true, -1);
        Assert.Equal((Helm.Manual, 0), (fleet.Sent, fleet.Value));
        fleet.ControlKeys(false, true, 1);
        Assert.Equal((Helm.Manual, 2), (fleet.Sent, fleet.Value));
        fleet.ControlKeys(false, false, 0);
        Assert.Equal((Helm.Manual, 4), (fleet.Sent, fleet.Value));
    }

    [Fact]
    public void OppositeKeyWinsWhenBothKeysOverlap()
    {
        var fleet = new Fleet();
        fleet.Receive(new() { Flags = ShipFlags.Enabled });
        fleet.Receive(new() { Boat = 1, Tiller = 2, Pilot = 7, Flags = ShipFlags.Active });
        fleet.ControlKeys(true, false, 0);
        Assert.Equal(7, fleet.Value);
        fleet.ControlKeys(true, true, 0);
        Assert.Equal(1, fleet.Value);
        fleet.Clock += 200;
        fleet.ControlKeys(true, true, 0);
        Assert.Equal(1, fleet.Value);
        fleet.ControlKeys(false, false, 0);
        Assert.Equal((Helm.Manual, 4), (fleet.Sent, fleet.Value));
    }

    [Fact]
    public void DeckClickWaitsForReleaseAndFollowsTheHull()
    {
        var fleet = new Fleet();
        fleet.Receive(new() { Flags = ShipFlags.Enabled });
        fleet.Receive(new() { Boat = 1, Tiller = 2, Pilot = 7, X = 100, Y = 100, Flags = ShipFlags.Active });
        Assert.False(fleet.LeaveForDeck(3, 101, 102, 4));
        Assert.True(fleet.LeaveForDeck(1, 101, 102, 4));
        fleet.Control(1, 0);
        Assert.Equal(Helm.Stand, fleet.Sent);
        Assert.Null(fleet.Walk);
        fleet.Receive(new() { Boat = 1, Tiller = 2, Members = { 7 }, X = 101, Y = 100, Facing = 1, Flags = ShipFlags.Active });
        Assert.Equal((99, 101, 4), fleet.Walk.Value);
    }

    [Fact]
    public void ClientFleetKeepsPolicyAcrossMapsAndDropsItOnLogout()
    {
        var fleet = new Fleet();
        var state = new ShipSnapshot { Boat = 1, Tiller = 2, Pilot = 7, Flags = ShipFlags.Active };
        fleet.Receive(state);
        Assert.False(fleet.Piloting);
        fleet.Receive(new() { Flags = ShipFlags.Enabled });
        fleet.Receive(state);
        fleet.Receive(state);
        Assert.Equal(1, fleet.Handoffs);
        Assert.True(fleet.Piloting);
        fleet.ClearTracks();
        Assert.True(fleet.Available && fleet.Enabled);
        Assert.False(fleet.Piloting || fleet.SailingView);
        fleet.Receive(state);
        Assert.True(fleet.Piloting);
        fleet.Receive(new() { Boat = 1, Tiller = 2, Flags = ShipFlags.Active });
        Assert.False(fleet.Piloting);
        Assert.Equal(0u, fleet.BoatOf(7));
        fleet.Clear();
        Assert.False(fleet.Available || fleet.Enabled || fleet.SailingView);
    }

    [Fact]
    public void ExpiringAnOlderShipPreservesReassignedMembersAcrossTickWrap()
    {
        var fleet = new Fleet { Clock = uint.MaxValue - 10 };
        fleet.Receive(new() { Flags = ShipFlags.Enabled });
        fleet.Receive(new() { Boat = 1, Tiller = 2, Pilot = 7, Members = { 8 }, Flags = ShipFlags.Active });
        fleet.Clock = 50;
        fleet.Receive(new() { Boat = 3, Tiller = 4, Members = { 8 }, Flags = ShipFlags.Active });
        fleet.Clock = ShipClientTrack.ExpireMs;
        fleet.Expire();
        Assert.False(fleet.Tracks(1) || fleet.Piloting);
        Assert.Equal(3u, fleet.BoatOf(8));
        fleet.Receive(new() { Boat = 3 });
        Assert.False(fleet.SailingView);
        Assert.Equal(0u, fleet.BoatOf(8));
    }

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
    public void ShoreOverlapMeasuresFractionalCoverageWithinOneTile()
    {
        var hull = new ShipHull();
        hull.Place(4, -4, 0, 0, 0);
        Assert.Equal(1, hull.OverlapArea(1, 0), 10);
        Assert.Equal(0, hull.OverlapArea(2, 0), 10);
        hull.Place(4, -4, -.1, 0, 0);
        Assert.Equal(1, hull.Right(0));
        Assert.Equal(.9, hull.OverlapArea(1, 0), 10);
        Assert.Equal(.1, hull.OverlapArea(-2, 0), 10);
    }

    [Theory]
    [InlineData(4, -4)]
    [InlineData(4, -5)]
    [InlineData(5, -5)]
    public void TileOverlapPreservesHullAreaAcrossHeadingsAndOffsets(int hold, int tiller)
    {
        var hull = new ShipHull();
        double Area()
        {
            double sum = 0;
            for (int y = -ShipHull.Radius; y <= ShipHull.Radius; ++y)
            {
                for (int x = hull.Left(y); x <= hull.Right(y); ++x)
                {
                    double area = hull.OverlapArea(x, y);
                    Assert.InRange(area, 0, 1 + 1e-12);
                    sum += area;
                }
            }
            return sum;
        }

        hull.Place(hold, tiller, 0, 0, 0);
        double expected = Area();
        for (int heading = 0; heading < 3600; heading += ShipFrame.TurnStep)
        {
            hull.Place(hold, tiller, -.63, .27, heading);
            Assert.Equal(expected, Area(), 9);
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

    [Theory]
    [InlineData(3590, 35, 1)]
    [InlineData(35, 3590, -1)]
    public void ClientTrackEasesSteeringAcrossNorthAndExpires(ushort start, ushort end, int sign)
    {
        var track = new ShipClientTrack();
        track.Accept(new ShipSnapshot { Boat = 1, X = 100, Y = 100, Heading = start, Flags = ShipFlags.Active | ShipFlags.Moving }, 1000);
        var s0 = track.Evaluate(100, 100, 0, 1000, 22, 22);
        Assert.Equal(0, s0.SteeringStep);
        Assert.Equal(0, s0.ShiftPxX);
        Assert.Equal(0, s0.ShiftPxY);

        track.Accept(new ShipSnapshot { Boat = 1, X = 100, Y = 100, Heading = end, Flags = ShipFlags.Active | ShipFlags.Moving }, 1000);
        var mid = track.Evaluate(100, 100, 0, 1060, 22, 22);
        Assert.InRange(sign * mid.SteeringStep, 1, ShipClientTrack.FullLock - 1);
        Assert.False(track.IsExpired(1000 + ShipClientTrack.ExpireMs));
        Assert.True(track.IsExpired(1000 + ShipClientTrack.ExpireMs + 1));

        var settled = track.Evaluate(100, 100, 0, 2000, 22, 22);
        Assert.Equal(0, settled.SteeringStep);
    }

    [Theory]
    [InlineData(22, 11)]
    [InlineData(11, 6)]
    public void ClientTrackProjectsBeforeRounding(int halfHeight, int expectedY)
    {
        var track = new ShipClientTrack();
        track.Accept(new ShipSnapshot { Boat = 1, X = 100, Y = 100, OffsetX = 22528 }, 500);
        var sample = track.Evaluate(100, 100, 0, 500, 22, halfHeight);
        Assert.Equal(11, sample.ShiftPxX);
        Assert.Equal(expectedY, sample.ShiftPxY);
    }

    [Fact]
    public void ClientTrackInterpolatesSnapsAndComputesIsometricShift()
    {
        var track = new ShipClientTrack();
        track.Accept(new ShipSnapshot { Boat = 1, X = 100, Y = 100, OffsetX = 0, OffsetY = 0, Heading = 0, Flags = ShipFlags.Active }, 500);
        track.Accept(new ShipSnapshot { Boat = 1, X = 100, Y = 100, OffsetX = 22528, OffsetY = -22528, Heading = 0, Flags = ShipFlags.Active }, 500);
        var half = track.Evaluate(100, 100, 0, 500 + ShipFrame.TickMs / 2, 22, 22);
        Assert.Equal(0.25f, half.PoseX - 100.5f, 4);
        Assert.Equal(-0.25f, half.PoseY - 100.5f, 4);
        Assert.Equal(11, half.ShiftPxX);
        Assert.Equal(0, half.ShiftPxY);

        // Large jump (> 1 tile) snaps immediately.
        track.Accept(new ShipSnapshot { Boat = 1, X = 110, Y = 120, OffsetX = 0, OffsetY = 0, Heading = 900, Flags = ShipFlags.Active }, 700);
        var snapped = track.Evaluate(110, 120, 1, 700, 22, 22);
        Assert.Equal(110.5f, snapped.PoseX, 5);
        Assert.Equal(120.5f, snapped.PoseY, 5);
        Assert.Equal(0f, snapped.YawRad, 5);
    }

    [Fact]
    public void ClientMathHandlesFramesDeckLocalControlsCompassGraphicsAndSnapshots()
    {
        var snap = new ShipSnapshot
        {
            Boat = 0x40000001, Tiller = 0x40000002, Pilot = 7, X = 100, Y = 200,
            Heading = 450, OffsetX = 1000, OffsetY = -2000, Facing = 1, Flags = ShipFlags.Active
        };
        var passengerFrame = ShipClientMath.BuildEntityFrame(snap, false, 100, 204, 3);
        var pilotFrame = ShipClientMath.BuildEntityFrame(snap, true, 100, 204, 3);
        var local = WorldPose.FromTile(100, 200, 0);
        Assert.NotEqual(passengerFrame.Resolve(local), pilotFrame.Resolve(local));
        Assert.Equal(default(EntityFrame), ShipClientMath.BuildEntityFrame(null, false, 0, 0, 0));

        float x = 102f, y = 203f;
        ShipClientMath.ToDeckLocal(100, 200, 0, ref x, ref y);
        Assert.Equal((2f, 3f), (x, y));
        x = 102f; y = 203f;
        ShipClientMath.ToDeckLocal(100, 200, 1, ref x, ref y);
        Assert.Equal((3f, -2f), (x, y));
        x = 102f; y = 203f;
        ShipClientMath.ToDeckLocal(100, 200, 2, ref x, ref y);
        Assert.Equal((-2f, -3f), (x, y));
        x = 102f; y = 203f;
        ShipClientMath.ToDeckLocal(100, 200, 3, ref x, ref y);
        Assert.Equal((-3f, 2f), (x, y));

        Helm lastOp = Helm.Stop;
        int lastVal = 0;
        uint lastTicks = 0;
        Assert.False(ShipClientMath.TryBuildControl(0, 0, -1, 100, ref lastOp, ref lastVal, ref lastTicks, out _, out _));
        Assert.True(ShipClientMath.TryBuildControl(1, 1, -1, 100, ref lastOp, ref lastVal, ref lastTicks, out var op, out int val));
        Assert.Equal(Helm.Manual, op);
        Assert.Equal(8, val);
        Assert.False(ShipClientMath.TryBuildControl(1, 1, -1, 299, ref lastOp, ref lastVal, ref lastTicks, out _, out _));
        Assert.True(ShipClientMath.TryBuildControl(1, 1, -1, 300, ref lastOp, ref lastVal, ref lastTicks, out _, out _));
        Assert.True(ShipClientMath.TryBuildControl(1, -1, -1, 349, ref lastOp, ref lastVal, ref lastTicks, out _, out _));
        Assert.False(ShipClientMath.TryBuildControl(1, -1, -1, 350, ref lastOp, ref lastVal, ref lastTicks, out op, out val));
        Assert.Equal(6, val);
        Assert.True(ShipClientMath.TryBuildControl(0, 0, 900, 360, ref lastOp, ref lastVal, ref lastTicks, out op, out val));
        Assert.Equal(Helm.Aim, op);
        Assert.Equal(900, val);
        Assert.True(ShipClientMath.TryBuildControl(0, 0, -1, 370, ref lastOp, ref lastVal, ref lastTicks, out op, out val));
        Assert.Equal(Helm.Manual, op);
        Assert.Equal(4, val);
        Assert.False(ShipClientMath.TryBuildControl(0, 0, -1, 600, ref lastOp, ref lastVal, ref lastTicks, out _, out _));

        Assert.Equal(900, ShipClientMath.AimHeadingFromMapDelta(10, 0));
        Assert.Equal(-Math.PI / 2, ShipClientMath.HeadingToCompassAngle(900), 5);
        Assert.True(ShipClientMath.TryGetStandardCompassAngle(0x3E4E, out float angle) && angle == 0f);
        Assert.False(ShipClientMath.TryGetStandardCompassAngle(0x1234, out _));
        Assert.True(ShipClientMath.IsHelmGraphic(0x3E4E) && !ShipClientMath.IsHelmGraphic(0x3EBC));
        Assert.True(ShipClientMath.IsRudderGraphic(0x3EBC) && !ShipClientMath.IsRudderGraphic(0x3E4E));

        Assert.Null(ShipClientMath.TryDecodeSnapshot(null));
        Assert.Null(ShipClientMath.TryDecodeSnapshot(new byte[ShipClientMath.MaxSnapshotPayloadBytes + 1]));
        var bytes = snap.Encode();
        var decoded = ShipClientMath.TryDecodeSnapshot(bytes[5..]);
        Assert.NotNull(decoded);
        Assert.Equal(snap.Boat, decoded.Boat);
    }
}
