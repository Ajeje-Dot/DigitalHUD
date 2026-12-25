using Torpedia;

namespace DigitalHUD;

/// <summary>Where caves open to the sea: carved cells that touch the water above the seabed as it was before the carving.</summary>
internal static class CaveMouths
{
    /// <summary>Openings narrower than this, in cells of one metre, are cracks.</summary>
    private const int MIN_CELLS = 3;

    /// <summary>Behind an opening there must be at least this many carved cells, or it is only a dent.</summary>
    private const int MIN_CAVE = 80;

    /// <summary>Two parts of an opening this close are one.</summary>
    private const int REACH = 2;

    /// <summary>The cells of every opening in the level, and how many openings there are.</summary>
    internal static List<(int X, int Y)> Find(TerrainManager terrain, out int count)
    {
        count = 0;
        List<(int X, int Y)> found = [];
        float[]? line = terrain.SurfaceLine;
        if (line is null || line.Length != terrain.WorldWidth || line.Length == 0)
        {
            return found;
        }
        HashSet<(int X, int Y)> open = [];
        for (int x = 0; x < line.Length; x++)
        {
            int top = (int)MathF.Floor(line[x]);
            // On a cliff an opening can be in the wall, down to where the seabed beside it is.
            float side = MathF.Min(line[Math.Max(x - 1, 0)], line[Math.Min(x + 1, line.Length - 1)]);
            int bottom = Math.Max(terrain.WorldMinY, Math.Min(top, (int)MathF.Floor(side) + 1));
            for (int y = top; y >= bottom; y--)
            {
                if (Carved(terrain, x, y))
                {
                    open.Add((x, y));
                }
            }
        }
        List<(int X, int Y)> mouth = [];
        while (open.Count > 0)
        {
            mouth.Clear();
            (int X, int Y) first = open.First();
            open.Remove(first);
            mouth.Add(first);
            for (int i = 0; i < mouth.Count; i++)
            {
                (int x, int y) = mouth[i];
                for (int dx = -REACH; dx <= REACH; dx++)
                {
                    for (int dy = -REACH; dy <= REACH; dy++)
                    {
                        if (open.Remove((x + dx, y + dy)))
                        {
                            mouth.Add((x + dx, y + dy));
                        }
                    }
                }
            }
            if (mouth.Count >= MIN_CELLS && LeadsSomewhere(terrain, mouth))
            {
                found.AddRange(mouth);
                count++;
            }
        }
        return found;
    }

    /// <summary>The game carves caves as one type and the tunnels between them as the other.</summary>
    private static bool Carved(TerrainManager terrain, int x, int y) =>
        terrain.GetVoxelDataFromWorld(x, y).Type is VoxelType.Cave or VoxelType.Background;

    private static bool LeadsSomewhere(TerrainManager terrain, List<(int X, int Y)> mouth)
    {
        HashSet<(int X, int Y)> seen = [.. mouth];
        Queue<(int X, int Y)> next = new(mouth);
        while (next.TryDequeue(out (int X, int Y) at))
        {
            if (seen.Count >= mouth.Count + MIN_CAVE)
            {
                return true;
            }
            foreach ((int X, int Y) cell in (ReadOnlySpan<(int, int)>)[(at.X + 1, at.Y), (at.X - 1, at.Y), (at.X, at.Y + 1), (at.X, at.Y - 1)])
            {
                if (Carved(terrain, cell.X, cell.Y) && seen.Add(cell))
                {
                    next.Enqueue(cell);
                }
            }
        }
        return false;
    }
}
