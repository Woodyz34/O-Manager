using System;
using System.Collections.Generic;

// Can a control's flag be seen where it stands? (2027-01-02, Anders after the day's 3D contest: a control stood inside a
// wall. "Kontrollerna aldrig sätts i objekt som i stenar, i murar, i branter ... så att man alltid kan se kontrollerna")
//
// What is drawn round a control, as triangles, and the two questions asked of it: is there room for the stand and its flag,
// and is it seen from the ground round it. It asks the meshes themselves, so it holds for whatever is built: walls,
// stones, cliffs, knolls, houses, hedges, the bank by a stair.
public class TvFlagSight
{
    public const float Reach = 13f;         // what is drawn further than this from the control does not matter
    const float Foot = 0.2f, Top = 1.1f;    // the part of the stand that must be free: over the grass, up to the unit
    const float Room = 0.3f;                // and this far round it (the flag's sides are 0.3 m)
    const float Cloth = 0.72f;              // the middle of the flag
    const float EyeHeight = 1.7f;

    readonly List<float> tri = new List<float>();    // x, y, z of the three corners
    readonly float cx, cz;
    readonly float[] poly = new float[32], cut = new float[32];

    public TvFlagSight(float cx, float cz)
    {
        this.cx = cx;
        this.cz = cz;
    }

    // Trees, wires and undergrowth hide nothing that matters (nothing tall grows at a flag), and the far copies lie in the near
    public static bool Hides(TvMesh m) => m != null && m.group != TvMesh.Far && m.name != "Wires" && m.name != "Litter" && m.name != "Thickets"
        && !m.name.StartsWith("Trees", StringComparison.Ordinal) && !m.name.StartsWith("Undergrowth", StringComparison.Ordinal);

    // dx, dz: added to the mesh's own metres
    public void Add(TvMesh m, float dx = 0f, float dz = 0f)
    {
        if (!Hides(m)) return;
        List<float> p = m.positions;
        List<int> t = m.triangles;
        for (int i = 0; i + 2 < t.Count; i += 3)
        {
            int a = t[i] * 3, b = t[i + 1] * 3, c = t[i + 2] * 3;
            float ax = p[a] + dx, az = p[a + 2] + dz, bx = p[b] + dx, bz = p[b + 2] + dz, ex = p[c] + dx, ez = p[c + 2] + dz;
            if (Math.Min(ax, Math.Min(bx, ex)) > cx + Reach || Math.Max(ax, Math.Max(bx, ex)) < cx - Reach
                || Math.Min(az, Math.Min(bz, ez)) > cz + Reach || Math.Max(az, Math.Max(bz, ez)) < cz - Reach) continue;
            tri.Add(ax); tri.Add(p[a + 1]); tri.Add(az);
            tri.Add(bx); tri.Add(p[b + 1]); tri.Add(bz);
            tri.Add(ex); tri.Add(p[c + 1]); tri.Add(ez);
        }
    }

    // Nothing drawn goes through a flag standing at (x, y, z), nor comes within more metres of it
    public bool HasRoom(float x, float y, float z, float more = 0f)
    {
        float room = Room + more;
        float lo = y + Foot, hi = y + Top;
        for (int i = 0; i < tri.Count; i += 9)
        {
            if (Math.Min(tri[i], Math.Min(tri[i + 3], tri[i + 6])) > x + room || Math.Max(tri[i], Math.Max(tri[i + 3], tri[i + 6])) < x - room
                || Math.Min(tri[i + 2], Math.Min(tri[i + 5], tri[i + 8])) > z + room || Math.Max(tri[i + 2], Math.Max(tri[i + 5], tri[i + 8])) < z - room
                || Math.Min(tri[i + 1], Math.Min(tri[i + 4], tri[i + 7])) > hi || Math.Max(tri[i + 1], Math.Max(tri[i + 4], tri[i + 7])) < lo) continue;
            // The part of the triangle between the two heights, seen from above
            for (int k = 0; k < 9; k++) poly[k] = tri[i + k];
            int n = Clip(poly, 3, cut, lo, 1f);
            n = Clip(cut, n, poly, hi, -1f);
            if (n > 0 && Near(n, x, z, room)) return false;
        }
        return true;
    }

