using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.World;

internal static class TentGenerator
{
    internal const int Scale=16;
    private static readonly JsonSerializerOptions Json=new() {DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,WriteIndented=false};
    internal static readonly ShapeMaterial Canvas=new("tent-canvas",true,true,new(32,32,32),64);
    internal static readonly ShapeMaterial Wood=new("wood",true,true,new(0,0,0));
    internal readonly record struct Point(int X,int Y);

    internal static readonly int[] ReviewedIds=Enumerable.Range(0x368,8).ToArray();

    internal static ShapeGeometry GenerateWall(Shapes.Structure structure,uint[] pixels,int width,int height)
    {
        var parts=new List<ShapePart>();
        var gray=new List<Point>();
        for(int y=0;y<height;y++) { for(int x=0;x<width;x++)
        {
            uint p=pixels[y*width+x];int r=(int)(p&255),g=(int)(p>>8&255),b=(int)(p>>16&255);
            if(p>>24!=0&&Math.Abs(r-g)<12&&Math.Abs(g-b)<12) { gray.Add(new(x,y)); }
        } }
        if(gray.Count>=100)
        {
            var remaining=new HashSet<Point>(gray);var groups=new List<List<Point>>();
            while(remaining.Count>0)
            {
                var group=new List<Point>();var pending=new Queue<Point>();var first=remaining.First();remaining.Remove(first);pending.Enqueue(first);
                while(pending.Count>0)
                { var p=pending.Dequeue();group.Add(p);foreach(var next in new[] {new Point(p.X-1,p.Y),new Point(p.X+1,p.Y),new Point(p.X,p.Y-1),new Point(p.X,p.Y+1)})
                    { if(remaining.Remove(next)) { pending.Enqueue(next); } } }
                groups.Add(group);
            }
            gray=groups.Where(g=>g.Count>=100).SelectMany(g=>g).ToList();
        }
        if(gray.Count>=100)
        {
            var expanded=new HashSet<Point>(gray);
            foreach(var p in gray) { for(int dy=-1;dy<=1;dy++) { for(int dx=-1;dx<=1;dx++)
            { int x=p.X+dx,y=p.Y+dy;if(x>=0&&x<width&&y>=0&&y<height&&pixels[y*width+x]>>24!=0) { expanded.Add(new(x,y)); } } } }
            gray=expanded.ToList();
        }
        // A pole's few gray highlights must not become a separate canvas panel.
        if(gray.Count>=100)
        {
            int min=gray.Min(p=>p.X),max=gray.Max(p=>p.X);
            if(max-min+1<width*0.7)
            {
                bool xAxis=(min+max)>width;
                AddCanvas(gray,xAxis,0,"vertical-canvas");
            }
            else
            {
                int left=gray.Where(p=>p.X<=min+2).Min(p=>p.Y),right=gray.Where(p=>p.X>=max-2).Min(p=>p.Y);
                if(Math.Abs(left-right)<8)
                { AddRuled(gray.Where(p=>p.X<width/2).ToList(),false,true,"fold-y-canvas");AddRuled(gray.Where(p=>p.X>=width/2).ToList(),true,true,"fold-x-canvas"); }
                else { AddRuled(gray,right>left,false,"leaning-canvas"); }
            }
        }
        var pole=FitPole(pixels,width,height,structure?.Top??20,parts.Count+1);
        if(pole!=null) { parts.Add(pole); }
        if(parts.Count==0) { throw new Exception("No tent panel or pole fitted."); }
        return new ShapeGeometry("tent-canvas-sheet-template","inferred",Shapes.StructureIdentity(structure),"none",new[] {Canvas,Wood},parts.ToArray());

        void AddRuled(List<Point> samples,bool xAxis,bool fold,string role)
        {
            // Recover the bowed depth profile from the uncut side of a tile-wide
            // panel. The same profile joins translated neighbours exactly.
            var rows=samples.GroupBy(p=>p.Y).OrderBy(r=>r.Key);
            var profile=new List<(double z,double depth)>();
            foreach(var row in rows)
            {
                double px=fold?(xAxis?width-row.Max(p=>p.X)-0.5:row.Min(p=>p.X)+0.5):(xAxis?width-row.Min(p=>p.X)-0.5:row.Max(p=>p.X)+0.5);
                double along=fold?0:22;
                double depth=width/2.0+along-px;
                double z=(height-44+along+depth-row.Key-0.5)/4;
                if(depth>=0&&depth<=22&&z>=0&&z<=20) { profile.Add((z,depth)); }
            }
            var bins=profile.GroupBy(p=>(int)Math.Round(p.z)).OrderBy(g=>g.Key).Select(g=>(z:(double)g.Key,depth:g.Select(p=>p.depth).OrderBy(v=>v).ElementAt(g.Count()/2))).ToList();
            if(bins.Count<3) { throw new Exception("Insufficient canvas profile evidence."); }
            bins[0]=(0,22);bins[^1]=(20,Math.Max(0,bins[^1].depth));
            var knots=new SortedSet<int> {0,bins.Count-1};
            while(knots.Count<10)
            {
                double worst=0.7;int index=-1;var order=knots.ToArray();
                for(int k=0;k+1<order.Length;k++) { int a=order[k],b=order[k+1];for(int i=a+1;i<b;i++)
                { double t=(bins[i].z-bins[a].z)/(bins[b].z-bins[a].z),error=Math.Abs(bins[i].depth-(bins[a].depth+(bins[b].depth-bins[a].depth)*t));if(error>worst) { worst=error;index=i; } } }
                if(index<0) { break; }knots.Add(index);
            }
            var selected=knots.Select(i=>bins[i]).ToArray();
            // Short end triangles have only a diagonal upper cut; full panels
            // occupy the complete along span at each profile height.
            bool corner=!fold&&height<110;
            for(int i=0;i+1<selected.Length;i++)
            {
                var a=selected[i];var b=selected[i+1];
                int az=(int)Math.Round(a.z*Scale),bz=(int)Math.Round(b.z*Scale),ad=(int)Math.Round(a.depth*Scale),bd=(int)Math.Round(b.depth*Scale);
                int amin=corner?(int)Math.Round(22*a.z/20*Scale):0,bmin=corner?(int)Math.Round(22*b.z/20*Scale):0;
                int amax=fold?ad:22*Scale,bmax=fold?bd:22*Scale;
                int[][] vertices=xAxis?new[] {new[] {ad,amin,az},new[] {ad,amax,az},new[] {bd,bmax,bz},new[] {bd,bmin,bz}}
                    :new[] {new[] {amin,ad,az},new[] {amax,ad,az},new[] {bmax,bd,bz},new[] {bmin,bd,bz}};
                vertices=vertices.DistinctBy(v=>(v[0],v[1],v[2])).ToArray();if(vertices.Length<3) { continue; }
                if(!corner&&!fold)
                { parts.Add(Polygon(parts.Count+1,0,vertices,role,Scale));continue; }
                foreach(var clipped in ClipToContour(vertices,samples,width,height,xAxis,ad,bd,az,bz))
                { parts.Add(Polygon(parts.Count+1,0,clipped,role,128)); }
            }
        }

        void AddCanvas(List<Point> samples,bool xAxis,int lean,string role)
        {
            // Finite coplanar trapezoids follow concave cutouts with continuous normals.
            // No opaque volume or voxel side faces are introduced at their joins.
            var rows=samples.GroupBy(p=>p.Y).OrderBy(r=>r.Key).Select(r=>(y:r.Key+0.5,left:(double)r.Min(p=>p.X),right:r.Max(p=>p.X)+1.0)).ToList();
            var knots=new SortedSet<int> {0,rows.Count-1};
            while(knots.Count<20)
            {
                double worst=0.8;int index=-1;var ordered=knots.ToArray();
                for(int k=0;k+1<ordered.Length;k++)
                {
                    int a=ordered[k],b=ordered[k+1];
                    for(int i=a+1;i<b;i++)
                    { double t=(rows[i].y-rows[a].y)/(rows[b].y-rows[a].y);
                        double error=Math.Max(Math.Abs(rows[i].left-(rows[a].left+(rows[b].left-rows[a].left)*t)),Math.Abs(rows[i].right-(rows[a].right+(rows[b].right-rows[a].right)*t)));
                        if(error>worst) { worst=error;index=i; } }
                }
                if(index<0) { break; }knots.Add(index);
            }
            var indices=knots.ToArray();
            for(int k=0;k+1<indices.Length;k++)
            {
                var a=rows[indices[k]];var b=rows[indices[k+1]];
                double ay=indices[k]==0?a.y-0.5:a.y,by=indices[k+1]==rows.Count-1?b.y+0.5:b.y;
                var imagePoints=new[] {(x:a.left,y:ay),(x:a.right,y:ay),(x:b.right,y:by),(x:b.left,y:by)};
                var uv=new List<Point>();
                foreach(var p in imagePoints)
                { double u=p.x-width/2.0,v=p.y-(height-44);double z=(40-v+(xAxis?-u:u))/(4+2.0*lean);
                    double along=(v+4*z+(xAxis?-u:u))/2;uv.Add(new(Math.Clamp((int)Math.Round(along*Scale),0,22*Scale),(int)Math.Round(z*Scale))); }
                var hull=Hull(uv);if(hull.Count<3) { continue; }
                var vertices=hull.Select(p=>xAxis?new[] {20*Scale-lean*p.Y,p.X,p.Y}:new[] {p.X,20*Scale-lean*p.Y,p.Y}).ToArray();
                parts.Add(Polygon(parts.Count+1,0,vertices,role,Scale));
            }
        }
    }

