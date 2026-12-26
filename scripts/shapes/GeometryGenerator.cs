using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClassicUO.Assets;
using Uohd.World;

// Rich geometry is additive. The legacy footprint and structural records are not rewritten.
internal static class GeometryGenerator
{
    private static readonly JsonSerializerOptions JsonOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    // Bounded first review set: Nujel'm sill, wall caps, arches and both oven halves.
    private static readonly HashSet<int> ProfileArt = new() { 0x015A,0x016A,0x015F,0x0163,0x0166,0x0169,0x016D,0x0170,0x0172,0x0930,0x0931 };
    internal static readonly List<object> Report = new();

    internal static IEnumerable<string> Generate(UOFileManager files, string[] structures, string overrides)
    {
        Shapes.Load(Path.Combine(Path.GetTempPath(),"uohd-shape-generator-no-file.jsonl"));
        Shapes.Parse(string.Join("\n",structures),false);
        if (File.Exists(overrides)) { Shapes.Parse(File.ReadAllText(overrides),true); }
        Report.Clear();
        var stairInputs = new List<StairGenerator.Input>();
        foreach (string record in structures)
        {
            using var doc = JsonDocument.Parse(record);
            int id = Convert.ToInt32(doc.RootElement.GetProperty("id").GetString().Substring(2),16);
            var s=Shapes.GetStructure(id); if(s==null) { continue; }
            var tile=files.TileData.StaticData[id];
            string name=(tile.Name??"").ToLowerInvariant();
            bool stair=(tile.Flags & (TileFlag.Surface|TileFlag.Bridge))==(TileFlag.Surface|TileFlag.Bridge)
                && (name.Split(' ').Contains("stairs") || name.Split(' ').Contains("stair")) && !name.Contains("cabinet");
            bool window=(tile.Flags & TileFlag.Window)!=0 && (tile.Flags & TileFlag.Door)==0;
            bool post=(name=="sandstone post"||name=="stone post") && (tile.Flags & TileFlag.Wall)!=0 && (tile.Flags & TileFlag.Door)==0;
            bool corner=s.Class=="wall" && name=="sandstone wall" && IsCornerMask(s.Cells);
            bool arch=s.Class=="opening" && name.Contains("arch") && (tile.Flags & TileFlag.Door)==0;
            if(!stair && !window && !arch && !post && !corner && !ProfileArt.Contains(id)) { continue; }
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            if(art.Pixels.IsEmpty || art.Width==0 || art.Height<22) { continue; }
            uint[] pixels=art.Pixels.ToArray();
            ShapeGeometry geometry; double fit=0;
            if(stair)
            {
                geometry=FitStair(s,tile.Height,pixels,art.Width,art.Height,out fit);
                if(geometry==null) { Report.Add(new { id=$"0x{id:X4}",status="fallback",reason="stair template silhouette fit below 0.80",fit }); continue; }
                stairInputs.Add(new(id,s,geometry,tile.Name,tile.Height,tile.Flags,pixels,art.Width,art.Height));
            }
            else if(corner)
            {
                geometry=FitCorner(s,pixels,art.Width,art.Height,out fit);
                if(geometry==null) { Report.Add(new {id=$"0x{id:X4}",status="fallback",reason="masonry corner template silhouette fit below 0.93",fit});continue; }
            }
            else if(post)
            {
                geometry=FitPost(s,pixels,art.Width,art.Height,out fit);
                if(geometry==null) { Report.Add(new { id=$"0x{id:X4}",status="fallback",reason="masonry post prism silhouette fit below 0.90",fit }); continue; }
            }
            else if(window)
            {
                var measured=MeasurePanes(s,pixels,art.Width,art.Height);
                geometry=MeasureCavity(s,measured,pixels,art.Width,art.Height);
            }
            else
            {
                geometry=MeasureBody(s,pixels,art.Width,art.Height);
            }
            int covered=0,opaque=0,tops=0,sides=0; ShapeRayHit hit;
            for(int y=0;y<art.Height;y++) { for(int x=0;x<art.Width;x++)
            {
                if(pixels[y*art.Width+x]>>24==0) { continue; }
                opaque++;
                if(geometry.TryArtSurface(art.Width,art.Height,x,y,out hit)) { covered++;if(hit.NormalZ>0) { tops++; } else { sides++; } }
            } }
            Report.Add(new { id=$"0x{id:X4}",status="generated",geometry.Source,geometry.Confidence,geometry.Ascent,parts=geometry.Parts.Length,
                tileHeight=tile.Height,compatibilityTop=s.Top,fit,opaquePixels=opaque,receiverPixels=covered,topPixels=tops,sidePixels=sides });
            yield return JsonSerializer.Serialize(new { id=$"0x{id:X4}", geometry=Record(geometry) },JsonOptions);
        }
        // Reviewed material families append independently of structural records:
        // leaves have none, and legacy tent strips remain unchanged for movement.
        foreach(int id in TentGenerator.ReviewedIds.Concat(LeafGenerator.ReviewedIds))
        {
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            if(art.Pixels.IsEmpty||art.Width==0||art.Height<22) { throw new InvalidDataException($"Missing reviewed material art0x{id:X4}"); }
            uint[] pixels=art.Pixels.ToArray();
            var geometry=TentGenerator.ReviewedIds.Contains(id)
                ?TentGenerator.GenerateWall(Shapes.GetStructure(id),pixels,art.Width,art.Height)
                :LeafGenerator.Generate(pixels,art.Width,art.Height,out _);
            int opaque=0,covered=0;
            for(int y=0;y<art.Height;y++) { for(int x=0;x<art.Width;x++)
            {
                if(pixels[y*art.Width+x]>>24==0) { continue; }
                opaque++;if(geometry.TryArtSurface(art.Width,art.Height,x,y,out _)) { covered++; }
            } }
            Report.Add(new {id=$"0x{id:X4}",status="generated",geometry.Source,geometry.Confidence,parts=geometry.Parts.Length,opaquePixels=opaque,receiverPixels=covered,
                materials=geometry.Materials.Select(m=>new {m.Name,m.Collides,m.Backlight,transmission=new[] {m.Transmission.Red,m.Transmission.Green,m.Transmission.Blue}}).ToArray()});
            yield return JsonSerializer.Serialize(new {id=$"0x{id:X4}",geometry=Record(geometry)},JsonOptions);
        }
        // Keep the original records, including compatibility windows, byte-stable.
        // Reviewed masonry refinements append last and supersede only geometry.
        foreach(string record in RoughMasonryGenerator.Generate(files)) { yield return record; }
        // Reviewed finite thatch surfaces append without changing previous geometry.
        double thatchFamilyHeight=ThatchGenerator.Calibrate(files);
        foreach(int id in ThatchGenerator.ReviewedIds)
        {
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            if(art.Pixels.IsEmpty) { throw new InvalidDataException($"Missing reviewed thatch art0x{id:X4}"); }
            var geometry=ThatchGenerator.Generate(id,Shapes.GetStructure(id),art.Pixels.ToArray(),art.Width,art.Height,out var measurement,thatchFamilyHeight);
            Report.Add(new {id=$"0x{id:X4}",status="generated",geometry.Source,geometry.Confidence,parts=geometry.Parts.Length,measurement});
            // Preserve the exact reviewed v2 roof record encoding, including optional nulls.
            yield return JsonSerializer.Serialize(new {id=$"0x{id:X4}",geometry=Record(geometry)});
        }
        foreach(string record in RoofGenerator.Generate(files).Concat(RoofGenerator.GenerateFlatSurfaces(files))) { yield return record; }
        // Preserve every prior mask, structure and geometry record. Reviewed
        // finite stair bodies and explicit receiver demotions supersede only
        // the old silhouette templates, after all existing roof refinements.
        var stairRefinements=StairGenerator.RefineAll(stairInputs);
        foreach(var refinement in stairRefinements)
        {
            Report.Add(new {id=$"0x{refinement.Input.Id:X4}",status="stair-refinement",review=refinement.Review});
            yield return JsonSerializer.Serialize(new {id=$"0x{refinement.Input.Id:X4}",geometry=GeometryRecordWriter.Version3(refinement.Geometry)});
        }
        // Independently measured two-axis stair corners supersede their retained
        // straight-template compatibility bodies without rewriting that history.
        foreach(var refinement in CornerStairGenerator.RefineAll(stairRefinements))
        {
            Report.Add(new{id=$"0x{refinement.Input.Id:X4}",status="corner-stair-refinement",review=refinement.Review});
            yield return JsonSerializer.Serialize(new{id=$"0x{refinement.Input.Id:X4}",geometry=GeometryRecordWriter.Version3(refinement.Geometry)});
        }
        foreach(string record in LowMasonryGenerator.Generate(files)) { yield return record; }
        // Closed panels append after all previously reviewed geometry.
        foreach(string record in PlasterGenerator.Generate(files)) { yield return record; }
        foreach(string record in DungeonGenerator.Generate(files)) { yield return record; }
        foreach(string record in DoorLeafGenerator.Records(files)) { yield return record; }
    }

