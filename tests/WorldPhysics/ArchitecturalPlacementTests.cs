using System;
using Uohd.WorldModels;
using Xunit;

namespace WorldPhysics.Tests
{
    // Cases follow ClassicUO's WorldModelArchOpening, WorldModelMasonryJoins and WorldModelBridgeJoins.
    public class ArchitecturalPlacementTests
    {
        private const TileItemFlags Wall = TileItemFlags.Wall;
        private const int X0 = 100, Y0 = 200;

        private static InMemoryColumnSource World()
        {
            return InMemoryColumnSource.Create();
        }

        // A south-facing run steps along X, an east-facing (alongY) run along Y.
        private static void Put(InMemoryColumnSource w, bool alongY, int step, int z, int graphic,
            TileItemFlags flags = TileItemFlags.None, int height = 20, TileItemKind kind = TileItemKind.Static)
        {
            w.Add(X0 + (alongY ? 0 : step), Y0 + (alongY ? step : 0),
                new TileItemSample(kind, graphic, z, height, flags));
        }

        private static PlacedTile At(bool alongY, int step, int z, int graphic,
            TileItemFlags flags = TileItemFlags.None)
        {
            return new PlacedTile(X0 + (alongY ? 0 : step), Y0 + (alongY ? step : 0), z, (ushort)graphic, flags);
        }

        private static bool Resolve(InMemoryColumnSource w, PlacedTile tile, out ArchOpeningInfo opening,
            bool brick = true)
        {
            return ArchitecturalPlacement.TryResolveArch(ref w, tile, brick, out opening);
        }

        private static ArchOpeningInfo Expect(InMemoryColumnSource w, PlacedTile tile, bool brick = true)
        {
            ArchOpeningInfo opening;
            Assert.True(Resolve(w, tile, out opening, brick));
            return opening;
        }

        private static void ExpectNone(InMemoryColumnSource w, PlacedTile tile, bool brick = true)
        {
            ArchOpeningInfo opening;
            Assert.False(Resolve(w, tile, out opening, brick));
        }

        private static void AssertOpening(ArchOpeningInfo o, bool alongY, int offset, int separation,
            ArchSection section, bool separateCenter = false, float courseHeight = 20)
        {
            Assert.Equal(alongY, o.AlongY);
            Assert.Equal(offset, o.Offset);
            Assert.Equal(separation, o.Separation);
            Assert.Equal(section, o.Section);
            Assert.Equal(separateCenter, o.SeparateCenter);
            Assert.Equal(courseHeight, o.CourseHeight);
        }

        // ------------------------------------------------------------------ sections

        [Fact]
        public void NineSectionsInClassicUOOrder()
        {
            var names = Enum.GetNames(typeof(ArchSection));
            Assert.Equal(new[]
            {
                "Sandstone", "Plaster", "RoofSandstone", "Brick", "ShortSandstone", "ColumnSandstone",
                "BridgeStone", "CourtStone", "Fieldstone"
            }, names);
        }

        [Theory]
        [InlineData(ArchSection.Brick, 2, 18.5f, 17f, 55f, 11f, false)]
        [InlineData(ArchSection.BridgeStone, 0, 17.5f, 12f, 12f, 11f, true)]
        [InlineData(ArchSection.CourtStone, 3, 18.5f, 13f, 79f, 11f, true)]
        [InlineData(ArchSection.Fieldstone, 3, 18.5f, 14f, 80f, 11f, true)]
        [InlineData(ArchSection.ShortSandstone, 1, 16.5f, 12f, 28f, 11.5f, true)]
        [InlineData(ArchSection.ColumnSandstone, 1, 9.5f, 12f, 34f, 0f, true)]
        [InlineData(ArchSection.Plaster, 1, 17.75f, 17f, 33f, 9f, false)]
        [InlineData(ArchSection.Plaster, 3, 19.5f, 17f, 77f, 9f, false)]
        [InlineData(ArchSection.RoofSandstone, 1, 17.75f, 12f, 34f, 11f, true)]
        [InlineData(ArchSection.RoofSandstone, 2, 19.5f, 12f, 56f, 11f, true)]
        public void SectionProfilesMatchClassicUO(ArchSection section, int separation, float crown, float inner,
            float span, float spring, bool capTop)
        {
            var o = new ArchOpeningInfo(false, 0, separation, section);
            Assert.Equal(crown, o.Crown);
            Assert.Equal(inner, o.Inner);
            Assert.Equal(span, o.Span);
            Assert.Equal(spring, o.Spring);
            Assert.Equal(capTop, o.CapTop);
            Assert.Equal(section == ArchSection.ShortSandstone ? 8f : 0f, o.Start);
            Assert.Equal(section == ArchSection.CourtStone || section == ArchSection.Fieldstone, o.StoneCoping);
            Assert.Equal(section == ArchSection.ColumnSandstone, o.OnColumns);
            Assert.Equal(separation * 22, o.Last);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(6)]
        public void SandstoneCrownReachesTheCourseAtTheGapEnds(int separation)
        {
            var o = new ArchOpeningInfo(false, 0, separation);
            float x = 2f * (separation * 22) / (separation * 22 + 12) - 1;
            float rise = (float)Math.Sqrt(1 - x * x);
            Assert.Equal(Math.Max(22.5f, 11 + 9 / rise + .45f), o.Crown);
            Assert.True(o.CrossesCourse);
            Assert.False(o.OwnsSpandrel);
            Assert.True(o.Height(o.Last) >= 20 - 1e-4f);
            Assert.Equal(o.Crown, o.Height(o.Span / 2), 4);
            Assert.Equal(o.Spring, o.Height(0), 4);
        }

        [Fact]
        public void SpandrelDividesAtATileBoundary()
        {
            var left = new ArchOpeningInfo(true, 0, 3, ArchSection.Plaster);
            var right = new ArchOpeningInfo(true, 66, 3, ArchSection.Plaster);
            Assert.True(left.OwnsSpandrel);
            Assert.Equal(0, left.LowerStart);
            Assert.Equal(44, left.LowerEnd);
            Assert.Equal(44 - 66, right.LowerStart);
            Assert.Equal(22, right.LowerEnd);
            Assert.False(new ArchOpeningInfo(true, 0, 2, ArchSection.RoofSandstone, true).OwnsSpandrel);
            Assert.True(new ArchOpeningInfo(true, 0, 2, ArchSection.RoofSandstone).StoreySandstone);
            Assert.False(new ArchOpeningInfo(true, 0, 3, ArchSection.RoofSandstone).StoreySandstone);
        }

        // ------------------------------------------------------------------ classifiers

