using Uohd.Movement;
using Xunit;

public class MoveTimingTests
{
    private static readonly MovementRates Rates = MovementRates.Default;

    [Theory]
    [InlineData(false, false, false, 400)]
    [InlineData(true, false, false, 200)]
    [InlineData(false, true, false, 200)]
    [InlineData(true, true, false, 100)]
    [InlineData(false, false, true, 520)]
    [InlineData(true, false, true, 420)]
    [InlineData(true, true, true, 420)] // swimming overrides the mount pace
    public void TileDurationUsesTheClassicRatesAndSwimPace(bool run, bool mounted, bool swimming, int expected)
    {
        Assert.Equal(expected, MoveTiming.TileDuration(Rates, run, mounted, swimming));
    }

    [Fact]
    public void CustomRatesArePassedThrough()
    {
        var rates = new MovementRates(450, 225, 210, 105);
        Assert.Equal(450, MoveTiming.TileDuration(rates, false, false, false));
        Assert.Equal(225, MoveTiming.TileDuration(rates, true, false, false));
        Assert.Equal(210, MoveTiming.TileDuration(rates, false, true, false));
        Assert.Equal(105, MoveTiming.TileDuration(rates, true, true, false));
        Assert.Equal(SwimPace.TileDuration(false), MoveTiming.TileDuration(rates, false, true, true));
    }

    [Theory]
    [InlineData(400, 6, 109)]
    [InlineData(200, 6, 54)]
    [InlineData(200, 2, 18)]
    [InlineData(100, 2, 9)]
    [InlineData(100, 1, 4)]
    [InlineData(400, 22, 400)]
    [InlineData(1, 1, 1)]   // the server never charges zero for a move
    [InlineData(10, 2, 1)]
    public void FineRequestsChargeTheirFractionOfATile(int tileMs, int distance, int expected)
    {
        Assert.Equal(expected, MoveTiming.RequestDelay(tileMs, distance, true, false, 80));
    }

    [Theory]
    [InlineData(400, 6)]
    [InlineData(100, 22)]
    public void TurnsAreNeverScaled(int tileMs, int distance)
    {
        Assert.Equal(80, MoveTiming.RequestDelay(tileMs, distance, true, true, 80));
        Assert.Equal(45, MoveTiming.RequestDelay(tileMs, distance, false, true, 45));
    }

    [Fact]
    public void WithoutFinePositioningAMoveCostsTheWholeTile()
    {
        Assert.Equal(400, MoveTiming.RequestDelay(400, 6, false, false, 80));
    }

    // Values of ClassicUO's FineStepInterpolation tests.
    [Theory]
    [InlineData(400, 6, 109)]
    [InlineData(200, 6, 54)]
    [InlineData(200, 2, 18)]
    [InlineData(100, 2, 9)]
    [InlineData(100, 1, 4)]
    [InlineData(520, 6, 141)]
    [InlineData(420, 6, 114)]
    public void FineStepsKeepTheirFullDurationEvenWhenAFrameIsLonger(int tileMs, int distance, int expected)
    {
        foreach (int lead in new[] { 0, 2, 8, 40 })
            Assert.Equal(expected, MoveTiming.InterpolationDuration(tileMs, distance, lead));
    }

    [Theory]
    [InlineData(400, 392)]
    [InlineData(200, 192)]
    [InlineData(100, 92)]
    [InlineData(520, 512)]
    [InlineData(420, 412)]
    public void WholeTileStepsRetainTheLegacyFrameLead(int tileMs, int expected)
    {
        Assert.Equal(expected, MoveTiming.InterpolationDuration(tileMs, 22, 8));
    }

    [Fact]
    public void TimingProductsDoNotOverflowInt32()
    {
        Assert.Equal(200_000_000, MoveTiming.RequestDelay(200_000_000, 22, true, false, 80));
        Assert.Equal(199_999_992, MoveTiming.InterpolationDuration(200_000_000, 22, 8));
    }
}