    internal static object Record(ShapeGeometry g)
    {
        if(g.RoofPitch>=0||g.Parts.Any(p=>p.Prism!=null||p.OpticalGroup!=0)) return GeometryRecordWriter.Version3(g);
        return new
    {
        version=g.Parts.Any(p=>p.Polygon!=null)||g.Materials.Any(m=>m.Backlight!=0)?2:1,source=g.Source,confidence=g.Confidence,basis=g.Basis,ascent=g.Ascent,
        materials=g.Materials.Select(m=>new { name=m.Name,collides=m.Collides,receives=m.Receives,transmission=new[] { m.Transmission.Red,m.Transmission.Green,m.Transmission.Blue },backlight=m.Backlight==0?(int?)null:m.Backlight }).ToArray(),
        parts=g.Parts.Select(p=>new { id=p.Id,material=p.MaterialIndex,bounds=new[] { p.X0,p.Y0,p.Z0,p.X1,p.Y1,p.Z1 },
            kind=p.Kind==ShapeIntervalKind.LowWall?"lowWall":p.Kind==ShapeIntervalKind.SeeThrough?"seeThrough":p.Kind.ToString().ToLowerInvariant(),
            support=p.Support,passable=p.Passable,role=p.Role,cells=p.Cells?.Select(r=>r.ToString("X6")).ToArray(),topPlane=p.TopPlane,polygon=p.Polygon,polygonScale=p.PolygonScale==1?(int?)null:p.PolygonScale,halfOpenEdges=p.HalfOpenEdges?(bool?)true:null }).ToArray()
    };
    }

