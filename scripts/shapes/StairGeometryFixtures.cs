using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.World;

internal static class StairGeometryFixtures
{
    const int U = ShapeGeometry.Unit;
    static ShapePoint P(double x,double y,double z) => new((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U));
    static ShapePoint Add(ShapePoint a,int x,int y,int z)=>new(a.X+x,a.Y+y,a.Z+z);
    internal static void Run(string assets,string data,string output)
    {
        Shapes.Load(data);
        var files=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();files.Arts.Load();
        var checks=new List<object>();var failures=new List<string>();var faceEvidence=new List<object>();
        void Check(string name,bool pass,object evidence=null){checks.Add(new{name,pass,evidence});if(!pass)failures.Add(name);}
        var ids=new HashSet<int>();
        foreach(var line in File.ReadLines(data))
        {if(!line.StartsWith("{"))continue;using var d=JsonDocument.Parse(line);if(d.RootElement.TryGetProperty("geometry",out var g)&&g.GetProperty("source").GetString()=="stair-silhouette-template")ids.Add(Convert.ToInt32(d.RootElement.GetProperty("id").GetString(),16));}
        int reviewed=0,demoted=0;var directions=new HashSet<string>();
        foreach(int id in ids.OrderBy(x=>x))
        {
            var g=Shapes.GetGeometry(id);string tag=$"{id:X4}";
            if(!g.Detailed)
            {demoted++;Check(tag+" unsupported receiver adoption disabled",g.Confidence=="fallback"&&g.Ascent=="none"&&g.Source=="stair-unreviewed-compatibility");continue;}
            reviewed++;
            if(g.Source=="stair-corner-contour-profile")
            {Check(tag+" reviewed square corner capability",new[]{"northwest","northeast","southwest","southeast"}.Contains(g.Ascent)&&g.Parts.Length==5&&g.Parts.All(p=>p.Prism!=null&&p.Support));continue;}
            directions.Add(g.Ascent);
            Check(tag+" safe stair capability",g.Ascent!="none"&&g.Source=="stair-solid-contour-profile"&&g.Confidence=="inferred");
            Check(tag+" finite solid treads",g.Parts.Length>=2&&g.Parts.Length<=8&&g.Parts.All(p=>p.Prism!=null&&p.Support&&p.OpticalGroup==1)&&g.Materials.All(m=>m.Collides&&m.Receives&&m.Transmission.Dark));
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var pixels=art.Pixels.ToArray();int w=art.Width,h=art.Height,opaque=0,hits=0,fringe=0,mask=0;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
            {bool a=pixels[y*w+x]>>24!=0,hit=g.TryArtSurface(w,h,x,y,out _);if(a)opaque++;if(hit)mask++;if(a&&hit)hits++;bool near=hit;for(int yy=-1;a&&!near&&yy<=1;yy++)for(int xx=-1;xx<=1;xx++)near|=g.TryArtSurface(w,h,x+xx,y+yy,out _);if(a&&near)fringe++;}
            Check(tag+" measured art and complete fringe",hits>=opaque*.93&&fringe>=opaque*.995&&hits>=mask*.98,new{opaque,hits,fringe,mask});
            bool tall=id is 0x43B4 or 0x43B5;
            double[] levels=id==0x43B4?new[]{11.125,12.875,14.375,15.875,17.375,19.125}:id==0x43B5?new[]{1.375,2.875,4.625,6.375,7.875,9.375}:new[]{1.5,3.25,5.0};
            int[] start=tall?new[]{0,3,7,10,14,18}:new[]{0,7,15},end=tall?new[]{3,7,10,14,18,22}:new[]{7,15,22};
            for(int step=0;step<levels.Length;step++)
            {
                bool alongY=g.Ascent is "north" or "south";bool reverse=g.Ascent is "north" or "west";
                double run=(start[step]+end[step])/2.0;if(reverse)run=22-run;
                double x=alongY?11:run,y=alongY?run:11;
                var above=P(x,y,levels[^1]+5);var below=P(x,y,-2);
                bool ht=g.TrySurface(above,below,out var top),hb=g.TrySurface(below,above,out var bottom);
                Check(tag+$" tread{step} exact height normal",ht&&top.Position.Z==(int)(levels[step]*U)&&top.NormalX==0&&top.NormalY==0&&top.NormalZ>0,new{top});
                Check(tag+$" tread{step} closed base underside",hb&&bottom.Position.Z==0&&bottom.NormalZ<0);
                Check(tag+$" tread{step} source sides",g.Transmission(above,Add(top.Position,0,0,2)).Clear&&g.Transmission(below,Add(top.Position,0,0,2)).Dark&&g.Transmission(above,below).Dark);
                Check(tag+$" tread{step} underside source sides",g.Transmission(below,Add(bottom.Position,0,0,-2)).Clear&&g.Transmission(above,Add(bottom.Position,0,0,-2)).Dark);
                Check(tag+$" tread{step} support",g.TrySupport((int)(x*U),(int)(y*U),0,(int)((levels[^1]+1)*U),0,(int)((levels[^1]+3)*U),0,out var support)&&support.Position.Z==(int)(levels[step]*U)&&support.NormalZ>0);
                Check(tag+$" tread{step} limited step",!g.TrySupport((int)(x*U),(int)(y*U),0,U,0,8*U,0,out _));
                Check(tag+$" tread{step} downward body sweep",g.SweepBox(above,below,U/4,U/4,U/2,out var sweep)&&sweep.NormalZ>0&&sweep.Position.Z>=top.Position.Z);
            }
            // Each true riser has the outward sign opposite to ascent, including
            // the rear-facing risers hidden from the isometric camera.
            for(int step=0;step<levels.Length;step++)
            {
                bool alongY=g.Ascent is "north" or "south";bool reverse=g.Ascent is "north" or "west";
                double boundary=reverse?22-start[step]:start[step];double z=(step==0?0:levels[step-1])+0.25;
                int sign=reverse?1:-1;double source=boundary+sign*3,target=boundary-sign*.25;
                var a=alongY?P(11,source,z):P(source,11,z);var b=alongY?P(11,target,z):P(target,11,z);
                bool hit=g.TrySurface(a,b,out var r);
                Check(tag+$" riser{step} signed normal",hit&&r.NormalZ==0&&(alongY?r.NormalY:r.NormalX)==sign);
                var incident=alongY?Add(r.Position,0,sign*2,0):Add(r.Position,sign*2,0,0);
                Check(tag+$" riser{step} incident source clear",g.Transmission(a,incident).Clear);
                Check(tag+$" riser{step} solid crossing",g.Transmission(a,b).Dark);
                Check(tag+$" riser{step} low body sweep",g.SweepBox(a,b,U/16,U/16,U/8,out _));
            }
            Check(tag+" exterior finite bound",!g.SweepBox(P(24,24,8),P(24,24,-2),U/4,U/4,U/2,out _)&&g.Transmission(P(24,24,8),P(24,24,-2)).Clear);
            bool mirror=g.Ascent is "west" or "east",rear=g.Ascent is "south" or "east";
            int frontX=rear?10:14,frontY=tall?70:rear?30:52;
            int topX=rear?21:14,topY=tall?(id==0x43B4?51:52):rear?15:24;
            if(mirror){frontX=w-1-frontX;topX=w-1-topX;}
            bool hf=g.TryArtSurface(w,h,frontX,frontY,out var front),htt=g.TryArtSurface(w,h,topX,topY,out var tread);
            Check(tag+" actual opaque front pixel",pixels[frontY*w+frontX]>>24!=0&&hf&&front.NormalZ==0&&(mirror?front.NormalX:front.NormalY)>0,new{pixel=new[]{frontX,frontY},front});
            Check(tag+" actual opaque middle tread pixel",pixels[topY*w+topX]>>24!=0&&htt&&tread.NormalZ>0&&tread.Position.Z==(int)(levels[1]*U),new{pixel=new[]{topX,topY},tread});
            int lowZ=tall?front.Position.Z-U/4:U;
            var low=mirror?new ShapePoint(30*U,front.Position.Y,lowZ):new ShapePoint(front.Position.X,30*U,lowZ);
            var targetFront=Add(front.Position,Math.Sign(front.NormalX)*2,Math.Sign(front.NormalY)*2,0);
            Check(tag+" low source reaches vertical art",g.Transmission(low,targetFront).Clear);
            Check(tag+" same low source is below tread",low.Z<tread.Position.Z&&tread.NormalX==0&&tread.NormalY==0&&tread.NormalZ>0);
            Check(tag+" overhead source reaches tread",g.Transmission(Add(tread.Position,0,0,5*U),Add(tread.Position,0,0,2)).Clear);
            faceEvidence.Add(new{id=$"0x{id:X4}",g.Ascent,frontPixel=new[]{frontX,frontY},front,treadPixel=new[]{topX,topY},tread,lowSource=low});
            ShapePoint rayFrom=P(11,30,2),rayTo=P(11,0,2);for(int n=0;n<50;n++){g.Transmission(rayFrom,rayTo);g.TryArtSurface(w,h,frontX,frontY,out _);g.SweepBox(rayFrom,rayTo,U/8,U/8,U/4,out _);}
            long allocation=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++){g.Transmission(rayFrom,rayTo);g.TryArtSurface(w,h,frontX,frontY,out _);g.SweepBox(rayFrom,rayTo,U/8,U/8,U/4,out _);}long allocated=GC.GetAllocatedBytesForCurrentThread()-allocation;Check(tag+" allocation-free queries",allocated==0,new{allocated});
        }
        Check("all four reviewed ascent directions",directions.SetEquals(new[]{"north","west","south","east"}));
        foreach(int id in new[]{0x072A,0x0748,0x43B3,0x77FB,0x77FC,0x77FD,0x77FE})
        {var g=Shapes.GetGeometry(id);Check($"uncertain/open {id:X4} not detailed",g==null||!g.Detailed);}
        var wood=Shapes.GetGeometry(0x0739);wood.TryArtSurface(44,65,14,52,out var f);Check("0739 measured exact low front",f.Position.X==(int)(14.5*U)&&f.Position.Y==22*U&&f.Position.Z==(int)(1.25*U)&&f.NormalY==1&&f.NormalZ==0,new{f});
        // Compare the original record, not a rewritten synthetic old geometry.
        string old=null;
        foreach(var line in File.ReadLines(data))
        {if(!line.Contains("\"0x0739\""))continue;using var d=JsonDocument.Parse(line);if(d.RootElement.TryGetProperty("geometry",out var v)&&v.GetProperty("source").GetString()=="stair-silhouette-template"){old=line;break;}}
        if(old==null)throw new Exception("Original0739 baseline record missing.");
        Shapes.Parse(old,false);var oldWood=Shapes.GetGeometry(0x0739);oldWood.TryArtSurface(44,65,14,52,out var wrong);Check("old0739 proves wrong horizontal ownership",wrong.NormalZ>0&&wrong.Position.Z==U,new{wrong});Shapes.Load(data);
        File.WriteAllText(output,JsonSerializer.Serialize(new{checks=checks.Count,failures=failures.Count,failed=failures,reviewed,demoted,directions,faceEvidence,results=checks},new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));Console.WriteLine($"Stair geometry: {checks.Count} checks, {reviewed} reviewed/{demoted} demoted, {failures.Count} failures.");if(failures.Count>0)throw new Exception("Stair geometry failed: "+failures[0]);
    }
}
