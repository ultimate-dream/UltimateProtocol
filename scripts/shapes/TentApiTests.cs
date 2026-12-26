using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Uohd.World;

internal static class TentApiTests
{
    private const int U=ShapeGeometry.Unit;
    private static int count;
    private static ShapePoint P(int x,int y,int z)=>new(x*U,y*U,z*U);
    private static void Check(bool pass,string name) { count++;if(!pass) { throw new Exception(name); } }
    private static void Reject(Action action,string name)
    { try { action(); }catch(FormatException) { Check(true,name);return; }throw new Exception(name); }
    internal static void Run()
    {
        count=0;
        var polygon=new[] {new[] {22,0,0},new[] {11,0,20},new[] {11,22,20},new[] {22,22,0}};
        var cloth=new ShapeMaterial("cloth",true,true,new ShapeTransmission(32,40,48),64);
        var part=new ShapePart(1,0,new[] {11,0,0,22,22,20},ShapeIntervalKind.SeeThrough,false,false,"canvas",null,null,polygon);
        var g=new ShapeGeometry("test","inferred",null,"none",new[] {cloth},new[] {part});
        Check(part.IsSheet&&g.Materials[0].Backlight==64,"polygon and material API");
        var value=g.Transmission(P(0,11,10),P(30,11,10));
        Check(value.Red==32&&value.Green==40&&value.Blue==48,"one finite sheet crossing attenuates once");
        Check(g.Transmission(P(30,11,10),P(0,11,10)).Red==32,"two-sided sheet transmission");
        Check(g.Transmission(P(0,30,10),P(30,30,10)).Clear,"outside polygon edge is not a bounding prism");
        Check(g.Transmission(P(0,11,30),P(30,11,30)).Clear,"above canvas stays open");
        Check(g.Transmission(P(22,0,0),P(11,22,20)).Clear,"coplanar ray does not cross the sheet");
        Check(g.TrySurface(P(30,11,10),P(0,11,10),out var hit)&&hit.Position.X==16*U+U/2&&hit.NormalX==20&&hit.NormalZ==11,"analytic leaning sheet hit and continuous normal");
        Check(hit.MaterialIndex==0&&hit.PartId==1,"hit retains material and part identity");
        Check(g.Transmission(P(30,11,10),hit.Position).Clear&&g.Transmission(hit.Position,P(30,11,10)).Clear,"incident receiver contact does not self-attenuate");
        Check(g.TrySurface(P(0,11,10),P(30,11,10),out var back)&&back.NormalX==-20&&back.NormalZ==-11,"back-side query normal");
        Check(g.SweepBox(P(30,11,5),P(0,11,5),U/2,U/2,3*U,out var impact)&&impact.NormalX>0,"box sweep collides with continuous sheet");
        Check(!g.TrySupport(16*U,11*U,0,20*U,20*U,3*U,0,out _),"canvas does not become a walking surface");
        var spans=new List<ShapeColumnSpan>();g.AppendColumn(16,11,spans);
        Check(spans.Count==0,"column API does not invent the sheet bounding volume");
        Check(g.TryArtSurface(44,124,22,60,out var artHit),"isometric receiver ray intersects the finite sheet");
        double px=22+(double)artHit.Position.X/U-(double)artHit.Position.Y/U;
        double py=124-44+(double)artHit.Position.X/U+(double)artHit.Position.Y/U-4.0*artHit.Position.Z/U;
        Check(Math.Abs(px-22.5)<0.01&&Math.Abs(py-60.5)<0.01,"polygon receiver reprojects to pixel centre");
        long allocated=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) { g.TryArtSurface(44,124,22,60,out _);g.Transmission(P(0,11,10),P(30,11,10)); }
        Check(GC.GetAllocatedBytesForCurrentThread()==allocated,"polygon hot paths allocate zero bytes");
        Check(new ShapeMaterial("stone",true,true,new ShapeTransmission(0,0,0)).Backlight==0,"old material constructor defaults to zero backlight");
        Reject(()=>new ShapeGeometry("bad","reviewed",null,"none",new[] {new ShapeMaterial("bad",true,true,new ShapeTransmission(0,0,0),256)},Array.Empty<ShapePart>()),"backlight range validation");
        Reject(()=>new ShapePart(1,0,new[] {0,0,0,22,22,20},ShapeIntervalKind.None,false,false,"bad",null,null,new[] {new[] {0,0,0},new[] {22,0,0},new[] {22,22,0},new[] {0,22,1}}),"nonplanar polygon rejected");
        Reject(()=>new ShapePart(1,0,new[] {0,0,0,22,22,0},ShapeIntervalKind.None,false,false,"bad",null,null,new[] {new[] {0,0,0},new[] {22,22,0},new[] {0,22,0},new[] {22,0,0}}),"self-intersecting polygon rejected");
        Shapes.Load("/nonexistent/shapes.jsonl");
        string record=JsonSerializer.Serialize(new {id="0x368",geometry=GeometryGenerator.Record(g)});
        Shapes.Parse(record,false);
        Check(Shapes.GetGeometry(0x368).Materials[0].Backlight==64&&Shapes.GetGeometry(0x368).Parts[0].Polygon.Length==4,"version2 polygon/material round trip");
        Reject(()=>Shapes.Parse(record.Replace("\"version\":2","\"version\":1"),false),"version1 cannot silently reinterpret polygon or backlight");
        Reject(()=>Shapes.Parse(record.Replace("\"version\":2","\"version\":5"),false),"unsupported geometry version rejected");
        ShapeGeometry Panel(int x0,int x1,bool reverse=false)
        {
            var points=new[] {new[] {x0,0,0},new[] {x0,0,20},new[] {x1,0,20},new[] {x1,0,0}};
            if(reverse) { Array.Reverse(points); }
            var panel=new ShapePart(1,0,new[] {x0,0,0,x1,0,20},ShapeIntervalKind.SeeThrough,false,false,"canvas",null,null,points,1,true);
            return new ShapeGeometry("test","inferred",null,"none",new[] {cloth},new[] {panel});
        }
        var left=Panel(0,11);var right=Panel(11,22,true);
        var same=new ShapeGeometry("test","inferred",null,"none",new[] {cloth},new[] {left.Parts[0],new ShapePart(2,0,new[] {11,0,0,22,0,20},ShapeIntervalKind.SeeThrough,false,false,"canvas",null,null,right.Parts[0].Polygon,1,true)});
        Check(same.Transmission(P(11,-1,10),P(11,1,10)).Red==32,"coplanar same-material part seam attenuates once");
        Check(left.Transmission(P(11,-1,10),P(11,1,10)).Multiply(right.Transmission(P(11,-1,10),P(11,1,10))).Red==32,"same seam across separate geometry instances attenuates once");
        var full=Panel(0,22);
        Check(full.Transmission(P(22,-1,10),P(22,1,10)).Multiply(full.Transmission(P(0,-1,10),P(0,1,10))).Red==32,"translated placed panel join attenuates once");
        var vertex=new ShapeTransmission(255,255,255);
        foreach(int x in new[] {0,22}) { foreach(int z in new[] {0,20}) { vertex=vertex.Multiply(full.Transmission(P(22-x,-1,20-z),P(22-x,1,20-z))); } }
        Check(vertex.Red==32,"four translated panels share one optical vertex owner");
        ShapeGeometry Slope(int x0,int x1,int z0,int z1)
        {var vs=new[] {new[] {x0,0,z0},new[] {x1,0,z1},new[] {x1,22,z1},new[] {x0,22,z0}};
            return new ShapeGeometry("test","inferred",null,"none",new[] {cloth},new[] {TentGenerator.Polygon(1,0,vs,"fold",1)});}
        foreach(bool ridge in new[] {true,false})
        {var a=Slope(0,22,ridge?0:3,ridge?3:0);var b=Slope(22,44,ridge?3:0,ridge?0:3);
            var top=P(22,11,10);var bottom=P(22,11,-5);
            Check(a.Transmission(top,bottom).Multiply(b.Transmission(top,bottom)).Red==32,"placed noncoplanar roof fold attenuates once:"+ridge);}
        foreach(bool ridge in new[] {true,false})
        {
            ShapeGeometry Turn(ShapeGeometry source)
            {var q=source.Parts[0];return new ShapeGeometry("test","inferred",null,"none",new[] {cloth},new[] {TentGenerator.Polygon(1,0,q.Polygon.Select(v=>new[] {v[1],v[0],v[2]}).ToArray(),"fold",1)});}
            var a=Turn(Slope(0,22,ridge?0:3,ridge?3:0));var b=Turn(Slope(22,44,ridge?3:0,ridge?0:3));
            var top=P(11,22,10);var bottom=P(11,22,-5);
            Check(a.Transmission(top,bottom).Multiply(b.Transmission(top,bottom)).Red==32,"rotated placed fold attenuates once:"+ridge);
            Check(a.Transmission(bottom,top).Multiply(b.Transmission(bottom,top)).Red==32,"rotated placed fold is bidirectional:"+ridge);
        }
        GeometrySelfTests.Run();
        Console.WriteLine($"Tent polygon/material API: {count} checks passed plus existing geometry tests.");
    }
}
