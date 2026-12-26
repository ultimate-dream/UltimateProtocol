using System;using System.Linq;using System.Collections.Generic;using System.IO;using System.Text.Json;using Uohd.World;using ClassicUO.Assets;using ClassicUO.Utility;
internal static class CornerStairGeometryFixtures
{
 const int U=1024;static ShapePoint P(double x,double y,double z)=>new((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U));
 internal static void Run(string assets,string data,string output)
 {
  Shapes.Load(data);var files=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();files.Arts.Load();var ids=new HashSet<int>();
  foreach(string line in File.ReadLines(data)){if(!line.Contains("stair-corner-contour-profile"))continue;using var d=JsonDocument.Parse(line);ids.Add(Convert.ToInt32(d.RootElement.GetProperty("id").GetString(),16));}
  var profile=new[]{new StairGenerator.Plateau(0,7,1536),new StairGenerator.Plateau(7,15,3328),new StairGenerator.Plateau(15,22,5120)};
  var corners=ids.OrderBy(id=>id).Select(id=>{var t=files.TileData.StaticData[id];var a=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var g=Shapes.GetGeometry(id);var i=new StairGenerator.Input(id,Shapes.GetStructure(id),g,t.Name,t.Height,t.Flags,a.Pixels.ToArray(),a.Width,a.Height);return new CornerStairGenerator.Result(i,g,CornerStairGenerator.Measure(i,g,profile));}).ToArray();
  if(corners.Length!=42)throw new Exception("Reviewed square corner definition count changed.");
  string oldLine=File.ReadLines(data).First(line=>line.Contains("\"0x0756\"")&&line.Contains("stair-unreviewed-compatibility"));Shapes.Parse(oldLine,false);var old=Shapes.GetGeometry(0x0756);Shapes.Load(data);
  RunCore(corners,old,output);
 }
 internal static void RunCore(CornerStairGenerator.Result[] corners,ShapeGeometry old,string output)
 {
  var checks=new List<object>();var fails=new List<string>();
  void Check(string n,bool ok,object evidence=null){checks.Add(new{name=n,pass=ok,evidence});if(!ok)fails.Add(n);}
  foreach(var r in corners)
  {
   var g=r.Geometry;string id=r.Input.Id.ToString("X4");bool fx=g.Ascent is "northeast" or "southeast",fy=g.Ascent is "southwest" or "southeast";
   ShapePoint Q(double x,double y,double z)=>P(fx?22-x:x,fy?22-y:y,z);
   Check(id+" five finite solid ring parts",g.Parts.Length==5&&g.Parts.All(p=>p.Prism!=null&&p.Support&&p.OpticalGroup==1));
   foreach(var t in new[]{new[]{3.0,3,5},new[]{11.0,3,3.25},new[]{3.0,11,3.25},new[]{19.0,3,1.5},new[]{3.0,19,1.5},new[]{11.0,11,3.25},new[]{19.0,19,1.5}})
   {
    var a=Q(t[0],t[1],10);var b=Q(t[0],t[1],-2);bool hit=g.TrySurface(a,b,out var top),under=g.TrySurface(b,a,out var bot);string tag=id+$" tread{t[0]},{t[1]}";
    Check(tag+" signed exact height",hit&&top.Position.Z==(int)(t[2]*U)&&top.NormalZ>0&&top.NormalX==0&&top.NormalY==0);
    Check(tag+" underside",under&&bot.Position.Z==0&&bot.NormalZ<0);
    var incident=new ShapePoint(top.Position.X,top.Position.Y,top.Position.Z+2);Check(tag+" upper source clear",g.Transmission(a,incident).Clear);Check(tag+" lower source blocked",g.Transmission(b,incident).Dark);
    Check(tag+" support",g.TrySupport(a.X,a.Y,0,6*U,0,8*U,0,out var support)&&support.Position.Z==top.Position.Z&&support.NormalZ>0);
    Check(tag+" limited step",!g.TrySupport(a.X,a.Y,0,U,0,8*U,0,out _));
    Check(tag+" physical sweep",g.SweepBox(a,b,U/8,U/8,U/4,out var sweep)&&sweep.NormalZ>0);
   }
   foreach(var riser in new[]{new[]{7.0,3,4,0},new[]{15.0,3,2.5,0},new[]{3.0,7,4,1},new[]{3.0,15,2.5,1}})
   {
    bool axisY=riser[3]>0;double x=riser[0],y=riser[1],z=riser[2];var a=axisY?Q(x,y+3,z):Q(x+3,y,z);var b=axisY?Q(x,y-.25,z):Q(x-.25,y,z);bool hit=g.TrySurface(a,b,out var h);int nx=axisY?0:fx?-1:1,ny=axisY?(fy?-1:1):0;
    string tag=id+$" riser{x},{y}";Check(tag+" signed plane",hit&&h.NormalX==nx&&h.NormalY==ny&&h.NormalZ==0);Check(tag+" crossing opaque",g.Transmission(a,b).Dark);Check(tag+" incident clear",g.Transmission(a,new(h.Position.X+nx*2,h.Position.Y+ny*2,h.Position.Z)).Clear);Check(tag+" body collision",g.SweepBox(a,b,U/16,U/16,U/8,out _));
   }
   Check(id+" empty volume above low corner",g.Transmission(Q(30,3,3),Q(18,3,3)).Clear);
   Check(id+" finite footprint",g.Transmission(P(24,24,8),P(24,24,-2)).Clear&&!g.SweepBox(P(24,24,8),P(24,24,-2),U/4,U/4,U/4,out _));
   var start=Q(30,3,3);var end=Q(18,3,3);for(int n=0;n<2000;n++){g.Transmission(start,end);g.TrySurface(start,end,out _);g.SweepBox(start,end,U/16,U/16,U/8,out _);}long before=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++){g.Transmission(start,end);g.TrySurface(start,end,out _);g.SweepBox(start,end,U/16,U/16,U/8,out _);}long bytes=GC.GetAllocatedBytesForCurrentThread()-before;Check(id+" zero allocation",bytes==0,new{bytes});
  }
  var corner=corners.Single(r=>r.Input.Id==0x0756);var straight=Shapes.GetGeometry(0x0752);var source=P(11,55,7);var target=P(19,-3,1.5+2.0/U);var sourceForNorth=new ShapePoint(source.X,source.Y+22*U,source.Z);var targetForNorth=new ShapePoint(target.X,target.Y+22*U,target.Z);
  Check("1462_1731 actual source old0756 false shadow",old.Transmission(source,target).Dark,new{source,target});
  Check("1462_1731 corrected corner clears regular0752 tread",corner.Geometry.Transmission(source,target).Clear&&straight.Transmission(sourceForNorth,targetForNorth).Clear,new{source,target,sourceWorld=new[]{32164,38082,8},targetWorld=new[]{32172.0,38024,2.5+2.0/U}});
  var joins=new List<object>();foreach(double x in new[]{3.0,11,19}){double z=x<7?5:x<15?3.25:1.5;var a=P(x,-2,z+.25);var b=P(x,2,z+.25);Check("corner north join clear "+x,corner.Geometry.Transmission(a,b).Clear&&straight.Transmission(new(a.X,a.Y+22*U,a.Z),new(b.X,b.Y+22*U,b.Z)).Clear);var low=P(x,-2,z-.25);var lowEnd=P(x,2,z-.25);Check("corner north join solid "+x,corner.Geometry.Transmission(low,lowEnd).Dark&&straight.Transmission(new(low.X,low.Y+22*U,low.Z),new(lowEnd.X,lowEnd.Y+22*U,lowEnd.Z)).Dark);}
  foreach(int id in new[]{0x03EE,0x0717,0x0759,0x075A,0x075B,0x075C,0x075D,0x77FB,0x77FC,0x77FD,0x77FE})Check($"unvalidated{id:X4} unchanged",!corners.Any(r=>r.Input.Id==id));
  File.WriteAllText(output,JsonSerializer.Serialize(new{checks=checks.Count,failures=fails,results=checks},new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));Console.WriteLine($"Regressiongeometry {checks.Count} checks,{fails.Count} failures");if(fails.Count>0)throw new Exception(fails[0]);
 }
}
