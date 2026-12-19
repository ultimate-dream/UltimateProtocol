using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Uohd.Physics;
using Uohd.World;
using Uohd.WorldModels;
using Xunit;

namespace WorldPhysics.Tests;

[CollectionDefinition("WorldPhysicsGlobal", DisableParallelization = true)]
public class WorldPhysicsGlobalCollection { }

[Collection("WorldPhysicsGlobal")]
public class WorldPhysicsTests
{
    private sealed class SyntheticTerrain : IProjectileTerrain
    {
        public int LandZ { get; set; }
        public readonly Dictionary<(int, int), List<SphereStatic>> Statics = new();

        public void Add(int x, int y, SphereStatic s)
        {
            if (!Statics.TryGetValue((x, y), out var list))
            {
                Statics[(x, y)] = list = new List<SphereStatic>();
            }

            list.Add(s);
        }

        public bool GetLand(int x, int y, out int z, out bool impassable)
        {
            z = LandZ;
            impassable = false;
            return true;
        }

        public int GetStatics(int x, int y, SphereStatic[] buffer) => GetProjectileStatics(x, y, buffer);

        public int GetProjectileStatics(int x, int y, SphereStatic[] buffer)
        {
            if (!Statics.TryGetValue((x, y), out var list))
            {
                return 0;
            }

            int n = Math.Min(list.Count, buffer.Length);
            for (int i = 0; i < n; i++)
            {
                buffer[i] = list[i];
            }

            return n;
        }
    }

    private static (List<RawModelVertex> Verts, List<ushort> Indices) NewMesh()
        => (new List<RawModelVertex>(), new List<ushort>());

    // Adds a closed axis-aligned box with outward KitMesh winding in (X east, Y south, Z up).
    // KitMesh note: (0,0,5)->(22,0,5)->(22,7,5) gives +Z cross product.
    private static void AddBox(
        List<RawModelVertex> verts,
        List<ushort> indices,
        float x0, float y0, float z0,
        float x1, float y1, float z1,
        byte role = 1)
    {
        void Quad(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, float dx, float dy, float dz)
        {
            ushort start = (ushort)verts.Count;
            verts.Add(new RawModelVertex(ax, ay, az, role, 0));
            verts.Add(new RawModelVertex(bx, by, bz, role, 0));
            verts.Add(new RawModelVertex(cx, cy, cz, role, 0));
            verts.Add(new RawModelVertex(dx, dy, dz, role, 0));
            indices.Add(start);
            indices.Add((ushort)(start + 1));
            indices.Add((ushort)(start + 2));
            indices.Add(start);
            indices.Add((ushort)(start + 2));
            indices.Add((ushort)(start + 3));
        }

        // +Z top
        Quad(x0, y0, z1, x1, y0, z1, x1, y1, z1, x0, y1, z1);
        // -Z bottom
        Quad(x0, y1, z0, x1, y1, z0, x1, y0, z0, x0, y0, z0);
        // +Y south
        Quad(x0, y1, z0, x0, y1, z1, x1, y1, z1, x1, y1, z0);
        // -Y north
        Quad(x1, y0, z0, x1, y0, z1, x0, y0, z1, x0, y0, z0);
        // +X east
        Quad(x1, y1, z0, x1, y1, z1, x1, y0, z1, x1, y0, z0);
        // -X west
        Quad(x0, y0, z0, x0, y0, z1, x0, y1, z1, x0, y1, z0);
    }

    private static RawModelSpec BoxSpec(ushort id, float x0, float y0, float z0, float x1, float y1, float z1, uint flags = 0, byte role = 1)
    {
        var (v, idx) = NewMesh();
        AddBox(v, idx, x0, y0, z0, x1, y1, z1, role);
        return new RawModelSpec(id, flags, v.ToArray(), idx.ToArray());
    }

    private static RawModelSpec ArchwaySpec(ushort id)
    {
        var (v, idx) = NewMesh();
        // Left jamb X=[0..4], Right jamb X=[18..22], Lintel Z=[16..20] across full tile width.
        AddBox(v, idx, 0, 8, 0, 4, 14, 20);
        AddBox(v, idx, 18, 8, 0, 22, 14, 20);
        AddBox(v, idx, 0, 8, 16, 22, 14, 20);
        return new RawModelSpec(id, 0, v.ToArray(), idx.ToArray());
    }