    private static IEnumerable<int[][]> ClipToContour(int[][] vertices,List<Point> samples,int width,int height,bool xAxis,int ad,int bd,int az,int bz)
    {
        const int S=128;
        var projected=vertices.Select(v=>(x:width/2.0+(double)(v[0]-v[1])/Scale,y:height-44+(double)(v[0]+v[1]-4*v[2])/Scale)).ToArray();
        var rows=samples.GroupBy(p=>p.Y).OrderBy(r=>r.Key).Select(r=>(y:r.Key+0.5,left:(double)r.Min(p=>p.X),right:r.Max(p=>p.X)+1.0)).ToArray();
        var knots=new SortedSet<int> {0,rows.Length-1};
        while(knots.Count<12)
        {
            double worst=1.0;int index=-1;var order=knots.ToArray();
            for(int k=0;k+1<order.Length;k++) { int a=order[k],b=order[k+1];for(int i=a+1;i<b;i++)
            { double t=(rows[i].y-rows[a].y)/(rows[b].y-rows[a].y);double error=Math.Max(Math.Abs(rows[i].left-(rows[a].left+(rows[b].left-rows[a].left)*t)),Math.Abs(rows[i].right-(rows[a].right+(rows[b].right-rows[a].right)*t)));
                if(error>worst) { worst=error;index=i; } } }
            if(index<0) { break; }knots.Add(index);
        }
        var indices=knots.ToArray();int numerator=bd-ad,denominator=bz-az,g=Gcd(Math.Abs(numerator),denominator);numerator/=g;denominator/=g;
        for(int k=0;k+1<indices.Length;k++)
        {
            var a=rows[indices[k]];var b=rows[indices[k+1]];double ay=indices[k]==0?a.y-0.5:a.y,by=indices[k+1]==rows.Length-1?b.y+0.5:b.y;
            var contour=new[] {(x:a.left,y:ay),(x:a.right,y:ay),(x:b.right,y:by),(x:b.left,y:by)};
            var clipped=Clip(projected,contour);if(clipped.Count<3) { continue; }
            var parameters=new List<Point>();
            foreach(var p in clipped)
            {
                double u=p.x-width/2.0,v=p.y-(height-44),slope=(double)(bd-ad)/(bz-az),intercept=(double)ad/Scale-slope*az/Scale;
                double z=(v+(xAxis?u:-u)-2*intercept)/(2*slope-4);
                int zq=az*(S/Scale)+(int)Math.Round((z*S-az*(S/Scale))/denominator)*denominator;
                zq=Math.Clamp(zq,az*(S/Scale),bz*(S/Scale));
                int depth=ad*(S/Scale)+numerator*(zq-az*(S/Scale))/denominator;
                double along=xAxis?(double)depth/S-u:u+(double)depth/S;
                parameters.Add(new(Math.Clamp((int)Math.Round(along*S),0,22*S),zq));
            }
            var hull=Hull(parameters);if(hull.Count<3) { continue; }
            var result=hull.Select(p=>
            { int depth=ad*(S/Scale)+numerator*(p.Y-az*(S/Scale))/denominator;return xAxis?new[] {depth,p.X,p.Y}:new[] {p.X,depth,p.Y}; }).ToArray();
            yield return result;
        }
    }
    private static int Gcd(int a,int b) { while(b!=0) {int r=a%b;a=b;b=r;}return a; }
    private static List<(double x,double y)> Clip((double x,double y)[] subject,(double x,double y)[] clip)
    {
        var result=subject.ToList();
        double area=0;for(int i=0;i<clip.Length;i++) { var a=clip[i];var b=clip[(i+1)%clip.Length];area+=a.x*b.y-a.y*b.x; }
        double sign=Math.Sign(area);
        for(int i=0;i<clip.Length&&result.Count>0;i++)
        {
            var a=clip[i];var b=clip[(i+1)%clip.Length];var input=result;result=new();
            double Side((double x,double y) p)=>sign*((b.x-a.x)*(p.y-a.y)-(b.y-a.y)*(p.x-a.x));
            var previous=input[^1];double before=Side(previous);
            foreach(var current in input)
            {
                double after=Side(current);
                if((after>=-1e-8)!=(before>=-1e-8))
                { double t=before/(before-after);result.Add((previous.x+(current.x-previous.x)*t,previous.y+(current.y-previous.y)*t)); }
                if(after>=-1e-8) { result.Add(current); }previous=current;before=after;
            }
        }
        return result;
    }

