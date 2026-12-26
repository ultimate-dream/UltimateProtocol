// Generates shapes.jsonl: which of the 22x22 fine sub-cells of a tile each
// impassable static item actually stands on, so mobiles (who can stand anywhere on that grid)
// can walk up to thin walls, posts and trees instead of being kept a whole tile away.
//
//   dotnet run --project scripts/shapes -- <uo assets dir> <out shapes.jsonl> [<review png>]
//
// The review sheet draws a sample of walls,
// posts, trees, statues... with their blocked cells red over the art (REVIEW=random:<n>:<seed> for
// a random sample, REVIEW=0x00C8,0x0136 for chosen items). DUMP=0x0007 also prints that item's art
// silhouette, to check a footprint against the picture.
//
// Shapes are read from the art. A static's art is drawn with its bottom-centre on the
// tile's front (south) corner, so the tile centre is at (width / 2, height - 22) in the image and
// a ground point (fx, fy) of the tile (tiles, -0.5..0.5 from the centre) appears at
//   x = width / 2 + (fx - fy) * 22,   y = height - 22 + (fx + fy) * 22.
// The item is taken to be a prism of its tiledata height standing on its base: a ground point is
// under it when the art covers both the point and the point 4 * height pixels above it, where the
// item's top is. For solids whose base is convex along the view direction (walls of any thickness,
// corners, posts, crates) that is exactly the base. Impassable surfaces (tables, counters) are
// see-through under their tops, so for them only the top, moved down to the ground, counts.
// Where that covers under half of what the earlier front-edge rule below finds (a statue on thin
// legs, a wall a cell thick whose base is a pixel off the tile's edge), the front-edge rule decides
// (FOOTPRINT_RULE=old uses it for everything):
// the lowest opaque pixel of each image column that falls inside the tile's diamond is where
// the object meets the ground: the front edge of its base. Behind that edge:
//   - walls, doors, windows, fences and railings are a strip as deep as the piece is thick. A
//     piece along one tile edge spans 22 px of screen width per tile of length; the extra width of
//     its opaque pixels is its depth, so depth = (content width - 22) / 22 tiles (44 px of length
//     for corner pieces, which stand on two edges), within 1/16..1/2;
//   - anything else is taken to have a base symmetric front to back (a post or trunk is a
//     circle, a crate a diamond), so the front edge is mirrored about the base's middle.
// Items whose base covers (nearly) the whole tile, and items whose base can't be found, are left
// out: they keep blocking the whole tile, as before.
//
// Narrow and round things (trees, lamp and sign posts, barrels, pillars) collide as a circle where
// their art meets the ground instead (BaseCircle), so a body slips around them; their light and
// sort volumes stay the cells above. A tree's extruded footprint is its whole crown.
//
// Bars with gaps (iron fences and gates, railings, portcullises: lattice names whose art over their
// base is under 70% opaque) get an empty light volume, so light passes them.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ClassicUO.Assets;
using ClassicUO.Utility;

internal static class Program
{
    private const int N = 22;          // fine cells per tile edge (the uohd grid, PROTOCOL.md)
    private const int FULL = N * N * 15 / 16; // at least this many blocked cells: whole tile

