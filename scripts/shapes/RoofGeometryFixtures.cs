using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Assets;
using Uohd.World;

internal static class RoofGeometryFixtures
{
    const int U=ShapeGeometry.Unit;
    static ShapePoint P(double x,double y,double z)=>new((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U));
    internal static void Run(UOFileManager files,string data,string output)
    {
        Shapes.Load(data);int checks=0;var failed=new List<string>();var rows=new List<object>();
        void Check(bool pass,string name){checks++;if(!pass)failed.Add(name);}
        var ids=new List<int>();
        foreach(string line in File.ReadLines(data))
        {
            if(!line.StartsWith("{"))continue;
            using var doc=JsonDocument.Parse(line);var root=doc.RootElement;
            if(root.TryGetProperty("geometry",out var g)&&g.TryGetProperty("roofPitch",out _))
                ids.Add(Convert.ToInt32(root.GetProperty("id").GetString()[2..],16));
        }
        foreach(int id in ids)
        {
            var g=Shapes.GetGeometry(id);string tag=$"{id:X4}";
            Check(g.Detailed&&g.Parts.Length>0&&g.Parts.Length<=16&&g.Parts.All(p=>p.Prism!=null),tag+" finite exact solid representation");
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var pixels=art.Pixels.ToArray();int opaque=0,covered=0,fringe=0;
            for(int y=0;y<art.Height;y++)for(int x=0;x<art.Width;x++)
            {
                if(pixels[y*art.Width+x]>>24==0)continue;opaque++;
                bool hit=g.TryArtSurface(art.Width,art.Height,x,y,out _);if(hit)covered++;
                for(int dy=-1;!hit&&dy<=1;dy++)for(int dx=-1;dx<=1;dx++)hit|=g.TryArtSurface(art.Width,art.Height,x+dx,y+dy,out _);
                if(hit)fringe++;
            }
            Check(covered>=opaque*.9,tag+" direct art receivers");Check(fringe>=opaque*.999,tag+" one-pixel art boundary receivers");
            foreach(var part in g.Parts)
            {
                double cx=part.Prism.Footprint.Average(v=>v[0])/(double)U,cy=part.Prism.Footprint.Average(v=>v[1])/(double)U;
                var above=P(cx,cy,256);var below=P(cx,cy,-256);
                bool ht=g.TrySurface(above,below,out var top),hb=g.TrySurface(below,above,out var bottom);
                Check(ht&&hb&&top.NormalZ>0&&bottom.NormalZ<0&&top.Position.Z>bottom.Position.Z,tag+" signed top and underside");
                Check(!g.Transmission(above,below).Clear&&!g.Transmission(below,above).Clear,tag+" bidirectional finite optical solid");
                Check(g.SweepBox(above,below,U/16,U/16,U/8,out var down)&&down.NormalZ>0,tag+" descending projectile");
                Check(g.SweepBox(below,above,U/16,U/16,U/8,out var up)&&up.NormalZ<0,tag+" ascending projectile");
                Check(g.TrySupport(top.Position.X,top.Position.Y,top.Position.Z+U,U,2*U,U,0,out var support)&&support.NormalZ>0,tag+" exact support plane");
                var nearTop=new ShapePoint(top.Position.X,top.Position.Y,top.Position.Z+4);
                var nearBottom=new ShapePoint(bottom.Position.X,bottom.Position.Y,bottom.Position.Z-4);
                Check(g.Transmission(above,nearTop).Clear&&g.Transmission(below,nearBottom).Clear,tag+" incident receiver sides");
                g.TrySurface(above,below,out _);g.SweepBox(above,below,U/8,U/8,U/4,out _);g.Transmission(above,below);
                long before=GC.GetAllocatedBytesForCurrentThread();
                for(int i=0;i<10;i++){g.TrySurface(above,below,out _);g.SweepBox(above,below,U/8,U/8,U/4,out _);g.Transmission(above,below);}
                Check(GC.GetAllocatedBytesForCurrentThread()==before,tag+" allocation-free geometry queries");
            }
            rows.Add(new{id=tag,parts=g.Parts.Length,opaque,covered,fringe});
        }
        // Actual map0 neighbouring courses, deduplicated by their complete local
        // geometry/translation. Equivalent placements use exactly the same query.
        files.Maps.Load();files.Maps.LoadMap(0);var positions=new Dictionary<(int,int),List<(int Id,int Z)>>();var set=ids.ToHashSet();int placements=0;
        for(int bx=0;bx<files.Maps.MapBlocksSize[0,0];bx++)for(int by=0;by<files.Maps.MapBlocksSize[0,1];by++)
        {
            ref var block=ref files.Maps.GetIndex(0,bx,by);if(block.StaticCount==0)continue;block.StaticFile.Seek((long)block.StaticAddress,SeekOrigin.Begin);
            for(int i=0;i<block.StaticCount;i++)
            {var s=block.StaticFile.Read<StaticsBlock>();if(!set.Contains(s.Color))continue;var key=(bx*8+s.X,by*8+s.Y);if(!positions.TryGetValue(key,out var list))positions[key]=list=new();list.Add((s.Color,s.Z));placements++;}
        }
        var pairs=new HashSet<(int A,int B,int Axis,int Dz)>();
        foreach(var cell in positions)foreach(var a in cell.Value)for(int axis=0;axis<2;axis++)
        {
            if(!positions.TryGetValue((cell.Key.Item1+(axis==0?1:0),cell.Key.Item2+(axis==1?1:0)),out var next))continue;
            foreach(var b in next)if(Math.Abs(b.Z-a.Z)<=3)pairs.Add((a.Id,b.Id,axis,b.Z-a.Z));
        }
        int coplanar=0,grazing=0;var discontinuities=new List<object>();
        foreach(var pair in pairs)
        {
            var a=Shapes.GetGeometry(pair.A);var b=Shapes.GetGeometry(pair.B);var offset=P(pair.Axis==0?22:0,pair.Axis==1?22:0,pair.Dz);
            ShapePoint Local(ShapePoint p)=>new(p.X-offset.X,p.Y-offset.Y,p.Z-offset.Z);
            for(int j=1;j<=5;j++)
            {
                var seam=P(pair.Axis==0?22:j*22/6.0,pair.Axis==1?22:j*22/6.0,0);
                var high=new ShapePoint(seam.X,seam.Y,128*U);var low=new ShapePoint(seam.X,seam.Y,-128*U);
                if(!a.TrySurface(high,low,out var ah)||!b.TrySurface(Local(high),Local(low),out var bh)||ah.NormalZ<=0||bh.NormalZ<=0)continue;
                if(ah.NormalX!=bh.NormalX||ah.NormalY!=bh.NormalY||ah.NormalZ!=bh.NormalZ)continue;
                int difference=bh.Position.Z+offset.Z-ah.Position.Z;
                if(difference!=0){discontinuities.Add(new{a=$"{pair.A:X4}",b=$"{pair.B:X4}",pair.Axis,pair.Dz,difference});continue;}
                coplanar++;
                var s=new ShapePoint(seam.X-(pair.Axis==0?2*U:0),seam.Y-(pair.Axis==1?2*U:0),0);
                var e=new ShapePoint(seam.X+(pair.Axis==0?2*U:0),seam.Y+(pair.Axis==1?2*U:0),0);
                if(!a.TrySurface(new(s.X,s.Y,128*U),new(s.X,s.Y,-128*U),out var h0)||!b.TrySurface(Local(new(e.X,e.Y,128*U)),Local(new(e.X,e.Y,-128*U)),out var h1))continue;
                if(h0.NormalX!=ah.NormalX||h0.NormalY!=ah.NormalY||h1.NormalX!=ah.NormalX||h1.NormalY!=ah.NormalY)continue;
                foreach(int bias in new[]{U/64,-U/2-U/64})
                {
                    var from=new ShapePoint(s.X,s.Y,h0.Position.Z+bias);var to=new ShapePoint(e.X,e.Y,h1.Position.Z+offset.Z+bias);
                    Check(a.Transmission(from,to).Clear&&b.Transmission(Local(from),Local(to)).Clear&&a.Transmission(to,from).Clear&&b.Transmission(Local(to),Local(from)).Clear,$"{pair.A:X4}/{pair.B:X4} coplanar grazing side {bias}");grazing++;
                }
            }
        }
        Check(placements>100000&&coplanar>1000&&grazing>2000,"actual map0 roof family coverage");
        // The reported building has a visually attached shingle course at Z23
        // above a plaster wall ending at Z20. Test actual placed records, not a
        // taller replacement wall: both the photon and projectile used to fit
        // through that mounting gap below the finite roof skin.
        bool Placed(int x,int y,int id,int z)
        {
            ref var block=ref files.Maps.GetIndex(0,x/8,y/8);
            block.StaticFile.Seek((long)block.StaticAddress,SeekOrigin.Begin);
            for(int i=0;i<block.StaticCount;i++)
            {var s=block.StaticFile.Read<StaticsBlock>();if(s.X==x%8&&s.Y==y%8&&s.Color==id&&s.Z==z)return true;}
            return false;
        }
        Check(Placed(615,2233,0x0134,0)&&Placed(615,2233,0x05C3,23),"reported shingle/wall assembly exists on map0");
        var wall=Shapes.GetGeometry(0x0134);var roof=Shapes.GetGeometry(0x05C3);
        var source=P(33,11,25);var target=P(11,11,25);var roofOffset=P(0,0,23);
        ShapePoint RoofLocal(ShapePoint p)=>new(p.X-roofOffset.X,p.Y-roofOffset.Y,p.Z-roofOffset.Z);
        Check(wall.Transmission(source,target).Clear&&roof.Transmission(RoofLocal(source),RoofLocal(target)).Clear,"reported source fits through separate legacy wall/roof gap");
        var joint=new RoofJointCache().Get(Shapes.GetStructure(0x0134),roof,roofOffset);
        Check(joint!=null&&joint.Transmission(source,target).Dark&&joint.Transmission(target,source).Dark,"reported assembly blocks gap in both optical directions");
        Check(joint!=null&&joint.SweepBox(source,target,U/8,U/8,U/4,out var impact)&&impact.NormalX>0,"reported assembly stops incoming projectile at eave wall");
        Check(new RoofJointCache().Get(Shapes.GetStructure(0x0134),roof,P(0,0,40))==null,"same finite roof genuinely detached stays open");
        File.WriteAllText(output,JsonSerializer.Serialize(new{checks,failures=failed.Count,failed,graphics=ids.Count,placements,pairs=pairs.Count,coplanar,grazing,discontinuities,art=rows},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"Roof families: {ids.Count} graphics/{placements} placements; {checks} checks, {failed.Count} failures; {coplanar} coplanar joins/{grazing} grazing paths.");
        if(failed.Count!=0)throw new Exception(failed[0]);
    }
}
