using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The map in "Where did you start?" (GuessPlaceGame): the map's own picture in a frame, moved by dragging (any mouse
// button) and zoomed with the wheel, with pins, lines and a ring on it. Small in the corner, big for the guess, and big again with the result.
public class GuessMapView : MonoBehaviour, IPointerClickHandler, IDragHandler, IBeginDragHandler, IEndDragHandler, IScrollHandler
{
    public Action<CoursePoint> Clicked;     // left click on the map (not a drag)
    public bool interactive;

    public class Mark
    {
        public CoursePoint at;
        public GuessPin pin;
    }

    // From the frame's edge to the picture: so far in that a square corner is within the frame's round one (its radius is 30)
    const float Edge = 10f;

    RectTransform view;
    RawImage picture;
    GuessLines lines;
    RectTransform marksRoot;
    MapDefinition map;
    MapBackground background;
    Vector2 size;               // the picture, in its own pixels
    Vector2 centre;             // the pixel in the middle of the frame
    float scale = 1f;           // units on screen for each pixel
    readonly List<Mark> marks = new List<Mark>();
    float ignoreClicksUntil;
    Vector2 laidOut;

    public MapDefinition Map => map;

    public static GuessMapView Create(Transform parent)
    {
        Image frame = CourseUI.Panel("Map", parent, CourseUI.CardSolid);
        GuessMapView v = frame.gameObject.AddComponent<GuessMapView>();
        Image inside = CourseUI.Panel("View", frame.transform, Color.white, false);
        inside.raycastTarget = false;
        CourseUI.Stretch(inside.rectTransform, Edge, Edge, Edge, Edge);
        inside.gameObject.AddComponent<RectMask2D>();
        v.view = inside.rectTransform;
        v.picture = Middle("Picture", v.view).gameObject.AddComponent<RawImage>();
        v.picture.raycastTarget = false;
        v.lines = Middle("Lines", v.view).gameObject.AddComponent<GuessLines>();
        v.lines.raycastTarget = false;
        // The picture's corners are round like the frame's (2026-12-29, Anders: its square corners stuck out)
        GuessCorners corners = CourseUI.Rect("Corners", v.view).gameObject.AddComponent<GuessCorners>();
        CourseUI.Stretch(corners.rectTransform);
        corners.color = CourseUI.CardSolid;
        corners.raycastTarget = false;
        v.marksRoot = Middle("Marks", v.view);
        return v;
    }