    private static int Main(string[] args)
    {
        if (args.Length >= 1 && args[0] == "self-test")
        {
            TentApiTests.Run();
            PrismSelfTests.Run();
            return 0;
        }
        if (args.Length == 4 && args[0] == "corner-stair-fixtures")
        { CornerStairGeometryFixtures.Run(args[1],args[2],args[3]); return 0; }
        if (args.Length == 4 && args[0] == "door-fixtures")
        { DoorGeometryFixtures.Run(args[1],args[2],args[3]); return 0; }
        if (args.Length == 4 && args[0] == "dungeon-fixtures")
        { DungeonGeometryFixtures.Run(args[1],args[2],args[3]); return 0; }
        if (args.Length == 4 && args[0] == "plaster-fixtures")
        { PlasterGeometryFixtures.Run(args[1],args[2],args[3]); return 0; }
        if (args.Length == 4 && args[0] == "low-masonry-fixtures")
        { LowMasonryGeometryFixtures.Run(args[1],args[2],args[3]); return 0; }
        if (args.Length == 4 && args[0] == "stair-fixtures")
        {
            StairGeometryFixtures.Run(args[1],args[2],args[3]);
            StairMapAudit.Run(args[1],args[2],Path.ChangeExtension(args[3],"map0-coverage.json"));
            return 0;
        }
        if (args.Length == 4 && args[0] == "roof-fixtures")
        {
            var roofFiles=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(args[1]));
            roofFiles.TileData.Load();roofFiles.Arts.Load();
            RoofGeometryFixtures.Run(roofFiles,args[2],args[3]);
            return 0;
        }
        if (args.Length == 4 && args[0] == "thatch-fixtures")
        {
            ThatchGeometryFixtures.Run(args[1],args[2],args[3]);
            ThatchJoinTests.Run(args[1],args[2],Path.ChangeExtension(args[3],"joins.json"));
            return 0;
        }
        if (args.Length == 4 && args[0] == "tent-fixtures")
        {
            TentRealTests.Run(args[1],args[2],args[3]);
            return 0;
        }
        if (args.Length == 4 && args[0] == "leaf-fixtures")
        {
            LeafGeometryFixtures.Run(args[1],args[2],args[3]);
            return 0;
        }
        if (args.Length == 2 && args[0] == "validate-data")
        {
            GeometrySelfTests.ValidateData(args[1]);
            return 0;
        }
        if (args.Length == 4 && args[0] == "corner-fixtures")
        {
            CornerGeometryFixtures.Run(args[1],args[2],args[3]);
            return 0;
        }
        if (args.Length == 4 && args[0] == "post-fixtures")
        {
            PostGeometryFixtures.Run(args[1],args[2],args[3]);
            return 0;
        }
        if (args.Length >= 4 && args[0] == "inspect-art")
        {
            ShapeArtProbe.Run(args);
            return 0;
        }
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: shapes <uo assets dir> <out shapes.jsonl> [<review png>]");
            return 1;
        }

        var version = (ClientVersion)((7 << 24) | (0 << 16) | (117 << 8) | 33);
        var files = new UOFileManager(version, args[0]);
        files.TileData.Load();
        files.Arts.Load();

        var lines = new List<string>();
        var review = new List<(ushort Id, string Name, uint[] Pixels, int W, int H, bool[] Blocked)>();
        int impassable = 0, partial = 0, full = 0, unknown = 0, circles = 0, lattices = 0;
        StaticTiles[] data = files.TileData.StaticData;

        for (int id = 0; id < data.Length; id++)
        {
            ref StaticTiles tile = ref data[id];

            if ((tile.Flags & TileFlag.Impassable) == 0)
            {
                continue;
            }

            impassable++;
            var art = files.Arts.GetArt((uint)(id + ArtLoader.MAX_LAND_DATA_INDEX_COUNT));

            if (art.Pixels.IsEmpty || art.Width == 0 || art.Height < 22)
            {
                unknown++;
                continue;
            }

            uint[] pixels = art.Pixels.ToArray();

            if (Environment.GetEnvironmentVariable("DUMP") is string dump && Convert.ToInt32(dump, 16) == id)
            {
                Console.WriteLine($"0x{id:X4} {tile.Name} {art.Width}x{art.Height} flags {tile.Flags}");

                for (int y = 0; y < art.Height; y += 2)
                {
                    var line = new StringBuilder($"{y,3} ");

                    for (int x = 0; x < art.Width; x++)
                    {
                        line.Append((pixels[y * art.Width + x] >> 24) != 0 ? '#' : '.');
                    }

                    Console.WriteLine(line);
                }
            }
            string name = (tile.Name ?? string.Empty).Trim().ToLowerInvariant();
            bool thin = (tile.Flags & (TileFlag.Wall | TileFlag.Door | TileFlag.Window)) != 0
                        || name.Contains("wall") || name.Contains("fence") || name.Contains("railing")
                        || name.Contains("palisade") || name.Contains("door");

            bool surface = (tile.Flags & TileFlag.Surface) != 0;
            // The extruded base, unless it covers under half of what the front-edge rule finds: a
            // statue on thin legs, or a wall a cell or two thick, whose base in the art is a pixel off
            // the tile's edge. (FOOTPRINT_RULE=old: the front-edge rule only.)
            bool[] edged = Footprint(pixels, art.Width, art.Height, thin);
            bool[] blocked = edged;
            string rule = "edge";

            if (Environment.GetEnvironmentVariable("FOOTPRINT_RULE") != "old")
            {
                bool[] extruded = Extruded(pixels, art.Width, art.Height, tile.Height, surface);

                if (extruded.Count(b => b) * 2 >= edged.Count(b => b))
                {
                    blocked = extruded;
                    rule = "extruded";
                }
            }
            int count = blocked.Count(b => b);

            if (count == 0)
            {
                unknown++;
                continue;
            }

            if (count >= FULL)
            {
                full++;
                continue;
            }

            partial++;
            float opacity = Opacity(pixels, art.Width, art.Height, tile.Height, blocked);

            if (Environment.GetEnvironmentVariable("OPACITY") is string probe && (probe == "all" || probe.Split(',').Any(p => Convert.ToInt32(p, 16) == id)))
            {
                Console.WriteLine($"0x{id:X4} {name} opacity {opacity:F2}");
            }

            string collide = null;
            bool[] disc = null;

            // Bars with gaps (an iron fence or gate, a railing, a portcullis): light passes them.
            bool seeThrough = opacity < SeeThroughOpacity && Lattice.Any(name.Contains);

            if (seeThrough)
            {
                lattices++;
            }

            if (!thin && !surface && BaseCircle(pixels, art.Width, art.Height, out int bx, out int by, out int br))
            {
                if (Round.Any(name.Contains))
                {
                    collide = $"{{\"for\":[\"collide\"],\"circle\":[{bx},{by},{br}]}}";
                    circles++;
                    disc = new bool[N * N];

                    for (int j = 0; j < N; j++)
                    {
                        for (int i = 0; i < N; i++)
                        {
                            int dx = i - N / 2 - bx, dy = j - N / 2 - by;
                            disc[j * N + i] = dx * dx + dy * dy <= br * (br + 1);
                        }
                    }
                }
            }

            var cells = new List<string>();

            for (int y = 0; y < N; y++)
            {
                int mask = 0;

                for (int x = 0; x < N; x++)
                {
                    if (blocked[y * N + x])
                    {
                        mask |= 1 << x;
                    }
                }

                cells.Add(mask.ToString("X6"));
            }

            // One record per line; the same cells for every purpose (shapes.overrides.jsonl splits them).
            lines.Add("{\"id\":\"0x" + id.ToString("X4") + "\",\"name\":" + System.Text.Json.JsonSerializer.Serialize(name) +
                      ",\"rule\":\"" + rule + "\",\"kind\":\"" + (thin ? "thin" : "compact") +
                      "\",\"volumes\":[" + (collide != null ? collide + "," : "") + (seeThrough ? "{\"for\":[\"light\"],\"cells\":[]}," : "") +
                      "{\"for\":[" + (collide != null ? "" : "\"collide\",") + (seeThrough ? "" : "\"light\",") + "\"sort\"],\"cells\":[" +
                      string.Join(",", cells.Select(c => "\"" + c + "\"")) + "]}]}");
            // The sheet shows what a body bumps into.
            review.Add(((ushort)id, name, pixels, art.Width, art.Height, disc ?? blocked));
        }

        var header = new[]
        {
            "// uohd shapes of the art (SHAPES.md), generated by scripts/shapes: do not edit by hand",
            "// (regenerate with `task shapes`; hand fixes go in shapes.overrides.jsonl). JSON Lines,",
            "// purpose footprints, independent structure, and versioned geometry records (SHAPES.md).",
            "// cells: 22 hex rows, subY = -11..+10 (north to south); bit subX + 11 (bit 0 = west edge) is blocked.",
            "// rule: extruded (the art as a prism of the item's tiledata height) or edge (the front edge of its base).",
            "// Missing purpose footprints retain their whole-tile compatibility behavior.",
            "// circle: [x, y, r], the disc a narrow or round item (a trunk, a post, a barrel) collides as.",
            "// An empty light volume: bars with gaps (iron fences and gates, railings), which light passes.",
            $"// {partial} partial footprints of {impassable} impassable items ({full} whole-tile, {unknown} without a readable base); {circles} collide as circles."
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1])));
        string[] structures = StructureGenerator.Generate(files, Footprint, Opacity).ToArray();
        string overrides = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1])), Path.GetFileNameWithoutExtension(args[1]) + ".overrides" + Path.GetExtension(args[1]));
        string[] geometry = GeometryGenerator.Generate(files, structures, overrides).ToArray();
        // Build and validate everything before atomically replacing the generated data.
        string temporary = args[1] + ".tmp";
        using (var writer = new StreamWriter(temporary) { NewLine = "\n" })
            foreach (string line in header.Concat(lines).Concat(structures).Concat(geometry)) writer.WriteLine(line);
        Uohd.World.Shapes.Load(temporary);
        if (File.Exists(overrides)) { Uohd.World.Shapes.Parse(File.ReadAllText(overrides), true); }
        File.Move(temporary, args[1], true);
        Console.WriteLine($"{geometry.Length} versioned geometry records (reader supports through version{Uohd.World.ShapeGeometry.Version}); legacy masks and structural records preserved");
        Console.WriteLine($"{impassable} impassable items: {partial} partial, {full} whole tile, {unknown} unreadable, {circles} circles, {lattices} see-through -> {args[1]}");

        if (args.Length > 2)
        {
            WriteReview(args[2], review);
            File.WriteAllText(Path.ChangeExtension(args[2], ".geometry.json"), System.Text.Json.JsonSerializer.Serialize(GeometryGenerator.Report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            GeometryReview.Write(files, Path.ChangeExtension(args[2], ".geometry.png"));
        }

        return 0;
    }

    // Names of things that may be bars with gaps; under this opacity (iron fences 0.4-0.6, railings
    // 0.55, portcullises 0.65; wooden fences 0.77 and up, walls 0.95) light passes them.
    private static readonly string[] Lattice = { "fence", "railing", "gate", "grate", "portcullis", "bars" };
    private const float SeeThroughOpacity = (float)Uohd.Enclosures.EnclosureConstants.SeeThroughOpacity;

    // How much of what stands over an item's base is opaque: the share of opaque pixels among those
    // above its blocked cells, up to its height (4 * height pixels), each pixel counted once. A wall
    // is nearly solid; an iron fence, bars with gaps between them, is mostly see-through.
    private static float Opacity(uint[] pixels, int w, int h, int height, bool[] blocked)
    {
        float cx = w / 2f, cy = h - 22f;
        int lift = 4 * Math.Max(height, 1);
        var region = new bool[w * h];
        int opaque = 0, total = 0;

        for (int j = 0; j < N; j++)
        {
            for (int i = 0; i < N; i++)
            {
                if (!blocked[j * N + i])
                {
                    continue;
                }

                float fx = (i + 0.5f) / N - 0.5f, fy = (j + 0.5f) / N - 0.5f;
                float sx = cx + (fx - fy) * 22f, sy = cy + (fx + fy) * 22f;

                // A cell is about 2 px wide on screen.
                for (int px = (int)MathF.Floor(sx - 1f); px <= (int)MathF.Floor(sx + 1f); px++)
                {
                    for (int t = 0; t <= lift; t++)
                    {
                        int py = (int)MathF.Floor(sy) - t;

                        if (px < 0 || px >= w || py < 0 || py >= h || region[py * w + px])
                        {
                            continue;
                        }

                        region[py * w + px] = true;
                        total++;

                        if ((pixels[py * w + px] >> 24) != 0)
                        {
                            opaque++;
                        }
                    }
                }
            }
        }

        return total == 0 ? 1f : opaque / (float)total;
    }

    // Names of the narrow or round things that collide as a circle. (A size rule, a circle much
    // smaller than the cells, also takes ship hulls, roof pieces and flags.)
    private static readonly string[] Round = { "tree", "trunk", "stump", "post", "pole", "lamp", "sign", "barrel", "keg", "pillar", "column" };

    // The circle where an item meets the ground, in signed sub-positions and cells: the run of opaque
    // pixels at the bottom of the art (on the tile), measured over the base's own height on screen.
    // A ground circle of radius R fine units is a screen circle of radius R * sqrt(2) (the tile's
    // diamond is 44 x 44 px for 22 x 22 units), so its lowest point is R * sqrt(2) below its centre.
    private static bool BaseCircle(uint[] pixels, int w, int h, out int x, out int y, out int r)
    {
        x = y = r = 0;
        float cx = w / 2f, cy = h - 22f;

        bool Opaque(int px, int py) => px >= 0 && py >= 0 && px < w && py < h && (pixels[py * w + px] >> 24) != 0;

        // The lowest opaque pixel on the tile's diamond: the front of the base.
        int yb = -1, xb = -1;

        for (int py = h - 1; py >= 0 && yb < 0; py--)
        {
            for (int px = 0; px < w; px++)
            {
                if (Opaque(px, py) && Math.Abs(px + 0.5f - cx) + Math.Abs(py + 0.5f - cy) <= 22f)
                {
                    yb = py;
                    xb = px;

                    break;
                }
            }
        }

        if (yb < 0)
        {
            return false;
        }

        // The widest run of opaque pixels through the base's column, over `band` rows above its front.
        (int Width, float Centre) Widest(int band)
        {
            int best = 0;
            float centre = xb + 0.5f;

            for (int py = yb; py >= Math.Max(0, yb - band); py--)
            {
                if (!Opaque(xb, py))
                {
                    continue;
                }

                int l = xb, rr = xb;

                while (Opaque(l - 1, py))
                {
                    l--;
                }

                while (Opaque(rr + 1, py))
                {
                    rr++;
                }

                if (rr - l + 1 > best)
                {
                    best = rr - l + 1;
                    centre = (l + rr + 1) / 2f;
                }
            }

            return (best, centre);
        }

        // The base's front rows first, then up to the centre of the circle they give, until it holds
        // (a cylinder is widest from its centre up; a lamp post's plate, at its centre).
        (int width, float xc) = Widest(3);
        float radius = width / (2f * MathF.Sqrt(2f));

        for (int i = 0; i < 8; i++)
        {
            (int next, float nextXc) = Widest((int)MathF.Ceiling(radius * MathF.Sqrt(2f)));

            if (next <= width)
            {
                break;
            }

            (width, xc) = (next, nextXc);
            radius = width / (2f * MathF.Sqrt(2f));
        }

        float across = xc - cx, down = yb + 1 - radius * MathF.Sqrt(2f) - cy;
        float u = (across + down) / 2f, v = (down - across) / 2f;
        x = (int)MathF.Round(u);
        y = (int)MathF.Round(v);
        r = Math.Max(1, (int)MathF.Round(radius));

        return r <= 8 && x >= -N / 2 && x < N / 2 && y >= -N / 2 && y < N / 2;
    }

    // Blocked fine cells of an item standing as a prism of its tiledata height on its base: a ground
    // point (sx, sy) on screen is under it when the art covers both that point and the point 4 *
    // height pixels above it (where the item's top is over that ground). For a solid whose base is
    // convex along the view direction (walls, corners, crates, posts) that is exactly its base: a
    // point in front of the base shows the item's side face, but the point above it is empty sky. A
    // surface on legs (a table) is see-through under its top, so only the top, moved down to the
    // ground, counts.
    private static bool[] Extruded(uint[] pixels, int w, int h, int height, bool surface)
    {
        float cx = w / 2f, cy = h - 22f;
        int lift = 4 * Math.Max(height, 1);
        var blocked = new bool[N * N];

        bool Opaque(float x, float y)
        {
            int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);

            return xi >= 0 && yi >= 0 && xi < w && yi < h && (pixels[yi * w + xi] >> 24) != 0;
        }

        for (int j = 0; j < N; j++)
        {
            for (int i = 0; i < N; i++)
            {
                float fx = (i + 0.5f) / N - 0.5f, fy = (j + 0.5f) / N - 0.5f;
                float sx = cx + (fx - fy) * 22f, sy = cy + (fx + fy) * 22f;

                if (Opaque(sx, sy - lift) && (surface || Opaque(sx, sy)))
                {
                    blocked[j * N + i] = true;
                }
            }
        }

        return blocked;
    }

    // Blocked fine cells, row-major (subY * 16 + subX).
    private static bool[] Footprint(uint[] pixels, int w, int h, bool thin)
    {
        float cx = w / 2f, cy = h - 22f;
        var bottom = new int[w];
        var contact = new bool[w];

        for (int x = 0; x < w; x++)
        {
            bottom[x] = -1;

            for (int y = h - 1; y >= 0; y--)
            {
                if ((pixels[y * w + x] >> 24) != 0)
                {
                    bottom[x] = y;
                    break;
                }
            }

            if (bottom[x] < 0)
            {
                continue;
            }

            // The lowest pixel must lie on the tile's diamond (a pixel of slack at the edges).
            float dx = x + 0.5f - cx, dy = bottom[x] + 0.5f - cy;
            contact[x] = MathF.Abs(dx) + MathF.Abs(dy) <= 23f;
        }

        // Middle of a compact base: where its front edge ends, at the outermost contact columns.
        int left = Array.IndexOf(contact, true), right = Array.LastIndexOf(contact, true);
        float middle = left >= 0 ? (bottom[left] + bottom[right]) / 2f + 0.5f : cy;
        var blocked = new bool[N * N];

        // Thin pieces: their front edge on the ground (edge), and how deep they are behind it.
        var edge = new List<(float X, float Y)>();
        int firstColumn = Array.FindIndex(bottom, b => b >= 0), lastColumn = Array.FindLastIndex(bottom, b => b >= 0);
        // A corner piece stands on two edges (ground contact well to both sides of the centre, not
        // just a wall's end face past it): 44 px of length.
        bool corner = Array.FindIndex(contact, c => c) < cx - 12 && Array.FindLastIndex(contact, c => c) > cx + 12;
        float depth = Math.Clamp((lastColumn - firstColumn + 1 - (corner ? 44f : 22f)) / 22f, 1f / N, 0.5f);

        for (int x = 0; x < w && thin; x++)
        {
            if (contact[x])
            {
                float gx = (x + 0.5f - cx) / 22f, gy = (bottom[x] + 0.5f - cy) / 22f;
                edge.Add(((gx + gy) / 2f, (gy - gx) / 2f));
            }
        }

        for (int j = 0; j < N; j++)
        {
            for (int i = 0; i < N; i++)
            {
                float fx = (i + 0.5f) / N - 0.5f, fy = (j + 0.5f) / N - 0.5f;
                float sx = cx + (fx - fy) * 22f, sy = cy + (fx + fy) * 22f;

                if (thin)
                {
                    // Within the piece's depth of its front edge, on the far side of it. (The
                    // ground behind a wall shows in columns of its top, not of its base, so the
                    // nearest edge point decides, not the cell's own image column.)
                    float nearest = float.MaxValue, edgeY = 0f;

                    foreach (var (px, py) in edge)
                    {
                        float d = (px - fx) * (px - fx) + (py - fy) * (py - fy);

                        if (d < nearest)
                        {
                            nearest = d;
                            edgeY = cy + (px + py) * 22f;
                        }
                    }

                    if (edge.Count > 0 && MathF.Sqrt(nearest) <= depth + 0.5f / N && sy <= edgeY + 0.5f)
                    {
                        blocked[j * N + i] = true;
                    }

                    continue;
                }

                int column = (int)MathF.Floor(sx);

                if (column < 0 || column >= w || !contact[column])
                {
                    continue;
                }

                float front = bottom[column] + 0.5f;

                if (sy > front)
                {
                    continue; // in front of the object
                }

                if (sy < 2f * middle - front)
                {
                    continue; // behind a compact base
                }

                blocked[j * N + i] = true;
            }
        }

        return blocked;
    }

    // A sheet of footprints drawn over their art (3x), for checking by eye.
    private static void WriteReview(string path, List<(ushort Id, string Name, uint[] Pixels, int W, int H, bool[] Blocked)> items)
    {
        string[] groups = { "wall", "fence", "railing", "door", "window", "post", "lamp", "tree", "pillar", "column", "statue", "sign", "torch", "stump", "rock", "barrel" };
        var picked = new List<(ushort Id, string Name, uint[] Pixels, int W, int H, bool[] Blocked)>();

        // REVIEW=random:<count>:<seed> samples items at random; REVIEW=0x00C8,0x0136 picks those.
        string choice = Environment.GetEnvironmentVariable("REVIEW");

        if (choice != null && choice.StartsWith("random:"))
        {
            string[] parts = choice.Split(':');
            var rng = new Random(int.Parse(parts[2]));
            picked.AddRange(items.OrderBy(_ => rng.Next()).Take(int.Parse(parts[1])));
        }
        else if (choice != null)
        {
            var ids = choice.Split(',').Select(t => Convert.ToUInt16(t.Trim(), 16)).ToList();
            picked.AddRange(ids.Select(id => items.FirstOrDefault(i => i.Id == id)).Where(i => i.Pixels != null));
        }
        else
        {
            foreach (string group in groups)
            {
                picked.AddRange(items.Where(i => i.Name.Contains(group) && !picked.Contains(i)).Take(8));
            }
        }

        for (int k = 0; k < picked.Count; k++)
        {
            Console.WriteLine($"review {k / 8},{k % 8}: 0x{picked[k].Id:X4} {picked[k].Name}");
        }

        const int S = 3, CELL = 100;
        int columns = 8, rows = (picked.Count + columns - 1) / columns;
        int width = columns * CELL * S / 2, height = rows * (CELL + 20) * S / 2;
        var sheet = new uint[width * height];
        Array.Fill(sheet, 0xFF283C28u);

        for (int k = 0; k < picked.Count; k++)
        {
            var (id, _, pixels, w, h, blocked) = picked[k];
            int ox = k % columns * CELL * S / 2, oy = k / columns * (CELL + 20) * S / 2;
            float scale = Math.Min(1f, Math.Min((CELL - 4) / (float)w, (CELL - 4) / (float)h)) * S / 2f;
            float cx = w / 2f, cy = h - 22f;

            uint Sample(float x, float y)
            {
                int xi = (int)x, yi = (int)y;
                return xi >= 0 && yi >= 0 && xi < w && yi < h ? pixels[yi * w + xi] : 0;
            }

            for (int y = 0; y < CELL * S / 2; y++)
            {
                for (int x = 0; x < CELL * S / 2; x++)
                {
                    // Art pixel under this sheet pixel, the art's bottom centred in the cell.
                    float ax = (x - CELL * S / 4f) / scale + cx;
                    float ay = (y - (CELL * S / 2f - 6)) / scale + h;
                    uint p = Sample(ax, ay);
                    uint c = (p >> 24) != 0 ? p : 0xFF283C28u;

                    // Ground cell under it: blocked red, free green, tinted over the art.
                    float gx = (ax - cx) / 22f, gy = (ay - cy) / 22f;
                    float fx = (gx + gy) / 2f, fy = (gy - gx) / 2f;

                    if (MathF.Abs(fx) < 0.5f && MathF.Abs(fy) < 0.5f)
                    {
                        int i = Math.Clamp((int)((fx + 0.5f) * N), 0, N - 1), j = Math.Clamp((int)((fy + 0.5f) * N), 0, N - 1);
                        uint tint = blocked[j * N + i] ? 0xFF2020E0u : 0xFF20C020u;
                        c = Blend(c, tint, 0.45f);
                    }

                    if (oy + y < height && ox + x < width)
                    {
                        sheet[(oy + y) * width + ox + x] = c;
                    }
                }
            }
        }

        WritePng(path, sheet, width, height);
        Console.WriteLine($"review sheet: {picked.Count} items -> {path}");
    }

    private static uint Blend(uint a, uint b, float t)
    {
        uint Ch(uint v, int s) => (v >> s) & 0xFF;
        uint Mix(int s) => (uint)(Ch(a, s) * (1 - t) + Ch(b, s) * t);
        return 0xFF000000u | (Mix(16) << 16) | (Mix(8) << 8) | Mix(0);
    }

    // Minimal RGBA PNG (pixels packed with R in the low byte).
    internal static void WritePng(string path, uint[] pixels, int w, int h)
    {
        var raw = new MemoryStream();

        for (int y = 0; y < h; y++)
        {
            raw.WriteByte(0);

            for (int x = 0; x < w; x++)
            {
                uint p = pixels[y * w + x];
                raw.WriteByte((byte)p);
                raw.WriteByte((byte)(p >> 8));
                raw.WriteByte((byte)(p >> 16));
                raw.WriteByte(255);
            }
        }

        var compressed = new MemoryStream();

        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, true))
        {
            raw.Position = 0;
            raw.CopyTo(z);
        }

        using var file = File.Create(path);
        file.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        void Chunk(string type, byte[] data)
        {
            var bytes = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
            file.Write(BigEndian((uint)data.Length));
            file.Write(bytes);
            file.Write(BigEndian(Crc(bytes)));
        }

        Chunk("IHDR", BigEndian((uint)w).Concat(BigEndian((uint)h)).Concat(new byte[] { 8, 6, 0, 0, 0 }).ToArray());
        Chunk("IDAT", compressed.ToArray());
        Chunk("IEND", Array.Empty<byte>());
    }

    private static byte[] BigEndian(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

    private static uint Crc(byte[] data)
    {
        uint c = 0xFFFFFFFF;

        foreach (byte b in data)
        {
            c ^= b;

            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }
        }

        return c ^ 0xFFFFFFFF;
    }
}
