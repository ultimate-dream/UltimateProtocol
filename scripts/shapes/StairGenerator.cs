using System;
using System.Collections.Generic;
using System.Linq;
using ClassicUO.Assets;
using Uohd.World;

// These refinements are deliberately separate from the retained silhouette-only
// records. A non-fallback ascent is a capability, not an inference from a name.
internal static class StairGenerator
{
    private const int U = ShapeGeometry.Unit;
    internal sealed record Plateau(int Begin, int End, int Height);
    internal sealed record Review(string Status, string Direction, Plateau[] Profile,
        double? EdgeError, double Coverage, double IoU, double SolidFill,
        double? InteriorContrast, string Evidence);
    internal sealed record Input(int Id, Shapes.Structure Structure, ShapeGeometry Previous,
        string Name, int TileHeight, TileFlag Flags, uint[] Pixels, int Width, int Height);
    internal sealed record Result(Input Input, ShapeGeometry Geometry, Review Review);

    internal static Result[] RefineAll(IEnumerable<Input> source)
    {
        var inputs = source.OrderBy(x => x.Id).ToArray();
        var first = inputs.Select(i => Front(i)).ToArray();
        var families = new Dictionary<string, Plateau[]>();
        foreach (var group in first.Where(r => r.Geometry.Detailed).GroupBy(r => Name(r.Input)))
        {
            // A rotated rear profile requires matching measured frontal examples
            // in both axes, not merely the same tiledata height or name.
            if (!group.Any(r => r.Geometry.Ascent == "north") || !group.Any(r => r.Geometry.Ascent == "west")) continue;
            string key = ProfileKey(group.First().Review.Profile);
            if (group.All(r => ProfileKey(r.Review.Profile) == key))
                families.Add(group.Key, group.First().Review.Profile);
        }
        return first.Select(r =>
        {
            if (r.Geometry.Detailed || r.Input.Width != 44 || r.Input.Height != 51
                || r.Input.TileHeight != 5 || (r.Input.Flags & TileFlag.StairBack) == 0
                || !families.TryGetValue(Name(r.Input), out var profile)) return r;
            string direction = (r.Input.Flags & TileFlag.StairRight) != 0 ? "south" : "east";
            var rotated = Build(r.Input.Structure, direction, profile);
            var review = Measure(r.Input, rotated, profile, null, "matched-material-frontal-profile-and-facing-flags");
            return Accept(review) ? new Result(r.Input, rotated, review) : r;
        }).ToArray();
    }

    private static string Name(Input i) => (i.Name ?? "").ToLowerInvariant();
    private static string ProfileKey(IEnumerable<Plateau> p) => string.Join(";", p.Select(v => $"{v.Begin},{v.End},{v.Height}"));
    private static Result Front(Input i)
    {
        var rejected = new Review("unreviewed", "none", Array.Empty<Plateau>(), null, 0, 0, 0, null, "no-reviewed-straight-profile");
        if (i.Width < 43 || i.Width > 44 || i.Height < 65 || i.Height > 140 || (i.TileHeight != 5 && i.TileHeight != 20)
            || !new[] { "stone stairs", "wooden stairs", "marble stairs", "sandstone stairs", "eodon stairs", "stairs" }.Contains(Name(i)))
            return new(i, Demote(i.Previous), rejected);
        var choices = new List<Result>();
        foreach (string direction in new[] { "north", "west" })
        {
            var samples = new List<int>();
            for (int run = 0; run < 22; run++)
            {
                int x = direction == "north" ? run : i.Width - 1 - run, y = 0;
                while (y < i.Height && i.Pixels[y * i.Width + x] >> 24 == 0) y++;
                if (y == i.Height) break;
                // At the exposed X=0 / Y=0 side, image X fixes run and image Y
                // fixes height. Pixel centres give quarter-Z plateaus exactly.
                samples.Add((int)Math.Round((i.Height - 44 + i.Width / 2.0 - run - .5 - y - .5) * U / 4));
            }
            if (samples.Count != 22) continue;
            var profile = new List<Plateau>();
            int start = 0;
            for (int run = 1; run <= 22; run++)
            {
                if (run < 22 && Math.Abs(samples[run] - samples[start]) <= U / 4) continue;
                var sorted = samples.Skip(start).Take(run - start).OrderBy(z => z).ToArray();
                int z = sorted[sorted.Length / 2];
                profile.Add(new(start, run, z)); start = run;
            }
            if (profile.Count < 2 || profile.Count > 8 || profile.Any(p => p.End - p.Begin < 3 || p.Height <= 0)) continue;
            if (profile.Select(p => p.End - p.Begin).Max() - profile.Select(p => p.End - p.Begin).Min() > 1) continue;
            if (Enumerable.Range(1, profile.Count - 1).Any(n => profile[n].Height - profile[n - 1].Height < U
                || profile[n].Height - profile[n - 1].Height > 2 * U)) continue;
            if (i.TileHeight == 5 && (profile.Count != 3 || profile[0].Height < U || profile[0].Height > 2 * U || Math.Abs(profile[^1].Height - 5 * U) > U / 4)) continue;
            double error = profile.Sum(p => samples.Skip(p.Begin).Take(p.End - p.Begin).Sum(z => Math.Abs(z - p.Height))) / 22.0 / U;
            if (error > .125) continue;
            var geometry = Build(i.Structure, direction, profile.ToArray());
            var review = Measure(i, geometry, profile.ToArray(), error, "exposed-contour-height-plateaus");
            if (Accept(review)) choices.Add(new(i, geometry, review));
        }
        if (choices.Count != 1)
            return new(i, Demote(i.Previous), rejected with { Status = choices.Count > 1 ? "ambiguous-ascent" : "unreviewed" });
        return choices[0];
    }

