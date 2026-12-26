using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.Enclosures;
using Uohd.World;

internal static class Baker
{
    internal sealed class MapSource
    {
        private readonly UOFileManager _files;
        private readonly int _map;
        private readonly Dictionary<long, (MapBlock Land, StaticsBlock[] Statics)> _blocks = new();
        private readonly Dictionary<int, StructuralShape> _shapes = new();
        private readonly Dictionary<long,ColumnInput> _owners = new();
        public readonly int Width, Height;
        internal readonly DecorationDoors Decoration;
        public MapSource(UOFileManager files, int map, string servuo)
        { _files = files; _map = map; Width = files.Maps.MapBlocksSize[map, 0] * 8; Height = files.Maps.MapBlocksSize[map, 1] * 8; Decoration = new DecorationDoors(map, servuo); Decoration.Generate(this,map); }
        private (MapBlock Land, StaticsBlock[] Statics) Block(int bx, int by)
        {
            long key = (long)bx << 32 | (uint)by;
            if (_blocks.TryGetValue(key, out var cached)) { return cached; }
            ref var index = ref _files.Maps.GetIndex(_map, bx, by);
            if (!index.IsValid() || index.MapFile == null) { throw new InvalidDataException("Missing map block " + bx + "," + by); }
            index.MapFile.Seek((long)index.MapAddress, SeekOrigin.Begin); var land = index.MapFile.Read<MapBlock>();
            var statics = new StaticsBlock[index.StaticCount];
            if (statics.Length > 0)
            {
                index.StaticFile.Seek((long)index.StaticAddress, SeekOrigin.Begin);
                for (int i = 0; i < statics.Length; i++) { statics[i] = index.StaticFile.Read<StaticsBlock>(); }
            }
            if (_blocks.Count >= 256) { _blocks.Clear(); }
            return _blocks[key] = (land, statics);
        }
        private int Land(int x, int y)
        {
            x = Math.Clamp(x, 0, Width - 1); y = Math.Clamp(y, 0, Height - 1);
            var b = Block(x >> 3, y >> 3); return b.Land.Cells[(y & 7) * 8 + (x & 7)].Z;
        }
        internal IEnumerable<(int X,int Y,int Z,int ID)> AllStatics()
        {
            for (int bx=0;bx<Width/8;bx++) { for (int by=0;by<Height/8;by++) { foreach (var t in Block(bx,by).Statics) { yield return (bx*8+t.X,by*8+t.Y,t.Z,t.Color); } } }
        }
        internal bool DoorFits(int x,int y,int z)
        {
            if (x<0||y<0||x>=Width||y>=Height) { return false; }
            int nw=Land(x,y),ne=Land(x+1,y),sw=Land(x,y+1),se=Land(x+1,y+1);
            int average=Math.Abs(nw-se)>Math.Abs(ne-sw)?(int)Math.Floor((ne+sw)/2.0):(int)Math.Floor((nw+se)/2.0);
            var land=Block(x>>3,y>>3).Land.Cells[(y&7)*8+(x&7)];
            bool landPassable=(_files.TileData.LandData[land.TileID].Flags&TileFlag.Impassable)==0;
            if (!landPassable&&average>z&&z+16>Math.Min(Math.Min(nw,ne),Math.Min(sw,se))) { return false; }
            bool surface=landPassable&&z==average&&land.TileID!=2&&land.TileID!=0x1DB&&!(land.TileID>=0x1AE&&land.TileID<=0x1B5);
            foreach (var t in Block(x>>3,y>>3).Statics)
            {
                if (t.X!=(x&7)||t.Y!=(y&7)||t.Color>=_files.TileData.StaticData.Length) { continue; }
                var data=_files.TileData.StaticData[t.Color]; bool top=(data.Flags&TileFlag.Surface)!=0,solid=(data.Flags&TileFlag.Impassable)!=0;
                int height=(data.Flags&TileFlag.Bridge)!=0?data.Height/2:data.Height;
                if ((top||solid)&&t.Z+height>z&&z+16>t.Z) { return false; }
                if (top&&!solid&&z==t.Z+height) { surface=true; }
            }
            return surface;
        }
        public ColumnInput Read(int x, int y)
        { return ColumnBuilder.Gather(x,y,ReadOwned); }
        private ColumnInput ReadOwned(int x,int y)
        {
            if(x<0||y<0||x>=Width||y>=Height) { return null; }
            long key=(long)x<<32|(uint)y;
            if(_owners.TryGetValue(key,out var cached)) { return cached; }
            var input = new ColumnInput { X = x, Y = y, Land = new LandSurface { NorthWest = Land(x, y), NorthEast = Land(x + 1, y), SouthEast = Land(x + 1, y + 1), SouthWest = Land(x, y + 1) } };
            var statics = Block(x >> 3, y >> 3).Statics; int land = Land(x, y); bool capped = false;
            foreach (var t in statics) { if (t.X == (x & 7) && t.Y == (y & 7) && RockShelter.RaisedCap(t.Color, t.Z - land)) { capped = true; break; } }
            foreach (var t in statics)
            {
                if (t.X != (x & 7) || t.Y != (y & 7) || t.Color == 0 || t.Color == 0xFFFF || t.Color >= _files.TileData.StaticData.Length) { continue; }
                if (!_shapes.TryGetValue(t.Color, out var shape)) { _shapes[t.Color] = shape = ShapeAdapter.Get(t.Color); }
                // A rock shelter's raised cap rocks and ring boulders, as the client reads them.
                if (shape == null && capped) { shape = RockShelter.Shape(t.Color, t.Z - land, _files.TileData.StaticData[t.Color].Height); }
                if (shape == null || shape.Class == PieceClass.None || shape.Class == PieceClass.Light) { continue; }
                input.Pieces.Add(new StructuralPiece { Graphic = t.Color, X = x, Y = y, Z = t.Z, Shape = shape, Roof = shape.Class == PieceClass.Roof });
            }
            Decoration.Append(input);
            if(_owners.Count>=8192) { _owners.Clear(); }
            return _owners[key]=input;
        }
        public IEnumerable<(int X, int Y)> CappedTiles()
        {
            var found = new HashSet<(int, int)>();
            for (int bx = 0; bx < Width / 8; bx++)
            {
                for (int by = 0; by < Height / 8; by++)
                {
                    foreach (var t in Block(bx, by).Statics)
                    {
                        int x = bx * 8 + t.X, y = by * 8 + t.Y;
                        if (RockShelter.RaisedCap(t.Color, t.Z - Land(x, y))) { found.Add((x, y)); continue; }
                        var shape = Shapes.GetStructure(t.Color);
                        if (shape == null || shape.Class == "light" || shape.Class == "none") { continue; }
                        int floor = Math.Min(Math.Min(Land(x,y), Land(x+1,y)), Math.Min(Land(x,y+1), Land(x+1,y+1)));
                        if (t.Z - floor >= EnclosureConstants.CapClearance || shape.Apertures.Any(a=>a.Lintel-a.Sill>=EnclosureConstants.CapClearance && t.Z+a.Lintel-floor>=EnclosureConstants.CapClearance)) { found.Add((x,y)); }
                    }
                }
            }
            return found;
        }

    }

