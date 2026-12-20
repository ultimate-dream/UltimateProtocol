using Uohd.WorldModels;
using Xunit;

public class FurniturePlacementTests
{
    // ------------------------------------------------------------------ beds against end walls
    // Cases of ClassicUO's WorldModelFurnitureJoinTests: a two-piece frame measured from its seam.

    private static ClearanceInterval Frame(params float[] extents)
    {
        var c = ClearanceInterval.Open;
        foreach (float at in extents) c = c.IncludeExtent(at);
        return c;
    }

    private static ClearanceInterval Wall(ClearanceInterval c, int origin, float start = 17, float end = 22) =>
        c.WithBedWall(origin + start).WithBedWall(origin + end);

    [Theory]
    [InlineData(-44, 4.5f)]
    [InlineData(0, -8.5f)]
    [InlineData(22, 0f)]
    public void BedClearsInsideFaceOfEndWall(int wallOrigin, float expected)
    {
        var frame = Frame(-22 - 4, -22 + 22, 0, 25);
        Assert.Equal(-26f, frame.Start);
        Assert.Equal(25f, frame.End);
        Assert.Equal(expected, FurniturePlacement.BedShift(Wall(frame, wallOrigin)));
    }

    [Fact]
    public void ShortRoomBalancesHeadAndFootAcrossBothHalves()
    {
        var c = Wall(Wall(Frame(-26, 24, -24, 27), 0), -44);
        Assert.Equal(-22f, c.Near);
        Assert.Equal(17f, c.Far);
        Assert.Equal(-3f, FurniturePlacement.BedShift(c));
    }

    [Fact]
    public void WallsInsideTheMiddleTileAreIgnored()
    {
        var c = Frame(-26, 26).WithBedWall(-11).WithBedWall(11).WithBedWall(0);
        Assert.Equal(float.NegativeInfinity, c.Near);
        Assert.Equal(float.PositiveInfinity, c.Far);
        Assert.Equal(0f, FurniturePlacement.BedShift(c));
    }

    [Fact]
    public void EndWallsBlockOnlyWhereTheyOverlapTheFrame()
    {
        Assert.True(FurniturePlacement.BlocksVertically(0, 20, 0, 6));
        Assert.False(FurniturePlacement.BlocksVertically(-20, 20, 0, 6));
        Assert.False(FurniturePlacement.BlocksVertically(6, 20, 0, 6));
        Assert.True(FurniturePlacement.BlocksVertically(5, 20, 0, 6));
    }

    // ------------------------------------------------------------------ spinning wheels
    // Cases of ClassicUO's WorldModelWheelPlacementTests.

    private static Bounds3 Wheel(bool alongX, float start, float end)
    {
        // The rim spans start..end at Z 13 and 0; the stand 2..17 lies inside it.
        var b = Bounds3.Empty;
        b = alongX ? b.Include(start, 0, 13).Include(end, 0, 0) : b.Include(0, start, 13).Include(0, end, 0);
        return alongX ? b.Include(2, 0, 13).Include(17, 0, 0) : b.Include(0, 2, 13).Include(0, 17, 0);
    }

    [Theory]
    [InlineData(false, -9.2f, 24f, -22, 9.7f)] // Britain tailor, north wall
    [InlineData(true, -9.2f, 24f, -22, 9.7f)]
    [InlineData(false, -2f, 31.2f, 0, -14.7f)] // reverse facing, south wall
    public void AllFramesAndStandMoveTogether(bool alongX, float start, float end, int origin, float shift)
    {
        var bounds = Wheel(alongX, start, end);
        Assert.Equal(alongX, bounds.AlongX);
        var fit = FurniturePlacement.WheelFit(bounds, ClearanceInterval.Open.WithWheelWall(origin + 17, origin + 22));
        Assert.Equal(1f, fit.Scale);
        Assert.Equal(shift, alongX ? fit.OffsetX : fit.OffsetY, 4);
        Assert.Equal(0f, alongX ? fit.OffsetY : fit.OffsetX);
        Assert.Equal(0f, fit.OffsetZ);
    }

    [Fact]
    public void FreeStandingWheelKeepsItsMesh()
    {
        var bounds = Wheel(true, -9.2f, 24);
        Assert.True(FurniturePlacement.WheelFit(bounds, ClearanceInterval.Open.WithWheelWall(22 + 17, 22 + 22)).IsIdentity);
        Assert.True(FurniturePlacement.WheelFit(bounds, ClearanceInterval.Open).IsIdentity);
        Assert.True(FurniturePlacement.BlocksVertically(0, 20, bounds.MinZ, bounds.MaxZ));
        Assert.False(FurniturePlacement.BlocksVertically(13, 20, bounds.MinZ, bounds.MaxZ));
        Assert.False(FurniturePlacement.BlocksVertically(-20, 20, bounds.MinZ, bounds.MaxZ));
    }