        [Fact]
        public void GraphicClassifiers()
        {
            for (ushort g = 0x016D; g <= 0x0170; g++) Assert.True(ArchitecturalPlacement.IsSandstoneEnd(g));
            Assert.False(ArchitecturalPlacement.IsSandstoneEnd(0x0171));
            Assert.True(ArchitecturalPlacement.IsSandstoneCenter(0x0171));
            Assert.True(ArchitecturalPlacement.IsSandstoneCenter(0x0172));
            foreach (ushort g in new ushort[] { 0x013D, 0x0140, 0x018A, 0x0193, 0x016D, 0x0046, 0x0049, 0x006E, 0x002C })
                Assert.True(ArchitecturalPlacement.IsHalf(g));
            foreach (ushort g in new ushort[] { 0x0171, 0x0194, 0x0199, 0x0053, 0x0057 })
                Assert.False(ArchitecturalPlacement.IsHalf(g));
            foreach (ushort g in new ushort[] { 0x0199, 0x019A, 0x0165, 0x0166 })
                Assert.True(ArchitecturalPlacement.IsCourse(g));
            Assert.Equal(0x0034, ArchitecturalPlacement.BrickMaterial(0x0053));
            Assert.Equal(0x0035, ArchitecturalPlacement.BrickMaterial(0x0054));
            Assert.Equal(0x0035, ArchitecturalPlacement.BrickMaterial(0x0046));
            Assert.Equal(0x0034, ArchitecturalPlacement.BrickSpandrelMaterial(0x004A));
            Assert.Equal(0x0035, ArchitecturalPlacement.BrickSpandrelMaterial(0x004B));
            Assert.Equal(0x0035, ArchitecturalPlacement.BrickSpandrelMaterial(0x004C));
            Assert.Equal(0, ArchitecturalPlacement.BrickSpandrelMaterial(0x0053));
            Assert.Equal(0x0137, ArchitecturalPlacement.ArchMaterial(0x013D, true));
            Assert.Equal(0x0136, ArchitecturalPlacement.ArchMaterial(0x013E, false));
            Assert.Equal(0x015F, ArchitecturalPlacement.ArchMaterial(0x016F, true));
            Assert.Equal(0x0160, ArchitecturalPlacement.ArchMaterial(0x0170, false));
            Assert.Equal(0x0058, ArchitecturalPlacement.ArchMaterial(0x006F, false));
            Assert.Equal(0x0034, ArchitecturalPlacement.ArchMaterial(0x0047, false));
        }

        [Theory]
        [InlineData(0x006E, 0x0057, true)]
        [InlineData(0x0071, 0x0057, true)]
        [InlineData(0x006F, 0x0058, false)]
        [InlineData(0x0070, 0x0058, false)]
        [InlineData(0x002A, 0x001B, true)]
        [InlineData(0x002B, 0x001B, true)]
        [InlineData(0x0029, 0x001C, false)]
        [InlineData(0x002C, 0x001C, false)]
        public void StoneHalvesBelongToTheirWall(int half, int wall, bool alongY)
        {
            Assert.Equal(wall, ArchitecturalPlacement.CourtWall((ushort)half));
            Assert.Equal(alongY, ArchitecturalPlacement.ArchAlongY((ushort)half));
        }

        [Theory]
        [InlineData(0x018C, 1)] [InlineData(0x018E, 1)] [InlineData(0x0193, 1)]
        [InlineData(0x018D, 2)] [InlineData(0x0192, 2)]
        [InlineData(0x018A, 3)] [InlineData(0x018F, 3)] [InlineData(0x0191, 3)]
        [InlineData(0x018B, 4)] [InlineData(0x0190, 4)]
        [InlineData(0x0194, 0)]
        public void ShortSandstoneHalves(int graphic, int half)
        {
            Assert.Equal(half, ArchitecturalPlacement.ShortSandstoneHalf((ushort)graphic));
            if (half != 0) Assert.Equal(half >= 3, ArchitecturalPlacement.ArchAlongY((ushort)graphic));
        }

        // ------------------------------------------------------------------ sandstone with courses

