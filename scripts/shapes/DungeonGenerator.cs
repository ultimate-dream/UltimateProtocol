using System;using System.Collections.Generic;using System.Text.Json;using System.Linq;using ClassicUO.Assets;using Uohd.World;
// Bounded, visually reviewed closed stone panels/corner/post. Existing families
// keep the fitter's whole-fine depth defaults and original record encoding.
internal static class DungeonGenerator
{
 internal static readonly int[] ReviewedIds={0x0241,0x0242,0x0243,0x0244};
 internal static LowMasonryGenerator.Fit GenerateOne(UOFileManager files,int id)
 {
  var s=Shapes.GetStructure(id);var t=files.TileData.StaticData[id];
  if(!ReviewedIds.Contains(id)||s==null||(t.Name??"").Trim().ToLowerInvariant()!="dungeon wall"||!t.IsWall||t.IsWindow||t.IsDoor||s.Apertures.Count!=0)throw new InvalidOperationException("Reviewed dungeon wall input changed.");
  var a=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var px=a.Pixels.ToArray();int first=a.Width,last=-1;for(int y=0;y<a.Height;y++)for(int x=0;x<a.Width;x++)if(px[y*a.Width+x]>>24!=0){first=Math.Min(first,x);last=Math.Max(last,x);}
  int low=Math.Max(1,s.Top-3)*1024,high=(s.Top+3)*1024;
  var fit=last-first+1<=22?LowMasonryGenerator.FitPost(s,px,a.Width,a.Height,low,high):GeometryGenerator.IsCornerMask(s.Cells)?LowMasonryGenerator.FitCorner(s,px,a.Width,a.Height,low,high):LowMasonryGenerator.FitStrip(s,px,a.Width,a.Height,low,high,256,true);
  if(fit==null||fit.IoU<.995)throw new InvalidOperationException("Reviewed dungeon contour changed.");return fit;
 }
 internal static IEnumerable<string> Generate(UOFileManager files)
 {
  foreach(int id in ReviewedIds){var fit=GenerateOne(files,id);GeometryGenerator.Report.Add(new{id=$"0x{id:X4}",status="dungeon-wall-refinement",fit.Kind,fit.Depth,height=fit.Height/1024.0,fit.IoU});yield return JsonSerializer.Serialize(new{id=$"0x{id:X4}",geometry=GeometryRecordWriter.Version3(fit.Geometry)});}
 }
}
