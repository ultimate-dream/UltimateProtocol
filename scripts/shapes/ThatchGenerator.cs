using System;using System.Collections.Generic;using System.Linq;using Uohd.World;using ClassicUO.Assets;
// A bounded, reviewed topology set. All dimensions other than the tiled 3Z pitch
// and half-Z closed skin are fitted from the current art, never map coordinates.
internal static class ThatchGenerator
{
 internal static readonly int[] ReviewedIds={0x5A4,0x5A5,0x5A6,0x5A7,0x5A8,0x5A9,0x5AA,0x5B1};
 // Plane -X, ridge X, plane +X, plane -Y, ridge Y, plane +Y,
 // reentrant valley and ridge elbow. Topology is ambiguous from silhouette alone;
 // its review also checks translated neighbouring pieces, without local overrides.
 static readonly int[] Kinds={1,4,0,3,5,2,6,10};
 internal readonly record struct P(double X,double Y);
 internal sealed record Measurement(int Kind,double Height,double Pitch,double Thickness,double ContourPadding);
 // Fit one vertical origin for the family. Art controls finite footprints;
 // it cannot independently move a shared slope or ridge off the tiled lattice.
 internal static double Calibrate(UOFileManager files)
 {
  var heights=new List<double>();
  foreach(int id in ReviewedIds)
  {var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var pixels=art.Pixels.ToArray();var envelope=Envelope(pixels,art.Width,art.Height);var fit=Fit(Kinds[Array.IndexOf(ReviewedIds,id)],envelope,art.Width,art.Height);heights.Add(fit.p[0]);}
  heights.Sort();return Math.Round((heights[3]+heights[4])*32)/64;
 }
 static List<P> Envelope(uint[] pixels,int width,int height)
 {var samples=new List<P>();for(int y=0;y<height;y++)for(int x=0;x<width;x++)if(pixels[y*width+x]>>24!=0){samples.Add(new(x,y));samples.Add(new(x+1,y));samples.Add(new(x+1,y+1));samples.Add(new(x,y+1));}return Hull(samples);}
 internal static ShapeGeometry Generate(int id,Shapes.Structure s,uint[] pixels,int width,int height,out Measurement measurement,double familyHeight)
 {
  int index=Array.IndexOf(ReviewedIds,id);if(index<0)throw new ArgumentException("Unreviewed thatch art.");int kind=Kinds[index];
  var envelope=Envelope(pixels,width,height);double H=familyHeight,dx=0,dy=0;
  measurement=new(kind,H,3,.5,1);const double thickness=.5;
  // Circumscribe, rather than filling an arbitrary concave cloth contour. Reviewed
  // thatch has no open holes; eight supporting edges bound its irregular fringe.
  while(envelope.Count>8)
  {
   double best=double.MaxValue;int remove=-1;P intersection=default;
   for(int i=0;i<envelope.Count;i++)
   {
    P a=envelope[(i+envelope.Count-1)%envelope.Count],b=envelope[i],c=envelope[(i+1)%envelope.Count],d=envelope[(i+2)%envelope.Count];
    P v=new(b.X-a.X,b.Y-a.Y),w=new(d.X-c.X,d.Y-c.Y);double cross=v.X*w.Y-v.Y*w.X;if(Math.Abs(cross)<1e-9)continue;
    double t=((c.X-a.X)*w.Y-(c.Y-a.Y)*w.X)/cross;if(t<1-1e-8)continue;P q=new(a.X+t*v.X,a.Y+t*v.Y);double area=Math.Abs((b.X-q.X)*(c.Y-q.Y)-(b.Y-q.Y)*(c.X-q.X))/2;
    if(area<best){best=area;remove=i;intersection=q;}
   }
   if(remove<0)break;envelope[remove]=intersection;envelope.RemoveAt((remove+1)%envelope.Count);
  }
  var rect=new List<P>{new(-11,-11),new(33,-11),new(33,33),new(-11,33)};var domains=new List<List<P>>();
  if(kind<4)domains.Add(rect);
  else if(kind<6){int a=kind==4?1:0,b=1-a;domains.Add(Clip(rect,a,b,11));domains.Add(Clip(rect,-a,-b,-11));}
  else if(kind==6){domains.Add(Clip(rect,1,1,22));domains.Add(Clip(rect,-1,-1,-22));}
  else {var lo=Clip(rect,1,1,22);var hi=Clip(rect,-1,-1,-22);domains.Add(Clip(lo,0,1,11));domains.Add(Clip(lo,0,-1,-11));domains.Add(Clip(hi,1,0,11));domains.Add(Clip(hi,-1,0,-11));}
  var polygons=new List<List<P>>();
  foreach(var domain in domains)
  {
   var a=domain[0];var b=domain[1];var c=domain[2];double za=Field(kind,a),zb=Field(kind,b),zc=Field(kind,c),det=(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
   double sx=((zb-za)*(c.Y-a.Y)-(zc-za)*(b.Y-a.Y))/det,sy=((b.X-a.X)*(zc-za)-(c.X-a.X)*(zb-za))/det,k=H+za-sx*a.X-sy*a.Y;
   var poly=domain;
   for(int i=0;i<envelope.Count;i++)
   {
    P v=envelope[i],w=envelope[(i+1)%envelope.Count];double ex=w.X-v.X,ey=w.Y-v.Y;
    double ax=ey-ex*(1-4*sx),by=-ey-ex*(1-4*sy),maximum=ex*(height-44+dx+dy-4*k-v.Y)-ey*(width/2.0+dx-dy-v.X)+1.0*Math.Sqrt(ex*ex+ey*ey);
    poly=Clip(poly,ax,by,maximum);poly=Clip(poly,ax,by,maximum-4*thickness*ex);if(poly.Count<3)break;
   }
   if(poly.Count<3)continue;
   poly=Hull(poly.Select(p=>{double x=Math.Round(p.X*16/11)*11/16,y=Math.Round(p.Y*16/11)*11/16;if(Math.Abs(p.X+p.Y-22)<1e-6)y=22-x;if(Math.Abs(p.X-p.Y)<1e-6)y=x;return new P(x,y);}));
   if(poly.Count>=3)polygons.Add(poly);
  }
  var parts=new List<ShapePart>();var edges=new Dictionary<(P,P),List<(P,P)>>();
  int[] Vertex(P p,double bottom=0)=>new[]{(int)Math.Round((p.X+dx)*1024),(int)Math.Round((p.Y+dy)*1024),(int)Math.Round((H+Field(kind,p)-bottom)*1024)};
  void Face(IEnumerable<int[]> v,string role)
  {var vertices=v.ToArray();int[] bounds={vertices.Min(p=>p[0]),vertices.Min(p=>p[1]),vertices.Min(p=>p[2]),vertices.Max(p=>p[0]),vertices.Max(p=>p[1]),vertices.Max(p=>p[2])};for(int i=0;i<3;i++){bounds[i]=(int)Math.Floor(bounds[i]/1024.0);bounds[i+3]=(int)Math.Ceiling(bounds[i+3]/1024.0);}parts.Add(new ShapePart(parts.Count+1,0,bounds,ShapeIntervalKind.Solid,false,false,"thatch-"+role,null,null,vertices,1024,false));}
  foreach(var poly in polygons)
  {
   for(int start=1;start<poly.Count-1;start+=6)
   {var facet=new[]{poly[0]}.Concat(poly.Skip(start).Take(Math.Min(7,poly.Count-start))).ToArray();Face(facet.Select(p=>Vertex(p)),"top");Face(facet.Reverse().Select(p=>Vertex(p,thickness)),"underside");}
   for(int i=0;i<poly.Count;i++){var a=poly[i];var b=poly[(i+1)%poly.Count];var key=a.X<b.X||a.X==b.X&&a.Y<b.Y?(a,b):(b,a);if(!edges.TryGetValue(key,out var list))edges[key]=list=new();list.Add((a,b));}
  }
  foreach(var edge in edges.Values){if(edge.Count!=1)continue;var(a,b)=edge[0];Face(new[]{Vertex(a),Vertex(a,thickness),Vertex(b,thickness),Vertex(b)},"edge");}
  return new ShapeGeometry("thatch-measured-closed-facet-template","inferred",Shapes.StructureIdentity(s),"none",new[]{new ShapeMaterial("thatch",true,true,new(0,0,0))},parts.ToArray());
 }
 static double Field(int kind,P p){double u=p.X/22,v=p.Y/22;return kind switch{0=>3*u,1=>3*(1-u),2=>3*v,3=>3*(1-v),4=>3*Math.Min(u,1-u),5=>3*Math.Min(v,1-v),6=>3*Math.Max(u,1-v),10=>3*Math.Min(Math.Min(v,1-u),Math.Max(u,1-v)),_=>throw new ArgumentException()};}
 static (double[] p,double score) Fit(int kind,List<P> envelope,int width,int height)
 {
  const int count=64;var directions=Enumerable.Range(0,count).Select(i=>new P(Math.Cos(i*2*Math.PI/count),Math.Sin(i*2*Math.PI/count))).ToArray();var target=directions.Select(d=>envelope.Max(p=>p.X*d.X+p.Y*d.Y)).ToArray();
  double Cost(double[] p)
  {
   p[5]=-p[4];var points=new List<P>();foreach(double x in new[]{-p[2],11,22+p[2]})foreach(double y in new[]{-p[3],11,22+p[3]})foreach(double bottom in new[]{0,p[1]}){double z=p[0]+Field(kind,new(x,y))-bottom;points.Add(new(width/2.0+x+p[4]-y-p[5],height-44+x+p[4]+y+p[5]-4*z));}
   double result=0;for(int i=0;i<count;i++){var d=directions[i];double error=points.Max(v=>v.X*d.X+v.Y*d.Y)-target[i];result+=2*(Math.Sqrt(1+error*error)-1);}for(int i=2;i<6;i++)result+=p[i]*p[i]*.0036;return result;
  }
  double[] lower={0,.25,-1,-1,-2,-2},upper={12,3,3,3,2,2};double best=double.MaxValue;double[] selected=null;
  foreach(double seed in new[]{4.0,6.0,8.0})
  {
   double[] p={seed,1,.5,.5,0,0};double score=Cost(p);
   foreach(double step in new[]{1.0,.5,.25,.125,.0625,.03125,.015625})
   for(int round=0;round<80;round++)
   {bool improved=false;for(int axis=0;axis<5;axis++){double original=p[axis],chosen=original;foreach(int sign in new[]{-1,1}){p[axis]=Math.Clamp(original+sign*step,lower[axis],upper[axis]);double value=Cost(p);if(value<score-1e-8){score=value;chosen=p[axis];improved=true;}}p[axis]=chosen;}if(!improved)break;}
   if(score<best){best=score;selected=p;}
  }
  selected[5]=-selected[4];return(selected,best/count);
 }
 static List<P> Clip(List<P> poly,double a,double b,double c)
 {var result=new List<P>();for(int i=0;i<poly.Count;i++){P s=poly[i],e=poly[(i+1)%poly.Count];double ds=a*s.X+b*s.Y-c,de=a*e.X+b*e.Y-c;if(ds<=1e-8)result.Add(s);if(ds<0&&de>0||ds>0&&de<0){double t=ds/(ds-de);result.Add(new(s.X+t*(e.X-s.X),s.Y+t*(e.Y-s.Y)));}}return result;}
 static List<P> Hull(IEnumerable<P> source)
 {var points=source.Distinct().OrderBy(p=>p.X).ThenBy(p=>p.Y).ToArray();double Cross(P a,P b,P c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);var lo=new List<P>();var hi=new List<P>();foreach(var p in points){while(lo.Count>=2&&Cross(lo[^2],lo[^1],p)<=1e-8)lo.RemoveAt(lo.Count-1);lo.Add(p);}foreach(var p in points.Reverse()){while(hi.Count>=2&&Cross(hi[^2],hi[^1],p)<=1e-8)hi.RemoveAt(hi.Count-1);hi.Add(p);}return lo.Take(lo.Count-1).Concat(hi.Take(hi.Count-1)).ToList();}
}
