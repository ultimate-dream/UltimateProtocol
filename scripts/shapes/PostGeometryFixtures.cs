using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.World;

// Isolated real-art review for masonry posts; does not sync data or start a client.
internal static class PostGeometryFixtures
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
        foreach(int id in new[] {0x00CC,0x00DF,0x015B,0x0161,0x0167,0x016A,0x016B,0x01D2,0x0202,0xAD8C})
        {
            var g=Shapes.GetGeometry(id);var art=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            bool post=id!=0x016A;
            Check($"profile_{id:X4}",g!=null&&g.Detailed&&g.Source==(post?"masonry-post-prism-template":"art-column-profile"),new {g?.Source,g?.Confidence});
            if(g==null) { continue; }
            int opaque=0,mapped=0,tops=0,xFaces=0,yFaces=0;
            for(int y=0;y<art.Height;y++) { for(int x=0;x<art.Width;x++)
            {
                if(art.Pixels[y*art.Width+x]>>24==0) { continue; }opaque++;
                if(g.TryArtSurface(art.Width,art.Height,x,y,out var hit))
                { mapped++;if(hit.NormalZ>0) { tops++; }else if(hit.NormalX!=0) { xFaces++; }else { yFaces++; } }
            } }
            Check($"receivers_{id:X4}",mapped>=opaque*0.90&&tops>0&&xFaces>0&&yFaces>0,new {opaque,mapped,tops,xFaces,yFaces});
            if(!post) { continue; }
            var p=g.Parts.Single();
            Check($"single_prism_{id:X4}",p.Cells==null&&p.Role=="masonry-post"&&p.X1==22&&p.Y1==22,
                new {bounds=new[] {p.X0,p.Y0,p.Z0,p.X1,p.Y1,p.Z1}});
            var a=new ShapePoint((p.X0+p.X1)*U/2,-U,p.Z1*U/2);
            var b=new ShapePoint(a.X,23*U,a.Z);
            Check($"opaque_body_{id:X4}",g.Transmission(a,b).Dark,"post keeps one continuous opaque body");
        }
        var target=Shapes.GetGeometry(0x016B);
        bool found=target.TryArtSurface(44,62,14,33,out var receiver);
        Check("marked_016B_face",found&&receiver.NormalY>0&&receiver.NormalX==0&&receiver.NormalZ==0,
            new {artPixel=new[] {14,33},receiver.Position,receiver.NormalX,receiver.NormalY,receiver.NormalZ,receiver.PartId});
        var source=new ShapePoint(16*U,30*U,7*U);
        long facing=(long)(source.X-receiver.Position.X)*receiver.NormalX+(long)(source.Y-receiver.Position.Y)*receiver.NormalY+(long)(source.Z-receiver.Position.Z)*receiver.NormalZ;
        Check("marked_016B_source_path",found&&facing>0&&target.Transmission(source,receiver.Position).Clear,
            new {source,facing,transmission=target.Transmission(source,receiver.Position)});
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output,JsonSerializer.Serialize(new {failed,results},new JsonSerializerOptions {WriteIndented=true,IncludeFields=true}));
        Console.WriteLine($"Masonry post geometry: {results.Count} real-art checks, {failed} failures -> {output}");
        if(failed!=0) { throw new Exception("Masonry post geometry checks failed."); }
    }
}
