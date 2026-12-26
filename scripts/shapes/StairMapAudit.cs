using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.Json;using ClassicUO.Assets;using Uohd.World;
internal static class StairMapAudit
{
 internal static void Run(string assets,string data,string output)
 {
  Shapes.Load(data);var files=new UOFileManager((ClassicUO.Utility.ClientVersion)((7<<24)|(117<<8)|33),Path.GetFullPath(assets));files.TileData.Load();
  var ids=new HashSet<int>();for(int id=0;id<files.TileData.StaticData.Length;id++){string n=(files.TileData.StaticData[id].Name??"").ToLowerInvariant();if((n.Split(' ').Contains("stairs")||n.Split(' ').Contains("stair"))&&!n.Contains("cabinet"))ids.Add(id);}
  Run(files,null,ids,output);
 }
 internal static void Run(UOFileManager files,IEnumerable<StairGenerator.Result> results,HashSet<int> allIds,string output)
 {
  var lookup=(results??Array.Empty<StairGenerator.Result>()).ToDictionary(r=>r.Input.Id);var counts=new Dictionary<int,long>();var samples=new Dictionary<int,List<int[]>>();long statics=0;
  files.Maps.Load();files.Maps.LoadMap(0);int width=files.Maps.MapBlocksSize[0,0],height=files.Maps.MapBlocksSize[0,1];
  for(int bx=0;bx<width;bx++)for(int by=0;by<height;by++)
  {ref var index=ref files.Maps.GetIndex(0,bx,by);if(index.StaticCount==0)continue;index.StaticFile.Seek((long)index.StaticAddress,SeekOrigin.Begin);for(int n=0;n<index.StaticCount;n++){var s=index.StaticFile.Read<StaticsBlock>();statics++;int id=s.Color;if(!allIds.Contains(id))continue;counts.TryGetValue(id,out var value);counts[id]=value+1;if(!samples.TryGetValue(id,out var list))samples[id]=list=new();if(list.Count<12)list.Add(new[]{bx*8+s.X,by*8+s.Y,s.Z});}}
  var rows=allIds.OrderBy(id=>id).Select(id=>{var t=files.TileData.StaticData[id];lookup.TryGetValue(id,out var r);var g=r?.Geometry??Shapes.GetGeometry(id);return new{id=$"0x{id:X4}",name=t.Name,placements=counts.GetValueOrDefault(id),reviewed=g?.Detailed==true && g.Ascent!="none",direction=g?.Ascent??"none",treads=g?.Detailed==true?g.Parts.Count(p=>p.Support):0,source=g?.Source,samples=samples.GetValueOrDefault(id)};}).ToArray();
  long total=rows.Sum(r=>r.placements),reviewed=rows.Where(r=>r.reviewed).Sum(r=>r.placements);var groups=rows.GroupBy(r=>new{r.name,r.reviewed,r.direction,r.treads}).Select(g=>new{g.Key.name,g.Key.reviewed,g.Key.direction,g.Key.treads,definitions=g.Count(),placements=g.Sum(r=>r.placements)}).ToArray();
  File.WriteAllText(output,JsonSerializer.Serialize(new{map=0,width=width*8,height=height*8,staticsScanned=statics,namedStairDefinitions=allIds.Count,namedStairPlacements=total,reviewedPlacements=reviewed,fallbackPlacements=total-reviewed,reviewedPlacementPercent=total==0?0:100.0*reviewed/total,groups,rows},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine($"Map0 stair placements: {reviewed}/{total} reviewed ({100.0*reviewed/total:F2}%); scanned {statics} statics.");
 }
}