    // Preserve every bounded pane separately. A flood component is only evidence of glazing;
    // projection to along/Z cells retains its contour and opaque mullions.
    internal static Shapes.Structure MeasurePanes(Shapes.Structure s,uint[] pixels,int width,int height)
    {
        if(s.Top==0 || s.Facing=="none") { return s; }
        bool alongX=s.Facing=="north" || s.Facing=="south";
        int depth=0;
        if(s.Cells!=null) { for(int y=0;y<22;y++) { for(int x=0;x<22;x++) { if((s.Cells[y]&(1u<<x))!=0) { depth=Math.Max(depth,alongX?y:x); } } } }
        else { depth=21; }
        var seen=new bool[pixels.Length]; var queue=new Queue<int>(); var open=new bool[22,s.Top];
        for(int k=0;k<pixels.Length;k++)
        {
            if(seen[k] || pixels[k]>>24!=0) { continue; }
            var component=new List<int>();bool exterior=false; seen[k]=true;queue.Enqueue(k);
            while(queue.Count!=0)
            {
                int v=queue.Dequeue(),x=v%width,y=v/width;component.Add(v);
                exterior|=x==0||x==width-1||y==0||y==height-1;
                if(x>0) Visit(v-1);if(x+1<width) Visit(v+1);if(y>0) Visit(v-width);if(y+1<height) Visit(v+width);
                void Visit(int next) { if(!seen[next]&&pixels[next]>>24==0) { seen[next]=true;queue.Enqueue(next); } }
            }
            if(exterior || component.Count<4) { continue; }
            foreach(int v in component)
            {
                // Same pixel-centre projection as ShapeGeometry.TryArtSurface. The near
                // face is the cell's upper edge, not its integer row index.
                double plane=depth+1;
                double projectedAlong=alongX?v%width+0.5-width/2.0+plane:width/2.0+plane-v%width-0.5;
                int along=(int)Math.Floor(projectedAlong);
                int z=(int)Math.Floor((height-44+projectedAlong+plane-v/width-0.5)/4.0);
                if(along>=1&&along<21&&z>=1&&z<s.Top-1) { open[along,z]=true; }
            }
        }
        var result=new Shapes.Structure { Class=s.Class,Facing=s.Facing,Top=s.Top,ArtTop=s.ArtTop,Cells=s.Cells };
        for(int along=0;along<22;along++)
        {
            int z=0;while(z<s.Top)
            {
                if(!open[along,z]) { z++;continue; } int sill=z;while(z<s.Top&&open[along,z]) { z++; }
                var previous=result.Apertures.LastOrDefault(a=>a.End==along&&a.Sill==sill&&a.Lintel==z);
                if(previous!=null) { previous.End=along+1; }
                else { result.Apertures.Add(new Shapes.StructuralAperture { Start=along,End=along+1,Sill=sill,Lintel=z,Passable=false }); }
            }
        }
        return result.Apertures.Count==0 || result.Apertures.Count>80?s:result;
    }

