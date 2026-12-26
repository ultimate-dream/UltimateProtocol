using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Assets;
using Uohd.World;

// One geometry path for slopes, folds, hips and flat roof pieces. Art determines
// finite coverage; every style shares a mounting height/pitch lattice instead of
// fitting unrelated Z offsets into neighbouring graphics.
internal static class RoofGenerator
{
    const int U=ShapeGeometry.Unit;
    internal sealed record Profile(int Kind,int Pitch,double Height,double Fit,string Family);
    readonly record struct P(double X,double Y);
    sealed class Art
    {
        public int Id,W,H;public string Family;public uint[] Pixels;public List<P> Hull;
        public (double H,double Score)[] Fits;public HashSet<int> Allowed=new(Enumerable.Range(0,17));
        public Profile Selected;
    }
    readonly record struct Placed(int Id,int X,int Y,int Z);
    readonly record struct Link(int A,int B,int Axis,int Dz);
    internal static readonly List<object> Report=new();

    internal static IEnumerable<string> Generate(UOFileManager files)
    {
        Report.Clear();var arts=new Dictionary<int,Art>();
        var fitCache=new Dictionary<string,(double H,double Score)[]>();
        for(int id=0;id<files.TileData.StaticData.Length;id++)
        {
            var data=files.TileData.StaticData[id];
            if(!StructureGenerator.IsRoof(id,data)||(data.Name??"").Contains("chimney")||(data.Name??"").StartsWith("GargArch"))continue;
            var sprite=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            if(sprite.Pixels.IsEmpty)continue;
            var pixels=sprite.Pixels.ToArray();
            // Roof-flagged one-pixel ornaments are not evidence of a roof solid.
            // Keep their compatibility geometry rather than inventing a support.
            if(pixels.Count(p=>p>>24!=0)<32)continue;
            var a=new Art{Id=id,W=sprite.Width,H=sprite.Height,Pixels=pixels,Family=Family(data.Name),Hull=Envelope(pixels,sprite.Width,sprite.Height)};
            string key=a.W+":"+a.H+":"+string.Join(";",a.Hull.Select(p=>p.X+","+p.Y));
            if(!fitCache.TryGetValue(key,out a.Fits))
            {a.Fits=Enumerable.Range(0,17).Select(k=>Fit(k,a.Hull,a.W,a.H)).ToArray();fitCache.Add(key,a.Fits);}
            arts.Add(id,a);
        }
        var links=Links(files,arts);
        // Frequent repeated courses determine slope orientation without relying on
        // colour, graphic-number order, or any particular building coordinate.
        foreach(var a in arts.Values)
        {
            var repeats=links.Where(e=>e.Key.A==a.Id&&e.Key.B==a.Id).OrderByDescending(e=>e.Value).ToArray();
            foreach(var edge in repeats)
            {
                if(edge.Value<5)continue;
                var keep=a.Allowed.Where(k=>Enumerable.Range(1,5).All(j=>Math.Abs(Edge(k,edge.Key.Axis,1,j*22/6.0)-Edge(k,edge.Key.Axis,0,j*22/6.0)-edge.Key.Dz)<1e-7)).ToHashSet();
                if(keep.Count!=0)a.Allowed=keep;
            }
            // A few decorative or independently mounted neighbour pairs are not
            // roof joins. They may resolve an art tie, but cannot flatten a ridge
            // whose silhouette already distinguishes it from a flat patch.
            double best=a.Allowed.Min(k=>a.Fits[k].Score);
            a.Allowed=a.Allowed.Where(k=>a.Fits[k].Score<=best+2).ToHashSet();
            // Partial horizontal tiles need not fill a whole diamond. Recognise
            // the tile-local footprint instead of treating their transparent half
            // as evidence for a hip or a valley.
            if(a.W<=46&&a.H<=46&&a.Hull.All(p=>
            {
                double x=(p.X-a.W/2.0+p.Y-a.H+45)/2,y=(p.Y-a.H+45-p.X+a.W/2.0)/2;
                return x>=-1&&y>=-1&&x<=23&&y<=23;
            }))a.Allowed=new(){16};
            int old=Array.IndexOf(ThatchGenerator.ReviewedIds,a.Id);
            if(old>=0){int[] kinds={1,4,0,3,5,2,6,10};a.Allowed=new(){kinds[old]};}
        }
        var heights=new Dictionary<string,double>();
        foreach(var family in arts.Values.GroupBy(a=>a.Family))
        {
            var h=family.Where(a=>a.Allowed.Count==1&&a.Allowed.Single()<4).Select(a=>a.Fits[a.Allowed.Single()].H).OrderBy(v=>v).ToArray();
            if(h.Length==0)h=family.Select(a=>a.Fits[Enumerable.Range(0,17).MinBy(k=>a.Fits[k].Score)].H).OrderBy(v=>v).ToArray();
            heights[family.Key]=Math.Round(h[h.Length/2]*32)/32;
        }
        // Retain the already reviewed family origin while migrating its mesh
        // skins to exact prisms. It is a family calibration, not a location rule.
        heights["thatch"]=4.71875;
        foreach(var a in arts.Values)
        {
            int kind=a.Allowed.MinBy(k=>Unary(a,k,heights[a.Family]));
            a.Selected=new(kind,kind==16?0:3,Height(a,kind,heights[a.Family]),a.Fits[kind].Score,a.Family);
        }
        var adjacency=new Dictionary<int,List<(Link Link,int Count)>>();
        foreach(var edge in links)
        {
            foreach(int id in new[]{edge.Key.A,edge.Key.B}.Distinct())
            { if(!adjacency.TryGetValue(id,out var list))adjacency[id]=list=new();list.Add((edge.Key,edge.Value)); }
        }
        for(int iteration=0;iteration<16;iteration++)
        {
            bool changed=false;
            foreach(var a in arts.Values.OrderBy(a=>a.Id))
            {
                if(a.Allowed.Count==1||!adjacency.TryGetValue(a.Id,out var edges))continue;
                double Cost(int candidate)
                {
                    double score=Unary(a,candidate,heights[a.Family]),weight=0,sum=0;
                    foreach(var (edge,count) in edges)
                    {
                        int ka=edge.A==a.Id?candidate:arts[edge.A].Selected.Kind;
                        int kb=edge.B==a.Id?candidate:arts[edge.B].Selected.Kind;
                        double w=Math.Sqrt(count),error=0;
                        for(int j=1;j<=5;j++){double t=j*22/6.0,delta=Edge(ka,edge.Axis,1,t)+Height(arts[edge.A],ka,heights[a.Family])-Edge(kb,edge.Axis,0,t)-Height(arts[edge.B],kb,heights[a.Family])-edge.Dz;error+=Math.Min(delta*delta,9)/5;}
                        sum+=w*error;weight+=w;
                    }
                    return score+(weight==0?0:sum/weight*8);
                }
                int best=a.Allowed.MinBy(Cost);
                if(best!=a.Selected.Kind){changed=true;a.Selected=new(best,best==16?0:3,Height(a,best,heights[a.Family]),a.Fits[best].Score,a.Family);}
            }
            if(!changed)break;
        }
        foreach(var a in arts.Values.OrderBy(a=>a.Id))
        {
            // Preserve the eight measured thatch topologies exactly; the common
            // rational slab compiler is shared with every newly fitted family.
            int old=Array.IndexOf(ThatchGenerator.ReviewedIds,a.Id);
            if(old>=0){int[] kinds={1,4,0,3,5,2,6,10};a.Selected=new(kinds[old],3,4.71875,0,"thatch");}
            var g=Build(a.Selected,a.Hull,a.W,a.H,Shapes.GetStructure(a.Id));
            int opaque=0,covered=0,fringe=0;
            for(int y=0;y<a.H;y++)for(int x=0;x<a.W;x++)
            {
                if(a.Pixels[y*a.W+x]>>24==0)continue;opaque++;
                bool hit=g.TryArtSurface(a.W,a.H,x,y,out _);if(hit)covered++;
                for(int dy=-1;!hit&&dy<=1;dy++)for(int dx=-1;dx<=1;dx++)hit|=g.TryArtSurface(a.W,a.H,x+dx,y+dy,out _);
                if(hit)fringe++;
            }
            Report.Add(new{id=$"0x{a.Id:X4}",profile=a.Selected,allowed=a.Allowed.OrderBy(k=>k),fits=a.Fits.Select((v,k)=>new{kind=k,height=v.H,score=v.Score}),parts=g.Parts.Length,opaque,covered,fringe});
            yield return JsonSerializer.Serialize(new{id=$"0x{a.Id:X4}",geometry=GeometryGenerator.Record(g)});
        }
        Console.WriteLine($"Roof profiles: {arts.Count} graphics, {links.Count} distinct placed course constraints.");
    }
    static string Family(string name)
    {
        string n=(name??"").ToLowerInvariant();
        if(n.Contains("thatch"))return "thatch";
        if(n.Contains("shingle")&&!n.Contains("diamond"))return "shingles";
        if(n=="palm frond roof")return n;
        if(n.Contains("palm")||n.Contains("frond"))return "palm";
        return n;
    }
    static double Height(Art a,int kind,double origin)
    {
        if(Array.IndexOf(ThatchGenerator.ReviewedIds,a.Id)>=0)return 4.71875;
        if(kind==16&&a.W<=46&&a.H<=46)return .25;
        return origin+Math.Round((a.Fits[kind].H-origin)/3)*3;
    }
    static double Unary(Art a,int kind,double height)=>a.Fits[kind].Score*4+Math.Pow(a.Fits[kind].H-Height(a,kind,height),2)*.5;
    static double Edge(int kind,int axis,int end,double t)=>Field(kind,new(axis==0?end*22:t,axis==0?t:end*22));
    static Dictionary<Link,int> Links(UOFileManager files,Dictionary<int,Art> arts)
    {
        files.Maps.Load();files.Maps.LoadMap(0);var positions=new Dictionary<(int,int),List<Placed>>();
        for(int bx=0;bx<files.Maps.MapBlocksSize[0,0];bx++)for(int by=0;by<files.Maps.MapBlocksSize[0,1];by++)
        {
            ref var block=ref files.Maps.GetIndex(0,bx,by);if(block.StaticCount==0)continue;block.StaticFile.Seek((long)block.StaticAddress,SeekOrigin.Begin);
            for(int i=0;i<block.StaticCount;i++)
            {
                var s=block.StaticFile.Read<StaticsBlock>();if(!arts.ContainsKey(s.Color))continue;
                int x=bx*8+s.X,y=by*8+s.Y;var key=(x,y);
                if(!positions.TryGetValue(key,out var list))positions[key]=list=new();list.Add(new(s.Color,x,y,s.Z));
            }
        }
        var result=new Dictionary<Link,int>();
        foreach(var cell in positions.Values)foreach(var p in cell)for(int axis=0;axis<2;axis++)
        {
            if(!positions.TryGetValue((p.X+(axis==0?1:0),p.Y+(axis==1?1:0)),out var next))continue;
            foreach(var q in next)
            {
                if(arts[p.Id].Family!=arts[q.Id].Family||Math.Abs(q.Z-p.Z)>3)continue;
                var link=new Link(p.Id,q.Id,axis,q.Z-p.Z);result.TryGetValue(link,out int count);result[link]=count+1;
            }
        }
        return result;
    }