    private static byte[] BuildUowmBinary(ushort id0, ushort id1, RawModelVertex[] sharedVerts, ushort[] sharedIndices)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, true);
        bw.Write(Encoding.ASCII.GetBytes("UOWM"));
        bw.Write(1u); // version
        bw.Write(2u); // graphics
        bw.Write((uint)sharedVerts.Length);
        bw.Write((uint)sharedIndices.Length);
        bw.Write(1u); // pages
        bw.Write(0u); // boundaries
        bw.Write(0u); // reserved

        void WriteGraphic(ushort id, uint flags)
        {
            bw.Write(id);
            bw.Write((ushort)0); // page
            bw.Write(0u); // firstVertex
            bw.Write((uint)sharedVerts.Length);
            bw.Write(0u); // firstIndex
            bw.Write((uint)sharedIndices.Length);
            bw.Write(0f); bw.Write(0f); bw.Write(0f);
            bw.Write(22f); bw.Write(22f); bw.Write(20f);
            bw.Write(flags);
        }

        WriteGraphic(id0, 0u);
        WriteGraphic(id1, 1u << 3); // 1 clockwise quarter turn sharing exact same vertex range

        foreach (var v in sharedVerts)
        {
            bw.Write(v.X);
            bw.Write(v.Y);
            bw.Write(v.Z);
            bw.Write(0f); // U
            bw.Write(0f); // V
            bw.Write((sbyte)0); bw.Write((sbyte)0); bw.Write((sbyte)127);
            bw.Write(v.Role);
            bw.Write(v.Flags);
            bw.Write(new byte[7]);
        }

        foreach (var index in sharedIndices)
        {
            bw.Write(index);
        }

        bw.Flush();
        return ms.ToArray();
    }

    private static void ResetWorld(WorldModelData data = null)
    {
        Shapes.Load("/nonexistent/shapes.jsonl");
        if (data == null)
        {
            WorldModelCollision.Clear();
        }
        else
        {
            WorldModelCollision.Load(data);
        }
    }

    [Fact]
    public void UowmRoundTripPreservesSharedVerticesAcrossQuarterTurns()
    {
        var (verts, indices) = NewMesh();
        // Thin strip along X=[0..22], Y=[0..4] (north edge).
        // After 1 clockwise quarter turn: (x, y) -> (22 - y, x) => X=[18..22], Y=[0..22] (east edge).
        AddBox(verts, indices, 0, 0, 0, 22, 4, 20);
        byte[] bytes = BuildUowmBinary(0x0100, 0x0101, verts.ToArray(), indices.ToArray());

        using var ms = new MemoryStream(bytes);
        var data = WorldModelData.Load(ms);
        ResetWorld(data);

        Assert.True(WorldModelCollision.TryGetModel(0x0100, out var g0));
        Assert.True(WorldModelCollision.TryGetModel(0x0101, out var g1));

        Assert.Equal(0, g0.MinX);
        Assert.Equal(0, g0.MinY);
        Assert.Equal(22 * WorldModelPack.Scale, g0.MaxX);
        Assert.Equal(4 * WorldModelPack.Scale, g0.MaxY);

        Assert.Equal(18 * WorldModelPack.Scale, g1.MinX);
        Assert.Equal(0, g1.MinY);
        Assert.Equal(22 * WorldModelPack.Scale, g1.MaxX);
        Assert.Equal(22 * WorldModelPack.Scale, g1.MaxY);

        // Verify g0 didn't get corrupted after compiling g1.
        Assert.True(g0.OverlapWalkBody(0, -10, 0, 0, 16 * 64, int.MinValue) > 0);
        Assert.Equal(0, g0.OverlapWalkBody(10, 0, 0, 0, 16 * 64, int.MinValue));
        Assert.True(g1.OverlapWalkBody(10, 0, 0, 0, 16 * 64, int.MinValue) > 0);
        Assert.Equal(0, g1.OverlapWalkBody(0, -10, 0, 0, 16 * 64, int.MinValue));
    }

    [Fact]
    public void ArchwayAllowsWalkingUnderLintelWhileBlockingJambsAndHighBodies()
    {
        var data = WorldModelData.FromModels(new[]
        {
            ArchwaySpec(0x0200),
            BoxSpec(0x0201, 0, 0, 0, 22, 22, 0), // flat ground hazard
            BoxSpec(0x0202, 22, 8, 0, 30, 14, 20) // overhangs into east neighbor tile
        });
        ResetWorld(data);

        // Under archway center (relSubX=0, relSubY=0): feet Z=0..16 clears lintel [16..20].
        Assert.Equal(0, SubTileCollision.ItemWalkOverlap(0x0200, 0, 20, 0, 0, 0, int.MinValue, 0, 0, 1, true));
        // Higher body (feet Z=2 -> head 18) hits lintel [16..20].
        Assert.True(SubTileCollision.ItemWalkOverlap(0x0200, 0, 20, 0, 0, 2, int.MinValue, 0, 0, 1, true) > 0);
        // Jambs at X=[0..4] -> relSubX=-9 block Z=0..16.
        Assert.True(SubTileCollision.ItemWalkOverlap(0x0200, 0, 20, 0, 0, 0, int.MinValue, -9, 0, 0, true) > 0);

        // Flat ground hazard has no walk volume -> preserves classic whole-tile blocking when wet/zero height.
        Assert.True(WorldModelCollision.TryGetModel(0x0201, out var flat));
        Assert.False(flat.HasWalkVolume);
        Assert.False(SubTileCollision.HasFineFootprint(0x0201, 0, true));
        Assert.False(SubTileCollision.HasFineFootprint(0x0201, 0, false));

        // Overhanging prop extends 1 tile east -> SumOverReach finds it from tile (1, 0).
        Assert.Equal(1, WorldModelCollision.MaxOverhangTiles);
        int overlap = SubTileCollision.SumOverReach(1, 0, -7, 0, 0, (tx, ty, sx, sy, own) =>
            tx == 0 && ty == 0 ? SubTileCollision.ItemWalkOverlap(0x0202, 0, 20, 0, 0, 0, int.MinValue, sx, sy, 0, own) : 0);
        Assert.True(overlap > 0);
    }

    [Fact]
    public void DynamicItemSubPositionShiftsWalkAndProjectileCollision()
    {
        // Narrow 6x6 pillar centered at tile center (8..14).
        var data = WorldModelData.FromModels(new[] { BoxSpec(0x0300, 8, 8, 0, 14, 14, 20) });
        ResetWorld(data);

        // Without SubX shift: center (0, 0) blocked, east (+6, 0) clear.
        Assert.True(SubTileCollision.ItemWalkOverlap(0x0300, 0, 20, 0, 0, 0, int.MinValue, 0, 0, 0, true) > 0);
        Assert.Equal(0, SubTileCollision.ItemWalkOverlap(0x0300, 0, 20, 0, 0, 0, int.MinValue, 6, 0, 0, true));

        // With item shifted east by SubX=+6: center (0, 0) clear, east (+6, 0) blocked.
        Assert.Equal(0, SubTileCollision.ItemWalkOverlap(0x0300, 0, 20, 6, 0, 0, int.MinValue, 0, 0, 0, true));
        Assert.True(SubTileCollision.ItemWalkOverlap(0x0300, 0, 20, 6, 0, 0, int.MinValue, 6, 0, 0, true) > 0);

        var terrain = new SyntheticTerrain();
        terrain.Add(1, 0, new SphereStatic { Graphic = 0x0300, Z = 0, Height = 20, SubX = 6, SubY = 0, Impassable = true });
        var passThroughOldCenter = new BodyState
        {
            Shape = BodyShape.Spark,
            X = SpherePhysics.One,
            Y = -SpherePhysics.One,
            Z = SpherePhysics.ZToQ(8),
            VY = SpherePhysics.One * 2
        };
        Assert.False(SpherePhysics.StepFirework(ref passThroughOldCenter, terrain));

        var hitShifted = new BodyState
        {
            Shape = BodyShape.Spark,
            X = SpherePhysics.One + 6 * SpherePhysics.FineUnit,
            Y = -SpherePhysics.One,
            Z = SpherePhysics.ZToQ(8),
            VY = SpherePhysics.One * 2
        };
        Assert.True(SpherePhysics.StepFirework(ref hitShifted, terrain));
        Assert.True(hitShifted.VY < 0);
    }

    [Fact]
    public void FireworkFliesThroughArchwayBouncesOffJambLintelAndRicochetsOffSlope()
    {
        var (rv, ri) = NewMesh();
        // 45-degree isotropic ramp facing -X/+Z: 1 tile (22 fine) horizontal = 70/9 UO Z.
        float zTop = 70f / 9f;
        ushort s0 = (ushort)rv.Count;
        rv.Add(new RawModelVertex(0, 0, 0, 1, 0));
        rv.Add(new RawModelVertex(22, 0, zTop, 1, 0));
        rv.Add(new RawModelVertex(22, 22, zTop, 1, 0));
        rv.Add(new RawModelVertex(0, 22, 0, 1, 0));
        ri.Add(s0); ri.Add((ushort)(s0 + 1)); ri.Add((ushort)(s0 + 2));
        ri.Add(s0); ri.Add((ushort)(s0 + 2)); ri.Add((ushort)(s0 + 3));

        var data = WorldModelData.FromModels(new[]
        {
            ArchwaySpec(0x0400),
            new RawModelSpec(0x0401, 0, rv.ToArray(), ri.ToArray()),
            BoxSpec(0x0402, 4, 4, 0, 18, 18, 8) // table/barrel prop
        });
        ResetWorld(data);

        var archTerrain = new SyntheticTerrain();
        archTerrain.Add(1, 1, new SphereStatic { Graphic = 0x0400, Z = 0, Height = 20, Impassable = true });

        // Through center opening at Z=8 -> passes unimpeded.
        var through = new BodyState
        {
            Shape = BodyShape.Spark,
            X = SpherePhysics.One,
            Y = 0,
            Z = SpherePhysics.ZToQ(8),
            VY = SpherePhysics.One * 2
        };
        Assert.False(SpherePhysics.StepFirework(ref through, archTerrain));
        Assert.True(through.Y > SpherePhysics.One);

        // At lintel Z=18 -> bounces back.
        var lintel = new BodyState
        {
            Shape = BodyShape.Spark,
            X = SpherePhysics.One,
            Y = 0,
            Z = SpherePhysics.ZToQ(18),
            VY = SpherePhysics.One * 2
        };
        Assert.True(SpherePhysics.StepFirework(ref lintel, archTerrain));
        Assert.True(lintel.VY < 0);

        // At jamb X = tile1 - 9 fine -> bounces back.
        var jamb = new BodyState
        {
            Shape = BodyShape.Spark,
            X = SpherePhysics.One - 9 * SpherePhysics.FineUnit,
            Y = 0,
            Z = SpherePhysics.ZToQ(8),
            VY = SpherePhysics.One * 2
        };
        Assert.True(SpherePhysics.StepFirework(ref jamb, archTerrain));
        Assert.True(jamb.VY < 0);

        // Slope ricochet: horizontal +X shot hits 45-deg slope facing (-1, 0, +1) -> deflects upward (+Z)!
        var slopeTerrain = new SyntheticTerrain();
        slopeTerrain.Add(1, 0, new SphereStatic { Graphic = 0x0401, Z = 0, Height = 8, Surface = true });
        var shot = new BodyState
        {
            Shape = BodyShape.Spark,
            X = 0,
            Y = 0,
            Z = SpherePhysics.ZToQ(4),
            VX = SpherePhysics.One * 2,
            VY = 0,
            VZ = SpherePhysics.Gravity // stays level after gravity subtraction
        };
        Assert.True(SpherePhysics.StepFirework(ref shot, slopeTerrain));
        Assert.True(shot.VZ > SpherePhysics.One / 4, $"Expected upward slope ricochet, got VZ={shot.VZ}");

        // Deterministic replay parity.
        var launch = SpherePhysics.LaunchFirework(archTerrain, SpherePhysics.One, 0, SpherePhysics.ZToQ(6), SpherePhysics.One, 3 * SpherePhysics.One, SpherePhysics.ZToQ(1));
        var b1 = new FireworkBurst(424242u, launch);
        var b2 = new FireworkBurst(424242u, launch);
        for (int t = 0; t < FireworkBurst.MaxTicks && !b1.Finished; t++)
        {
            b1.Step(archTerrain);
            b2.Step(archTerrain);
            Assert.Equal(b1.Checksum(), b2.Checksum());
        }
    }

    [Fact]
    public void ReusableRigidBodySolverCollidesWith3DWorldModels()
    {
        var data = WorldModelData.FromModels(new[]
        {
            BoxSpec(0x0500, 0, 8, 0, 22, 14, 20),
            BoxSpec(0x0501, 0, 0, 0, 22, 22, 10)
        });
        ResetWorld(data);

        var terrain = new SyntheticTerrain();
        terrain.Add(1, 0, new SphereStatic { Graphic = 0x0500, Z = 0, Height = 20, Impassable = true });
        terrain.Add(2, 0, new SphereStatic { Graphic = 0x0501, Z = 0, Height = 10, Surface = true });

        var sphere = SpherePhysics.Rest(terrain, BodyShape.Sphere, 0, 0, 0, 0);
        Assert.True(SpherePhysics.TryKick(ref sphere, -SpherePhysics.FineUnit * 6, 0, 0, SpherePhysics.One, 0, true));
        Assert.False(sphere.Asleep);

        bool bounced = false;
        for (int i = 0; i < 40; i++)
        {
            SpherePhysics.Step(ref sphere, terrain);
            if (sphere.VX < 0)
            {
                bounced = true;
                break;
            }
        }

        Assert.True(bounced);
        Assert.True(sphere.X < SpherePhysics.One);
        // Support height from 3D surface model at tile (2, 0).
        Assert.Equal(SpherePhysics.ZToQ(10), SpherePhysics.GroundAt(terrain, 2 * SpherePhysics.One, 0, SpherePhysics.ZToQ(10)));
    }

    [Fact]
    public void RepeatedHotPathQueriesDoNotAllocate()
    {
        var data = WorldModelData.FromModels(new[] { ArchwaySpec(0x0600) });
        ResetWorld(data);
        var terrain = new SyntheticTerrain();
        terrain.Add(1, 0, new SphereStatic { Graphic = 0x0600, Z = 0, Height = 20, Impassable = true });

        // Warm up lazy model compilation and thread-static buffers.
        _ = SubTileCollision.ItemWalkOverlap(0x0600, 0, 20, 0, 0, 0, int.MinValue, 0, 0, 6, true);
        var warm = new BodyState { Shape = BodyShape.Spark, X = 0, Y = 0, Z = SpherePhysics.ZToQ(18), VX = SpherePhysics.One };
        SpherePhysics.StepFirework(ref warm, terrain);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            _ = SubTileCollision.ItemWalkOverlap(0x0600, 0, 20, 0, 0, 0, int.MinValue, 0, 0, 6, true);
            var body = new BodyState { Shape = BodyShape.Spark, X = 0, Y = 0, Z = SpherePhysics.ZToQ(18), VX = SpherePhysics.One };
            SpherePhysics.StepFirework(ref body, terrain);
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void RealWorldModelsPackLoadsAndCompilesKeyGraphics()
    {
        string packPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "../../../../../..", "UltimateAssets/assets/world_models/models.bin"));
        if (!File.Exists(packPath))
        {
            return;
        }

        var sw = Stopwatch.StartNew();
        Assert.True(WorldModelCollision.Load(packPath));
        sw.Stop();

        Assert.True(WorldModelCollision.Count > 7000, $"Expected >7000 graphics, got {WorldModelCollision.Count}");
        Assert.True(WorldModelCollision.RawWalkOverhangTiles <= WorldModelPack.MaxOverhangLimit,
            $"Unexpected raw walk overhang > {WorldModelPack.MaxOverhangLimit}: {WorldModelCollision.RawWalkOverhangTiles}");
        Assert.True(WorldModelCollision.RawProjectileOverhangTiles <= WorldModelPack.MaxOverhangLimit,
            $"Unexpected raw projectile overhang > {WorldModelPack.MaxOverhangLimit}: {WorldModelCollision.RawProjectileOverhangTiles}");
        Assert.Equal(WorldModelCollision.RawWalkOverhangTiles, WorldModelCollision.WalkOverhangTiles);
        Assert.Equal(WorldModelCollision.RawProjectileOverhangTiles, WorldModelCollision.ProjectileOverhangTiles);
        var lowOver = new List<string>();
        using (var fs = File.OpenRead(packPath))
        {
            var d = WorldModelData.Load(fs);
            foreach (var g in d.Graphics)
            {
                if (g.IndexCount == 0)
                {
                    continue;
                }

                int outside = Math.Max(Math.Max(-g.MinX, -g.MinY), Math.Max(g.MaxX - WorldModelPack.TileUnits, g.MaxY - WorldModelPack.TileUnits));
                int shiftedOutside = Math.Max(0, outside) + WorldModelPack.MaxDynamicShift;
                if (shiftedOutside > WorldModelPack.MaxOverhangLimit * WorldModelPack.TileUnits)
                {
                    lowOver.Add($"0x{g.Id:X4} min=({g.MinX / 64f:F1},{g.MinY / 64f:F1},{g.MinZ / 64f:F1}) shiftedOutside={shiftedOutside / 64f:F1}");
                }
            }
        }
        Assert.True(lowOver.Count == 0, $"Unexpected shifted overhang > {WorldModelPack.MaxOverhangLimit}: {string.Join("; ", lowOver)}");

        foreach (int id in new[] { 0x0007, 0x0E77, 0x0B34, 0x013D })
        {
            Assert.True(WorldModelCollision.TryGetModel(id, out var model), $"Missing graphic 0x{id:X4}");
            Assert.True(model.Triangles.Length > 0, $"Empty triangles for 0x{id:X4}");
            Assert.True(model.HasWalkVolume, $"Expected walk volume for 0x{id:X4}");
        }

        // Verify barrel 0x0E77 blocks center and wall 0x0007 blocks south edge.
        Assert.True(SubTileCollision.ItemWalkOverlap(0x0E77, 0, 8, 0, 0, 0, int.MinValue, 0, 0, 0, true) > 0);
        Assert.True(SubTileCollision.ItemWalkOverlap(0x0007, 0, 20, 0, 0, 0, int.MinValue, 0, 9, 0, true) > 0);
    }

    [Fact]
    public void JumpLandingUsesCalcHeightWhileRigidBodyUsesModelSupport()
    {
        var data = WorldModelData.FromModels(new[] { BoxSpec(0x0700, 0, 0, 0, 22, 22, 12) });
        ResetWorld(data);

        var terrain = new SyntheticTerrain();
        terrain.Add(0, 0, new SphereStatic { Graphic = 0x0700, Z = 0, Height = 6, Surface = true });

        Assert.Equal(SpherePhysics.ZToQ(6), SpherePhysics.GroundAt(terrain, 0, 0, SpherePhysics.ZToQ(20), stepUpZ: 20, jumpLanding: true));
        Assert.Equal(SpherePhysics.ZToQ(12), SpherePhysics.GroundAt(terrain, 0, 0, SpherePhysics.ZToQ(20), stepUpZ: 20, jumpLanding: false));
    }

    [Fact]
    public void TileInteriorModelShiftedAcrossSeamBlocksAdjacentTile()
    {
        // Entirely inside its owner tile [0..22], then shifted +10 fine cells east across the seam.
        var data = WorldModelData.FromModels(new[] { BoxSpec(0x0710, 6, 8, 0, 18, 14, 20) });
        ResetWorld(data);

        Assert.True(WorldModelCollision.WalkOverhangTiles >= 1);
        int overlap = SubTileCollision.SumOverReach(1, 0, -9, 0, 0, (tx, ty, sx, sy, own) =>
            tx == 0 && ty == 0 ? SubTileCollision.ItemWalkOverlap(0x0710, 0, 20, 10, 0, 0, int.MinValue, sx, sy, 0, own) : 0);
        Assert.True(overlap > 0);

        var terrain = new SyntheticTerrain();
        terrain.Add(0, 0, new SphereStatic { Graphic = 0x0710, Z = 0, Height = 20, SubX = 10, SubY = 0, Impassable = true });
        PhysicsHit hit;
        Assert.True(SpherePhysics.SweepWorld(
            terrain,
            SpherePhysics.One - 9 * SpherePhysics.FineUnit, -SpherePhysics.One, SpherePhysics.ZToQ(8),
            SpherePhysics.One - 9 * SpherePhysics.FineUnit, SpherePhysics.One, SpherePhysics.ZToQ(8),
            SpherePhysics.FineUnit, SpherePhysics.FineUnit * 2, out hit));
        Assert.Equal(0x0710, hit.Graphic);
    }

    [Fact]
    public void MultiTileFallbackSweepDoesNotTunnelThroughIntermediateObstacle()
    {
        ResetWorld();
        var terrain = new SyntheticTerrain();
        // Footprintless graphic at (1, 0) between x=0 and x=3*One.
        terrain.Add(1, 0, new SphereStatic { Graphic = 0x7E01, Z = 0, Height = 20, Impassable = true });

        PhysicsHit hit;
        Assert.True(SpherePhysics.SweepWorld(
            terrain,
            0, 0, SpherePhysics.ZToQ(8),
            3 * SpherePhysics.One, 0, SpherePhysics.ZToQ(8),
            SpherePhysics.FineUnit, SpherePhysics.FineUnit * 2, out hit));
        Assert.Equal(0x7E01, hit.Graphic);
        Assert.True(hit.Fraction > 0 && hit.Fraction < SpherePhysics.HitFractionOne);

        // Reviewed footprint graphic at (1, 0) with a narrow central bar [10..12] x [0..22].
        Shapes.Parse("{\"id\":\"0x7E02\",\"rows\":[0,0,0,0,0,0,0,0,0,0,4194303,4194303,0,0,0,0,0,0,0,0,0,0]}", false);
        terrain.Statics.Clear();
        terrain.Add(1, 0, new SphereStatic { Graphic = 0x7E02, Z = 0, Height = 20, Impassable = true });
        Assert.True(SpherePhysics.SweepWorld(
            terrain,
            0, 0, SpherePhysics.ZToQ(8),
            3 * SpherePhysics.One, 0, SpherePhysics.ZToQ(8),
            SpherePhysics.FineUnit, SpherePhysics.FineUnit * 2, out hit));
        Assert.Equal(0x7E02, hit.Graphic);
        Assert.True(hit.Fraction > 0 && hit.Fraction < SpherePhysics.HitFractionOne);
    }

    [Fact]
    public void SimultaneousEqualTimeHitsBreakTiesDeterministically()
    {
        ResetWorld();
        var a = new SphereStatic { Graphic = 0x7E10, Z = 0, Height = 20, Impassable = true };
        var b = new SphereStatic { Graphic = 0x7E11, Z = 0, Height = 20, Impassable = true };

        var forward = new SyntheticTerrain();
        forward.Add(1, 0, a);
        forward.Add(1, 0, b);

        var reversed = new SyntheticTerrain();
        reversed.Add(1, 0, b);
        reversed.Add(1, 0, a);

        PhysicsHit h1, h2;
        Assert.True(SpherePhysics.SweepWorld(forward, 0, 0, SpherePhysics.ZToQ(8), 2 * SpherePhysics.One, 0, SpherePhysics.ZToQ(8), SpherePhysics.FineUnit, SpherePhysics.FineUnit * 2, out h1));
        Assert.True(SpherePhysics.SweepWorld(reversed, 0, 0, SpherePhysics.ZToQ(8), 2 * SpherePhysics.One, 0, SpherePhysics.ZToQ(8), SpherePhysics.FineUnit, SpherePhysics.FineUnit * 2, out h2));
        Assert.Equal(h1.Graphic, h2.Graphic);
        Assert.Equal(0x7E10, h1.Graphic);
        Assert.Equal(h1.Fraction, h2.Fraction);
        Assert.Equal(h1.NormalX, h2.NormalX);
        Assert.Equal(h1.NormalY, h2.NormalY);
        Assert.Equal(h1.NormalZ, h2.NormalZ);
    }

    [Fact]
    public void IsqrtAndVertexDomainBoundsRejectInvalidValuesSafely()
    {
        Assert.Equal(3037000499L, SpherePhysics.Isqrt(long.MaxValue));
        Assert.Equal(3037000499L, SpherePhysics.Isqrt(long.MaxValue - 1));
        Assert.Throws<InvalidDataException>(() => WorldModelData.ToFixed64(float.NaN));
        Assert.Throws<InvalidDataException>(() => WorldModelData.ToFixed64(float.PositiveInfinity));
        Assert.Throws<InvalidDataException>(() => WorldModelData.ToFixed64(1e20f));
        Assert.Throws<InvalidDataException>(() => WorldModelData.FromModels(new[]
        {
            BoxSpec(0x0720, 0, 0, 0, 2048f, 22, 20)
        }));
    }

    [Fact]
    public void WaterLandingWithoutSupportZDoesNotThrow()
    {
        ResetWorld();
        var terrain = new SyntheticTerrain();
        terrain.Add(0, 0, new SphereStatic { Graphic = 0x7E20, Z = 0, Height = 0, Wet = true, Impassable = true });

        PhysicsHit hit;
        _ = SpherePhysics.SweepWorld(
            terrain,
            0, 0, SpherePhysics.ZToQ(8),
            0, 0, SpherePhysics.ZToQ(2),
            SpherePhysics.FineUnit, SpherePhysics.FineUnit * 2,
            out hit,
            supportZ: null,
            waterLanding: true);
    }
}