    // Alpha measures the view THROUGH a window, not the front mouth of its tunnel.
    // For depth d, a (2,2,1) view ray moves by d along the opening and d/2 in Z.
    // Undo that contraction for a single, unbroken pane. Keep at least two fine cells
    // of jamb and sill, and never expand across a measured mullion. Complex windows
    // retain their measured pane profile until a reviewed multi-cavity fit exists.
    internal static ShapeGeometry MeasureCavity(Shapes.Structure original,Shapes.Structure measured,uint[] pixels,int width,int height)
    {
        var profile=measured;
        string source=measured==original?"window-compatibility":"bounded-pane-profile";
        string confidence=measured==original?"fallback":"measured";
        if(measured!=original && measured.Apertures.Count>0)
        {
            int start=measured.Apertures.Min(a=>a.Start),end=measured.Apertures.Max(a=>a.End);
            int sill=measured.Apertures.Min(a=>a.Sill),lintel=measured.Apertures.Max(a=>a.Lintel);
            bool simple=true;
            for(int x=start;x<end;x++)
            { var spans=measured.Apertures.Where(a=>a.Start<=x&&a.End>x).ToArray();simple&=spans.Length==1&&spans[0].Sill==sill; }
            int min=width,max=-1;
            for(int i=0;i<pixels.Length;i++) { if(pixels[i]>>24!=0) { min=Math.Min(min,i%width);max=Math.Max(max,i%width); } }
            int depth=Math.Min(Math.Clamp(max-min+1-22,1,11),Math.Min(start-2,2*(sill-2)));
            // Integer-Z geometry: use even depth so the inverse projection is exact.
            depth-=depth%2;
            if(simple && depth>=2 && lintel>sill && (original.Facing=="south"||original.Facing=="east"))
            {
                bool alongX=original.Facing=="south";
                var cells=new uint[22];
                for(int y=0;y<22;y++) { for(int x=0;x<22;x++)
                { if((alongX?y:x)>=22-depth && (original.Cells==null||(original.Cells[y]&(1u<<x))!=0)) { cells[y]|=1u<<x; } } }
                profile=new Shapes.Structure {Class=original.Class,Facing=original.Facing,Top=original.Top,ArtTop=original.ArtTop,Cells=cells};
                // Extend the first reveal to the back edge's inverse-projected position.
                // Other columns retain the measured arch contour at the near lintel.
                foreach(var a in measured.Apertures)
                { profile.Apertures.Add(new Shapes.StructuralAperture {Start=a.Start==start?start-depth:a.Start,End=a.End,Sill=sill-depth/2,Lintel=a.Lintel,Passable=false}); }
                source="single-pane-cavity-template";confidence="inferred";
            }
        }
        var geometry=Shapes.GeometryFromStructure(profile);
        if(source=="single-pane-cavity-template")
        {
            // Keep the original outer frame/returns. Behind the fitted reveal, flare the
            // cavity into the room instead of truncating the entire wall to tunnel depth.
            // This also preserves the observed through-view where the old footprint has
            // a beveled or irregular back edge. Solid and optical geometry remain identical.
            bool alongX=original.Facing=="south";
            int back=22;
            for(int y=0;y<22;y++) { for(int x=0;x<22;x++) { if((profile.Cells[y]&(1u<<x))!=0) { back=Math.Min(back,alongX?y:x); } } }
            int first=profile.Apertures.Min(a=>a.Start);
            var parts=new List<ShapePart>();uint[] previous=null;int bottom=0;
            for(int z=0;z<original.Top;z++)
            {
                var mask=new uint[22];
                for(int y=0;y<22;y++) { for(int x=0;x<22;x++)
                {
                    if(original.Cells!=null&&(original.Cells[y]&(1u<<x))==0) { continue; }
                    int along=alongX?x:y,extra=Math.Max(0,back-(alongX?y:x));bool air=false;
                    foreach(var a in profile.Apertures)
                    { air|=along>=a.Start-(a.Start==first?extra:0)&&along<a.End&&z>=a.Sill-(extra+1)/2&&z<a.Lintel; }
                    if(!air) { mask[y]|=1u<<x; }
                } }
                if(previous!=null&&!previous.SequenceEqual(mask)) { Add(previous,bottom,z);bottom=z; }previous=mask;
            }
            if(previous!=null) { Add(previous,bottom,original.Top); }
            foreach(var p in geometry.Parts.Where(p=>p.MaterialIndex!=0))
            { parts.Add(new ShapePart(parts.Count+1,p.MaterialIndex,new[] {p.X0,p.Y0,p.Z0,p.X1,p.Y1,p.Z1},p.Kind,p.Support,p.Passable,p.Role,p.Cells)); }
            geometry=new ShapeGeometry(source,confidence,Shapes.StructureIdentity(original),"none",geometry.Materials,parts.ToArray());
            void Add(uint[] mask,int lo,int hi)
            { if(mask.Any(v=>v!=0)) { parts.Add(new ShapePart(parts.Count+1,0,new[] {0,0,lo,22,22,hi},ShapeIntervalKind.Solid,false,false,"window-frame",mask)); } }
        }
        return new ShapeGeometry(source,confidence,Shapes.StructureIdentity(original),"none",geometry.Materials,geometry.Parts);
    }