    private static bool Accept(Review r) => r.Coverage >= .93 && r.IoU >= .93 && r.SolidFill >= .98;

    private static Review Measure(Input i, ShapeGeometry g, Plateau[] profile, double? error, string evidence)
    {
        int opaque = 0, hits = 0, occupied = 0, fringe = 0;
        for (int y = 0; y < i.Height; y++) for (int x = 0; x < i.Width; x++)
        {
            bool art = i.Pixels[y * i.Width + x] >> 24 != 0;
            bool hit = g.TryArtSurface(i.Width, i.Height, x, y, out _);
            if (art) opaque++; if (hit) occupied++; if (art && hit) hits++;
            bool edge = hit;
            for (int yy = -1; art && !edge && yy <= 1; yy++) for (int xx = -1; xx <= 1; xx++)
                edge |= g.TryArtSurface(i.Width, i.Height, x + xx, y + yy, out _);
            if (art && edge) fringe++;
        }
        double coverage = (double)hits / opaque, fill = (double)hits / Math.Max(1, occupied);
        double iou = (double)hits / (opaque + occupied - hits);
        // Exact solid tangencies are intentionally absent from receiver queries.
        // Retain the physical footprint and require complete near-edge ownership.
        if ((double)fringe / opaque < .995) coverage = 0;
        double? contrast = null;
        if (g.Ascent is "north" or "west")
        {
            var middle = profile[1];
            double front = 22 - middle.Begin;
            double diagonal = i.Height - 44 - i.Width / 2.0 + 2 * front - 4.0 * middle.Height / U;
            double Mean(int low, int high)
            {
                double sum = 0; int count = 0;
                for (int offset = low; offset <= high; offset++) for (int along = 3; along <= 20; along++)
                {
                    int x = (int)Math.Round(i.Width / 2.0 + along - front), y = x + (int)Math.Round(diagonal + offset);
                    if (g.Ascent == "west") x = i.Width - 1 - x;
                    if (x < 0 || y < 0 || x >= i.Width || y >= i.Height) continue;
                    uint p = i.Pixels[y * i.Width + x]; if (p >> 24 == 0) continue;
                    sum += ((p & 255) + (p >> 8 & 255) + (p >> 16 & 255)) / 3.0; count++;
                }
                return count == 0 ? 0 : sum / count;
            }
            contrast = Mean(-4, -2) - Mean(1, 4);
        }
        return new("reviewed-solid-straight", g.Ascent, profile, error, coverage, iou, fill, contrast, evidence);
    }

    internal static ShapeGeometry Build(Shapes.Structure structure, string direction, Plateau[] profile)
    {
        var parts = new List<ShapePart>();
        foreach (var p in profile)
        {
            int a = p.Begin, b = p.End;
            if (direction is "north" or "west") { a = 22 - p.End; b = 22 - p.Begin; }
            bool alongY = direction is "north" or "south";
            int[][] footprint = alongY
                ? new[] { new[] { 0, a * U }, new[] { 22 * U, a * U }, new[] { 22 * U, b * U }, new[] { 0, b * U } }
                : new[] { new[] { a * U, 0 }, new[] { b * U, 0 }, new[] { b * U, 22 * U }, new[] { a * U, 22 * U } };
            var prism = new ShapePrism(footprint, new[] { 0, 0, 1, 0 }, new[] { 0, 0, 1, p.Height });
            int top = (p.Height + U - 1) / U;
            int[] bounds = alongY ? new[] { 0, a, 0, 22, b, top } : new[] { a, 0, 0, b, 22, top };
            parts.Add(new ShapePart(parts.Count + 1, 0, bounds, ShapeIntervalKind.Solid, true, false,
                "solid-stair-tread", prism: prism, opticalGroup: 1));
        }
        return new ShapeGeometry("stair-solid-contour-profile", "inferred", Shapes.StructureIdentity(structure), direction,
            new[] { new ShapeMaterial("solid-stair", true, true, new(0, 0, 0)) }, parts.ToArray());
    }

    private static ShapeGeometry Demote(ShapeGeometry previous) => new("stair-unreviewed-compatibility", "fallback",
        previous.Basis, "none", previous.Materials, previous.Parts);
}
