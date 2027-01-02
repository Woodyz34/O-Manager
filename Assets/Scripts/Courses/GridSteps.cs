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
    readonly ulong[] hasOffset;                                // a bit per cell: it is in offsets (most are not)

    GridSteps(int rows, int cols, byte[] blocked, Dictionary<int, Vector2> offsets)
    {
        this.rows = rows;
        this.cols = cols;
        this.blocked = blocked;
        this.offsets = offsets;
        hasOffset = new ulong[(rows * cols + 63) / 64];
        foreach (int cell in offsets.Keys)
            if (cell >= 0 && cell < rows * cols) hasOffset[cell >> 6] |= 1UL << (cell & 63);
    }

    // ---- Cells cut into pieces (MapImport.StepWalls, 2026-12-10) ----
    // Anders on ML test: "det måste vara ännu mindre remsor ... att man ska kunna få springa igenom och rita igenom".
    // A cell has one runner spot (its node, numbered by the cell: y * cols + x). Where walls cut a cell into pieces,
    // each other piece has a spot of its own: extra nodes, numbered from rows * cols. A step to or from an extra node is
    // in its list of links (it crosses no wall); the steps between cells' own spots are as before (Blocked). Maps
    // imported before have none.
    int[] extraCell;            // extra node - rows * cols -> its cell
    Vector2[] extraOffset;      // where in its cell, in cells from the middle
    float[] extraSpeed;
    int[] linkStart, linkTo;    // extra node e's links: linkTo[linkStart[e] .. linkStart[e + 1])
    Dictionary<int, int[]> extrasBeside;    // cell -> the extra nodes linked to its own spot
    Dictionary<int, ulong> pieceMask;       // cell -> the piece of each of its 4 x 4 small cells (4 bits each, 0 = wall)
    Dictionary<int, byte> mainPiece;        // cell -> the piece its own spot is in
    Dictionary<int, int[]> piecesOf;        // cell -> per piece (index = piece number) its extra node, -1 none

    public int CellCount => rows * cols;
    public int ExtraCount => extraCell != null ? extraCell.Length : 0;
    public bool HasPieces => ExtraCount > 0;

    public bool IsExtra(int node) => node >= rows * cols;
    public int CellOfNode(int node) => node < rows * cols ? node : extraCell[node - rows * cols];
    public Vector2Int CellPos(int node) { int c = CellOfNode(node); return new Vector2Int(c % cols, c / cols); }

    // Where the runner stands at a node, in cells (cell (x, y) spans x .. x + 1)
    public Vector2 SpotOf(int node)
    {
        int c = CellOfNode(node);
        Vector2 o = node < rows * cols ? Offset(c % cols, c / cols) : extraOffset[node - rows * cols];
        return new Vector2(c % cols + 0.5f + o.x, c / cols + 0.5f + o.y);
    }

    // The speed at an extra node (a cell's own spot has the grid's)
    public float ExtraSpeed(int node) => extraSpeed[node - rows * cols];

    // The nodes a step from an extra node goes to
    public void ExtraLinks(int node, out int[] to, out int from, out int until)
    {
        int e = node - rows * cols;
        to = linkTo;
        from = linkStart[e];
        until = linkStart[e + 1];
    }

    static readonly int[] noNodes = new int[0];

    // The extra nodes a step from cell index c's own spot goes to
    public int[] ExtrasBeside(int cell)
    {
        if (extrasBeside == null) return noNodes;
        return extrasBeside.TryGetValue(cell, out int[] e) ? e : noNodes;
    }

    // The extra nodes in cell index c
    public IEnumerable<int> ExtrasIn(int cell)
    {
        if (piecesOf == null || !piecesOf.TryGetValue(cell, out int[] p)) yield break;
        foreach (int e in p) if (e >= 0) yield return e;
    }

    // Whether a step goes from node a to node b
    public bool Linked(int a, int b)
    {
        int n = rows * cols;
        if (a >= n || b >= n)
        {
            if (a < n) { int t = a; a = b; b = t; }
            ExtraLinks(a, out int[] to, out int i0, out int i1);
            for (int i = i0; i < i1; i++) if (to[i] == b) return true;
            return false;
        }
        int ax = a % cols, ay = a / cols, bx = b % cols, by = b / cols;
        int dx = bx - ax, dy = by - ay;
        if (dx < -1 || dx > 1 || dy < -1 || dy > 1 || (dx == 0 && dy == 0)) return false;
        return !Blocked(ax, ay, dx, dy);
    }

    // The node at a point (in cells): the spot of the piece of its cell the point is in. -1 when the point is on a wall
    // in a cut cell or in a piece with no spot of its own (a sliver); a cell that is not cut gives its own node.
    public int NodeAtPoint(float x, float y)
    {
        int c = Mathf.FloorToInt(x), r = Mathf.FloorToInt(y);
        if (c < 0 || r < 0 || c >= cols || r >= rows) return -1;
        int cell = r * cols + c;
        if (pieceMask == null || !pieceMask.TryGetValue(cell, out ulong mask)) return cell;
        int fx = Mathf.Clamp(Mathf.FloorToInt((x - c) * 4), 0, 3), fy = Mathf.Clamp(Mathf.FloorToInt((y - r) * 4), 0, 3);
        int piece = (int)((mask >> (4 * (fy * 4 + fx))) & 15);
        if (piece == 0)
        {
            // On a wall: the piece of the nearest small cell
            float best = float.MaxValue;
            for (int q = 0; q < 16; q++)
            {
                int pq = (int)((mask >> (4 * q)) & 15);
                if (pq == 0) continue;
                float dx = (q % 4 + 0.5f) / 4f - (x - c), dy = (q / 4 + 0.5f) / 4f - (y - r);
                if (dx * dx + dy * dy < best) { best = dx * dx + dy * dy; piece = pq; }
            }
            if (piece == 0) return cell;
        }
        if (piece == mainPiece[cell]) return cell;
        int[] p = piecesOf[cell];
        return piece < p.Length ? p[piece] : -1;
    }

    // Where the runner stands along a path of cells: at each cell the node a step from the last one goes to (a cell's
    // own spot when it can, else the spot of one of its pieces). Cells where nothing fits get their own spot.
    public List<int> NodesAlong(List<Vector2Int> path)
    {
        var result = new List<int>();
        if (path == null || path.Count == 0) return result;
        if (!HasPieces)
        {
            foreach (Vector2Int p in path) result.Add(p.y * cols + p.x);
            return result;
        }
        // Per index the candidates (own spot first) and from which candidate of the index before each is reached
        var options = new List<int[]>(path.Count);
        var back = new List<int[]>(path.Count);
        for (int i = 0; i < path.Count; i++)
        {
            Vector2Int p = path[i];
            int cell = p.y * cols + p.x;
            var list = new List<int> { cell };
            list.AddRange(ExtrasIn(cell));
            int[] opts = list.ToArray();
            int[] from = new int[opts.Length];
            for (int k = 0; k < opts.Length; k++)
            {
                from[k] = i == 0 ? 0 : -1;
                if (i == 0) continue;
                int[] before = options[i - 1];
                int[] beforeFrom = back[i - 1];
                for (int j = 0; j < before.Length && from[k] < 0; j++)
                    if (beforeFrom[j] >= 0 && (before[j] == opts[k] || Linked(before[j], opts[k]))) from[k] = j;
            }
            // Nothing reached (a jump in the path): start again from every candidate
            bool any = false;
            foreach (int f in from) any |= f >= 0;
            if (!any) for (int k = 0; k < from.Length; k++) from[k] = 0;
            options.Add(opts);
            back.Add(from);
        }
        var picked = new int[path.Count];
        int at = 0;
        int[] last = back[path.Count - 1];
        for (int k = 0; k < last.Length; k++) if (last[k] >= 0) { at = k; break; }
        for (int i = path.Count - 1; i >= 0; i--)
        {
            picked[i] = options[i][at];
            int f = back[i][at];
            at = f < 0 ? 0 : f;
        }
        result.AddRange(picked);
        return result;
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

    // All eight steps from (x, y) at once: bit d (Direction) = blocked
    public int BlockedSteps(int x, int y) => x < 0 || y < 0 || x >= cols || y >= rows ? 0 : blocked[y * cols + x];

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

    // ---- The course setter's own bridges (2026-12-28) ----
    // A bridge drawn over a fence, a wall or a shore opened its cells, but the steps between them still crossed the wall, so
    // on a sprint map nobody got over. The steps belong to the map and are kept between races: what a course opens is
    // remembered and closed again before the next course is read (CloseCourse).
    readonly Dictionary<int, byte> beforeCourse = new Dictionary<int, byte>();
    readonly Dictionary<int, ulong> masksBeforeCourse = new Dictionary<int, ulong>();

    public void CloseCourse()
    {
        foreach (var c in beforeCourse) blocked[c.Key] = c.Value;
        foreach (var c in masksBeforeCourse) pieceMask[c.Key] = c.Value;
        beforeCourse.Clear();
        masksBeforeCourse.Clear();
    }

    // Opens the step between two cells beside each other for the course's bridge
    public void OpenForCourse(int x, int y, int tx, int ty)
    {
        if (x < 0 || y < 0 || x >= cols || y >= rows || tx < 0 || ty < 0 || tx >= cols || ty >= rows || !Blocked(x, y, tx - x, ty - y)) return;
        foreach (int c in new[] { y * cols + x, ty * cols + tx })
        {
            if (!beforeCourse.ContainsKey(c)) beforeCourse[c] = blocked[c];
            // The wall that cut the cell into pieces is no wall on the bridge: the whole cell is the bridge's
            if (pieceMask == null || !pieceMask.TryGetValue(c, out ulong mask)) continue;
            masksBeforeCourse[c] = mask;
            pieceMask.Remove(c);
        }
        Open(x, y, tx - x, ty - y);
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

    // Closes every step that crosses the line from a to b (in cells; a cell spans x .. x + 1): a wall the import left
    // open by mistake (WallLines.CloseCorners)
    public void BlockAcross(Vector2 a, Vector2 b)
    {
        foreach (int cell in Round(a, b))
        {
            int x = cell % cols, y = cell / cols;
            Vector2 at = SpotOf(cell);
            for (int d = 0; d < 8; d++)
            {
                int nx = x + StepX[d], ny = y + StepY[d];
                if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
                if (WallLines.Cross(at, SpotOf(ny * cols + nx), a, b, out _)) Block(x, y, StepX[d], StepY[d]);
            }
            // The spots of a cell's other pieces: a link is taken away by letting it lead back to its own spot
            foreach (int e in ExtrasIn(cell))
            {
                ExtraLinks(e, out int[] to, out int from, out int until);
                for (int i = from; i < until; i++)
                {
                    int other = to[i];
                    if (other == e || !WallLines.Cross(SpotOf(e), SpotOf(other), a, b, out _)) continue;
                    to[i] = e;
                    if (IsExtra(other))
                    {
                        ExtraLinks(other, out _, out int back, out int end);
                        for (int j = back; j < end; j++) if (to[j] == e) to[j] = other;
                    }
                    else if (extrasBeside.TryGetValue(other, out int[] beside)) extrasBeside[other] = System.Array.FindAll(beside, n => n != e);
                }
            }
        }
    }

    // Whether any step that is allowed crosses the line from a to b
    public bool AnyStepAcross(Vector2 a, Vector2 b, float[,] speed)
    {
        // Asked for every half metre of wall on the map (400 000 times on Oslo) while a race loads: the steps whose cells
        // lie clear of the line are left out before anything is worked out. Reads only, so any thread may ask.
        float loX = Mathf.Min(a.x, b.x) - BoxMargin, hiX = Mathf.Max(a.x, b.x) + BoxMargin;
        float loY = Mathf.Min(a.y, b.y) - BoxMargin, hiY = Mathf.Max(a.y, b.y) + BoxMargin;
        RoundBox(a, b, out int x0, out int x1, out int y0, out int y1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int cell = y * cols + x;
                if (speed[y, x] <= 0.01f) continue;
                Vector2 at = default;
                bool known = false;
                for (int d = 0; d < 4; d++)      // (the other four are the same steps the other way)
                {
                    int nx = x + StepX[d], ny = y + StepY[d];
                    // (nx is x or x + 1; a runner's spot is inside its cell)
                    if (nx + 1 < loX || x > hiX || (ny > y ? ny : y) + 1 < loY || (ny < y ? ny : y) > hiY) continue;
                    if (ny < 0 || nx >= cols || ny >= rows || (blocked[cell] & (1 << d)) != 0 || speed[ny, nx] <= 0.01f) continue;
                    if (!known) { at = SpotOf(cell); known = true; }
                    if (WallLines.Cross(at, SpotOf(cell + StepY[d] * cols + StepX[d]), a, b, out _)) return true;
                }
            }
        return false;
    }
    const float BoxMargin = 0.05f;

    static readonly int[] StepX = { 0, 1, 1, 1, 0, -1, -1, -1 }, StepY = { 1, 1, 0, -1, -1, -1, 0, 1 };

    // The cells whose steps can reach a short line
    void RoundBox(Vector2 a, Vector2 b, out int x0, out int x1, out int y0, out int y1)
    {
        x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x)) - 1); x1 = Mathf.Min(cols - 1, Mathf.FloorToInt(Mathf.Max(a.x, b.x)) + 1);
        y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y)) - 1); y1 = Mathf.Min(rows - 1, Mathf.FloorToInt(Mathf.Max(a.y, b.y)) + 1);
    }

    IEnumerable<int> Round(Vector2 a, Vector2 b)
    {
        RoundBox(a, b, out int x0, out int x1, out int y0, out int y1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++) yield return y * cols + x;
    }

    // Where in cell (x, y) the runner stands, in cells from its middle (zero for most cells)
    public Vector2 Offset(int x, int y)
    {
        int cell = y * cols + x;
        if (cell < 0 || cell >= rows * cols || (hasOffset[cell >> 6] & (1UL << (cell & 63))) == 0) return Vector2.zero;
        return offsets[cell];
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

    void ReadPieces(BinaryReader z)
    {
        if (z.ReadInt32() != 0x43454950) return;   // "PIEC"
        if (z.ReadInt32() != 1) return;
        int cellsCount = z.ReadInt32(), extras = z.ReadInt32();
        int n = rows * cols;
        var cell = new int[extras];
        var offset = new Vector2[extras];
        var speed = new float[extras];
        var start = new int[extras + 1];
        var to = new List<int>(extras * 5);
        var masks = new Dictionary<int, ulong>(cellsCount);
        var mains = new Dictionary<int, byte>(cellsCount);
        var pieces = new Dictionary<int, int[]>(cellsCount);
        var beside = new Dictionary<int, List<int>>();
        int e = 0;
        for (int i = 0; i < cellsCount; i++)
        {
            int idx = z.ReadInt32();
            ulong mask = z.ReadUInt64();
            byte main = z.ReadByte();
            int count = z.ReadByte();
            masks[idx] = mask;
            mains[idx] = main;
            var ofPiece = new int[16];
            for (int k = 0; k < 16; k++) ofPiece[k] = -1;
            for (int k = 0; k < count; k++, e++)
            {
                byte piece = z.ReadByte();
                float ox = z.ReadSByte() / 254f, oy = z.ReadSByte() / 254f;
                float sp = z.ReadSingle();
                cell[e] = idx;
                offset[e] = new Vector2(ox, oy);
                speed[e] = sp;
                if (piece < 16) ofPiece[piece] = n + e;
                start[e] = to.Count;
                int links = z.ReadByte();
                for (int j = 0; j < links; j++)
                {
                    int target = z.ReadInt32();
                    to.Add(target);
                    if (target < n)
                    {
                        if (!beside.TryGetValue(target, out List<int> list)) beside[target] = list = new List<int>();
                        list.Add(n + e);
                    }
                }
            }
            pieces[idx] = ofPiece;
        }
        if (e != extras) return;
        start[extras] = to.Count;
        extraCell = cell;
        extraOffset = offset;
        extraSpeed = speed;
        linkStart = start;
        linkTo = to.ToArray();
        pieceMask = masks;
        mainPiece = mains;
        piecesOf = pieces;
        extrasBeside = new Dictionary<int, int[]>(beside.Count);
        foreach (var kv in beside) extrasBeside[kv.Key] = kv.Value.ToArray();
    }

    // ---- The section at the end of grid.bytes (MapImport.StepWalls.Write) ----
    const int Magic = 0x50455453;   // "STEP"

    // The steps across the line from a to b between two open cells are all shut (and there are some): it is an edge, no way
    public bool ShutAcross(Vector2 a, Vector2 b, float[,] speed)
    {
        bool any = false;
        foreach (int cell in Round(a, b))
        {
            int x = cell % cols, y = cell / cols;
            if (speed[y, x] <= 0.01f) continue;
            for (int d = 0; d < 4; d++)
            {
                int nx = x + StepX[d], ny = y + StepY[d];
                if (nx < 0 || ny < 0 || nx >= cols || ny >= rows || speed[ny, nx] <= 0.01f) continue;
                if (!WallLines.Cross(SpotOf(cell), SpotOf(ny * cols + nx), a, b, out _)) continue;
                if ((blocked[cell] & (1 << d)) == 0) return false;
                any = true;
            }
        }
        return any;
    }

    // A grid.bytes with these steps (read from it, then more of them shut with BlockAcross) in the place of its own; at: where
    // the section starts. Null when it can't be.
    public byte[] Rewritten(byte[] grid, long at)
    {
        if (at + 12 > grid.Length || System.BitConverter.ToInt32(grid, (int)at) != Magic) return null;
        int packedLength = System.BitConverter.ToInt32(grid, (int)at + 8);
        if (at + 12 + packedLength > grid.Length) return null;
        byte[] plain;
        using (var zip = new System.IO.Compression.DeflateStream(new MemoryStream(grid, (int)at + 12, packedLength), System.IO.Compression.CompressionMode.Decompress))
        using (var all = new MemoryStream())
        {
            zip.CopyTo(all);
            plain = all.ToArray();
        }
        int n = rows * cols;
        System.Buffer.BlockCopy(blocked, 0, plain, 4, n);
        if (HasPieces)
        {
            // (past the spots, 6 bytes each, and the pieces' head; then each link's target, in the order they were read)
            int p = 4 + n, link = 0;
            p += 4 + System.BitConverter.ToInt32(plain, p) * 6 + 8;
            int cellsCount = System.BitConverter.ToInt32(plain, p);
            p += 8;
            for (int i = 0; i < cellsCount; i++)
            {
                int count = plain[p + 13];
                p += 14;
                for (int k = 0; k < count; k++)
                {
                    int links = plain[p + 7];
                    p += 8;
                    for (int j = 0; j < links; j++, p += 4) System.Buffer.BlockCopy(System.BitConverter.GetBytes(linkTo[link++]), 0, plain, p, 4);
                }
            }
        }
        byte[] packed;
        using (var made = new MemoryStream())
        {
            using (var zip = new System.IO.Compression.DeflateStream(made, System.IO.Compression.CompressionLevel.Optimal, true)) zip.Write(plain, 0, plain.Length);
            packed = made.ToArray();
        }
        long rest = at + 12 + packedLength;
        var result = new byte[at + 12 + packed.Length + grid.Length - rest];
        System.Buffer.BlockCopy(grid, 0, result, 0, (int)at + 8);
        System.Buffer.BlockCopy(System.BitConverter.GetBytes(packed.Length), 0, result, (int)at + 8, 4);
        System.Buffer.BlockCopy(packed, 0, result, (int)at + 12, packed.Length);
        System.Buffer.BlockCopy(grid, (int)rest, result, (int)at + 12 + packed.Length, grid.Length - (int)rest);
        return result;
    }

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
            var steps = new GridSteps(rows, cols, blocked, offsets);
            try
            {
                steps.ReadPieces(z);
            }
            catch (EndOfStreamException)
            {
                // A map imported before 2026-12-10: no pieces
            }
            return steps;
        }
    }
}
