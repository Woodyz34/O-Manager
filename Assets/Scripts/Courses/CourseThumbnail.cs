using System.Collections.Generic;
using UnityEngine;

// Small pictures of courses for menus: the part of the map the course uses, cut out of the map's thumbnail at
// card size, with the course drawn on it in purple. Kept small (about 1 MB each) and only the most recent ones
// are kept, so a long community list can not use up the memory.
public static class CourseThumbnail
{
    public const float CardAspect = 368f / 300f;
    const int Width = 552;   // 1.5 x the card picture, sharp on a 1080p screen
    const int Height = 450;
    const float Scale = Width / 368f;
    const int MaxCached = 60;

    static readonly Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();
    static readonly LinkedList<string> recent = new LinkedList<string>();

    public static Texture2D Get(CourseData course)
    {
        MapDefinition map = MapDefinition.FindExact(course.mapId);   // (never another map's picture)
        MapBackground background = map != null ? map.GetBackground(course.background) : null;
        if (background == null)
        {
            return null;
        }
        string key = course.id + "|" + course.background + "|" + course.ToCompact();
        if (cache.TryGetValue(key, out Texture2D cached) && cached != null)
        {
            recent.Remove(key);
            recent.AddFirst(key);
            return cached;
        }
        Texture2D source = MapPackages.LoadThumbnail(background);
        if (source == null || !source.isReadable)
        {
            return null;
        }

        Rect area = CourseArea(course, CardAspect);
        Texture2D texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        Color32[] pixels = new Color32[Width * Height];
        // The same as GetPixelBilinear on every pixel, but on the source's pixels read once: many times quicker
        Color32[] from = SourcePixels(source);
        int sw = source.width, sh = source.height;
        for (int y = 0; y < Height && from == null; y++)
        {
            // A picture whose pixels can not be read in one go: one pixel at a time, as before
            float v = area.yMin + (y + 0.5f) / Height * area.height;
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = source.GetPixelBilinear(area.xMin + (x + 0.5f) / Width * area.width, v);
        }
        for (int y = 0; y < Height && from != null; y++)
        {
            float v = area.yMin + (y + 0.5f) / Height * area.height;
            float fy = Mathf.Clamp(v * sh - 0.5f, 0f, sh - 1f);
            int y0 = (int)fy, y1 = Mathf.Min(y0 + 1, sh - 1);
            float ty = fy - y0;
            int row0 = y0 * sw, row1 = y1 * sw;
            for (int x = 0; x < Width; x++)
            {
                float u = area.xMin + (x + 0.5f) / Width * area.width;
                float fx = Mathf.Clamp(u * sw - 0.5f, 0f, sw - 1f);
                int x0 = (int)fx, x1 = Mathf.Min(x0 + 1, sw - 1);
                float tx = fx - x0;
                Color32 a = from[row0 + x0], b = from[row0 + x1], c = from[row1 + x0], d = from[row1 + x1];
                pixels[y * Width + x] = new Color32(
                    Mix(a.r, b.r, c.r, d.r, tx, ty), Mix(a.g, b.g, c.g, d.g, tx, ty), Mix(a.b, b.b, c.b, d.b, tx, ty), 255);
            }
        }
        texture.SetPixels32(pixels);
        // Also on the old pictures with a printed course: the bold copy lands on the thin print and stays readable when small
        DrawCourse(texture, map, background, course, area);
        texture.Apply();

        cache[key] = texture;
        recent.AddFirst(key);
        while (recent.Count > MaxCached)
        {
            string oldest = recent.Last.Value;
            recent.RemoveLast();
            if (cache.TryGetValue(oldest, out Texture2D old) && old != null) Object.Destroy(old);
            cache.Remove(oldest);
        }
        return texture;
    }

    // After a map has been built again: the pictures made of it show the old map. Those still on the screen are not
    // destroyed here, only left to be made again
    public static void Forget()
    {
        cache.Clear();
        recent.Clear();
    }

    static byte Mix(byte a, byte b, byte c, byte d, float tx, float ty)
    {
        float top = a + (b - a) * tx, bottom = c + (d - c) * tx;
        return (byte)(top + (bottom - top) * ty + 0.5f);
    }

    // The map thumbnails' pixels, read once per map picture (they are small, under 1000 x 1000)
    static readonly Dictionary<Texture2D, Color32[]> sourcePixels = new Dictionary<Texture2D, Color32[]>();

    static Color32[] SourcePixels(Texture2D source)
    {
        if (sourcePixels.TryGetValue(source, out Color32[] known) && known != null && known.Length == source.width * source.height) return known;
        if (sourcePixels.Count > 8) sourcePixels.Clear();
        Color32[] pixels;
        try { pixels = source.GetPixels32(); }
        catch (System.Exception) { pixels = null; }
        if (pixels == null || pixels.Length != source.width * source.height) return null;
        sourcePixels[source] = pixels;
        return pixels;
    }

