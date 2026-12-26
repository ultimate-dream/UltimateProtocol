using System;
using System.Collections.Generic;
using System.IO;
using ClassicUO.Assets;
using Uohd.World;

internal static class GeometryReview
{
    internal static void Write(UOFileManager files,string output)
    {
        int[] ids={0x0163,0x015F,0x0166,0x0169,0x0170,0x0172,0x016D,0x0930,0x0931,0x071F,0x0736,0x0737,0x0749,0x070A,0x0722,0x00D1,0x00CF,0x015A,0x016A,0x016B,0x015B,0x0161,0x0167,0x0202,0x00CC,0x00DF,0x01D2,0xAD8C,0x0164,0x0168,0x0158,0x015E,0x024C};
        ids=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(ids,System.Linq.Enumerable.Concat(TentGenerator.ReviewedIds,LeafGenerator.ReviewedIds)));
        const int cellWidth=280,cellHeight=210,columns=5;
        int width=cellWidth*columns,height=cellHeight*((ids.Length+columns-1)/columns);
        var pixels=new uint[width*height];
        for(int i=0;i<pixels.Length;i++) { pixels[i]=0xFF242424; }
        for(int i=0;i<ids.Length;i++)
        {
            var art=files.Arts.GetArt((uint)(ids[i]+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            var g=Shapes.GetGeometry(ids[i]); if(art.Pixels.IsEmpty||g==null) { continue; }
            int left=i%columns*cellWidth,top=i/columns*cellHeight;
            for(int y=0;y<art.Height;y++) { for(int x=0;x<art.Width;x++)
            {
                uint color=art.Pixels[y*art.Width+x];if(color>>24==0) { continue; }
                Set(left+x+4,top+y+20,color);
                ShapeRayHit hit;
                color=!g.TryArtSurface(art.Width,art.Height,x,y,out hit)?0xFF3030FF:hit.NormalZ>0?0xFF70D070:hit.NormalX!=0?0xFFE0A050:0xFF60C0E0;
                Set(left+x+144,top+y+20,color);
            } }
            // Small binary ID ruler avoids a font dependency; JSON report gives full IDs.
            for(int b=0;b<16;b++) { if((ids[i]&(1<<b))!=0) { for(int y=0;y<4;y++) { for(int x=0;x<4;x++) { Set(left+4+(15-b)*5+x,top+5+y,0xFFD0D0D0); } } } }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
        Program.WritePng(output,pixels,width,height);
        Console.WriteLine($"Geometry art/receiver review: {output} (green tops, blue X faces, amber Y faces, red unmapped; JSON report identifies cells)");
        void Set(int x,int y,uint color) { if(x>=0&&x<width&&y>=0&&y<height) { pixels[y*width+x]=color; } }
    }
}