    // Cuts a polygon at a height: what lies above it (side 1) or below it (side -1) is kept
    static int Clip(float[] from, int n, float[] to, float y, float side)
    {
        int made = 0;
        for (int i = 0; i < n; i++)
        {
            int a = i * 3, b = (i + 1) % n * 3;
            float da = (from[a + 1] - y) * side, db = (from[b + 1] - y) * side;
            if (da >= 0f)
            {
                to[made * 3] = from[a]; to[made * 3 + 1] = from[a + 1]; to[made * 3 + 2] = from[a + 2];
                made++;
            }
            if (da >= 0f != db >= 0f)
            {
                float t = da / (da - db);
                for (int k = 0; k < 3; k++) to[made * 3 + k] = from[a + k] + (from[b + k] - from[a + k]) * t;
                made++;
            }
        }
        return made;
    }

    bool Near(int n, float x, float z, float room)
    {
        bool inside = false;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float ax = poly[j * 3], az = poly[j * 3 + 2], bx = poly[i * 3], bz = poly[i * 3 + 2], dx = bx - ax, dz = bz - az, l = dx * dx + dz * dz;
            float t = l < 1e-9f ? 0f : Math.Max(0f, Math.Min(1f, ((x - ax) * dx + (z - az) * dz) / l));
            float ox = ax + dx * t - x, oz = az + dz * t - z;
            if (ox * ox + oz * oz < room * room) return true;
            if (az > z != bz > z && x < ax + (z - az) / (bz - az) * (bx - ax)) inside = !inside;
        }
        return inside;
    }

    // The flag at (x, y, z) is seen by a runner standing at (ex, ey, ez)
    public bool Seen(float x, float y, float z, float ex, float ey, float ez)
    {
        float ox = ex, oy = ey + EyeHeight, oz = ez, dx = x - ox, dy = y + Cloth - oy, dz = z - oz;
        // (up to the cloth, not into it: nothing stands closer than Room)
        float l = (float)Math.Sqrt(dx * dx + dz * dz), far = l < 0.5f ? 1f : 1f - 0.25f / l;
        float minX = Math.Min(x, ox), maxX = Math.Max(x, ox), minZ = Math.Min(z, oz), maxZ = Math.Max(z, oz);
        for (int i = 0; i < tri.Count; i += 9)
        {
            float ax = tri[i], ay = tri[i + 1], az = tri[i + 2], bx = tri[i + 3], by = tri[i + 4], bz = tri[i + 5], qx = tri[i + 6], qy = tri[i + 7], qz = tri[i + 8];
            if (ax > maxX && bx > maxX && qx > maxX || ax < minX && bx < minX && qx < minX || az > maxZ && bz > maxZ && qz > maxZ || az < minZ && bz < minZ && qz < minZ) continue;
            float ux = bx - ax, uy = by - ay, uz = bz - az, vx = qx - ax, vy = qy - ay, vz = qz - az;
            float px = dy * vz - dz * vy, py = dz * vx - dx * vz, pz = dx * vy - dy * vx, det = ux * px + uy * py + uz * pz;
            if (Math.Abs(det) < 1e-9f) continue;
            float tx = ox - ax, ty = oy - ay, tz = oz - az, u = (tx * px + ty * py + tz * pz) / det;
            if (u < 0f || u > 1f) continue;
            float wx = ty * uz - tz * uy, wy = tz * ux - tx * uz, wz = tx * uy - ty * ux, v = (dx * wx + dy * wy + dz * wz) / det;
            if (v < 0f || u + v > 1f) continue;
            float t = (vx * wx + vy * wy + vz * wz) / det;
            if (t > 0.02f && t < far) return false;
        }
        return true;
    }
}
