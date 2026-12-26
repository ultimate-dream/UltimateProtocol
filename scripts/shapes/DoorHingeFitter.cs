using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text.Json;using ClassicUO.Assets;
internal static class DoorHingeFitter
{
 const int U=1024;
 internal sealed class Raster
 {
  internal int W,H,Opaque;int[][] Prefix;
  internal Raster(uint[] pixels,int w,int h){W=w;H=h;Prefix=new int[w][];for(int x=0;x<w;x++){Prefix[x]=new int[h+1];for(int y=0;y<h;y++){bool a=pixels[y*w+x]>>24!=0;Opaque+=a?1:0;Prefix[x][y+1]=Prefix[x][y]+(a?1:0);}}}
  internal (int hits,int union,int mask) Count(int[] a)
  {int hits=0,mask=0;double x0=a[0]/(double)U,y0=a[1]/(double)U,x1=a[2]/(double)U,y1=a[3]/(double)U,z=a[4]/(double)U;for(int x=0;x<W;x++){double u=x+.5-W/2.0;if(u<=x0-y1||u>=x1-y0)continue;double low=Math.Max(2*x0-u-4*z,2*y0+u-4*z),high=Math.Min(2*x1-u,2*y1+u);int ya=Math.Max(0,(int)Math.Floor(low+H-44-.5)+1),yb=Math.Min(H-1,(int)Math.Ceiling(high+H-44-.5)-1);if(yb<ya)continue;hits+=Prefix[x][yb+1]-Prefix[x][ya];mask+=yb-ya+1;}return(hits,Opaque+mask-hits,mask);}
 }
 static readonly int[][] Offsets={new[]{-22,22},new[]{22,22},new[]{-22,0},new[]{22,-22},new[]{22,22},new[]{22,-22},new[]{0,0},new[]{0,-22}};
 internal static (int[] closed,int[] open,int[] pivot) Boxes(int facing,int[] a,int top,int length)
 {
  bool alongX=facing<4,high=facing==1||facing==3||facing==4||facing==6,ccw=facing==0||facing==3||facing==4||facing==7;
  var c=alongX?new[]{a[0],a[1],a[0]+length,a[1]+a[2],top}:new[]{a[1],a[0],a[1]+a[2],a[0]+length,top};
  int pl=a[0]+(high?length:0),pt=a[1]+a[3],px=alongX?pl:pt,py=alongX?pt:pl;int x0=int.MaxValue,y0=int.MaxValue,x1=int.MinValue,y1=int.MinValue;
  foreach(int x in new[]{c[0],c[2]})foreach(int y in new[]{c[1],c[3]}){int dx=x-px,dy=y-py,nx=px+(ccw?-dy:dy)-Offsets[facing][0]*U,ny=py+(ccw?dx:-dx)-Offsets[facing][1]*U;x0=Math.Min(x0,nx);x1=Math.Max(x1,nx);y0=Math.Min(y0,ny);y1=Math.Max(y1,ny);}
  return(c,new[]{x0,y0,x1,y1,top},new[]{px,py});
 }
}
