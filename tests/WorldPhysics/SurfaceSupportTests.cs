using Uohd.WorldModels;
using Xunit;

public class SurfaceSupportTests
{
    [Theory]
    [InlineData(20, false, 20)]
    [InlineData(20, true, 10)]
    [InlineData(7, true, 3)]
    [InlineData(0, true, 0)]
    public void BridgesWalkAtHalfTheirHeight(int height, bool bridge, int expected)
    {
        Assert.Equal(expected, SurfaceSupport.CalculatedHeight(height, bridge));
    }

    [Theory]
    [InlineData(-11, 0.5f)]
    [InlineData(0, 11.5f)]
    [InlineData(10, 21.5f)]
    public void StairsAreSampledAtTheFineCellCentre(int sub, float expected)
    {
        Assert.Equal(expected, SurfaceSupport.StairSampleCoordinate(sub));
    }

    [Theory]
    [InlineData(10f, 0, 10, true)]
    [InlineData(11f, 0, 10, true)]
    [InlineData(9f, 0, 10, true)]
    [InlineData(11.05f, 0, 10, false)]
    [InlineData(8.95f, 0, 10, false)]
    [InlineData(25f, 5, 20, true)]
    public void WalkingSurfaceToleratesJustOverOneZ(float feet, int baseZ, int height, bool expected)
    {
        Assert.Equal(expected, SurfaceSupport.IsOnWalkingSurface(feet, baseZ, height));
    }

    [Theory]
    [InlineData(0.125f, 0)]  // 0.5 rounds to even
    [InlineData(0.375f, 2)]  // 1.5 rounds to even
    [InlineData(-0.375f, -2)]
    [InlineData(1.3f, 5)]
    public void StairLiftIsInQuarterUnits(float delta, int expected)
    {
        Assert.Equal(expected, SurfaceSupport.StairLift(delta));
    }

    [Fact]
    public void ContactsNeedTheWalkingSurfaceAndADefinedTread()
    {
        var c = StairContact.Create(10f, 5, 5, 4.25f);
        Assert.True(c.Found);
        Assert.Equal(0f, c.LogicalDistance);
        Assert.Equal(-0.75f, c.Lift);
        Assert.False(StairContact.Create(12f, 5, 5, 4.25f).Found);
        Assert.False(StairContact.Create(10f, 5, 5, float.NaN).Found);
        Assert.False(StairContact.None.Found);
        Assert.Equal(float.PositiveInfinity, StairContact.None.LogicalDistance);
    }

    [Fact]
    public void StairsPreferTheNearestLogicalHeightThenTheSmallestLift()
    {
        var none = StairContact.None;
        var near = new StairContact(true, 0f, 3f);
        var far = new StairContact(true, 1f, 0f);
        var nearSmall = new StairContact(true, 0f, -1f);
        Assert.True(SurfaceSupport.PreferStair(near, none));
        Assert.False(SurfaceSupport.PreferStair(none, near));
        Assert.True(SurfaceSupport.PreferStair(near, far));
        Assert.False(SurfaceSupport.PreferStair(far, near));
        Assert.True(SurfaceSupport.PreferStair(nearSmall, near));
        Assert.False(SurfaceSupport.PreferStair(near, nearSmall));
        // A full tie keeps the item found first.
        Assert.False(SurfaceSupport.PreferStair(new StairContact(true, 0f, 1f), new StairContact(true, 0f, -1f)));

        // Fold a column of items the way Mobile.TryStairContact does.
        var best = StairContact.None;
        foreach (var candidate in new[]
        {
            StairContact.Create(10f, 0, 11, 9f),  // 1 away
            StairContact.Create(10f, 0, 10, 12f), // exact, lift 2
            StairContact.Create(10f, 2, 8, 7.5f), // exact, lift -0.5
            StairContact.Create(10f, 0, 14, 10f), // not on its surface
        })
            if (SurfaceSupport.PreferStair(candidate, best)) best = candidate;
        Assert.Equal(-0.5f, best.Lift);
    }

