using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using ClassicUO.Assets;
using ClassicUO.Utility;
using Uohd.World;

// Rebuild the reviewed finite leaves from raw art, check the shipped records,
// then exercise physical and art-proxy queries against the actual house map.
internal static class DoorGeometryFixtures
{
    internal static void Run(string assets, string data, string report)
    {
        string output = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report)), "doors");
        Directory.CreateDirectory(output);
        Directory.CreateDirectory(Path.Combine(output, "art"));
        byte[] raw = File.ReadAllBytes(data);
        var lines = new List<(int Start, int Length)>();
        int start = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] != '\n') continue;
            lines.Add((start, i + 1 - start));
            start = i + 1;
        }
        if (start != raw.Length || lines.Count < 46)
            throw new InvalidDataException("Door fixtures require the complete generated JSONL data.");
        var ids = new HashSet<int>();
        foreach (var line in lines.Skip(lines.Count - 46))
        {
            using var doc = JsonDocument.Parse(raw.AsMemory(line.Start, line.Length));
            int id = Convert.ToInt32(doc.RootElement.GetProperty("id").GetString(), 16);
            if (!DoorLeafGenerator.Reviewed(id) || !doc.RootElement.TryGetProperty("geometry", out _) || !ids.Add(id))
                throw new InvalidDataException("The reviewed 46 door records must remain the append-only tail.");
        }
        File.WriteAllBytes(Path.Combine(output, "base-shapes.jsonl"), raw.Take(lines[lines.Count - 46].Start).ToArray());
        Shapes.Load(data);
        var files = new UOFileManager((ClientVersion)((7 << 24) | (117 << 8) | 33), Path.GetFullPath(assets));
        files.TileData.Load();
        files.Arts.Load();
        string map = Path.Combine(output, "house-map.json");
        File.WriteAllText(map, PlasterAssemblyFixtures.ReadMap(files));
        var leaves = DoorLeafGenerator.Generate(files, output);
        var failures = new List<string>();
        foreach (var leaf in leaves.Where(l => DoorLeafGenerator.Reviewed(l.Id)))
        {
            if (JsonSerializer.Serialize(GeometryRecordWriter.Version3(leaf.Geometry)) !=
                JsonSerializer.Serialize(GeometryRecordWriter.Version3(Shapes.GetGeometry(leaf.Id))))
                failures.Add($"{leaf.Id:X4} shipped geometry differs from the reviewed generator");
        }
        if (!raw.SequenceEqual(File.ReadAllBytes(Path.Combine(output, "shapes.jsonl"))))
            failures.Add("All data, including the preserved prefix, must reproduce exactly");
        if (failures.Count != 0) throw new InvalidDataException(string.Join("\n", failures));
        DoorTests.Run(leaves, output);
        DoorAssemblyTests.Run(leaves, output, map);
        CalibrationApiTests.Run(leaves, output);
        var checks = new[] { "tests.json", "assembly-tests.json", "calibration-api-tests.json" }
            .Select(name => { using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, name))); return doc.RootElement.GetProperty("checks").GetInt32(); }).ToArray();
        File.WriteAllText(report, JsonSerializer.Serialize(new { checks = checks.Sum() + 47, failures, reviewedLeaves = 46, rigidPairs = 23, exactDataReproduction = true, queryChecks = checks[0], assemblyChecks = checks[1], calibrationChecks = checks[2] }, new JsonSerializerOptions { WriteIndented = true }));
        Shapes.Load(data);
        Console.WriteLine($"Door geometry: {checks.Sum() + 47} checks, 0 failures; 46 exact shipped records");
    }
}