    [Fact]
    public void AdjacentMapAndServerWheelsHaveSeparateFootprints()
    {
        var wheel = Wheel(false, -8.96875f, 24);
        var first = FurniturePlacement.WheelFit(wheel, ClearanceInterval.Open.WithWheelWall(-5, 0).WithAdjacentWheel(0));
        var second = FurniturePlacement.WheelFit(wheel, ClearanceInterval.Open.WithAdjacentWheel(0));
        Assert.Equal(first, second);
        Assert.True(first.Scale < 1);
        float nearEdge = -8.96875f * first.Scale + first.OffsetY;
        float farEdge = 24 * second.Scale + second.OffsetY;
        Assert.Equal(.5f, nearEdge, 4);
        Assert.Equal(1f, 22 + nearEdge - farEdge, 4);
        // A scaled wheel is centred across its tile.
        Assert.Equal((1 - first.Scale) * 11, first.OffsetX, 4);
    }

    [Fact]
    public void NarrowAlcoveFitsBothSidesAndKeepsFeetOnFloor()
    {
        var wheel = Wheel(false, -9.2f, 24);
        var c = ClearanceInterval.Open.WithWheelWall(-22 + 17, -22 + 22).WithWheelWall(17, 22);
        Assert.Equal(.5f, c.Near);
        Assert.Equal(16.5f, c.Far);
        var fit = FurniturePlacement.WheelFit(wheel, c);
        Assert.Equal(.5f, -9.2f * fit.Scale + fit.OffsetY, 4);
        Assert.Equal(16.5f, 24 * fit.Scale + fit.OffsetY, 4);
        Assert.Equal(0f, fit.OffsetZ);
    }

    [Fact]
    public void NoRoomOrNoExtentLeavesTheWheelAlone()
    {
        var wheel = Wheel(false, -9.2f, 24);
        var closed = new ClearanceInterval(0, 0, 5, 5);
        Assert.True(FurniturePlacement.WheelFit(wheel, closed).IsIdentity);
        var flat = Bounds3.Empty.Include(3, 3, 0);
        Assert.True(FurniturePlacement.WheelFit(flat, ClearanceInterval.Open.WithWheelWall(17, 22)).IsIdentity);
        Assert.True(Bounds3.Empty.IsEmpty);
        Assert.False(flat.IsEmpty);
    }

    // ------------------------------------------------------------------ bed pieces

    [Theory]
    [InlineData(0x0A5A, 0x0A5B, -1)]
    [InlineData(0x0A5B, 0x0A5A, 1)]
    [InlineData(0x0A64, 0x0A65, 1)]
    [InlineData(0x0A65, 0x0A64, -1)]
    public void AmbiguousPairsTransposeOnlyForUnambiguousXEvidence(int graphic, int mate, int step)
    {
        Assert.True(FurniturePlacement.TryGetAmbiguousBedMate((ushort)graphic, out ushort m, out int s));
        Assert.Equal(mate, m);
        Assert.Equal(step, s);
        Assert.True(FurniturePlacement.ShouldTransposeBed((ushort)graphic, true, false));
        Assert.False(FurniturePlacement.ShouldTransposeBed((ushort)graphic, false, false));
        Assert.False(FurniturePlacement.ShouldTransposeBed((ushort)graphic, true, true));  // both: keep the sprite's axis
        Assert.False(FurniturePlacement.ShouldTransposeBed((ushort)graphic, false, true));
        Assert.False(FurniturePlacement.ShouldTransposeBed((ushort)graphic, true, false, true)); // X mate paired along Y
    }

    [Theory]
    [InlineData(0x0A5D)]
    [InlineData(0x0A7B)]
    [InlineData(0x0B4E)]
    public void OtherGraphicsAreNeverTransposed(int graphic)
    {
        Assert.False(FurniturePlacement.TryGetAmbiguousBedMate((ushort)graphic, out ushort mate, out int step));
        Assert.Equal(0, mate);
        Assert.Equal(0, step);
        Assert.False(FurniturePlacement.ShouldTransposeBed((ushort)graphic, true, false));
    }

