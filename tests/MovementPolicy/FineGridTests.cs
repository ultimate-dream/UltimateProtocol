using System;
using System.Collections.Generic;
using Uohd.Movement;
using Xunit;

public class FineGridTests
{
    // Independent reference deltas of the 8 legacy directions (ServUO Mobile.GetDirectionDelta).
    private static readonly int[] RefX = { 0, 1, 1, 1, 0, -1, -1, -1 };
    private static readonly int[] RefY = { -1, -1, 0, 1, 1, 1, 0, -1 };

    private static (int X, int Y) RefDelta(int fine, int step)
    {
        int a = fine >> 1;
        if ((fine & 1) == 0) return (RefX[a] * step, RefY[a] * step);
        int b = (a + 1) & 7;
        return ((RefX[a] + RefX[b]) * step / 2, (RefY[a] + RefY[b]) * step / 2);
    }

    [Fact]
    public void ConstantsMatchTheProtocol()
    {
        Assert.Equal(22, FineGrid.UnitsPerTile);
        Assert.Equal(-11, FineGrid.MinSub);
        Assert.Equal(10, FineGrid.MaxSub);
        Assert.Equal(0, FineGrid.Center);
        Assert.Equal(6, FineGrid.DefaultStep);
        Assert.Equal(2, FineGrid.PreciseStep);
        Assert.Equal(11, FineGrid.HalfTile);
        Assert.Equal(16, FineDirection.Count);
        Assert.Equal(0xFF, FineDirection.None);
        Assert.Equal(FineGrid.UnitsPerTile, MovementPolicyWire.TileUnits);
        Assert.Equal(FineDirection.Count, MovementPolicyWire.FacingCount);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(10, 0, 10)]
    [InlineData(11, 1, -11)]
    [InlineData(-11, 0, -11)]
    [InlineData(-12, -1, 10)]
    [InlineData(-33, -1, -11)]
    [InlineData(-34, -2, 10)]
    [InlineData(32, 1, 10)]
    [InlineData(33, 2, -11)]
    public void SplitIsCanonicalOnBothSidesOfZero(int absolute, int tile, int sub)
    {
        FineGrid.Split(absolute, out int t, out int s);
        Assert.Equal(tile, t);
        Assert.Equal(sub, s);
    }

    [Fact]
    public void SplitRoundTripsEveryCoordinateAndTheIntegerLimits()
    {
        for (int abs = -2000; abs <= 2000; abs++)
        {
            FineGrid.Split(abs, out int tile, out int sub);
            Assert.InRange(sub, FineGrid.MinSub, FineGrid.MaxSub);
            Assert.Equal(abs, tile * 22 + sub);
        }

        foreach (int abs in new[] { int.MaxValue, int.MinValue, int.MaxValue - 11, int.MinValue + 11 })
        {
            FineGrid.Split(abs, out int tile, out int sub);
            Assert.InRange(sub, FineGrid.MinSub, FineGrid.MaxSub);
            Assert.Equal((long)abs, (long)tile * 22 + sub);
        }
    }

    [Fact]
    public void EveryDeltaMatchesTheServerFormulaAndChebyshevLength()
    {
        for (int fine = 0; fine < 16; fine++)
            for (int step = 1; step <= 22; step++)
            {
                FineDelta d = FineDirection.GetDelta(fine, step);
                var expected = RefDelta(fine, step);
                Assert.Equal(expected.X, d.X);
                Assert.Equal(expected.Y, d.Y);
                Assert.Equal(step, Math.Max(Math.Abs(d.X), Math.Abs(d.Y)));
                // Facings wrap like the server's (fineDir >> 1) & 7.
                FineDelta wrapped = FineDirection.GetDelta(fine + 16, step);
                Assert.Equal(d.X, wrapped.X);
                Assert.Equal(d.Y, wrapped.Y);
            }
    }

    [Theory]
    [InlineData(1, 1, 0, -1)]   // (1 + 0) * 1 / 2 truncates to 0
    [InlineData(1, 11, 5, -11)]
    [InlineData(3, 11, 11, -5)] // -11 / 2 truncates toward zero
    [InlineData(5, 1, 1, 0)]
    [InlineData(7, 11, 5, 11)]
    [InlineData(9, 3, -1, 3)]
    [InlineData(13, 11, -11, -5)]
    [InlineData(15, 1, 0, -1)]
    [InlineData(15, 6, -3, -6)]
    public void OddHeadingsMultiplyBeforeTruncating(int fine, int step, int dx, int dy)
    {
        FineDelta d = FineDirection.GetDelta(fine, step);
        Assert.Equal(dx, d.X);
        Assert.Equal(dy, d.Y);
        FineObstacleSteering.GetDelta(fine, step, out int x, out int y);
        Assert.Equal(dx, x);
        Assert.Equal(dy, y);
    }

