using Uohd.Movement;
using Uohd.WorldModels;
using Xunit;

namespace WorldPhysics.Tests
{
    public class TileMovementSolverTests
    {
        private const LandFlags Land = LandFlags.Available | LandFlags.HasLand;
        private const TileItemFlags Surface = TileItemFlags.Surface;
        private const TileItemFlags Block = TileItemFlags.Impassable;
        private static readonly SwimState Player = new SwimState(true, true, true, true);
        private static readonly SwimState Native = new SwimState(true, false, true, false);
        private static readonly WalkerCapabilities Live = new WalkerCapabilities(MoveProfile.ServerLive);

        private static TileColumn Flat(int x, int y, int z = 0, LandFlags flags = Land) =>
            new TileColumn(x, y, flags, rawZ: z, lowZ: z, averageZ: z, topZ: z);

        private static InMemoryColumnSource World(int z = 0)
        {
            var source = InMemoryColumnSource.Create();
            source.SetColumn(Flat(0, 0, z));
            return source;
        }

        private static MoveEvalResult Step(InMemoryColumnSource source, WalkerCapabilities caps, int z = 0,
            int direction = 2, FineTarget target = default(FineTarget))
        {
            var footprints = source;
            var request = new MoveRequest(0, 0, z, direction, true, target,
                caps.IsClient ? new ClientSurfaceWorkspace() : null);
            return TileMovementSolver.CheckMovement(ref source, ref footprints, request, caps);
        }

