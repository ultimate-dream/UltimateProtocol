using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.Json;using Uohd.World;using ClassicUO.Assets;using ClassicUO.Utility;
internal static class ThatchGeometryFixtures
{
 const int U=ShapeGeometry.Unit;static int checks;static readonly List<object> rows=new();
 static ShapePoint P(double x,double y,double z)=>new((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U));
 static void Check(bool value,string name){checks++;rows.Add(new{name,pass=value});if(!value)throw new Exception("FAIL: "+name);}
 internal static void Run(string assets,string data,string output)
 {
  Shapes.Load(data);checks=0;rows.Clear();var files=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();files.Arts.Load();
  foreach(int id in ThatchGenerator.ReviewedIds)
  {
   var g=Shapes.GetGeometry(id);string tag=$"0x{id:X4}";Check(g!=null&&g.Detailed&&g.Source=="thatch-measured-closed-facet-template",tag+" reviewed geometry");Check(g.Parts.Length<=24&&g.Parts.All(p=>(p.Polygon!=null||p.Prism!=null))&&g.Materials.All(m=>m.Collides&&m.Receives&&m.Transmission.Dark),tag+" finite closed opaque colliding facets");
   var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var pixels=art.Pixels.ToArray();int opaque=0,hits=0,fringe=0;
   for(int y=0;y<art.Height;y++)for(int x=0;x<art.Width;x++){if(pixels[y*art.Width+x]>>24==0)continue;opaque++;bool hit=g.TryArtSurface(art.Width,art.Height,x,y,out _);if(hit)hits++;for(int dy=-1;!hit&&dy<=1;dy++)for(int dx=-1;dx<=1;dx++)hit|=g.TryArtSurface(art.Width,art.Height,x+dx,y+dy,out _);if(hit)fringe++;}
   Check((double)hits/opaque>=.98,tag+" >=98% opaque receivers");Check((double)fringe/opaque>=.999,tag+" >=99.9% one-pixel fringe coverage");
   foreach(double x in new[]{2.0,11,20})foreach(double y in new[]{2.0,11,20})
   {
    var above=P(x,y,20);var below=P(x,y,-5);bool ht=g.TrySurface(above,below,out var top),hb=g.TrySurface(below,above,out var bottom);
    Check(ht&&hb&&top.NormalZ>0&&bottom.NormalZ<0&&top.Position.Z>bottom.Position.Z,tag+$" top/bottom signed rays {x},{y}");
    Check(g.Transmission(above,below).Dark&&g.Transmission(below,above).Dark,tag+$" front/back blocking {x},{y}");
    var topIncident=new ShapePoint(top.Position.X,top.Position.Y,top.Position.Z+2);var bottomIncident=new ShapePoint(bottom.Position.X,bottom.Position.Y,bottom.Position.Z-2);
    Check(g.Transmission(above,topIncident).Clear&&g.Transmission(below,topIncident).Dark,tag+$" top incident side {x},{y}");
    Check(g.Transmission(below,bottomIncident).Clear&&g.Transmission(above,bottomIncident).Dark,tag+$" bottom incident side {x},{y}");
    Check(g.SweepBox(above,below,U/4,U/4,U/2,out var down)&&down.NormalZ>0&&down.Position.Z>=top.Position.Z,tag+$" descending box {x},{y}");
    Check(g.SweepBox(below,above,U/4,U/4,U/2,out var up)&&up.NormalZ<0&&up.Position.Z<bottom.Position.Z,tag+$" ascending box {x},{y}");
   }
   double outside=g.Parts.Max(p=>p.X1)+2;Check(!g.SweepBox(P(outside,11,20),P(outside,11,-5),U/4,U/4,U/2,out _)&&g.Transmission(P(outside,11,20),P(outside,11,-5)).Clear,tag+" finite exterior clear");
   bool overhang=false;for(int x=-5;x<28;x++)for(int y=-5;y<28;y++){if(x>=0&&x<=22&&y>=0&&y<=22)continue;if(g.TrySurface(P(x,y,20),P(x,y,-5),out _)){overhang=true;Check(g.SweepBox(P(x,y,20),P(x,y,-5),U/8,U/8,U/4,out _)&&g.Transmission(P(x,y,20),P(x,y,-5)).Dark,tag+" physical optical overhang");goto found;}}found:Check(overhang,tag+" measured overhang exists");
   var from=P(11,11,20);var to=P(11,11,-5);for(int i=0;i<50;i++){g.TrySurface(from,to,out _);g.SweepBox(from,to,U/4,U/4,U/2,out _);g.Transmission(from,to);}long before=GC.GetAllocatedBytesForCurrentThread();for(int i=0;i<1000;i++){g.TrySurface(from,to,out _);g.SweepBox(from,to,U/4,U/4,U/2,out _);g.Transmission(from,to);}Check(GC.GetAllocatedBytesForCurrentThread()==before,tag+" allocation-free queries");
  }
  var a6=Shapes.GetGeometry(0x5A6);var rayTop=P(11+.378*22,11,30);var rayBottom=P(11+.378*22,11,-5);Check(a6.TrySurface(rayTop,rayBottom,out var face)&&face.NormalX==-3&&face.NormalY==0&&face.NormalZ==22,"actual A6 signed slope normal");
  double topWorld=26+(double)face.Position.Z/U;Check(topWorld>33&&topWorld<34,"actual Flash is below A6 top");Check(a6.Transmission(P(11+.378*22,11,30-26),face.Position).Dark&&a6.Transmission(P(11+.378*22,11,30.884-26),face.Position).Dark,"both truncated and fractional Flash below roof are blocked");
  // Read the actual bounded neighbourhood directly from map0, not a cached dump.
  files.Maps.Load();files.Maps.LoadMap(0);var placed=new List<(int id,int x,int y,int z,ShapeGeometry g)>();
  for(int bx=638>>3;bx<=657>>3;bx++)for(int by=2178>>3;by<=2199>>3;by++)
  {
   ref var index=ref files.Maps.GetIndex(0,bx,by);if(index.StaticCount==0)continue;index.StaticFile.Seek((long)index.StaticAddress,SeekOrigin.Begin);
   for(int i=0;i<index.StaticCount;i++){var t=index.StaticFile.Read<StaticsBlock>();if(!ThatchGenerator.ReviewedIds.Contains(t.Color))continue;placed.Add((t.Color,bx*8+t.X,by*8+t.Y,t.Z,Shapes.GetGeometry(t.Color)));}
  }
  Check(placed.Select(p=>p.id).Distinct().Count()==8,"actual map contains all eight reviewed IDs");
  bool World(double x,double y,double z0,double z1)=>placed.Any(p=>p.g.Transmission(P((x-p.x)*22+11,(y-p.y)*22+11,z0-p.z),P((x-p.x)*22+11,(y-p.y)*22+11,z1-p.z)).Dark);
  foreach(var p in placed)
  {
   Check(p.g.TrySurface(P(11,11,20),P(11,11,-5),out _),$"placed center receiver {p.id:X4}@{p.x},{p.y},{p.z}");
   Check(World(p.x,p.y,60,10)&&World(p.x,p.y,10,60),$"placed front/back optical {p.id:X4}@{p.x},{p.y}");
   foreach(var q in placed.Where(q=>q.x==p.x+1&&q.y==p.y||q.x==p.x&&q.y==p.y+1))
   for(int j=-4;j<=4;j++)
   {double x=(p.x+q.x)/2.0+(p.x==q.x?j/11.0:0),y=(p.y+q.y)/2.0+(p.y==q.y?j/11.0:0);Check(World(x,y,60,10)&&World(x,y,10,60),$"placed joined facets {p.x},{p.y} to {q.x},{q.y} sample{j}");}
  }
  Check(placed.Any(p=>p.id==0x5A6&&p.x==650&&p.y==2190&&p.z==26),"actual A6 source placement identity");
  Check(World(650.378,2190,30.884,40)&&World(650.378,2190,30,40),"actual Flash points cannot pass through the roof");
  Check(World(650.378,2190,40,0),"above-roof source cannot illuminate floor vertically through roof");
  File.WriteAllText(output,JsonSerializer.Serialize(new{checks,failures=0,actualA6TopWorld=topWorld,rows},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine($"Thatch geometry: {checks} checks passed; A6 top world Z {topWorld:F6}.");
 }
}