    static RectTransform Middle(string name, Transform parent)
    {
        RectTransform r = CourseUI.Rect(name, parent);
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f);
        r.sizeDelta = Vector2.zero;
        return r;
    }

    // The map to show, whole. False when it has no picture
    public bool Show(MapDefinition shown)
    {
        ClearMarks();
        map = shown;
        background = map != null ? map.GetBackground(null) : null;
        Sprite sprite = background != null ? MapPackages.LoadSprite(background) : null;
        picture.enabled = sprite != null;
        if (sprite == null) return false;
        Texture2D texture = sprite.texture;
        picture.texture = texture;
        Rect r = sprite.rect;
        picture.uvRect = new Rect(r.x / texture.width, r.y / texture.height, r.width / texture.width, r.height / texture.height);
        size = background.pixelSize.x > 1f && background.pixelSize.y > 1f ? background.pixelSize : r.size;
        FitWhole();
        return true;
    }

    // Another size of the frame (small in the corner, big for the guess); the same place stays in the middle unless whole
    public void Frame(Vector2 anchor, Vector2 position, Vector2 frame)
    {
        CourseUI.Place((RectTransform)transform, anchor, anchor, position, frame);
    }

    float WholeScale => size.x <= 0f ? 1f : Mathf.Min(view.rect.width / size.x, view.rect.height / size.y);

    // What is in the middle (x, y) and how close (z), to come back to
    public Vector3 View
    {
        get => new Vector3(centre.x, centre.y, scale);
        set
        {
            centre = value;
            scale = value.z;
            Lay();
        }
    }

    // The same, with the middle as a part of the picture (0-1), for another computer (RunSessionGuessEyes)
    public Vector3 Eye
    {
        get => new Vector3(centre.x / Mathf.Max(1f, size.x), centre.y / Mathf.Max(1f, size.y), scale);
        set => View = new Vector3(value.x * size.x, value.y * size.y, value.z);
    }

    // A place as a part of the picture, and back
    public Vector2 PartOf(CoursePoint p) => map == null || background == null ? Vector2.zero : background.WorldToUV(map.ToWorld(p));
    public CoursePoint PlaceOf(Vector2 part) => map == null || background == null ? new CoursePoint() : map.FromWorld(background.UVToWorld(part));

    // Where on the picture the mouse is. False when it is beside the map
    public bool MouseAt(out Vector2 part)
    {
        part = Vector2.zero;
        if (map == null || size.x <= 0f || size.y <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(view, Input.mousePosition, null, out Vector2 at) || !view.rect.Contains(at)) return false;
        Vector2 pixel = centre + at / scale;
        part = new Vector2(pixel.x / size.x, pixel.y / size.y);
        return true;
    }

    // Another player's mouse, over the pins
    public RectTransform AddHand()
    {
        GuessHand hand = Middle("Mouse", view).gameObject.AddComponent<GuessHand>();
        hand.raycastTarget = false;
        hand.gameObject.SetActive(false);
        return hand.rectTransform;
    }

    public void PutHand(RectTransform hand, Vector2 part) => hand.anchoredPosition = (Vector2.Scale(part, size) - centre) * scale;

    public void FitWhole()
    {
        centre = size / 2f;
        scale = WholeScale;
        Lay();
    }

    // As close as these places all fit, with room round them, never closer than minMetres across
    public void Fit(List<CoursePoint> places, float minMetres = 150f)
    {
        if (map == null || places == null || places.Count == 0) { FitWhole(); return; }
        Vector2 min = Pixel(places[0]), max = min;
        foreach (CoursePoint p in places)
        {
            Vector2 at = Pixel(p);
            min = Vector2.Min(min, at);
            max = Vector2.Max(max, at);
        }
        centre = (min + max) / 2f;
        Vector2 span = Vector2.Max((max - min) * 1.45f, Vector2.one * minMetres * PixelsPerMetre);
        scale = Mathf.Min(view.rect.width / Mathf.Max(1f, span.x), view.rect.height / Mathf.Max(1f, span.y));
        Lay();
    }

    float PixelsPerMetre
    {
        get
        {
            CoursePoint a = new CoursePoint(map.minx, map.miny), b = new CoursePoint(map.minx + 100.0, map.miny);
            return Mathf.Max(0.001f, (Pixel(b) - Pixel(a)).magnitude / 100f);
        }
    }

    // ---- Places on the map and in the frame ----

    Vector2 Pixel(CoursePoint p) => Vector2.Scale(background.WorldToUV(map.ToWorld(p)), size);

    Vector2 Local(CoursePoint p) => (Pixel(p) - centre) * scale;

    CoursePoint FromLocal(Vector2 local)
    {
        Vector2 pixel = centre + local / scale;
        return map.FromWorld(background.UVToWorld(new Vector2(pixel.x / size.x, pixel.y / size.y)));
    }

    // ---- What is drawn on it ----

    public void ClearMarks()
    {
        foreach (Mark m in marks) if (m.pin != null) Destroy(m.pin.gameObject);
        marks.Clear();
        lines.all.Clear();
        lines.SetVerticesDirty();
    }

    public Mark AddPin(CoursePoint at, Color color, bool flag = false, string label = null, float height = 46f)
    {
        GuessPin pin = Middle(flag ? "Start" : "Pin", marksRoot).gameObject.AddComponent<GuessPin>();
        pin.color = color;
        pin.flag = flag;
        pin.height = height;
        pin.raycastTarget = false;
        if (!string.IsNullOrEmpty(label))
        {
            TextMeshProUGUI text = CourseUI.Text("Name", pin.transform, label, 20, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            text.enableWordWrapping = false;
            Vector2 wide = text.GetPreferredValues(label);
            Image back = CourseUI.Panel("Back", pin.transform, new Color(0.1f, 0.14f, 0.12f, 0.8f));
            back.raycastTarget = false;
            CourseUI.Place(back.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, flag ? -height * 0.5f - 3f : -4f), new Vector2(wide.x + 18f, 27f));
            text.transform.SetParent(back.transform, false);
            CourseUI.Stretch(text.rectTransform);
        }
        var mark = new Mark { at = at, pin = pin };
        marks.Add(mark);
        Place(mark);
        return mark;
    }

    public void Remove(Mark mark)
    {
        if (mark.pin != null) Destroy(mark.pin.gameObject);
        marks.Remove(mark);
    }

    public void Move(Mark mark, CoursePoint at)
    {
        mark.at = at;
        Place(mark);
    }

    public GuessLines.Line AddLine(CoursePoint from, CoursePoint to, Color color, float width = 4f)
    {
        var line = new GuessLines.Line { places = new[] { from, to }, color = color, width = width, dash = 13f };
        lines.all.Add(line);
        LayLines();
        return line;
    }

    // How much of a line is drawn, from its first place (RunSessionGuessShow: the lines grow out from the start)
    public void Grow(GuessLines.Line line, float share)
    {
        if (line.share == share) return;
        line.share = share;
        lines.SetVerticesDirty();
    }

    // As close (View.z) as this many metres fill the frame's shorter side
    public float CloseTo(float metres) => map == null ? 1f : Mathf.Min(view.rect.width, view.rect.height) / Mathf.Max(1f, metres * PixelsPerMetre);

    // The view (View) with this place in the middle
    public Vector3 ViewOf(CoursePoint place, float close)
    {
        Vector2 at = Pixel(place);
        return new Vector3(at.x, at.y, close);
    }

    public void AddRing(CoursePoint middle, double radius, Color color, float width = 5f)
    {
        var places = new CoursePoint[97];
        for (int i = 0; i < places.Length; i++)
        {
            double a = i * Math.PI * 2.0 / (places.Length - 1);
            places[i] = new CoursePoint(middle.e + Math.Cos(a) * radius, middle.n + Math.Sin(a) * radius);
        }
        lines.all.Add(new GuessLines.Line { places = places, color = color, width = width, dash = 14f });
        LayLines();
    }

    // ---- Laying it out ----

    void Lay()
    {
        if (map == null || size.x <= 0f) return;
        laidOut = view.rect.size;
        scale = Mathf.Clamp(scale, WholeScale, Mathf.Max(WholeScale, 40f / Mathf.Max(0.01f, PixelsPerMetre)));
        // The picture never leaves the frame
        Vector2 half = view.rect.size / 2f / scale;
        centre.x = half.x * 2f >= size.x ? size.x / 2f : Mathf.Clamp(centre.x, half.x, size.x - half.x);
        centre.y = half.y * 2f >= size.y ? size.y / 2f : Mathf.Clamp(centre.y, half.y, size.y - half.y);
        picture.rectTransform.sizeDelta = size * scale;
        picture.rectTransform.anchoredPosition = (size / 2f - centre) * scale;
        foreach (Mark m in marks) Place(m);
        LayLines();
    }

    void Place(Mark m)
    {
        if (m.pin != null) m.pin.rectTransform.anchoredPosition = Local(m.at);
    }

    void LayLines()
    {
        if (map == null) return;
        foreach (GuessLines.Line line in lines.all)
        {
            if (line.points == null) line.points = new Vector2[line.places.Length];
            for (int i = 0; i < line.places.Length; i++) line.points[i] = Local(line.places[i]);
        }
        lines.SetVerticesDirty();
    }

    void LateUpdate()
    {
        if (map != null && view.rect.size != laidOut) Lay();
    }

    // ---- The mouse ----

    // The click that opened the map must not place a pin on it
    public void IgnoreClicks(float seconds) => ignoreClicksUntil = Time.unscaledTime + seconds;

    bool Inside(PointerEventData data, out Vector2 local) =>
        RectTransformUtility.ScreenPointToLocalPointInRectangle(view, data.position, data.pressEventCamera, out local);

    public void OnPointerClick(PointerEventData data)
    {
        if (!interactive || map == null || data.dragging || Time.unscaledTime < ignoreClicksUntil) return;
        if (data.button == PointerEventData.InputButton.Left && Inside(data, out Vector2 at)) Clicked?.Invoke(FromLocal(at));
    }

    public void OnBeginDrag(PointerEventData data) { }
    public void OnEndDrag(PointerEventData data) { }

    public void OnDrag(PointerEventData data)
    {
        if (!interactive || map == null) return;
        centre -= data.delta / ScreenSettings.FitScale() / scale;
        Lay();
    }

    public void OnScroll(PointerEventData data)
    {
        if (!interactive || map == null || !Inside(data, out Vector2 at)) return;
        // The place under the mouse stays under it
        Vector2 pixel = centre + at / scale;
        scale *= Mathf.Pow(1.22f, Mathf.Clamp(data.scrollDelta.y, -3f, 3f));
        scale = Mathf.Clamp(scale, WholeScale, Mathf.Max(WholeScale, 40f / Mathf.Max(0.01f, PixelsPerMetre)));
        centre = pixel - at / scale;
        Lay();
    }
}

