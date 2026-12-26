using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text.Json;using Uohd.World;using ClassicUO.Assets;using SixLabors.ImageSharp;using SixLabors.ImageSharp.PixelFormats;
internal static class DoorLeafGenerator
{
 // Only these reviewed families are adopted. 0681/0682 stay together as
 // fallback because 0682 has no legacy nominal top for a physical assembly.
 internal static bool Reviewed(int id)=>id>=0x675&&id<=0x684&&id!=0x681&&id!=0x682||id>=0x6A5&&id<=0x6B4||id>=0x6E5&&id<=0x6F4;
 internal static IEnumerable<string> Records(UOFileManager files)
 {
  foreach(var leaf in Generate(files).Where(l=>Reviewed(l.Id)))
  {
   GeometryGenerator.Report.Add(new{id=$"0x{leaf.Id:X4}",status="door-leaf-refinement",leaf.Geometry.Source,leaf.Geometry.Confidence,physicalBox=leaf.Box,hinge=leaf.Hinge});
   yield return JsonSerializer.Serialize(new{id=$"0x{leaf.Id:X4}",geometry=GeometryRecordWriter.Version3(leaf.Geometry)});
  }
 }
 const int U=1024;
 internal sealed record Leaf(int Id,int Family,int Facing,bool Open,ShapeGeometry Geometry,DoorArtFitter.Fit Proxy,int Width,int Height,uint[] Pixels,int[] Box,int[] Hinge);
 internal static List<Leaf> Generate(UOFileManager files,string output=null)
 {
  var leaves=new List<Leaf>();var rows=new List<object>();var records=new List<string>();var families=new List<object>();
  foreach(int family in new[]{0x675,0x6A5,0x6E5})
  {
   var proxies=Enumerable.Range(0,16).Select(n=>{int id=family+n;var a=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));return DoorArtFitter.FitOne(Shapes.GetStructure(id),a.Pixels.ToArray(),a.Width,a.Height);}).ToArray();
   int Median(int[] a){Array.Sort(a);return(int)Math.Round((a[3]+a[4])/(2.0*(U/4)))*(U/4);}
   int top=Median(Enumerable.Range(0,8).Select(n=>proxies[n*2].Box[4]).ToArray());int depth=Median(Enumerable.Range(0,8).Select(n=>{var b=proxies[n*2].Box;return n<4?b[3]-b[1]:b[2]-b[0];}).ToArray());families.Add(new{family=$"{family:X4}",height=top/(double)U,span=22,depth=depth/(double)U,hingeDatum="22fine long-axis endpoint; thin-axis pivot bounded by common leaf section and fitted to raw open contour; exact server90degree pivot"});
   for(int facing=0;facing<8;facing++)
   {
    int openedId=family+2*facing+1;var openedArt=files.Arts.GetArt((uint)(openedId+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var openedRaster=new DoorHingeFitter.Raster(openedArt.Pixels.ToArray(),openedArt.Width,openedArt.Height);int hingeThin=0;double hingeScore=-1;
    for(int thin=0;thin<=depth;thin+=U/8){var trial=DoorHingeFitter.Boxes(facing,new[]{0,22*U-depth,depth,thin},top,22*U);var count=openedRaster.Count(trial.open);double score=count.hits/(double)count.union;if(score>hingeScore||score==hingeScore&&Math.Abs(thin-depth/2)<Math.Abs(hingeThin-depth/2)){hingeScore=score;hingeThin=thin;}}
    var b=DoorHingeFitter.Boxes(facing,new[]{0,22*U-depth,depth,hingeThin},top,22*U);
    for(int state=0;state<2;state++)
    {
     int n=facing*2+state,id=family+n;var source=proxies[n].Box;var target=state==0?b.closed:b.open;var s=Shapes.GetStructure(id);var a=files.Arts.GetArt((uint)(id+ArtLoader.MAX_LAND_DATA_INDEX_COUNT));var px=a.Pixels.ToArray();int w=a.Width,h=a.Height;
     var prism=new ShapePrism(new[]{new[]{target[0],target[1]},new[]{target[2],target[1]},new[]{target[2],target[3]},new[]{target[0],target[3]}},new[]{0,0,1,0},new[]{0,0,1,top});
     var calibration=new ShapeArtCalibration(new[]{source[0],source[1],0,source[2],source[3],source[4]},new[]{target[0],target[1],0,target[2],target[3],target[4]});
     var g=new ShapeGeometry("door-leaf-rigid-family-calibrated","inferred",Shapes.StructureIdentity(s),"none",new[]{new ShapeMaterial("opaque-door-leaf",true,true,new(0,0,0))},new[]{new ShapePart(1,0,RoofJointCache.Bounds(prism),ShapeIntervalKind.Solid,false,false,"door-leaf",prism:prism)},artCalibration:calibration);
     leaves.Add(new(id,family,facing,state==1,g,proxies[n],w,h,px,target,b.pivot));records.Add(JsonSerializer.Serialize(new{id=$"0x{id:X4}",geometry=GeometryRecordWriter.Version3(g)}));
     if(output==null)continue; // Full data generation does not write review artifacts.
     using var faces=new Image<Rgba32>(w,h);int hits=0,fringe=0,mask=0;double maxRoundtrip=0;var receiverRows=new List<object>();var errors=new List<object>();var normals=new Dictionary<string,int>();
     for(int y=0;y<h;y++)for(int x=0;x<w;x++)
     {bool alpha=px[y*w+x]>>24!=0,hit=g.TryArtSurface(w,h,x,y,out var r);if(hit)mask++;if(alpha&&hit){hits++;g.TryProjectArtPoint(w,h,r.Position,out double rx,out double ry);maxRoundtrip=Math.Max(maxRoundtrip,Math.Max(Math.Abs(rx-x-.5),Math.Abs(ry-y-.5)));string normal=$"{r.NormalX},{r.NormalY},{r.NormalZ}";normals.TryGetValue(normal,out int count);normals[normal]=count+1;receiverRows.Add(new{x,y,r,rx,ry});}bool near=hit;for(int dy=-1;alpha&&!near&&dy<=1;dy++)for(int dx=-1;dx<=1;dx++)near|=g.TryArtSurface(w,h,x+dx,y+dy,out _);if(alpha&&near)fringe++;if(alpha&&!near)errors.Add(new{x,y});if(alpha)faces[x,y]=!hit?new(255,20,70):r.NormalZ>0?new(60,200,220):r.NormalX!=0?new(230,140,50):new(60,100,230);}
     faces.SaveAsPng($"{output}/art/{id:X4}-calibrated-faces.png");File.WriteAllText($"{output}/{id:X4}-calibrated-receivers.json",JsonSerializer.Serialize(receiverRows,new JsonSerializerOptions{IncludeFields=true}));
     var light=Shapes.Rows(id,Shapes.Purpose.Light);double area=0,missing=0;int missingCells=0,outsideCells=0;var missRows=new List<object>();
     for(int y=(int)Math.Floor(target[1]/(double)U);y<(int)Math.Ceiling(target[3]/(double)U);y++)for(int x=(int)Math.Floor(target[0]/(double)U);x<(int)Math.Ceiling(target[2]/(double)U);x++)
     {long dx=Math.Min((long)(x+1)*U,target[2])-Math.Max((long)x*U,target[0]),dy=Math.Min((long)(y+1)*U,target[3])-Math.Max((long)y*U,target[1]);if(dx<=0||dy<=0)continue;double cellArea=dx*dy/(double)(U*U);area+=cellArea;bool outside=x<0||x>=22||y<0||y>=22;bool coarse=!outside&&(light==null||(light[y]&(1u<<x))!=0);if(!coarse){missing+=cellArea;missingCells++;if(outside)outsideCells++;var p=new ShapePoint((int)((Math.Max((long)x*U,target[0])+Math.Min((long)(x+1)*U,target[2]))/2),(int)((Math.Max((long)y*U,target[1])+Math.Min((long)(y+1)*U,target[3]))/2),0);missRows.Add(new{x,y,area=cellArea,point=p});}}
     rows.Add(new{id=$"{id:X4}",family=$"{family:X4}",facing,open=state==1,width=w,height=h,opaque=proxies[n].Opaque,hits,fringe,mask,falseHits=mask-hits,normals,maxRoundtripErrorPixels=maxRoundtrip,noFringe=errors.Count==0,errors,physicalBox=target.Select(v=>v/(double)U),hinge=b.pivot.Select(v=>v/(double)U),hingeThin=hingeThin/(double)U,rigidOpenDirectIoU=hingeScore,nominalTop=s.Top,physicalTop=top/(double)U,nominalGap=s.Top-top/(double)U,opticalFootprint=new{area,missingArea=missing,missingCells,outsideCells,uncovered=missRows},geometry=GeometryRecordWriter.Version3(g)});
    }
   }
  }
  if(output==null)return leaves;
  File.WriteAllBytes(output+"/calibrated-shapes.jsonl",File.ReadAllBytes(output+"/base-shapes.jsonl").Concat(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",records)+"\n")).ToArray());var reviewed=records.Where(line=>!line.Contains("0x0681")&&!line.Contains("0x0682")).ToArray();File.WriteAllBytes(output+"/shapes.jsonl",File.ReadAllBytes(output+"/base-shapes.jsonl").Concat(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",reviewed)+"\n")).ToArray());
  var maskCases=new List<object>();foreach(var l in leaves.Where(l=>l.Id!=0x681&&l.Id!=0x682)){var box=l.Box;var old=Shapes.Rows(l.Id,Shapes.Purpose.Light);bool added=false;for(int y=(int)Math.Floor(box[1]/(double)U);!added&&y<(int)Math.Ceiling(box[3]/(double)U);y++)for(int x=(int)Math.Floor(box[0]/(double)U);!added&&x<(int)Math.Ceiling(box[2]/(double)U);x++){bool coarse=x>=0&&x<22&&y>=0&&y<22&&(old==null||(old[y]&(1u<<x))!=0);if(coarse)continue;double xx=(Math.Max(x*U,box[0])+Math.Min((x+1)*U,box[2]))/(2.0*U),yy=(Math.Max(y*U,box[1])+Math.Min((y+1)*U,box[3]))/(2.0*U);maskCases.Add(new{id=$"{l.Id:X4}",coarseHomeCell=new[]{x,y},from=new[]{xx,yy,box[4]/(double)U+1},to=new[]{xx,yy,-1},coarseLightCovered=false,expectPhysical="DARK"});added=true;}}File.WriteAllText(output+"/optical-mask-cases.json",JsonSerializer.Serialize(maskCases,new JsonSerializerOptions{WriteIndented=true}));
  File.WriteAllText(output+"/calibrated-assessment.json",JsonSerializer.Serialize(new{families,rows},new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));return leaves;
 }
}
