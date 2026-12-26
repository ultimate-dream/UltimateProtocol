using System;
using System.Text.Json;
using System.Collections.Generic;
using Uohd.World;

internal static class PrismSelfTests
{
    private const int U=ShapeGeometry.Unit;
    private static int _checks;
    private static void Check(bool value,string name) { _checks++;if(!value) { throw new Exception(name); } }
    private static ShapePoint P(double x,double y,double z) { return new ShapePoint((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U)); }
    private static ShapeGeometry Roof(int rise=3,int fall=0)
    {
        int d=22*5*U+(fall!=0?3*22*U:0);
        var prism=new ShapePrism(new[]{new[]{0,0},new[]{22*U,0},new[]{22*U,22*U},new[]{0,22*U}},
            new[]{rise*(fall!=0?-1:1),0,22,d-11*U},new[]{rise*(fall!=0?-1:1),0,22,d});
        return new ShapeGeometry("roof-test","reviewed",null,"none",new[]{new ShapeMaterial("roof",true,true,new ShapeTransmission(0,0,0))},
            new[]{new ShapePart(1,0,new[]{0,0,4,22,22,9},ShapeIntervalKind.Solid,true,false,"roof",prism:prism)},true,rise);
    }
    public static void Run()
    {
        _checks=0;var roof=Roof();
        foreach(int x in new[]{1,5,11,17,21}) foreach(int y in new[]{1,11,21})
        {
            var above=P(x,y,15);var below=P(x,y,0);
            ShapeRayHit top,bottom;
            Check(roof.TrySurface(above,below,out top)&&top.NormalX==-3&&top.NormalZ==22,"analytic roof top");
            Check(roof.TrySurface(below,above,out bottom)&&bottom.NormalX==3&&bottom.NormalZ==-22,"analytic roof underside");
            Check(top.Position.Z-bottom.Position.Z==U/2,"constant half-Z slab thickness");
            Check(roof.Transmission(above,below).Dark&&roof.Transmission(below,above).Dark,"bidirectional solid transmission");
            Check(roof.SweepBox(above,below,U/8,U/8,U/4,out top)&&top.NormalZ>0,"descending box contact");
            Check(roof.SweepBox(below,above,U/8,U/8,U/4,out bottom)&&bottom.NormalZ<0,"ascending box contact");
            var spans=new List<ShapeColumnSpan>();roof.AppendColumn(x,y,spans);
            Check(spans.Count==1&&spans[0].Top-spans[0].Bottom>=U/2-1,"analytic column retains roof thickness");
            Check(roof.TrySupport(x*U,y*U,10*U,0,10*U,U,0,out top)&&top.NormalX==-3&&top.NormalZ==22,"sloped support query");
        }
        Check(!roof.SweepBox(P(24,11,20),P(24,11,0),U/8,U/8,U/4,out _),"finite roof bounds");
        for(int j=1;j<22;j++)
        {
            var a=P(20,j,5+3*20/22.0+1/64.0);var b=P(24,j,5+3*24/22.0+1/64.0);
            var offset=P(22,0,3);var c=new ShapePoint(a.X-offset.X,a.Y,a.Z-offset.Z);var d=new ShapePoint(b.X-offset.X,b.Y,b.Z-offset.Z);
            Check(roof.Transmission(a,b).Clear&&roof.Transmission(c,d).Clear&&roof.Transmission(b,a).Clear&&roof.Transmission(d,c).Clear,"translated exact roof lattice");
        }
        var wall=new Shapes.Structure { Class="wall",Top=20,Cells=new uint[22] };
        for(int y=0;y<22;y++) { wall.Cells[y]=7u<<19; }
        var cache=new RoofJointCache();var joint=cache.Get(wall,Roof(3,1),P(0,0,23));
        Check(joint!=null,"roof mounting datum closes to wall");
        foreach(int z in new[]{21,23,25,27})
        { Check(joint.Transmission(P(18,11,z),P(23,11,z)).Dark,"edge light seam closed");Check(joint.SweepBox(P(24,11,z),P(18,11,z),U/8,U/8,U/4,out _),"edge projectile seam closed"); }
        Check(joint.Transmission(P(18,11,12),P(23,11,12)).Clear,"window and doorway heights remain open");
        Check(cache.Get(wall,roof,P(0,0,30))==null,"detached roof does not extrude a wall");
        Check(joint.Materials[0].Receives==false,"invisible join is never a receiver");
        var from=P(11,11,20);var to=P(11,11,0);roof.Transmission(from,to);roof.SweepBox(from,to,U/4,U/4,U/2,out _);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) { roof.Transmission(from,to);roof.SweepBox(from,to,U/4,U/4,U/2,out _);roof.TrySurface(from,to,out _); }
        Check(GC.GetAllocatedBytesForCurrentThread()==before,"allocation-free prism hot queries");
        foreach(bool disjoint in new[]{false,true})
        {
            ShapePart Block(int id,int x0,int x1)
            {
                var p=new ShapePrism(new[]{new[]{x0*U,0},new[]{x1*U,0},new[]{x1*U,22*U},new[]{x0*U,22*U}},new[]{0,0,1,0},new[]{0,0,1,2*U});
                return new ShapePart(id,0,new[]{x0,0,0,x1,22,2},ShapeIntervalKind.Solid,false,false,"joined",prism:p,opticalGroup:1);
            }
            var group=new ShapeGeometry("test","reviewed",null,"none",new[]{new ShapeMaterial("filter",true,true,new ShapeTransmission(128,128,128))},new[]{Block(1,0,10),Block(2,disjoint?12:10,22)});
            Check(group.Transmission(P(-5,11,1),P(30,11,1)).Red==(disjoint?64:128),"one optical material crossing across convex decomposition");
        }
        Shapes.Load("/no/prisms.jsonl");
        string record=JsonSerializer.Serialize(new{id="0x7F00",geometry=GeometryGenerator.Record(roof)});
        Shapes.Parse(record,false);var decoded=Shapes.GetGeometry(0x7F00);
        Check(decoded.RoofPitch==3&&decoded.Parts[0].Prism!=null,"version 3 rational solid round trip");
        Check(decoded.Parts[0].Prism.Upper[0]==3&&decoded.Parts[0].Prism.Upper[2]==22,"round trip preserves exact slope fractions");
        bool rejected=false;try{Shapes.Parse(record.Replace("\"version\":3","\"version\":2"),false);}catch(FormatException){rejected=true;}
        Check(rejected,"old versions cannot silently reinterpret a convex solid");
        Console.WriteLine("Prism and roof joints: "+_checks+" checks passed.");
    }
}