    [Fact]
    public void ThePillowlessHeadDropsOnlyOnACompleteLowerFrame()
    {
        int mask = 0;
        foreach (int piece in new[] { 0x0A7C, 0x0A79, 0x0A78 })
            mask |= FurniturePlacement.LowerMateBit(0x0A7B, 10, (ushort)piece, 9);
        Assert.Equal(7, mask);
        Assert.Equal(-1, FurniturePlacement.LowerMateDrop(mask));
        Assert.Equal(0, FurniturePlacement.LowerMateDrop(3));
        Assert.Equal(0, FurniturePlacement.LowerMateBit(0x0A7B, 10, 0x0A7C, 10)); // same height
        Assert.Equal(0, FurniturePlacement.LowerMateBit(0x0A7D, 10, 0x0A7C, 9));  // not the pillowless head
        Assert.Equal(0, FurniturePlacement.LowerMateBit(0x0A7B, 10, 0x0A7D, 9));

        Assert.True(FurniturePlacement.TryGetQuiltSeamCorrection(0x0A7B, out float dy, out float dz));
        Assert.Equal(-0.08f, dy);
        Assert.Equal(-0.048f, dz);
        Assert.False(FurniturePlacement.TryGetQuiltSeamCorrection(0x0A7C, out dy, out dz));
        Assert.Equal(0f, dy);
    }

    [Fact]
    public void PiecesOfOneBedShareACentre()
    {
        // A single bed along X: head 0x0A5D at (100,100), foot at (101,100); centre offsets +11 / -11.
        FurniturePlacement.BedCenter(100, 100, 0, 0, 11, 0, out float hx, out float hy);
        FurniturePlacement.BedCenter(101, 100, 0, 0, -11, 0, out float fx, out float fy);
        Assert.Equal(100.5f, hx);
        Assert.Equal(100f, hy);
        Assert.True(FurniturePlacement.SameBed(hx, hy, 5, fx, fy, 6));
        Assert.False(FurniturePlacement.SameBed(hx, hy, 5, fx, fy, 7));
        Assert.True(FurniturePlacement.SameBed(hx, hy, 5, hx + 0.14f, hy - 0.14f, 5));
        Assert.False(FurniturePlacement.SameBed(hx, hy, 5, hx + 0.2f, hy, 5));
        FurniturePlacement.BedCenter(101, 100, 4, 0, -11, 0, out fx, out fy); // moved four units
        Assert.False(FurniturePlacement.SameBed(hx, hy, 5, fx, fy, 5));
    }

    // ------------------------------------------------------------------ bed edges (ClassicUO BedPoseTests)

    [Theory]
    [InlineData(0, 18, true)]
    [InlineData(11, -23, true)]
    [InlineData(12, 18, false)] // past this component: the next one's segment
    [InlineData(0, 7, false)]   // on the bed's own tile
    public void BesideALongSide(int length, int side, bool expected)
    {
        Assert.Equal(expected, FurniturePlacement.IsBesideBed(length, side));
    }

    [Theory]
    [InlineData(17, 0, true, true)]
    [InlineData(23, -10, true, true)]
    [InlineData(17, 12, true, false)]
    [InlineData(5, 0, true, false)]
    [InlineData(17, 0, false, false)] // headboard piece rejected
    public void AtTheFoot(int length, int side, bool isFootPiece, bool expected)
    {
        Assert.Equal(expected, FurniturePlacement.IsAtBedFoot(length, side, isFootPiece));
    }

    [Theory]
    [InlineData(true, false, -18, 8)]
    [InlineData(true, false, 18, 0)]
    [InlineData(false, false, -18, 4)]
    [InlineData(false, false, 18, 12)]
    [InlineData(true, true, 0, 12)]
    [InlineData(false, true, 0, 0)]
    public void BedwardFacingPointsAtTheBed(bool alongX, bool atFoot, int side, int expected)
    {
        Assert.Equal(expected, FurniturePlacement.BedwardFacing(alongX, atFoot, side));
    }

    [Theory]
    [InlineData(8, 8, true)]
    [InlineData(5, 8, true)]
    [InlineData(11, 8, true)]
    [InlineData(4, 8, false)]
    [InlineData(0, 8, false)]
    [InlineData(15, 1, true)]
    public void FacesTowardWithinThreeHeadings(int facing, int target, bool expected)
    {
        Assert.Equal(expected, FurniturePlacement.FacesToward((byte)facing, (byte)target));
    }

    [Theory]
    [InlineData(6.5f, 3.1f)]
    [InlineData(3.5f, 0.1f)]
    [InlineData(2.5f, 0f)]
    public void SitAnchorRestsOnTheFloorUnderLowMattresses(float mattress, float expected)
    {
        Assert.Equal(expected, FurniturePlacement.SitAnchorHeight(mattress), 3);
    }

