using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text.Json;using Uohd.World;using Uohd.Physics;
internal static class PlasterAssemblyFixtures
{
 internal static void Run(ClassicUO.Assets.UOFileManager files,string data,string output)
 {
const int U=1024;ShapePoint P(double x,double y,double z)=>new((int)Math.Round(x*U),(int)Math.Round(y*U),(int)Math.Round(z*U));
var checks=new List<object>();var failures=new List<string>();void Check(string name,bool pass,object evidence=null){checks.Add(new{name,pass,evidence});if(!pass)failures.Add(name);}
ShapePrism Prism(double x0,double y0,double x1,double y1,int[] lower,int[] upper)=>new(new[]{new[]{(int)(x0*U),(int)(y0*U)},new[]{(int)(x1*U),(int)(y0*U)},new[]{(int)(x1*U),(int)(y1*U)},new[]{(int)(x0*U),(int)(y1*U)}},lower,upper);
ShapePart Part(int id,double x0,double y0,double x1,double y1,double z0,double z1,int material=0)=>new(id,material,new[]{(int)Math.Floor(x0),(int)Math.Floor(y0),(int)Math.Floor(z0),(int)Math.Ceiling(x1),(int)Math.Ceiling(y1),(int)Math.Ceiling(z1)},ShapeIntervalKind.Solid,false,false,"test",prism:Prism(x0,y0,x1,y1,new[]{0,0,1,(int)(z0*U)},new[]{0,0,1,(int)(z1*U)}),opticalGroup:material+1);
ShapeGeometry Geometry(Shapes.Structure s,params ShapePart[] parts)=>new("test","inferred",s==null?null:Shapes.StructureIdentity(s),"none",new[]{new ShapeMaterial("opaque",true,true,new(0,0,0))},parts);
ShapeGeometry Roof(bool slope=false)=>new("test-roof","inferred",null,"none",new[]{new ShapeMaterial("roof",true,true,new(0,0,0))},new[]{new ShapePart(1,0,new[]{0,0,0,22,22,slope?4:1},ShapeIntervalKind.Solid,false,false,"roof",prism:Prism(0,0,22,22,slope?new[]{3,0,22,11*U}:new[]{0,0,1,U/2},slope?new[]{3,0,22,22*U}:new[]{0,0,1,U}))},roofPitch:slope?3:0);
Shapes.Load(data);string mapJson=ReadMap(files);
var cache=new RoofJointCache();var structure=Shapes.GetStructure(0x0130);var wall=Shapes.GetGeometry(0x0130);var roof=Roof();var offset=P(0,0,20);var legacy=cache.Get(structure,roof,offset);var exact=cache.Get(structure,wall,roof,offset);var a=P(11,10,19.75);var b=P(11,25,19.75);
Check("actual measured plaster mounting gap old overload unchanged",legacy!=null&&legacy.Transmission(a,b).Clear&&wall.Transmission(a,b).Clear);
Check("actual measured plaster roof mounting closes optical gap",exact!=null&&exact.Transmission(a,b).Dark&&exact.Transmission(b,a).Dark);
Check("actual mounting finite physical sweep front/back",exact.SweepBox(a,b,U/32,U/32,U/16,out _)&&exact.SweepBox(b,a,U/32,U/32,U/16,out _));
Check("actual mounting does not become art receiver",!exact.TrySurface(a,b,out _));
Check("actual mounting does not become support",!exact.TrySupport(11*U,19*U,18*U,4*U,0,4*U,0,out _));
Check("outside finite wall footprint remains open",exact.Transmission(P(24,10,19.75),P(24,25,19.75)).Clear);
Check("below receiver wall top wall still opaque",wall.Transmission(P(11,10,19),P(11,25,19)).Dark);
Check("above roof remains open",exact.Transmission(P(11,10,22),P(11,25,22)).Clear);
Check("cached old and new overload keys remain separate",ReferenceEquals(legacy,cache.Get(structure,roof,offset))&&ReferenceEquals(exact,cache.Get(structure,wall,roof,offset))&&!ReferenceEquals(legacy,exact));
var fallback=new ShapeGeometry("compat","fallback",wall.Basis,"none",wall.Materials,wall.Parts);
Check("fallback new overload reuses legacy path",ReferenceEquals(legacy,cache.Get(structure,fallback,roof,offset)));
Check("unsupported floating roof never attaches",cache.Get(structure,wall,roof,P(0,0,24))==null);
var lowered=Geometry(structure,Part(1,0,17,22,22,0,18));Check("intermediate cap does not stretch to roof",cache.Get(structure,lowered,roof,offset)==null);
var tooHigh=Geometry(structure,Part(1,0,17,22,22,0,22));Check("cap outside nominal top tolerance ignored",cache.Get(structure,tooHigh,roof,offset)==null);
foreach(bool slope in new[]{false,true})
{
 var r=Roof(slope);var j=cache.Get(structure,wall,r,offset);foreach(double x in new[]{1.0,11,21})
 {double z=19.75;var aa=P(x,10,z);var bb=P(x,25,z);Check($"{slope} mount atX{x} optical both ways",j.Transmission(aa,bb).Dark&&j.Transmission(bb,aa).Dark);Check($"{slope} mount atX{x} physical both ways",j.SweepBox(aa,bb,U/64,U/64,U/32,out _)&&j.SweepBox(bb,aa,U/64,U/64,U/32,out _));}
}
var slopedWallPrism=Prism(0,17,22,22,new[]{0,0,1,0},new[]{1,0,44,858*U});var slopedWall=Geometry(structure,new ShapePart(1,0,new[]{0,17,0,22,22,20},ShapeIntervalKind.Solid,false,false,"sloped-wall",prism:slopedWallPrism));var slopedJoint=cache.Get(structure,slopedWall,Roof(true),offset);
foreach(double x in new[]{1.0,11,21}){double z=19.5+x/44+.125;var aa=P(x,10,z);var bb=P(x,25,z);Check("sloped wall cap mount optical "+x,slopedJoint.Transmission(aa,bb).Dark&&slopedJoint.Transmission(bb,aa).Dark);Check("sloped wall cap sweep "+x,slopedJoint.SweepBox(aa,bb,U/64,U/64,U/32,out _));}
var window=new Shapes.Structure{Class="opening",Top=20,Facing="south"};window.Apertures.Add(new Shapes.StructuralAperture{Start=8,End=14,Sill=4,Lintel=16,Passable=false});var frame=Geometry(window,Part(1,0,17,8,22,0,19.5),Part(2,14,17,22,22,0,19.5),Part(3,8,17,14,22,16,19.5),Part(4,8,17,14,22,0,4));var windowJoint=cache.Get(window,frame,roof,offset);
Check("window open band transmits both ways",frame.Transmission(P(11,10,10),P(11,25,10)).Clear&&windowJoint.Transmission(P(11,10,10),P(11,25,10)).Clear&&windowJoint.Transmission(P(11,25,10),P(11,10,10)).Clear);
Check("window lower sill never stretched into aperture",windowJoint.Transmission(P(11,10,5),P(11,25,5)).Clear);
Check("window header still seals true mounting cap",windowJoint.Transmission(a,b).Dark);
Check("window aperture physical sweep remains clear",!windowJoint.SweepBox(P(11,10,10),P(11,25,10),U/64,U/64,U/32,out _));
var arch=new Shapes.Structure{Class="opening",Top=20,Facing="south"};arch.Apertures.Add(new Shapes.StructuralAperture{Start=8,End=14,Sill=0,Lintel=20,Passable=true});var piers=Geometry(arch,Part(1,0,17,8,22,0,19.5),Part(2,14,17,22,22,0,19.5));var archJoint=cache.Get(arch,piers,roof,offset);Check("open arch no invented upper header",archJoint.Transmission(a,b).Clear&&archJoint.Transmission(P(11,10,20.25),P(11,25,20.25)).Clear);
foreach(bool open in new[]{false,true})foreach(bool rotated in new[]{false,true}){var door=new Shapes.Structure{Class="door",Top=20,Facing=rotated?"east":"south"};var slab=rotated?Part(1,open?20:10,0,open?22:12,22,0,19.5):Part(1,0,open?20:10,22,open?22:12,0,19.5);var dg=Geometry(door,slab);Check($"door open{open} rotated{rotated} no mounting extrusion",cache.Get(door,dg,roof,offset)==null);}
var low=new Shapes.Structure{Class="lowWall",Top=5,Facing="south"};Check("low parapet never becomes roof support wall",cache.Get(low,Geometry(low,Part(1,0,17,22,22,0,4.5)),roof,P(0,0,5))==null);
var filter=new ShapeGeometry("filter","inferred",wall.Basis,"none",new[]{new ShapeMaterial("cloth",false,true,new(128,128,128))},wall.Parts);Check("filtering cap never creates opaque roof seal",cache.Get(structure,filter,roof,offset)==null);
// New overloads require actual opaque, colliding cap pairs. Part0 may not
// lend its material to another roof or wall part.
var noncollidingWall=new ShapeGeometry("paint-wall","inferred",wall.Basis,"none",new[]{new ShapeMaterial("paint",false,true,new ShapeTransmission(0,0,0))},wall.Parts);
Check("new roof overload rejects opaque noncolliding wall cap",cache.Get(structure,noncollidingWall,roof,offset)==null);
Check("old roof overload unchanged after rejected noncolliding cap",ReferenceEquals(legacy,cache.Get(structure,roof,offset))&&legacy.Transmission(P(11,10,20.25),P(11,25,20.25)).Dark);
var capMaterials=new[]{new ShapeMaterial("solid",true,true,new ShapeTransmission(0,0,0)),new ShapeMaterial("filter",true,true,new ShapeTransmission(128,160,192)),new ShapeMaterial("paint",false,true,new ShapeTransmission(0,0,0)),new ShapeMaterial("air",false,false,new ShapeTransmission(255,255,255))};
var capParts=new[]{Part(1,0,0,5,22,.5,1,0),Part(2,6,0,10,22,.5,1,1),Part(3,11,0,15,22,.5,1,2),Part(4,16,0,20,22,.5,1,3)};
var legacyMaterialRows=new List<object>();
for(int first=0;first<4;first++)
{
 var ordered=capParts.Skip(first).Concat(capParts.Take(first)).ToArray();var mixedRoof=new ShapeGeometry("mixed-roof","inferred",null,"none",capMaterials,ordered,roofPitch:0);var mixedJoint=cache.Get(structure,wall,mixedRoof,offset);var oldJoint=cache.Get(structure,mixedRoof,offset);
 Check("mixed roof supported material independent of firstpart "+first,mixedJoint!=null&&mixedJoint.Materials.All(m=>m.Collides&&m.Transmission.Dark&&!m.Receives));
 foreach(var test in new[]{(x:2.0,supported:true),(x:8.0,supported:false),(x:13.0,supported:false),(x:18.0,supported:false)})
 {
  var aa=P(test.x,10,20.25);var bb=P(test.x,25,20.25);bool optical=mixedJoint!=null&&mixedJoint.Transmission(aa,bb).Dark&&mixedJoint.Transmission(bb,aa).Dark;bool physical=mixedJoint!=null&&mixedJoint.SweepBox(aa,bb,U/64,U/64,U/32,out _)&&mixedJoint.SweepBox(bb,aa,U/64,U/64,U/32,out _);
  Check($"mixed roof first{first} X{test.x} retains only supported cap",optical==test.supported&&physical==test.supported);
 }
 legacyMaterialRows.Add(new{first,geometry=GeometryRecordWriter.Version3(oldJoint)});
}
foreach(int index in new[]{1,2,3}){var unsupportedRoof=new ShapeGeometry("unsupported-roof","inferred",null,"none",capMaterials,new[]{capParts[index]},roofPitch:0);Check("new roof overload rejects unsupported only material "+index,cache.Get(structure,wall,unsupportedRoof,offset)==null);}
var wallParts=new[]{Part(1,0,17,10,22,0,19.5,0),Part(2,11,17,22,22,0,19.5,2)};var mixedWall=new ShapeGeometry("mixed-wall","inferred",wall.Basis,"none",capMaterials,wallParts);var mixedWallJoint=cache.Get(structure,mixedWall,roof,offset);
Check("mixed wall uses colliding opaque cap only",mixedWallJoint!=null&&mixedWallJoint.Transmission(P(5,10,19.75),P(5,25,19.75)).Dark&&mixedWallJoint.Transmission(P(16,10,19.75),P(16,25,19.75)).Clear&&!mixedWallJoint.SweepBox(P(16,10,19.75),P(16,25,19.75),U/64,U/64,U/32,out _));
File.WriteAllText(Path.ChangeExtension(output,"legacy-material-baseline.json"),JsonSerializer.Serialize(legacyMaterialRows));
// Differently oriented octagons exercise >8-vertex intersections and exact fan splits.
int[][] octA={new[]{22*U,11*U},new[]{19*U,19*U},new[]{11*U,22*U},new[]{3*U,19*U},new[]{0,11*U},new[]{3*U,3*U},new[]{11*U,0},new[]{19*U,3*U}};int[][] octB={new[]{21*U,15*U},new[]{15*U,21*U},new[]{7*U,21*U},new[]{1*U,15*U},new[]{1*U,7*U},new[]{7*U,1*U},new[]{15*U,1*U},new[]{21*U,7*U}};
var op=new ShapePrism(octA,new[]{0,0,1,0},new[]{0,0,1,(int)(19.5*U)});var ow=Geometry(structure,new ShapePart(1,0,new[]{0,0,0,22,22,20},ShapeIntervalKind.Solid,false,false,"oct-wall",prism:op));var rp=new ShapePrism(octB,new[]{0,0,1,U/2},new[]{0,0,1,U});var orf=new ShapeGeometry("oct-roof","inferred",null,"none",roof.Materials,new[]{new ShapePart(1,0,new[]{0,0,0,22,22,1},ShapeIntervalKind.Solid,false,false,"oct-roof",prism:rp)},roofPitch:0);var oj=cache.Get(structure,ow,orf,offset);Check("large convex intersection decomposes to bounded prisms",oj!=null&&oj.Parts.Length>1&&oj.Parts.All(p=>p.Prism.Footprint.Length<=8));Check("fan join does not leak at shared internal edges",oj.Transmission(P(11,-1,19.75),P(11,23,19.75)).Dark);
for(int n=0;n<2000;n++){cache.Get(structure,wall,roof,offset);exact.Transmission(a,b);exact.SweepBox(a,b,U/64,U/64,U/32,out _);}long before=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++){cache.Get(structure,wall,roof,offset);exact.Transmission(a,b);exact.SweepBox(a,b,U/64,U/64,U/32,out _);}long allocated=GC.GetAllocatedBytesForCurrentThread()-before;Check("cached measured assembly queries allocate zero",allocated==0,new{allocated});
// Exercise the actual shared projectile caller with a joint-only synthetic wall
// (zero-height coarse proxy). It isolates the assembly from the old box blocker.
Shapes.Parse(JsonSerializer.Serialize(new{id="0x7F11",structure=new{@class="wall",top=20,facing="south"}}),false);var ps=Shapes.GetStructure(0x7F11);var pw=Geometry(ps,Part(1,0,17,22,22,0,19.5));Shapes.Parse(JsonSerializer.Serialize(new{id="0x7F11",geometry=GeometryRecordWriter.Version3(pw)}),false);Shapes.Parse(JsonSerializer.Serialize(new{id="0x7F10",geometry=GeometryRecordWriter.Version3(roof)}),false);
var terrain=new JointTerrain();BodyState Body()=>new(){Shape=BodyShape.Spark,X=0,Y=24*SpherePhysics.FineUnit,Z=SpherePhysics.ZToQ(19)+SpherePhysics.ZToQ(1)*15/100,VY=-18*SpherePhysics.FineUnit};var body=Body();Check("projectile uses actual measured mounting cap",SpherePhysics.StepFirework(ref body,terrain));terrain.Wall=false;body=Body();Check("unsupported roof does not add projectile curtain",!SpherePhysics.StepFirework(ref body,terrain));terrain.Wall=true;terrain.Detached=true;body=Body();Check("detached roof leaves mounting gap physically open",!SpherePhysics.StepFirework(ref body,terrain));
var courses=new WallCourseJointCache();var trimStructure=Shapes.GetStructure(0x14A);var trim=Shapes.GetGeometry(0x14A);var course=courses.Get(structure,wall,trimStructure,trim,offset);
Check("stack course measured halfZ seal both optical ways",course!=null&&course.Transmission(a,b).Dark&&course.Transmission(b,a).Dark);
Check("stack course measured halfZ swept sphere both ways",course.SweepBox(a,b,U/64,U/64,U/32,out _)&&course.SweepBox(b,a,U/64,U/64,U/32,out _));
Check("stack seal is neither receiver nor support",!course.TrySurface(a,b,out _)&&!course.TrySupport(11*U,19*U,18*U,4*U,0,4*U,0,out _));
Check("stack seal finite XY",course.Transmission(P(24,10,19.75),P(24,25,19.75)).Clear);
Check("stack seal only actual halfZ gap",course.Transmission(P(11,10,19.25),P(11,25,19.25)).Clear&&course.Transmission(P(11,10,20.25),P(11,25,20.25)).Clear);
Check("stack cache reuse",ReferenceEquals(course,courses.Get(structure,wall,trimStructure,trim,offset)));
Check("stack fallback lower rejected",courses.Get(structure,fallback,trimStructure,trim,offset)==null);
Check("stack fallback upper rejected",courses.Get(structure,wall,trimStructure,new ShapeGeometry("compat","fallback",trim.Basis,"none",trim.Materials,trim.Parts),offset)==null);
Check("stack detached upper placement rejected",courses.Get(structure,wall,trimStructure,trim,P(0,0,22))==null);
Check("stack physical gap greater than oneZ rejected",courses.Get(structure,wall,trimStructure,trim,P(0,0,20.75))==null);
Check("stack exact oneZ gap accepted",courses.Get(structure,wall,trimStructure,trim,P(0,0,20.5))!=null);
Check("stack overlapping faces need no seal",courses.Get(structure,wall,trimStructure,trim,P(0,0,19.25))==null);
Check("stack touching faces need no seal",courses.Get(structure,wall,trimStructure,trim,P(0,0,19.5))==null);
Check("stack disjoint actual XY rejected",courses.Get(structure,wall,trimStructure,trim,P(23,0,20))==null);
Check("stack unrelated decorative upper rejected",courses.Get(structure,wall,new Shapes.Structure{Class="solid",Top=3},trim,offset)==null);
Check("stack door upper rejected",courses.Get(structure,wall,new Shapes.Structure{Class="door",Top=20},trim,offset)==null);
Check("stack actual low trim upper attaches",courses.Get(structure,wall,new Shapes.Structure{Class="lowWall",Top=3},trim,offset)!=null);Check("stack unrelated lower low wall rejected",courses.Get(structure,wall,new Shapes.Structure{Class="lowWall",Top=3},trim,P(0,0,5))==null);Check("stack lower low wall rejected",courses.Get(new Shapes.Structure{Class="lowWall",Top=3},trim,trimStructure,trim,P(0,0,3))==null);
Check("stack porous upper rejected",courses.Get(structure,wall,trimStructure,new ShapeGeometry("cloth","inferred",trim.Basis,"none",filter.Materials,trim.Parts),offset)==null);
Check("stack porous lower rejected",courses.Get(structure,filter,trimStructure,trim,offset)==null);
Check("stack noncolliding upper rejected",courses.Get(structure,wall,trimStructure,new ShapeGeometry("paint","inferred",trim.Basis,"none",new[]{new ShapeMaterial("paint",false,true,new ShapeTransmission(0,0,0))},trim.Parts),offset)==null);
var windowCourse=courses.Get(window,frame,trimStructure,trim,offset);Check("stack window stays open bothways",windowCourse.Transmission(P(11,10,10),P(11,25,10)).Clear&&windowCourse.Transmission(P(11,25,10),P(11,10,10)).Clear);Check("stack window physical aperture stays open",!windowCourse.SweepBox(P(11,10,10),P(11,25,10),U/64,U/64,U/32,out _));Check("stack window true header attaches",windowCourse.Transmission(a,b).Dark);
var archCourse=courses.Get(arch,piers,trimStructure,trim,offset);Check("stack lower arch no invented header",archCourse.Transmission(a,b).Clear&&archCourse.Transmission(b,a).Clear);
var upperArch=Geometry(arch,Part(1,0,17,8,22,0,20),Part(2,14,17,22,22,0,20));var archAbove=courses.Get(structure,wall,arch,upperArch,offset);Check("stack upper arch underside retains opening",archAbove.Transmission(a,b).Clear&&archAbove.Transmission(b,a).Clear);
var upperSloped=Geometry(trimStructure,new ShapePart(1,0,new[]{0,17,0,22,22,4},ShapeIntervalKind.Solid,false,false,"sloped-trim",prism:Prism(0,17,22,22,new[]{1,0,44,0},new[]{1,0,44,132*U})));
var slopeCourse=courses.Get(structure,slopedWall,trimStructure,upperSloped,offset);foreach(double x in new[]{1.0,11,21}){double z=19.75+x/44;var aa=P(x,10,z);var bb=P(x,25,z);Check("stack parallel sloped cap optical "+x,slopeCourse.Transmission(aa,bb).Dark&&slopeCourse.Transmission(bb,aa).Dark);Check("stack parallel sloped cap sweep "+x,slopeCourse.SweepBox(aa,bb,U/64,U/64,U/32,out _)&&slopeCourse.SweepBox(bb,aa,U/64,U/64,U/32,out _));}
for(int n=0;n<2000;n++){courses.Get(structure,wall,trimStructure,trim,offset);course.Transmission(a,b);course.SweepBox(a,b,U/64,U/64,U/32,out _);}before=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++){courses.Get(structure,wall,trimStructure,trim,offset);course.Transmission(a,b);course.SweepBox(a,b,U/64,U/64,U/32,out _);}allocated=GC.GetAllocatedBytesForCurrentThread()-before;Check("cached course queries allocate zero",allocated==0,new{allocated});
// Compound/L caps preserve the open quadrant instead of joining their hull.
var cornerStructure=Shapes.GetStructure(0x127);var corner=Shapes.GetGeometry(0x127);var cornerCourse=courses.Get(cornerStructure,corner,cornerStructure,corner,offset);
Check("compound L cap south arm optical",cornerCourse.Transmission(P(11,10,19.75),P(11,25,19.75)).Dark);
Check("compound L cap east arm optical",cornerCourse.Transmission(P(10,11,19.75),P(25,11,19.75)).Dark);
Check("compound L open inner quadrant retained",cornerCourse.Transmission(P(3,3,19.75),P(12,12,19.75)).Clear&&!cornerCourse.SweepBox(P(3,3,19.75),P(12,12,19.75),U/64,U/64,U/32,out _));
Check("reversed lower/upper placements cannot extrude downward",courses.Get(trimStructure,trim,structure,wall,P(0,0,-20))==null);
Check("adjacent touching side faces do not manufacture area",courses.Get(structure,wall,trimStructure,trim,P(22,0,20))==null);
Check("adjacent unrelated perpendicular face cannot manufacture cap",courses.Get(structure,wall,trimStructure,Geometry(trimStructure,Part(1,22,0,27,17,0,3)),offset)==null);
var compoundUpper=Geometry(trimStructure,Part(1,0,17,8,22,0,3),Part(2,14,17,22,22,0,3));var compoundCourse=courses.Get(structure,wall,trimStructure,compoundUpper,offset);Check("compound upper separated caps keep centre gap",compoundCourse.Transmission(a,b).Clear&&compoundCourse.Transmission(P(4,10,19.75),P(4,25,19.75)).Dark&&compoundCourse.Transmission(P(18,10,19.75),P(18,25,19.75)).Dark);
foreach(var origin in new[]{P(0,0,0),P(1496*22,1723*22,6),P(-22,-44,-5)})
{
 var worldA=new ShapePoint(origin.X+a.X,origin.Y+a.Y,origin.Z+a.Z);var worldB=new ShapePoint(origin.X+b.X,origin.Y+b.Y,origin.Z+b.Z);var localA=new ShapePoint(worldA.X-origin.X,worldA.Y-origin.Y,worldA.Z-origin.Z);var localB=new ShapePoint(worldB.X-origin.X,worldB.Y-origin.Y,worldB.Z-origin.Z);
 Check("translated actual course bidirectional "+origin.X,course.Transmission(localA,localB).Dark&&course.Transmission(localB,localA).Dark&&course.SweepBox(localA,localB,U/64,U/64,U/32,out _)&&course.SweepBox(localB,localA,U/64,U/64,U/32,out _));
}
var repeatedStructure=new Shapes.Structure{Class="wall",Top=3,Facing="south"};var repeated=Geometry(repeatedStructure,Part(1,0,17,22,22,0,2.5));var repeatedJoint=courses.Get(repeatedStructure,repeated,repeatedStructure,repeated,P(0,0,3));
for(int n=0;n<4;n++)
{
 double z=n*3+2.75;var aa=P(11,10,z);var bb=P(11,25,z);var localA=new ShapePoint(aa.X,aa.Y,aa.Z-n*3*U);var localB=new ShapePoint(bb.X,bb.Y,bb.Z-n*3*U);Check("repeated stack finite gap both optical ways "+n,repeatedJoint.Transmission(localA,localB).Dark&&repeatedJoint.Transmission(localB,localA).Dark);Check("repeated stack finite gap both physical ways "+n,repeatedJoint.SweepBox(localA,localB,U/64,U/64,U/32,out _)&&repeatedJoint.SweepBox(localB,localA,U/64,U/64,U/32,out _));Check("repeated stack does not lengthen seal "+n,repeatedJoint.Transmission(P(11,10,3.25),P(11,25,3.25)).Clear);
}
// Exercise the actual shared projectile assembly without any roof present.
Shapes.Parse(JsonSerializer.Serialize(new{id="0x7F12",structure=new{@class="lowWall",top=3,facing="south"}}),false);Shapes.Parse(JsonSerializer.Serialize(new{id="0x7F12",geometry=GeometryRecordWriter.Version3(new ShapeGeometry(trim.Source,trim.Confidence,Shapes.StructureIdentity(Shapes.GetStructure(0x7F12)),"none",trim.Materials,trim.Parts))}),false);
Shapes.Parse(JsonSerializer.Serialize(new{id="0x7F13",structure=new{@class="lowWall",top=3,facing="south"}}),false);Shapes.Parse(JsonSerializer.Serialize(new{id="0x7F13",geometry=GeometryRecordWriter.Version3(Geometry(Shapes.GetStructure(0x7F13),Part(1,-22,17,0,22,0,3)))}),false);
var courseTerrain=new CourseTerrain();body=Body();Check("projectile actual course caller no roof needed",SpherePhysics.StepFirework(ref body,courseTerrain));body=Body();body.Y=5*SpherePhysics.FineUnit;body.VY=18*SpherePhysics.FineUnit;Check("projectile actual course reverse direction",SpherePhysics.StepFirework(ref body,courseTerrain));courseTerrain.UpperTile=1;body=Body();Check("projectile finite neighbouring upper overhang",SpherePhysics.StepFirework(ref body,courseTerrain));courseTerrain.Detached=true;body=Body();Check("projectile detached course remains clear",!SpherePhysics.StepFirework(ref body,courseTerrain));courseTerrain.Detached=false;courseTerrain.Upper=false;body=Body();Check("projectile absent upper remains clear",!SpherePhysics.StepFirework(ref body,courseTerrain));
// Real placed wall/roof assemblies from the user's house and inn survey.
var mapRows=new List<object>();int realMounts=0;using(var maps=JsonDocument.Parse(mapJson))foreach(var site in maps.RootElement.EnumerateArray())
{
 var placements=site.GetProperty("pieces").EnumerateArray().Select(e=>new {Id=Convert.ToInt32(e.GetProperty("id").GetString(),16),X=e.GetProperty("x").GetInt32(),Y=e.GetProperty("y").GetInt32(),Z=e.GetProperty("z").GetInt32()}).ToArray();
 foreach(var w in placements.Where(p=>new[]{0x127,0x130,0x133,0x136,0x137,0x138,0x14A}.Contains(p.Id)))
 {
  var wg=Shapes.GetGeometry(w.Id);var ws=Shapes.GetStructure(w.Id);
  foreach(var r in placements.Where(p=>Math.Abs(p.X-w.X)<=1&&Math.Abs(p.Y-w.Y)<=1))
  {
   var rg=Shapes.GetGeometry(r.Id);if(rg==null||rg.RoofPitch<0)continue;var off=P((r.X-w.X)*22,(r.Y-w.Y)*22,r.Z-w.Z);var joint=cache.Get(ws,wg,rg,off);if(joint==null)continue;
   int sampled=0;foreach(var wp in wg.Parts){var q=wp.Prism;if(q==null)continue;double cx=q.Footprint.Average(p=>p[0])/(double)U,cy=q.Footprint.Average(p=>p[1])/(double)U;double lo=(q.Upper[0]*cx+q.Upper[1]*cy+q.Upper[3]/(double)U)/q.Upper[2];
    foreach(var roofPart in rg.Parts){var pr=roofPart.Prism;if(pr==null)continue;var relative=P(cx-off.X/(double)U,cy-off.Y/(double)U,0);bool inside=pr.Planes.Skip(2).All(f=>(long)f.X*relative.X+(long)f.Y*relative.Y<=f.D);if(!inside)continue;double hi=(pr.Lower[0]*relative.X/(double)U+pr.Lower[1]*relative.Y/(double)U+pr.Lower[3]/(double)U)/pr.Lower[2]+off.Z/(double)U;if(hi-lo<.1)continue;double z=(hi+lo)/2;bool y=ws.Facing=="south";var aa=P(cx-(y?0:10),cy-(y?10:0),z);var bb=P(cx+(y?0:10),cy+(y?10:0),z);bool optical=joint.Transmission(aa,bb).Dark&&joint.Transmission(bb,aa).Dark;bool physical=joint.SweepBox(aa,bb,U/64,U/64,U/32,out _)&&joint.SweepBox(bb,aa,U/64,U/64,U/32,out _);Check("real map mount "+site.GetProperty("site").GetString()+$" {w.Id:X4}@{w.X},{w.Y},{w.Z} roof{r.Id:X4}@{r.X},{r.Y},{r.Z}",optical&&physical);sampled++;realMounts++;mapRows.Add(new{site=site.GetProperty("site").GetString(),wall=$"{w.Id:X4}@{w.X},{w.Y},{w.Z}",roof=$"{r.Id:X4}@{r.X},{r.Y},{r.Z}",localSource=aa,localTarget=bb,lo,hi,optical,physical});}
   }
  }
 }
}
// Audit stacked wall courses too: measured wall ends must not open a seam
// beneath a trim course whose legacy base still equals the nominal wall top.
var stackRows=new List<object>();using(var maps=JsonDocument.Parse(mapJson))foreach(var site in maps.RootElement.EnumerateArray())
{
 var pieces=site.GetProperty("pieces").EnumerateArray().Select(e=>new {Id=Convert.ToInt32(e.GetProperty("id").GetString(),16),X=e.GetProperty("x").GetInt32(),Y=e.GetProperty("y").GetInt32(),Z=e.GetProperty("z").GetInt32()}).ToArray();
 foreach(var w in pieces.Where(p=>new[]{0x127,0x130,0x133,0x136,0x137,0x138}.Contains(p.Id)))
 {
  if(!pieces.Any(q=>q.X==w.X&&q.Y==w.Y&&q.Z==w.Z+20&&q.Id==0x14A))continue;var ws=Shapes.GetStructure(w.Id);bool y=ws.Facing=="south";var aa=P((w.X*22-11)+(y?11:9.5),(w.Y*22-11)+(y?9.5:11),w.Z+19.75);var bb=P((w.X*22-11)+(y?11:29.5),(w.Y*22-11)+(y?29.5:11),w.Z+19.75);bool blocked=false;
  foreach(var q in pieces){var qg=Shapes.GetGeometry(q.Id);if(qg==null)continue;var qo=P(q.X*22-11,q.Y*22-11,q.Z);var aLocal=new ShapePoint(aa.X-qo.X,aa.Y-qo.Y,aa.Z-qo.Z);var bLocal=new ShapePoint(bb.X-qo.X,bb.Y-qo.Y,bb.Z-qo.Z);blocked|=qg.Transmission(aLocal,bLocal).Dark;}
  foreach(var q in pieces){var qs=Shapes.GetStructure(q.Id);if(qs==null)continue;foreach(var r in pieces.Where(r=>Math.Abs(r.X-q.X)<=1&&Math.Abs(r.Y-q.Y)<=1)){var rg=Shapes.GetGeometry(r.Id);if(rg==null||rg.RoofPitch<0)continue;var j=cache.Get(qs,Shapes.GetGeometry(q.Id),rg,P((r.X-q.X)*22,(r.Y-q.Y)*22,r.Z-q.Z));if(j==null)continue;var qo=P(q.X*22-11,q.Y*22-11,q.Z);blocked|=j.Transmission(new ShapePoint(aa.X-qo.X,aa.Y-qo.Y,aa.Z-qo.Z),new ShapePoint(bb.X-qo.X,bb.Y-qo.Y,bb.Z-qo.Z)).Dark;}}
  bool blockedWithCourse=blocked;foreach(var lower in pieces){var ls=Shapes.GetStructure(lower.Id);if(ls==null)continue;foreach(var upper in pieces.Where(p=>Math.Abs(p.X-lower.X)<=1&&Math.Abs(p.Y-lower.Y)<=1)){var j=courses.Get(ls,Shapes.GetGeometry(lower.Id),Shapes.GetStructure(upper.Id),Shapes.GetGeometry(upper.Id),P((upper.X-lower.X)*22,(upper.Y-lower.Y)*22,upper.Z-lower.Z));if(j==null)continue;var qo=P(lower.X*22-11,lower.Y*22-11,lower.Z);var al=new ShapePoint(aa.X-qo.X,aa.Y-qo.Y,aa.Z-qo.Z);var bl=new ShapePoint(bb.X-qo.X,bb.Y-qo.Y,bb.Z-qo.Z);blockedWithCourse|=j.Transmission(al,bl).Dark;}}
  Check($"real stacked course seam {w.Id:X4}@{w.X},{w.Y},{w.Z}",blockedWithCourse);stackRows.Add(new{site=site.GetProperty("site").GetString(),wall=$"{w.Id:X4}@{w.X},{w.Y},{w.Z}",source=aa,target=bb,blocked,blockedWithCourse});
 }
}
File.WriteAllText(Path.ChangeExtension(output,"stack-audit.json"),JsonSerializer.Serialize(stackRows,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
Check("actual-map measured mount coverage exercised",realMounts==6,new{realMounts});File.WriteAllText(Path.ChangeExtension(output,"real-map-tests.json"),JsonSerializer.Serialize(mapRows,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
var doorwayRows=new List<object>();using(var maps=JsonDocument.Parse(mapJson))
{
 var house=maps.RootElement.EnumerateArray().Single(s=>s.GetProperty("site").GetString()=="house_doors");var pieces=house.GetProperty("pieces").EnumerateArray().Select(e=>new {Id=Convert.ToInt32(e.GetProperty("id").GetString(),16),X=e.GetProperty("x").GetInt32(),Y=e.GetProperty("y").GetInt32(),Z=e.GetProperty("z").GetInt32()}).ToArray();var all=new List<(ShapeGeometry g,ShapePoint origin)>();
 foreach(var p in pieces){var g=Shapes.GetGeometry(p.Id);if(g!=null)all.Add((g,P(p.X*22-11,p.Y*22-11,p.Z)));}
 foreach(var lower in pieces){var ls=Shapes.GetStructure(lower.Id);if(ls==null)continue;var lg=Shapes.GetGeometry(lower.Id);foreach(var upper in pieces.Where(p=>Math.Abs(p.X-lower.X)<=1&&Math.Abs(p.Y-lower.Y)<=1)){var ug=Shapes.GetGeometry(upper.Id);if(ug==null)continue;var off=P((upper.X-lower.X)*22,(upper.Y-lower.Y)*22,upper.Z-lower.Z);var j=ug.RoofPitch>=0?cache.Get(ls,lg,ug,off):courses.Get(ls,lg,Shapes.GetStructure(upper.Id),ug,off);if(j!=null)all.Add((j,P(lower.X*22-11,lower.Y*22-11,lower.Z)));}}
 foreach(int tileX in new[]{1494,1495})foreach(double z in new[]{10.0,16,25.75,27})
 {
  var aa=P(tileX*22,1723*22-1,z);var bb=P(tileX*22,1723*22+14,z);bool blocked=false,swept=false;foreach(var p in all){var al=new ShapePoint(aa.X-p.origin.X,aa.Y-p.origin.Y,aa.Z-p.origin.Z);var bl=new ShapePoint(bb.X-p.origin.X,bb.Y-p.origin.Y,bb.Z-p.origin.Z);blocked|=p.g.Transmission(al,bl).Dark||p.g.Transmission(bl,al).Dark;swept|=p.g.SweepBox(al,bl,U/64,U/64,U/32,out _)||p.g.SweepBox(bl,al,U/64,U/64,U/32,out _);}Check($"real doorway {tileX},1723 Z{z} "+(z<26?"open":"header solid"),z<26?!blocked&&!swept:blocked&&swept);doorwayRows.Add(new{tileX,z,source=aa,target=bb,blocked,swept});
 }
}
File.WriteAllText(Path.ChangeExtension(output,"doorway-tests.json"),JsonSerializer.Serialize(doorwayRows,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
foreach(bool open in new[]{false,true})foreach(bool rotate in new[]{false,true}){var ds=new Shapes.Structure{Class="door",Top=20,Facing=rotate?"east":"south"};var slab=Geometry(ds,rotate?Part(1,open?20:10,0,open?22:12,22,0,19.5):Part(1,0,open?20:10,22,open?22:12,0,19.5));var unsupportedDoor=new ShapeGeometry(slab.Source,"fallback",slab.Basis,slab.Ascent,slab.Materials,slab.Parts,false);Check($"course unsupported door lower{open} rotate{rotate} rejected",courses.Get(ds,unsupportedDoor,trimStructure,trim,offset)==null);Check($"course open door upper{open} rotate{rotate} rejected",courses.Get(structure,wall,ds,slab,offset)==null);}
for(int n=0;n<300;n++){body=Body();courseTerrain.Upper=true;courseTerrain.UpperTile=0;SpherePhysics.StepFirework(ref body,courseTerrain);}before=GC.GetAllocatedBytesForCurrentThread();for(int n=0;n<1000;n++){body=Body();SpherePhysics.StepFirework(ref body,courseTerrain);}allocated=GC.GetAllocatedBytesForCurrentThread()-before;Check("cached actual projectile course queries allocate zero",allocated==0,new{allocated});
var reportedProbes=new List<object>();var reportedGeometry=Shapes.GetGeometry(0x138);var reportedSource=P(32912,37972,8);var reportedOrigin=P(1496*22-11,1723*22-11,6);foreach(var pixel in new[]{(x:14,y:82),(x:18,y:74)}){bool found=reportedGeometry.TryArtSurface(44,106,pixel.x,pixel.y,out var hit);var target=new ShapePoint(hit.Position.X,hit.Position.Y+2,hit.Position.Z);var world=new ShapePoint(target.X+reportedOrigin.X,target.Y+reportedOrigin.Y,target.Z+reportedOrigin.Z);var sourceLocal=new ShapePoint(reportedSource.X-reportedOrigin.X,reportedSource.Y-reportedOrigin.Y,reportedSource.Z-reportedOrigin.Z);var transmission=reportedGeometry.Transmission(sourceLocal,target);var blockers=new List<string>();using(var maps=JsonDocument.Parse(mapJson))foreach(var site in maps.RootElement.EnumerateArray().Where(s=>s.GetProperty("site").GetString()=="house_doors"))foreach(var placement in site.GetProperty("pieces").EnumerateArray()){int id=Convert.ToInt32(placement.GetProperty("id").GetString(),16);var g=Shapes.GetGeometry(id);if(g==null)continue;var o=P(placement.GetProperty("x").GetInt32()*22-11,placement.GetProperty("y").GetInt32()*22-11,placement.GetProperty("z").GetInt32());var al=new ShapePoint(reportedSource.X-o.X,reportedSource.Y-o.Y,reportedSource.Z-o.Z);var bl=new ShapePoint(world.X-o.X,world.Y-o.Y,world.Z-o.Z);if(g.Transmission(al,bl).Dark)blockers.Add($"{id:X4}@{placement.GetProperty("x")},{placement.GetProperty("y")},{placement.GetProperty("z")}");}Check($"reported0138 art{pixel} own clear+Y",found&&hit.NormalY==1&&hit.NormalX==0&&hit.NormalZ==0&&transmission.Clear);reportedProbes.Add(new{pixel,screen=new{x=644+pixel.x,y=276+pixel.y},hit,source=reportedSource,worldBiasedTarget=world,sourceLocal,transmission,blockers});}File.WriteAllText(Path.ChangeExtension(output,"reported-house-probes.json"),JsonSerializer.Serialize(reportedProbes,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
File.WriteAllText(output,JsonSerializer.Serialize(new{checks=checks.Count,failures,results=checks},new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));Console.WriteLine($"Measured roof/wall assembly: {checks.Count} checks,{failures.Count} failures");if(failures.Count>0)throw new Exception(failures[0]);

 }

 internal static string ReadMap(ClassicUO.Assets.UOFileManager files)
 {
  files.Maps.Load();files.Maps.LoadMap(0);var sites=new List<object>();
  foreach(var site in new[]{("corner_stairs",1458,1727,1464,1729),("house_doors",1492,1722,1500,1730),("bridge",1501,1698,1509,1706),("inn_veranda",1491,1622,1498,1627),("coastal",667,2181,671,2185)})
  {
   var pieces=new List<object>();for(int bx=site.Item2/8;bx<=site.Item4/8;bx++)for(int by=site.Item3/8;by<=site.Item5/8;by++)
   {
    ref var index=ref files.Maps.GetIndex(0,bx,by);if(index.StaticCount==0)continue;index.StaticFile.Seek((long)index.StaticAddress,SeekOrigin.Begin);
    for(int n=0;n<index.StaticCount;n++){var p=index.StaticFile.Read<ClassicUO.Assets.StaticsBlock>();int x=bx*8+p.X,y=by*8+p.Y;if(x>=site.Item2&&x<=site.Item4&&y>=site.Item3&&y<=site.Item5)pieces.Add(new{id=$"0x{p.Color:X4}",x,y,z=(int)p.Z});}
   }
   sites.Add(new{site=site.Item1,pieces});
  }
  return JsonSerializer.Serialize(sites);
 }
private sealed class JointTerrain:ISphereTerrain
{
 public bool Wall=true,Detached;
 public bool GetLand(int x,int y,out int z,out bool impassable){z=-100;impassable=false;return true;}
 public int GetStatics(int x,int y,SphereStatic[] buffer){if(x!=0||y!=0)return 0;buffer[0]=new SphereStatic{Graphic=0x7F10,Z=Detached?24:20,Height=1,Roof=true};if(!Wall)return 1;buffer[1]=new SphereStatic{Graphic=0x7F11,Z=0,Height=0,Impassable=true};return 2;}
}

private sealed class CourseTerrain:ISphereTerrain
{
 public bool Upper=true,Detached;public int UpperTile;
 public bool GetLand(int x,int y,out int z,out bool impassable){z=-100;impassable=false;return true;}
 public int GetStatics(int x,int y,SphereStatic[] buffer){int n=0;if(y!=0)return 0;if(x==0)buffer[n++]=new SphereStatic{Graphic=0x7F11,Z=0,Height=0,Impassable=true};if(Upper&&x==UpperTile)buffer[n++]=new SphereStatic{Graphic=(ushort)(UpperTile==0?0x7F12:0x7F13),Z=Detached?22:20,Height=0,Impassable=true};return n;}
}

}