    internal static ShapePart Polygon(int id,int material,int[][] vertices,string role,int scale,bool halfOpen=true)
    {
        int[] bounds={vertices.Min(v=>v[0]),vertices.Min(v=>v[1]),vertices.Min(v=>v[2]),vertices.Max(v=>v[0]),vertices.Max(v=>v[1]),vertices.Max(v=>v[2])};
        for(int i=0;i<3;i++) { bounds[i]=(int)Math.Floor((double)bounds[i]/scale);bounds[i+3]=(int)Math.Ceiling((double)bounds[i+3]/scale); }
        return new ShapePart(id,material,bounds,ShapeIntervalKind.SeeThrough,false,false,role,null,null,vertices,scale,halfOpen);
    }
    internal static List<Point> Hull(IEnumerable<Point> source)
    {
        var points=source.Distinct().OrderBy(p=>p.X).ThenBy(p=>p.Y).ToArray();
        long Cross(Point a,Point b,Point c)=>(long)(b.X-a.X)*(c.Y-a.Y)-(long)(b.Y-a.Y)*(c.X-a.X);
        var lo=new List<Point>();var hi=new List<Point>();
        foreach(var p in points) { while(lo.Count>=2&&Cross(lo[^2],lo[^1],p)<=0) { lo.RemoveAt(lo.Count-1); }lo.Add(p); }
        foreach(var p in points.Reverse()) { while(hi.Count>=2&&Cross(hi[^2],hi[^1],p)<=0) { hi.RemoveAt(hi.Count-1); }hi.Add(p); }
        return lo.Take(lo.Count-1).Concat(hi.Take(hi.Count-1)).ToList();
    }
    internal static void Simplify(List<Point> hull,int maximum)
    {
        while(hull.Count>maximum)
        {
            int index=0;long best=long.MaxValue;
            for(int i=0;i<hull.Count;i++)
            { var a=hull[(i+hull.Count-1)%hull.Count];var b=hull[i];var c=hull[(i+1)%hull.Count];long area=Math.Abs((long)(b.X-a.X)*(c.Y-a.Y)-(long)(b.Y-a.Y)*(c.X-a.X));if(area<best) { best=area;index=i; } }
            hull.RemoveAt(index);
        }
    }
    private static ShapePart FitPole(uint[] pixels,int width,int height,int top,int id)
    {
        var seen=new bool[pixels.Length];var queue=new Queue<int>();List<int> best=null;
        bool Brown(int i) { uint p=pixels[i];int r=(int)(p&255),g=(int)(p>>8&255),b=(int)(p>>16&255);return p>>24!=0&&r-b>=12&&r>g; }
        for(int i=0;i<pixels.Length;i++)
        {
            if(seen[i]||!Brown(i)) { continue; }var component=new List<int>();seen[i]=true;queue.Enqueue(i);
            while(queue.Count>0)
            {
                int n=queue.Dequeue(),x=n%width,y=n/width;component.Add(n);
                void Visit(int j) { if(!seen[j]&&Brown(j)) { seen[j]=true;queue.Enqueue(j); } }
                if(x>0) Visit(n-1);if(x+1<width) Visit(n+1);if(y>0) Visit(n-width);if(y+1<height) Visit(n+width);
            }
            int w=component.Max(n=>n%width)-component.Min(n=>n%width)+1,h=component.Max(n=>n/width)-component.Min(n=>n/width)+1;
            if(h>=24&&h>=w*4&&(best==null||component.Count>best.Count)) { best=component; }
        }
        if(best==null) { return null; }
        int minX=best.Min(i=>i%width),maxX=best.Max(i=>i%width),minY=best.Min(i=>i/width);
        var polePixels=Enumerable.Range(0,pixels.Length).Where(i=>i%width>=minX-1&&i%width<=maxX+1&&i/width>=minY-4&&Brown(i)).ToArray();
        double centre=(polePixels.Min(i=>i%width)+polePixels.Max(i=>i%width)+1)/2.0-width/2.0;
        double sum=polePixels.Max(i=>i/width)+1-(height-44);
        int seedX=(int)Math.Round((sum+centre)/2),seedY=(int)Math.Round((sum-centre)/2);
        var mask=new uint[pixels.Length];foreach(int i in polePixels) { mask[i]=0xFF888888; }
        double score=0;ShapePart winner=null;
        for(int x1=seedX-1;x1<=seedX+1;x1++) { for(int y1=seedY-1;y1<=seedY+1;y1++)
        { for(int dx=1;dx<=4;dx++) { for(int dy=1;dy<=4;dy++) { for(int z=Math.Max(1,top-2);z<=top+2;z++)
        {
            var p=new ShapePart(id,1,new[] {x1-dx,y1-dy,0,x1,y1,z},ShapeIntervalKind.Solid,false,false,"tent-pole");
            double fit=GeometryGenerator.SilhouetteFit(new List<ShapePart> {p},mask,width,height);
            if(fit>score) { score=fit;winner=p; }
        } } } } }
        return winner;
    }

}