        [Theory]
        [InlineData(MoveProfile.ServerLive)]
        [InlineData(MoveProfile.ServerFast)]
        [InlineData(MoveProfile.StaticProbe)]
        public void StepChecksRawTopExceptForBridge(MoveProfile profile)
        {
            var caps = new WalkerCapabilities(profile);
            var source = World();
            source.SetColumn(Flat(1, 0, 3));
            Assert.False(Step(source, caps).Success);
            source.SetColumn(Flat(1, 0, 2));
            Assert.Equal(2, Step(source, caps).StandingZ);
            source.SetColumn(new TileColumn(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 0, 3, Surface));
            Assert.False(Step(source, caps).Success);
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 2, 2, 9, Surface | TileItemFlags.Bridge));
            Assert.Equal(6, Step(source, caps).StandingZ);
        }

        [Fact]
        public void StartUsesHighestEligibleCenterWithRawCapAndActorFallback()
        {
            var source = World();
            var request = new MoveRequest(0, 0, 5, 2);
            source.SetColumn(new TileColumn(0, 0, Land, lowZ: -5, averageZ: 1, topZ: 7));
            var slope = TileMovementSolver.GetStartZ(ref source, request, Live);
            Assert.True(slope.Valid);
            Assert.Equal(-5, slope.Low);
            Assert.Equal(7, slope.Top);
            Assert.Equal(1, slope.Center);
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 9, Surface | TileItemFlags.Bridge));
            source.Add(0, 0, new TileItemSample(TileItemKind.Item, 2, 4, 1, Surface));
            source.Add(0, 0, new TileItemSample(TileItemKind.Static, 3, 5, 1, Surface));
            var support = TileMovementSolver.GetStartZ(ref source, request, Live);
            Assert.Equal(4, support.Low);
            Assert.Equal(9, support.Top);
            Assert.Equal(5, support.Center);
            source.SetColumn(new TileColumn(1, 0, Land, lowZ: 11, averageZ: 17, topZ: 23));
            Assert.Equal(17, Step(source, Live, 5).StandingZ);

            source = World();
            source.SetColumn(new TileColumn(0, 0));
            var empty = TileMovementSolver.GetStartZ(ref source, request, Live);
            Assert.False(empty.Valid);
            Assert.Equal(5, empty.Low);
            Assert.Equal(5, empty.Top);
            source.SetColumn(Flat(1, 0, 7));
            Assert.True(Step(source, Live, 5).Success);
            source.SetColumn(Flat(0, 0, 0, LandFlags.None));
            Assert.Equal(MoveFailureReason.InvalidStart, Step(source, Live).Failure);
            Assert.Equal(MoveFailureReason.OutOfBounds, Step(World(), Live).Failure);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(10, 0)]
        [InlineData(11, 20)]
        public void ComparesBothFloorsToActorAndBreaksTiesDownward(int comparison, int expected)
        {
            var source = World();
            source.SetColumn(new TileColumn(0, 0, Land, lowZ: 0, averageZ: 20, topZ: 20));
            source.SetColumn(Flat(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 20, 0, Surface));
            var request = new MoveRequest(0, 0, 20, comparison, 2);
            var footprints = source;
            var result = TileMovementSolver.CheckMovement(ref source, ref footprints, request, Live);
            Assert.True(result.Success);
            Assert.Equal(expected, result.StandingZ);
        }

        [Theory]
        [InlineData(15, false)]
        [InlineData(16, true)]
        [InlineData(-1, true)]
        public void ClearanceUsesOpenIntervalsAndHigherOfStartLowAndLanding(int obstacle, bool allowed)
        {
            var source = World();
            source.SetColumn(Flat(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, obstacle, 1, Block));
            Assert.Equal(allowed, Step(source, Live).Success);
            source.SetColumn(Flat(0, 0, 4));
            if (obstacle == 16) { Assert.False(Step(source, Live, 4).Success); }
        }

        [Fact]
        public void MovablesCanBlockButNeverSupplySupportAndFilteredItemsAreExcluded()
        {
            var source = World();
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 1, 0, 2, Surface | TileItemFlags.Movable));
            Assert.False(Step(source, Live).Success);
            source.SetColumn(Flat(1, 0));
            Assert.False(Step(source, Live).Success);
            var filtered = new WalkerCapabilities(MoveProfile.ServerLive, filterMovable: true);
            Assert.True(Step(source, filtered).Success);
            foreach (TileItemFlags flag in new[] { TileItemFlags.Parented, TileItemFlags.MultiRoot,
                TileItemFlags.OutOfRange, TileItemFlags.HiddenContainer, TileItemFlags.Destroyed, TileItemFlags.Ignored })
            {
                source.Add(1, 0, new TileItemSample(TileItemKind.Item, 5, 0, 10, Block | flag));
            }
            Assert.True(Step(source, filtered).Success);
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 6, 0, 2, Surface));
            Assert.Equal(2, Step(source, filtered).StandingZ);
        }

        [Theory]
        [InlineData(0x0692)]
        [InlineData(0x0846)]
        [InlineData(0x0873)]
        [InlineData(0x06F5)]
        [InlineData(0x06F6)]
        public void DoorExemptionRequiresAccessAndDynamicIdentity(int graphic)
        {
            var caps = new WalkerCapabilities(MoveProfile.ServerLive, ignoreDoors: true);
            var source = World();
            source.SetColumn(Flat(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, graphic, 0, 10, Block));
            Assert.False(Step(source, Live).Success);
            Assert.True(Step(source, caps).Success);
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, graphic, 0, 10, Block | TileItemFlags.AccessDenied));
            Assert.False(Step(source, caps).Success);
            source = World();
            source.SetColumn(Flat(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, graphic, 0, 10, Block));
            Assert.False(Step(source, caps).Success);
        }

        [Fact]
        public void HoverUsesFirstStaticBeforeDynamicsOnlyWhenEnabled()
        {
            var source = World();
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 1, 12, 1, Block | TileItemFlags.Hover));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 2, 9, 1, Block | TileItemFlags.Hover));
            var flying = new WalkerCapabilities(MoveProfile.ServerLive, isFlying: true);
            Assert.Equal(9, Step(source, flying).StandingZ);
            Assert.False(Step(source, Live).Success);
            Assert.False(Step(source, new WalkerCapabilities(MoveProfile.ServerLive, isFlying: true, allowHover: false)).Success);
            Assert.False(Step(source, new WalkerCapabilities(MoveProfile.StaticProbe, isFlying: true)).Success);
        }

        [Fact]
        public void NativeSpecialMovementIsRestrictedToDesignatedRegion()
        {
            var source = InMemoryColumnSource.Create();
            source.SetColumn(Flat(306, 126));
            source.Add(307, 126, new TileItemSample(TileItemKind.Static, 1, 12, 0, 0));
            source.Add(306, 127, new TileItemSample(TileItemKind.Static, 1, 12, 0, 0));
            var footprints = source;
            var caps = new WalkerCapabilities(MoveProfile.ServerLive, nativeSpecialMovement: true);
            var east = new MoveRequest(306, 126, 0, 2);
            var south = new MoveRequest(306, 126, 0, 4);
            Assert.Equal(12, TileMovementSolver.CheckMovement(ref source, ref footprints, east, caps).StandingZ);
            Assert.False(TileMovementSolver.CheckMovement(ref source, ref footprints, east, Live).Success);
            Assert.False(TileMovementSolver.CheckMovement(ref source, ref footprints, south, caps).Success);
        }

        [Fact]
        public void FastMovableFilterOnlySkipsImpassables()
        {
            var source = World();
            source.SetColumn(Flat(1, 0));
            var caps = new WalkerCapabilities(MoveProfile.ServerFast, filterMovable: true);
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 1, 0, 2, Block | TileItemFlags.Movable));
            Assert.True(Step(source, caps).Success);
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 2, 0, 2, Surface | TileItemFlags.Movable));
            Assert.False(Step(source, caps).Success);
        }

        [Theory]
        [InlineData(MoveProfile.ServerLive)]
        [InlineData(MoveProfile.ServerFast)]
        [InlineData(MoveProfile.ClientPrediction)]
        [InlineData(MoveProfile.ClientStock)]
        public void SpellFieldsRespectProfileFacetAndObjectKind(MoveProfile profile)
        {
            foreach (bool felucca in new[] { false, true })
            foreach (TileItemKind kind in new[] { TileItemKind.Static, TileItemKind.Multi, TileItemKind.Item })
            for (int id = 0x3944; id <= 0x3965; ++id)
            {
                int graphic = id == 0x3944 ? 0x0082 : id;
                var source = World();
                source.SetColumn(Flat(1, 0));
                source.Add(1, 0, new TileItemSample(kind, graphic, 0, 10, Block | TileItemFlags.SpellField));
                var caps = new WalkerCapabilities(profile, inFelucca: felucca);
                bool recognized = graphic == 0x0082 || graphic == 0x3946 || graphic == 0x3956 ||
                    (profile == MoveProfile.ClientStock && graphic >= 0x3946 && graphic <= 0x3964);
                bool expected = recognized && kind == TileItemKind.Item && !felucca;
                Assert.True(Step(source, caps).Success == expected, $"{profile} {kind} {graphic:X4} Felucca={felucca}");
                var solid = new WalkerCapabilities(profile, ignoreSpellFields: false, inFelucca: felucca);
                Assert.False(Step(source, solid).Success);
            }
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(6, true)]
        [InlineData(7, false)]
        public void OnlyPlayerCanExtendOrdinaryReachOntoDryBank(int rise, bool expected)
        {
            foreach (MoveProfile profile in new[] { MoveProfile.ServerLive, MoveProfile.ClientPrediction })
            {
                var source = World();
                source.SetColumn(new TileColumn(0, 0, Land | LandFlags.Wet | LandFlags.Impassable,
                    rawZ: 0, lowZ: -3, averageZ: 4, topZ: 10));
                source.SetColumn(Flat(1, 0, rise));
                var caps = new WalkerCapabilities(profile, swimState: Player);
                Assert.Equal(expected, Step(source, caps).Success);
                Assert.Equal(rise > 0 && rise <= 6, SwimPace.CanClimbBank(0, rise));
                source.SetColumn(Flat(1, 0, rise, Land | LandFlags.Wet | LandFlags.Impassable));
                Assert.Equal(rise <= 2, Step(source, caps).Success);
                source.SetColumn(Flat(1, 0, rise, Land | LandFlags.Impassable));
                Assert.False(Step(source, caps).Success);
                source.SetColumn(new TileColumn(1, 0));
                source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, rise, 0, Surface));
                Assert.Equal(rise <= 2, Step(source, caps).Success);
            }
        }

        [Fact]
        public void NativeWaterUsesCenterAndPlayerUsesRawPlaneWithSeabedException()
        {
            var source = World();
            var swim = new WalkerCapabilities(MoveProfile.ServerLive, swimState: Native, cantWalk: true);
            var player = new WalkerCapabilities(MoveProfile.ServerLive, swimState: Player);
            source.SetColumn(Flat(1, 0));
            Assert.False(Step(source, swim).Success);
            source.SetColumn(new TileColumn(1, 0, Land | LandFlags.Impassable | LandFlags.Wet,
                rawZ: 1, lowZ: -2, averageZ: 5, topZ: 9));
            Assert.Equal(5, Step(source, swim).StandingZ);
            Assert.Equal(1, Step(source, player).StandingZ);
            Assert.False(Step(source, Live).Success);
            source.SetColumn(new TileColumn(1, 0, Land | LandFlags.Impassable, lowZ: -2, averageZ: 4, topZ: 8));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 1, 0, Block | TileItemFlags.Wet));
            Assert.False(Step(source, swim).Success);
            Assert.Equal(1, Step(source, player).StandingZ);
            Assert.Equal(1, Step(source, new WalkerCapabilities(MoveProfile.ClientPrediction, swimState: Player)).StandingZ);
            source.SetColumn(new TileColumn(1, 0, Land | LandFlags.Impassable, lowZ: 2, averageZ: 4, topZ: 8));
            Assert.False(Step(source, player).Success);
        }

        [Theory]
        [InlineData(14, false)]
        [InlineData(15, true)]
        [InlineData(-14, false)]
        [InlineData(-15, true)]
        public void MobileBlockingUsesFifteenZAndRespectsPassFilters(int z, bool allowed)
        {
            var source = World();
            source.SetColumn(Flat(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Mobile, 1, 0, 0, TileItemFlags.IgnoreMobile));
            source.Add(1, 0, new TileItemSample(TileItemKind.Mobile, 2, z, 0, 0), ColumnPass.MobileBlocking);
            var result = Step(source, new WalkerCapabilities(MoveProfile.ServerLive, checkMobiles: true));
            Assert.Equal(allowed ? MoveFailureReason.None : MoveFailureReason.BlockedByMobile, result.Failure);
            Assert.True(Step(source, Live).Success);
        }

        [Theory]
        [InlineData(CornerPolicy.BothSides, 0, false)]
        [InlineData(CornerPolicy.BothSides, 1, false)]
        [InlineData(CornerPolicy.BothSides, 2, true)]
        [InlineData(CornerPolicy.EitherSide, 0, false)]
        [InlineData(CornerPolicy.EitherSide, 1, true)]
        [InlineData(CornerPolicy.EitherSide, 2, true)]
        [InlineData(CornerPolicy.None, 0, true)]
        public void ServerCornersNeverSlide(CornerPolicy policy, int sides, bool allowed)
        {
            var source = World();
            source.SetColumn(Flat(1, 1));
            if (sides >= 1) { source.SetColumn(Flat(1, 0)); }
            if (sides >= 2) { source.SetColumn(Flat(0, 1)); }
            var result = Step(source, new WalkerCapabilities(MoveProfile.ServerLive, cornerPolicy: policy), direction: 3);
            Assert.Equal(allowed ? MoveFailureReason.None : MoveFailureReason.BlockedByCorner, result.Failure);
            Assert.Equal(3, result.Direction);
        }

        [Fact]
        public void SideMobileChecksUseFloorNearestComparisonZ()
        {
            var source = World();
            source.SetColumn(new TileColumn(0, 0, Land, lowZ: 0, averageZ: 20, topZ: 20));
            source.SetColumn(Flat(1, 1));
            source.SetColumn(Flat(1, 0));
            source.SetColumn(Flat(0, 1));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 20, 0, Surface));
            source.Add(1, 0, new TileItemSample(TileItemKind.Mobile, 2, 0, 0, 0));
            var caps = new WalkerCapabilities(MoveProfile.ServerLive, checkMobiles: true);
            // Comparison Z is 20 (original feet), so the side probe picks the clear static at Z 20 rather than Z 0.
            Assert.Equal(MoveFailureReason.None, Step(source, caps, 20, 3).Failure);
            source.Add(1, 0, new TileItemSample(TileItemKind.Mobile, 3, 20, 0, 0));
            Assert.Equal(MoveFailureReason.BlockedByCorner, Step(source, caps, 20, 3).Failure);
        }

        [Fact]
        public void NativeSwimmerParityMatchesLiveAndStaticProbe()
        {
            var source = World();
            var wetOnly = LandFlags.Available | LandFlags.HasLand | LandFlags.Wet;
            source.SetColumn(new TileColumn(0, 0, wetOnly, lowZ: 0, averageZ: 0, topZ: 0));
            source.SetColumn(new TileColumn(1, 0, wetOnly, lowZ: 0, averageZ: 0, topZ: 0));
            var swim = new SwimState(true, false, true, false);

            var servLive = new WalkerCapabilities(MoveProfile.ServerLive, swimState: swim, cantWalk: true, includeMultis: true);
            var servProbe = new WalkerCapabilities(MoveProfile.StaticProbe, swimState: swim, cantWalk: true, includeMultis: true);
            Assert.True(Step(source, servLive, 0, 2).Success);
            Assert.True(Step(source, servProbe, 0, 2).Success);

            var modLive = new WalkerCapabilities(MoveProfile.ServerLive, swimState: swim, cantWalk: true, includeMultis: true, strictImpassableWetLand: true);
            var modProbe = new WalkerCapabilities(MoveProfile.StaticProbe, swimState: swim, cantWalk: true, includeMultis: true, strictImpassableWetLand: true);
            Assert.False(Step(source, modLive, 0, 2).Success);
            Assert.False(Step(source, modProbe, 0, 2).Success);

            // Mixed dry/wet source statics: CantWalk excludes dry source support in both profiles.
            var mixed = World();
            mixed.SetColumn(new TileColumn(0, 0, wetOnly | LandFlags.Impassable, lowZ: -10, averageZ: -10, topZ: -10));
            mixed.SetColumn(new TileColumn(1, 0, wetOnly | LandFlags.Impassable, lowZ: -10, averageZ: -10, topZ: -10));
            mixed.Add(0, 0, new TileItemSample(TileItemKind.Static, 1, 0, 0, TileItemFlags.Wet));
            mixed.Add(0, 0, new TileItemSample(TileItemKind.Static, 2, 10, 0, Surface));
            mixed.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 0, 0, TileItemFlags.Wet));
            var req = new MoveRequest(0, 0, 10, 2);
            var liveStart = TileMovementSolver.GetStartZ(ref mixed, req, modLive);
            var probeStart = TileMovementSolver.GetStartZ(ref mixed, req, modProbe);
            Assert.Equal(liveStart.Center, probeStart.Center);
            Assert.Equal(0, liveStart.Center);
        }

        [Fact]
        public void StaticProbeUsesLowForRankingAndIgnoresDynamicObstaclesAndPartners()
        {
            var source = World();
            source.SetColumn(new TileColumn(0, 0, Land, lowZ: 0, averageZ: 12, topZ: 20));
            source.SetColumn(Flat(1, 1));
            source.Add(1, 1, new TileItemSample(TileItemKind.Static, 1, 20, 0, Surface));
            source.Add(1, 1, new TileItemSample(TileItemKind.Item, 2, 0, 10, Block));
            source.Add(1, 1, new TileItemSample(TileItemKind.Mobile, 3, 0, 0, 0));
            var caps = new WalkerCapabilities(MoveProfile.StaticProbe, checkMobiles: true);
            var result = Step(source, caps, 12, 3);
            Assert.True(result.Success);
            Assert.Equal(0, result.StandingZ);
            source.Add(1, 1, new TileItemSample(TileItemKind.Multi, 4, 0, 1, Block));
            Assert.Equal(20, Step(source, caps, 12, 3).StandingZ);
            source.Add(1, 0, new TileItemSample(TileItemKind.Multi, 1, 0, 1, Surface));
            Assert.False(Step(source, caps, 12).Success);
            Assert.True(Step(source, new WalkerCapabilities(MoveProfile.StaticProbe, includeMultis: true), 12).Success);
            source.SetColumn(Flat(0, 1, -128));
            Assert.Equal(-127, Step(source, caps, 12, 4).StandingZ);
            Assert.Equal(127, TileMovementSolver.ClampProbeZ(130));
        }

        [Fact]
        public void StaticSwimProbeUsesFirstWetStaticAndLandCenterAheadOfStatics()
        {
            var source = World();
            var caps = new WalkerCapabilities(MoveProfile.StaticProbe, swimState: Native, cantWalk: true);
            source.Add(1, 0, new TileItemSample(TileItemKind.Item, 3, 0, 0, TileItemFlags.Wet));
            Assert.Equal(int.MinValue, TileMovementSolver.ComputeSwimStandingZ(ref source, 1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 1, 0, 3, TileItemFlags.Wet | TileItemFlags.Bridge));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 2, 2, 0, TileItemFlags.Wet));
            Assert.Equal(1, TileMovementSolver.ComputeSwimStandingZ(ref source, 1, 0));
            Assert.Equal(1, Step(source, caps).StandingZ);
            source.SetColumn(new TileColumn(1, 0, Land | LandFlags.Wet | LandFlags.Impassable,
                rawZ: 0, lowZ: -3, averageZ: 5, topZ: 10));
            Assert.Equal(5, TileMovementSolver.ComputeSwimStandingZ(ref source, 1, 0));
            Assert.Equal(5, Step(source, caps).StandingZ);
        }

        [Theory]
        [InlineData(MoveProfile.ServerLive)]
        [InlineData(MoveProfile.ClientPrediction)]
        public void FineExemptionRequiresMatchingTargetAndFootprint(MoveProfile profile)
        {
            var source = World();
            source.SetColumn(Flat(1, 0));
            source.Add(1, 0, new TileItemSample(TileItemKind.Static, 42, 0, 8, Block));
            var caps = new WalkerCapabilities(profile);
            Assert.False(Step(source, caps, target: new FineTarget(1, 0)).Success);
            source.SetRows(42, new uint[22]);
            Assert.False(Step(source, caps, target: new FineTarget(1, 1)).Success);
            Assert.True(Step(source, caps, target: new FineTarget(1, 0)).Success);
        }
    }
}