    static ShapeGeometry Build(Profile profile,List<P> outline,int width,int height,Shapes.Structure structure)
    {
        var domains=Domains(profile.Kind);var hull=Limit(outline);var parts=new List<ShapePart>();
        foreach(var domain in domains)
        {
            var a=domain[0];var b=domain[1];var c=domain[2];
            double za=Field(profile.Kind,a),zb=Field(profile.Kind,b),zc=Field(profile.Kind,c),det=(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
            int sx=(int)Math.Round(((zb-za)*(c.Y-a.Y)-(zc-za)*(b.Y-a.Y))/det*22);
            int sy=(int)Math.Round(((b.X-a.X)*(zc-za)-(c.X-a.X)*(zb-za))/det*22);
            double origin=profile.Height+za-(sx*a.X+sy*a.Y)/22.0;
            var polygon=domain;
            for(int i=0;i<hull.Count&&polygon.Count>=3;i++)
            {
                P v=hull[i],w=hull[(i+1)%hull.Count];double ex=w.X-v.X,ey=w.Y-v.Y;
                double ax=ey-ex*(1-4*sx/22.0),by=-ey-ex*(1-4*sy/22.0);
                double maximum=ex*(height-44-4*origin-v.Y)-ey*(width/2.0-v.X)+Math.Sqrt(ex*ex+ey*ey);
                polygon=Clip(polygon,ax,by,maximum);polygon=Clip(polygon,ax,by,maximum-2*ex);
            }
            if(polygon.Count<3)continue;
            var footprint=Hull(polygon.Select(p=>new P(Math.Round(p.X*U),Math.Round(p.Y*U))));
            for(int start=1;start<footprint.Count-1;start+=6)
            {
                var facet=new[]{footprint[0]}.Concat(footprint.Skip(start).Take(Math.Min(7,footprint.Count-start))).Select(p=>new[]{(int)p.X,(int)p.Y}).ToArray();
                int d=(int)Math.Round(origin*22*U);
                var prism=new ShapePrism(facet,new[]{sx,sy,22,d-11*U},new[]{sx,sy,22,d});
                int[] bounds=Bounds(prism);
                parts.Add(new ShapePart(parts.Count+1,0,bounds,ShapeIntervalKind.Solid,true,false,"roof",prism:prism,opticalGroup:1));
            }
        }
        bool cloth=profile.Family.Contains("tent");
        var material=new ShapeMaterial(cloth?"roof-cloth":"roof",true,true,cloth?new(32,32,32):new(0,0,0),cloth?64:0);
        return new ShapeGeometry(profile.Family=="thatch"&&structure!=null?"thatch-measured-closed-facet-template":"art-roof-prism","inferred",Shapes.StructureIdentity(structure),"none",new[]{material},parts.ToArray(),true,profile.Pitch);
    }
    internal static IEnumerable<string> GenerateFlatSurfaces(UOFileManager files)
    {
        for(int id=0;id<files.TileData.StaticData.Length;id++)
        {
            var data=files.TileData.StaticData[id];string name=(data.Name??"").ToLowerInvariant();
            if((data.Flags&TileFlag.Surface)==0||(data.Flags&(TileFlag.Roof|TileFlag.Wall|TileFlag.Door))!=0||data.Height>5
                ||!(name.Contains("floor")||name.Contains("paver")||name.Contains("flagstone"))||name.Contains("grate"))continue;
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            if(art.Width!=44||art.Height!=44||art.Pixels.IsEmpty)continue;
            var pixels=art.Pixels.ToArray();if(pixels.Count(p=>p>>24!=0)<900)continue;
            var g=Build(new(16,0,0,0,"flat-surface"),Envelope(pixels,44,44),44,44,Shapes.GetStructure(id));
            yield return JsonSerializer.Serialize(new{id=$"0x{id:X4}",geometry=GeometryGenerator.Record(g)});
        }
    }
    static int[] Bounds(ShapePrism p)
    {
        int[] b={p.Vertices.Min(v=>v.X),p.Vertices.Min(v=>v.Y),p.Vertices.Min(v=>v.Z),p.Vertices.Max(v=>v.X),p.Vertices.Max(v=>v.Y),p.Vertices.Max(v=>v.Z)};
        for(int i=0;i<3;i++){b[i]=(int)Math.Floor(b[i]/(double)U);b[i+3]=(int)Math.Ceiling(b[i+3]/(double)U);}return b;
    }
    static double Field(int kind,P p)
    {
        double x=p.X/22,y=p.Y/22;
        return 3*(kind switch{0=>x,1=>1-x,2=>y,3=>1-y,4=>Math.Min(x,1-x),5=>Math.Min(y,1-y),6=>Math.Max(x,1-y),7=>Math.Max(1-x,y),8=>Math.Max(x,y),9=>Math.Max(1-x,1-y),10=>Math.Min(Math.Min(y,1-x),Math.Max(x,1-y)),11=>Math.Min(x,y),12=>Math.Min(x,1-y),13=>Math.Min(1-x,y),14=>Math.Min(1-x,1-y),15=>Math.Min(Math.Min(x,1-x),Math.Min(y,1-y)),16=>0,_=>throw new ArgumentException("Roof topology")});
    }
    static List<List<P>> Domains(int kind)
    {
        var rect=new List<P>{new(-44,-44),new(66,-44),new(66,66),new(-44,66)};
        if(kind<4||kind==16)return new(){rect};
        if(kind==4)return new(){Clip(rect,1,0,11),Clip(rect,-1,0,-11)};
        if(kind==5)return new(){Clip(rect,0,1,11),Clip(rect,0,-1,-11)};
        if(kind==10){var lo=Clip(rect,1,1,22);var hi=Clip(rect,-1,-1,-22);return new(){Clip(lo,0,1,11),Clip(lo,0,-1,-11),Clip(hi,1,0,11),Clip(hi,-1,0,-11)};}
        if(kind==15)return new(){Clip(Clip(rect,1,-1,0),1,1,22),Clip(Clip(rect,-1,1,0),1,1,22),Clip(Clip(rect,-1,1,0),-1,-1,-22),Clip(Clip(rect,1,-1,0),-1,-1,-22)};
        bool sum=kind is 6 or 7 or 12 or 13;
        return sum?new(){Clip(rect,1,1,22),Clip(rect,-1,-1,-22)}:new(){Clip(rect,1,-1,0),Clip(rect,-1,1,0)};
    }
    static (double H,double Score) Fit(int kind,List<P> hull,int width,int height)
    {
        var directions=Enumerable.Range(0,24).Select(i=>new P(Math.Cos(i*Math.PI/12),Math.Sin(i*Math.PI/12))).ToArray();
        var target=directions.Select(d=>hull.Max(p=>d.X*p.X+d.Y*p.Y)).ToArray();
        var points=new P[18];
        double Cost(double[] p)
        {
            int index=0;
            for(int xi=0;xi<3;xi++)for(int yi=0;yi<3;yi++)for(int lower=0;lower<2;lower++)
            {double x=xi==0?-p[1]:xi==1?11:22+p[1],y=yi==0?-p[2]:yi==1?11:22+p[2];double z=p[0]+Field(kind,new(x,y))-lower*.5;points[index++]=new(width/2.0+x-y+2*p[3],height-44+x+y-4*z);}
            double sum=0;for(int i=0;i<directions.Length;i++){var d=directions[i];double maximum=double.MinValue;for(int j=0;j<points.Length;j++)maximum=Math.Max(maximum,points[j].X*d.X+points[j].Y*d.Y);double error=maximum-target[i];sum+=2*(Math.Sqrt(1+error*error)-1);}
            return sum/directions.Length+.03*(p[1]*p[1]+p[2]*p[2]+p[3]*p[3]);
        }
        double[] v={Math.Clamp((height-44)/4.0,0,40),0,0,0};double score=Cost(v);
        double[] low={-20,-1,-1,-2},high={80,6,6,2};
        foreach(double step in new[]{2.0,1,.5,.25,.125,.0625,.03125})for(int round=0;round<24;round++)
        {
            bool changed=false;
            for(int k=0;k<4;k++){double old=v[k],selected=old;foreach(int sign in new[]{-1,1}){v[k]=Math.Clamp(old+sign*step,low[k],high[k]);double cost=Cost(v);if(cost<score-1e-8){score=cost;selected=v[k];changed=true;}}v[k]=selected;}
            if(!changed)break;
        }
        return(Math.Round(v[0]*32)/32,score);
    }
    static List<P> Envelope(uint[] pixels,int w,int h)
    {
        var p=new List<P>();for(int y=0;y<h;y++)for(int x=0;x<w;x++)if(pixels[y*w+x]>>24!=0){p.Add(new(x,y));p.Add(new(x+1,y));p.Add(new(x+1,y+1));p.Add(new(x,y+1));}return Hull(p);
    }
    static List<P> Limit(List<P> source)
    {
        var hull=new List<P>(source);
        while(hull.Count>8)
        {
            double best=double.MaxValue;int remove=-1;P point=default;
            for(int i=0;i<hull.Count;i++)
            {
                P a=hull[(i+hull.Count-1)%hull.Count],b=hull[i],c=hull[(i+1)%hull.Count],d=hull[(i+2)%hull.Count];
                P v=new(b.X-a.X,b.Y-a.Y),w=new(d.X-c.X,d.Y-c.Y);double cross=v.X*w.Y-v.Y*w.X;if(Math.Abs(cross)<1e-9)continue;
                double t=((c.X-a.X)*w.Y-(c.Y-a.Y)*w.X)/cross;if(t<1-1e-8)continue;P q=new(a.X+t*v.X,a.Y+t*v.Y);double area=Math.Abs((b.X-q.X)*(c.Y-q.Y)-(b.Y-q.Y)*(c.X-q.X))/2;
                if(area<best){best=area;remove=i;point=q;}
            }
            if(remove<0)break;hull[remove]=point;hull.RemoveAt((remove+1)%hull.Count);
        }
        return hull;
    }
    static List<P> Clip(List<P> poly,double a,double b,double c)
    {
        var result=new List<P>();for(int i=0;i<poly.Count;i++){P s=poly[i],e=poly[(i+1)%poly.Count];double ds=a*s.X+b*s.Y-c,de=a*e.X+b*e.Y-c;if(ds<=1e-8)result.Add(s);if(ds<0&&de>0||ds>0&&de<0){double t=ds/(ds-de);result.Add(new(s.X+t*(e.X-s.X),s.Y+t*(e.Y-s.Y)));}}return result;
    }
    static List<P> Hull(IEnumerable<P> source)
    {
        var points=source.Distinct().OrderBy(p=>p.X).ThenBy(p=>p.Y).ToArray();double Cross(P a,P b,P c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
        var lo=new List<P>();var hi=new List<P>();foreach(var p in points){while(lo.Count>=2&&Cross(lo[^2],lo[^1],p)<=0)lo.RemoveAt(lo.Count-1);lo.Add(p);}foreach(var p in points.Reverse()){while(hi.Count>=2&&Cross(hi[^2],hi[^1],p)<=0)hi.RemoveAt(hi.Count-1);hi.Add(p);}return lo.Take(lo.Count-1).Concat(hi.Take(hi.Count-1)).ToList();
    }
}
