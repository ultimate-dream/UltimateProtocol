using System;
using System.IO;
using ClassicUO.Assets;
using ClassicUO.Utility;

// A reproducible art/tiledata probe, without starting the client or changing its profile.
internal static class ShapeArtProbe
{
    internal static void Run(string[] args)
    {
        var files = new UOFileManager((ClientVersion)((7 << 24) | (117 << 8) | 33), args[1]);
        files.TileData.Load();
        files.Arts.Load();
        Directory.CreateDirectory(args[2]);
        for (int i = 3; i < args.Length; i++)
        {
            int id = Convert.ToInt32(args[i].Replace("0x", ""), 16);
            var tile = files.TileData.StaticData[id];
            var art = files.Arts.GetArt((uint)(id + ArtLoader.MAX_LAND_DATA_INDEX_COUNT));
            Console.WriteLine($"0x{id:X4} {tile.Name}: {art.Width}x{art.Height}, height={tile.Height}, effective={((tile.Flags & TileFlag.Bridge) != 0 ? tile.Height / 2 : tile.Height)}, flags={tile.Flags}");
            if (!art.Pixels.IsEmpty)
                Program.WritePng(Path.Combine(args[2], $"{id:X4}.png"), art.Pixels.ToArray(), art.Width, art.Height);
        }
    }
}
