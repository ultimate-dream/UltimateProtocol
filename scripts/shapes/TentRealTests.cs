using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.World;

internal static class TentRealTests
{
    internal static void Run(string assets,string shapes,string output)
    {
        const int U=ShapeGeometry.Unit;int failed=0;var results=new List<object>();
        void Check(string name,bool pass,object evidence) {results.Add(new {name,pass,evidence});if(!pass)failed++;}
        Shapes.Load(shapes);
        var files=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();files.Arts.Load();
        foreach(int id in Enumerable.Range(0x368,8))
        {
            var g=Shapes.GetGeometry(id);var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            Check($"detailed_{id:X4}",g!=null&&g.Detailed&&g.Source=="tent-canvas-sheet-template",new {g?.Source,g?.Confidence});
            int opaque=0,hits=0,fringe=0,cloth=0,wood=0;
            for(int y=0;y<art.Height;y++)for(int x=0;x<art.Width;x++)
            {
                if(art.Pixels[y*art.Width+x]>>24==0)continue;opaque++;
                bool hit=g.TryArtSurface(art.Width,art.Height,x,y,out var h);if(hit){hits++;if(h.MaterialIndex==0)cloth++;else wood++;}
                bool edge=hit;for(int dy=-1;!edge&&dy<=1;dy++)for(int dx=-1;dx<=1;dx++)edge|=g.TryArtSurface(art.Width,art.Height,x+dx,y+dy,out _);if(edge)fringe++;
            }
            Check($"coverage_{id:X4}",hits>=opaque*0.93&&fringe>=opaque*0.98,new {opaque,hits,fringe,cloth,wood,parts=g.Parts.Length});
            Check($"materials_{id:X4}",g.Materials[0].Backlight==64&&g.Materials[0].Transmission.Red==32&&g.Materials[1].Transmission.Dark&&g.Materials[1].Backlight==0,"canvas transport32/backlight64; wood remains opaque");
            Check($"continuous_sheets_{id:X4}",g.Parts.All(p=>p.MaterialIndex!=0||p.Polygon!=null&&p.HalfOpenEdges&&!p.Support&&p.Cells==null),"finite polygons, no voxel body, no walking-surface adoption");
            foreach(var p in g.Parts.Where(p=>p.MaterialIndex==0))
            {
                int x=p.Polygon.Sum(v=>v[0])*U/p.Polygon.Length/p.PolygonScale,y=p.Polygon.Sum(v=>v[1])*U/p.Polygon.Length/p.PolygonScale,z=p.Polygon.Sum(v=>v[2])*U/p.Polygon.Length/p.PolygonScale;
                // A ray crossing one canvas band through its interior must be strongly
                // attenuated, never fully transparent or opaque without a wood hit.
                var n=p.PolygonPlanes[0];double length=Math.Sqrt((double)n.X*n.X+(double)n.Y*n.Y+(double)n.Z*n.Z);
                var delta=new ShapePoint((int)(n.X/length*4*U),(int)(n.Y/length*4*U),(int)(n.Z/length*4*U));
                var canvas=new ShapeGeometry("test","inferred",null,"none",g.Materials,new[] {p});
                var a=new ShapePoint(x+delta.X,y+delta.Y,z+delta.Z);var b=new ShapePoint(x-delta.X,y-delta.Y,z-delta.Z);
                var forward=canvas.Transmission(a,b);var backward=canvas.Transmission(b,a);
                Check($"band_transmission_{id:X4}_{p.Id}",forward.Red==32&&backward.Red==32,new {forward,backward});
            }
            if(id is 0x369 or 0x36A)
            {
                var canvas=new ShapeGeometry("test","inferred",null,"none",g.Materials,g.Parts.Where(p=>p.MaterialIndex==0).ToArray());
                for(int z=1;z<20;z++)
                {
                    bool alongX=id==0x369;
                    var a=alongX?new ShapePoint(22*U,-5*U,z*U):new ShapePoint(-5*U,22*U,z*U);
                    var b=alongX?new ShapePoint(22*U,30*U,z*U):new ShapePoint(30*U,22*U,z*U);
                    var c=alongX?new ShapePoint(0,-5*U,z*U):new ShapePoint(-5*U,0,z*U);
                    var d=alongX?new ShapePoint(0,30*U,z*U):new ShapePoint(30*U,0,z*U);
                    var value=canvas.Transmission(a,b).Multiply(canvas.Transmission(c,d));
                    Check($"placed_panel_join_{id:X4}_{z}",value.Red==32,new {z,value});
                }
            }
        }
        var corner=Shapes.GetGeometry(0x36C);
        for(int y=32;y<36;y++)for(int x=2;x<6;x++)
        {
            int sx=(2*x+1-44)*U/2,xx=11*U+sx/2,yy=11*U-sx/2,zz=((98-22)*2-y*2-1)*U/8;
            var a=new ShapePoint(xx+200*U,yy+200*U,zz+100*U);var b=new ShapePoint(xx-200*U,yy-200*U,zz-100*U);
            Check($"transparent_corner_{x}_{y}",!corner.TryArtSurface(44,98,x,y,out _)&&corner.Transmission(a,b).Clear,"reported transparent sprite corner remains optically open");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output,JsonSerializer.Serialize(new {failed,results},new JsonSerializerOptions {WriteIndented=true,IncludeFields=true}));
        Console.WriteLine($"Tent real-art geometry: {results.Count} checks, {failed} failures -> {output}");
        if(failed!=0)throw new Exception("Tent real-art checks failed.");
    }
}
