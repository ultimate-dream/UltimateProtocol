using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.World;

// A bounded, explicitly inferred porous receiving surface, not a filled canopy.
// Four continuous facets give a shallow crown depth; measured empty cells remain
// holes. Material transport represents unresolved leaves inside occupied cells.
internal static class LeafGeometryFixtures
{
    internal static void Run(string assets,string input,string output)
    {
        Shapes.Load(input);
        var files=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();files.Arts.Load();
        var report=new List<object>();
        foreach(int id in LeafGenerator.ReviewedIds)
        {
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var pixels=art.Pixels.ToArray();
            var regenerated=LeafGenerator.Generate(pixels,art.Width,art.Height,out int step);
            var g=Shapes.GetGeometry(id);
            if(g==null||!g.Detailed||g.Materials[0].Collides||g.Materials[0].Backlight!=96||g.Materials[0].Transmission.Red!=176||g.Materials[0].Transmission.Green!=196||g.Materials[0].Transmission.Blue!=160)throw new Exception("Leaf policy mismatch");
            if(JsonSerializer.Serialize(GeometryGenerator.Record(g))!=JsonSerializer.Serialize(GeometryGenerator.Record(regenerated)))throw new Exception("Leaf generation is not reproducible");
            const int U=ShapeGeometry.Unit;int opaque=0,hits=0,extra=0,clearCells=0;
            var watch=Stopwatch.StartNew();
            for(int y=0;y<art.Height;y++)for(int x=0;x<art.Width;x++)
            {
                bool hit=g.TryArtSurface(art.Width,art.Height,x,y,out var h);
                bool actual=pixels[y*art.Width+x]>>24!=0;
                if(actual) {opaque++;if(hit)hits++;}else if(hit)extra++;
                if(hit&&actual&&g.Materials[h.MaterialIndex].Name!="porous-leaves")throw new Exception("Wrong leaf material");
            }
            for(int yy=0;yy<art.Height;yy+=step)for(int xx=0;xx<art.Width;xx+=step)
            {
                bool occupied=false;for(int y=yy;y<Math.Min(art.Height,yy+step);y++)for(int x=xx;x<Math.Min(art.Width,xx+step);x++)occupied|=pixels[y*art.Width+x]>>24!=0;
                if(occupied)continue;
                int px=xx+Math.Min(step,art.Width-xx)/2,py=yy+Math.Min(step,art.Height-yy)/2;
                if(px>=art.Width||py>=art.Height)continue;
                if(g.TryArtSurface(art.Width,art.Height,px,py,out _))throw new Exception("Empty measured crown cell closed");
                var a=RayPoint(art.Width,art.Height,px,py,200);var b=RayPoint(art.Width,art.Height,px,py,-200);
                if(!g.Transmission(a,b).Clear)throw new Exception("Empty measured crown cell optically closed");clearCells++;
            }
            if(hits!=opaque||g.Parts.Length>96||extra>opaque*0.30)throw new Exception("Crown fit/complexity bound failed");
            foreach(var p in g.Parts)
            {
                var center=new ShapePoint(p.Polygon.Sum(v=>v[0])*U/p.Polygon.Length/p.PolygonScale,p.Polygon.Sum(v=>v[1])*U/p.Polygon.Length/p.PolygonScale,p.Polygon.Sum(v=>v[2])*U/p.Polygon.Length/p.PolygonScale);
                var a=new ShapePoint(center.X+40*U,center.Y+40*U,center.Z+20*U);var b=new ShapePoint(center.X-40*U,center.Y-40*U,center.Z-20*U);
                if(g.Transmission(a,b).Red!=176||g.Transmission(b,a).Red!=176)throw new Exception("Crown facet/join attenuates incorrectly");
            }
            int sum=0;var bench=new Stopwatch();long allocated=GC.GetAllocatedBytesForCurrentThread();
            bench.Start();const int count=100000;
            for(int n=0;n<count;n++)
            {
                int x=(n*17)%art.Width,y=(n*31)%art.Height;
                sum+=g.Transmission(RayPoint(art.Width,art.Height,x,y,80),RayPoint(art.Width,art.Height,x,y,-80)).Red;
            }
            bench.Stop();allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;
            // Stopwatch allocation occurs before the measured body (and is reported separately).
            report.Add(new {id=$"0x{id:X4}",g.Source,g.Confidence,step,parts=g.Parts.Length,opaque,hits,extra,clearCells,precision=(double)hits/(hits+extra),microsecondsPerRay=bench.Elapsed.TotalMicroseconds/count,allocated,sum,validationMs=watch.Elapsed.TotalMilliseconds});
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        // Matching bare wood is intentionally unchanged: no partial Detailed adoption.
        if(Shapes.GetGeometry(0xCD3)?.Detailed==true)throw new Exception("Partial barewood profile adopted");
        File.WriteAllText(output,JsonSerializer.Serialize(report,new JsonSerializerOptions {WriteIndented=true}));
        Console.WriteLine($"2 real-art porous leaf profiles validated -> {output}");
    }
    private static ShapePoint RayPoint(int w,int h,int x,int y,int extent)
    {
        const int U=ShapeGeometry.Unit;int sx=(2*x+1-w)*U/2;
        return new ShapePoint(11*U+sx/2+2*extent*U,11*U-sx/2+2*extent*U,((h-22)*2-y*2-1)*U/8+extent*U);
    }
}