// Another player's mouse on the map: an arrow, white with a dark edge, its point on the place
[RequireComponent(typeof(CanvasRenderer))]
public class GuessHand : MaskableGraphic
{
    static readonly Vector2[] Shape = { new Vector2(0f, 0f), new Vector2(0f, -34f), new Vector2(8f, -26.5f), new Vector2(13.5f, -39f), new Vector2(19.5f, -36.5f), new Vector2(14f, -24.5f), new Vector2(24.5f, -24.5f) };
    // The arrow's head, and its shaft
    static readonly int[] Faces = { 0, 2, 1, 0, 5, 2, 0, 6, 5, 2, 5, 4, 2, 4, 3 };

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        // The edge: the same arrow in dark, moved a little each way
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI / 4f;
            Arrow(vh, new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 2.6f, new Color32(16, 26, 20, 255));
        }
        Arrow(vh, Vector2.zero, Color.white);
    }

    static void Arrow(VertexHelper vh, Vector2 by, Color32 color)
    {
        int at = vh.currentVertCount;
        foreach (Vector2 p in Shape) vh.AddVert(p + by, color, Vector2.zero);
        for (int i = 0; i < Faces.Length; i += 3) vh.AddTriangle(at + Faces[i], at + Faces[i + 1], at + Faces[i + 2]);
    }
}

