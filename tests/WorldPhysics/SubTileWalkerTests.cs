using System;
using Uohd.World;
using Uohd.WorldModels;
using Xunit;

namespace WorldPhysics.Tests
{
    [Collection("WorldPhysicsGlobal")]
    public class SubTileWalkerTests
    {
        private const TileItemFlags Block = TileItemFlags.Impassable;

        private static uint[] Point(int x = 0, int y = 0)
        {
            var rows = new uint[Shapes.Cells];
            rows[y - Shapes.MinSub] = 1u << (x - Shapes.MinSub);
            return rows;
        }

        private static CompiledWorldModel Plane(float z, float x = 10)
        {
            var vertices = new[]
            {
                new RawModelVertex(x, 10, z, 1, 0), new RawModelVertex(x + 3, 10, z, 1, 0),
                new RawModelVertex(x + 3, 13, z, 1, 0), new RawModelVertex(x, 13, z, 1, 0)
            };
            var data = WorldModelData.FromModels(new[] { new RawModelSpec(1, 0, vertices, new ushort[] { 0, 1, 2, 0, 2, 3 }) });
            return CompiledWorldModel.Build(data, data.Graphics[0]);
        }

        [Fact]
        public void StretchedLandUsesClockwiseCornersAndRoundsNegativeEdgesDown()
        {
            var column = new TileColumn(0, 0, LandFlags.Available | LandFlags.HasLand | LandFlags.Stretched,
                rawZ: -5, averageZ: 2, topZ: 7, rightZ: -2, bottomZ: 7, leftZ: 4);
            int[] expected = { -4, -2, 2, 7, 5, 4, -1, -5 };
            for (int i = 0; i < expected.Length; i++) { Assert.Equal(expected[i], column.DirectionalZ(i)); }
        }

        [Fact]
        public void WarmSweepsBorrowRowsWithoutAllocating()
        {
            var source = InMemoryColumnSource.Create();
            var rows = Point();
            source.SetRows(1, rows);
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 4, Block));
            var body = new FineBody(0, 0, 0, 0, 0, 1);
            Assert.Same(rows, source.GetCollisionRows(1));
            Assert.True(SubTileWalker.CanSweepFine(ref source, ref source, body, -6, 1));
            long before = GC.GetAllocatedBytesForCurrentThread();
            int clear = 0;
            for (int i = 0; i < 100; i++)
            {
                if (SubTileWalker.CanSweepFine(ref source, ref source, body, -6, 1)) { clear++; }
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(100, clear);
            Assert.Equal(before, after);
        }