    // Vertical occupancy measured over the existing structural base. Firebox emission does
    // not subtract any hole. Missing alpha inside the firebox is conservatively kept solid.
    private static ShapeGeometry MeasureBody(Shapes.Structure s,uint[] pixels,int width,int height)
    {
        var parts=new List<ShapePart>();uint[] previous=null;int bottom=0;
        int archDepth=22;
        if(s.Class=="opening")
        {
            int min=width,max=-1;
            for(int i=0;i<pixels.Length;i++) { if(pixels[i]>>24!=0) { min=Math.Min(min,i%width);max=Math.Max(max,i%width); } }
            // One tile of wall length projects to 22px. Extra opaque width measures its depth;
            // the allocated 44px sprite canvas is not the occupied footprint.
            archDepth=Math.Clamp(max-min+1-22,1,11);
        }
        for(int z=0;z<s.Top;z++)
        {
            var mask=new uint[22];
            for(int y=0;y<22;y++) { for(int x=0;x<22;x++)
            {
                if(s.Cells!=null&&(s.Cells[y]&(1u<<x))==0) { continue; }
                if(s.Class=="opening" && (s.Facing=="south"||s.Facing=="north"?y:x)<22-archDepth) { continue; }
                int px=width/2+x-y,ground=height-22+x+y-21;bool occupied=false;
                for(int dz=0;dz<4;dz++) { int py=ground-z*4-dz;occupied|=px>=0&&px<width&&py>=0&&py<height&&pixels[py*width+px]>>24!=0; }
                if(s.Class=="fire") { foreach(var a in s.Apertures) { int along=s.Facing=="south"||s.Facing=="north"?x:y;if(along>=a.Start&&along<a.End&&z>=a.Sill&&z<a.Lintel) { occupied=true; } } }
                if(occupied) { mask[y]|=1u<<x; }
            } }
            if(previous!=null&&!previous.SequenceEqual(mask)) { Add(previous,bottom,z);bottom=z; }
            previous=mask;
        }
        if(previous!=null) { Add(previous,bottom,s.Top); }
        // Preserve portal/passability metadata without turning the art's transparent skirt
        // into the legacy full-height pier. Air parts do not attenuate or receive light.
        if(s.Class=="opening")
        {
            var legacy=Shapes.GeometryFromStructure(s);
            foreach(var p in legacy.Parts.Where(p=>p.Kind==ShapeIntervalKind.Opening))
                parts.Add(new ShapePart(parts.Count+1,1,new[] {p.X0,p.Y0,p.Z0,p.X1,p.Y1,p.Z1},p.Kind,false,p.Passable,"aperture",p.Cells));
            return new ShapeGeometry("arch-art-column-profile","measured",Shapes.StructureIdentity(s),"none",
                new[] {new ShapeMaterial("opaque",true,true,new ShapeTransmission(0,0,0)),new ShapeMaterial("air",false,false,new ShapeTransmission(255,255,255))},parts.ToArray());
        }
        if(parts.Count==0) { var fallback=Shapes.GeometryFromStructure(s);return new ShapeGeometry("body-compatibility","fallback",fallback.Basis,"none",fallback.Materials,fallback.Parts); }
        return new ShapeGeometry("art-column-profile","measured",Shapes.StructureIdentity(s),"none",
            new[] { new ShapeMaterial("opaque",true,true,new ShapeTransmission(0,0,0)) },parts.ToArray());
        void Add(uint[] cells,int low,int high)
        { if(cells.Any(r=>r!=0)) { parts.Add(new ShapePart(parts.Count+1,0,new[] { 0,0,low,22,22,high },ShapeIntervalKind.Solid,false,false,s.Class=="fire"?"oven-body":"wall-profile",cells)); } }
    }

