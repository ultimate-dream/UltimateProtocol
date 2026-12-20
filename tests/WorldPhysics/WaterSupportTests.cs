using System;
using Uohd.Movement;
using Uohd.WorldModels;
using Xunit;

namespace WorldPhysics.Tests
{
    public class WaterSupportTests
    {
        private const LandFlags Land = LandFlags.Available | LandFlags.HasLand;
        private const TileItemFlags Dry = TileItemFlags.Surface;

        private static InMemoryColumnSource Water()
        {
            var source = InMemoryColumnSource.Create();
            source.SetColumn(new TileColumn(1, 2, Land | LandFlags.Wet, rawZ: 4, lowZ: 1, averageZ: 6, topZ: 8));
            return source;
        }

        [Fact]
        public void NestedSupportScansAndLandingChecksDoNotAllocate()
        {
            var source = Water();
            source.Add(1, 2, new TileItemSample(TileItemKind.Static, 1, 4, 0, Dry));
            source.Add(1, 2, new TileItemSample(TileItemKind.Multi, 2, 6, 0, TileItemFlags.Wet));
            int z;
            Assert.True(WaterSupport.TryGetWetSupportZ(ref source, 1, 2, 4, out z));
            Assert.True(WaterSupport.CanFitWetLanding(ref source, 1, 2, z, 16));
            long before = GC.GetAllocatedBytesForCurrentThread();
            int fits = 0;
            for (int i = 0; i < 100; i++)
            {
                if (WaterSupport.TryGetWetSupportZ(ref source, 1, 2, 4, out z) &&
                    WaterSupport.CanFitWetLanding(ref source, 1, 2, z, 16)) { fits++; }
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(100, fits);
            Assert.Equal(before, after);
        }

        [Fact]
        public void LandUsesRawWetZAndAverageDryZAndSkipsIgnoredOrUnavailableLand()
        {
            var source = Water();
            Assert.True(WaterSupport.IsWetSupportAt(ref source, 1, 2, 4));
            Assert.False(WaterSupport.IsWetSupportAt(ref source, 1, 2, 6));
            source.SetColumn(new TileColumn(1, 2, Land, rawZ: 4, averageZ: 6));
            Assert.False(WaterSupport.HasDrySupportAt(ref source, 1, 2, 4));
            Assert.True(WaterSupport.HasDrySupportAt(ref source, 1, 2, 6));
            source.SetColumn(new TileColumn(1, 2, Land | LandFlags.Ignored | LandFlags.Wet, rawZ: 4));
            int wetZ;
            Assert.False(WaterSupport.TryGetWetSupportZ(ref source, 1, 2, 4, out wetZ));
            Assert.Equal(0, wetZ);
            Assert.False(WaterSupport.CanFitWetLanding(ref source, -1, 2, 0, 16));
            source.SetColumn(new TileColumn(1, 2, LandFlags.HasLand | LandFlags.Wet));
            Assert.False(WaterSupport.IsWetSupportAt(ref source, 1, 2, 0));
        }

        [Fact]
        public void NearestPreservesLandAndStaticTiesAndSkipsDryPlanesDuringNestedScans()
        {
            var source = Water();
            source.Add(1, 2, new TileItemSample(TileItemKind.Static, 1, 0, 7, TileItemFlags.Wet | TileItemFlags.Bridge));
            source.Add(1, 2, new TileItemSample(TileItemKind.Multi, 2, 3, 2, TileItemFlags.Wet));
            source.Add(1, 2, new TileItemSample(TileItemKind.Static, 3, 5, 1, TileItemFlags.Wet));
            int z;
            Assert.True(WaterSupport.TryGetWetSupportZ(ref source, 1, 2, 4, out z));
            Assert.Equal(4, z);
            source.Add(1, 2, new TileItemSample(TileItemKind.Static, 4, 2, 2, Dry));
            Assert.True(WaterSupport.TryGetWetSupportZ(ref source, 1, 2, 4, out z));
            Assert.Equal(3, z);
            source.Add(1, 2, new TileItemSample(TileItemKind.Multi, 5, 3, 0, Dry));
            Assert.True(WaterSupport.TryGetWetSupportZ(ref source, 1, 2, 4, out z));
            Assert.Equal(5, z);
            Assert.True(WaterSupport.TryGetWetSupportZ(ref source, 1, 2, 9, out z));
            Assert.Equal(6, z);
            source.SetColumn(new TileColumn(1, 2, Land | LandFlags.Wet, rawZ: 8));
            Assert.True(WaterSupport.TryGetWetSupportZ(ref source, 1, 2, 7, out z));
            Assert.Equal(8, z);
        }

        [Fact]
        public void DynamicItemsCanOverrideExactWaterButCannotSupplyIt()
        {
            var source = Water();
            source.Add(1, 2, new TileItemSample(TileItemKind.Item, 1, 0, 9, TileItemFlags.Wet | TileItemFlags.Visible));
            Assert.False(WaterSupport.IsWetSupportAt(ref source, 1, 2, 9));
            source.Add(1, 2, new TileItemSample(TileItemKind.Item, 1, 0, 4, Dry));
            foreach (TileItemFlags reason in new[] { TileItemFlags.Parented, TileItemFlags.MultiRoot,
                TileItemFlags.OutOfRange, TileItemFlags.Impassable, TileItemFlags.Destroyed, TileItemFlags.Wet })
            {
                source.Add(1, 2, new TileItemSample(TileItemKind.Item, 1, 0, 4, Dry | TileItemFlags.Visible | reason));
            }
            Assert.True(WaterSupport.IsWetSupportAt(ref source, 1, 2, 4));
            source.Add(1, 2, new TileItemSample(TileItemKind.Item, 1, 0, 9, Dry | TileItemFlags.Visible | TileItemFlags.Bridge));
            Assert.True(WaterSupport.HasDrySupportAt(ref source, 1, 2, 4));
            Assert.False(WaterSupport.IsWetSupportAt(ref source, 1, 2, 4));
            Assert.False(WaterSupport.CanFitWetLanding(ref source, 1, 2, 4, 16));
        }

        [Fact]
        public void LandingRequiresExactWaterAndRespectsLowCornerOfImpassableLand()
        {
            var source = Water();
            Assert.False(WaterSupport.CanFitWetLanding(ref source, 1, 2, 5, 16));
            source.Add(1, 2, new TileItemSample(TileItemKind.Multi, 1, 4, 0, TileItemFlags.Wet | TileItemFlags.Impassable));
            source.SetColumn(new TileColumn(1, 2, Land | LandFlags.Impassable, lowZ: 5, averageZ: 8));
            Assert.False(WaterSupport.CanFitWetLanding(ref source, 1, 2, 4, 16));
            source.SetColumn(new TileColumn(1, 2, Land | LandFlags.Impassable, lowZ: 4, averageZ: 8));
            Assert.True(WaterSupport.CanFitWetLanding(ref source, 1, 2, 4, 16));
        }

        [Fact]
        public void LandingUsesStrictIntervalsAndIndependentEligibilityForFitAndMobiles()
        {
            var source = Water();
            source.Add(1, 2, new TileItemSample(TileItemKind.Static, 1, 0, 4, TileItemFlags.Impassable));
            source.Add(1, 2, new TileItemSample(TileItemKind.Multi, 1, 20, 4, Dry));
            source.Add(1, 2, new TileItemSample(TileItemKind.Mobile, 1, -12, 0, TileItemFlags.None));
            source.Add(1, 2, new TileItemSample(TileItemKind.Mobile, 1, 4, 0, TileItemFlags.IgnoreMobile));
            foreach (TileItemFlags reason in new[] { TileItemFlags.Parented, TileItemFlags.MultiRoot, TileItemFlags.OutOfRange })
            {
                source.Add(1, 2, new TileItemSample(TileItemKind.Item, 1, 4, 1, TileItemFlags.BlocksFit | reason));
            }
            Assert.True(WaterSupport.CanFitWetLanding(ref source, 1, 2, 4, 16));

            foreach (var blocker in new[]
            {
                new TileItemSample(TileItemKind.Static, 1, 19, 1, Dry),
                new TileItemSample(TileItemKind.Multi, 2, 0, 5, TileItemFlags.Impassable),
                new TileItemSample(TileItemKind.Item, 3, 4, 1, TileItemFlags.BlocksFit),
                new TileItemSample(TileItemKind.Mobile, 4, -11, 0, TileItemFlags.None)
            })
            {
                var blocked = Water();
                blocked.Add(1, 2, blocker, ColumnPass.WetLanding);
                Assert.False(WaterSupport.CanFitWetLanding(ref blocked, 1, 2, 4, 16));
            }
        }

        [Fact]
        public void LandingHintOnlyAffectsTraversalWhileNativeSwimmersAlwaysSweepWet()
        {
            var player = new SwimCapabilities(false, true, true, true, false, false);
            SwimState landing = WaterSupport.Resolve(player, false, true);
            Assert.True(landing.CanTraverseWet && landing.PlayerSwimming);
            Assert.False(landing.SweepAsSwimming || landing.UseSwimPace);
            SwimState standing = WaterSupport.Resolve(player, true, false);
            Assert.True(standing.CanTraverseWet && standing.PlayerSwimming && standing.SweepAsSwimming && standing.UseSwimPace);
            var creature = new SwimCapabilities(true, false, true, false, false, false);
            SwimState native = WaterSupport.Resolve(creature, false, false);
            Assert.True(native.CanTraverseWet && native.SweepAsSwimming);
            Assert.False(native.PlayerSwimming || native.UseSwimPace);
            var playback = new SwimCapabilities(false, false, true, true, false, false, clientAnimEligible: true);
            Assert.True(WaterSupport.Resolve(playback, true, false).UseSwimPace);
        }

        [Fact]
        public void HumanRestrictionsApplyToBothExactAndHintedSupport()
        {
            foreach (var excluded in new[]
            {
                new SwimCapabilities(false, false, true, true, false, false),
                new SwimCapabilities(false, true, false, true, false, false),
                new SwimCapabilities(false, true, true, false, false, false),
                new SwimCapabilities(false, true, true, true, true, false),
                new SwimCapabilities(false, true, true, true, false, true),
                new SwimCapabilities(false, true, true, true, false, false, drivingBoat: true)
            })
            {
                SwimState state = WaterSupport.Resolve(excluded, true, true);
                Assert.False(state.CanTraverseWet || state.PlayerSwimming || state.SweepAsSwimming || state.UseSwimPace);
            }
        }
    }
}