        private static InMemoryColumnSource Gabled(bool alongY, int separation, int band, TileItemFlags bandFlags = Wall,
            bool center = false)
        {
            var w = World();
            Put(w, alongY, 0, 0, alongY ? 0x016F : 0x0170);
            Put(w, alongY, separation, 0, alongY ? 0x016E : 0x016D);
            if (center) Put(w, alongY, 1, 0, alongY ? 0x0171 : 0x0172);
            for (int s = 0; s <= separation; s++) Put(w, alongY, s, 20, band, bandFlags, 20);
            return w;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThreeTileGableFormJoinsFromBothEndsAndTheCourse(bool alongY)
        {
            int gable = alongY ? 0x019A : 0x0199;
            var w = Gabled(alongY, 2, gable);
            AssertOpening(Expect(w, At(alongY, 0, 0, alongY ? 0x016F : 0x0170)), alongY, 0, 2, ArchSection.RoofSandstone);
            AssertOpening(Expect(w, At(alongY, 2, 0, alongY ? 0x016E : 0x016D)), alongY, 44, 2, ArchSection.RoofSandstone);
            AssertOpening(Expect(w, At(alongY, 1, 20, gable)), alongY, 22, 2, ArchSection.RoofSandstone);
            AssertOpening(Expect(w, At(alongY, 0, 20, gable)), alongY, 0, 2, ArchSection.RoofSandstone);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(6)]
        public void LintelCarriesWiderSandstoneOpenings(int separation)
        {
            var w = Gabled(false, separation, 0x0165);
            AssertOpening(Expect(w, At(false, 0, 0, 0x0170)), false, 0, separation, ArchSection.Sandstone);
            AssertOpening(Expect(w, At(false, separation, 0, 0x016D)), false, separation * 22, separation, ArchSection.Sandstone);
            AssertOpening(Expect(w, At(false, separation - 1, 20, 0x0165)), false, (separation - 1) * 22, separation,
                ArchSection.Sandstone);
        }

        [Fact]
        public void LintelLimitIsSixTiles()
        {
            var w = Gabled(false, 7, 0x0165);
            ExpectNone(w, At(false, 0, 0, 0x0170));
            ExpectNone(w, At(false, 7, 0, 0x016D));
        }

        [Fact]
        public void GableCoursesOnlyCarryTheThreeTileForm()
        {
            var w = Gabled(false, 3, 0x0199);
            ExpectNone(w, At(false, 0, 0, 0x0170));
            ExpectNone(w, At(false, 3, 0, 0x016D));
            ExpectNone(w, At(false, 1, 20, 0x0199));
        }

        [Fact]
        public void CourseMustMatchTheBandOverTheLeftEnd()
        {
            var w = Gabled(false, 3, 0x0165);
            ExpectNone(w, At(false, 1, 20, 0x0199));
        }

        [Fact]
        public void BrokenCourseOrAWallInTheGapStopsTheSpan()
        {
            var w = World();
            Put(w, false, 0, 0, 0x0170);
            Put(w, false, 3, 0, 0x016D);
            foreach (int s in new[] { 0, 1, 3 }) Put(w, false, s, 20, 0x0165, Wall);
            ExpectNone(w, At(false, 0, 0, 0x0170));

            w = Gabled(false, 3, 0x0165);
            Put(w, false, 1, 0, 0x0160, Wall);
            ExpectNone(w, At(false, 0, 0, 0x0170));
        }

        [Fact]
        public void AuthoredSandstoneCenterTakesPrecedence()
        {
            foreach (bool alongY in new[] { false, true })
            {
                var w = Gabled(alongY, 2, alongY ? 0x019A : 0x0199, Wall, center: true);
                AssertOpening(Expect(w, At(alongY, 0, 0, alongY ? 0x016F : 0x0170)), alongY, 0, 2,
                    ArchSection.RoofSandstone, separateCenter: true);
                AssertOpening(Expect(w, At(alongY, 1, 0, alongY ? 0x0171 : 0x0172)), alongY, 22, 2,
                    ArchSection.RoofSandstone, separateCenter: true);
                AssertOpening(Expect(w, At(alongY, 2, 0, alongY ? 0x016E : 0x016D)), alongY, 44, 2,
                    ArchSection.RoofSandstone, separateCenter: true);
            }
        }

        [Fact]
        public void CenterWithoutBothEndsIsNoOpening()
        {
            var w = World();
            Put(w, false, 1, 0, 0x0172);
            Put(w, false, 0, 0, 0x0170);
            ExpectNone(w, At(false, 1, 0, 0x0172));
            // An incomplete center never falls back to a colonnade or course search.
            w = World();
            Put(w, false, 0, 0, 0x0170);
            Put(w, false, 2, 0, 0x0172);
            ExpectNone(w, At(false, 2, 0, 0x0172));
            // A center of the wrong axis does not complete the form.
            w = World();
            Put(w, false, 0, 0, 0x0170);
            Put(w, false, 1, 0, 0x0171);
            Put(w, false, 2, 0, 0x016D);
            AssertOpening(Expect(w, At(false, 0, 0, 0x0170)), false, 0, 2, ArchSection.RoofSandstone);
        }

        // ------------------------------------------------------------------ colonnades

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void ColonnadesWithoutACourseJoin(int separation)
        {
            var w = World();
            Put(w, true, 0, 0, 0x016F);
            Put(w, true, separation, 0, 0x016E);
            AssertOpening(Expect(w, At(true, 0, 0, 0x016F)), true, 0, separation, ArchSection.RoofSandstone);
            AssertOpening(Expect(w, At(true, separation, 0, 0x016E)), true, separation * 22, separation,
                ArchSection.RoofSandstone);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        public void ColonnadesNeedTwoToFourTiles(int separation)
        {
            var w = World();
            Put(w, false, 0, 0, 0x0170);
            Put(w, false, separation, 0, 0x016D);
            ExpectNone(w, At(false, 0, 0, 0x0170));
            ExpectNone(w, At(false, separation, 0, 0x016D));
        }

        [Theory]
        [InlineData(0, 10, false)] // a full band wall over the end
        [InlineData(2, 10, false)] // over the far end
        [InlineData(1, 10, false)] // over the gap
        [InlineData(0, 9, true)]   // low trim is not a band
        [InlineData(1, 9, true)]
        public void InterruptedColonnadeBandKeepsTheAuthoredFootprint(int step, int height, bool joins)
        {
            var w = World();
            Put(w, false, 0, 0, 0x0170);
            Put(w, false, 2, 0, 0x016D);
            Put(w, false, step, 20, 0x0160, Wall, height);
            ArchOpeningInfo o;
            Assert.Equal(joins, Resolve(w, At(false, 0, 0, 0x0170), out o));
        }

        [Fact]
        public void ColonnadeStopsAtAWallOrDoorBetweenTheEnds()
        {
            foreach (var flags in new[] { Wall, TileItemFlags.Door })
            {
                var w = World();
                Put(w, false, 0, 0, 0x0170);
                Put(w, false, 3, 0, 0x016D);
                Put(w, false, 1, 0, 0x0001, flags, 2);
                ExpectNone(w, At(false, 0, 0, 0x0170));
            }
        }

        // ------------------------------------------------------------------ plaster

        private static InMemoryColumnSource Plaster(bool alongY, int separation, bool course = true)
        {
            var w = World();
            Put(w, alongY, 0, 0, alongY ? 0x0140 : 0x013E);
            Put(w, alongY, separation, 0, alongY ? 0x013D : 0x013F);
            if (course) for (int s = 1; s < separation; s++) Put(w, alongY, s, 20, 0x0136, Wall);
            return w;
        }

        [Theory]
        [InlineData(false, 1)]
        [InlineData(false, 2)]
        [InlineData(true, 3)]
        [InlineData(false, 3)]
        public void PlasterSpansOneToThreeUnderACourse(bool alongY, int separation)
        {
            var w = Plaster(alongY, separation);
            AssertOpening(Expect(w, At(alongY, 0, 0, alongY ? 0x0140 : 0x013E)), alongY, 0, separation, ArchSection.Plaster);
            AssertOpening(Expect(w, At(alongY, separation, 0, alongY ? 0x013D : 0x013F)), alongY, separation * 22,
                separation, ArchSection.Plaster);
        }

        [Fact]
        public void PlasterIsInterruptedWithoutACourseOrByAWall()
        {
            ExpectNone(Plaster(false, 2, course: false), At(false, 0, 0, 0x013E));
            ExpectNone(Plaster(false, 4), At(false, 0, 0, 0x013E));
            ExpectNone(Plaster(false, 4), At(false, 4, 0, 0x013F));
            var w = Plaster(false, 3);
            Put(w, false, 1, 0, 0x0136, Wall);
            ExpectNone(w, At(false, 0, 0, 0x013E));
            ExpectNone(w, At(false, 3, 0, 0x013F));
        }

        [Fact]
        public void PlasterRightEndFindsTheNearestLeft()
        {
            // Two right halves under one course: the first pairs with the left, the second is
            // stopped by it.
            var w = Plaster(false, 2);
            Put(w, false, 3, 0, 0x013F);
            Put(w, false, 2, 20, 0x0136, Wall);
            AssertOpening(Expect(w, At(false, 2, 0, 0x013F)), false, 44, 2, ArchSection.Plaster);
            ExpectNone(w, At(false, 3, 0, 0x013F));
        }

        // ------------------------------------------------------------------ brick

        private static InMemoryColumnSource Brick(bool alongY, int z = 0)
        {
            var w = World();
            Put(w, alongY, 0, z, alongY ? 0x0049 : 0x0047, Wall);
            Put(w, alongY, 2, z, alongY ? 0x0046 : 0x0048, Wall);
            return w;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BrickHalvesPairAcrossAClearMidpoint(bool alongY)
        {
            var w = Brick(alongY);
            AssertOpening(Expect(w, At(alongY, 0, 0, alongY ? 0x0049 : 0x0047)), alongY, 0, 2, ArchSection.Brick);
            AssertOpening(Expect(w, At(alongY, 2, 0, alongY ? 0x0046 : 0x0048)), alongY, 44, 2, ArchSection.Brick);
            ExpectNone(w, At(alongY, 0, 0, alongY ? 0x0049 : 0x0047), brick: false);
            ExpectNone(w, At(alongY, 2, 0, alongY ? 0x0046 : 0x0048), brick: false);
        }

        [Fact]
        public void BrickMidpointMustBeClearOfWallsAndDoors()
        {
            foreach (var flags in new[] { Wall, TileItemFlags.Door })
            {
                var w = Brick(false);
                Put(w, false, 1, 0, 0x0034, flags, 1);
                ExpectNone(w, At(false, 0, 0, 0x0047));
                ExpectNone(w, At(false, 2, 0, 0x0048));
            }
            var floor = Brick(false);
            Put(floor, false, 1, 0, 0x0500, TileItemFlags.Surface, 0);
            Expect(floor, At(false, 0, 0, 0x0047));
        }

        [Fact]
        public void BrickPairsAreTwoTilesExactly()
        {
            var w = World();
            Put(w, false, 0, 0, 0x0047, Wall);
            Put(w, false, 3, 0, 0x0048, Wall);
            ExpectNone(w, At(false, 0, 0, 0x0047));
            ExpectNone(w, At(false, 3, 0, 0x0048));
            // The other axis' end does not pair.
            w = World();
            Put(w, false, 0, 0, 0x0047, Wall);
            Put(w, false, 2, 0, 0x0046, Wall);
            ExpectNone(w, At(false, 0, 0, 0x0047));
        }

        [Fact]
        public void SpandrelBricksSeeThePairOneStoreyDown()
        {
            var w = Brick(false);
            for (int slot = 0; slot <= 2; slot++)
            {
                var wall = At(false, slot, 20, 0x004A);
                Assert.True(ArchitecturalPlacement.HasBrickPairBelow(ref w, wall, false, true));
                Assert.False(ArchitecturalPlacement.HasBrickPairBelow(ref w, wall, false, false));
                Assert.True(ArchitecturalPlacement.HasBrickPair(ref w, At(false, slot, 0, 0x0047), false, slot, 0, true));
                Assert.False(ArchitecturalPlacement.HasBrickPair(ref w, At(false, slot, 0, 0x0047), false, slot, 0, false));
            }
            Assert.False(ArchitecturalPlacement.HasBrickPairBelow(ref w, At(false, 3, 20, 0x004A), false, true));
            Assert.False(ArchitecturalPlacement.HasBrickPairBelow(ref w, At(false, 1, 21, 0x004A), false, true));
            Assert.True(ArchitecturalPlacement.HasBrickPair(ref w, At(false, 1, 0, 0x004A), false, 1, 0, true));
        }

        [Theory]
        [InlineData(0x0034, true)]
        [InlineData(0x004A, true)]
        [InlineData(0x0035, false)]
        [InlineData(0x004B, false)]
        public void ShortBrickCourseIsReplacedOnlyUnderAMatchingStorey(int above, bool replaced)
        {
            var w = Brick(false);
            var course = At(false, 1, 19, 0x0053);
            Put(w, false, 1, 20, above, Wall);
            Assert.Equal(replaced, ArchitecturalPlacement.ReplacesBrickCourse(ref w, course, true));
            Assert.False(ArchitecturalPlacement.ReplacesBrickCourse(ref w, course, false));
        }

        [Fact]
        public void FreestandingBrickCopingKeepsItsArt()
        {
            var w = Brick(true);
            Assert.False(ArchitecturalPlacement.ReplacesBrickCourse(ref w, At(true, 1, 19, 0x0054), true));
            Put(w, true, 1, 20, 0x004C, Wall);
            Assert.True(ArchitecturalPlacement.ReplacesBrickCourse(ref w, At(true, 1, 19, 0x0054), true));
            Assert.False(ArchitecturalPlacement.ReplacesBrickCourse(ref w, At(true, 1, 19, 0x0035), true));
        }

        // ------------------------------------------------------------------ short sandstone

        [Theory]
        [InlineData(false, 0x018C, 0x018D)]
        [InlineData(false, 0x0193, 0x0192)]
        [InlineData(true, 0x018A, 0x018B)]
        [InlineData(true, 0x0191, 0x0190)]
        public void ShortSandstoneHalvesMeetOnTheNextTile(bool alongY, int first, int second)
        {
            var w = World();
            Put(w, alongY, 0, 5, first);
            Put(w, alongY, 1, 5, second);
            AssertOpening(Expect(w, At(alongY, 0, 5, first)), alongY, 0, 1, ArchSection.ShortSandstone);
            AssertOpening(Expect(w, At(alongY, 1, 5, second)), alongY, 22, 1, ArchSection.ShortSandstone);
            ExpectNone(w, At(alongY, 0, 6, first));
            var lone = World();
            Put(lone, alongY, 0, 5, first);
            Put(lone, alongY, -1, 5, second);
            ExpectNone(lone, At(alongY, 0, 5, first));
        }

        [Fact]
        public void CarvedShortArchOnColumnsUsesTheColumnSection()
        {
            var w = World();
            Put(w, false, 0, 20, 0x018E);
            Put(w, false, 1, 20, 0x018D);
            AssertOpening(Expect(w, At(false, 0, 20, 0x018E)), false, 0, 1, ArchSection.ShortSandstone);
            Put(w, false, 1, 0, 0x0194, Wall);
            AssertOpening(Expect(w, At(false, 0, 20, 0x018E)), false, 0, 1, ArchSection.ColumnSandstone);
            AssertOpening(Expect(w, At(false, 1, 20, 0x018D)), false, 22, 1, ArchSection.ColumnSandstone);
            // An uncarved first half never sits on columns.
            var plain = World();
            Put(plain, false, 0, 20, 0x018C);
            Put(plain, false, 1, 20, 0x018D);
            Put(plain, false, 1, 0, 0x0194, Wall);
            AssertOpening(Expect(plain, At(false, 0, 20, 0x018C)), false, 0, 1, ArchSection.ShortSandstone);
        }

        [Fact]
        public void CarvedArcadeEndsOnASquarePost()
        {
            var w = World();
            Put(w, false, 0, 20, 0x018E);
            Put(w, false, 1, 20, 0x018D);
            Put(w, false, 1, 0, 0x0161, Wall);
            AssertOpening(Expect(w, At(false, 0, 20, 0x018E)), false, 0, 1, ArchSection.ShortSandstone);
            Put(w, false, -1, 0, 0x0194, Wall);
            AssertOpening(Expect(w, At(false, 0, 20, 0x018E)), false, 0, 1, ArchSection.ColumnSandstone);
            AssertOpening(Expect(w, At(false, 1, 20, 0x018D)), false, 22, 1, ArchSection.ColumnSandstone);
        }

        // ------------------------------------------------------------------ court sandstone and fieldstone

        private static InMemoryColumnSource Stone(bool court, int distance, int rise = 20, int skipBand = -1)
        {
            // Court 0x006F..0x0070 and fieldstone 0x0029..0x002C both run along X here.
            var w = World();
            int lead = court ? 0x006F : 0x002C, trail = court ? 0x0070 : 0x0029, band = court ? 0x0069 : 0x0031;
            Put(w, false, 0, 0, lead, Wall);
            Put(w, false, distance, 0, trail, Wall);
            // The band runs over the whole arcade at the course height (20, or 21 on taller walls).
            for (int s = 0; s <= distance; s++)
                if (s != skipBand) Put(w, false, s, rise, band, Wall, 1);
            return w;
        }

        [Theory]
        [InlineData(true, 1, 20)]
        [InlineData(true, 2, 20)]
        [InlineData(true, 3, 21)]
        [InlineData(false, 1, 21)]
        [InlineData(false, 2, 21)]
        [InlineData(false, 3, 20)]
        public void StoneArcadesSpanOneToThreeTiles(bool court, int distance, int rise)
        {
            var w = Stone(court, distance, rise);
            var section = court ? ArchSection.CourtStone : ArchSection.Fieldstone;
            AssertOpening(Expect(w, At(false, 0, 0, court ? 0x006F : 0x002C)), false, 0, distance, section,
                courseHeight: rise);
            AssertOpening(Expect(w, At(false, distance, 0, court ? 0x0070 : 0x0029)), false, distance * 22, distance,
                section, courseHeight: rise);
        }

        [Fact]
        public void EastFacingStoneArcades()
        {
            var w = World();
            Put(w, true, 0, 0, 0x0071, Wall);
            Put(w, true, 2, 0, 0x006E, Wall);
            Put(w, true, 1, 20, 0x006A, Wall, 1);
            AssertOpening(Expect(w, At(true, 0, 0, 0x0071)), true, 0, 2, ArchSection.CourtStone);
            AssertOpening(Expect(w, At(true, 2, 0, 0x006E)), true, 44, 2, ArchSection.CourtStone);

            w = World();
            Put(w, true, 0, 0, 0x002B, Wall);
            Put(w, true, 1, 0, 0x002A, Wall);
            AssertOpening(Expect(w, At(true, 0, 0, 0x002B)), true, 0, 1, ArchSection.Fieldstone);
        }

        [Fact]
        public void IncompleteStoneSpansDoNotJoin()
        {
            ExpectNone(Stone(true, 4), At(false, 0, 0, 0x006F));
            ExpectNone(Stone(true, 3, skipBand: 2), At(false, 0, 0, 0x006F));
            ExpectNone(Stone(true, 3, skipBand: 1), At(false, 3, 0, 0x0070));
            var walled = Stone(false, 2);
            Put(walled, false, 1, 0, 0x001C, Wall);
            ExpectNone(walled, At(false, 0, 0, 0x002C));
            // The wrong axis' band does not carry the span.
            var w = World();
            Put(w, false, 0, 0, 0x006F, Wall);
            Put(w, false, 2, 0, 0x0070, Wall);
            Put(w, false, 1, 20, 0x006A, Wall, 1);
            ExpectNone(w, At(false, 0, 0, 0x006F));
        }

        // ------------------------------------------------------------------ neighbours

        [Fact]
        public void OnlyLiveStaticAndMultiNeighboursAtTheExactZCount()
        {
            foreach (var kind in new[] { TileItemKind.Static, TileItemKind.Multi })
            {
                var w = World();
                Put(w, false, 0, 0, 0x0170);
                Put(w, false, 2, 0, 0x016D, kind: kind);
                Expect(w, At(false, 0, 0, 0x0170));
            }
            foreach (var flags in new[] { TileItemFlags.Destroyed, TileItemFlags.Ignored })
            {
                var w = World();
                Put(w, false, 0, 0, 0x0170);
                Put(w, false, 2, 0, 0x016D, flags);
                ExpectNone(w, At(false, 0, 0, 0x0170));
            }
            foreach (var kind in new[] { TileItemKind.Item, TileItemKind.Mobile })
            {
                var w = World();
                Put(w, false, 0, 0, 0x0170);
                Put(w, false, 2, 0, 0x016D, kind: kind);
                ExpectNone(w, At(false, 0, 0, 0x0170));
            }
            var shifted = World();
            Put(shifted, false, 0, 0, 0x0170);
            Put(shifted, false, 2, 1, 0x016D);
            ExpectNone(shifted, At(false, 0, 0, 0x0170));
            ExpectNone(World(), At(false, 0, 0, 0x0170));
            ExpectNone(World(), At(false, 0, 0, 0x0160));
        }

        [Fact]
        public void MissingColumnsAreNotNeighbours()
        {
            var w = World();
            Put(w, false, 0, 0, 0x0170);
            Put(w, false, 2, 0, 0x016D);
            w.SetColumn(new TileColumn(X0 + 2, Y0, LandFlags.None));
            ExpectNone(w, At(false, 0, 0, 0x0170));
        }

        // ------------------------------------------------------------------ classic sprites

        [Fact]
        public void SandstoneSpritesFollowTheirOpening()
        {
            ArchSpriteUse Use(InMemoryColumnSource w, PlacedTile t, out PlacedTile c) =>
                ArchitecturalPlacement.ResolveSpriteUse(ref w, t, true, out c);
            PlacedTile course;
            Assert.Equal(ArchSpriteUse.Classic, Use(World(), At(false, 0, 0, 0x0172), out course));
            Assert.Equal(ArchSpriteUse.Model, Use(World(), At(false, 0, 0, 0x0160), out course));
            Assert.Equal(ArchSpriteUse.Classic, Use(World(), At(false, 0, 0, 0x0170), out course));
            Assert.Equal(ArchSpriteUse.Classic,
                Use(Gabled(false, 2, 0x0199, Wall, center: true), At(false, 0, 0, 0x0170), out course));
            Assert.Equal(ArchSpriteUse.Model, Use(Gabled(false, 3, 0x0165), At(false, 0, 0, 0x0170), out course));

            var gabled = Gabled(false, 2, 0x0199);
            Assert.Equal(ArchSpriteUse.WhileCourseDrawn, Use(gabled, At(false, 0, 0, 0x0170), out course));
            Assert.Equal(X0 + 1, course.X);
            Assert.Equal(20, course.Z);
            Assert.Equal(0x0199, course.Graphic);
            Assert.Equal(Wall, course.Flags);
            Assert.Equal(ArchSpriteUse.WhileCourseDrawn, Use(gabled, At(false, 2, 0, 0x016D), out course));
            Assert.Equal(X0 + 1, course.X);

            var colonnade = World();
            Put(colonnade, true, 0, 0, 0x016F);
            Put(colonnade, true, 2, 0, 0x016E);
            Assert.Equal(ArchSpriteUse.Classic, Use(colonnade, At(true, 0, 0, 0x016F), out course));
        }

        // ------------------------------------------------------------------ bridge arches

        [Theory]
        [InlineData(0x01D7, true, false)]
        [InlineData(0x01D9, true, true)]
        [InlineData(0x01DD, true, true)]
        [InlineData(0x01DF, true, false)]
        [InlineData(0x01D6, false, false)]
        [InlineData(0x01D8, false, false)]
        [InlineData(0x01D2, false, false)]
        public void BridgeArchPieces(int graphic, bool arch, bool alongY)
        {
            Assert.Equal(arch, ArchitecturalPlacement.IsBridgeArch((ushort)graphic));
            if (arch) Assert.Equal(alongY, ArchitecturalPlacement.BridgeAlongY((ushort)graphic));
        }

        private static BridgePlacement Bridge(InMemoryColumnSource w, PlacedTile t) =>
            ArchitecturalPlacement.ResolveBridgeArch(ref w, t);

        [Theory]
        [InlineData(0x01D7, false)]
        [InlineData(0x01D9, true)]
        [InlineData(0x01DD, true)]
        [InlineData(0x01DF, false)]
        public void NarrowBayAfterAPostOrMatchingArchJoinsAsBridgeStone(int graphic, bool alongY)
        {
            var w = World();
            Put(w, alongY, -1, 10, ArchitecturalPlacement.BridgePost);
            var placed = Bridge(w, At(alongY, 0, 10, graphic));
            Assert.Equal(BridgeArchKind.Arch, placed.Kind);
            Assert.Equal(alongY, placed.AlongY);
            Assert.Equal(alongY ? 0x01D1 : 0x01D0, placed.Graphic);
            AssertOpening(placed.Opening, alongY, 0, 0, ArchSection.BridgeStone);
            Assert.Equal(17.5f, placed.Opening.Crown);

            var arcade = World();
            Put(arcade, alongY, -1, 10, alongY ? 0x01DD : 0x01DF);
            Assert.Equal(BridgeArchKind.Arch, Bridge(arcade, At(alongY, 0, 10, graphic)).Kind);
        }

        [Fact]
        public void OtherAxisOrHeightDoesNotPrecedeABay()
        {
            var w = World();
            Put(w, false, -1, 10, 0x01D9);
            Assert.Equal(BridgeArchKind.Source, Bridge(w, At(false, 0, 10, 0x01D7)).Kind);
            w = World();
            Put(w, false, -1, 11, ArchitecturalPlacement.BridgePost);
            Assert.Equal(BridgeArchKind.Source, Bridge(w, At(false, 0, 10, 0x01D7)).Kind);
            w = World();
            Put(w, false, -1, 10, ArchitecturalPlacement.BridgePost, TileItemFlags.Destroyed);
            Assert.Equal(BridgeArchKind.Source, Bridge(w, At(false, 0, 10, 0x01D7)).Kind);
            Assert.Equal(BridgeArchKind.Source, Bridge(World(), At(false, 0, 10, 0x01D7)).Kind);
            Assert.Equal(BridgeArchKind.Source, Bridge(w, At(false, 0, 10, 0x01D6)).Kind);
        }

        [Fact]
        public void RowStartHookBecomesAPostUnlessItEndsAnAuthoredPair()
        {
            var w = World();
            Put(w, false, 1, 10, 0x01DF);
            var placed = Bridge(w, At(false, 0, 10, 0x01D7));
            Assert.Equal(BridgeArchKind.Post, placed.Kind);
            Assert.Equal(0x01D2, placed.Graphic);

            foreach (int start in new[] { 0x01D6, 0x01D8, 0x01DC, 0x01DE })
            {
                var pair = World();
                Put(pair, false, 1, 10, 0x01D7);
                Put(pair, false, -1, 10, start);
                Assert.Equal(BridgeArchKind.Source, Bridge(pair, At(false, 0, 10, 0x01D7)).Kind);
            }

            // A following post alone does not start a row.
            var post = World();
            Put(post, false, 1, 10, ArchitecturalPlacement.BridgePost);
            Assert.Equal(BridgeArchKind.Source, Bridge(post, At(false, 0, 10, 0x01D7)).Kind);
        }

        // ------------------------------------------------------------------ ramp borders

        [Theory]
        [InlineData(0x087E, 0x087A, 0, -1, 1, 0, -5)]
        [InlineData(0x087F, 0x087A, 0, 1, 1, 0, -5)]
        [InlineData(0x0882, 0x087C, 0, 1, 1, 0, 5)]
        [InlineData(0x0883, 0x087C, 0, -1, 1, 0, 5)]
        [InlineData(0x0884, 0x087B, -1, 0, 0, 1, -5)]
        [InlineData(0x0885, 0x087B, 1, 0, 0, 1, -5)]
        [InlineData(0x0888, 0x087D, 1, 0, 0, 1, 5)]
        [InlineData(0x0889, 0x087D, -1, 0, 0, 1, 5)]
        public void AllEightRampBorders(int rail, int ramp, int crossX, int crossY, int runX, int runY, int grade)
        {
            RampBorder b;
            Assert.True(ArchitecturalPlacement.TryGetRampBorder((ushort)rail, out b));
            Assert.Equal(ramp, b.Ramp);
            Assert.Equal(crossX, b.CrossX);
            Assert.Equal(crossY, b.CrossY);
            Assert.Equal(runX, b.RunX);
            Assert.Equal(runY, b.RunY);
            Assert.Equal(grade, b.Grade);
            Assert.Equal(0, b.CrossX * b.RunX + b.CrossY * b.RunY);
            Assert.Equal(5, Math.Abs(b.Grade));
        }

        [Fact]
        public void FlatRailsFencesAndFloorsAreNotRampBorders()
        {
            RampBorder b;
            foreach (ushort g in new ushort[] { 0x0880, 0x0881, 0x0887, 0x0863, 0x04B4, 0x087A })
                Assert.False(ArchitecturalPlacement.TryGetRampBorder(g, out b));
        }

        [Fact]
        public void RampFillNeedsEveryCondition()
        {
            for (int mask = 0; mask < 16; mask++)
            {
                bool expected = mask == 15;
                Assert.Equal(expected, ArchitecturalPlacement.CanFillRamp((mask & 1) != 0, (mask & 2) != 0,
                    (mask & 4) != 0, (mask & 8) != 0));
            }
        }

        // Trinsic: rail 0x087E at y 2783 z 10; the missing cell is y 2782, the inward ramp y 2781.
        private static InMemoryColumnSource Trinsic(bool land = true, int continuationZ = 15, int continuationDx = -1)
        {
            var w = World();
            w.SetColumn(new TileColumn(1900, 2782, land ? LandFlags.Available | LandFlags.HasLand : LandFlags.Available));
            w.Add(1900, 2781, new TileItemSample(TileItemKind.Static, 0x087A, 10, 5, TileItemFlags.Surface));
            w.Add(1900 + continuationDx, 2782, new TileItemSample(TileItemKind.Static, 0x087A, continuationZ, 5,
                TileItemFlags.Surface));
            return w;
        }

        private static bool Fill(InMemoryColumnSource w, out RampBorder b) =>
            ArchitecturalPlacement.TryResolveRampFill(ref w, new PlacedTile(1900, 2783, 10, 0x087E), out b);

        [Fact]
        public void MissingTrinsicRampIsRepairedFromBothNeighbours()
        {
            RampBorder b;
            Assert.True(Fill(Trinsic(), out b));
            Assert.Equal(0x087A, b.Ramp);
            Assert.Equal(-1, b.CrossY);
            Assert.True(Fill(Trinsic(continuationZ: 5, continuationDx: 1), out b));
            Assert.False(Fill(Trinsic(continuationZ: 5, continuationDx: -1), out b));
            Assert.False(Fill(Trinsic(continuationZ: 15, continuationDx: 1), out b));
            Assert.False(Fill(Trinsic(land: false), out b));

            var unloaded = Trinsic();
            unloaded.SetColumn(new TileColumn(1900, 2782, LandFlags.None));
            Assert.False(Fill(unloaded, out b));

            var occupied = Trinsic();
            occupied.Add(1900, 2782, new TileItemSample(TileItemKind.Item, 0x0EED, 10, 0, TileItemFlags.None));
            Assert.False(Fill(occupied, out b));

            var mobile = Trinsic();
            mobile.Add(1900, 2782, new TileItemSample(TileItemKind.Mobile, 0x0190, 10, 16, TileItemFlags.None));
            Assert.True(Fill(mobile, out b));

            var destroyed = Trinsic();
            destroyed.Add(1900, 2782, new TileItemSample(TileItemKind.Static, 0x087A, 10, 5, TileItemFlags.Destroyed));
            Assert.True(Fill(destroyed, out b));

            var noInward = World();
            noInward.SetColumn(new TileColumn(1900, 2782, LandFlags.Available | LandFlags.HasLand));
            noInward.Add(1899, 2782, new TileItemSample(TileItemKind.Static, 0x087A, 15, 5, TileItemFlags.Surface));
            Assert.False(Fill(noInward, out b));

            Assert.False(ArchitecturalPlacement.TryResolveRampFill(ref noInward, new PlacedTile(1900, 2783, 10, 0x0880), out b));
        }

        // ------------------------------------------------------------------ deck cuts

        [Theory]
        // Sweet Dreams Inn bridge (1525,1632): blocks at z1 and z6 (5 high) under planks at z10.
        [InlineData(6, 5f, 10, 3.75f)]
        // The usual stack ends level with the deck: cut just under it.
        [InlineData(5, 5f, 10, 4.75f)]
        [InlineData(0, 15f, 10, 9.75f)] // reach exactly 5
        public void SupportIsCutUnderTheDeckItCarries(int supportZ, float top, int floorZ, float expected)
        {
            float cut;
            Assert.True(ArchitecturalPlacement.TryDeckCut(supportZ, top, floorZ, out cut));
            Assert.Equal(expected, cut);
            Assert.Equal(.25f, ArchitecturalPlacement.DeckDepth);
            Assert.Equal(5f, ArchitecturalPlacement.DeckReach);
        }

        [Theory]
        [InlineData(1, 5f, 10)]   // the block below stops short of the deck
        [InlineData(10, 5f, 10)]  // a block standing on the deck
        [InlineData(12, 5f, 10)]  // above it
        [InlineData(0, 20f, 10)]  // a tall post through the deck
        [InlineData(0, 15.01f, 10)]
        public void OtherPiecesAreNotCut(int supportZ, float top, int floorZ)
        {
            float cut;
            Assert.False(ArchitecturalPlacement.TryDeckCut(supportZ, top, floorZ, out cut));
        }

        private const TileItemFlags BridgeSupport = TileItemFlags.Bridge | TileItemFlags.Impassable;

        private static bool SupportCut(InMemoryColumnSource w, float top, out float cut,
            TileItemFlags flags = BridgeSupport) =>
            ArchitecturalPlacement.TryResolveSupportCut(ref w, new PlacedTile(X0, Y0, 6, 0x07BD, flags), top, out cut);

        [Fact]
        public void SupportsAreCutUnderThinDecksOnTheirTile()
        {
            float cut;
            var w = World();
            w.Add(X0, Y0, new TileItemSample(TileItemKind.Static, 0x07BD, 6, 5, BridgeSupport));
            w.Add(X0, Y0, new TileItemSample(TileItemKind.Static, 0x0721, 10, 0, TileItemFlags.Surface));
            Assert.True(SupportCut(w, 5f, out cut));
            Assert.Equal(3.75f, cut);
            Assert.False(SupportCut(w, 5f, out cut, TileItemFlags.Impassable));
            Assert.False(SupportCut(w, 5f, out cut, BridgeSupport | Wall));

            // The lowest deck wins.
            w.Add(X0, Y0, new TileItemSample(TileItemKind.Multi, 0x0721, 9, 3, TileItemFlags.Surface));
            Assert.True(SupportCut(w, 5f, out cut));
            Assert.Equal(2.75f, cut);

            var ground = World();
            ground.Add(X0, Y0, new TileItemSample(TileItemKind.Item, 0x0721, 10, 0, TileItemFlags.Surface));
            Assert.True(SupportCut(ground, 5f, out cut));
        }

        [Theory]
        [InlineData(TileItemKind.Static, TileItemFlags.Surface | TileItemFlags.Bridge, 0)]
        [InlineData(TileItemKind.Static, TileItemFlags.Surface | TileItemFlags.Wall, 0)]
        [InlineData(TileItemKind.Static, TileItemFlags.Surface | TileItemFlags.Roof, 0)]
        [InlineData(TileItemKind.Static, TileItemFlags.Surface, 4)]
        [InlineData(TileItemKind.Static, TileItemFlags.None, 0)]
        [InlineData(TileItemKind.Static, TileItemFlags.Surface | TileItemFlags.Destroyed, 0)]
        [InlineData(TileItemKind.Static, TileItemFlags.Surface | TileItemFlags.OutOfRange, 0)]
        [InlineData(TileItemKind.Item, TileItemFlags.Surface | TileItemFlags.Parented, 0)]
        [InlineData(TileItemKind.Item, TileItemFlags.Surface | TileItemFlags.MultiRoot, 0)]
        [InlineData(TileItemKind.Mobile, TileItemFlags.Surface, 0)]
        public void OnlyThinFloorsCutSupports(TileItemKind kind, TileItemFlags flags, int height)
        {
            var w = World();
            w.Add(X0, Y0, new TileItemSample(kind, 0x0721, 10, height, flags));
            float cut;
            Assert.False(SupportCut(w, 5f, out cut));
        }

        // ------------------------------------------------------------------ course bearings

        private struct RejectGraphic : IBearingModelFilter
        {
            public int Rejected;
            public int Calls;

            public bool IsBearing(int graphic, bool south)
            {
                Calls++;
                return graphic != Rejected;
            }
        }

        private static bool Bearing(InMemoryColumnSource w, PlacedTile course, out CourseBearing b)
        {
            var any = new AnyBearingModel();
            return ArchitecturalPlacement.TryFindCourseBearing(ref w, course, ref any, out b);
        }

        private static PlacedTile SouthCourse => new PlacedTile(X0, Y0, 40, 0x0199);

        private static void Wall10(InMemoryColumnSource w, int dx, int dy, int z, int height, int graphic = 0x0160,
            TileItemFlags flags = Wall) =>
            w.Add(X0 + dx, Y0 + dy, new TileItemSample(TileItemKind.Static, graphic, z, height, flags));

        [Fact]
        public void AlignedCoursesAndTheirFacing()
        {
            for (ushort g = 0x0197; g <= 0x019A; g++) Assert.True(ArchitecturalPlacement.IsAlignedCourse(g));
            for (ushort g = 0x01B1; g <= 0x01B4; g++) Assert.True(ArchitecturalPlacement.IsAlignedCourse(g));
            Assert.False(ArchitecturalPlacement.IsAlignedCourse(0x0196));
            Assert.False(ArchitecturalPlacement.IsAlignedCourse(0x01B5));
            foreach (ushort g in new ushort[] { 0x0197, 0x0199, 0x01B1, 0x01B3 })
                Assert.True(ArchitecturalPlacement.CourseFacesSouth(g));
            foreach (ushort g in new ushort[] { 0x0198, 0x019A, 0x01B2, 0x01B4 })
                Assert.False(ArchitecturalPlacement.CourseFacesSouth(g));
        }

        [Theory]
        [InlineData(0, 10, 20, true, 10)]
        [InlineData(0, 20, 20, true, 0)]
        [InlineData(0, 0, 16, true, 24)]
        [InlineData(0, 0, 15, false, 0)]  // gap 25
        [InlineData(0, 30, 20, false, 0)] // rises through the course
        [InlineData(0, 25, 9, false, 0)]  // under 10 high
        [InlineData(0, 30, 10, true, 0)]
        [InlineData(0, 40, 20, false, 0)] // not below
        [InlineData(2, 10, 20, true, 10)]
        [InlineData(-2, 10, 20, true, 10)]
        [InlineData(3, 10, 20, false, 0)]
        public void BearingSearch(int step, int z, int height, bool found, int gap)
        {
            var w = World();
            Wall10(w, step, 0, z, height);
            CourseBearing b;
            Assert.Equal(found, Bearing(w, SouthCourse, out b));
            Assert.Equal(found, b.Found);
            if (!found) return;
            Assert.Equal(gap, b.Gap);
            Assert.Equal(X0 + step, b.X);
            Assert.Equal(Y0, b.Y);
            Assert.Equal(z, b.Z);
            Assert.Equal(0x0160, b.Graphic);
        }

        [Fact]
        public void SouthCoursesSearchAlongXAndNorthCoursesAlongY()
        {
            var w = World();
            Wall10(w, 0, 1, 10, 20);
            CourseBearing b;
            Assert.False(Bearing(w, SouthCourse, out b));
            Assert.True(Bearing(w, new PlacedTile(X0, Y0, 40, 0x019A), out b));
            Assert.Equal(Y0 + 1, b.Y);
        }

        [Fact]
        public void NearestRingFirstThenSmallestGap()
        {
            var w = World();
            Wall10(w, 1, 0, 0, 20, 0x0001);   // ring 1, gap 20
            Wall10(w, -1, 0, 10, 20, 0x0002); // ring 1, gap 10
            Wall10(w, 2, 0, 20, 20, 0x0003);  // ring 2, gap 0
            CourseBearing b;
            Assert.True(Bearing(w, SouthCourse, out b));
            Assert.Equal(0x0002, b.Graphic);
            Assert.Equal(10, b.Gap);

            // Equal gaps keep the first found.
            var tie = World();
            Wall10(tie, -1, 0, 10, 20, 0x0004);
            Wall10(tie, 1, 0, 10, 20, 0x0005);
            Assert.True(Bearing(tie, SouthCourse, out b));
            Assert.Equal(0x0004, b.Graphic);
        }

        [Fact]
        public void WindowsBearAndOtherPiecesDoNot()
        {
            CourseBearing b;
            var w = World();
            Wall10(w, 0, 0, 10, 20, 0x0162, TileItemFlags.Window);
            Assert.True(Bearing(w, SouthCourse, out b));
            var floor = World();
            Wall10(floor, 0, 0, 10, 20, 0x0500, TileItemFlags.Surface);
            Assert.False(Bearing(floor, SouthCourse, out b));
            var gone = World();
            Wall10(gone, 0, 0, 10, 20, 0x0160, Wall | TileItemFlags.Destroyed);
            Assert.False(Bearing(gone, SouthCourse, out b));
        }

        [Fact]
        public void TheModelFilterSkipsCandidatesWithoutAWallSection()
        {
            var w = World();
            Wall10(w, 0, 0, 10, 20, 0x0001);
            Wall10(w, 1, 0, 10, 20, 0x0002);
            var filter = new RejectGraphic { Rejected = 0x0001 };
            CourseBearing b;
            Assert.True(ArchitecturalPlacement.TryFindCourseBearing(ref w, SouthCourse, ref filter, out b));
            Assert.Equal(0x0002, b.Graphic);
            Assert.Equal(2, filter.Calls);
        }

        [Theory]
        [InlineData(0f, 4f, 0f, 20f, true)]
        [InlineData(0f, 12f, 0f, 22f, true)]
        [InlineData(0f, 3.9f, 0f, 22f, false)]
        [InlineData(0f, 12.1f, 0f, 22f, false)]
        [InlineData(0f, 10f, 1f, 20.9f, false)]
        public void BearingSections(float lo, float hi, float runLo, float runHi, bool bearing)
            => Assert.Equal(bearing, ArchitecturalPlacement.IsBearingSection(lo, hi, runLo, runHi));

        [Theory]
        [InlineData(12f, 2f, true, -10f)]
        [InlineData(2f, 2.0005f, false, 0f)]
        [InlineData(0f, 22f, true, 22f)]
        [InlineData(0f, 22.5f, false, 0f)]
        public void BearingShifts(float sourceLo, float bearingLo, bool moves, float delta)
        {
            float d;
            Assert.Equal(moves, ArchitecturalPlacement.TryBearingShift(sourceLo, bearingLo, out d));
            Assert.Equal(delta, d, 4);
        }
    }
}