    internal static bool IsCornerMask(uint[] cells)
    {
        if(cells==null||cells.Length!=22) { return false; }
        for(int dx=1;dx<=11;dx++) { for(int dy=1;dy<=11;dy++)
        {
            uint strip=((1u<<dx)-1)<<(22-dx);bool match=true;
            for(int y=0;y<22;y++) { match&=cells[y]==(y<22-dy?strip:0x3FFFFFu); }
            if(match) { return true; }
        } }
        return false;
    }

    // Fit a connected masonry L from two ordinary box primitives. Keep its inner
    // quadrant empty and its broad faces analytic; a thin fallback mask is only
    // evidence of family/orientation, not a trustworthy measurement of cap depth.
    internal static ShapeGeometry FitCorner(Shapes.Structure s,uint[] pixels,int width,int height,out double best)
    {
        best=0;ShapeGeometry winner=null;
        if(!pixels.Any(p=>p>>24!=0)) { return null; }
        var heights=new[] {s.Top,s.ArtTop}.SelectMany(z=>new[] {z-1,z,z+1}).Where(z=>z>0&&z<=512).Distinct().OrderBy(z=>z);
        for(int dx=1;dx<=12;dx++) { for(int dy=1;dy<=12;dy++) { foreach(int z in heights)
        {
            var parts=new List<ShapePart> {
                new(1,0,new[] {22-dx,0,0,22,22,z},ShapeIntervalKind.Solid,false,false,"corner-x-arm"),
                new(2,0,new[] {0,22-dy,0,22-dx,22,z},ShapeIntervalKind.Solid,false,false,"corner-y-arm") };
            double fit=SilhouetteFit(parts,pixels,width,height);
            if(fit>best)
            { best=fit;winner=new ShapeGeometry("masonry-corner-template","inferred",Shapes.StructureIdentity(s),"none",
                new[] {new ShapeMaterial("opaque",true,true,new ShapeTransmission(0,0,0))},parts.ToArray()); }
        } } }
        return best>=0.93?winner:null;
    }

    // Solid masonry posts have two broad faces, not the jagged side walls of an
    // inverse-alpha voxel extrusion. Fit the existing box primitive at the fixed
    // sprite anchor, retaining only high silhouette agreement. Named wall posts
    // are a bounded material family; lamps, wood, cloth and palisades do not enter.
    internal static ShapeGeometry FitPost(Shapes.Structure s,uint[] pixels,int width,int height,out double best)
    {
        int min=width,max=-1,top=height,bottom=-1;
        for(int i=0;i<pixels.Length;i++) { if(pixels[i]>>24!=0)
        { min=Math.Min(min,i%width);max=Math.Max(max,i%width);top=Math.Min(top,i/width);bottom=Math.Max(bottom,i/width); } }
        best=0;if(max<min||bottom<top||max-min+1>44) { return null; }
        // The ground-facing front corner stays at local(22,22). Content width,
        // not canvas width, seeds the two footprint dimensions independently.
        int seedX=min-width/2+22,seedY=width/2+22-max-1;
        int artHeight=Math.Max(1,(int)Math.Round((bottom-top+1-(max-min+1))/4.0));
        ShapeGeometry winner=null;
        var heights=new[] {s.Top,s.ArtTop,artHeight}.SelectMany(z=>new[] {z-1,z,z+1}).Where(z=>z>0&&z<=512).Distinct().OrderBy(z=>z);
        for(int x=Math.Max(0,seedX-2);x<=Math.Min(21,seedX+2);x++)
        for(int y=Math.Max(0,seedY-2);y<=Math.Min(21,seedY+2);y++)
        foreach(int z in heights)
        {
            var part=new ShapePart(1,0,new[] {x,y,0,22,22,z},ShapeIntervalKind.Solid,false,false,"masonry-post");
            double fit=SilhouetteFit(new List<ShapePart> {part},pixels,width,height);
            if(fit>best)
            {
                best=fit;winner=new ShapeGeometry("masonry-post-prism-template","inferred",Shapes.StructureIdentity(s),"none",
                    new[] {new ShapeMaterial("opaque",true,true,new ShapeTransmission(0,0,0))},new[] {part});
            }
        }
        return best>=0.90?winner:null;
    }

