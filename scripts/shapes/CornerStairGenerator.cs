using System;using System.Collections.Generic;using System.Linq;using Uohd.World;
internal static class CornerStairGenerator
{
 const int U=1024;
 internal sealed record Review(int Id,string Name,string Direction,double Coverage,double IoU,double Fill,double Fringe,int Parts,StairGenerator.Plateau[] Profile);
 internal sealed record Result(StairGenerator.Input Input,ShapeGeometry Geometry,Review Review);
 internal static Result[] RefineAll(IEnumerable<StairGenerator.Result> source)
 {
  var all=source.ToArray();var families=new Dictionary<string,StairGenerator.Plateau[]>();
  foreach(var f in all.Where(r=>r.Geometry.Detailed).GroupBy(r=>(r.Input.Name??"").ToLowerInvariant()))
  {var n=f.FirstOrDefault(r=>r.Geometry.Ascent=="north");var w=f.FirstOrDefault(r=>r.Geometry.Ascent=="west");if(n!=null&&w!=null&&Same(n.Review.Profile,w.Review.Profile))families[f.Key]=n.Review.Profile;}
  var fronts=new List<Result>();
  foreach(var r in all.Where(r=>!r.Geometry.Detailed))
  {var i=r.Input;if(i.Width!=44||i.Height!=65||!families.TryGetValue((i.Name??"").ToLowerInvariant(),out var p))continue;
   if(!Contour(i,p,false)||!Contour(i,p,true))continue;
   var g=Build(i.Structure,"northwest",p);var m=Measure(i,g,p);if(Accept(m))fronts.Add(new(i,g,m));}
  // Hidden rotations require an independently exposed two-axis frontal in the
  // same solid material family. Curved/decorative silhouettes must still pass
  // the strict solid-fill and tangent-fringe bounds at their original anchor.
  var result=new List<Result>(fronts);var valid=fronts.Select(r=>(r.Input.Name??"").ToLowerInvariant()).ToHashSet();
  foreach(var r in all.Where(r=>!r.Geometry.Detailed))
  {var i=r.Input;string name=(i.Name??"").ToLowerInvariant();if(i.Width!=44||i.Height>=65||i.Height<35||!valid.Contains(name)||!families.TryGetValue(name,out var p))continue;
   var choices=new List<Result>();foreach(string dir in new[]{"northeast","southwest","southeast"}){var g=Build(i.Structure,dir,p);var m=Measure(i,g,p);if(Accept(m))choices.Add(new(i,g,m));}if(choices.Count==1)result.Add(choices[0]);}
  return result.OrderBy(r=>r.Input.Id).ToArray();
 }
 static bool Same(StairGenerator.Plateau[] a,StairGenerator.Plateau[] b)=>a.Length==b.Length&&a.Zip(b).All(v=>v.First==v.Second);
 static bool Contour(StairGenerator.Input i,StairGenerator.Plateau[] p,bool mirror)
 {foreach(var step in p)for(int n=step.Begin;n<step.End;n++){int x=mirror?i.Width-1-n:n,y=0;while(y<i.Height&&i.Pixels[y*i.Width+x]>>24==0)y++;double z=(i.Height-44+i.Width/2.0-n-1-y)/4;if(y==i.Height||Math.Abs(z-step.Height/(double)U)>.125)return false;}return true;}
 internal static bool Accept(Review r)=>r.Coverage>=.93&&r.IoU>=.93&&r.Fill>=.98&&r.Fringe>=.995;
 internal static Review Measure(StairGenerator.Input i,ShapeGeometry g,StairGenerator.Plateau[] p)
 {int opaque=0,hits=0,mask=0,fringe=0;for(int y=0;y<i.Height;y++)for(int x=0;x<i.Width;x++){bool a=i.Pixels[y*i.Width+x]>>24!=0,hit=g.TryArtSurface(i.Width,i.Height,x,y,out _);if(a)opaque++;if(hit)mask++;if(a&&hit)hits++;bool near=hit;for(int yy=-1;a&&!near&&yy<=1;yy++)for(int xx=-1;xx<=1;xx++)near|=g.TryArtSurface(i.Width,i.Height,x+xx,y+yy,out _);if(a&&near)fringe++;}return new(i.Id,i.Name,g.Ascent,hits/(double)opaque,hits/(double)(opaque+mask-hits),hits/(double)Math.Max(1,mask),fringe/(double)opaque,g.Parts.Length,p);}
 internal static ShapeGeometry Build(Shapes.Structure s,string direction,StairGenerator.Plateau[] profile)
 {
  var parts=new List<ShapePart>();int inner=0;
  void Rect(int x0,int y0,int x1,int y1,int top)
  {
   bool flipX=direction is "northeast" or "southeast",flipY=direction is "southwest" or "southeast";
   if(flipX){int a=22-x1;x1=22-x0;x0=a;}if(flipY){int a=22-y1;y1=22-y0;y0=a;}
   var prism=new ShapePrism(new[]{new[]{x0*U,y0*U},new[]{x1*U,y0*U},new[]{x1*U,y1*U},new[]{x0*U,y1*U}},new[]{0,0,1,0},new[]{0,0,1,top});
   parts.Add(new(parts.Count+1,0,new[]{x0,y0,0,x1,y1,(top+U-1)/U},ShapeIntervalKind.Solid,true,false,"solid-corner-stair-tread",prism:prism,opticalGroup:1));
  }
  foreach(var p in profile.Reverse()){int outer=22-p.Begin;if(inner==0)Rect(0,0,outer,outer,p.Height);else{Rect(0,inner,inner,outer,p.Height);Rect(inner,0,outer,outer,p.Height);}inner=outer;}
  return new ShapeGeometry("stair-corner-contour-profile","inferred",Shapes.StructureIdentity(s),direction,new[]{new ShapeMaterial("solid-stair",true,true,new(0,0,0))},parts.ToArray());
 }
}
