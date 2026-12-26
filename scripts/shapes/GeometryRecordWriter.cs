using System.Collections.Generic;
using System.Linq;
using Uohd.World;

// Version 3 adds exact convex solids and placed-assembly metadata; calibrated
// art uses version 4. Keep established encodings exact for uncalibrated records.
internal static class GeometryRecordWriter
{
    internal static object Version3(ShapeGeometry g)
    {
        var record=new Dictionary<string,object>
        {
            ["version"]=g.HasArtCalibration?4:3,["source"]=g.Source,["confidence"]=g.Confidence,["basis"]=g.Basis,["ascent"]=g.Ascent
        };
        if(g.RoofPitch>=0)record.Add("roofPitch",g.RoofPitch);
        if(g.HasArtCalibration)record.Add("artCalibration",new{source=new[]{g.ArtCalibration.ArtProxyMin.X,g.ArtCalibration.ArtProxyMin.Y,g.ArtCalibration.ArtProxyMin.Z,g.ArtCalibration.ArtProxyMax.X,g.ArtCalibration.ArtProxyMax.Y,g.ArtCalibration.ArtProxyMax.Z},target=new[]{g.ArtCalibration.ModelMin.X,g.ArtCalibration.ModelMin.Y,g.ArtCalibration.ModelMin.Z,g.ArtCalibration.ModelMax.X,g.ArtCalibration.ModelMax.Y,g.ArtCalibration.ModelMax.Z}});
        record.Add("materials",g.Materials.Select(m=>new{name=m.Name,collides=m.Collides,receives=m.Receives,
            transmission=new[]{m.Transmission.Red,m.Transmission.Green,m.Transmission.Blue},backlight=m.Backlight}));
        record.Add("parts",g.Parts.Select(p=>
        {
            var part=new Dictionary<string,object>
            {
                ["id"]=p.Id,["material"]=p.MaterialIndex,["bounds"]=new[]{p.X0,p.Y0,p.Z0,p.X1,p.Y1,p.Z1},
                ["kind"]=p.Kind==ShapeIntervalKind.LowWall?"lowWall":p.Kind==ShapeIntervalKind.SeeThrough?"seeThrough":p.Kind.ToString().ToLowerInvariant(),
                ["support"]=p.Support,["passable"]=p.Passable,["role"]=p.Role
            };
            if(p.Cells!=null)part.Add("cells",p.Cells.Select(r=>r.ToString("X6")));
            if(p.TopPlane!=null)part.Add("topPlane",p.TopPlane);
            if(p.Polygon!=null)
            {
                part.Add("polygon",p.Polygon);
                if(p.PolygonScale!=1)part.Add("polygonScale",p.PolygonScale);
                if(p.HalfOpenEdges)part.Add("halfOpenEdges",true);
            }
            if(p.OpticalGroup!=0)part.Add("opticalGroup",p.OpticalGroup);
            if(p.Prism!=null)part.Add("prism",new{footprint=p.Prism.Footprint,lower=p.Prism.Lower,upper=p.Prism.Upper});
            return part;
        }));
        return record;
    }
}
