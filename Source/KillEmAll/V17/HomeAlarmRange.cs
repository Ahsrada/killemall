using System;
using Verse;

namespace KillEmAll;

internal sealed class HomeAlarmRange
{
    private readonly int width;
    private readonly int height;
    private readonly int[] coverage;
    private BoolGrid cachedGrid;
    private int cachedRadius;
    private int cachedHomeCount;

    internal HomeAlarmRange(int width, int height)
    {
        this.width = width;
        this.height = height;
        coverage = new int[(width + 1) * height];
    }

    internal bool Contains(IntVec3 cell) => coverage[cell.z * (width + 1) + cell.x] > 0;

    internal void Invalidate() => cachedGrid = null;

    internal void Refresh(Area home, int radius)
    {
        BoolGrid grid = home.InnerGrid;
        // Clear bypasses per-cell updates, but it changes the count unless Home is already empty.
        int homeCount = grid.TrueCount;
        if (ReferenceEquals(cachedGrid, grid) && cachedRadius == radius && cachedHomeCount == homeCount)
            return;

        cachedGrid = null;
        Rebuild(grid, radius, homeCount);
        cachedGrid = grid;
        cachedRadius = radius;
        cachedHomeCount = homeCount;
    }

    private void Rebuild(BoolGrid grid, int radius, int homeCount)
    {
        Array.Clear(coverage);
        if (homeCount == 0)
            return;

        var reach = new int[radius + 1];
        for (int dz = 0; dz <= radius; dz++)
            reach[dz] = (int)Math.Sqrt(radius * radius - dz * dz);

        for (int z = 0; z < height; z++)
        {
            int rowStart = z * width;
            int x = 0;
            while (x < width)
            {
                if (!grid[rowStart + x])
                {
                    x++;
                    continue;
                }
                int start = x;
                while (x < width && grid[rowStart + x])
                    x++;

                // A horizontal run of Home cells covers one interval on each nearby row.
                for (int row = Math.Max(0, z - radius); row <= Math.Min(height - 1, z + radius); row++)
                {
                    int dx = reach[Math.Abs(row - z)];
                    int offset = row * (width + 1);
                    coverage[offset + Math.Max(0, start - dx)]++;
                    coverage[offset + Math.Min(width, x + dx)]--;
                }
            }
        }

        for (int z = 0; z < height; z++)
        {
            int count = 0;
            for (int x = 0; x < width; x++)
            {
                int index = z * (width + 1) + x;
                count += coverage[index];
                coverage[index] = count;
            }
        }
    }
}