    [Theory]
    [InlineData(0, 7)]
    [InlineData(10, 10)]
    [InlineData(11, 11)]
    [InlineData(22, 15)]
    public void SeatLengthFollowsTheApproachNearTheMiddle(int approach, float expected)
    {
        Assert.Equal(expected, FurniturePlacement.BedSeatLength(11, approach));
        Assert.Equal(expected, 22 + FurniturePlacement.BedSeatLength(-11, approach - 22));
    }

    private static BedContactInput Near(int dx, int dy, byte heading, bool alongX = true, bool foot = false,
        int dz = 0, bool pressed = true, bool negative = false, bool positive = false) =>
        new BedContactInput(dx, dy, dz, alongX, foot, heading, pressed, negative, positive);

    [Fact]
    public void SittingOnALongSideFacesAwayFromTheBed()
    {
        // North of an east-west bed, facing south into it.
        var contact = FurniturePlacement.ResolveBedContact(Near(0, -18, 8));
        Assert.Equal(BedContactKind.Side, contact.Kind);
        Assert.True(contact.IsSitting);
        Assert.Equal(0, contact.Facing);
        Assert.Equal(-1, contact.Side);
        contact = FurniturePlacement.ResolveBedContact(Near(-18, 3, 4, alongX: false));
        Assert.Equal(BedContactKind.Side, contact.Kind);
        Assert.Equal(12, contact.Facing);
    }

    [Fact]
    public void SittingAtTheFootOfAFootPiece()
    {
        var contact = FurniturePlacement.ResolveBedContact(Near(17, 0, 12, foot: true));
        Assert.Equal(BedContactKind.Foot, contact.Kind);
        Assert.True(contact.OnFoot);
        Assert.Equal(4, contact.Facing);
        Assert.Equal(BedContactKind.None, FurniturePlacement.ResolveBedContact(Near(17, 0, 12)).Kind);
        Assert.Equal(BedContactKind.None, FurniturePlacement.ResolveBedContact(Near(17, 0, 4, foot: true)).Kind);
    }

    [Fact]
    public void NoSeatWithoutContactFacingOrHeight()
    {
        Assert.False(FurniturePlacement.ResolveBedContact(Near(0, -18, 8, pressed: false)).IsSitting);
        Assert.False(FurniturePlacement.ResolveBedContact(Near(0, -18, 4)).IsSitting);    // walking along it
        Assert.False(FurniturePlacement.ResolveBedContact(Near(0, -18, 0)).IsSitting);    // walking away
        Assert.True(FurniturePlacement.ResolveBedContact(Near(0, -18, 8, dz: 4)).IsSitting);
        Assert.True(FurniturePlacement.ResolveBedContact(Near(0, -18, 8, dz: -4)).IsSitting);
        Assert.False(FurniturePlacement.ResolveBedContact(Near(0, -18, 8, dz: 5)).IsSitting);
        Assert.False(FurniturePlacement.ResolveBedContact(Near(0, 7, 8)).IsSitting);      // on the bed's own tile
    }

    [Fact]
    public void AnInternalSeamOfADoubleBedIsNotAnEdge()
    {
        Assert.False(FurniturePlacement.ResolveBedContact(Near(0, -18, 8, negative: true)).IsSitting);
        Assert.True(FurniturePlacement.ResolveBedContact(Near(0, -18, 8, positive: true)).IsSitting);
        Assert.False(FurniturePlacement.ResolveBedContact(Near(0, 18, 0, positive: true)).IsSitting);
        // The foot is never a seam.
        Assert.True(FurniturePlacement.ResolveBedContact(Near(17, 0, 12, foot: true, negative: true, positive: true)).IsSitting);
    }

    [Fact]
    public void SeatHipsFollowTheEdge()
    {
        // Foot of a single bed along X: 4 inside a foot edge at 11, on the centre line.
        FurniturePlacement.SeatHip(true, true, 0, -11, 0, 17, 11f, 0f, out float x, out float y);
        Assert.Equal(7f, x);
        Assert.Equal(0f, y);
        // Foot of a four-poster: clamped to 10, on the clicked half's pillow line.
        FurniturePlacement.SeatHip(true, true, 0, -11, -11, 17, 20f, 2.5f, out x, out y);
        Assert.Equal(10f, x);
        Assert.Equal(-2.5f, y);
        // South side of a bed along Y: 5.5 out less half the inset, following the approach.
        FurniturePlacement.SeatHip(false, false, 18, 0, 11, 20, 0f, 2.5f, out x, out y);
        Assert.Equal(4.25f, x);
        Assert.Equal(15f, y);
        Assert.Equal(FurniturePlacement.BodyContactRadius, 6 + 6);
        Assert.Equal(10, FurniturePlacement.ClearanceRadius);
    }
}
