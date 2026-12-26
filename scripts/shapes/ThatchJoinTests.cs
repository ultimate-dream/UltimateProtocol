using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.Json;using ClassicUO.Assets;using Uohd.World;
internal static class ThatchJoinTests
{
 const int U=ShapeGeometry.Unit;
 static ShapePoint P(double x,double y,double z)=>new((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U));
 readonly record struct Placed(int Id,int X,int Y,int Z,ShapeGeometry G);
 static ShapePoint Local(ShapePoint p,Placed a)=>new(p.X-(a.X*22-11)*U,p.Y-(a.Y*22-11)*U,p.Z-a.Z*U);
 static ShapePoint World(ShapePoint p,Placed a)=>new(p.X+(a.X*22-11)*U,p.Y+(a.Y*22-11)*U,p.Z+a.Z*U);
 internal static void Run(string assets,string path,string output)
 {var files=new UOFileManager((ClassicUO.Utility.ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();files.Arts.Load();Run(files,path,output);}
 internal static void Run(UOFileManager files,string path,string output)
 {
  Shapes.Load(path);var all=new List<Placed>();files.Maps.Load();files.Maps.LoadMap(0);
  for(int bx=638>>3;bx<=657>>3;bx++)for(int by=2178>>3;by<=2199>>3;by++)
  {ref var idx=ref files.Maps.GetIndex(0,bx,by);if(idx.StaticCount==0)continue;idx.StaticFile.Seek((long)idx.StaticAddress,SeekOrigin.Begin);for(int i=0;i<idx.StaticCount;i++){var t=idx.StaticFile.Read<StaticsBlock>();if(ThatchGenerator.ReviewedIds.Contains(t.Color))all.Add(new(t.Color,bx*8+t.X,by*8+t.Y,t.Z,Shapes.GetGeometry(t.Color)));}}
  var checks=new List<object>();var failures=new List<string>();int coplanar=0,grazing=0;
  void Check(string name,bool pass,object evidence=null){checks.Add(new{name,pass,evidence});if(!pass)failures.Add(name);}
  bool Hit(Placed p,ShapePoint w,out ShapeRayHit h){return p.G.TrySurface(Local(new(w.X,w.Y,80*U),p),Local(new(w.X,w.Y,0),p),out h);}
  bool Same(ShapeRayHit a,ShapeRayHit b)=>a.NormalX==b.NormalX&&a.NormalY==b.NormalY&&a.NormalZ==b.NormalZ;
  foreach(var a in all)foreach(var b in all.Where(q=>q.X==a.X+1&&q.Y==a.Y||q.X==a.X&&q.Y==a.Y+1))
  for(int j=-4;j<=4;j++)
  {
   bool dx=b.X!=a.X;var seam=P((a.X+b.X)*11+(dx?0:j*2),(a.Y+b.Y)*11+(dx?j*2:0),0);
   if(!Hit(a,seam,out var ah)||!Hit(b,seam,out var bh)||!Same(ah,bh))continue;
   coplanar++;int az=World(ah.Position,a).Z,bz=World(bh.Position,b).Z;
   Check($"coplanar {a.X},{a.Y} {b.X},{b.Y} #{j}",az==bz,new{a=$"{a.Id:X4}",b=$"{b.Id:X4}",differenceFixed=bz-az});
   var start=new ShapePoint(seam.X-(dx?2*U:0),seam.Y-(dx?0:2*U),0);var end=new ShapePoint(seam.X+(dx?2*U:0),seam.Y+(dx?0:2*U),0);
   if(!Hit(a,start,out var h0)||!Hit(b,end,out var h1)||!Same(h0,h1)||!Same(h0,ah))continue;
   int z0=World(h0.Position,a).Z,z1=World(h1.Position,b).Z;
   foreach(int side in new[]{1,-1})
   {
    // The shared closed skin is half a Z thick. Probe just outside each face,
    // well below the old1/32Z mismatch, in both travel directions.
    var s=new ShapePoint(start.X,start.Y,z0+(side>0?U/64:-U/2-U/64));var e=new ShapePoint(end.X,end.Y,z1+(side>0?U/64:-U/2-U/64));
    bool clear=a.G.Transmission(Local(s,a),Local(e,a)).Clear&&b.G.Transmission(Local(s,b),Local(e,b)).Clear&&a.G.Transmission(Local(e,a),Local(s,a)).Clear&&b.G.Transmission(Local(e,b),Local(s,b)).Clear;
    grazing++;Check($"grazing {a.X},{a.Y} {b.X},{b.Y} #{j} side{side}",clear);
   }
  }
  var ridge=all.Single(p=>p.Id==0x5A5&&p.X==652&&p.Y==2190);var slope=all.Single(p=>p.Id==0x5A6&&p.X==651&&p.Y==2190);
  var source=P(14314.63,48180,34.631);
  foreach(double y in new[]{48176.066,48175.234})
  {var target=P(14331.724,y,36.62446);Check("reported canonical ray "+y,ridge.G.Transmission(Local(source,ridge),Local(target,ridge)).Clear);}
  Check("new exact opaque receiver",slope.G.TryArtSurface(48,63,38,15,out var receiver));
  var wp=World(receiver.Position,slope);var biased=new ShapePoint(wp.X-9,wp.Y,wp.Z+9);
  Check("updated exact receiver reaches source",ridge.G.Transmission(Local(source,ridge),Local(biased,ridge)).Clear&&slope.G.Transmission(Local(source,slope),Local(biased,slope)).Clear,new{receiver,worldReceiver=wp,biased});
  Check("actual ridge body still blocks",ridge.G.Transmission(P(11,11,20),P(11,11,0)).Dark);
  File.WriteAllText(output,JsonSerializer.Serialize(new{checks=checks.Count,coplanar,grazing,failures=failures.Count,failed=failures,results=checks},new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));Console.WriteLine($"Join tests: {coplanar} coplanar overlaps, {grazing} grazing paths, {failures.Count} failures.");if(failures.Count>0)throw new Exception("Join validation failed: "+failures[0]);
 }
}