    [Fact]
    public void SeatsUseUpwardSamplesInTheSeatRange()
    {
        var samples = SeatSamples.Empty
            .Add(5f, 5f, 4f, 1f)
            .Add(17f, 5f, 4f, 0.65f)
            .Add(17f, 17f, 4f, 0.9f)
            .Add(5f, 17f, 4f, 1f)
            .Add(11f, 11f, 4f, 0.64f)   // too steep
            .Add(11f, 11f, 1.9f, 1f)    // too low
            .Add(11f, 11f, 8.6f, 1f);   // too high (a backrest top)
        Assert.Equal(4, samples.Count);
        var seat = SurfaceSupport.ResolveSeat(samples);
        Assert.True(seat.HasModel);
        Assert.Equal(-6f, seat.MinSubX);
        Assert.Equal(6f, seat.MaxSubX);
        Assert.Equal(4f, seat.SeatHeight);
        Assert.Equal(0f, seat.CenterSubX);
    }

    [Fact]
    public void WideSeatsAreClippedToTheCore()
    {
        var samples = SeatSamples.Empty
            .Add(0f, 2f, 3f, 1f).Add(22f, 2f, 5f, 1f).Add(22f, 15f, 3f, 1f).Add(0f, 15f, 5f, 1f);
        var seat = SurfaceSupport.ResolveSeat(samples);
        Assert.Equal(-7f, seat.MinSubX);
        Assert.Equal(7f, seat.MaxSubX);
        Assert.Equal(-7f, seat.MinSubY);
        Assert.Equal(4f, seat.MaxSubY);
        Assert.Equal(-1.5f, seat.CenterSubY);
        Assert.Equal(4f, seat.SeatHeight);
    }

    [Fact]
    public void FewerThanFourSamplesFallBackToTheCentralCells()
    {
        var seat = SurfaceSupport.ResolveSeat(SeatSamples.Empty.Add(5f, 5f, 4f, 1f).Add(6f, 6f, 4f, 1f).Add(7f, 7f, 4f, 1f));
        Assert.False(seat.HasModel);
        Assert.Equal(-6f, seat.MinSubX);
        Assert.Equal(6f, seat.MaxSubY);
        Assert.Equal(4f, seat.SeatHeight);
        Assert.Equal(0f, seat.CenterSubX);
        Assert.Equal(0f, seat.CenterSubY);
    }

    // Values of ClassicUO's BedPoseTests for a chair without a model.
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(5, 5, true)]
    [InlineData(-5, -5, true)]
    [InlineData(6, -6, true)]
    [InlineData(10, 10, false)]
    [InlineData(-10, 0, false)]
    [InlineData(6.5f, 0, false)]
    public void FallbackSeatsHaveNoTolerance(float x, float y, bool expected)
    {
        var seat = SurfaceSupport.ResolveSeat(SeatSamples.Empty);
        Assert.Equal(expected, SurfaceSupport.IsOnSeat(seat, x, y));
    }

    [Fact]
    public void ModelledSeatsAllowOneUnit()
    {
        var seat = new SeatBounds(-4f, 4f, -3f, 5f, 4f, 0f, 1f, true);
        Assert.True(SurfaceSupport.IsOnSeat(seat, 5f, 6f));
        Assert.False(SurfaceSupport.IsOnSeat(seat, 5.1f, 0f));
        Assert.False(SurfaceSupport.IsOnSeat(seat, 0f, -4.1f));
    }

    [Theory]
    [InlineData(-11f, -11f, true)]
    [InlineData(11f, 11f, true)]
    [InlineData(-11.1f, 0f, false)]
    [InlineData(0f, 11.1f, false)]
    public void TheCatchAreaIsTheChairsWholeTile(float x, float y, bool expected)
    {
        var offCentre = new SeatBounds(2f, 7f, -7f, -2f, 4f, 4.5f, -4.5f, true);
        Assert.Equal(expected, SurfaceSupport.IsWithinSeatCatch(offCentre, x, y));
        Assert.Equal(expected, SurfaceSupport.IsWithinSeatCatch(SurfaceSupport.ResolveSeat(SeatSamples.Empty), x, y));
    }
}
