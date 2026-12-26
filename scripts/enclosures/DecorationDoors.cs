using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Uohd.Enclosures;

// Same folders and Facing constructors as ServUO's Decorate command. No addon/furniture data.
internal sealed class DecorationDoors
{
    internal readonly List<string> Inputs = new();
    internal readonly List<DoorBaseline> Doors = new();
    private readonly Dictionary<(int,int),List<DoorBaseline>> _tiles = new();
    private readonly string _root;
    public DecorationDoors(int map, string root)
    {
        _root = root;
        string[] names = { "Felucca", "Trammel", "Ilshenar", "Malas", "Tokuno", "Stygian Abyss" };
        if (map < 0 || map >= names.Length) { return; }
        var bases = new Dictionary<string,int>();
        foreach (string file in new[] { "Doors.cs", "SecretDoors.cs" })
        {
            string path = Path.Combine(_root, "Scripts/Items/Functional", file); Inputs.Add(path);
            foreach (Match m in Regex.Matches(File.ReadAllText(path), @"public (\w+)\(DoorFacing facing\)\s*: base\(0x([0-9a-fA-F]+) \+ \(2 \* \(int\)facing\)"))
            { bases.Add(m.Groups[1].Value, Convert.ToInt32(m.Groups[2].Value,16)); }
        }
        string[] facings = { "WestCW", "EastCCW", "WestCCW", "EastCW", "SouthCW", "NorthCCW", "SouthCCW", "NorthCW" };
        var folders = new List<string>(); if (map <= 1) { folders.Add("Britannia"); } folders.Add(names[map]);
        var unique = new HashSet<string>();
        foreach (string folder in folders)
        {
            string directory = Path.Combine(_root, "Data/Decoration",folder);
            if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
            foreach (string path in Directory.GetFiles(directory,"*.cfg").OrderBy(p=>p,StringComparer.Ordinal))
            {
                Inputs.Add(path); int graphic = -1;
                foreach (string raw in File.ReadLines(path))
                {
                    string line = raw.Trim();
                    var header = Regex.Match(line,@"^(\w+)\s+0x([0-9a-fA-F]+)");
                    if (header.Success)
                    {
                        graphic = -1; int first;
                        if (bases.TryGetValue(header.Groups[1].Value,out first))
                        {
                            var facing = Regex.Match(line,@"Facing\s*=\s*(\w+)");
                            int index = facing.Success ? Array.IndexOf(facings,facing.Groups[1].Value) : 0;
                            if (index < 0) { throw new InvalidDataException("Unknown door facing: "+line); }
                            graphic = first+2*index;
                        }
                        else if (header.Groups[1].Value.EndsWith("Door",StringComparison.Ordinal)) { throw new InvalidDataException("Unrecognized decoration door: "+line); }
                        continue;
                    }
                    if (graphic < 0) { continue; }
                    var placement = Regex.Match(line,@"^(\d+)\s+(\d+)\s+(-?\d+)(?:\s|$)");
                    if (!placement.Success) { continue; }
                    var d = new DoorBaseline { X=int.Parse(placement.Groups[1].Value),Y=int.Parse(placement.Groups[2].Value),Z=int.Parse(placement.Groups[3].Value),Graphic=graphic };
                    if (!unique.Add(d.X+":"+d.Y+":"+d.Z+":"+d.Graphic)) { continue; }
                    Doors.Add(d); if (!_tiles.TryGetValue((d.X,d.Y),out var list)) { _tiles[(d.X,d.Y)] = list = new(); } list.Add(d);
                }
            }
        }
    }
    internal void Generate(Baker.MapSource source,int map)
    {
        if (map>3) { return; }
        string path=Path.Combine(_root, "Scripts/Commands/DoorGenerator.cs"); Inputs.Add(path);
        string code=File.ReadAllText(path);
        HashSet<int> Frames(string direction)
        {
            string text=Regex.Match(code,@"m_"+direction+@"Frames = new int\[\]\s*\{([^}]+)\}").Groups[1].Value;
            if (text.Length==0) { throw new InvalidDataException("Cannot read DoorGenerator frames."); }
            return Regex.Matches(text,@"0x([0-9A-Fa-f]+)").Select(m=>Convert.ToInt32(m.Groups[1].Value,16)).ToHashSet();
        }
        var west=Frames("West"); var east=Frames("East"); var north=Frames("North"); var south=Frames("South");
        var frames=new Dictionary<(int X,int Y,int Z),HashSet<int>>();
        string region=map<=1?"Brit":map==2?"Ilsh":"Malas";
        string regionText=Regex.Match(code,@"m_"+region+@"Regions = new Rectangle2D\[\]\s*\{(.*?)\};",RegexOptions.Singleline).Groups[1].Value;
        var bounds=Regex.Matches(regionText,@"new Point2D\((\d+), (\d+)\), new Point2D\((\d+), (\d+)\)").Select(m=>(X0:int.Parse(m.Groups[1].Value),Y0:int.Parse(m.Groups[2].Value),X1:int.Parse(m.Groups[3].Value),Y1:int.Parse(m.Groups[4].Value))).ToList();
        if (map==2) { bounds.Add((0,0,2304,1600)); } if (map==3) { bounds.Add((0,0,2560,2048)); }
        bool InBounds(int x,int y) { return bounds.Any(b=>x>=b.X0&&x<b.X1&&y>=b.Y0&&y<b.Y1); }
        foreach (var t in source.AllStatics())
        {
            if (!InBounds(t.X,t.Y) || !west.Contains(t.ID)&&!east.Contains(t.ID)&&!north.Contains(t.ID)&&!south.Contains(t.ID)) { continue; }
            var key=(t.X,t.Y,t.Z); if (!frames.TryGetValue(key,out var ids)) { frames[key]=ids=new(); } ids.Add(t.ID);
        }
        bool Frame(int x,int y,int z,HashSet<int> set) { return frames.TryGetValue((x,y,z),out var ids)&&ids.Any(set.Contains); }
        bool Fits(int x,int y,int z)
        {
            if (y==1743&&x>=1343&&x<=1344 || y==1679&&x>=1392&&x<=1393 || x==1320&&y>=1618&&y<=1640 || x==1383&&y>=1642&&y<=1643) { return false; }
            return source.DoorFits(x,y,z);
        }
        void Add(int x,int y,int z,int facing)
        {
            if (Doors.Any(d=>d.X==x&&d.Y==y&&d.Z==z)) { return; }
            var d=new DoorBaseline { X=x,Y=y,Z=z,Graphic=0x6A5+2*facing }; Doors.Add(d);
            if (!_tiles.TryGetValue((x,y),out var list)) { _tiles[(x,y)]=list=new(); } list.Add(d);
        }
        foreach (var p in frames.OrderBy(p=>p.Key.X).ThenBy(p=>p.Key.Y).ThenBy(p=>p.Key.Z))
        {
            var (x,y,z)=p.Key;
            if (p.Value.Any(west.Contains))
            {
                if (Frame(x+2,y,z,east)) { if (Fits(x+1,y,z)) { Add(x+1,y,z,0); } }
                else if (Frame(x+3,y,z,east)&&Fits(x+1,y,z)&&Fits(x+2,y,z)) { Add(x+1,y,z,0); Add(x+2,y,z,1); }
            }
            else if (p.Value.Any(north.Contains))
            {
                if (Frame(x,y+2,z,south)) { if (Fits(x,y+1,z)) { Add(x,y+1,z,4); } }
                else if (Frame(x,y+3,z,south)&&Fits(x,y+1,z)&&Fits(x,y+2,z)) { Add(x,y+1,z,5); Add(x,y+2,z,4); }
            }
        }
    }
    public void Append(ColumnInput input)
    {
        if (!_tiles.TryGetValue((input.X,input.Y),out var list)) { return; }
        foreach (var d in list) { input.Pieces.Add(new StructuralPiece { Graphic=d.Graphic,X=d.X,Y=d.Y,Z=d.Z,Door=true,Open=false,Shape=ShapeAdapter.Get(d.Graphic) }); }
    }
}
