using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.World;

// Isolated corner review: explicit cap/side correspondence, not only alpha hit counts.
internal static class CornerGeometryFixtures
{
    internal static void Run(string assets,string shapes,string output)
    {
        const int U=ShapeGeometry.Unit;
        Shapes.Load(shapes);
        var files=new UOFileManager((ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));
        files.TileData.Load();files.Arts.Load();
        var results=new List<object>();int failed=0;
        void Check(string name,bool pass,object evidence)
        { results.Add(new {name,pass,evidence});if(!pass) { failed++; } }
        foreach(int id in new[] {0x0158,0x015E,0x0164,0x0168,0x024C})
        {
            var g=Shapes.GetGeometry(id);var old=Shapes.GeometryFromStructure(Shapes.GetStructure(id));
            var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            Check($"corner_profile_{id:X4}",g!=null&&g.Detailed&&g.Source=="masonry-corner-template"&&g.Parts.Length==2,
                new {g?.Source,g?.Confidence});
            if(g==null) { continue; }
            int opaque=0,mapped=0,edge=0,legacyMapped=0,legacyEdge=0,tops=0,xFaces=0,yFaces=0;
            for(int y=0;y<art.Height;y++) { for(int x=0;x<art.Width;x++)
            {
                if(art.Pixels[y*art.Width+x]>>24==0) { continue; }opaque++;
                if(g.TryArtSurface(art.Width,art.Height,x,y,out var hit))
                { mapped++;if(hit.NormalZ>0) { tops++; }else if(hit.NormalX!=0) { xFaces++; }else { yFaces++; } }
                if(old.TryArtSurface(art.Width,art.Height,x,y,out _)) { legacyMapped++; }
                bool covered=false,oldCovered=false;
                for(int dy=-1;dy<=1;dy++) { for(int dx=-1;dx<=1;dx++)
                { covered|=g.TryArtSurface(art.Width,art.Height,x+dx,y+dy,out _);oldCovered|=old.TryArtSurface(art.Width,art.Height,x+dx,y+dy,out _); } }
                if(covered) { edge++; }if(oldCovered) { legacyEdge++; }
            } }
            Check($"corner_receiver_coverage_{id:X4}",mapped>=opaque*0.95&&edge>=opaque*0.99&&tops>0&&xFaces>0&&yFaces>0,
                new {opaque,mapped,onePixelEdgeCoverage=edge,legacyMapped,legacyOnePixelEdgeCoverage=legacyEdge,tops,xFaces,yFaces});
            Check($"corner_two_broad_arms_{id:X4}",g.Parts.All(p=>p.Cells==null&&p.TopPlane==null&&!p.Support),
                g.Parts.Select(p=>new {p.Id,p.Role,bounds=new[] {p.X0,p.Y0,p.Z0,p.X1,p.Y1,p.Z1}}).ToArray());
            Check($"corner_inner_quadrant_open_{id:X4}",g.Transmission(new(5*U,5*U,-U),new(5*U,5*U,25*U)).Clear,"L interior is not filled by a bounding box");
            Check($"corner_x_arm_opaque_{id:X4}",g.Transmission(new(23*U,5*U,5*U),new(11*U,5*U,5*U)).Dark,"X wall arm remains opaque");
            Check($"corner_y_arm_opaque_{id:X4}",g.Transmission(new(5*U,23*U,5*U),new(5*U,11*U,5*U)).Dark,"Y wall arm remains opaque");
        }
        var corner=Shapes.GetGeometry(0x0164);
        var source=new ShapePoint(33*U,-11*U,8*U); // Reported world source relative to (3655,1219,20).
        int surface=-1,height=-1;
        foreach(var pixel in new[] {(41,14),(40,15),(39,16)})
        {
            bool found=corner.TryArtSurface(44,73,pixel.Item1,pixel.Item2,out var hit);
            long facing=(long)(source.X-hit.Position.X)*hit.NormalX+(long)(source.Y-hit.Position.Y)*hit.NormalY+(long)(source.Z-hit.Position.Z)*hit.NormalZ;
            Check($"marked_corner_face_{pixel.Item1}_{pixel.Item2}",found&&hit.NormalX>0&&hit.NormalY==0&&hit.NormalZ==0&&hit.Position.X==22*U,
                new {pixel,hit.Position,hit.NormalX,hit.NormalY,hit.NormalZ,hit.SurfaceId});
            Check($"marked_corner_light_path_{pixel.Item1}_{pixel.Item2}",found&&facing>0&&corner.Transmission(source,hit.Position).Clear,
                new {source,facing,transmission=corner.Transmission(source,hit.Position)});
            if(surface<0) { surface=hit.SurfaceId;height=hit.Position.Z; }
            else { Check($"corner_flush_plane_{pixel.Item1}_{pixel.Item2}",surface==hit.SurfaceId&&height==hit.Position.Z,"all three seam pixels lie on the same broad face and height"); }
        }
        bool cap=corner.TryArtSurface(44,73,22,20,out var top);
        Check("corner_cap_is_upward",cap&&top.NormalZ>0&&top.Position.Z==10*U,new {top.Position,top.NormalX,top.NormalY,top.NormalZ});
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output,JsonSerializer.Serialize(new {failed,results},new JsonSerializerOptions {WriteIndented=true,IncludeFields=true}));
        Console.WriteLine($"Corner geometry: {results.Count} real-art checks, {failed} failures -> {output}");
        if(failed!=0) { throw new Exception("Corner geometry checks failed."); }
    }
}