    private static ShapeGeometry FitStair(Shapes.Structure s,int tileHeight,uint[] pixels,int width,int height,out double best)
    {
        ShapeGeometry winner=null;best=0;
        int artHeight=Math.Max(1,(int)Math.Round((height-44)/4.0));
        foreach(int top in new[] { Math.Max(1,s.Top),Math.Max(1,tileHeight),artHeight }.Distinct())
        foreach(string direction in new[] { "north","east","south","west" })
        for(int count=2;count<=Math.Min(8,Math.Max(2,top));count++)
        {
            var parts=new List<ShapePart>();
            for(int step=0;step<count;step++)
            {
                int lo=step*22/count,hi=(step+1)*22/count,z=Math.Max(1,(step+1)*top/count);
                int[] b=direction=="east"?new[] { lo,0,0,hi,22,z }:direction=="west"?new[] { 22-hi,0,0,22-lo,22,z }
                    :direction=="south"?new[] { 0,lo,0,22,hi,z }:new[] { 0,22-hi,0,22,22-lo,z };
                parts.Add(new ShapePart(step+1,0,b,ShapeIntervalKind.Solid,true,false,"tread"));
            }
            double fit=SilhouetteFit(parts,pixels,width,height);
            if(fit>best)
            {
                best=fit;winner=new ShapeGeometry("stair-silhouette-template","measured",Shapes.StructureIdentity(s),direction,
                    new[] { new ShapeMaterial("stair",true,true,new ShapeTransmission(0,0,0)) },parts.ToArray());
            }
        }
        return best>=0.80?winner:null;
    }

    // Project the six faces of each box. Compare complete masks, never auto-align art.
    internal static double SilhouetteFit(List<ShapePart> parts,uint[] pixels,int width,int height)
    {
        var mask=new bool[pixels.Length];
        foreach(var p in parts)
        {
            int[,] vertices=new int[8,2];
            for(int n=0;n<8;n++)
            {
                int x=(n&1)==0?p.X0:p.X1,y=(n&2)==0?p.Y0:p.Y1,z=(n&4)==0?p.Z0:p.Z1;
                vertices[n,0]=width/2+x-y;vertices[n,1]=height-44+x+y-z*4;
            }
            foreach(int[] face in new[] { new[] {0,1,3,2},new[] {4,5,7,6},new[] {0,1,5,4},new[] {2,3,7,6},new[] {0,2,6,4},new[] {1,3,7,5} })
            {
                int x0=face.Min(i=>vertices[i,0]),x1=face.Max(i=>vertices[i,0]),y0=face.Min(i=>vertices[i,1]),y1=face.Max(i=>vertices[i,1]);
                for(int y=Math.Max(0,y0);y<Math.Min(height,y1);y++) { for(int x=Math.Max(0,x0);x<Math.Min(width,x1);x++)
                {
                    int sign=0;bool inside=true;
                    for(int e=0;e<4;e++) { int a=face[e],b=face[(e+1)%4];long cross=(vertices[b,0]-vertices[a,0])*(2L*y+1-2L*vertices[a,1])-(vertices[b,1]-vertices[a,1])*(2L*x+1-2L*vertices[a,0]);
                        int next=Math.Sign(cross);if(next!=0) { if(sign!=0&&sign!=next) { inside=false;break; }sign=next; } }
                    if(inside&&sign!=0) { mask[y*width+x]=true; }
                } }
            }
        }
        int intersection=0,union=0;
        for(int i=0;i<pixels.Length;i++) { bool actual=pixels[i]>>24!=0;if(mask[i]&&actual) { intersection++; }if(mask[i]||actual) { union++; } }
        return union==0?0:(double)intersection/union;
    }
}
