using System;using System.Linq;using System.Collections.Generic;using System.IO;using System.Text.Json;using ClassicUO.Assets;using Uohd.World;using ClassicUO.Utility;using SixLabors.ImageSharp;using SixLabors.ImageSharp.PixelFormats;
internal static class LowMasonryGeometryFixtures
{
 const int U=1024;static ShapePoint P(double x,double y,double z)=>new((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U));
 internal static void Run(string assets,string data,string output)
 {
  Shapes.Load(data);var files=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();files.Arts.Load();var walls=new List<(int id,LowMasonryGenerator.Fit fit)>();
  foreach(int id in LowMasonryGenerator.ReviewedIds){var fit=LowMasonryGenerator.GenerateOne(files,id);var g=Shapes.GetGeometry(id);if(JsonSerializer.Serialize(GeometryRecordWriter.Version3(fit.Geometry))!=JsonSerializer.Serialize(GeometryRecordWriter.Version3(g)))throw new Exception($"Data/generator masonry mismatch{id:X4}");walls.Add((id,fit with {Geometry=g}));}
  RunCore(files,walls.ToArray(),output);
 }
 internal static void RunCore(UOFileManager files,(int id,LowMasonryGenerator.Fit fit)[] walls,string output)
 {
  var checks=new List<object>();var failures=new List<string>();var evidence=new List<object>();void Check(string name,bool ok,object details=null){checks.Add(new{name,pass=ok,details});if(!ok)failures.Add(name);}
  string artOutput=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output)),"low-masonry-art");Directory.CreateDirectory(artOutput);
  foreach(var wall in walls)
  {
   int id=wall.id;var fit=wall.fit;var g=fit.Geometry;var a=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));int w=a.Width,h=a.Height;var pixels=a.Pixels.ToArray();int opaque=0,hits=0,fringe=0,mask=0,tops=0,xf=0,yf=0;var perFace=new Dictionary<string,ShapeRayHit>();
   using var raw=new Image<Rgba32>(w,h);using var faces=new Image<Rgba32>(w,h);
   for(int y=0;y<h;y++)for(int x=0;x<w;x++)
   {uint p=pixels[y*w+x];raw[x,y]=new((byte)p,(byte)(p>>8),(byte)(p>>16),(byte)(p>>24));bool art=p>>24!=0,hit=g.TryArtSurface(w,h,x,y,out var r);if(art)opaque++;if(hit)mask++;if(art&&hit){hits++;if(r.NormalZ>0)tops++;else if(r.NormalX!=0)xf++;else yf++;string face=r.NormalZ>0?"top":r.NormalX!=0?"X":"Y";perFace[face]=r;}bool near=hit;for(int yy=-1;art&&!near&&yy<=1;yy++)for(int xx=-1;xx<=1;xx++)near|=g.TryArtSurface(w,h,x+xx,y+yy,out _);if(art&&near)fringe++;if(art)faces[x,y]=!hit?new(255,20,70):r.NormalZ>0?new(60,200,220):r.NormalX!=0?new(230,140,50):new(60,100,230);}
   raw.SaveAsPng($"{artOutput}/{id:X4}.png");faces.SaveAsPng($"{artOutput}/{id:X4}-faces.png");
   Check($"{id:X4} fixed-anchor silhouette",fit.IoU>=.98,new{fit.IoU});Check($"{id:X4} receiver coverage and fringe",hits>=opaque*.94&&fringe>=opaque*.995&&hits>=mask*.98,new{opaque,hits,fringe,mask,tops,xf,yf});Check($"{id:X4} broad tops and signed sides",tops>=20&&xf>=20&&yf>=20);
   foreach(var p in perFace)
   {var r=p.Value;int nx=Math.Sign(r.NormalX),ny=Math.Sign(r.NormalY),nz=Math.Sign(r.NormalZ);var outside=new ShapePoint(r.Position.X+nx*10*U,r.Position.Y+ny*10*U,r.Position.Z+nz*10*U);var incident=new ShapePoint(r.Position.X+nx*2,r.Position.Y+ny*2,r.Position.Z+nz*2);var inside=new ShapePoint(r.Position.X-nx*U/4,r.Position.Y-ny*U/4,r.Position.Z-nz*U/4);Check($"{id:X4} {p.Key} incident clear",g.Transmission(outside,incident).Clear);Check($"{id:X4} {p.Key} opposite body dark",g.Transmission(inside,incident).Dark);Check($"{id:X4} {p.Key} physical contact",g.SweepBox(outside,inside,U/32,U/32,U/16,out _));}
   Check($"{id:X4} exterior finite",g.Transmission(P(25,25,20),P(25,25,-2)).Clear);
   var start=P(11,35,9);var end=P(11,22.01,3);for(int n=0;n<2000;n++){g.Transmission(start,end);g.TryArtSurface(w,h,20,40,out _);}long before=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++){g.Transmission(start,end);g.TryArtSurface(w,h,20,40,out _);}long bytes=GC.GetAllocatedBytesForCurrentThread()-before;Check($"{id:X4} zero allocation",bytes==0,new{bytes});
   evidence.Add(new{id=$"0x{id:X4}",fit.Kind,fit.Depth,height=fit.Height/(double)U,fit.IoU,opaque,hits,fringe,mask,perFace});
  }
  var bridge=walls.Single(w=>w.id==0x0063).fit.Geometry;var receiver=P(11,22+2.0/U,3);var front=P(11,55,9);var back=P(11,-11,8);
  Check("0063 bridge south source reaches front",bridge.Transmission(front,receiver).Clear,new{front,receiver});Check("0063 opposite north source blocked",bridge.Transmission(back,receiver).Dark,new{back,receiver});
  var cap=bridge.Parts.Single(p=>p.Role=="masonry-capstone");Check("0063 measured cap height",cap.Prism.Upper[3]==6912&&bridge.TrySurface(P(3.5,17.5,10),P(3.5,17.5,0),out var capHit)&&capHit.Position.Z==6912&&capHit.NormalZ>0);
  var peak=P(11,17.5,6.25+2.0/U);Check("0063 source above cap reaches top",bridge.Transmission(P(11,17.5,9),peak).Clear);
  File.WriteAllText(output,JsonSerializer.Serialize(new{checks=checks.Count,failures,evidence,results=checks},new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));Console.WriteLine($"Wallgeometry {checks.Count} checks,{failures.Count} failures");if(failures.Count>0)throw new Exception(failures[0]);
 }
}