    [Fact]
    public void AdvanceFromEveryLegalSubPositionStaysCanonical()
    {
        for (int fine = 0; fine < 16; fine++)
            for (int step = 1; step <= 22; step++)
                for (int sx = -11; sx <= 10; sx++)
                    for (int sy = -11; sy <= 10; sy++)
                    {
                        FineStepResult r = FineGrid.Advance((sbyte)sx, (sbyte)sy, (byte)fine, step);
                        var d = RefDelta(fine, step);
                        Assert.Equal(d.X, r.DeltaX);
                        Assert.Equal(d.Y, r.DeltaY);
                        Assert.InRange(r.SubX, FineGrid.MinSub, FineGrid.MaxSub);
                        Assert.InRange(r.SubY, FineGrid.MinSub, FineGrid.MaxSub);
                        Assert.InRange(r.TileDX, -1, 1);
                        Assert.InRange(r.TileDY, -1, 1);
                        Assert.Equal(sx + d.X, r.TileDX * 22 + r.SubX);
                        Assert.Equal(sy + d.Y, r.TileDY * 22 + r.SubY);
                        // Same rule as the client's TryFineStep and the server's ComputeFineStep.
                        int fx = sx + d.X, fy = sy + d.Y;
                        Assert.Equal(fx < -11 ? -1 : fx > 10 ? 1 : 0, r.TileDX);
                        Assert.Equal(fy < -11 ? -1 : fy > 10 ? 1 : 0, r.TileDY);
                    }
    }

    [Theory]
    [InlineData(10, 1, -11, 1)]
    [InlineData(-11, -1, 10, -1)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(-11, 21, 10, 0)]
    [InlineData(10, -22, 10, -1)]
    [InlineData(-11, -22, -11, -1)]
    public void AdvanceAxisWrapsByWholeTiles(int sub, int delta, int expected, int tiles)
    {
        Assert.Equal(expected, FineGrid.AdvanceAxis(sub, delta, out int t));
        Assert.Equal(tiles, t);
    }

    [Fact]
    public void AdvanceAxisHandlesExtremeIntegersWithoutOverflow()
    {
        sbyte subMax = FineGrid.AdvanceAxis(10, int.MaxValue, out int tileMax);
        Assert.InRange(subMax, FineGrid.MinSub, FineGrid.MaxSub);
        Assert.Equal((long)10 + int.MaxValue, (long)tileMax * 22 + subMax);

        sbyte subMin = FineGrid.AdvanceAxis(-11, int.MinValue, out int tileMin);
        Assert.InRange(subMin, FineGrid.MinSub, FineGrid.MaxSub);
        Assert.Equal((long)-11 + int.MinValue, (long)tileMin * 22 + subMin);
    }

    [Theory]
    [InlineData(0, 0, 0xFF)]
    [InlineData(0, -1, 0)]
    [InlineData(1, -1, 1)]
    [InlineData(1, 0, 2)]
    [InlineData(1, 1, 3)]
    [InlineData(0, 1, 4)]
    [InlineData(-1, 1, 5)]
    [InlineData(-1, 0, 6)]
    [InlineData(-1, -1, 7)]
    public void CrossingDirectionUsesTheCrossedAxes(int tdx, int tdy, int expected)
    {
        Assert.Equal(expected, FineDirection.CrossingDirection(tdx, tdy));
    }

