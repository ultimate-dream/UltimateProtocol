using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ClassicUO.Assets;
using Uohd.Enclosures;

// Adds independent structural metadata; existing collide/light/sort rows remain byte-for-byte the same.
internal static class StructureGenerator
{
    // The room contract treats the three cloth tent panels as roof surfaces
    // and the vertical chimney as a wall. Their stock Roof bits disagree.
    internal static bool IsRoof(int id, StaticTiles tile) => id switch
    {
        >= 0x0648 and <= 0x064A when tile.Name == "tent roof" => true,
        0x08D5 when tile.Name == "chimney" => false,
        _ => (tile.Flags & TileFlag.Roof) != 0
    };

    private static (int Start,int End,int Sill,int Lintel)[] InnerGlazing(uint[] pixels,int width,int height,bool alongX,int depth,int top)
    {
        if (width==0 || height==0 || pixels.Length!=width*height) { return Array.Empty<(int,int,int,int)>(); }
        var seen=new bool[pixels.Length]; var queue=new Queue<int>();
        int start=22,end=0; double sill=top,lintel=0;
        for (int i=0;i<pixels.Length;i++)
        {
            if (seen[i] || pixels[i]>>24!=0) { continue; }
            var hole=new List<int>(); bool exterior=false; seen[i]=true; queue.Enqueue(i);
            while (queue.Count>0)
            {
                int k=queue.Dequeue(),x=k%width,y=k/width; hole.Add(k);
                exterior|=x==0||y==0||x==width-1||y==height-1;
                foreach (int next in new[] { x>0?k-1:-1,x+1<width?k+1:-1,y>0?k-width:-1,y+1<height?k+width:-1 })
                { if (next>=0&&!seen[next]&&pixels[next]>>24==0) { seen[next]=true; queue.Enqueue(next); } }
            }
            if (exterior || hole.Count<4) { continue; }
            foreach (int k in hole)
            {
                int px=k%width,py=k/width;
                int along=alongX?px-width/2+depth:width/2+depth-px;
                double z=(height-22+along+depth-21-py)/4.0;
                if (along<2||along>=20||z<1||z>=top-1) { continue; }
                start=Math.Min(start,along); end=Math.Max(end,along+1); sill=Math.Min(sill,z); lintel=Math.Max(lintel,z);
            }
        }
        return end-start>=3&&lintel>sill ? new[] { (start,end,(int)Math.Floor(sill),(int)Math.Ceiling(lintel)) } : Array.Empty<(int,int,int,int)>();
    }
    public static IEnumerable<string> Generate(UOFileManager files, Func<uint[], int, int, bool, bool[]> footprint, Func<uint[], int, int, int, bool[], float> opacity)
    {
        var data = files.TileData.StaticData;
        for (int id = 0; id < data.Length; id++)
        {
            var t = data[id]; var f = t.Flags;
            bool roof = IsRoof(id, t), wall = (f & (TileFlag.Wall | TileFlag.Window | TileFlag.Door)) != 0;
            bool surface = (f & (TileFlag.Surface | TileFlag.Bridge)) != 0;
            bool light = (f & TileFlag.LightSource) != 0;
            if (!roof && !wall && !surface && !light) { continue; }
            string name = (t.Name ?? "").ToLowerInvariant();
            bool window = (f & TileFlag.Window) != 0 && (f & TileFlag.Door) == 0;
            bool arch = name.Split(' ').Any(word => word == "arch" || word == "archway");
            bool lattice = new[] { "fence", "railing", "gate", "grate", "portcullis", "bars" }.Any(name.Contains);
            int top = (f & TileFlag.Bridge) != 0 ? t.Height / 2 : t.Height;
            var art = files.Arts.GetArt((uint)(id + ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            uint[] pixels = art.Pixels.ToArray();
            bool suspended = false;
            // Some arch centres are named "wall" and retain the height of a complete wall in
            // tiledata. Their art is only an overhead lintel, with a long transparent skirt below.
            // Preserve that opening in the shared geometry rather than extruding stones to ground.
            if (wall && !window && !arch && (f & TileFlag.Impassable) == 0 && top >= 10 && pixels.Length > 0)
            {
                int last = Array.FindLastIndex(pixels, p => p >> 24 != 0);
                suspended = last >= 0 && art.Height - 1 - last / art.Width >= top * 2;
                arch |= suspended;
            }
            if (window && top == 0) { top = Math.Max(1,(art.Height-22)/4); }
            uint[] basePixels = pixels;
            if (suspended)
            {
                // Read the overhead piece's top as a footprint at ground, rather than taking its
                // transparent skirt as an unreadable base (which defaults to a whole tile).
                basePixels = new uint[pixels.Length];
                int shift = Math.Min(top * 4, art.Height - 1) * art.Width;
                Array.Copy(pixels, 0, basePixels, shift, pixels.Length - shift);
            }
            bool[] cells = wall && pixels.Length > 0 ? footprint(basePixels, art.Width, art.Height, true) : Enumerable.Repeat(true, 484).ToArray();
            if (!cells.Any(b => b)) { cells = Enumerable.Repeat(true, 484).ToArray(); }
            int minX = 22, maxX = 0, minY = 22, maxY = 0;
            for (int y = 0; y < 22; y++) { for (int x = 0; x < 22; x++) { if (cells[y * 22 + x]) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); } } }
            bool alongX = maxX - minX >= maxY - minY;
            string facing = wall ? (alongX ? "south" : "east") : "none";
            var holes = new List<object>();
            int total = 0, opaque = 0;
            var spans = new List<(int Start, int End, int Sill, int Lintel)>();
            if (wall && top > 0 && pixels.Length > 0)
            {
                // Sample a vertical slice above the footprint centre line, in art's 4px/Z projection.
                var empty = new bool[22, top];
                for (int a = 0; a < 22; a++)
                {
                    int x = alongX ? a : maxX, y = alongX ? maxY : a;
                    if (!cells[y * 22 + x] && !arch && !window) { continue; }
                    int px = art.Width / 2 + x - y, ground = art.Height - 22 + x + y - 21;
                    for (int z = 0; z < top; z++)
                    {
                        int hits = 0;
                        for (int dz = 0; dz < 4; dz++)
                        { int py = ground - z * 4 - dz; if (px >= 0 && px < art.Width && py >= 0 && py < art.Height && (pixels[py * art.Width + px] >> 24) != 0) { hits++; } }
                        total++; if (hits != 0) { opaque++; } empty[a, z] = hits == 0;
                    }
                }
                // Interior holes, including a ground-reaching arch, require a lintel above them.
                for (int a = 0; a < 22; a++)
                {
                    int z = 0;
                    while (z < top)
                    {
                        if (!empty[a, z]) { z++; continue; }
                        int sill = z; while (z < top && empty[a, z]) { z++; }
                        if ((z < top || arch && sill == 0) && z - sill >= 1)
                        {
                            int end = a + 1;
                            while (end < 22 && Enumerable.Range(sill, z - sill).All(h => empty[end, h]) && (z == top || !empty[end, z])) { end++; }
                            if (end - a >= 3 && !spans.Any(s => s.Start <= a && s.End >= end && s.Sill == sill && s.Lintel == z))
                            { spans.Add((a, end, sill, z)); }
                        }
                    }
                }
            }
            // Reject tiny repeating lattice gaps as apertures; their aggregate opacity classifies them.
            var apertureSpans = spans.Where(s => s.End - s.Start >= (arch ? 1 : 6)).OrderByDescending(s => (s.End - s.Start) * (s.Lintel - s.Sill)).Take(8).ToArray();
            if (suspended)
                apertureSpans = apertureSpans.Select(a => (a.Start, a.End, a.Sill, Lintel: Math.Min(a.Lintel, top - 1))).ToArray();
            bool seeThrough = lattice && pixels.Length > 0 && opacity(pixels, art.Width, art.Height, top, cells) < EnclosureConstants.SeeThroughOpacity;
            string kind = roof ? "roof" : (f & TileFlag.Door) != 0 ? "door" : wall ? window || arch ? "opening" : top < EnclosureConstants.LowWallHeight ? "lowWall" : seeThrough ? "seeThrough" : "wall" : top > 1 ? "block" : "floor";
            // Window art can carry LightSource for its glow; that does not turn the wall into a fire.
            if (light && !roof && (f & TileFlag.Window) == 0)
            {
                int firePixels = 0, fireX = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    uint p = pixels[i]; int red = (int)(p & 255), green = (int)(p >> 8 & 255), blue = (int)(p >> 16 & 255);
                    if (p >> 24 != 0 && red > 170 && green > 50 && red > green * 1.2 && green > blue * 1.3)
                    { firePixels++; fireX += i % art.Width; }
                }
                bool broadBase = pixels.Length > 0 && footprint(pixels, art.Width, art.Height, false).Count(b => b) >= 484 * 0.6;
                bool builtIn = (f & TileFlag.Impassable) != 0 && top >= 10 && firePixels >= 3 && (wall || broadBase);
                kind = builtIn ? "fire" : "light";
                facing = builtIn || wall ? (firePixels > 0 && fireX / firePixels >= art.Width / 2 ? "east" : "south") : "none";

                // A light hung on a wall (a wall torch, a sconce) stands out from the wall toward the camera:
                // from a wall on its tile's north edge it leans down-left on screen, its flame left of the
                // art's middle, and shines south; from a west-edge wall, right of the middle, shining east.
                if (!builtIn && !wall && firePixels > 0 && Array.Exists((t.Name ?? "").ToLowerInvariant().Split(' '), w => w == "wall"))
                {
                    facing = fireX / firePixels < art.Width / 2 ? "south" : "east";
                }
            }
            // Mullions split transparent glazing into panes narrower than a vertical-slice
            // threshold. Measure the bounded image holes together before using a fallback.
            if (window && apertureSpans.Length==0)
            { apertureSpans=InnerGlazing(pixels,art.Width,art.Height,alongX,alongX?maxY:maxX,top); }
            // Opaque glass is still an opening. A flag-based aperture is explicit conservative
            // metadata only when no bounded glazed area can be measured.
            if (window && apertureSpans.Length == 0 && top > 0)
            { apertureSpans = new[] { (Start: 8, End: 14, Sill: top/2, Lintel: Math.Max(top/2+1, top*4/5)) }; }
            if (arch && apertureSpans.Length == 0 && top > 0)
            {
                // The partner pier can have its opening outside its occupied base. Keep that
                // span rather than converting the entire arch family into an opaque wall.
                int start = 0;
                while (start < 22 && Enumerable.Range(0,22).Any(d => cells[(alongX ? d : start)*22 + (alongX ? start : d)])) { start++; }
                if (start < 22) { apertureSpans = new[] { (Start: start, End: start+1, Sill: 0, Lintel: top) }; }
            }
            if (kind == "opening")
            { foreach (var a in apertureSpans) { holes.Add(new { start = a.Start, end = a.End, sill = a.Sill, lintel = a.Lintel, passable = !window && (f & TileFlag.Impassable) == 0 }); } }
            if (kind == "fire")
            {
                // The emitting firebox, not the chimney's tiledata height. Its coloured pixels
                // locate the mouth on the visible face in the same projection as the apertures.
                int start = 22, end = 0, sill = top, lintel = 0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    uint p = pixels[i]; int red = (int)(p & 255), green = (int)(p >> 8 & 255), blue = (int)(p >> 16 & 255);
                    if (p >> 24 == 0 || red <= 140 || green <= 15 || red <= green * 1.5
                        || green <= blue * 2.5 || red <= blue + 120) continue;
                    int along = facing == "south" ? i % art.Width - art.Width / 2 + 21 : art.Width / 2 + 21 - i % art.Width;
                    double z = (art.Height - 22 + along - i / art.Width) / 4.0;
                    if (along < 0 || along >= 22 || z < -2 || z > top) continue;
                    start = Math.Min(start, along); end = Math.Max(end, along + 1);
                    sill = Math.Min(sill, Math.Max(0, (int)Math.Floor(z) - 1));
                    lintel = Math.Max(lintel, Math.Min(top, (int)Math.Ceiling(z) + 1));
                }
                if (end > start && lintel > sill)
                    holes.Add(new { start = Math.Max(0, start - 2), end = Math.Min(22, end + 2), sill, lintel, passable = false });
            }
            // Art trims a few pixels off door jamb ends. Those are seams between pieces,
            // not architectural openings; extend the structural strip through the join.
            // Apertures remain explicit, and arch partner holes must keep their exact base.
            if (wall && !arch && top >= EnclosureConstants.LowWallHeight)
            {
                for (int along=0;along<22;along++)
                {
                    if (along>=3&&along<19) { continue; }
                    int sample=along<3?3:18;
                    for (int depth=0;depth<22;depth++)
                    { int target=alongX?depth*22+along:along*22+depth, origin=alongX?depth*22+sample:sample*22+depth; cells[target]|=cells[origin]; }
                }
            }
            string[] rows = Enumerable.Range(0, 22).Select(y => Enumerable.Range(0, 22).Aggregate(0u, (mask, x) => mask | (cells[y * 22 + x] ? 1u << x : 0)).ToString("X6")).ToArray();
            yield return JsonSerializer.Serialize(new { id = "0x" + id.ToString("X4"), structure = new { @class = kind, top, artTop = Math.Max(top, (art.Height - 22) / 4), facing, cells = rows, apertures = holes } });
        }
    }
}
