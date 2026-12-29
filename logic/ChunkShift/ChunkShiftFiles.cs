using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Fork.logic.ChunkShift;

/// <summary>
///     The Chunk Shift mod's settings. They live in chunkshift.properties inside the world folder, so they
///     stay with the world they shaped. Limits and rounding match the mod.
/// </summary>
public record ShiftSpot(int X, int? Y, int Z, bool Nether)
{
    private const int Limit = 29_000_000;

    public int SpawnX => X - NearestChunkEdge(X);
    public int SpawnZ => Z - NearestChunkEdge(Z);

    private static int NearestChunkEdge(int block) => (int)Math.Floor((block + 8) / 16.0) * 16;

    public static bool TryParse(string x, string y, string z, bool nether, out ShiftSpot spot, out string error)
    {
        spot = null;
        if (!int.TryParse(x?.Trim(), out int px) || !int.TryParse(z?.Trim(), out int pz))
        {
            error = "Enter X and Z as whole numbers.";
            return false;
        }

        if (Math.Abs((long)px) > Limit || Math.Abs((long)pz) > Limit)
        {
            error = $"X and Z must be within +/-{Limit}.";
            return false;
        }

        int? py = null;
        if (!string.IsNullOrWhiteSpace(y))
        {
            if (!int.TryParse(y.Trim(), out int value) || value < -64 || value > 319)
            {
                error = "Y must be between -64 and 319, or left blank.";
                return false;
            }

            py = value;
        }

        spot = new ShiftSpot(px, py, pz, nether);
        error = null;
        return true;
    }
}

public static class ChunkShiftFiles
{
    private const string FileName = "chunkshift.properties";
    private const string OldFileName = "spawnshift.properties";

    public static ShiftSpot Read(string worldPath)
    {
        string file = Existing(worldPath);
        if (file == null)
        {
            return null;
        }

        Dictionary<string, string> values = File.ReadAllLines(file)
            .Where(line => !line.StartsWith("#") && line.Contains('='))
            .Select(line => line.Split('=', 2))
            .GroupBy(pair => pair[0].Trim())
            .ToDictionary(group => group.Key, group => group.Last()[1].Trim());
        values.TryGetValue("x", out string x);
        values.TryGetValue("y", out string y);
        values.TryGetValue("z", out string z);
        values.TryGetValue("nether", out string nether);
        return ShiftSpot.TryParse(x, y, z, string.Equals(nether, "true", StringComparison.OrdinalIgnoreCase),
            out ShiftSpot spot, out _)
            ? spot
            : null;
    }

    public static void Write(string worldPath, ShiftSpot spot)
    {
        Directory.CreateDirectory(worldPath);
        File.WriteAllText(Path.Combine(worldPath, FileName),
            "# Chunk Shift: original coordinates moved to spawn. Do not change after chunks exist.\n" +
            $"x={spot.X}\ny={spot.Y}\nz={spot.Z}\nnether={(spot.Nether ? "true" : "false")}\n");
        Retire(Path.Combine(worldPath, OldFileName));
    }

    /// <summary>Turns shifting off for a world. The files are renamed, not deleted.</summary>
    public static void Remove(string worldPath)
    {
        Retire(Path.Combine(worldPath, FileName));
        Retire(Path.Combine(worldPath, OldFileName));
    }

    public static bool HasChunks(string worldPath) =>
        Directory.Exists(worldPath) &&
        Directory.EnumerateFiles(worldPath, "*.mca", SearchOption.AllDirectories).Any();

    /// <summary>For the notice on screen only. Fork saves the settings with or without the mod.</summary>
    public static bool IsModInstalled(string serverPath)
    {
        string mods = Path.Combine(serverPath, "mods");
        return Directory.Exists(mods) && Directory.GetFiles(mods, "chunkshift-*.jar").Length > 0;
    }

    private static string Existing(string worldPath) =>
        new[] { FileName, OldFileName }.Select(name => Path.Combine(worldPath, name)).FirstOrDefault(File.Exists);

    private static void Retire(string file)
    {
        if (File.Exists(file))
        {
            File.Move(file, file + ".previous", true);
        }
    }
}
