using Uohd.Movement;
using Uohd.WorldModels;
using Xunit;

namespace WorldPhysics.Tests
{
    public class ClientSurfaceSolverTests
    {
        private const LandFlags Land = LandFlags.Available | LandFlags.HasLand;
        private const TileItemFlags Surface = TileItemFlags.Surface;
        private const TileItemFlags Block = TileItemFlags.Impassable;
        private static readonly WalkerCapabilities Client = new WalkerCapabilities(MoveProfile.ClientPrediction);

        private static TileColumn Flat(int x, int y, int z = 0, LandFlags flags = Land) =>
            new TileColumn(x, y, flags, rawZ: z, lowZ: z, averageZ: z, topZ: z);

        private static InMemoryColumnSource World(int z = 0)
        {
            var source = InMemoryColumnSource.Create();
            source.SetColumn(Flat(0, 0, z));
            return source;
        }

        private static MoveEvalResult Walk(InMemoryColumnSource source, WalkerCapabilities caps,
            int z = 0, int direction = 2, bool exact = false, ClientSurfaceWorkspace scratch = null)
        {
            var footprints = source;
            var request = new MoveRequest(0, 0, z, direction, exact, clientScratch: scratch ?? new ClientSurfaceWorkspace());
            return TileMovementSolver.CheckMovement(ref source, ref footprints, request, caps);
        }

        [Theory]
        [InlineData(0, 2)]
        [InlineData(1, 6)]
        [InlineData(2, 7)]
        [InlineData(3, 8)]
        [InlineData(4, 2)]
        [InlineData(5, -4)]
        [InlineData(6, -3)]
        [InlineData(7, -2)]
        public void StretchedSourceUsesEdgeOrCornerInTravelDirection(int direction, int expected)
        {
            var source = World();
            source.SetColumn(new TileColumn(0, 0, Land | LandFlags.Stretched, rawZ: -2, lowZ: -4,
                averageZ: 0, topZ: 8, rightZ: 6, bottomZ: 8, leftZ: -4));
            var footprints = source;
            var request = new MoveRequest(0, 0, 0, direction, clientScratch: new ClientSurfaceWorkspace());
            var start = ClientSurfaceSolver.CalculateMinMaxZ(ref source, ref footprints, request, Client);
            Assert.Equal(expected, start.Low);
            Assert.Equal((expected > 0 ? expected : 0) + 2, start.Top);
        }

        [Fact]
        public void EmptySourceDoesNotAddStepAndEmptyTargetCannotSupport()
        {
            var source = World();
            source.SetColumn(new TileColumn(0, 0));
            source.SetColumn(Flat(1, 0, 1));
            Assert.False(Walk(source, Client).Success);
            source.SetColumn(Flat(1, 0));
            Assert.True(Walk(source, Client).Success);
            source.SetColumn(new TileColumn(1, 0));
            Assert.Equal(MoveFailureReason.NoDestination, Walk(source, Client).Failure);
            var footprints = source;
            var result = ClientSurfaceSolver.EvaluateStep(ref source, ref footprints, new MoveRequest(0, 0, 0, 2), Client);
            Assert.Equal(MoveFailureReason.MissingClientScratch, result.Failure);
        }

        [Theory]
        [InlineData(-128, false)]
        [InlineData(-127, true)]
        [InlineData(112, true)]
        [InlineData(113, false)]
        public void SentinelFloorIsInvalidAndCeilingRequiresFullHeadroom(int z, bool allowed)
        {
            var source = World(z);
            source.SetColumn(Flat(1, 0, z));
            Assert.Equal(allowed, Walk(source, Client, z).Success);
        }

