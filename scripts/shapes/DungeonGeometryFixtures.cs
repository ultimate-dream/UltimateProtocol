using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text.Json;using Uohd.World;using ClassicUO.Assets;using ClassicUO.Utility;
internal static class DungeonGeometryFixtures
{
 const int U=1024;static ShapePoint P(double x,double y,double z)=>new((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U));
 internal static void Run(string assets,string data,string report)
 {
  Shapes.Load(data);var files=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();files.Arts.Load();var fits=new List<(int id,LowMasonryGenerator.Fit fit,int w,int h,uint[] pixels)>();
  foreach(int id in DungeonGenerator.ReviewedIds){var a=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));fits.Add((id,DungeonGenerator.GenerateOne(files,id),a.Width,a.Height,a.Pixels.ToArray()));}
  string mapJson=ReadMap(files);string output=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report)),"dungeon-evidence");Directory.CreateDirectory(output);
  var checks=new List<object>();var errors=new List<string>();var misses=new List<object>();var faces=new List<object>();void Check(string name,bool pass,object evidence=null){checks.Add(new{name,pass,evidence});if(!pass)errors.Add(name);}
  foreach(var f in fits)
  {
   var g=f.fit.Geometry;Check($"{f.id:X4} exact approved generator/data",JsonSerializer.Serialize(GeometryRecordWriter.Version3(g))==JsonSerializer.Serialize(GeometryRecordWriter.Version3(Shapes.GetGeometry(f.id))));int opaque=0,hits=0,near=0,mask=0;var samples=new Dictionary<string,(int x,int y,ShapeRayHit hit)>();var perNormal=new Dictionary<string,int>();
   for(int y=0;y<f.h;y++)for(int x=0;x<f.w;x++)
   {
    bool art=f.pixels[y*f.w+x]>>24!=0,hit=g.TryArtSurface(f.w,f.h,x,y,out var r);if(art)opaque++;if(hit)mask++;if(art&&hit){hits++;string face=r.NormalZ>0?"top":r.NormalX!=0?"X":"Y";perNormal.TryGetValue(face,out int count);perNormal[face]=count+1;samples[face]=(x,y,r);}bool fringe=hit;for(int yy=-1;art&&!fringe&&yy<=1;yy++)for(int xx=-1;xx<=1;xx++)fringe|=g.TryArtSurface(f.w,f.h,x+xx,y+yy,out _);if(art&&fringe)near++;if(art&&!fringe)misses.Add(new{id=$"{f.id:X4}",x,y});
   }
   Check($"{f.id:X4} fixed anchor contour",f.fit.IoU>=.995,new{f.fit.IoU});Check($"{f.id:X4} opaque receiver coverage",hits>=opaque*.97&&near>=opaque*.995&&hits==mask,new{opaque,hits,near,mask});Check($"{f.id:X4} actual broad top and signed side planes",samples.Count==3&&perNormal.Values.All(n=>n>=20),perNormal);
   foreach(var face in samples)
   {
    var h=face.Value.hit;int nx=Math.Sign(h.NormalX),ny=Math.Sign(h.NormalY),nz=Math.Sign(h.NormalZ);var incident=P(h.Position.X/(double)U+nx*10,h.Position.Y/(double)U+ny*10,h.Position.Z/(double)U+nz*10);var target=new ShapePoint(h.Position.X+nx*2,h.Position.Y+ny*2,h.Position.Z+nz*2);var inside=new ShapePoint(h.Position.X-nx*U/4,h.Position.Y-ny*U/4,h.Position.Z-nz*U/4);
    Check($"{f.id:X4} {face.Key} incident source clear",g.Transmission(incident,target).Clear);Check($"{f.id:X4} {face.Key} opposite source body blocked",g.Transmission(inside,target).Dark&&g.Transmission(target,inside).Dark);Check($"{f.id:X4} {face.Key} finite physical contact both ways",g.SweepBox(incident,inside,U/64,U/64,U/32,out _)&&g.SweepBox(inside,incident,U/64,U/64,U/32,out _));faces.Add(new{id=$"{f.id:X4}",face=face.Key,pixel=new{x=face.Value.x,y=face.Value.y},hit=h,incident,target,inside});
   }
   Check($"{f.id:X4} finite exterior stays clear",g.Transmission(P(25,25,30),P(25,25,-1)).Clear&&!g.SweepBox(P(25,25,30),P(25,25,-1),U/64,U/64,U/32,out _));Check($"{f.id:X4} exact analytic top",g.TrySurface(P(20,20,30),P(20,20,-1),out var top)&&top.NormalZ>0&&top.Position.Z==f.fit.Height);
   for(int n=0;n<2000;n++){g.TryArtSurface(f.w,f.h,20,f.h-76,out _);g.Transmission(P(30,30,20),P(20,20,10));g.SweepBox(P(30,30,20),P(20,20,10),16,16,32,out _);}long before=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++){g.TryArtSurface(f.w,f.h,20,f.h-76,out _);g.Transmission(P(30,30,20),P(20,20,10));g.SweepBox(P(30,30,20),P(20,20,10),16,16,32,out _);}long allocated=GC.GetAllocatedBytesForCurrentThread()-before;Check($"{f.id:X4} receiver/ray/sweep queries allocate zero",allocated==0,new{allocated});
  }
  var corner=fits.Single(f=>f.id==0x243).fit.Geometry;Check("L corner retains inner empty quadrant",corner.Transmission(P(2,2,10),P(10,10,10)).Clear&&!corner.SweepBox(P(2,2,10),P(10,10,10),16,16,32,out _));var post=fits.Single(f=>f.id==0x244).fit.Geometry;Check("narrow corner post does not become a full wall",post.Transmission(P(5,10,10),P(5,25,10)).Clear&&post.Transmission(P(10,5,10),P(25,5,10)).Clear);
  // Long axes keep the common22-fine lattice. Three rays at every actual
  // translated join must cross occupied body, without widening either piece.
  int joins=0;using(var map=JsonDocument.Parse(mapJson))
  {
   var pieces=map.RootElement.GetProperty("rows").EnumerateArray().Where(r=>Convert.ToInt32(r.GetProperty("id").GetString(),16)>=0x241&&Convert.ToInt32(r.GetProperty("id").GetString(),16)<=0x244).Select(r=>new{id=Convert.ToInt32(r.GetProperty("id").GetString(),16),x=r.GetProperty("x").GetInt32(),y=r.GetProperty("y").GetInt32(),z=r.GetProperty("z").GetInt32()}).ToArray();
   foreach(var w in pieces.Where(p=>p.id==0x241||p.id==0x242))
   {
    bool y=w.id==0x241;foreach(var q in pieces.Where(q=>q.x==w.x+(y?1:0)&&q.y==w.y+(y?0:1)&&q.z==w.z&&(q.id==w.id||q.id==0x243)))
    {var a=fits.Single(f=>f.id==w.id).fit.Geometry;var b=fits.Single(f=>f.id==q.id).fit.Geometry;foreach(double delta in new[]{-1.0/U,0,1.0/U}){var p0=P(y?22+delta:10,y?10:22+delta,10);var p1=P(y?22+delta:30,y?30:22+delta,10);var shift=P((q.x-w.x)*22,(q.y-w.y)*22,q.z-w.z);var b0=new ShapePoint(p0.X-shift.X,p0.Y-shift.Y,p0.Z-shift.Z);var b1=new ShapePoint(p1.X-shift.X,p1.Y-shift.Y,p1.Z-shift.Z);Check($"actual flush join {w.id:X4}@{w.x},{w.y} delta{delta}",a.Transmission(p0,p1).Dark||b.Transmission(b0,b1).Dark);}joins++;}
   }
  }
  Check("actual translated wall-run joins exercised",joins>20,new{joins});
  var main=fits.Single(f=>f.id==0x241);bool exactHit=main.fit.Geometry.TryArtSurface(44,118,20,42,out var receiver);Check("reported686,880 exact opaque0241 receiver",main.pixels[42*44+20]>>24==255&&exactHit&&receiver.Position.X==20.5*U&&receiver.Position.Y==22*U&&receiver.Position.Z==18.5*U&&receiver.NormalX==0&&receiver.NormalY==1&&receiver.NormalZ==0,receiver);
  Shapes.Load(data);Check("candidate keeps detailed art receivers after roundtrip",fits.All(f=>Shapes.GetGeometry(f.id).Detailed));
  var sourceRows=new List<object>();var origin=P(5918*22-11,31*22-11,44);var worldTarget=new ShapePoint(origin.X+receiver.Position.X,origin.Y+receiver.Position.Y+26,origin.Z+receiver.Position.Z); // .025fine incident-side bias
  var lights=new[]{("carried torch",P(5905*22,22*22,52)),("0A07@5912,25,59",P(5912*22-8,25*22,63)),("0A08@5912,30,44",P(5912*22-8,30*22,48)),("0A07@5920,35,59",P(5920*22-8,35*22,63))};
  using(var map=JsonDocument.Parse(mapJson))foreach(var light in lights)
  {
   var blockers=new List<object>();bool blocked=false;foreach(var row in map.RootElement.GetProperty("rows").EnumerateArray())
   {int id=Convert.ToInt32(row.GetProperty("id").GetString(),16);var g=Shapes.GetGeometry(id);if(g==null)continue;int x=row.GetProperty("x").GetInt32(),y=row.GetProperty("y").GetInt32(),z=row.GetProperty("z").GetInt32();var o=P(x*22-11,y*22-11,z);var aa=new ShapePoint(light.Item2.X-o.X,light.Item2.Y-o.Y,light.Item2.Z-o.Z);var bb=new ShapePoint(worldTarget.X-o.X,worldTarget.Y-o.Y,worldTarget.Z-o.Z);if(!g.Transmission(aa,bb).Dark)continue;blocked=true;g.Trace(aa,bb,ShapeQuery.Optical,out var h);blockers.Add(new{id=$"{id:X4}",x,y,z,hit=h});}
   Check("reported wall remains dark from "+light.Item1,blocked);sourceRows.Add(new{source=light.Item1,position=light.Item2,target=worldTarget,blocked,blockers});
  }
  File.WriteAllText(output+"/source-cases.json",JsonSerializer.Serialize(sourceRows,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));File.WriteAllText(output+"/face-cases.json",JsonSerializer.Serialize(faces,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));File.WriteAllText(report,JsonSerializer.Serialize(new{checks=checks.Count,failures=errors,joins,fringeExceptions=misses,results=checks},new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));Console.WriteLine($"Dungeon geometry: {checks.Count} checks,{errors.Count} failures, {joins} placed joins");if(errors.Count>0)throw new Exception(errors[0]);
 }

 private static string ReadMap(UOFileManager files)
 {
  const int cx=5905,cy=22,radius=16;files.Maps.Load();files.Maps.LoadMap(0);var rows=new List<object>();
  for(int bx=(cx-radius)/8;bx<=(cx+radius)/8;bx++)for(int by=(cy-radius)/8;by<=(cy+radius)/8;by++)
  {
   ref var index=ref files.Maps.GetIndex(0,bx,by);if(index.StaticCount==0)continue;index.StaticFile.Seek((long)index.StaticAddress,SeekOrigin.Begin);
   for(int n=0;n<index.StaticCount;n++){var p=index.StaticFile.Read<StaticsBlock>();int x=bx*8+p.X,y=by*8+p.Y,id=p.Color;if(Math.Abs(x-cx)>radius||Math.Abs(y-cy)>radius||id==0||id>=files.TileData.StaticData.Length)continue;var d=files.TileData.StaticData[id];if(d.Height<8&&!d.IsWall&&!d.IsImpassable)continue;rows.Add(new{id=$"0x{id:X4}",x,y,z=(int)p.Z});}
  }
  return JsonSerializer.Serialize(new{rows});
 }
}
