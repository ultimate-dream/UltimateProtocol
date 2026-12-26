using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.World;

// A bounded, explicitly inferred porous receiving surface, not a filled canopy.
// Four continuous facets give a shallow crown depth; measured empty cells remain
// holes. Material transport represents unresolved leaves inside occupied cells.
internal static class LeafGenerator
{
    internal static readonly ShapeMaterial Leaf=new("porous-leaves",false,true,new(176,196,160),96);
    internal static readonly int[] ReviewedIds={0xCD4,0xCD5};
    private readonly record struct Rect(int X0,int Y0,int X1,int Y1);
    internal static ShapeGeometry Generate(uint[] pixels,int w,int h,out int step)
    {
        step=4;var parts=Parts(step);
        if(parts.Count>96) {step=6;parts=Parts(step);}
        if(parts.Count>96)throw new Exception("Crown exceeds bounded complexity");
        return new ShapeGeometry("porous-leaf-crown-template","inferred",null,"none",new[] {Leaf},parts.ToArray());
        List<ShapePart> Parts(int grid)
        {
            var active=new Dictionary<(int,int),Rect>();var rectangles=new List<Rect>();
            for(int yy=0;yy<h;yy+=grid)
            {
                var runs=new List<(int,int)>();int x=0;
                bool Filled(int xx)
                {for(int y=yy;y<Math.Min(h,yy+grid);y++)for(int a=xx;a<Math.Min(w,xx+grid);a++)if(pixels[y*w+a]>>24!=0)return true;return false;}
                while(x<w)
                {if(!Filled(x)){x+=grid;continue;}int start=x;while(x<w&&Filled(x))x+=grid;runs.Add((start,Math.Min(w,x)));}
                var next=new Dictionary<(int,int),Rect>();
                foreach(var run in runs) {var prior=active.TryGetValue(run,out var r)?r:new Rect(run.Item1,yy,run.Item2,yy);next[run]=prior with {Y1=Math.Min(h,yy+grid)};}
                foreach(var pair in active)if(!next.ContainsKey(pair.Key))rectangles.Add(pair.Value);active=next;
            }
            rectangles.AddRange(active.Values);
            // Facet folds align with measured cell edges. Adjacent cards meet exactly.
            int cx=(w/2/grid)*grid,cy=(h*2/5/grid)*grid;
            var result=new List<ShapePart>();
            foreach(var r in rectangles)
            {
                var xs=new[] {r.X0,cx,r.X1}.Where(x=>x>=r.X0&&x<=r.X1).Distinct().Order().ToArray();
                var ys=new[] {r.Y0,cy,r.Y1}.Where(y=>y>=r.Y0&&y<=r.Y1).Distinct().Order().ToArray();
                for(int a=0;a+1<xs.Length;a++)for(int b=0;b+1<ys.Length;b++)
                {
                    int[][] vertices=new[] {Vertex(xs[a],ys[b]),Vertex(xs[a+1],ys[b]),Vertex(xs[a+1],ys[b+1]),Vertex(xs[a],ys[b+1])};
                    result.Add(TentGenerator.Polygon(result.Count+1,0,vertices,"porous-crown",128,false));
                }
            }
            return result;
            int[] Vertex(int px,int py)
            {
                // All arithmetic is exact on the1/128 lattice. Shift only along
                // view nullspace(2,2,1), retaining the measured image projection.
                int t=12*128-Math.Abs(px-cx)*16-Math.Abs(py-cy)*8;
                int u=px*128-w*64,v=(py-(h-44))*128;
                return new[] {18*128+u/2+t,18*128-u/2+t,(36*128-v)/4+t/2};
            }
        }
    }
}