        [Fact]
        public void BridgeRawCapOnSourceAndBaseReachOnTarget()
        {
            var source = World();
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 9, Surface | TileItemFlags.Bridge));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 2, 11, 7, Surface | TileItemFlags.Bridge));
            var footprints = source;
            var request = new MoveRequest(0, 0, 4, 2, clientScratch: new ClientSurfaceWorkspace());
            var start = ClientSurfaceSolver.CalculateMinMaxZ(ref source, ref footprints, request, Client);
            Assert.Equal(0, start.Low);
            Assert.Equal(11, start.Top);
            Assert.Equal(14, ClientSurfaceSolver.CalculateNewZ(ref source, ref footprints, request, start, Client).StandingZ);
            source.Add(0, 1, new TileItemSample(TileItemKind.Static, 2, 12, 7, Surface | TileItemFlags.Bridge));
            Assert.False(Walk(source, Client, 4, 4).Success);
        }

        [Fact]
        public void BackwardsScanChoosesFirstEquidistantCandidateAfterHeightSort()
        {
            var source = World(2);
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 0, 8, TileItemFlags.Bridge));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 2, 0, 0, TileItemFlags.Bridge));
            Assert.Equal(4, Walk(source, Client, 2).StandingZ);
        }

        [Theory]
        [InlineData(-26, false)]
        [InlineData(-25, true)]
        [InlineData(25, true)]
        [InlineData(26, false)]
        public void FlyingNoDiagonalToleranceIsInclusive(int z, bool allowed)
        {
            var source = World();
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, z, 0, TileItemFlags.NoDiagonal));
            var flying = new WalkerCapabilities(MoveProfile.ClientPrediction, isFlying: true);
            var result = Walk(source, flying);
            Assert.Equal(allowed, result.Success);
            if (allowed) { Assert.Equal(z, result.StandingZ); }
            Assert.False(Walk(source, Client).Success);
        }

        [Fact]
        public void SeaHorseRequiresWetLandOrWetObject()
        {
            var seaHorse = new WalkerCapabilities(MoveProfile.ClientStock, onSeaHorse: true);
            var source = World();
            source.SetColumn(Flat(1, 0));
            Assert.False(Walk(source, seaHorse).Success);
            source.SetColumn(Flat(1, 0, 0, Land | LandFlags.Impassable | LandFlags.Wet));
            Assert.True(Walk(source, seaHorse).Success);
            source.SetColumn(new TileColumn(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 0, 1, Surface));
            Assert.False(Walk(source, seaHorse).Success);
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 2, 1, 0, Block | TileItemFlags.Wet));
            Assert.Equal(1, Walk(source, seaHorse).StandingZ);
        }

        [Fact]
        public void HouseEditorExcludesLowerLayersAndTargetsOutsideRectangle()
        {
            var source = World(5);
            var caps = new WalkerCapabilities(MoveProfile.ClientPrediction, house: new ClientHouseBounds(0, 0, 2, 1, 5));
            source.SetColumn(Flat(0, 1, 5));
            Assert.Equal(MoveFailureReason.OutOfBounds, Walk(source, caps, 5, 4).Failure);
            source.SetColumn(Flat(1, 0, 4));
            Assert.False(Walk(source, caps, 5).Success);
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 4, 7, Block));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 2, 5, 1, Surface));
            Assert.Equal(6, Walk(source, caps, 5).StandingZ);
        }

        [Fact]
        public void SmoothDoorsAndMobilePassUseClientBoundaryRules()
        {
            var source = World();
            source.SetColumn(Flat(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 1, 0, 12, Block | TileItemFlags.Door));
            Assert.False(Walk(source, Client).Success);
            var smooth = new WalkerCapabilities(MoveProfile.ClientPrediction, smoothDoors: true);
            Assert.True(Walk(source, smooth).Success);
            source.Add(1, 0, new TileItemSample(TileItemKind.Mobile, 2, 15, 0, 0), ColumnPass.MobileBlocking);
            var check = new WalkerCapabilities(MoveProfile.ClientPrediction, smoothDoors: true, checkMobiles: true);
            Assert.False(Walk(source, check).Success);
            Assert.True(Walk(source, smooth).Success);
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 3, 0, 10,
                Block | TileItemFlags.Door | TileItemFlags.AccessDenied));
            Assert.False(Walk(source, smooth).Success);
        }

        [Theory]
        [InlineData(MoveProfile.ClientPrediction)]
        [InlineData(MoveProfile.ClientStock)]
        public void CanWalkSlidesClockwiseThenCounterclockwiseButExactCrossingNeverSlides(MoveProfile profile)
        {
            var caps = new WalkerCapabilities(profile);
            var source = World();
            source.SetColumn(Flat(1, 0));
            var left = Walk(source, caps, direction: 3);
            Assert.True(left.Success);
            Assert.Equal(2, left.Direction);
            source.SetColumn(Flat(0, 1));
            var right = Walk(source, caps, direction: 3);
            Assert.Equal(4, right.Direction);
            Assert.Equal(0, right.DestX);
            Assert.Equal(1, right.DestY);
            Assert.False(Walk(source, caps, direction: 3, exact: true).Success);
            source.SetColumn(Flat(1, 1));
            Assert.Equal(3, Walk(source, caps, direction: 3, exact: true).Direction);
            source.SetColumn(new TileColumn(1, 0));
            Assert.Equal(4, Walk(source, caps, direction: 3).Direction);
            Assert.Equal(MoveFailureReason.BlockedByCorner, Walk(source, caps, direction: 3, exact: true).Failure);
            var either = new WalkerCapabilities(profile, cornerPolicy: CornerPolicy.EitherSide);
            Assert.True(Walk(source, either, direction: 3, exact: true).Success);
        }

        [Fact]
        public void RetentionLimitDoesNotTruncateOversizedSourceOrDestination()
        {
            var scratch = new ClientSurfaceWorkspace(256);
            var source = World();
            for (int i = 0; i < 300; ++i)
            {
                var ceiling = new TileItemSample(TileItemKind.Static, 1, 100, 1, Block);
                source.Add(0, 0, ceiling);
                source.Add(1, 0, ceiling);
            }
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 2, -5, 10, Surface | TileItemFlags.Bridge));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 3, 7, 0, Surface));
            Assert.Equal(7, Walk(source, Client, scratch: scratch).StandingZ);
            Assert.InRange(scratch.CurrentCapacity, 0, 256);
            Assert.InRange(scratch.TargetCapacity, 0, 256);
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 4, 8, 2, Block));
            Assert.False(Walk(source, Client, scratch: scratch).Success);
        }

        private struct NestedSource : IColumnSource
        {
            public InMemoryColumnSource Outer, Inner;
            public ClientSurfaceWorkspace Scratch;
            public MoveEvalResult Nested;

            public bool TryGetColumn(int x, int y, out TileColumn column) => Outer.TryGetColumn(x, y, out column);

            public void Visit<TVisitor>(in TileColumn column, ColumnPass pass, ref TVisitor visitor)
                where TVisitor : struct, ITileVisitor
            {
                Outer.Visit(column, pass, ref visitor);
                if (column.X == 1 && pass == ColumnPass.Support)
                {
                    Nested = Walk(Inner, Client, 20, scratch: Scratch);
                }
            }
        }

        [Fact]
        public void NestedQueriesCannotOverwriteBorrowedRecords()
        {
            var source = new NestedSource { Outer = World(), Inner = World(20), Scratch = new ClientSurfaceWorkspace() };
            source.Outer.SetColumn(Flat(1, 0, 1));
            source.Inner.SetColumn(Flat(1, 0, 21));
            var footprints = source.Outer;
            var request = new MoveRequest(0, 0, 0, 2, clientScratch: source.Scratch);
            // Repeat with both arrays already retained so writing the wrong buffer would corrupt the outer floor.
            for (int i = 0; i < 3; ++i)
            {
                var outer = ClientSurfaceSolver.EvaluateStep(ref source, ref footprints, request, Client);
                Assert.Equal(21, source.Nested.StandingZ);
                Assert.Equal(1, outer.StandingZ);
            }
        }
    }
}