    public static void Main(string[] args)
    {
        int map = 0; int[] bounds = null; var timer = System.Diagnostics.Stopwatch.StartNew();
        if (args.Length < 4) { throw new ArgumentException("Expected ASSETS SHAPES SERVUO OUTPUT [--map N] [--bounds X Y WIDTH HEIGHT]"); }
        string assets = Path.GetFullPath(args[0]), shapes = Path.GetFullPath(args[1]), servuo = Path.GetFullPath(args[2]);
        for (int i = 4; i < args.Length; i++)
        {
            if (args[i] == "--map") { map = int.Parse(args[++i]); }
            else if (args[i] == "--bounds") { bounds = new[] { int.Parse(args[++i]), int.Parse(args[++i]), int.Parse(args[++i]), int.Parse(args[++i]) }; }
            else { throw new ArgumentException("Unknown bake option " + args[i]); }
        }
        string root = Path.GetFullPath(args[3]);
        if (Directory.Exists(Path.Combine(root, map.ToString()))) { throw new IOException("Use a fresh output directory: " + root); }
        Shapes.Load(Path.Combine(shapes, "shapes.jsonl"));
        var files = new UOFileManager((ClientVersion)((7 << 24) | (117 << 8) | 33), assets);
        files.TileData.Load(); files.Maps.Load();
        if (map < 0 || map >= files.Maps.BlockData.Length) { throw new ArgumentException("Invalid map."); }
        files.Maps.LoadMap(map);
        if (map < 0 || map >= files.Maps.BlockData.Length || files.Maps.BlockData[map] == null) { throw new ArgumentException("Map is unavailable."); }
        var source = new MapSource(files, map, servuo);
        var selected = new HashSet<(int X, int Y)>(source.CappedTiles());
        if (bounds != null)
        {
            if (bounds[0] < 0 || bounds[1] < 0 || bounds[2] <= 0 || bounds[3] <= 0 || bounds[0]+bounds[2] > source.Width || bounds[1]+bounds[3] > source.Height) { throw new ArgumentException("Invalid map bounds."); }
            selected.RemoveWhere(k => k.X < bounds[0] || k.Y < bounds[1] || k.X >= bounds[0]+bounds[2] || k.Y >= bounds[1]+bounds[3]);
        }
        Directory.CreateDirectory(Path.Combine(root, map.ToString()));
        var pending = new HashSet<(int X, int Y)>(selected); int components = 0, chunks = 0;
        var manifest = new List<object>();
        var indexes = new Dictionary<(int X,int Y), HashSet<(int X,int Y)>>();
        var groups = new List<ChunkKey[]>();
        var tables = new Dictionary<ChunkKey,byte[]>();
        long totalBytes = 0, totalBoxes = 0, totalRooms = 0, totalColumns = 0;
        Console.WriteLine("Candidate capped tiles: " + pending.Count + ", scan seconds: " + timer.Elapsed.TotalSeconds.ToString("F2"));
        var seeds = new Queue<(int X,int Y)>(pending.OrderBy(k=>k.X).ThenBy(k=>k.Y));
        // A component is closed over room air: it grows into every margin tile holding labeled room air,
        // absorbing earlier components it reaches, until no room reaches its margin. Each room then lies
        // wholly inside exactly one table, instead of truncated (boundary) copies in several neighbours,
        // which diagonal walls and corner-touching buildings used to produce.
        var baked = new List<Component>(); var owner = new Dictionary<(int X,int Y), Component>(); int merges = 0, growths = 0;
        while (pending.Count > 0)
        {
            var first = seeds.Dequeue(); if (!pending.Remove(first)) { continue; }
            var compTimer = System.Diagnostics.Stopwatch.StartNew(); var comp = new Component(); Absorb(comp.Tiles, first, pending);
            var cache = new Dictionary<(int X,int Y), EnclosureColumn>();
            int lastRound = 0;
            for (int round = 0; ; round++)
            {
                lastRound = round;
                int previousTiles=comp.Tiles.Count;
                var calculation = new HashSet<(int X,int Y)>(comp.Tiles);
                foreach (var k in comp.Tiles)
                { int reach=Shapes.GeometryTileReach;for (int dy = -reach; dy <= reach; dy++) { for (int dx = -reach; dx <= reach; dx++) { int x = k.X+dx,y=k.Y+dy; if (x>=0&&y>=0&&x<source.Width&&y<source.Height) { calculation.Add((x,y)); } } } }
                var columns = calculation.OrderBy(k=>k.X).ThenBy(k=>k.Y).Select(k=>cache.TryGetValue(k,out var c) ? c : cache[k] = ColumnBuilder.Build(source.Read(k.X,k.Y))).ToArray();
                var roundTimer = System.Diagnostics.Stopwatch.StartNew();
                VolumeBuilder.Calculate(map, columns, Array.Empty<EdgeBarrier>());
                if (Environment.GetEnvironmentVariable("UOHD_BAKE_TRACE") != null && roundTimer.Elapsed.TotalSeconds > 2) { Console.WriteLine($"  round {round} at {first.X},{first.Y}: {columns.Length} columns, {roundTimer.Elapsed.TotalSeconds:F1}s"); }
                var grow = columns.Where(c=>!comp.Tiles.Contains((c.X,c.Y)) && c.Regions.Any(r=>r.Air.Any(a=>a.VolumeId != 0))).Select(c=>(c.X,c.Y)).ToList();
                if (grow.Count == 0) { comp.Columns = columns; break; }
                growths++;
                foreach (var t in grow)
                {
                    if (owner.TryGetValue(t, out var other)&&other.Alive)
                    { if (other.Alive) { other.Alive = false; merges++; comp.Tiles.UnionWith(other.Tiles); } }
                    else if (comp.Tiles.Add(t)) { pending.Remove(t); Absorb(comp.Tiles, t, pending); }
                }
                // A long room (a cave tunnel, a sewer) would otherwise grow one margin ring per
                // round, recalculating the whole component each time: after a few rounds, reach ahead.
                int ahead = round < 2 ? 0 : Math.Min(48, 4 * round);
                if (ahead > 0)
                {
                    foreach (var t in grow)
                    {
                        for (int dy = -ahead; dy <= ahead; dy++) { for (int dx = -ahead; dx <= ahead; dx++)
                        {
                            var n = (X: t.X + dx, Y: t.Y + dy);
                            if (n.X < 0 || n.Y < 0 || n.X >= source.Width || n.Y >= source.Height) { continue; }
                            if (owner.TryGetValue(n, out var held) && held.Alive && held != comp) { continue; }
                            if (comp.Tiles.Add(n) && pending.Remove(n)) { Absorb(comp.Tiles, n, pending); }
                        } }
                    }
                }
                if(comp.Tiles.Count<=previousTiles) { throw new InvalidOperationException("Component growth made no progress at "+first); }
            }
            foreach (var k in comp.Tiles) { owner[k] = comp; }
            comp.Anchor = comp.Tiles.OrderBy(k=>k.X).ThenBy(k=>k.Y).First();
            comp.Table = RoomTopology.Build(map, comp.Anchor.X, comp.Anchor.Y, 0, false, comp.Columns);
            comp.Keys = comp.Columns.Select(c=>(X:c.X/16,Y:c.Y/16)).ToHashSet(); comp.ColumnCount = comp.Columns.Length; comp.Columns = null;
            baked.Add(comp);
            if (baked.Count % 100 == 0 || comp.ColumnCount > 10000) { Console.WriteLine("Calculated " + baked.Count + " components; current columns " + comp.ColumnCount); }
            if (Environment.GetEnvironmentVariable("UOHD_BAKE_TRACE") != null && compTimer.Elapsed.TotalSeconds > 5) { Console.WriteLine($"slow component at {comp.Anchor.X},{comp.Anchor.Y}: {comp.ColumnCount} columns, {lastRound + 1} rounds, {compTimer.Elapsed.TotalSeconds:F1}s"); }
        }
        var claimed = new Dictionary<(int X,int Y,int Floor,int Cap),(int X,int Y)>();
        foreach (var comp in baked)
        {
            if (!comp.Alive || comp.Table.Rooms.Length == 0) { continue; }
            var table = comp.Table; var anchor = comp.Anchor;
            Validate(table, claimed);
            byte[] bytes = EnclosureCodec.Encode(table); EnclosureCodec.Decode(bytes);
            tables.Add(new ChunkKey(map,anchor.X,anchor.Y),bytes);
            foreach (var k in comp.Keys)
            {
                if (!indexes.TryGetValue(k,out var ids)) { indexes[k] = ids = new(); } ids.Add(anchor);
            }
            groups.Add(comp.Keys.OrderBy(k=>k.X).ThenBy(k=>k.Y).Select(k=>new ChunkKey(map,k.X,k.Y)).ToArray());
            long boxes = table.Rooms.Sum(r=>(long)r.Boxes.Length);
            manifest.Add(new { x = anchor.X, y = anchor.Y, sha256 = Convert.ToHexString(SHA256.HashData(bytes)), bytes = bytes.Length, rooms = table.Rooms.Length, boxes });
            components++; totalBytes += bytes.Length; totalBoxes += boxes; totalRooms += table.Rooms.Length; totalColumns += comp.ColumnCount;
        }
        Console.WriteLine("Tables " + components + ", growth rounds " + growths + ", merged components " + merges + ", boundary rooms " + baked.Where(c=>c.Alive).Sum(c=>c.Table.Rooms.Count(r=>r.Boundary)));
        chunks = indexes.Count;
        var shapeHash = SHA256.HashData(File.ReadAllBytes(Path.Combine(shapes, "shapes.jsonl")).Concat(File.ReadAllBytes(Path.Combine(shapes, "shapes.overrides.jsonl"))).ToArray());
        File.WriteAllText(Path.Combine(root, map.ToString(), "manifest.json"), JsonSerializer.Serialize(new { version = 3, map, width = source.Width, height = source.Height, bounds, sparse = bounds == null, shapeSha256 = Convert.ToHexString(shapeHash), tables = manifest, totalBytes, totalBoxes, totalRooms, totalColumns, seconds = timer.Elapsed.TotalSeconds, peakWorkingSet = System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64 }, new JsonSerializerOptions { WriteIndented = true }));
        // Exact archive identity includes all chunk hashes and the shape contract; transports negotiate it.
        var inputFiles = new SortedSet<string>(StringComparer.Ordinal) { files.Maps.GetIndex(map,0,0).MapFile.FilePath, files.Maps.GetIndex(map,0,0).StaticFile.FilePath, files.GetUOFilePath(File.Exists(files.GetUOFilePath("staidx"+map+".mul"))?"staidx"+map+".mul":"staidx0.mul"), files.GetUOFilePath("tiledata.mul") };
        foreach (var f in Directory.EnumerateFiles(assets, "*dif*" + map + ".mul")) { inputFiles.Add(f); }
        var inputs = inputFiles.Where(File.Exists).Select(path => new { file = Path.GetFileName(path), sha256 = HashFile(path) }).ToArray();
        var contract = new List<string> { GeometryContract.Version + " " + GeometryBuild.SourceHash };
        contract.AddRange(inputs.Select(i=>"asset "+i.file+" "+i.sha256));
        foreach (string name in new[] { "shapes.jsonl","shapes.overrides.jsonl" }) { contract.Add("shape "+name+" "+HashFile(Path.Combine(shapes,name))); }
        File.WriteAllLines(Path.Combine(root,map.ToString(),"geometry.contract"),contract);
        File.WriteAllText(Path.Combine(root,map.ToString(),"inputs.json"), JsonSerializer.Serialize(new { version=2, inputs, codeSha256=GeometryBuild.SourceHash, geometryVersion=GeometryContract.Version, decoration=source.Decoration.Inputs.Select(path=>new { path="../ServUO/"+Path.GetRelativePath(servuo,path).Replace(Path.DirectorySeparatorChar, '/'),sha256=HashFile(path) }).ToArray(), closedDoors=source.Decoration.Doors.Count }));
        var identity = JsonSerializer.SerializeToUtf8Bytes(new { version=2,map,width=source.Width,height=source.Height,bounds,shapeSha256=Convert.ToHexString(shapeHash),tables=manifest });
        var fingerprint = SHA256.HashData(identity.Concat(File.ReadAllBytes(Path.Combine(root,map.ToString(),"inputs.json"))).ToArray());
        File.WriteAllText(Path.Combine(root, map.ToString(), "content.id"), Convert.ToHexString(fingerprint.AsSpan(0, 8)));
        string directory=Path.Combine(root,map.ToString());
        ulong content=ulong.Parse(Convert.ToHexString(fingerprint.AsSpan(0,8)),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        MapArchive.Write(directory,map,content,string.Join("\n",contract)+"\n",tables,indexes.ToDictionary(p=>new ChunkKey(map,p.Key.X,p.Key.Y),p=>p.Value.OrderBy(k=>k.X).ThenBy(k=>k.Y).Select(k=>new ChunkKey(map,k.X,k.Y)).ToArray()));
        RebuildIndex.Write(directory,map,source.Decoration.Doors,groups);
        var packed=new MapArchive(directory);
        foreach (var key in tables.Keys) { packed.Read(key); }
        if (!GeometryContract.Verify(directory, assets, shapes, out string reason)) { throw new InvalidDataException(reason); }

        Console.WriteLine("Enclosures map " + map + ": " + chunks + " index chunks, " + totalBytes + " topology bytes -> " + root);
    }
    private sealed class Component
    {
        public readonly HashSet<(int X,int Y)> Tiles = new();
        public bool Alive = true;
        public EnclosureColumn[] Columns;
        public int ColumnCount;
        public (int X,int Y) Anchor;
        public RoomTable Table;
        public HashSet<(int X,int Y)> Keys;
    }
    // A lookup must find at most one room per point and table, and one table per room cell.
    private static void Validate(RoomTable table, Dictionary<(int X,int Y,int Floor,int Cap),(int X,int Y)> claimed)
    {
        var cells = new Dictionary<(int X,int Y,int Floor,int Cap), List<(RoomRecord Room, RoomBox Box)>>();
        foreach (var room in table.Rooms)
        {
            foreach (var box in room.Boxes)
            {
                for (int ty = box.Y0 / 22; ty <= (box.Y1 - 1) / 22; ty++)
                {
                    for (int tx = box.X0 / 22; tx <= (box.X1 - 1) / 22; tx++)
                    {
                        var key = (tx, ty, box.Floor, box.Cap);
                        if (!cells.TryGetValue(key, out var list)) { cells[key] = list = new(); }
                        foreach (var (other, otherBox) in list)
                        {
                            if ((other.Volume != room.Volume || other.Wing != room.Wing) && box.X0 < otherBox.X1 && otherBox.X0 < box.X1 && box.Y0 < otherBox.Y1 && otherBox.Y0 < box.Y1)
                            { throw new InvalidOperationException($"Ambiguous room boxes in table {table.X},{table.Y} at {tx},{ty} z{box.Floor}-{box.Cap}"); }
                        }
                        list.Add((room, box));
                        if (claimed.TryGetValue(key, out var owner) && owner != (table.X, table.Y))
                        { throw new InvalidOperationException($"Room cell {tx},{ty} z{box.Floor}-{box.Cap} is in tables {owner} and {table.X},{table.Y}"); }
                        claimed[key] = (table.X, table.Y);
                    }
                }
            }
        }
    }
    // Adds start and every pending candidate 4-connected to it.
    private static void Absorb(HashSet<(int X,int Y)> tiles, (int X,int Y) start, HashSet<(int X,int Y)> pending)
    {
        var queue = new Queue<(int X,int Y)>(); tiles.Add(start); queue.Enqueue(start);
        while (queue.Count > 0) { var k = queue.Dequeue(); foreach (var n in Neighbors(k)) { if (pending.Remove(n)) { tiles.Add(n); queue.Enqueue(n); } } }
    }
    private static string HashFile(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
    private static IEnumerable<(int X, int Y)> Neighbors((int X, int Y) k)
    { yield return (k.X - 1, k.Y); yield return (k.X + 1, k.Y); yield return (k.X, k.Y - 1); yield return (k.X, k.Y + 1); }
}
