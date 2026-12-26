using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClassicUO.Assets;
using System.Linq;
using Uohd.World;

internal static class RoughMasonryGenerator
{
    internal static readonly int[] ReviewedIds={0xC7,0xC8,0xC9,0xCA,0xCB,0xDC,0xDD,0xDE};
    internal static IEnumerable<string> Generate(UOFileManager files)
    {
        foreach(int id in ReviewedIds)
        {
            var s=Shapes.GetStructure(id);var tile=files.TileData.StaticData[id];
            string name=(tile.Name??"").Trim().ToLowerInvariant();
            if(s==null||(tile.Flags&TileFlag.Wall)==0||(name!="stone wall"&&name!="arrow loop"))continue;
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            if(art.Pixels.IsEmpty||art.Width==0||art.Height<22)continue;
            var pixels=art.Pixels.ToArray();var g=Fit(s,pixels,art.Width,art.Height,out double fit);
            if(g==null){GeometryGenerator.Report.Add(new {id=$"0x{id:X4}",status="fallback",reason="masonry course/corner silhouette fit below threshold",fit});continue;}
            int opaque=0,hits=0;
            for(int y=0;y<art.Height;y++)for(int x=0;x<art.Width;x++)
            {if(pixels[y*art.Width+x]>>24==0)continue;opaque++;if(g.TryArtSurface(art.Width,art.Height,x,y,out _))hits++;}
            GeometryGenerator.Report.Add(new {id=$"0x{id:X4}",status="generated",g.Source,g.Confidence,fit,legacyTop=s.Top,visualTop=g.Parts.Max(p=>p.Z1),parts=g.Parts.Length,opaquePixels=opaque,receiverPixels=hits});
            yield return JsonSerializer.Serialize(new {id=$"0x{id:X4}",geometry=GeometryGenerator.Record(g)},new JsonSerializerOptions {DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull});
        }
    }
    internal static ShapeGeometry Fit(Shapes.Structure s,uint[] pixels,int w,int h,out double score)
    {
        ShapeGeometry body;
        if(GeometryGenerator.IsCornerMask(s.Cells))
        {body=GeometryGenerator.FitCorner(s,pixels,w,h,out score);return body;}
        body=FitStrip(s,pixels,w,h,out score);if(body==null)return null;
        if(s.Class!="opening")return body;
        // A deep narrow nonpassable loop need not show transparent sprite alpha:
        // its isometric view ray can hit an inner reveal. Preserve the existing
        // conservative opening metadata while replacing its coarse body footprint.
        var box=body.Parts[0];var mask=new uint[22];
        for(int y=box.Y0;y<box.Y1;y++)for(int x=box.X0;x<box.X1;x++)mask[y]|=1u<<x;
        var profile=new Shapes.Structure {Class=s.Class,Facing=s.Facing,Top=box.Z1,ArtTop=s.ArtTop,Cells=mask};
        foreach(var a in s.Apertures)profile.Apertures.Add(new Shapes.StructuralAperture {Start=a.Start,End=a.End,Sill=a.Sill,Lintel=a.Lintel,Passable=a.Passable});
        var g=Shapes.GeometryFromStructure(profile);
        return new ShapeGeometry("masonry-loop-prism-template","inferred",Shapes.StructureIdentity(s),"none",g.Materials,g.Parts);
    }
    private static ShapeGeometry FitStrip(Shapes.Structure s,uint[] pixels,int w,int h,out double best)
    {
        best=0;ShapeGeometry winner=null;
        if(!pixels.Any(p=>p>>24!=0)||(s.Facing!="east"&&s.Facing!="south"))return null;
        var heights=new[] {s.Top,s.ArtTop}.SelectMany(z=>new[] {z-1,z,z+1}).Where(z=>z>0&&z<=512).Distinct().OrderBy(z=>z);
        // The long axis is always a complete22-fine wall course. A free post
        // fitter can shorten it to21 and introduce real gaps between placements.
        for(int depth=1;depth<=12;depth++)foreach(int z in heights)
        {
            int[] b=s.Facing=="south"?new[] {0,22-depth,0,22,22,z}:new[] {22-depth,0,0,22,22,z};
            var p=new ShapePart(1,0,b,ShapeIntervalKind.Solid,false,false,s.Top<=8?"parapet-cap":"wall-body");
            double score=GeometryGenerator.SilhouetteFit(new List<ShapePart> {p},pixels,w,h);
            if(score>best)
            {best=score;winner=new ShapeGeometry("masonry-wall-prism-template","inferred",Shapes.StructureIdentity(s),"none",new[] {new ShapeMaterial("opaque",true,true,new(0,0,0))},new[] {p});}
        }
        return best>=.93?winner:null;
    }
}
