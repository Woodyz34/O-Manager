using System;
using System.Buffers;

// The order of a mesh's triangles, so the graphics card works each corner out once and not again for the next row of
// triangles (2026-12-22: the ground's corners were worked out nearly twice each). A card remembers only its last twenty or
// so corners; this walks from corner to corner round the ones it still remembers ("Tipsify", Sander, Nehab and Barczak
// 2007). The picture is exactly the same. No Unity in here: it runs on the background threads.
public static class TvMeshOrder
{
    const int Remembered = 16;

    // A mesh whose triangles share corners (a flat-sided one, with corners of its own for every triangle, has nothing to win)
    public static void Reorder(TvMesh mesh)
    {
        int count = mesh.triangles.Count;
        if (count < 300 || mesh.VertexCount * 3 >= count) return;
        int[] t = ArrayPool<int>.Shared.Rent(count);
        mesh.triangles.CopyTo(t);
        Reorder(t, count, mesh.VertexCount);
        mesh.triangles.Clear();
        mesh.triangles.AddRange(new ArraySegment<int>(t, 0, count));
        ArrayPool<int>.Shared.Return(t);
    }

    // Reorders the triangles in place (indices[0 .. count)), corners numbered 0 .. corners - 1
    public static void Reorder(int[] indices, int count, int corners)
    {
        int tris = count / 3;
        if (tris < 2) return;
        ArrayPool<int> pool = ArrayPool<int>.Shared;
        int[] start = pool.Rent(corners + 1), left = pool.Rent(corners), seen = pool.Rent(corners);
        int[] of = pool.Rent(count), dead = pool.Rent(count), result = pool.Rent(count);
        bool[] done = ArrayPool<bool>.Shared.Rent(tris);
        Array.Clear(start, 0, corners + 1);
        Array.Clear(seen, 0, corners);
        Array.Clear(done, 0, tris);
        // The triangles round each corner
        for (int i = 0; i < count; i++) start[indices[i] + 1]++;
        for (int v = 0; v < corners; v++)
        {
            left[v] = start[v + 1];
            start[v + 1] += start[v];
        }
        for (int i = count - 1; i >= 0; i--) of[start[indices[i]] + --left[indices[i]]] = i / 3;
        for (int v = 0; v < corners; v++) left[v] = start[v + 1] - start[v];

        int time = Remembered + 1, deadCount = 0, next = 0, written = 0, fan = 0;
        while (fan >= 0)
        {
            int newest = deadCount;     // the corners of the triangles written now lie last in dead
            for (int k = start[fan]; k < start[fan + 1]; k++)
            {
                int t = of[k];
                if (done[t]) continue;
                done[t] = true;
                for (int c = 0; c < 3; c++)
                {
                    int v = indices[t * 3 + c];
                    result[written++] = v;
                    dead[deadCount++] = v;
                    left[v]--;
                    if (time - seen[v] > Remembered) seen[v] = time++;
                }
            }
            // On to the corner that is still remembered after its own triangles, the oldest of them first
            int best = -1, most = -1;
            for (int k = newest; k < deadCount; k++)
            {
                int v = dead[k];
                if (left[v] <= 0) continue;
                int age = time - seen[v], worth = age + 2 * left[v] <= Remembered ? age : 0;
                if (worth > most) { most = worth; best = v; }
            }
            if (best < 0)
                while (deadCount > 0)
                {
                    int v = dead[--deadCount];
                    if (left[v] > 0) { best = v; break; }
                }
            if (best < 0)
                for (; next < corners; next++)
                    if (left[next] > 0) { best = next; break; }
            fan = best;
        }
        Array.Copy(result, indices, written);
        pool.Return(start); pool.Return(left); pool.Return(seen); pool.Return(of); pool.Return(dead); pool.Return(result);
        ArrayPool<bool>.Shared.Return(done);
    }
}
