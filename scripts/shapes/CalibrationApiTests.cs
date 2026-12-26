using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text.Json;using Uohd.World;
internal static class CalibrationApiTests
{
 const int U=1024;
 internal static void Run(List<DoorLeafGenerator.Leaf> leaves,string output)
 {
  var checks=new List<object>();var failures=new List<string>();void Check(string n,bool p,object e=null){checks.Add(new{name=n,pass=p,evidence=e});if(!p)failures.Add(n);}
  foreach(var l in leaves)
  {
   int exact=0,proxySameCell=0,rayEquivalent=0,normalSame=0;double worst=0;
   for(int y=0;y<l.Height;y++)for(int x=0;x<l.Width;x++)if(l.Pixels[y*l.Width+x]>>24!=0&&l.Geometry.TryArtSurface(l.Width,l.Height,x,y,out var r))
   {exact++;var c=l.Geometry.ArtCalibration;if(c.TryToArtProxy(r.Position,out var p)){double px=l.Width/2.0+(p.X-p.Y)/(double)U,py=l.Height-44+(p.X+p.Y-4.0*p.Z)/U;worst=Math.Max(worst,Math.Max(Math.Abs(px-x-.5),Math.Abs(py-y-.5)));if((int)Math.Floor(px)==x&&(int)Math.Floor(py)==y)proxySameCell++;}
    if(l.Proxy.Geometry.TryArtRay(l.Width,l.Height,x+.5,y+.5,out var pa,out var pb)&&c.TryToModel(pa,out var a)&&c.TryToModel(pb,out var b)&&l.Geometry.TrySurface(a,b,out var raw)&&Math.Abs(raw.Position.X-r.Position.X)<=8&&Math.Abs(raw.Position.Y-r.Position.Y)<=8&&Math.Abs(raw.Position.Z-r.Position.Z)<=8){rayEquivalent++;if(raw.NormalX==r.NormalX&&raw.NormalY==r.NormalY&&raw.NormalZ==r.NormalZ)normalSame++;}
   }
   Check($"{l.Id:X4} every opaque exact hit via public unbounded inverse selects same alpha cell",proxySameCell==exact&&worst<.02,new{exact,proxySameCell,worst});Check($"{l.Id:X4} transformed proxy view rays and finite art rays same physical hit",rayEquivalent==exact&&normalSame==exact,new{exact,rayEquivalent,normalSame});
  }
  bool Reject(Action a){try{a();return false;}catch(FormatException){return true;}}
  Check("zero source span rejected",Reject(()=>new ShapeArtCalibration(new[]{0,0,0,0,U,U},new[]{0,0,0,U,U,U})));Check("reversed axis rejected",Reject(()=>new ShapeArtCalibration(new[]{U,0,0,0,U,U},new[]{0,0,0,U,U,U})));Check("unbounded extreme scale rejected",Reject(()=>new ShapeArtCalibration(new[]{0,0,0,U,U,U},new[]{0,0,0,5*U,U,U})));Check("invalid box dimensions rejected",Reject(()=>new ShapeArtCalibration(new[]{0,0,0,U,U},new[]{0,0,0,U,U,U})));
  var source=new[]{0,0,0,U,U,U};var target=new[]{U,U,U,2*U,2*U,2*U};var c0=new ShapeArtCalibration(source,target);source[0]=-U;target[3]=4*U;Check("calibration arrays cloned and public bounds immutable values",c0.ArtProxyMin.X==0&&c0.ModelMax.X==2*U);c0.TryToModel(new(-U,-2*U,-3*U),out var negative);Check("negative overhang not clamped",negative.X==0&&negative.Y==-U&&negative.Z==-2*U);
  var leaf=leaves[0];string record=JsonSerializer.Serialize(new{id="0x7E40",geometry=GeometryRecordWriter.Version3(leaf.Geometry)});Check("calibration rejects lower schema versions",Reject(()=>Shapes.Parse(record.Replace("\"version\":4","\"version\":3"),false)));Check("next unsupported schema version rejected",Reject(()=>Shapes.Parse(record.Replace("\"version\":4","\"version\":5"),false)));
  Shapes.Load(output+"/shapes.jsonl");Check("reviewed46 records roundtrip while excluded metal pair stays fallback",leaves.Where(l=>l.Id!=0x681&&l.Id!=0x682).All(l=>Shapes.GetGeometry(l.Id).HasArtCalibration)&&!Shapes.GetGeometry(0x681).Detailed&&!Shapes.GetGeometry(0x682).Detailed);
  File.WriteAllText(output+"/calibration-api-tests.json",JsonSerializer.Serialize(new{checks=checks.Count,failures,results=checks},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine($"Calibration API:{checks.Count} checks,{failures.Count} failures");if(failures.Count>0)throw new Exception(failures[0]);
 }
}
