using System;
using Uohd.Movement;
using Uohd.WorldModels;
using Xunit;

namespace WorldPhysics.Tests
{
    public class MovementAllocationTests
    {
        private const int Iterations = 512;
        private const LandFlags Land = LandFlags.Available | LandFlags.HasLand;

        [Fact]
        public void LargerCallerRetentionBudgetAllowsWarmOversizedColumnsWithoutAllocations()
        {
            var source = InMemoryColumnSource.Create();
            source.SetColumn(new TileColumn(0, 0, Land));
            source.SetColumn(new TileColumn(1, 0, Land));
            for (int i = 0; i < 300; ++i)
            {
                source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 18, 1, TileItemFlags.Impassable));
            }
            var footprints = source;
            var caps = new WalkerCapabilities(MoveProfile.ClientPrediction);
            var request = new MoveRequest(0, 0, 0, 2, clientScratch: new ClientSurfaceWorkspace(512));
            Assert.True(TileMovementSolver.CheckMovement(ref source, ref footprints, request, caps).Success);
            long before = GC.GetAllocatedBytesForCurrentThread();
            int successes = 0;
            for (int i = 0; i < Iterations; ++i)
            {
                if (TileMovementSolver.CheckMovement(ref source, ref footprints, request, caps).Success) { ++successes; }
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(Iterations, successes);
            Assert.Equal(0L, allocated);
        }

        [Theory]
        [InlineData(MoveProfile.ServerLive)]
        [InlineData(MoveProfile.ServerFast)]
        [InlineData(MoveProfile.StaticProbe)]
        [InlineData(MoveProfile.ClientPrediction)]
        [InlineData(MoveProfile.ClientStock)]
        public void WarmMovementWithSortingClearanceAndCornersDoesNotAllocate(MoveProfile profile)
        {
            var source = InMemoryColumnSource.Create();
            for (int x = 0; x <= 1; ++x)
            for (int y = 0; y <= 1; ++y)
            {
                source.SetColumn(new TileColumn(x, y, Land));
                source.Add(x, y, new TileItemSample(TileItemKind.Static, 1, 20, 4, TileItemFlags.Impassable));
                source.Add(x, y, new TileItemSample(TileItemKind.Item, 2, 18, 1, TileItemFlags.Impassable));
                source.Add(x, y, new TileItemSample(TileItemKind.Static, 3, 0, 1, TileItemFlags.Surface));
                source.Add(x, y, new TileItemSample(TileItemKind.Mobile, 4, 32, 0, 0));
            }
            var footprints = source;
            var caps = new WalkerCapabilities(profile, checkMobiles: true);
            var request = new MoveRequest(0, 0, 1, 3, clientScratch: new ClientSurfaceWorkspace());
            var warm = TileMovementSolver.CheckMovement(ref source, ref footprints, request, caps);
            Assert.True(warm.Success);
            Assert.Equal(1, warm.StandingZ);
            long before = GC.GetAllocatedBytesForCurrentThread();
            int successes = 0;
            for (int i = 0; i < Iterations; ++i)
            {
                var result = TileMovementSolver.CheckMovement(ref source, ref footprints, request, caps);
                if (result.Success && result.Direction == 3 && result.StandingZ == 1) { ++successes; }
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(Iterations, successes);
            Assert.Equal(0L, allocated);
        }

        private static int SweepAndWater(ref InMemoryColumnSource source, in FineBody body)
        {
            var footprints = source;
            int tile = SubTileWalker.TileOverlap(ref source, ref footprints, body, 0, 0, 0, 0, true);
            int total = SubTileWalker.FootprintOverlap(ref source, ref footprints, body);
            bool clear = SubTileWalker.CanSweepFine(ref source, ref footprints, body, -4, 1);
            int z;
            bool nearby = WaterSupport.TryGetWetSupportZ(ref source, 1, 0, 2, out z);
            bool wet = WaterSupport.IsWetSupportAt(ref source, 1, 0, z);
            bool fits = WaterSupport.CanFitWetLanding(ref source, 1, 0, z, 16);
            return clear && nearby && wet && fits ? tile + total : -1;
        }

        [Fact]
        public void WarmFootprintAndWaterScansDoNotAllocate()
        {
            var source = InMemoryColumnSource.Create();
            var rows = new uint[22];
            rows[11] = 1u << 11;
            source.SetRows(1, rows);
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 3, TileItemFlags.Impassable));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 2, 1, 0, TileItemFlags.Wet));
            var body = new FineBody(0, 0, 0, 0, 0, 1);
            Assert.Equal(2, SweepAndWater(ref source, body));
            long before = GC.GetAllocatedBytesForCurrentThread();
            int sum = 0;
            for (int i = 0; i < Iterations; ++i) { sum += SweepAndWater(ref source, body); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(2 * Iterations, sum);
            Assert.Equal(0L, allocated);
        }

        private static int ComputeAndRoundTrip(byte[] buffer)
        {
            var framing = new ClassicFraming(true, true, true, true, false);
            byte facing = FineDirection.FromLegacy(2);
            FineMove move = FineGrid.ClassicStep(facing, 2, 1);
            FineStepResult result = FineGrid.Advance(2, 1, move.Facing, move.Distance);
            byte direction = FineDirection.CrossingDirection(result.TileDX, result.TileDY);
            var fields = new MoveRequestFields(direction, 1, 123, move.Distance, move.Facing);
            int written;
            MoveRequestFields parsed;
            if (!ClassicWire.TryWriteMoveRequest(buffer, 0, buffer.Length, framing, fields, out written) ||
                !ClassicWire.TryReadMoveRequest(buffer, 0, written, framing, out parsed)) { return -1; }
            int duration = MoveTiming.TileDuration(MovementRates.Default, false, false, false);
            return MoveTiming.RequestDelay(duration, parsed.Distance, true, false, 100) +
                MoveTiming.InterpolationDuration(duration, parsed.Distance, 10);
        }

        [Fact]
        public void WarmFineMovementTimingAndWireRoundTripDoNotAllocate()
        {
            var buffer = new byte[ClassicWire.MoveRequestExtendedLength];
            int expected = ComputeAndRoundTrip(buffer);
            Assert.True(expected > 0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            int sum = 0;
            for (int i = 0; i < Iterations; ++i) { sum += ComputeAndRoundTrip(buffer); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(expected * Iterations, sum);
            Assert.Equal(0L, allocated);
        }
    }
}
