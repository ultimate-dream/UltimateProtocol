using System;
using Uohd.Movement;
using Xunit;

public class RemoteWalkTests
{
    [Fact]
    public void SignedOffsetsAndTileCrossingsPreserveTheStrideInEveryHeading()
    {
        for (byte heading = 0; heading < FineDirection.Count; heading++)
        for (sbyte x = FineGrid.MinSub; x <= FineGrid.MaxSub; x++)
        for (sbyte y = FineGrid.MinSub; y <= FineGrid.MaxSub; y++)
        {
            var from = new RemotePose(100, 200, 3, x, y, heading);
            var step = FineGrid.Advance(x, y, heading, FineGrid.DefaultStep);
            var to = new RemotePose(100 + step.TileDX, 200 + step.TileDY, 3, step.SubX, step.SubY, heading);
            var walk = new RemoteWalk(from, to, false);
            Assert.False(walk.Place);
            Assert.Equal(1, walk.Count);
            Assert.Equal(to, walk[0]);
            Assert.Equal(6, walk.DistanceAt(0));
        }
    }

    [Fact]
    public void BackpedalIsOneStrideWithoutAnyTurns()
    {
        for (byte facing = 0; facing < FineDirection.Count; facing++)
        for (int distance = 1; distance <= FineGrid.UnitsPerTile; distance++)
        {
            var from = new RemotePose(100, 200, 3, -8, 10, facing);
            byte travel = MovementPolicyWire.TravelFacing(facing, true);
            Assert.Equal((facing + 8) & 15, travel);
            var step = FineGrid.Advance(from.SubX, from.SubY, travel, distance);
            var to = new RemotePose(100 + step.TileDX, 200 + step.TileDY, 3, step.SubX, step.SubY, facing);
            var walk = new RemoteWalk(from, to, false);
            Assert.Equal(1, walk.Count);
            Assert.Equal(to, walk[0]);
            Assert.Equal(distance, walk.DistanceAt(0));
        }
    }

    [Fact]
    public void TurnsKeepTheirOwnOffsetsAndFacing()
    {
        var from = new RemotePose(11, 20, 3, 9, 3, 0);
        var to = new RemotePose(12, 20, 5, -7, 6, 12);
        var walk = new RemoteWalk(from, to, false);
        Assert.Equal(3, walk.Count);
        Assert.Equal(0, walk.DistanceAt(0));
        Assert.Equal(6, walk.DistanceAt(1));
        Assert.Equal(0, walk.DistanceAt(2));
        Assert.Equal(new RemotePose(11, 20, 3, 9, 3, 5), walk[0]);
        Assert.Equal(new RemotePose(12, 20, 5, -7, 6, 5), walk[1]);
        Assert.Equal(to, walk[2]);
        Assert.Throws<ArgumentOutOfRangeException>(() => walk[3]);
        Assert.Equal(1, new RemoteWalk(walk[1], to, false).Count);
        Assert.Equal(0, RemoteWalk.Distance(0, 0));
        Assert.Equal(22, RemoteWalk.Distance(2, -49));
    }

    [Fact]
    public void DeckIncomingPlacesChangedPoseButRefreshDoesNotInterruptWalking()
    {
        var from = new RemotePose(100, 200, 3, -4, -2, 5);
        var to = new RemotePose(100, 200, 3, 2, 1, 5);
        var placement = new RemoteWalk(from, to, true);
        Assert.True(placement.Place);
        Assert.Equal(0, placement.Count);
        var refresh = new RemoteWalk(to, to, true);
        Assert.False(refresh.Place);
        Assert.Equal(0, refresh.Count);
        var stride = new RemoteWalk(from, to, false);
        Assert.Equal(1, stride.Count);
        Assert.Equal(to, stride[0]);
    }
}