    // The part of the picture around the course (0..1 UV rect), widened to the given width/height ratio
    public static Rect CourseArea(CourseData course, float aspect)
    {
        MapDefinition map = MapDefinition.FindExact(course.mapId);   // (never another map's picture)
        MapBackground background = map != null ? map.GetBackground(course.background) : null;
        if (background == null || background.pixelSize.x <= 0)
        {
            return new Rect(0, 0, 1, 1);
        }
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
        foreach (CoursePoint point in course.AllPoints())
        {
            Vector2 uv = background.WorldToUV(map.ToWorld(point));
            min = Vector2.Min(min, uv);
            max = Vector2.Max(max, uv);
        }
        // Work in pixels so the aspect ratio is right, with a margin around the course
        Vector2 size = background.pixelSize;
        Vector2 pMin = Vector2.Scale(min, size), pMax = Vector2.Scale(max, size);
        Vector2 center = (pMin + pMax) / 2f;
        Vector2 extent = (pMax - pMin) * 0.6f + Vector2.one * size.x * 0.03f;
        if (extent.x / extent.y < aspect) extent.x = extent.y * aspect; else extent.y = extent.x / aspect;
        extent = Vector2.Min(extent, size / 2f);
        if (extent.x / extent.y < aspect) extent.y = extent.x / aspect; else extent.x = extent.y * aspect;
        center.x = Mathf.Clamp(center.x, extent.x, size.x - extent.x);
        center.y = Mathf.Clamp(center.y, extent.y, size.y - extent.y);
        return new Rect((center.x - extent.x) / size.x, (center.y - extent.y) / size.y, extent.x * 2f / size.x, extent.y * 2f / size.y);
    }

    static void DrawCourse(Texture2D texture, MapDefinition map, MapBackground background, CourseData course, Rect area)
    {
        List<CoursePoint> points = course.AllPoints();
        List<Vector2> pixels = new List<Vector2>();
        foreach (CoursePoint point in points)
        {
            Vector2 uv = background.WorldToUV(map.ToWorld(point));
            pixels.Add(new Vector2((uv.x - area.xMin) / area.width * texture.width, (uv.y - area.yMin) / area.height * texture.height));
        }
        // Marks as on the big map, but never thinner or smaller than reads well on the card
        float pixelsPerMeter = MapDefinition.WorldUnitsPerMeter * background.pixelsPerUnit * background.scale * texture.width / (area.width * background.pixelSize.x);
        float size = CourseRenderer.SizeFor(map);   // smaller on sprint maps, as on the big map
        float radius = Mathf.Max(37f * size * pixelsPerMeter, 9f * Scale);
        float width = Mathf.Max(CourseRenderer.LineWidthMeters * size * pixelsPerMeter, 2.4f * Scale);
        Color32 purple = CourseRenderer.CoursePurple;

        // Out-of-bounds areas: vertical purple stripes and a border, under the course
        if (ForbiddenAreas.Any(course))
        {
            float spacing = Mathf.Max((map.IsSprint ? 3.2f : 12f) * pixelsPerMeter, 4f * Scale);
            float stripe = Mathf.Max(spacing * 0.3f, 1.2f * Scale);
            foreach (ForbiddenArea zone in course.forbidden)
            {
                if (zone == null || !zone.IsValid) continue;
                List<Vector2> poly = zone.corners.ConvertAll(point =>
                {
                    Vector2 uv = background.WorldToUV(map.ToWorld(point));
                    return new Vector2((uv.x - area.xMin) / area.width * texture.width, (uv.y - area.yMin) / area.height * texture.height);
                });
                if (zone.bridge)
                {
                    // A bridge the runners may cross on: two thin purple lines, one on each side
                    for (int k = 0; k + 1 < poly.Count; k++)
                    {
                        Vector2 side = Vector2.Perpendicular((poly[k + 1] - poly[k]).normalized) * width * 1.4f;
                        DrawLine(texture, poly[k] + side, poly[k + 1] + side, width * 0.6f, purple);
                        DrawLine(texture, poly[k] - side, poly[k + 1] - side, width * 0.6f, purple);
                        DrawLine(texture, poly[k], poly[k + 1], width * 0.5f, new Color32(25, 25, 25, 255));   // the path across
                    }
                    continue;
                }
                if (zone.line)
                {
                    // An uncrossable boundary: a thick purple line
                    for (int k = 0; k + 1 < poly.Count; k++) DrawLine(texture, poly[k], poly[k + 1], width * 1.6f, purple);
                    continue;
                }
                DrawStripes(texture, poly, spacing, stripe, purple);
                for (int k = 0; k < poly.Count; k++) DrawLine(texture, poly[k], poly[(k + 1) % poly.Count], width * 0.8f, purple);
            }
        }

        for (int i = 0; i < pixels.Count; i++)
        {
            if (i > 0)
            {
                Vector2 direction = (pixels[i] - pixels[i - 1]).normalized;
                float fromGap = i - 1 == 0 ? radius * 1.1f : radius;
                Vector2 a = pixels[i - 1] + direction * fromGap;
                Vector2 b = pixels[i] - direction * radius;
                if (Vector2.Dot(b - a, direction) > 0f)
                {
                    DrawLine(texture, a, b, width, purple);
                }
            }
            if (i == 0)
            {
                Vector2 toward = pixels.Count > 1 ? (pixels[1] - pixels[0]).normalized : Vector2.up;
                float angle = Mathf.Atan2(toward.y, toward.x);
                Vector2[] corners = new Vector2[3];
                for (int k = 0; k < 3; k++)
                {
                    float c = angle + k * Mathf.PI * 2f / 3f;
                    corners[k] = pixels[0] + new Vector2(Mathf.Cos(c), Mathf.Sin(c)) * radius * 1.3f;
                }
                for (int k = 0; k < 3; k++)
                {
                    DrawLine(texture, corners[k], corners[(k + 1) % 3], width, purple);
                }
            }
            else
            {
                DrawRing(texture, pixels[i], radius, width, purple);
                if (i == pixels.Count - 1)
                {
                    DrawRing(texture, pixels[i], radius * 0.7f, width, purple);
                }
            }
        }
    }

