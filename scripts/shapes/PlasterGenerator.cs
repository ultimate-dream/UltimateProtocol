using System;using System.Collections.Generic;using System.Linq;using System.Text.Json;using ClassicUO.Assets;using Uohd.World;
// Reviewed closed timber/plaster panels only. Raw-art classification and assembly
// fixtures accompany adoption; flags and silhouette fit cannot establish a cavity.
internal static class PlasterGenerator
{
 internal static readonly int[] ReviewedIds={0x0127,0x0130,0x0133,0x0136,0x0137,0x0138,0x014A};
 internal static LowMasonryGenerator.Fit GenerateOne(UOFileManager files,int id)
 {
  var s=Shapes.GetStructure(id);var tile=files.TileData.StaticData[id];
  if(!ReviewedIds.Contains(id)||s==null||(tile.Name??"").Trim().ToLowerInvariant()!="plaster wall"||(tile.Flags&TileFlag.Wall)==0||(tile.Flags&(TileFlag.Door|TileFlag.Window))!=0||s.Apertures.Count!=0)throw new InvalidOperationException("Reviewed closed plaster input changed.");
  var a=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var pixels=a.Pixels.ToArray();int low=Math.Max(1,s.Top-3)*1024,high=(s.Top+3)*1024;
  var fit=GeometryGenerator.IsCornerMask(s.Cells)?LowMasonryGenerator.FitCorner(s,pixels,a.Width,a.Height,low,high):LowMasonryGenerator.FitStrip(s,pixels,a.Width,a.Height,low,high);
  if(fit==null||fit.IoU<.98)throw new InvalidOperationException("Reviewed plaster contour changed.");return fit;
 }
 internal static IEnumerable<string> Generate(UOFileManager files)
 {
  foreach(int id in ReviewedIds){var fit=GenerateOne(files,id);GeometryGenerator.Report.Add(new{id=$"0x{id:X4}",status="closed-plaster-refinement",fit.Kind,fit.Depth,height=fit.Height/1024.0,fit.IoU});yield return JsonSerializer.Serialize(new{id=$"0x{id:X4}",geometry=GeometryRecordWriter.Version3(fit.Geometry)});}
 }
}