    [Fact]
    public void ADiagonalFineStepCanCrossOnlyOneAxis()
    {
        // Heading 3 (east-south-east) from the east seam crosses X only: a cardinal tile step.
        FineStepResult r = FineGrid.Advance(10, 0, 3, 6);
        Assert.Equal(1, r.TileDX);
        Assert.Equal(0, r.TileDY);
        Assert.Equal(2, FineDirection.CrossingDirection(r.TileDX, r.TileDY));
        Assert.Equal(-6, r.SubX);
        Assert.Equal(-3, r.SubY);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 6)]
    [InlineData(0x80 | 3, 6)]
    [InlineData(0x87, 14)]
    [InlineData(8, 0)]
    public void FromLegacyIgnoresTheRunningBit(int legacy, int fine)
    {
        Assert.Equal(fine, FineDirection.FromLegacy(legacy));
    }

    [Fact]
    public void ToLegacyTakesTheCounterClockwiseNeighbour()
    {
        for (int fine = 0; fine < 16; fine++)
            Assert.Equal(fine / 2, FineDirection.ToLegacy(fine));
        Assert.Equal(0, FineDirection.ToLegacy(16));
        Assert.Equal(7, FineDirection.ToLegacy(0xFF));
    }

    [Theory]
    [InlineData(5, 2, 5)]          // agrees
    [InlineData(4, 2, 4)]
    [InlineData(5, 3, 6)]          // disagrees: legacy wins
    [InlineData(0xFF, 4, 8)]       // none
    [InlineData(16, 0, 0)]         // out of range
    [InlineData(-1, 1, 2)]
    [InlineData(5, 0x82, 5)]       // running bit on the legacy direction
    [InlineData(15, 0x87, 15)]
    public void ResolveFallsBackToTheLegacyDirection(int fine, int legacy, int expected)
    {
        Assert.Equal(expected, FineDirection.Resolve(fine, legacy));
    }

    [Fact]
    public void LegacySub16ConversionMatchesTheServers()
    {
        for (int v = -40; v <= 40; v++)
        {
            int server = Math.Max(-11, Math.Min(10, (int)Math.Round((v - 8) * 22 / 16.0)));
            Assert.Equal(server, FineGrid.FromLegacySub16(v));
        }

        Assert.Equal(0, FineGrid.FromLegacySub16(8));
        Assert.Equal(-11, FineGrid.FromLegacySub16(0));
        Assert.Equal(10, FineGrid.FromLegacySub16(15));
        Assert.Equal(6, FineGrid.FromLegacySub16(12)); // 5.5 rounds to even
        Assert.Equal(-6, FineGrid.FromLegacySub16(4)); // -5.5 rounds to even
        Assert.Equal(10, FineGrid.FromLegacySub16(16)); // 11 clamps to the canonical range
    }

    [Fact]
    public void ClassicStepFromACentreIsAWholeTile()
    {
        for (int d = 0; d < 8; d++)
        {
            FineMove m = FineGrid.ClassicStep((byte)(d * 2), 0, 0);
            Assert.Equal(d * 2, m.Facing);
            Assert.Equal(22, m.Distance);
        }
    }

    [Fact]
    public void ClassicStepMatchesTheClientSearchForEveryStart()
    {
        for (int d = 0; d < 8; d++)
            for (int sx = -11; sx <= 10; sx++)
                for (int sy = -11; sy <= 10; sy++)
                {
                    byte legacy = (byte)(d * 2);
                    var expected = ReferenceClassicStep(legacy, (sbyte)sx, (sbyte)sy);
                    FineMove actual = FineGrid.ClassicStep(legacy, (sbyte)sx, (sbyte)sy);
                    Assert.True(expected.Fine == actual.Facing && expected.Step == actual.Distance,
                        $"heading {legacy} from ({sx},{sy}): expected {expected}, got ({actual.Facing},{actual.Distance})");
                }
    }

    [Fact]
    public void ClassicStepReturnsToATileCentreWithinTwoSteps()
    {
        for (int d = 0; d < 8; d++)
            for (int sx = -11; sx <= 10; sx++)
                for (int sy = -11; sy <= 10; sy++)
                {
                    byte legacy = (byte)(d * 2);
                    sbyte x = (sbyte)sx, y = (sbyte)sy;
                    int moves = 0;
                    while ((x != 0 || y != 0) && moves < 2)
                    {
                        FineMove m = FineGrid.ClassicStep(legacy, x, y);
                        Assert.InRange(m.Distance, 1, 22);
                        Assert.InRange(m.Facing, 0, 15);
                        FineStepResult r = FineGrid.Advance(x, y, m.Facing, m.Distance);
                        x = r.SubX;
                        y = r.SubY;
                        moves++;
                    }

                    Assert.True(x == 0 && y == 0, $"heading {legacy} from ({sx},{sy}) ended at ({x},{y})");
                }
    }

    // ClassicUO PlayerMobile.ClassicStep, transcribed with its tuple keys and dictionaries.
    private static (byte Fine, byte Step) ReferenceClassicStep(byte legacyFine, sbyte subX, sbyte subY)
    {
        byte fine = legacyFine, step = 22;
        if (subX == 0 && subY == 0) return (fine, step);
        var steps = new List<(byte D, byte S, int Dx, int Dy)>();
        var byDelta = new Dictionary<(int, int), List<(byte D, byte S)>>();
        for (byte d = 0; d < 16; d++)
            for (byte s = 1; s <= 22; s++)
            {
                var delta = RefDelta(d, s);
                steps.Add((d, s, delta.X, delta.Y));
                if (!byDelta.TryGetValue((delta.X, delta.Y), out var list)) byDelta[(delta.X, delta.Y)] = list = new List<(byte, byte)>();
                list.Add((d, s));
            }

        var unit = RefDelta(legacyFine, 1);
        var best = (int.MaxValue, 0, 0, 0, 0);
        int Turn(byte from, byte to) { int k = (to - from) & 15; return Math.Min(k, 16 - k); }
        void Consider((int, int, int, int, int) key, byte d, byte s)
        {
            if (key.CompareTo(best) < 0) { best = key; fine = d; step = s; }
        }

        for (int i = -1; i <= 1; i++)
            for (int j = -1; j <= 1; j++)
            {
                int tx = i * 22 - subX, ty = j * 22 - subY;
                if (tx * unit.X + ty * unit.Y <= 0) continue;
                if (byDelta.TryGetValue((tx, ty), out var exact))
                    foreach (var (d, s) in exact) Consider((0, Turn(legacyFine, d), -s, 0, 0), d, s);
                foreach (var (d2, s2, ex, ey) in steps)
                    if (byDelta.TryGetValue((tx - ex, ty - ey), out var first))
                        foreach (var (d, s) in first) Consider((1, Turn(legacyFine, d2), -s2, Turn(legacyFine, d), -s), d, s);
            }

        return (fine, step);
    }
}