// The four corners of the picture, covered in the frame's colour outside a round corner
[RequireComponent(typeof(CanvasRenderer))]
public class GuessCorners : MaskableGraphic
{
    const float Radius = 20f;
    const int Steps = 12;

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        Color32 full = color, none = new Color(color.r, color.g, color.b, 0f);
        for (int c = 0; c < 4; c++)
        {
            Vector2 side = new Vector2(c == 0 || c == 3 ? 1f : -1f, c < 2 ? 1f : -1f);
            Vector2 corner = r.center + Vector2.Scale(r.size * 0.5f, side), middle = corner - side * Radius;
            int at = vh.currentVertCount;
            vh.AddVert(corner, full, Vector2.zero);
            for (int i = 0; i <= Steps; i++)
            {
                float a = Mathf.PI * 0.5f * i / Steps;
                Vector2 dir = Vector2.Scale(new Vector2(Mathf.Cos(a), Mathf.Sin(a)), side);
                vh.AddVert(middle + dir * Radius, full, Vector2.zero);
                vh.AddVert(middle + dir * (Radius - 1.2f), none, Vector2.zero);     // a soft edge
            }
            for (int i = 0; i < Steps; i++)
            {
                int a = at + 1 + i * 2;
                vh.AddTriangle(at, a, a + 2);
                vh.AddTriangle(a, a + 1, a + 2);
                vh.AddTriangle(a + 2, a + 1, a + 3);
            }
        }
    }
}

// The dashed lines and rings on the map
[RequireComponent(typeof(CanvasRenderer))]
public class GuessLines : MaskableGraphic
{
    public class Line
    {
        public CoursePoint[] places;
        public Vector2[] points;
        public Color color;
        public float width, dash, share = 1f;
    }

