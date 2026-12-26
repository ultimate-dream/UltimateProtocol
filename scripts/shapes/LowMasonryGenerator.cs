using System;using System.Collections.Generic;using System.Linq;using System.Text.Json;using ClassicUO.Assets;using Uohd.World;
internal static class LowMasonryGenerator
{
 const int U=1024;
 internal sealed record Fit(string Kind,double Depth,int Height,double IoU,ShapeGeometry Geometry);
 internal static readonly int[] ReviewedIds={0x0060,0x0061,0x0062,0x0063,0x0064};
 internal static Fit GenerateOne(UOFileManager files,int id)
 {
  var s=Shapes.GetStructure(id);var tile=files.TileData.StaticData[id];
  if(s==null||(tile.Name??"").Trim().ToLowerInvariant()!="stone wall"||(tile.Flags&TileFlag.Wall)==0||(tile.Flags&(TileFlag.Door|TileFlag.Window))!=0||s.Apertures.Count!=0)throw new InvalidOperationException("Unreviewed low masonry family member.");
  var a=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var pixels=a.Pixels.ToArray();
  int first=a.Width,last=-1;for(int y=0;y<a.Height;y++)for(int x=0;x<a.Width;x++)if(pixels[y*a.Width+x]>>24!=0){first=Math.Min(first,x);last=Math.Max(last,x);}
  var fit=last-first+1<=22?FitPost(s,pixels,a.Width,a.Height):GeometryGenerator.IsCornerMask(s.Cells)?FitCorner(s,pixels,a.Width,a.Height):FitStrip(s,pixels,a.Width,a.Height);
  if(fit.Kind=="strip"&&fit.IoU<.999)fit=FitCap(s,fit,pixels,a.Width,a.Height);
  if(fit.IoU<.98)throw new InvalidOperationException("Reviewed low masonry fit changed.");return fit;
 }
 internal static IEnumerable<string> Generate(UOFileManager files)
 {foreach(int id in ReviewedIds){var fit=GenerateOne(files,id);GeometryGenerator.Report.Add(new{id=$"0x{id:X4}",status="low-masonry-refinement",fit.Kind,fit.Depth,height=fit.Height/(double)U,fit.IoU});yield return JsonSerializer.Serialize(new{id=$"0x{id:X4}",geometry=GeometryRecordWriter.Version3(fit.Geometry)});}}
 internal static Fit FitStrip(Shapes.Structure s,uint[] pixels,int w,int h,int low=4*U,int high=16*U,int depthStep=U,bool receiverTieBreak=false)
 {
  if(s==null||s.Facing is not ("south" or "east"))return null;
  Fit best=null;int bestReceivers=-1;
  for(int depth=U;depth<=14*U;depth+=depthStep)for(int z=low;z<=high;z+=U/4)
  {
   bool y=s.Facing=="south";var g=Box(s,y?0:22*U-depth,y?22*U-depth:0,22*U,22*U,z,"masonry-wall-rational-profile");
   double score=Score(g.Parts[0].Prism,pixels,w,h);if(best!=null&&score<best.IoU)continue;
   int receivers=0;if(receiverTieBreak)for(int y0=0;y0<h;y0++)for(int x0=0;x0<w;x0++)if(pixels[y0*w+x0]>>24!=0&&g.TryArtSurface(w,h,x0,y0,out _))receivers++;
   if(best==null||score>best.IoU||receiverTieBreak&&score==best.IoU&&receivers>bestReceivers){best=new("strip",depth/(double)U,z,score,g);bestReceivers=receivers;}
  }
  return best;
 }
 internal static Fit FitPost(Shapes.Structure s,uint[] pixels,int w,int h,int low=4*U,int high=16*U)
 {
  Fit best=null;for(int d=1;d<=14;d++)for(int z=low;z<=high;z+=U/4){var g=Box(s,(22-d)*U,(22-d)*U,22*U,22*U,z,"masonry-post-rational-profile");double score=Score(g.Parts[0].Prism,pixels,w,h);if(best==null||score>best.IoU)best=new("post",d,z,score,g);}return best;
 }
 internal static Fit FitCorner(Shapes.Structure s,uint[] pixels,int w,int h,int low=4*U,int high=16*U)
 {
  Fit best=null;for(int d=1;d<=14;d++)for(int z=low;z<=high;z+=U/4){var a=Box(s,0,(22-d)*U,22*U,22*U,z,"probe");var b=Box(s,(22-d)*U,0,22*U,(22-d)*U,z,"probe");var parts=new[]{a.Parts[0],new ShapePart(2,0,new[]{22-d,0,0,22,22-d,(z+U-1)/U},ShapeIntervalKind.LowWall,false,false,"masonry-body",prism:b.Parts[0].Prism,opticalGroup:1)};var g=new ShapeGeometry("masonry-corner-rational-profile","inferred",Shapes.StructureIdentity(s),"none",a.Materials,parts);double score=Score(parts.Select(p=>p.Prism).ToArray(),pixels,w,h);if(best==null||score>best.IoU)best=new("corner",d,z,score,g);}return best;
 }
 internal static Fit FitCap(Shapes.Structure s,Fit body,uint[] pixels,int w,int h)
 {
  var best=body;var main=body.Geometry.Parts[0];bool alongY=s.Facing=="east";
  for(int start=-2;start<=0;start++)for(int length=7;length<=11;length++)for(int inset=0;inset<=2;inset++)for(int rise=U/4;rise<=U;rise+=U/4)
  {
   int x0=alongY?main.X0*U+inset*U:start*U,y0=alongY?start*U:main.Y0*U+inset*U;
   int x1=alongY?main.X1*U-inset*U:(start+length)*U,y1=alongY?(start+length)*U:main.Y1*U-inset*U;if(x0>=x1||y0>=y1)continue;
   var pr=new ShapePrism(new[]{new[]{x0,y0},new[]{x1,y0},new[]{x1,y1},new[]{x0,y1}},new[]{0,0,1,body.Height},new[]{0,0,1,body.Height+rise});
   var cap=new ShapePart(2,0,new[]{(int)Math.Floor(x0/(double)U),(int)Math.Floor(y0/(double)U),body.Height/U,(x1+U-1)/U,(y1+U-1)/U,(body.Height+rise+U-1)/U},ShapeIntervalKind.LowWall,false,false,"masonry-capstone",prism:pr,opticalGroup:1);
   var g=new ShapeGeometry("masonry-capped-wall-rational-profile","inferred",Shapes.StructureIdentity(s),"none",body.Geometry.Materials,new[]{main,cap});double score=Score(g.Parts.Select(p=>p.Prism).ToArray(),pixels,w,h);if(score>best.IoU)best=new("capped-strip",body.Depth,body.Height,score,g);
  }
  return best;
 }
 internal static ShapeGeometry Box(Shapes.Structure s,int x0,int y0,int x1,int y1,int top,string source)
 {
  var prism=new ShapePrism(new[]{new[]{x0,y0},new[]{x1,y0},new[]{x1,y1},new[]{x0,y1}},new[]{0,0,1,0},new[]{0,0,1,top});
  return new(source,"inferred",Shapes.StructureIdentity(s),"none",new[]{new ShapeMaterial("opaque",true,true,new(0,0,0))},new[]{new ShapePart(1,0,new[]{x0/U,y0/U,0,(x1+U-1)/U,(y1+U-1)/U,(top+U-1)/U},ShapeIntervalKind.LowWall,false,false,"masonry-body",prism:prism,opticalGroup:1)});
 }
 // Rank the finite convex projected solid; API receivers are validated separately.
 static double Score(ShapePrism p,uint[] pixels,int w,int h)=>Score(new[]{p},pixels,w,h);
 static double Score(ShapePrism[] prisms,uint[] pixels,int w,int h)
 {
  var hulls=new List<List<(double x,double y)>>();
  foreach(var p in prisms){
  var points=p.Vertices.Select(v=>(x:w/2.0+(v.X-v.Y)/(double)U,y:h-44+(v.X+v.Y-4.0*v.Z)/U)).Distinct().OrderBy(v=>v.x).ThenBy(v=>v.y).ToArray();
  double Cross((double x,double y)a,(double x,double y)b,(double x,double y)c)=>(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
  var hull=new List<(double x,double y)>();foreach(var v in points){while(hull.Count>=2&&Cross(hull[^2],hull[^1],v)<=0)hull.RemoveAt(hull.Count-1);hull.Add(v);}int lower=hull.Count;for(int n=points.Length-2;n>=0;n--){var v=points[n];while(hull.Count>lower&&Cross(hull[^2],hull[^1],v)<=0)hull.RemoveAt(hull.Count-1);hull.Add(v);}hull.RemoveAt(hull.Count-1);hulls.Add(hull);}
  double Edge((double x,double y)a,(double x,double y)b,(double x,double y)c)=>(b.x-a.x)*(c.y-a.y)-(b.y-a.y)*(c.x-a.x);
  int hits=0,union=0;for(int y=0;y<h;y++)for(int x=0;x<w;x++){bool inside=false;foreach(var hull in hulls){bool one=true;for(int n=0;n<hull.Count;n++)if(Edge(hull[n],hull[(n+1)%hull.Count],(x+.5,y+.5))<0){one=false;break;}inside|=one;if(inside)break;}bool actual=pixels[y*w+x]>>24!=0;if(inside&&actual)hits++;if(inside||actual)union++;}return hits/(double)union;
 }
}