    static void DrawLine(Texture2D texture, Vector2 a, Vector2 b, float width, Color32 color)
    {
        float half = width / 2f;
        int minX = Mathf.FloorToInt(Mathf.Min(a.x, b.x) - half), maxX = Mathf.CeilToInt(Mathf.Max(a.x, b.x) + half);
        int minY = Mathf.FloorToInt(Mathf.Min(a.y, b.y) - half), maxY = Mathf.CeilToInt(Mathf.Max(a.y, b.y) + half);
        Vector2 ab = b - a;
        float lengthSquared = Mathf.Max(ab.sqrMagnitude, 0.0001f);
        for (int y = Mathf.Max(minY, 0); y <= Mathf.Min(maxY, texture.height - 1); y++)
        {
            for (int x = Mathf.Max(minX, 0); x <= Mathf.Min(maxX, texture.width - 1); x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSquared);
                if ((a + ab * t - p).sqrMagnitude <= half * half)
                {
                    texture.SetPixel(x, y, color);
                }
            }
        }
    }

    // Vertical stripes inside a polygon: every few pixels a column, cut where it crosses the outline (even-odd)
    static void DrawStripes(Texture2D texture, List<Vector2> poly, float spacing, float stripe, Color32 color)
    {
        float minX = float.MaxValue, maxX = float.MinValue;
        foreach (Vector2 p in poly) { minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x); }
        List<float> crossings = new List<float>();
        for (float x0 = Mathf.Floor(minX / spacing) * spacing; x0 <= maxX; x0 += spacing)
        {
            for (int x = Mathf.Max(0, Mathf.FloorToInt(x0)); x < Mathf.Min(texture.width, Mathf.CeilToInt(x0 + stripe)); x++)
            {
                float cx = x + 0.5f;
                crossings.Clear();
                for (int k = 0; k < poly.Count; k++)
                {
                    Vector2 a = poly[k], b = poly[(k + 1) % poly.Count];
                    if ((a.x <= cx && cx < b.x) || (b.x <= cx && cx < a.x)) crossings.Add(a.y + (cx - a.x) * (b.y - a.y) / (b.x - a.x));
                }
                crossings.Sort();
                for (int k = 0; k + 1 < crossings.Count; k += 2)
                {
                    for (int y = Mathf.Max(0, Mathf.CeilToInt(crossings[k] - 0.5f)); y <= Mathf.Min(texture.height - 1, Mathf.FloorToInt(crossings[k + 1] - 0.5f)); y++)
                    {
                        texture.SetPixel(x, y, color);
                    }
                }
            }
        }
    }

    static void DrawRing(Texture2D texture, Vector2 center, float radius, float width, Color32 color)
    {
        float inner = radius - width / 2f, outer = radius + width / 2f;
        for (int y = Mathf.Max(Mathf.FloorToInt(center.y - outer), 0); y <= Mathf.Min(Mathf.CeilToInt(center.y + outer), texture.height - 1); y++)
        {
            for (int x = Mathf.Max(Mathf.FloorToInt(center.x - outer), 0); x <= Mathf.Min(Mathf.CeilToInt(center.x + outer), texture.width - 1); x++)
            {
                float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                if (distance >= inner && distance <= outer)
                {
                    texture.SetPixel(x, y, color);
                }
            }
        }
    }
}
