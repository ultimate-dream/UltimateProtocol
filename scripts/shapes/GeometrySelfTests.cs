using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Uohd.World;

internal static class GeometrySelfTests
{
    internal static void ValidateData(string path)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        Shapes.Load(path);watch.Stop();
        int count=0;var graphics=new HashSet<int>();
        foreach(string line in System.IO.File.ReadLines(path))
        {
            if(!line.StartsWith("{")) { continue; }
            using var doc=JsonDocument.Parse(line);
            if(!doc.RootElement.TryGetProperty("geometry",out _)) { continue; }
            int id=Convert.ToInt32(doc.RootElement.GetProperty("id").GetString().Substring(2),16);
            graphics.Add(id);
            var geometry=Shapes.GetGeometry(id);
            if(geometry==null || geometry.Detailed!=(geometry.Confidence!="fallback") || !ReferenceEquals(geometry,Shapes.GetGeometry(id)))
                throw new Exception($"Geometry0x{id:X4} is missing, stale after overrides, or not cached.");
            count++;
        }
        if(count==0) { throw new Exception("No generated shape geometry records."); }
        Console.WriteLine($"Shape data: {count} geometry records for {graphics.Count} cached graphics, {Shapes.Count} legacy collision masks; load {watch.ElapsedMilliseconds}ms.");
    }
    private static int checks;
    private const int U=ShapeGeometry.Unit;
    private static ShapePoint P(int x,int y,int z)=>new(x*U,y*U,z*U);
    private static void Check(bool condition,string why) { checks++;if(!condition) { throw new Exception("FAIL: "+why); } }
    private static void Throws(Action action,string why) { try { action(); } catch(FormatException) { Check(true,why);return; }throw new Exception("FAIL: "+why); }
    private static ShapeMaterial Stone()=>new("stone",true,true,new ShapeTransmission(0,0,0));
    private static ShapePart Box(int id,int material,int x0,int y0,int z0,int x1,int y1,int z1,bool support=false)=>new(id,material,new[] { x0,y0,z0,x1,y1,z1 },ShapeIntervalKind.Solid,support,false,"test");
    private static ShapeGeometry Geometry(params ShapePart[] parts)=>new("test","reviewed",null,"none",new[] { Stone() },parts);
    internal static void Run()
    {
        checks=0;
        Check(!new ShapeGeometry("window-compatibility","fallback",null,"none",new[] {Stone()},Array.Empty<ShapePart>()).Detailed,
            "explicit fallback records never advertise detailed visual receivers");
        var layers=Geometry(Box(1,0,0,0,0,22,22,2,true),Box(2,0,0,0,10,22,22,12,true));
        var spans=new List<ShapeColumnSpan>();layers.AppendColumn(11,11,spans);
        Check(spans.Count==2&&spans[0].Top==2*U&&spans[1].Bottom==10*U,"separate solids preserve air beneath an overhead slab");
        Check(layers.Transmission(P(-1,11,6),P(23,11,6)).Clear,"ray through the space under a slab");
        Check(layers.Transmission(P(11,11,20),P(11,11,0)).Dark,"changing ray height hits the slab");
        ShapeRayHit hit;
        Check(layers.TrySupport(11*U,11*U,2*U,2*U,2*U,5*U,0,out hit)&&hit.Position.Z==2*U,"support never snaps to unreachable overhead floor");
        Check(!layers.TrySupport(11*U,11*U,2*U,2*U,2*U,10*U,0,out hit),"support checks headroom");

        var glass=new ShapeMaterial("glass",true,false,new ShapeTransmission(128,200,255));
        var window=new ShapeGeometry("test","reviewed",null,"none",new[] { Stone(),glass },new[] {
            Box(1,0,0,8,0,22,14,5),Box(2,0,0,8,15,22,14,20),Box(3,0,0,8,5,4,14,15),Box(4,0,18,8,5,22,14,15),Box(5,1,4,11,5,18,11,15) });
        var transmission=window.Transmission(P(11,0,10),P(11,22,10));
        Check(transmission.Red==128&&transmission.Green==200&&transmission.Blue==255,"glazing transmission applied once at a sheet crossing");
        Check(window.Transmission(P(11,22,10),P(11,0,10)).Red==128,"light passes both ways");
        Check(window.Trace(P(11,0,10),P(11,22,10),ShapeQuery.Collision,out hit)&&hit.MaterialIndex==1,"glass blocks a body despite transmitting light");
        Check(window.Transmission(P(0,0,10),P(0,22,10)).Dark,"jamb blocks light");
        Check(window.Transmission(P(2,0,10),P(20,22,10)).Red==128,"oblique ray within the aperture passes");
        Check(window.Transmission(P(0,0,10),P(8,22,10)).Dark,"wall depth clips an oblique ray on the reveal");
        Check(window.Transmission(P(11,8,5),P(11,0,7)).Clear,"outward ray leaving a receiver does not self-shadow");
        var panes=new ShapeGeometry("test","reviewed",null,"none",new[] { glass },new[] { Box(1,0,0,8,0,22,8,20),Box(2,0,0,14,0,22,14,20) });
        Check(panes.Transmission(P(11,0,10),P(11,22,10)).Red==64,"successive panes accumulate attenuation");
        var disconnected=new uint[22];disconnected[0]=disconnected[1]=disconnected[10]=disconnected[11]=0x3FFFFF;
        var splitPane=new ShapeGeometry("test","reviewed",null,"none",new[] {glass},new[] {new ShapePart(1,0,new[] {0,0,0,22,22,10},ShapeIntervalKind.None,false,false,"masked-glass",disconnected)});
        Check(splitPane.Transmission(P(11,-1,5),P(11,23,5)).Red==64,"disjoint crossings within one masked material attenuate separately");
        var joined=Enumerable.Range(0,22).Select(y=>y<10?0x7FFu:0x3FFFFFu).ToArray();
        var joinedPane=new ShapeGeometry("test","reviewed",null,"none",new[] {glass},new[] {new ShapePart(1,0,new[] {0,0,0,22,22,10},ShapeIntervalKind.None,false,false,"masked-glass",joined)});
        Check(joinedPane.Transmission(P(-1,11,5),P(23,11,5)).Red==128,"compiled rectangle seams do not apply transmission twice");

        // Synthetic art with two separate bounded transparent panes, not their shared bounds.
        var paneStructure=new Shapes.Structure {Class="opening",Facing="south",Top=20};
        var paneArt=Enumerable.Repeat(0xFF888888u,44*112).ToArray();
        foreach(int start in new[] {4,9}) { for(int along=start;along<start+3;along++)
        { for(int z=8;z<12;z++) { for(int dz=0;dz<4;dz++) { paneArt[(90+along-4*z-dz)*44+along]=0; } } } }
        var measured=GeometryGenerator.MeasurePanes(paneStructure,paneArt,44,112);
        Check(measured.Apertures.Count==2&&measured.Apertures.All(p=>p.End-p.Start==3),"bounded image panes retain the solid mullion between them");
        var measuredGeometry=Shapes.GeometryFromStructure(measured);
        Check(measuredGeometry.Transmission(P(8,-1,10),P(8,23,10)).Dark&&measuredGeometry.Transmission(P(5,-1,10),P(5,23,10)).Clear,"generated pane contour, not bounding rectangle, controls light");

        var cavityStructure=new Shapes.Structure {Class="opening",Facing="south",Top=20};
        var visibleGap=new Shapes.Structure {Class="opening",Facing="south",Top=20};
        visibleGap.Apertures.Add(new Shapes.StructuralAperture {Start=10,End=14,Sill=9,Lintel=15});
        var cavity=GeometryGenerator.MeasureCavity(cavityStructure,visibleGap,Enumerable.Repeat(0xFF888888u,44*112).ToArray(),44,112);
        Check(cavity.Source=="single-pane-cavity-template"&&cavity.Confidence=="inferred","single pane records inferred tunnel provenance");
        Check(cavity.TryArtSurface(44,112,7,51,out hit)&&hit.NormalX>0&&hit.NormalY==0,"opaque inner jamb maps to a cavity side rather than front wall");
        Check(cavity.Transmission(P(12,5,12),hit.Position).Clear,"interior source reaches the visible inner jamb through its real cavity");
        Check(cavity.TryArtSurface(44,112,10,72,out hit)&&hit.NormalZ>0&&hit.Position.Z==5*U,"opaque sill is a recessed upward-facing shelf");
        Check(cavity.Transmission(P(12,5,12),hit.Position).Clear,"interior source reaches the sill without a receiver offset hack");
        var multiCavity=GeometryGenerator.MeasureCavity(paneStructure,measured,paneArt,44,112);
        Check(multiCavity.Source=="bounded-pane-profile","single-pane inversion never expands across a measured mullion");

        var postBox=Geometry(Box(1,0,12,12,0,22,22,10));
        var postArt=new uint[44*62];
        for(int y=0;y<62;y++) { for(int x=0;x<44;x++) { if(postBox.TryArtSurface(44,62,x,y,out _)) { postArt[y*44+x]=0xFF888888; } } }
        var fittedPost=GeometryGenerator.FitPost(new Shapes.Structure {Class="wall",Top=10,ArtTop=10},postArt,44,62,out double postFit);
        Check(fittedPost!=null&&postFit>=0.90&&fittedPost.Parts.Length==1&&fittedPost.Parts[0].Cells==null,"masonry post uses a single high-fit prism, not stitched voxel faces");
        Check(fittedPost.TryArtSurface(44,62,14,33,out hit)&&hit.NormalY>0&&hit.NormalX==0,"post marked side retains its signed broad-face normal");
        Check(fittedPost.Transmission(P(16,30,7),hit.Position).Clear&&fittedPost.Transmission(P(16,0,7),P(16,23,7)).Dark,"post receives from its front and blocks a through-body ray");
        Check(GeometryGenerator.FitPost(new Shapes.Structure {Class="wall",Top=10},new uint[44*62],44,62,out _)==null,"empty post art retains fallback");

        var cornerBox=Geometry(Box(1,0,12,0,0,22,22,10),Box(2,0,0,12,0,12,22,10));
        var cornerArt=new uint[44*73];
        for(int y=0;y<73;y++) { for(int x=0;x<44;x++) { if(cornerBox.TryArtSurface(44,73,x,y,out _)) { cornerArt[y*44+x]=0xFF888888; } } }
        var cornerMask=Enumerable.Range(0,22).Select(y=>y<20?0x300000u:0x3FFFFFu).ToArray();
        Check(GeometryGenerator.IsCornerMask(cornerMask)&&!GeometryGenerator.IsCornerMask(Enumerable.Repeat(0x3FFFFFu,22).ToArray()),"corner family detection requires two bounded wall arms");
        var fittedCorner=GeometryGenerator.FitCorner(new Shapes.Structure {Class="wall",Top=10,ArtTop=12,Cells=cornerMask},cornerArt,44,73,out double cornerFit);
        Check(fittedCorner!=null&&cornerFit>=0.93&&fittedCorner.Parts.Length==2&&fittedCorner.Parts.All(p=>p.Cells==null),"corner fitter retains two broad analytic box arms");
        Check(fittedCorner.TryArtSurface(44,73,41,14,out hit)&&hit.NormalX>0&&hit.NormalY==0&&hit.NormalZ==0,"corner seam pixel belongs to broad positive X face");
        Check(fittedCorner.Transmission(P(33,-11,8),hit.Position).Clear,"reported source reaches corner face without an offset hack");
        Check(fittedCorner.Transmission(P(5,5,-1),P(5,5,15)).Clear&&fittedCorner.Transmission(P(23,5,5),P(11,5,5)).Dark,"corner keeps empty inner quadrant and opaque outer wall");
        Check(GeometryGenerator.FitCorner(new Shapes.Structure {Class="wall",Top=10},new uint[44*73],44,73,out _)==null,"empty corner art retains fallback");

        var stair=Geometry(Box(1,0,0,0,0,7,22,2,true),Box(2,0,7,0,0,14,22,4,true),Box(3,0,14,0,0,22,22,6,true));
        Check(stair.TrySupport(3*U,11*U,0,2*U,0,3*U,0,out hit)&&hit.Position.Z==2*U&&hit.PartId==1,"lowest tread has its own support height and identity");
        Check(stair.TrySupport(10*U,11*U,2*U,2*U,0,3*U,0,out hit)&&hit.Position.Z==4*U&&hit.PartId==2,"next tread stays distinct");
        Check(!stair.TrySupport(18*U,11*U,0,2*U,0,3*U,0,out hit),"controller step limit still applies");
        Check(stair.SweepBox(P(-2,11,1),P(10,11,1),U/2,U/2,2*U,out hit)&&hit.NormalX<0,"body sweep hits a riser");
        Check(!stair.SweepBox(P(1,11,2),P(5,11,2),U/4,U/4,2*U,out hit),"motion along a tread is not a floor collision");
        var suspended=Geometry(Box(1,0,0,0,8,22,22,10,true));
        Check(suspended.Transmission(P(-1,11,5),P(23,11,5)).Clear,"suspended stair/slab leaves open space below");
        Check(suspended.TrySurface(P(11,11,0),P(11,11,20),out hit)&&hit.NormalZ<0&&hit.Position.Z==8*U,"underside is an independent receiving surface");
        Check(suspended.TrySurface(P(11,11,20),P(11,11,0),out hit)&&hit.NormalZ>0&&hit.Position.Z==10*U,"top is an independent receiving surface");

        var slope=new ShapeGeometry("test","reviewed",null,"east",new[] { Stone() },new[] { new ShapePart(1,0,new[] {0,0,0,22,22,12},ShapeIntervalKind.Solid,true,false,"slope",null,new[] {1,12,1}) });
        Check(slope.TrySurface(P(11,11,20),P(11,11,0),out hit)&&hit.Position.Z==6*U+U/2&&hit.NormalX==-11&&hit.NormalZ==22,"analytic slope preserves height and normal");
        var solid=Geometry(Box(1,0,0,0,0,22,22,10));
        Check(solid.TryArtSurface(44,84,22,40,out hit),"inverse isometric ray hits own art geometry");
        double px=22+(double)hit.Position.X/U-(double)hit.Position.Y/U;
        double py=84-44+(double)hit.Position.X/U+(double)hit.Position.Y/U-4.0*hit.Position.Z/U;
        Check(Math.Abs(px-22.5)<0.01&&Math.Abs(py-40.5)<0.01,"receiver reprojects to the original pixel centre without alignment shifts");
        long allocated=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) { solid.TryArtSurface(44,84,22,40,out hit);window.Transmission(P(11,0,10),P(11,22,10)); }
        Check(GC.GetAllocatedBytesForCurrentThread()==allocated,"art surface and transmission hot paths allocate zero bytes");

        Shapes.Load("/nonexistent/shapes.jsonl");
        Shapes.Parse("{\"id\":\"0x1\",\"structure\":{\"class\":\"block\",\"top\":2},\"volumes\":[{\"box\":[-11,-11,10,10]}]}",false);
        var before=Shapes.Rows(1,Shapes.Purpose.Collide).ToArray();
        var g=Geometry(Box(1,0,0,0,0,22,22,10));
        string record=JsonSerializer.Serialize(new {id="0x1",geometry=GeometryGenerator.Record(g)});
        Shapes.Parse(record,false);
        Check(Shapes.Rows(1,Shapes.Purpose.Collide).SequenceEqual(before)&&Shapes.GetStructure(1).Top==2,"new geometry leaves legacy masks and structure unchanged");
        Check(Shapes.GetGeometry(1).Parts[0].Z1==10,"versioned geometry loaded independently");
        Throws(()=>Shapes.Parse(record.Replace("\"version\":1","\"version\":99"),false),"unknown geometry versions fail closed");
        Throws(()=>Shapes.Parse(record.Replace("\"bounds\":[0,0,0,22,22,10]","\"bounds\":[0,0,0,22,22,10.5]"),false),"fractional geometry bounds rejected");
        Throws(()=>Geometry(Box(1,0,0,0,0,22,22,1),Box(1,0,0,0,2,22,22,3)),"duplicate surface part IDs rejected");
        Throws(()=>new ShapePart(1,0,new[] {0,0,0,22,22,1},ShapeIntervalKind.Solid,false,false,"bad",new uint[21]),"invalid masks rejected");

        var basis=Shapes.GetStructure(1);
        var based=new ShapeGeometry("test","reviewed",Shapes.StructureIdentity(basis),"none",g.Materials,g.Parts);
        Shapes.Parse(JsonSerializer.Serialize(new { id="0x1",geometry=GeometryGenerator.Record(based) }),false);
        Shapes.Parse("{\"id\":\"0x1\",\"structure\":{\"class\":\"block\",\"top\":4}}",true);
        Check(!Shapes.GetGeometry(1).Detailed&&Shapes.GetGeometry(1).Parts[0].Z1==4,"changed structural override invalidates derived geometry");
        Console.WriteLine($"Shape geometry: {checks} checks passed; deterministic integer geometry and allocation-free lighting queries.");
    }
}
