using System;using System.Linq;using System.Collections.Generic;using Uohd.World;
// Offline finite opaque door art-proxy fitter. Z=0 is the placed physical leaf base;
// hidden thickness and rear face remain inferred. No legacy footprint is changed.
internal static class DoorArtFitter
{
 const int U=1024;
 internal sealed record Fit(ShapeGeometry Geometry,int[] Box,double IoU,int Opaque,int Hits,int Mask);
 internal static Fit FitOne(Shapes.Structure s,uint[] pixels,int w,int h)
 {
  bool alongX=s.Facing=="south"||s.Facing=="north";int opaque=0,minX=w,maxX=-1,minY=h,maxY=-1;var prefix=new int[w][];
  for(int x=0;x<w;x++){prefix[x]=new int[h+1];for(int y=0;y<h;y++){bool a=pixels[y*w+x]>>24!=0;prefix[x][y+1]=prefix[x][y]+(a?1:0);if(a){opaque++;minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);}}}
  double uc=(minX+maxX+1-w)/2.0,vc=(minY+maxY+1)/2.0-(h-44);int estimatedTop=(int)Math.Round(((maxY-minY+1)-(maxX-minX+1))/4.0*U);
  (int hits,int mask) Count(int[] box)
  {
   int hits=0,mask=0;double x0=box[0]/(double)U,y0=box[1]/(double)U,x1=box[2]/(double)U,y1=box[3]/(double)U,z=box[4]/(double)U;
   for(int x=0;x<w;x++){double u=x+.5-w/2.0;if(u<=x0-y1||u>=x1-y0)continue;double low=Math.Max(2*x0-u-4*z,2*y0+u-4*z),high=Math.Min(2*x1-u,2*y1+u);int ya=Math.Max(0,(int)Math.Floor(low+h-44-.5)+1),yb=Math.Min(h-1,(int)Math.Ceiling(high+h-44-.5)-1);if(yb<ya)continue;hits+=prefix[x][yb+1]-prefix[x][ya];mask+=yb-ya+1;}return(hits,mask);
  }
  bool Valid(int[] a){int length=alongX?a[2]-a[0]:a[3]-a[1],depth=alongX?a[3]-a[1]:a[2]-a[0];return a[0]>=-44*U&&a[1]>=-44*U&&a[2]<=66*U&&a[3]<=66*U&&length>=19*U&&length<=24*U&&depth>=U/2&&depth<=7*U&&a[4]>=17*U&&a[4]<=23*U;}
  double Score(int[] a){if(!Valid(a))return -1;var c=Count(a);return c.hits/(double)(opaque+c.mask-c.hits);}
  int[] best=null;double bestScore=-1;int bestHits=0,bestMask=0;
  foreach(int length in new[]{21,22,23})foreach(int depth in new[]{2,3,4,5})foreach(int dh in new[]{-U/4,0,U/4})
  {
   int top=estimatedTop+dh;double xm=(vc+2*top/(double)U+uc)/2,ym=(vc+2*top/(double)U-uc)/2;int Q(double v)=>(int)Math.Round(v*4)*U/4;
   var a=new[]{Q(xm-(alongX?length:depth)/2.0),Q(ym-(alongX?depth:length)/2.0),Q(xm+(alongX?length:depth)/2.0),Q(ym+(alongX?depth:length)/2.0),top};double score=Score(a);
   foreach(int step in new[]{U,U/2,U/4,U/8})
   {
    bool changed;int rounds=0;do{changed=false;for(int axis=0;axis<5;axis++)foreach(int sign in new[]{-1,1}){var b=(int[])a.Clone();b[axis]+=step*sign;double v=Score(b);if(v>score){a=b;score=v;changed=true;}}
     // Translate the whole footprint, keeping its measured thickness/length.
     foreach(var delta in new[]{new[]{step,0},new[]{-step,0},new[]{0,step},new[]{0,-step}}){var b=(int[])a.Clone();b[0]+=delta[0];b[2]+=delta[0];b[1]+=delta[1];b[3]+=delta[1];double v=Score(b);if(v>score){a=b;score=v;changed=true;}}
    }while(changed&&++rounds<100);
   }
   var count=Count(a);if(score>bestScore||score==bestScore&&count.hits>bestHits){best=a;bestScore=score;bestHits=count.hits;bestMask=count.mask;}
  }
  var p=new ShapePrism(new[]{new[]{best[0],best[1]},new[]{best[2],best[1]},new[]{best[2],best[3]},new[]{best[0],best[3]}},new[]{0,0,1,0},new[]{0,0,1,best[4]});int Floor(int a)=>(int)Math.Floor(a/(double)U);int Ceil(int a)=>(int)Math.Ceiling(a/(double)U);
  var g=new ShapeGeometry("door-leaf-finite-rational-profile","inferred",Shapes.StructureIdentity(s),"none",new[]{new ShapeMaterial("opaque-door-leaf",true,true,new(0,0,0))},new[]{new ShapePart(1,0,new[]{Floor(best[0]),Floor(best[1]),0,Ceil(best[2]),Ceil(best[3]),Ceil(best[4])},ShapeIntervalKind.Solid,false,false,"door-leaf",prism:p)});
  return new(g,best,bestScore,opaque,bestHits,bestMask);
 }
}
