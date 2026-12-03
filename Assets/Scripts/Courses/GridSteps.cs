using System.Collections.Generic;
using System.IO;
using UnityEngine;

// The walls of a map as lines (MapImport.StepWalls, 2026-12-02): which steps from a cell to its neighbours cross an
// impassable line or the edge of ground nobody can run on, and where a runner stands in a cell whose middle is not free
// (beside a house, in a narrow passage). Read from the end of the map's grid.bytes; maps imported before have none,
// and then everything works as before (the walls are closed cells).
//
// Like TwoLevels, a search finds the steps of its grid by the grid's size (a pathfinder only has the speeds).
public class GridSteps
{
    public readonly int rows, cols;
    readonly byte[] blocked;                                   // per cell, bit d = the step in direction d is blocked
    readonly Dictionary<int, Vector2> offsets;                 // cell -> where in it the runner stands (cells from the middle)

    GridSteps(int rows, int cols, byte[] blocked, Dictionary<int, Vector2> offsets)
    {
        this.rows = rows;
        this.cols = cols;
        this.blocked = blocked;
        this.offsets = offsets;
    }

    // N, NE, E, SE, S, SW, W, NW, as AStarPathfinder
    public static int Direction(int dx, int dy)
    {
        if (dx == 0) return dy > 0 ? 0 : 4;
        if (dx > 0) return dy > 0 ? 1 : dy == 0 ? 2 : 3;
        return dy < 0 ? 5 : dy == 0 ? 6 : 7;
    }

    // Whether the step from (x, y) by (dx, dy) (each -1, 0 or 1) crosses a wall. Steps longer than one cell, or off the
    // grid, are not checked here.
    public bool Blocked(int x, int y, int dx, int dy)
    {
        if (x < 0 || y < 0 || x >= cols || y >= rows || (dx == 0 && dy == 0)) return false;
        if (dx < -1 || dx > 1 || dy < -1 || dy > 1) return false;
        return (blocked[y * cols + x] & (1 << Direction(dx, dy))) != 0;
    }

    public bool Blocked(Vector2Int from, Vector2Int to) => Blocked(from.x, from.y, to.x - from.x, to.y - from.y);

    // Opens the step from (x, y) by (dx, dy) both ways: a tunnel or a bridge through the wall (Tunnels, when the grid
    // is loaded)
    public void Open(int x, int y, int dx, int dy)
    {
        if (dx < -1 || dx > 1 || dy < -1 || dy > 1 || (dx == 0 && dy == 0)) return;
        int tx = x + dx, ty = y + dy;
        if (x < 0 || y < 0 || x >= cols || y >= rows || tx < 0 || ty < 0 || tx >= cols || ty >= rows) return;
        blocked[y * cols + x] &= (byte)~(1 << Direction(dx, dy));
        blocked[ty * cols + tx] &= (byte)~(1 << Direction(-dx, -dy));
    }

    // Blocks the step from (x, y) by (dx, dy) both ways: the edge of a covered passage (Tunnels.LevelEdge)
    public void Block(int x, int y, int dx, int dy)
    {
        if (dx < -1 || dx > 1 || dy < -1 || dy > 1 || (dx == 0 && dy == 0)) return;
        int tx = x + dx, ty = y + dy;
        if (x < 0 || y < 0 || x >= cols || y >= rows || tx < 0 || ty < 0 || tx >= cols || ty >= rows) return;
        blocked[y * cols + x] |= (byte)(1 << Direction(dx, dy));
        blocked[ty * cols + tx] |= (byte)(1 << Direction(-dx, -dy));
    }

    // Where in cell (x, y) the runner stands, in cells from its middle (zero for most cells)
    public Vector2 Offset(int x, int y)
    {
        if (offsets.Count == 0) return Vector2.zero;
        return offsets.TryGetValue(y * cols + x, out Vector2 o) ? o : Vector2.zero;
    }

    // ---- The grids loaded so far, by size ----
    static readonly List<GridSteps> known = new List<GridSteps>();

    public static GridSteps For(int rows, int cols)
    {
        lock (known)
        {
            foreach (GridSteps s in known) if (s.rows == rows && s.cols == cols) return s;
        }
        return null;
    }

    public static GridSteps For(float[,] grid) => grid == null ? null : For(grid.GetLength(0), grid.GetLength(1));

    // A grid of this size was read: its steps (null when it has none, so an older map of the same size is not mixed up
    // with the one before)
    public static void Set(int rows, int cols, GridSteps steps)
    {
        lock (known)
        {
            known.RemoveAll(s => s.rows == rows && s.cols == cols);
            if (steps != null) known.Add(steps);
        }
    }

    // ---- The section at the end of grid.bytes (MapImport.StepWalls.Write) ----
    const int Magic = 0x50455453;   // "STEP"

    // Reads the section if the reader stands at one; null otherwise
    public static GridSteps Read(BinaryReader reader, int rows, int cols)
    {
        Stream stream = reader.BaseStream;
        if (stream.Length - stream.Position < 12) return null;
        if (reader.ReadInt32() != Magic) return null;
        if (reader.ReadInt32() != 1) return null;
        int packedLength = reader.ReadInt32();
        byte[] packed = reader.ReadBytes(packedLength);
        using (var zip = new System.IO.Compression.DeflateStream(new MemoryStream(packed), System.IO.Compression.CompressionMode.Decompress))
        using (var z = new BinaryReader(zip))
        {
            int n = z.ReadInt32();
            if (n != rows * cols) return null;
            byte[] blocked = z.ReadBytes(n);
            if (blocked.Length != n) return null;
            int count = z.ReadInt32();
            var offsets = new Dictionary<int, Vector2>(count);
            for (int i = 0; i < count; i++)
            {
                int idx = z.ReadInt32();
                float ox = z.ReadSByte() / 254f, oy = z.ReadSByte() / 254f;
                offsets[idx] = new Vector2(ox, oy);
            }
            return new GridSteps(rows, cols, blocked, offsets);
        }
    }
}