        [Fact]
        public void RawFloorTopAtKneeBuriesOnlyBlockersUpToThatTop()
        {
            var source = InMemoryColumnSource.Create();
            source.SetRows(1, Point());
            var body = new FineBody(0, 0, 0, 0, 0, 0);
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 8, Block));
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 2, 0, 9, TileItemFlags.Surface));
            source.Add(0, 0, new TileItemSample(TileItemKind.Item, 3, 0, 8, TileItemFlags.Surface));
            Assert.Equal(1, SubTileWalker.FootprintOverlap(ref source, ref source, body));
            source.Add(0, 0, new TileItemSample(TileItemKind.Multi, 2, 0, 8, TileItemFlags.Surface | TileItemFlags.Bridge),
                ColumnPass.CollisionFloor);
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 2, 0, 2, TileItemFlags.Surface));
            Assert.Equal(0, SubTileWalker.FootprintOverlap(ref source, ref source, body));
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 17, Block | TileItemFlags.Bridge));
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 18, Block | TileItemFlags.Bridge));
            Assert.Equal(1, SubTileWalker.FootprintOverlap(ref source, ref source, body));
        }

        [Fact]
        public void SweepChecksOffsetWetBlockerBetweenClearEndpoints()
        {
            var source = InMemoryColumnSource.Create();
            source.SetRows(1, Point());
            source.Add(0, 0, new TileItemSample(TileItemKind.Item, 1, 0, 2, Block | TileItemFlags.Visible | TileItemFlags.Wet, 4, -4));
            var body = new FineBody(0, 0, 0, 0, -4, 1);
            Assert.False(SubTileWalker.CanSweepFine(ref source, ref source, body, 8, 0));
            Assert.True(SubTileWalker.CanSweepFine(ref source, ref source, body, 0, 0));
            var swimmer = new FineBody(0, 0, 0, 0, -4, 1, true);
            Assert.True(SubTileWalker.CanSweepFine(ref source, ref source, swimmer, 8, 0));
            source.Add(0, 0, new TileItemSample(TileItemKind.Item, 1, 0, 2, Block | TileItemFlags.Visible, 4, -4));
            Assert.False(SubTileWalker.CanSweepFine(ref source, ref source, swimmer, 8, 0));
        }

        [Fact]
        public void SweepCannotReenterAfterEscapingEvenAtOriginalDepth()
        {
            var source = InMemoryColumnSource.Create();
            var rows = Point();
            rows[11] |= 1u << 15;
            source.SetRows(1, rows);
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 2, Block));
            var body = new FineBody(0, 0, 0, 0, 0, 0);
            Assert.True(SubTileWalker.CanSweepFine(ref source, ref source, body, 3, 0));
            Assert.False(SubTileWalker.CanSweepFine(ref source, ref source, body, 4, 0));
            Assert.False(Shapes.CanSweep(-12, -5, -8, -3, new[] { 1, 1, 0, 1, 0 }, PathOverlap));
            Assert.True(Shapes.CanSweep(0, 0, 0, 0, (int[])null, PathOverlap));
        }

        private static int PathOverlap(int[] depth, int x, int y)
        {
            Assert.Equal(-5 + (x + 12) / 2, y);
            return depth[x + 12];
        }

        [Fact]
        public void MissingShapeFillsOnlyNeighborAndExplicitEmptyRowsNeverFill()
        {
            var source = InMemoryColumnSource.Create();
            var body = new FineBody(0, 0, 0, -11, 0, 1);
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 1, Block));
            Assert.Equal(0, SubTileWalker.FootprintOverlap(ref source, ref source, body));
            source.Add(-1, 0, new TileItemSample(TileItemKind.Static, 1, 0, 1, Block));
            Assert.Equal(3, SubTileWalker.FootprintOverlap(ref source, ref source, body));
            source.SetRows(1, new uint[Shapes.Cells]);
            Assert.Equal(0, SubTileWalker.FootprintOverlap(ref source, ref source, body));
        }

        [Fact]
        public void ExplicitOverhangExpandsOnlyAfterDiscReachAndPreservesLocalCoordinates()
        {
            // The disc reaches two tiles on X and one on Y. One extra ring gives 4 x 3.
            int count = SubTileCollision.SumOverReach(3, 5, 10, 0, 1, 1,
                (x, y, sx, sy, own) =>
                {
                    Assert.Equal(3 * Shapes.Cells + 10, x * Shapes.Cells + sx);
                    Assert.Equal(5 * Shapes.Cells, y * Shapes.Cells + sy);
                    Assert.Equal(x == 3 && y == 5, own);
                    return 1;
                });
            Assert.Equal(12, count);
        }

        [Fact]
        public void ReachIncludesUnloadedDynamicShiftAndLoadedModelOverhang()
        {
            var source = InMemoryColumnSource.Create();
            source.SetRows(1, Point(-11));
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 1, 0, 4, Block | TileItemFlags.Visible, -11));
            var body = new FineBody(0, 0, 0, 0, 0, 0);
            Assert.Equal(1, SubTileWalker.FootprintOverlap(ref source, ref source, body));
            source.ModelsLoaded = true;
            Assert.Equal(0, SubTileWalker.FootprintOverlap(ref source, ref source, body));
            source.SetModel(Plane(2, -34));
            source.Add(2, 0, new TileItemSample(TileItemKind.Static, 1, 0, 0, Block));
            Assert.Equal(2, source.WalkOverhangTiles);
            Assert.Equal(1, SubTileWalker.FootprintOverlap(ref source, ref source, body));
        }

        [Fact]
        public void ModelUsesFixedPointHeightAndTakesPrecedenceOverShape()
        {
            var source = InMemoryColumnSource.Create();
            source.SetRows(1, Point());
            source.SetModel(Plane(16.5f));
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 4, 20, Block));
            var below = new FineBody(0, 0, 4, 0, 0, 0);
            var raised = new FineBody(0, 0, 5, 0, 0, 0);
            Assert.Equal(0, SubTileWalker.FootprintOverlap(ref source, ref source, below));
            Assert.Equal(1, SubTileWalker.FootprintOverlap(ref source, ref source, raised));
        }

        [Fact]
        public void ExemptionIsOnlyForImpassableFootprintedCrossingDestination()
        {
            var source = InMemoryColumnSource.Create();
            var body = new FineBody(-1, -1, 0, 10, 10, 1);
            var point = new FineBody(-1, -1, 0, 10, 10, 0);
            var target = FineTarget.ForCrossing(body, 0, 0);
            Assert.False(FineTarget.ForCrossing(point, 0, 0).Valid);
            Assert.False(FineTarget.ForCrossing(body, -1, -1).Valid);
            var item = new TileItemSample(TileItemKind.Static, 1, 0, 3, Block);
            Assert.True(SubTileWalker.ItemBlocks(ref source, item, target, 0, 0));
            source.SetRows(1, Point());
            Assert.True(SubTileWalker.ItemBlocks(ref source, item, FineTarget.None, 0, 0));
            Assert.True(SubTileWalker.ItemBlocks(ref source, item, target, 0, -1));
            Assert.False(SubTileWalker.ItemBlocks(ref source, item, target, 0, 0));
            var surface = new TileItemSample(TileItemKind.Static, 1, 0, 3, TileItemFlags.Surface);
            Assert.True(SubTileWalker.ItemBlocks(ref source, surface, target, 0, 0));
            source.SetModel(Plane(0));
            Assert.False(SubTileWalker.ItemBlocks(ref source, item, target, 0, 0));
            var wet = new TileItemSample(TileItemKind.Static, 1, 0, 3, Block | TileItemFlags.Wet);
            var flat = new TileItemSample(TileItemKind.Static, 1, 0, 0, Block);
            Assert.True(SubTileWalker.ItemBlocks(ref source, wet, target, 0, 0));
            Assert.True(SubTileWalker.ItemBlocks(ref source, flat, target, 0, 0));
            source.SetModel(Plane(1));
            Assert.False(SubTileWalker.ItemBlocks(ref source, wet, target, 0, 0));
        }

        [Fact]
        public void ShapeReplacementIsAtomicAcrossGeneratedAndOverrideText()
        {
            const string generated = "{\"id\":1,\"volumes\":[{\"box\":[0,0,0,0]}]}";
            try
            {
                Shapes.LoadText(generated, null);
                uint[] original = Shapes.Rows(1, Shapes.Purpose.Collide);
                Assert.Equal(1, Shapes.ItemOverlap(original, 0, 0, 0, true));
                Assert.Equal(Shapes.ItemOverlap(1, 0, 0, 0, true), Shapes.ItemOverlap(original, 0, 0, 0, true));
                Assert.Throws<FormatException>(() => Shapes.LoadText(generated, "{\"id\":1,\"drop\":true} {"));
                Assert.Throws<FormatException>(() => Shapes.LoadText(generated + " /*", null));
                Assert.Same(original, Shapes.Rows(1, Shapes.Purpose.Collide));
                Shapes.LoadText(generated, "{\"id\":1,\"drop\":true}");
                Assert.False(Shapes.HasFootprint(1));
            }
            finally { Shapes.LoadText(null, null); }
        }
    }
}