    public readonly List<Line> all = new List<Line>();
    const float Far = 3000f;    // units from the middle of the frame: dashes beyond are not made (zoomed far in)

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        foreach (Line line in all)
        {
            if (line.points == null || line.share <= 0f) continue;
            float along = 0f, step = line.dash * 1.8f;
            for (int i = 0; i + 1 < line.points.Length; i++)
            {
                Vector2 a = line.points[i], b = line.points[i + 1];
                float length = (b - a).magnitude;
                if (length < 0.01f) continue;
                Vector2 dir = (b - a) / length;
                length *= line.share;
                // Only the part in sight (a line can be tens of thousands of units long when zoomed in)
                float near = Vector2.Dot(-a, dir), from = Mathf.Max(0f, near - Far), to = Mathf.Min(length, near + Far);
                for (float at = Mathf.Floor((along + from) / step) * step - along; at < to; at += step)
                {
                    float s = Mathf.Max(from, at), t = Mathf.Min(to, at + line.dash);
                    if (t > s && vh.currentVertCount < 60000) Bar(vh, a + dir * s, a + dir * t, line.width, line.color);
                }
                along += length;
            }
        }
    }

    static void Bar(VertexHelper vh, Vector2 a, Vector2 b, float width, Color32 color)
    {
        Vector2 d = (b - a).normalized, side = new Vector2(-d.y, d.x) * width * 0.5f;
        int at = vh.currentVertCount;
        vh.AddVert(a - side, color, Vector2.zero);
        vh.AddVert(a + side, color, Vector2.zero);
        vh.AddVert(b + side, color, Vector2.zero);
        vh.AddVert(b - side, color, Vector2.zero);
        vh.AddTriangle(at, at + 1, at + 2);
        vh.AddTriangle(at, at + 2, at + 3);
    }
}

// A pin with its point on the place, or (flag) a round sign with a flag in it, its middle on the place
[RequireComponent(typeof(CanvasRenderer))]
public class GuessPin : MaskableGraphic
{
    public bool flag;
    public float height = 46f;

    static readonly Color Edge = new Color(0.06f, 0.1f, 0.08f, 0.55f);

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        float r = height * 0.36f;
        // (a pin only there beside others is drawn weaker: all of it)
        Color edge = new Color(Edge.r, Edge.g, Edge.b, Edge.a * color.a), white = new Color(1f, 1f, 1f, color.a);
        if (flag)
        {
            r = height * 0.5f;
            Drop(vh, Vector2.zero, r + 1.5f, 0f, edge);
            Drop(vh, Vector2.zero, r, 0f, white);
            Drop(vh, Vector2.zero, r * 0.86f, 0f, color);
            float u = r * 0.1f;
            Quad(vh, new Vector2(-3.6f * u, -5f * u), new Vector2(-2.4f * u, 5f * u), Color.white);
            int at = vh.currentVertCount;
            vh.AddVert(new Vector2(-2.4f * u, 5f * u), Color.white, Vector2.zero);
            vh.AddVert(new Vector2(4.6f * u, 2.4f * u), Color.white, Vector2.zero);
            vh.AddVert(new Vector2(-2.4f * u, -0.3f * u), Color.white, Vector2.zero);
            vh.AddTriangle(at, at + 1, at + 2);
            return;
        }
        Vector2 middle = new Vector2(0f, height - r);
        Drop(vh, middle, r + 1.5f, height - r + 2f, edge);
        Drop(vh, middle, r, height - r, white);
        Drop(vh, middle, r * 0.76f, (height - r) * 0.74f, color);
    }

    // A circle, drawn out to a point this far below its middle (0: only the circle)
    static void Drop(VertexHelper vh, Vector2 middle, float r, float point, Color32 color)
    {
        const int Steps = 40;
        int centre = vh.currentVertCount;
        vh.AddVert(middle, color, Vector2.zero);
        // Where the straight sides leave the circle
        float open = point > r ? Mathf.Acos(r / point) : 0f;
        for (int i = 0; i <= Steps; i++)
        {
            float a = -Mathf.PI / 2f + open + (2f * Mathf.PI - 2f * open) * i / Steps;
            vh.AddVert(middle + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r, color, Vector2.zero);
        }
        for (int i = 0; i < Steps; i++) vh.AddTriangle(centre, centre + 1 + i, centre + 2 + i);
        if (point <= r) return;
        int tip = vh.currentVertCount;
        vh.AddVert(middle + Vector2.down * point, color, Vector2.zero);
        vh.AddTriangle(centre, tip, centre + 1);
        vh.AddTriangle(centre, centre + 1 + Steps, tip);
    }

    static void Quad(VertexHelper vh, Vector2 a, Vector2 b, Color32 color)
    {
        int at = vh.currentVertCount;
        vh.AddVert(new Vector2(a.x, a.y), color, Vector2.zero);
        vh.AddVert(new Vector2(a.x, b.y), color, Vector2.zero);
        vh.AddVert(new Vector2(b.x, b.y), color, Vector2.zero);
        vh.AddVert(new Vector2(b.x, a.y), color, Vector2.zero);
        vh.AddTriangle(at, at + 1, at + 2);
        vh.AddTriangle(at, at + 2, at + 3);
    }
}
