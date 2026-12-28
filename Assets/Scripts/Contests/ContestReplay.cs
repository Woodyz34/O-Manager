using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The replays of a weekly or daily contest, shown on the contests page (no race scene needed): the map picture with
// the course, and
//  - for a race: the runners' ways round, growing as the time goes, with a dot and the name at the front; the whole
//    course or one leg at a time, everyone starting the leg together, with the leg times (2026-11-24, the user);
//  - for the route choice game: one leg at a time with its routes, and which route each runner picked.
// Only shown after the player has run the contest themselves (the cloud says no before that).
public class ContestReplay : MonoBehaviour
{
    // ---- What a replay holds (ContestRun writes it) ----

    public class ChoiceRoute
    {
        public int colour;
        public float seconds;
        public List<Vector3> world = new List<Vector3>();   // when written, in the race scene
        public List<CoursePoint> points = new List<CoursePoint>();   // when read back
    }

    public class ChoiceLeg
    {
        public int leg;
        public int fastest;
        public int pick;      // -1 time ran out
        public int points;
        public List<ChoiceRoute> routes = new List<ChoiceRoute>();
    }

    public class Runner
    {
        public string name;
        public int place;
        public bool me;
        public Color color;
        public List<float> times = new List<float>();          // game seconds
        public List<CoursePoint> track = new List<CoursePoint>();
        public List<ChoiceLeg> legs = new List<ChoiceLeg>();
        public List<float> controlTimes = new List<float>();   // when each control (1.., then the finish) was reached
        public bool shown = true;
        public bool dnf;              // did not finish or disqualified: the way they ran is shown, with no place
        // drawn
        public UIRouteLine line;
        public UIRouteLine edge;      // a dark edge under the line, so it shows on every kind of ground
        public RectTransform dot;
        public TextMeshProUGUI dotLabel;
        public TextMeshProUGUI listLabel;
        public Image listLook;        // the runner's button in the list
        public Image swatch;          // the colour dot on it
        public Image checkBox, checkMark;   // the show/hide box at the right of the button
        public Outline followMark;    // an orange edge round the button while the map follows this runner
        public List<Vector2> drawn = new List<Vector2>();   // the part of the route on the map now (for the hover)
        // legs: the track point at each control (ends[0] = 0, the start) and the time on each leg (game seconds)
        public int[] ends;
        public float[] legSeconds;
        public int viewFrom, viewTo;
        public float viewOffset;
    }

    static readonly Color[] Palette =
    {
        new Color(0.91f, 0.45f, 0.16f), new Color(0.13f, 0.47f, 0.85f), new Color(0.20f, 0.62f, 0.33f),
        new Color(0.80f, 0.16f, 0.30f), new Color(0.55f, 0.30f, 0.75f), new Color(0.10f, 0.65f, 0.70f), new Color(0.85f, 0.70f, 0.10f),
        new Color(0.45f, 0.30f, 0.20f), new Color(0.95f, 0.35f, 0.70f), new Color(0.30f, 0.30f, 0.30f), new Color(0.55f, 0.75f, 0.15f)
    };

    // Reads one replay; false when it can not be read
    public static bool Read(string json, CourseData course, Runner runner)
    {
        if (string.IsNullOrEmpty(json)) return false;
        try
        {
            JObject o = JObject.Parse(json);
            CoursePoint origin = course.AllPoints()[0];
            string kind = (string)o["k"];
            if (kind == "race")
            {
                JArray t = (JArray)o["t"], p = (JArray)o["p"];
                int n = Mathf.Min(t.Count, p.Count / 2);
                for (int i = 0; i < n; i++)
                {
                    runner.times.Add((int)t[i] / 10f);
                    runner.track.Add(new CoursePoint(origin.e + (int)p[2 * i] / 10.0, origin.n + (int)p[2 * i + 1] / 10.0));
                }
                if (o["c"] is JArray c) foreach (JToken x in c) runner.controlTimes.Add((int)x / 10f);
                return n > 0;
            }
            if (kind == "rc")
            {
                foreach (JObject l in (JArray)o["legs"])
                {
                    ChoiceLeg leg = new ChoiceLeg { leg = (int)l["l"], fastest = (int)l["f"], pick = (int)l["pick"], points = (int)l["pts"] };
                    foreach (JObject r in (JArray)l["r"])
                    {
                        ChoiceRoute route = new ChoiceRoute { colour = (int)r["c"], seconds = (float)r["s"] };
                        JArray p = (JArray)r["p"];
                        for (int i = 0; i + 1 < p.Count; i += 2)
                            route.points.Add(new CoursePoint(origin.e + (int)p[i] / 10.0, origin.n + (int)p[i + 1] / 10.0));
                        leg.routes.Add(route);
                    }
                    runner.legs.Add(leg);
                }
                return runner.legs.Count > 0;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("ContestReplay: unreadable replay: " + e.Message);
        }
        return false;
    }

    // ---- The view ----

    CourseData course;
    MapDefinition map;
    MapBackground background;
    bool routeChoice;
    List<Runner> runners;
    Action onClose;

    RectTransform viewport;
    RawImage picture;
    RectTransform overlay;
    float fitScale;        // picture pixels -> UI units when fitted
    float zoom = 1f;
    Vector2 areaCenterUV;
    RectTransform side;
    TextMeshProUGUI clockText;
    Slider slider;
    Button playButton, speedButton;
    TextMeshProUGUI legTitle;
    RectTransform legList;
    readonly List<UIRouteLine> legLines = new List<UIRouteLine>();
    float time, endTime;   // endTime: the last runner is in
    float PlayEnd => routesOnly ? endTime : endTime + ReplayTail.RunOut();   // and the tails are gone
    float speed = 1f;      // x1 = the race's own pace (20 game seconds per real second)
    bool playing = true;
    bool settingSlider;
    int legIndex;
    List<int> legNumbers = new List<int>();
    int raceLegs;          // race: the number of legs (start - 1 ... last - finish)
    int raceLeg;           // race: 0 = the whole course, else the leg shown
    TextMeshProUGUI raceLegTitle;
    TextMeshProUGUI legTimes;
    bool dragging;
    Vector2 dragFrom;
    bool routesOnly;       // race: every route drawn whole, no dots, the clock stopped
    Button routesButton;
    // Follow runner (2026-11-26, Anders: in every replay): the map keeps your runner (else the first shown one) in the
    // middle, zoomed in. Off: the whole course or leg fitted again.
    Button followButton;
    bool follow;
    // Follow any runner (2026-12-04, the user): click a runner in the list to follow them, again to stop; the box at
    // the right shows or hides them. The Follow runner button is gone from the time bar, which kept the slider small.
    Runner followed;
    const float FollowZoom = 4f;
    readonly List<(Runner runner, Image image)> runnerButtons = new List<(Runner, Image)>();
    Button previousLegButton, nextLegButton;
    TextMeshProUGUI titleText;

    // The map turned so the shown leg runs from the bottom (the control you run from) to the top (the one you run to),
    // both in the middle, with every route of the leg on the screen however far round it goes; the next leg glides
    // into place (2026-12-03, the user). The whole course stays north up.
    RectTransform turn;
    float angle;                       // degrees the map is turned now
    bool gliding;
    float glideTime;
    const float GlideSeconds = 0.6f;
    float glideFromScale, glideToScale, glideFromAngle, glideToAngle;
    Vector2 glideFromCenter, glideToCenter;

    // Hover (2026-12-03, the user): a runner in the list shows their route, a route on the map shows its runner
    Runner listHover, mapHover, highlighted;
    bool highlightDirty = true;
    int routeListHover = -1, routeMapHover = -1, routeHighlighted = -2;
    const float HoverReach = 14f;      // UI units from a line that still counts as on it

    // The course is part of the map: the marks are the race's own size (CourseRenderer; 75 m across on a forest map, smaller
    // on a sprint map since 2026-12-28), the line and the purple lines
    // between the rings grow and shrink with it, so the course looks the same at every zoom (2026-12-03, the user:
    // zoomed far in, the ring was tiny next to the map). Sizes in metres; never thinner than MinLineWidth UI units.
    float RingRadiusMeters => CourseRenderer.DefaultControlRadiusMeters * CourseRenderer.SizeFor(map);
    float RingWidthMeters => CourseRenderer.LineWidthMeters * CourseRenderer.SizeFor(map);
    bool ringsCut;         // the map's objects are read and the rings opened for them (RingCuts)
    const float MinLineWidth = 1.5f;
    Vector2 ringUV;        // a ring's radius on the map, as a step in UV (RingUV)
    // Route lines as thick as in the route choice game, each with a dark edge (2026-11-29, the user: a bit too thin)
    const float RouteWidth = 7f, MyRouteWidth = 8f, RouteEdgeWidth = 11f, MyRouteEdgeWidth = 12f;
    readonly List<Vector2> markCenters = new List<Vector2>();
    readonly List<UIRouteLine> markRings = new List<UIRouteLine>();
    readonly List<UIRouteLine> markLegs = new List<UIRouteLine>();
    UIRouteLine finishInner;
    Vector2 marksDrawnFor;

    // Any number of runners (2026-11-26, the user: no limit of 10): the palette first, then colours spread round the
    // colour wheel so neighbours still differ
    static Color ColourFor(int i)
    {
        if (i < Palette.Length - 1) return Palette[1 + i];
        float hue = (0.13f + (i - Palette.Length + 1) * 0.61803f) % 1f;
        float value = (i / 3) % 2 == 0 ? 0.78f : 0.60f;
        return Color.HSVToRGB(hue, 0.75f, value);
    }

    // routesOnly: the race's routes drawn whole at once, no replay (2026-11-26, the user: "se vägvalen utan att
    // behöva kolla på reprisen"); the Replay button starts the replay from there
    public static ContestReplay Open(CourseData course, bool routeChoice, List<Runner> runners, Action onClose, bool routesOnly = false)
    {
        GameObject go = new GameObject("Contest replay", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 400;
        ScreenSettings.Fit(go.GetComponent<CanvasScaler>());
        ContestReplay view = go.AddComponent<ContestReplay>();
        view.course = course;
        view.routeChoice = routeChoice;
        view.runners = runners;
        view.onClose = onClose;
        // Races open on the replay from 0 s, playing at once (2026-12-03, the user: "See replay", always from the
        // start); the Route choices button shows the routes leg by leg. routesOnly opens straight on the first leg.
        view.routesOnly = routesOnly && !routeChoice;
        for (int i = 0; i < runners.Count; i++) runners[i].color = runners[i].me ? Palette[0] : ColourFor(i);
        view.Build();
        if (view.routesOnly && view.raceLegs > 0) view.ShowRaceLeg(1);
        return view;
    }

    void Build()
    {
        map = MapDefinition.Find(course.mapId);
        background = map != null ? map.GetBackground(course.background) : null;

        Image sheet = CourseUI.Panel("Sheet", transform, CourseUI.CardSolid, false);
        CourseUI.Stretch(sheet.rectTransform);

        // The map, left of the side panel
        Image frame = CourseUI.Panel("Map", sheet.transform, CourseUI.Hex("DCE8D6"), false);
        frame.rectTransform.anchorMin = Vector2.zero;
        frame.rectTransform.anchorMax = Vector2.one;
        frame.rectTransform.offsetMin = new Vector2(0, routeChoice ? 0 : 110);
        frame.rectTransform.offsetMax = new Vector2(-480, 0);
        frame.gameObject.AddComponent<RectMask2D>();
        viewport = frame.rectTransform;
        // The map turns round the middle of the map area, so one leg always runs from the bottom to the top
        turn = CourseUI.Rect("Turn", viewport);
        turn.anchorMin = turn.anchorMax = turn.pivot = new Vector2(0.5f, 0.5f);
        turn.sizeDelta = Vector2.zero;
        turn.anchoredPosition = Vector2.zero;
        picture = CourseUI.Rect("Picture", turn).gameObject.AddComponent<RawImage>();
        picture.raycastTarget = false;
        picture.rectTransform.anchorMin = picture.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        picture.rectTransform.pivot = Vector2.zero;
        Sprite sprite = background != null ? MapPackages.LoadSprite(background) : null;
        if (sprite != null)
        {
            picture.texture = sprite.texture;
            Rect r = sprite.textureRect;
            picture.uvRect = new Rect(r.x / sprite.texture.width, r.y / sprite.texture.height, r.width / sprite.texture.width, r.height / sprite.texture.height);
        }
        overlay = CourseUI.Rect("Overlay", picture.rectTransform);
        CourseUI.Stretch(overlay);

        // The side panel
        Image panel = CourseUI.Panel("Side", sheet.transform, CourseUI.Card, false);
        panel.rectTransform.anchorMin = new Vector2(1, 0);
        panel.rectTransform.anchorMax = new Vector2(1, 1);
        panel.rectTransform.pivot = new Vector2(1, 0.5f);
        panel.rectTransform.sizeDelta = new Vector2(480, 0);
        panel.rectTransform.anchoredPosition = Vector2.zero;
        side = panel.rectTransform;
        TextMeshProUGUI title = CourseUI.Text("Title", side, routeChoice ? "Route choices" : "Replay", 40, CourseUI.Ink, FontStyles.Bold);
        titleText = title;
        CourseUI.Place(title.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(28, -24), new Vector2(424, 56));
        TextMeshProUGUI sub = CourseUI.Text("Course", side, course.name + "\n" + CourseFilter.Facts(course), 20, CourseUI.InkMuted);
        CourseUI.Place(sub.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(28, -82), new Vector2(424, 64));
        Button close = CourseUI.Button("Close", side, "Close", CourseUI.ButtonKind.Light, Close, 24);
        CourseUI.Place((RectTransform)close.transform, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 28), new Vector2(424, 62));

        if (sprite == null)
        {
            TextMeshProUGUI missing = CourseUI.Text("Missing", viewport, "The map of this course is not on this computer.", 30, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
            CourseUI.Stretch(missing.rectTransform, 40, 40, 40, 40);
            return;
        }

        DrawCourse();
        if (routeChoice) BuildChoices(); else BuildRace();
        Fit(true);
    }

    // ---- Map placement ----

    Vector2 UV(CoursePoint p) => background.WorldToUV(map.ToWorld(p));
    Vector2 UV(Vector3 world) => background.WorldToUV(world);

    // A control ring's radius (RingRadiusMeters) on the map picture, as a step in UV
    Vector2 RingUV()
    {
        if (ringUV == Vector2.zero && background != null && map != null)
        {
            List<CoursePoint> all = course != null ? course.AllPoints() : null;
            Vector3 at = all != null && all.Count > 0 ? map.ToWorld(all[0]) : Vector3.zero;
            ringUV = UV(at + Vector3.right * RingRadiusMeters * MapDefinition.WorldUnitsPerMeter) - UV(at);
        }
        return ringUV;
    }

    // The two controls of the leg on the screen now, or false for the whole course
    bool ShownLeg(out CoursePoint from, out CoursePoint to)
    {
        from = to = default;
        List<CoursePoint> all = course.AllPoints();
        int leg = routeChoice ? (legNumbers.Count > 0 ? legNumbers[Mathf.Clamp(legIndex, 0, legNumbers.Count - 1)] : 0) : raceLeg;
        if (leg <= 0 || leg >= all.Count) return false;
        from = all[leg - 1];
        to = all[leg];
        return true;
    }

    // The points of everything drawn for the leg (or the whole course), in UV
    List<Vector2> ShownPoints()
    {
        List<Vector2> points = new List<Vector2>();
        bool leg = ShownLeg(out CoursePoint from, out CoursePoint to);
        if (leg)
        {
            points.Add(UV(from));
            points.Add(UV(to));
            if (routeChoice)
            {
                foreach (LegRoute r in legRoutes) points.AddRange(r.uv);
            }
            else foreach (Runner r in runners)
                {
                    if (!r.shown) continue;
                    for (int i = Mathf.Max(0, r.viewFrom); i <= r.viewTo && i < r.track.Count; i++) points.Add(UV(r.track[i]));
                }
            return points;
        }
        foreach (CoursePoint p in course.AllPoints()) points.Add(UV(p));
        foreach (Runner r in runners)
        {
            foreach (CoursePoint p in r.track) points.Add(UV(p));
            foreach (ChoiceLeg l in r.legs) foreach (ChoiceRoute route in l.routes) foreach (CoursePoint p in route.points) points.Add(UV(p));
        }
        return points;
    }

    // Fits the leg (or the whole course) on the screen. A leg: turned so its first control is at the bottom and the
    // last at the top, the line between them up the middle, wide and tall enough for every route however far round
    // it goes. Glides there unless instant.
    void Fit(bool instant = false)
    {
        if (background == null) return;
        Vector2 size = background.pixelSize;
        float toAngle = 0f;
        Vector2 center;
        float halfW, halfH;
        List<Vector2> points = ShownPoints();
        if (ShownLeg(out CoursePoint fromPoint, out CoursePoint toPoint))
        {
            Vector2 a = Vector2.Scale(UV(fromPoint), size), b = Vector2.Scale(UV(toPoint), size);
            Vector2 d = b - a;
            if (d.sqrMagnitude > 1e-4f) toAngle = 90f - Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
            Quaternion q = Quaternion.Euler(0f, 0f, toAngle);
            Vector2 ra = q * a, rb = q * b;
            float axisX = (ra.x + rb.x) / 2f, midY = (ra.y + rb.y) / 2f;
            float length = d.magnitude;
            // Never closer than the leg itself with some room round it
            halfH = length * 0.6f;
            halfW = length * 0.3f;
            foreach (Vector2 uv in points)
            {
                Vector2 rp = q * Vector2.Scale(uv, size);
                halfW = Mathf.Max(halfW, Mathf.Abs(rp.x - axisX));
                halfH = Mathf.Max(halfH, Mathf.Abs(rp.y - midY));
            }
            Vector2 c = Quaternion.Inverse(q) * new Vector3(axisX, midY, 0f);
            center = new Vector2(c.x / size.x, c.y / size.y);
        }
        else
        {
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            foreach (Vector2 uv in points) { min = Vector2.Min(min, uv); max = Vector2.Max(max, uv); }
            if (points.Count == 0) min = max = new Vector2(0.5f, 0.5f);
            center = (min + max) / 2f;
            halfW = (max.x - min.x) * size.x / 2f;
            halfH = (max.y - min.y) * size.y / 2f;
        }
        areaCenterUV = center;
        Rect view = viewport.rect;
        // Room for the rings round the outermost controls
        float ringPx = Vector2.Scale(RingUV(), size).magnitude;
        halfW += ringPx;
        halfH += ringPx;
        float scale = Mathf.Min((view.width - 16f) / Mathf.Max(1f, halfW * 2.2f), (view.height - 16f) / Mathf.Max(1f, halfH * 2.2f));
        scale = Mathf.Max(0.0001f, scale);
        float newZoom = follow ? FollowZoom : 1f;
        if (instant || turn == null)
        {
            gliding = false;
            fitScale = scale;
            zoom = newZoom;
            SetAngle(toAngle);
            Place(center);
            return;
        }
        glideFromScale = fitScale * zoom;
        glideToScale = scale * newZoom;
        glideFromCenter = CenterUV();
        glideToCenter = center;
        glideFromAngle = angle;
        glideToAngle = angle + Mathf.DeltaAngle(angle, toAngle);
        fitScale = scale;
        zoom = newZoom;
        glideTime = 0f;
        gliding = true;
    }

    void SetAngle(float degrees)
    {
        angle = degrees;
        if (turn != null) turn.localRotation = Quaternion.Euler(0f, 0f, angle);
    }

    // One step of the glide to the next leg
    void Glide()
    {
        if (!gliding || background == null) return;
        glideTime += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(glideTime / GlideSeconds);
        float e = t * t * (3f - 2f * t);
        float total = Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(1e-6f, glideFromScale)), Mathf.Log(Mathf.Max(1e-6f, glideToScale)), e));
        SetAngle(Mathf.Lerp(glideFromAngle, glideToAngle, e));
        Vector2 size = background.pixelSize * total;
        picture.rectTransform.sizeDelta = size;
        Vector2 c = Vector2.Lerp(glideFromCenter, glideToCenter, e);
        picture.rectTransform.anchoredPosition = -Vector2.Scale(c, size);
        DrawMarks();
        if (t >= 1f)
        {
            gliding = false;
            Place(glideToCenter);
        }
    }

    // Puts the picture so the given point of it is in the middle of the map area
    void Place(Vector2 centerUV)
    {
        Vector2 size = background.pixelSize * fitScale * zoom;
        picture.rectTransform.sizeDelta = size;
        picture.rectTransform.anchoredPosition = -Vector2.Scale(centerUV, size);
        DrawMarks();
    }

    Vector2 CenterUV()
    {
        Vector2 size = picture.rectTransform.sizeDelta;
        Vector2 pos = picture.rectTransform.anchoredPosition;
        return new Vector2(-pos.x / Mathf.Max(1f, size.x), -pos.y / Mathf.Max(1f, size.y));
    }

    void HandleInput()
    {
        if (background == null) return;
        Vector2 mouse = Input.mousePosition;
        bool overMap = RectTransformUtility.RectangleContainsScreenPoint(viewport, mouse, null);
        float scroll = Input.mouseScrollDelta.y;
        if (overMap && Mathf.Abs(scroll) > 0.01f)
        {
            if (gliding) { gliding = false; SetAngle(glideToAngle); Place(glideToCenter); }
            RectTransformUtility.ScreenPointToLocalPointInRectangle(picture.rectTransform, mouse, null, out Vector2 before);
            Vector2 beforeUV = new Vector2(before.x / picture.rectTransform.sizeDelta.x, before.y / picture.rectTransform.sizeDelta.y);
            zoom = Mathf.Clamp(zoom * Mathf.Pow(1.15f, scroll), 0.5f, 12f);
            Vector2 size = background.pixelSize * fitScale * zoom;
            picture.rectTransform.sizeDelta = size;
            // In the turned frame, so the point under the mouse stays under it
            RectTransformUtility.ScreenPointToLocalPointInRectangle(turn, mouse, null, out Vector2 mouseInTurn);
            picture.rectTransform.anchoredPosition = mouseInTurn - Vector2.Scale(beforeUV, size);
            DrawMarks();
        }
        if (overMap && !follow && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)))
        {
            if (gliding) { gliding = false; SetAngle(glideToAngle); Place(glideToCenter); }
            dragging = true;
            dragFrom = mouse;
        }
        if (!(Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2))) dragging = false;
        if (dragging)
        {
            Canvas canvas = GetComponent<Canvas>();
            float factor = canvas != null ? canvas.scaleFactor : 1f;
            Vector2 delta = (mouse - dragFrom) / Mathf.Max(0.01f, factor);
            picture.rectTransform.anchoredPosition += (Vector2)(Quaternion.Inverse(turn.localRotation) * delta);
            dragFrom = mouse;
        }
    }

    // ---- Hover: a runner (or route) in the list and its line on the map ----

    static float DistanceToLine(Vector2 p, List<Vector2> line, Vector2 size)
    {
        float best = float.MaxValue;
        for (int i = 0; i < line.Count; i++)
        {
            Vector2 a = Vector2.Scale(line[i], size);
            if (i == 0 || line.Count == 1) { best = Mathf.Min(best, Vector2.Distance(p, a)); if (line.Count == 1) break; continue; }
            Vector2 b = Vector2.Scale(line[i - 1], size);
            Vector2 ab = a - b;
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - b, ab) / ab.sqrMagnitude) : 0f;
            best = Mathf.Min(best, Vector2.Distance(p, b + ab * t));
        }
        return best;
    }

    // Which line is under the mouse (the closest one within reach), by the map's own lines
    void FindMapHover()
    {
        mapHover = null;
        int route = -1;
        Vector2 mouse = Input.mousePosition;
        bool overMap = !dragging && RectTransformUtility.RectangleContainsScreenPoint(viewport, mouse, null);
        if (overMap && RectTransformUtility.ScreenPointToLocalPointInRectangle(picture.rectTransform, mouse, null, out Vector2 local))
        {
            Vector2 size = picture.rectTransform.sizeDelta;
            float best = HoverReach;
            if (routeChoice)
            {
                for (int i = 0; i < legRoutes.Count; i++)
                {
                    float d = DistanceToLine(local, legRoutes[i].uv, size);
                    if (d < best) { best = d; route = i; }
                }
            }
            else foreach (Runner r in runners)
                {
                    if (!r.shown || r.drawn.Count == 0) continue;
                    float d = DistanceToLine(local, r.drawn, size);
                    if (d < best) { best = d; mapHover = r; }
                }
        }
        if (routeChoice) routeMapHover = route;
    }

    void ShowHighlight()
    {
        if (routeChoice)
        {
            int want = routeListHover >= 0 ? routeListHover : routeMapHover;
            if (want == routeHighlighted && !highlightDirty) return;
            routeHighlighted = want;
            highlightDirty = false;
            for (int i = 0; i < legRoutes.Count; i++)
            {
                LegRoute r = legRoutes[i];
                bool on = i == want, dim = want >= 0 && !on;
                if (r.line != null)
                {
                    r.line.Width = on ? r.lineWidth * 1.7f : r.lineWidth;
                    r.line.color = dim ? new Color(r.colour.r, r.colour.g, r.colour.b, 0.3f) : r.colour;
                }
                if (r.edge != null)
                {
                    r.edge.Width = on ? r.edgeWidth * 1.6f : r.edgeWidth;
                    r.edge.color = new Color(0.08f, 0.08f, 0.08f, dim ? 0.15f : on ? 0.85f : 0.6f);
                }
                if (on && r.edge != null) { r.edge.transform.SetAsLastSibling(); r.line.transform.SetAsLastSibling(); }
                if (r.row != null) r.row.color = on ? Color.Lerp(CourseUI.Soft, r.colour, 0.35f) : CourseUI.Soft;
            }
            return;
        }
        // The picked runner stays highlighted, leg after leg, until clicked again (2026-12-04, the user)
        Runner who = listHover ?? mapHover ?? followed;
        if (who == highlighted && !highlightDirty) return;
        highlighted = who;
        highlightDirty = false;
        foreach (Runner r in runners)
        {
            bool on = r == who, dim = who != null && !on;
            float width = r.me ? MyRouteWidth : RouteWidth, edgeWidth = r.me ? MyRouteEdgeWidth : RouteEdgeWidth;
            if (r.line != null)
            {
                r.line.Width = on ? width * 1.7f : width;
                r.line.color = dim ? new Color(r.color.r, r.color.g, r.color.b, 0.3f) : r.color;
            }
            if (r.edge != null)
            {
                r.edge.Width = on ? edgeWidth * 1.6f : edgeWidth;
                r.edge.color = new Color(0.08f, 0.08f, 0.08f, dim ? 0.15f : on ? 0.85f : 0.55f);
            }
            if (on && r.edge != null && r.line != null)
            {
                r.edge.transform.SetAsLastSibling();
                r.line.transform.SetAsLastSibling();
                if (r.dot != null) r.dot.SetAsLastSibling();
            }
            ShowRunnerButton(r);
        }
    }

    // Calls back when the pointer goes onto or off a list row
    class HoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Action<bool> onHover;
        public void OnPointerEnter(PointerEventData eventData) => onHover?.Invoke(true);
        public void OnPointerExit(PointerEventData eventData) => onHover?.Invoke(false);
        void OnDisable() => onHover?.Invoke(false);
    }

    static void OnHover(Component target, Action<bool> onHover)
    {
        HoverRelay relay = target.gameObject.AddComponent<HoverRelay>();
        relay.onHover = onHover;
    }

    // ---- The course ----

    void DrawCourse()
    {
        DrawForbidden();
        Color purple = CourseRenderer.CoursePurple;
        List<CoursePoint> points = course.AllPoints();
        markCenters.Clear();
        for (int i = 0; i < points.Count; i++)
        {
            markCenters.Add(UV(points[i]));
            if (i > 0) markLegs.Add(UIRouteLine.Make("Leg " + i, overlay, purple, MinLineWidth));
        }
        for (int i = 0; i < points.Count; i++) markRings.Add(UIRouteLine.Make(i == 0 ? "Start" : "Control " + i, overlay, purple, MinLineWidth));
        if (points.Count > 1) finishInner = UIRouteLine.Make("Finish", overlay, purple, MinLineWidth);
        marksDrawnFor = Vector2.zero;
    }

    // The rings, the start triangle and the purple lines between them, sized in metres on the map (RingRadiusMeters),
    // so they grow and shrink with the zoom like the map itself. Called whenever the picture changes size.
    void DrawMarks()
    {
        if (picture == null || markCenters.Count == 0) return;
        Vector2 size = picture.rectTransform.sizeDelta;
        if (size.x < 1f || size.y < 1f) return;
        RingCuts cuts = RingCuts.For(map);
        if (size == marksDrawnFor && ringsCut == (cuts != null)) return;
        marksDrawnFor = size;
        ringsCut = cuts != null;
        List<CoursePoint> centres = course.AllPoints();
        Vector2 ToPixels(Vector2 uv) => Vector2.Scale(uv, size);
        Vector2 ToUV(Vector2 px) => new Vector2(px.x / size.x, px.y / size.y);
        List<Vector2> Ring(Vector2 centerPx, float radius, int corners, float angle0)
        {
            List<Vector2> ring = new List<Vector2>(corners);
            for (int k = 0; k < corners; k++)
            {
                float a = angle0 + k * Mathf.PI * 2f / corners;
                ring.Add(ToUV(centerPx + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius));
            }
            return ring;
        }
        // A ring with its gaps, opened as much more as the line's round ends stick out
        List<Vector2> CutRing(int mark, float radius, float share, float width)
        {
            List<RingCuts.Gap> arcs = cuts != null && mark < centres.Count ? RingCuts.Arcs(cuts.Gaps(centres[mark], RingRadiusMeters * share)) : null;
            Vector2 centre = ToPixels(markCenters[mark]);
            if (arcs == null || arcs.Count == 0) return Ring(centre, radius, 48, 0f);
            List<Vector2> ring = new List<Vector2>();
            float end = width * 0.5f / Mathf.Max(1f, radius);
            foreach (RingCuts.Gap arc in arcs)
            {
                float from = arc.from + end, to = arc.to - end;
                if (to <= from) continue;
                int steps = Mathf.Max(2, Mathf.CeilToInt((to - from) / (Mathf.PI * 2f) * 48) + 1);
                for (int k = 0; k < steps; k++)
                {
                    float a = Mathf.Lerp(from, to, k / (steps - 1f));
                    ring.Add(ToUV(centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius));
                }
                ring.Add(UIRouteLine.Break);
            }
            return ring;
        }
        int count = markCenters.Count;
        // A ring's radius and the line widths on the screen now
        float ringRadius = Vector2.Scale(RingUV(), size).magnitude;
        float perMeter = ringRadius / RingRadiusMeters;
        float ringWidth = Mathf.Max(MinLineWidth, RingWidthMeters * perMeter);
        float legWidth = ringWidth;
        foreach (UIRouteLine r in markRings) r.Width = ringWidth;
        foreach (UIRouteLine l in markLegs) l.Width = legWidth;
        if (finishInner != null) finishInner.Width = ringWidth;
        float startRadius = ringRadius * 1.3f;
        for (int i = 0; i < count; i++)
        {
            Vector2 c = ToPixels(markCenters[i]);
            if (i == 0)
            {
                float angle0 = 0f;
                if (count > 1)
                {
                    Vector2 toward = ToPixels(markCenters[1]) - c;
                    if (toward.sqrMagnitude > 1e-6f) angle0 = Mathf.Atan2(toward.y, toward.x);
                }
                markRings[i].Set(Ring(c, startRadius, 3, angle0), true);
            }
            else markRings[i].Set(CutRing(i, ringRadius, 1f, ringWidth), true);
            if (i == count - 1 && finishInner != null) finishInner.Set(CutRing(i, ringRadius * 0.7f, 0.7f, ringWidth), true);
            if (i > 0)
            {
                // From the edge of one mark to the edge of the next; nothing when they touch
                Vector2 from = ToPixels(markCenters[i - 1]);
                Vector2 d = c - from;
                float gapFrom = i == 1 ? startRadius * 0.75f : ringRadius;
                float gapTo = ringRadius;
                List<Vector2> legLine = new List<Vector2>();
                if (d.magnitude > gapFrom + gapTo + legWidth)
                {
                    Vector2 dir = d.normalized;
                    legLine.Add(ToUV(from + dir * gapFrom));
                    legLine.Add(ToUV(c - dir * gapTo));
                }
                markLegs[i - 1].Set(legLine, false);
            }
        }
    }

    // The course's out-of-bounds areas (the AI sprint barriers too), uncrossable boundaries and bridges, as in the race
    // (ForbiddenAreaRenderer): purple north-south stripes with a border, a thick purple line, two thin side lines.
    // Before 2026-11-26 the replay left them out, so the routes seemed to go round nothing (the user).
    void DrawForbidden()
    {
        if (!ForbiddenAreas.Any(course)) return;
        bool sprint = course.IsSprint() || map.IsSprint;
        float m = MapDefinition.WorldUnitsPerMeter;
        float spacing = (sprint ? 3.2f : 12f) * m;
        float half = spacing * 0.32f / 2f;
        float bridgeHalf = (sprint ? 2.2f : 7f) * m;
        Color purple = CourseRenderer.CoursePurple;
        List<Vector2[]> stripes = new List<Vector2[]>();
        List<(List<Vector2> points, bool loop, float width)> lines = new List<(List<Vector2>, bool, float)>();
        foreach (ForbiddenArea area in course.forbidden)
        {
            if (area == null || !area.IsValid) continue;
            List<Vector3> corners = area.corners.ConvertAll(c => map.ToWorld(c));
            if (area.bridge)
            {
                for (int k = 0; k + 1 < corners.Count; k++)
                {
                    Vector3 d = corners[k + 1] - corners[k];
                    if (d.sqrMagnitude < 1e-8f) continue;
                    Vector3 side = new Vector3(-d.y, d.x, 0f).normalized * bridgeHalf;
                    lines.Add((new List<Vector2> { UV(corners[k] + side), UV(corners[k + 1] + side) }, false, 2f));
                    lines.Add((new List<Vector2> { UV(corners[k] - side), UV(corners[k + 1] - side) }, false, 2f));
                }
                continue;
            }
            if (area.line)
            {
                lines.Add((corners.ConvertAll(c => UV(c)), false, 5f));
                continue;
            }
            lines.Add((corners.ConvertAll(c => UV(c)), true, 2f));
            // Stripes: at every step of the spacing across the area, the stretches of that north-south line inside it
            float minX = float.MaxValue, maxX = float.MinValue;
            foreach (Vector3 c in corners) { minX = Mathf.Min(minX, c.x); maxX = Mathf.Max(maxX, c.x); }
            List<float> ys = new List<float>();
            for (float x = Mathf.Ceil(minX / spacing) * spacing; x <= maxX; x += spacing)
            {
                ys.Clear();
                for (int k = 0; k < corners.Count; k++)
                {
                    Vector3 a = corners[k], b = corners[(k + 1) % corners.Count];
                    if ((a.x <= x && b.x > x) || (b.x <= x && a.x > x))
                        ys.Add(a.y + (x - a.x) / (b.x - a.x) * (b.y - a.y));
                }
                ys.Sort();
                for (int k = 0; k + 1 < ys.Count; k += 2)
                {
                    stripes.Add(new[]
                    {
                        UV(new Vector3(x - half, ys[k], 0f)), UV(new Vector3(x + half, ys[k], 0f)),
                        UV(new Vector3(x + half, ys[k + 1], 0f)), UV(new Vector3(x - half, ys[k + 1], 0f))
                    });
                }
                if (stripes.Count > 20000) break;   // a guard against broken data
            }
        }
        if (stripes.Count > 0) UIQuads.Make("Out-of-bounds stripes", overlay, purple).Set(stripes);
        for (int i = 0; i < lines.Count; i++) UIRouteLine.Make("Out-of-bounds " + i, overlay, purple, lines[i].width).Set(lines[i].points, lines[i].loop);
    }

    // ---- Race replay ----

    void BuildRace()
    {
        PrepareLegs();
        // The dark edges first, so no edge lies over another runner's line
        foreach (Runner r in runners) r.edge = UIRouteLine.Make("Track edge " + r.name, overlay, new Color(0.08f, 0.08f, 0.08f, 0.55f), r.me ? MyRouteEdgeWidth : RouteEdgeWidth);
        foreach (Runner r in runners)
        {
            r.viewFrom = 0;
            r.viewTo = Mathf.Min(r.times.Count, r.track.Count) - 1;
            r.viewOffset = 0f;
            if (r.times.Count > 0) endTime = Mathf.Max(endTime, r.times[r.times.Count - 1]);
            r.line = UIRouteLine.Make("Track " + r.name, overlay, r.color, r.me ? MyRouteWidth : RouteWidth);
            Image dot = CourseUI.Panel("Runner " + r.name, overlay, r.color);
            if (CourseUI.Skin != null && CourseUI.Skin.pill != null) dot.sprite = CourseUI.Skin.pill;
            dot.raycastTarget = false;
            Outline outline = dot.gameObject.AddComponent<Outline>();
            outline.effectColor = Color.white;
            outline.effectDistance = new Vector2(2, -2);
            r.dot = dot.rectTransform;
            r.dot.anchorMin = r.dot.anchorMax = Vector2.zero;
            r.dot.sizeDelta = new Vector2(22, 22);
            TextMeshProUGUI label = CourseUI.Text("Name", r.dot, r.name, 20, r.color, FontStyles.Bold, TextAlignmentOptions.Center);
            label.enableWordWrapping = false;
            label.outlineWidth = 0.25f;
            label.outlineColor = Color.white;
            label.raycastTarget = false;
            CourseUI.Place(label.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 0f), new Vector2(0, 4), new Vector2(260, 28));
            r.dotLabel = label;
        }

        // The whole course or one leg at a time
        float top = -160f;
        if (raceLegs > 0)
        {
            RectTransform nav = CourseUI.Rect("Leg buttons", side);
            CourseUI.Place(nav, new Vector2(0, 1), new Vector2(0, 1), new Vector2(28, top), new Vector2(424, 56));
            CourseUI.Row(nav.gameObject, 10, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
            // From the whole course through the legs to the finish, and no further: no going round again (2026-11-29, the user)
            Button previous = CourseUI.Button("Previous", nav, "<", CourseUI.ButtonKind.Light, () => ShowRaceLeg(raceLeg - 1), 24);
            Button whole = CourseUI.Button("Leg", nav, "Whole course", CourseUI.ButtonKind.Light, () => ShowRaceLeg(raceLeg == 0 ? 1 : 0), 21);
            Button next = CourseUI.Button("Next", nav, ">", CourseUI.ButtonKind.Light, () => ShowRaceLeg(raceLeg + 1), 24);
            previousLegButton = previous;
            nextLegButton = next;
            CourseUI.Size(previous, 56, 70);
            CourseUI.Size(whole, 56, 264);
            CourseUI.Size(next, 56, 70);
            raceLegTitle = whole.GetComponentInChildren<TextMeshProUGUI>(true);
            HoverTip.Add(whole, "Click for one leg at a time, and again for the whole course. The arrows (and arrow keys) go leg by leg from the start to the finish.");
            ShowLegButtons(raceLeg, 0, raceLegs);
            top -= 70f;
        }

        // Who is shown: Show all / Hide all, then any runner clicked on or off (2026-11-26, the user)
        RectTransform allRow = CourseUI.Rect("Show all or none", side);
        CourseUI.Place(allRow, new Vector2(0, 1), new Vector2(0, 1), new Vector2(28, top), new Vector2(424, 48));
        CourseUI.Row(allRow.gameObject, 10, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        Button showAll = CourseUI.Button("Show all", allRow, "Show all", CourseUI.ButtonKind.Light, () => ShowAll(true), 20);
        Button hideAll = CourseUI.Button("Hide all", allRow, "Hide all", CourseUI.ButtonKind.Light, () => ShowAll(false), 20);
        CourseUI.Size(showAll, 48, -1, 1);
        CourseUI.Size(hideAll, 48, -1, 1);
        HoverTip.Add(hideAll, "Hide everyone, then click the runners you want to see");
        top -= 58f;
        TextMeshProUGUI caption = CourseUI.Text("Runners caption", side, RunnersCaption, 20, CourseUI.InkMuted, FontStyles.Bold);
        CourseUI.Place(caption.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(28, top), new Vector2(424, 30));
        legTimes = caption;
        RectTransform list = CourseUI.ScrollList("Runners", side, out ScrollRect listScroll);
        RectTransform listView = (RectTransform)listScroll.transform;
        listView.anchorMin = new Vector2(0, 0);
        listView.anchorMax = new Vector2(1, 1);
        listView.offsetMin = new Vector2(28, 110);
        listView.offsetMax = new Vector2(-28, top - 36);
        CourseUI.Column(list.gameObject, 8, new RectOffset(0, 0, 0, 0));
        FastScroll.Add(listScroll)?.OnLightCard();
        foreach (Runner r in runners)
        {
            Runner runner = r;
            Button b = CourseUI.Button("Runner " + r.name, list, WholeCourseLabel(r), CourseUI.ButtonKind.Light, null, 22);
            CourseUI.Size(b, 52);
            r.listLabel = b.GetComponentInChildren<TextMeshProUGUI>(true);
            if (r.listLabel != null) r.listLabel.richText = true;
            Image swatch = CourseUI.Panel("Colour", b.transform, r.color);
            if (CourseUI.Skin != null && CourseUI.Skin.pill != null) swatch.sprite = CourseUI.Skin.pill;
            CourseUI.Place(swatch.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(22, 22));
            r.swatch = swatch;
            Image look = b.GetComponent<Image>();
            r.listLook = look;
            r.followMark = b.gameObject.AddComponent<Outline>();
            r.followMark.effectColor = CourseUI.Hex("E8742A");
            r.followMark.effectDistance = new Vector2(3, -3);
            r.followMark.enabled = false;
            runnerButtons.Add((runner, look));
            // The runner: follow them (the replay plays, the map keeps them in the middle); again: stop
            b.onClick.AddListener(() => SetFollow(followed == runner ? null : runner));
            // The box at the right: show or hide
            Image box = CourseUI.Panel("Show box", b.transform, Color.white);
            box.raycastTarget = true;
            CourseUI.Place(box.rectTransform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-14, 0), new Vector2(30, 30));
            Outline boxEdge = box.gameObject.AddComponent<Outline>();
            boxEdge.effectColor = CourseUI.Ink;
            boxEdge.effectDistance = new Vector2(2, -2);
            Image mark = CourseUI.Panel("Tick", box.transform, r.color);
            mark.raycastTarget = false;
            CourseUI.Stretch(mark.rectTransform, 6, 6, 6, 6);
            r.checkBox = box;
            r.checkMark = mark;
            Button boxButton = box.gameObject.AddComponent<Button>();
            boxButton.targetGraphic = box;
            boxButton.onClick.AddListener(() =>
            {
                runner.shown = !runner.shown;
                if (!runner.shown && followed == runner) SetFollow(null);
                ShowRunnerButton(runner);
                highlightDirty = true;
                Apply();
            });
            HoverTip.Add(boxButton, "Show or hide this runner");
            OnHover(b, on =>
            {
                if (on) listHover = runner;
                else if (listHover == runner) listHover = null;
            });
            HoverTip.Add(b, "Click to pick this runner: their line stays highlighted on every leg, and the replay follows them. Click again to let go. The box at the right shows or hides them.");
            ShowRunnerButton(runner);
        }

        // The time bar under the map
        Image bar = CourseUI.Panel("Time bar", viewport.parent, CourseUI.Card, false);
        bar.rectTransform.anchorMin = new Vector2(0, 0);
        bar.rectTransform.anchorMax = new Vector2(1, 0);
        bar.rectTransform.pivot = new Vector2(0, 0);
        bar.rectTransform.offsetMin = new Vector2(0, 0);
        bar.rectTransform.offsetMax = new Vector2(-480, 110);
        HorizontalLayoutGroup row = CourseUI.Row(bar.gameObject, 14, new RectOffset(24, 24, 24, 24));
        row.childAlignment = TextAnchor.MiddleLeft;
        playButton = CourseUI.Button("Play", bar.transform, "Pause", CourseUI.ButtonKind.Secondary, TogglePlay, 22);
        CourseUI.Size(playButton, 60, 130);
        speedButton = CourseUI.Button("Speed", bar.transform, "Speed x" + speed, CourseUI.ButtonKind.Light, NextSpeed, 22);
        CourseUI.Size(speedButton, 60, 160);
        slider = CourseUI.SliderControl("Time", bar.transform, 0f, Mathf.Max(1f, PlayEnd), 0f, false, v =>
        {
            if (settingSlider) return;
            if (routesOnly)
            {
                // Dragging the time bar goes back to the replay, from where it was dragged to
                routesOnly = false;
                CourseUI.SetButtonText(routesButton, "Route choices");
                if (titleText != null) titleText.text = "Replay";
                if (followButton != null) followButton.gameObject.SetActive(true);
            }
            time = v;
            Apply();
        });
        CourseUI.Size(slider, 60, -1, 1);
        clockText = CourseUI.Text("Clock", bar.transform, "", 28, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Size(clockText, 60, 150);
        RectTransform tailButton = ReplayTail.Control(bar.transform, 60, 190, 20, Apply);
        HoverTip.Add(tailButton, "Drag: how long a tail each runner draws behind them in the replay, from none through 15 s up to 10 min to the whole route. Route choices always show the whole leg.");
        routesButton = CourseUI.Button("Routes", bar.transform, "", CourseUI.ButtonKind.Primary, () => SetRoutesOnly(!routesOnly), 22);
        CourseUI.Size(routesButton, 60, 210);
        HoverTip.Add(routesButton, "Route choices: everyone's whole route on one leg at a time, the leg running up the screen. The arrows go to the next leg.");
        SetRoutesOnly(routesOnly);
    }

    // Shown: a tint of the runner's colour, full colour dot and dark text. Hidden: almost see-through, a grey dot and
    // the name struck through (2026-12-03, the user: too little difference before). Hovered: a stronger tint.
    void ShowRunnerButton(Runner runner)
    {
        bool hover = runner == highlighted;
        if (runner.listLook != null)
            runner.listLook.color = !runner.shown ? new Color(1f, 1f, 1f, hover ? 0.35f : 0.12f)
                : Color.Lerp(CourseUI.Soft, runner.color, hover ? 0.45f : 0.2f);
        if (runner.swatch != null) runner.swatch.color = runner.shown ? runner.color : new Color(0.6f, 0.6f, 0.6f, 0.45f);
        if (runner.checkMark != null) runner.checkMark.enabled = runner.shown;
        if (runner.followMark != null) runner.followMark.enabled = runner == followed;
        if (runner.listLabel != null)
        {
            runner.listLabel.color = runner.shown ? CourseUI.Ink : new Color(CourseUI.Ink.r, CourseUI.Ink.g, CourseUI.Ink.b, 0.4f);
            runner.listLabel.fontStyle = runner.shown ? FontStyles.Normal : FontStyles.Strikethrough;
        }
    }

    static string WholeCourseLabel(Runner r)
    {
        string time = r.times.Count > 0 ? "   " + CompetitionFlow.FormatTime(Mathf.RoundToInt(r.times[r.times.Count - 1])) : "";
        if (r.dnf) return "<color=#B5452B>DNF</color> " + r.name + time;
        return (r.place > 0 ? r.place + ". " : "") + r.name + time;
    }

    void ShowAll(bool shown)
    {
        if (!shown && followed != null) SetFollow(null);
        foreach (var (runner, look) in runnerButtons)
        {
            runner.shown = shown;
            ShowRunnerButton(runner);
        }
        highlightDirty = true;
        Apply();
    }

    // Route choices: one leg at a time (the first when the whole course is shown), every route drawn whole; the
    // Replay button goes back to the replay, from 0 s and playing (2026-12-03, the user)
    void SetRoutesOnly(bool on)
    {
        routesOnly = on;
        if (routesButton != null) CourseUI.SetButtonText(routesButton, on ? "Replay" : "Route choices");
        if (titleText != null) titleText.text = on ? "Route choices" : "Replay";
        // The picked runner stays picked: highlighted in Route choices, followed in the replay
        bool wasFollowing = follow;
        follow = !on && followed != null;
        if (follow && background != null) { gliding = false; zoom = Mathf.Max(zoom, FollowZoom); }
        if (on && raceLeg == 0 && raceLegs > 0)
        {
            ShowRaceLeg(1);
            return;
        }
        time = on ? endTime : 0f;
        playing = !on;
        if (playButton != null) CourseUI.SetButtonText(playButton, playing ? "Pause" : "Play");
        if (wasFollowing && !follow) Fit();
        Apply();
    }

    // Picks the runner (null: nobody): highlighted on the map, in Route choices too and on every leg, and followed by
    // the map while the replay plays. Route choices stays Route choices (2026-12-04, the user). A hidden runner is shown.
    void SetFollow(Runner who)
    {
        Runner before = followed;
        bool wasFollowing = follow;
        followed = who;
        follow = who != null && !routesOnly;
        highlightDirty = true;
        if (who != null && !who.shown)
        {
            who.shown = true;
            highlightDirty = true;
        }
        if (before != null) ShowRunnerButton(before);
        if (who != null) ShowRunnerButton(who);
        if (background == null) return;
        if (follow)
        {
            gliding = false;
            zoom = Mathf.Max(zoom, FollowZoom);
        }
        else if (wasFollowing) Fit();
        Apply();
        FollowCenter();
    }

    // The map is put so the followed runner is in the middle
    void FollowCenter()
    {
        if (!follow || followed == null || background == null) return;
        if (followed.dot == null || !followed.dot.gameObject.activeSelf) return;
        Place(followed.dot.anchorMin);
    }

    const string RunnersCaption = "Click a runner to pick them; box: show or hide";
    const string LegCaption = "Time on the leg; click to pick, box: show or hide";

    void TogglePlay()
    {
        if (routesOnly)
        {
            SetRoutesOnly(false);
            return;
        }
        if (!playing && time >= PlayEnd) time = 0f;
        playing = !playing;
        CourseUI.SetButtonText(playButton, playing ? "Pause" : "Play");
    }

    void NextSpeed()
    {
        speed = speed >= 16f ? 1f : speed * 2f;
        CourseUI.SetButtonText(speedButton, "Speed x" + speed);
    }

    void Apply()
    {
        if (routeChoice || background == null) return;
        time = Mathf.Min(time, PlayEnd);   // (a shorter tail was picked)
        foreach (Runner r in runners)
        {
            float clock = time + r.viewOffset;
            int last = r.viewFrom - 1;     // the last point reached
            while (last + 1 <= r.viewTo && r.times[last + 1] <= clock) last++;
            int count = last - r.viewFrom + 1;
            int first = count > 0 ? ReplayTail.FirstIndex(r.times, r.viewFrom, last, clock, routesOnly) : r.viewFrom;
            List<Vector2> shown = new List<Vector2>(Mathf.Max(0, count) + 1);
            for (int i = first; i < r.viewFrom + count; i++) shown.Add(UV(r.track[i]));
            bool any = r.viewTo >= r.viewFrom;
            Vector2 at = shown.Count > 0 ? shown[shown.Count - 1] : (any ? UV(r.track[r.viewFrom]) : Vector2.zero);
            if (count > 0 && last < r.viewTo)
            {
                float span = r.times[last + 1] - r.times[last];
                float f = span > 0f ? (clock - r.times[last]) / span : 0f;
                at = Vector2.Lerp(at, UV(r.track[last + 1]), Mathf.Clamp01(f));
                shown.Add(at);
            }
            r.line.gameObject.SetActive(r.shown);
            r.line.Set(shown, false);
            r.drawn = shown;
            if (r.edge != null)
            {
                r.edge.gameObject.SetActive(r.shown);
                r.edge.Set(shown, false);
            }
            r.dot.gameObject.SetActive(r.shown && any && !(routesOnly && time >= endTime));
            r.dot.anchorMin = r.dot.anchorMax = at;
            r.dot.anchoredPosition = Vector2.zero;
            // Upright on the screen however the map is turned
            r.dot.localRotation = Quaternion.Euler(0f, 0f, -angle);
            if (r.dotLabel != null)
            {
                float leg = raceLeg > 0 && r.legSeconds != null ? r.legSeconds[raceLeg] : 0f;
                r.dotLabel.text = r.name + (raceLeg > 0 && any && last >= r.viewTo && leg > 0 ? "  " + CompetitionFlow.FormatTime(Mathf.RoundToInt(leg)) : "");
            }
        }
        if (clockText != null) clockText.text = CompetitionFlow.FormatTime(Mathf.RoundToInt(time));
        if (slider != null)
        {
            settingSlider = true;
            slider.maxValue = Mathf.Max(1f, PlayEnd);
            slider.value = time;
            settingSlider = false;
        }
    }

    // ---- Race legs ----

    // Where each runner reached each control: from the times the game saved with the replay, or (older replays) where
    // the track came closest to the control
    void PrepareLegs()
    {
        List<CoursePoint> controls = course.AllPoints();
        raceLegs = controls.Count - 1;
        if (raceLegs < 1) { raceLegs = 0; return; }
        foreach (Runner r in runners)
        {
            int n = Mathf.Min(r.times.Count, r.track.Count);
            r.ends = new int[raceLegs + 1];
            r.legSeconds = new float[raceLegs + 1];
            int from = 0;
            // Someone who did not finish: the punches say how far they came. The leg they gave up on is shown to the
            // end of their track but has no time, and the legs after it are empty
            bool byTimes = r.controlTimes.Count >= raceLegs || (r.dnf && r.controlTimes.Count > 0);
            for (int k = 1; k <= raceLegs; k++)
            {
                int end;
                if (byTimes && k > r.controlTimes.Count)
                {
                    r.ends[k] = from = Mathf.Max(from, n - 1);
                    continue;
                }
                if (byTimes)
                {
                    float at = r.controlTimes[k - 1];
                    end = from;
                    while (end + 1 < n && r.times[end + 1] <= at + 0.05f) end++;
                }
                else end = Nearest(r, controls[k], from, n);
                r.ends[k] = end;
                if (end > from && end < n) r.legSeconds[k] = r.times[end] - r.times[from];
                from = end;
            }
        }
    }

    // The first time the track comes within 0.35 of the control (as RouteCompareView does), or else its closest point
    int Nearest(Runner r, CoursePoint control, int from, int n)
    {
        Vector3 target = map.ToWorld(control);
        int hit = -1, closest = from;
        float best = float.MaxValue;
        for (int i = from; i < n; i++)
        {
            float d = Vector2.Distance(map.ToWorld(r.track[i]), target);
            if (d < best) { best = d; closest = i; }
            if (d <= 0.35f) { hit = i; break; }
        }
        if (hit < 0) return closest;
        best = Vector2.Distance(map.ToWorld(r.track[hit]), target);
        for (int i = hit + 1; i < n; i++)
        {
            float d = Vector2.Distance(map.ToWorld(r.track[i]), target);
            if (d > 0.35f) break;
            if (d < best) { best = d; hit = i; }
        }
        return hit;
    }

    void ShowRaceLeg(int leg)
    {
        if (raceLegs <= 0) return;
        raceLeg = Mathf.Clamp(leg, 0, raceLegs);
        ShowLegButtons(raceLeg, 0, raceLegs);
        endTime = 0f;
        foreach (Runner r in runners)
        {
            int n = Mathf.Min(r.times.Count, r.track.Count);
            if (raceLeg == 0)
            {
                r.viewFrom = 0;
                r.viewTo = n - 1;
                r.viewOffset = 0f;
            }
            else
            {
                r.viewFrom = r.ends[raceLeg - 1];
                r.viewTo = r.ends[raceLeg] > r.viewFrom ? r.ends[raceLeg] : r.viewFrom - 1;
                r.viewOffset = r.viewFrom < n ? r.times[r.viewFrom] : 0f;
            }
            if (r.viewTo >= r.viewFrom && r.viewTo < n) endTime = Mathf.Max(endTime, r.times[r.viewTo] - r.viewOffset);
        }
        List<CoursePoint> controls = course.AllPoints();
        if (raceLegTitle != null)
            raceLegTitle.text = raceLeg == 0 ? "Whole course" : "Leg " + raceLeg + ": " + (raceLeg == 1 ? "Start" : (raceLeg - 1).ToString()) + " - " + (raceLeg == raceLegs ? "Finish" : raceLeg.ToString());

        // The runners' list: total time, or the time on the leg with the place and the gap to the fastest
        List<Runner> order = runners.FindAll(r => raceLeg == 0 || (r.legSeconds != null && r.legSeconds[raceLeg] > 0));
        if (raceLeg > 0) order.Sort((a, b) => a.legSeconds[raceLeg].CompareTo(b.legSeconds[raceLeg]));
        float best = raceLeg > 0 && order.Count > 0 ? order[0].legSeconds[raceLeg] : 0f;
        foreach (Runner r in runners)
        {
            if (r.listLabel == null) continue;
            if (raceLeg == 0)
            {
                r.listLabel.text = WholeCourseLabel(r);
                continue;
            }
            int index = order.IndexOf(r);
            float seconds = r.legSeconds[raceLeg];
            r.listLabel.text = index < 0 ? r.name + "   <color=#5B7563>no time</color>"
                : (index + 1) + ". " + r.name + "   <b>" + CompetitionFlow.FormatTime(Mathf.RoundToInt(seconds)) + "</b>"
                  + (index > 0 ? "  <color=#5B7563>+" + RelayStats.Gap(Mathf.RoundToInt(seconds - best)) + "</color>" : "");
        }
        // The list in that order too: the fastest on the leg at the top (2026-12-03, the user: not the overall winner);
        // the whole course by place, those who did not finish last
        List<Runner> listed = new List<Runner>(runners);
        if (raceLeg > 0)
            listed.Sort((a, b) =>
            {
                int ia = order.IndexOf(a), ib = order.IndexOf(b);
                if (ia < 0) ia = int.MaxValue;
                if (ib < 0) ib = int.MaxValue;
                return ia != ib ? ia.CompareTo(ib) : runners.IndexOf(a).CompareTo(runners.IndexOf(b));
            });
        for (int i = 0; i < listed.Count; i++)
            if (listed[i].listLook != null) listed[i].listLook.transform.SetSiblingIndex(i);
        if (legTimes != null) legTimes.text = raceLeg == 0 ? RunnersCaption : LegCaption;
        // A shorter leg clamps the slider's value, which calls its listener: without settingSlider that switched Route
        // choices back to the replay on every new leg (2026-12-03, the user)
        if (slider != null)
        {
            settingSlider = true;
            slider.maxValue = Mathf.Max(1f, PlayEnd);
            settingSlider = false;
        }
        time = routesOnly ? endTime : 0f;
        playing = !routesOnly;
        if (playButton != null) CourseUI.SetButtonText(playButton, playing ? "Pause" : "Play");
        Fit();
        Apply();
    }

    // ---- Route choices ----

    // One route of the shown leg: its lines on the map and its row in the list, for the hover
    class LegRoute
    {
        public UIRouteLine edge, line;
        public List<Vector2> uv;
        public Color colour;
        public float lineWidth, edgeWidth;
        public Image row;
    }
    readonly List<LegRoute> legRoutes = new List<LegRoute>();

    void BuildChoices()
    {
        SortedSet<int> numbers = new SortedSet<int>();
        foreach (Runner r in runners) foreach (ChoiceLeg l in r.legs) numbers.Add(l.leg);
        legNumbers = new List<int>(numbers);

        RectTransform nav = CourseUI.Rect("Leg buttons", side);
        CourseUI.Place(nav, new Vector2(0, 1), new Vector2(0, 1), new Vector2(28, -160), new Vector2(424, 60));
        CourseUI.Row(nav.gameObject, 10, new RectOffset(0, 0, 0, 0)).childForceExpandWidth = true;
        Button previous = CourseUI.Button("Previous", nav, "<  Leg", CourseUI.ButtonKind.Light, () => ShowLeg(legIndex - 1), 22);
        legTitle = CourseUI.Text("Leg", nav, "", 26, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        Button next = CourseUI.Button("Next", nav, "Leg  >", CourseUI.ButtonKind.Light, () => ShowLeg(legIndex + 1), 22);
        previousLegButton = previous;
        nextLegButton = next;
        CourseUI.Size(previous, 60, 130);
        CourseUI.Size(legTitle, 60, 140);
        CourseUI.Size(next, 60, 130);

        legList = CourseUI.Rect("Picks", side);
        CourseUI.Place(legList, new Vector2(0, 1), new Vector2(0, 1), new Vector2(28, -236), new Vector2(424, 640));
        CourseUI.Column(legList.gameObject, 6, new RectOffset(0, 0, 0, 0));

        if (legNumbers.Count == 0)
        {
            legTitle.text = "No legs";
            return;
        }
        ShowLeg(0);
    }

    void ShowLeg(int index)
    {
        if (legNumbers.Count == 0) return;
        // From the first leg to the last and no further: no going round again (2026-11-29, the user)
        legIndex = Mathf.Clamp(index, 0, legNumbers.Count - 1);
        ShowLegButtons(legIndex, 0, legNumbers.Count - 1);
        int number = legNumbers[legIndex];
        legTitle.text = "Leg " + number;
        foreach (UIRouteLine line in legLines) if (line != null) Destroy(line.gameObject);
        legLines.Clear();
        legRoutes.Clear();
        routeListHover = routeMapHover = -1;
        highlightDirty = true;
        foreach (Transform child in legList) Destroy(child.gameObject);

        // The routes of this leg, from whoever has it (they are the same for everyone)
        ChoiceLeg shownLeg = null;
        foreach (Runner r in runners)
        {
            shownLeg = r.legs.Find(l => l.leg == number);
            if (shownLeg != null) break;
        }
        if (shownLeg == null || shownLeg.routes.Count == 0) return;
        List<CoursePoint> controls = course.AllPoints();
        for (int i = 0; i < shownLeg.routes.Count; i++)
        {
            ChoiceRoute route = shownLeg.routes[i];
            bool fastest = i == shownLeg.fastest;
            List<Vector2> uv = new List<Vector2>();
            if (number - 1 >= 0 && number - 1 < controls.Count) uv.Add(UV(controls[number - 1]));
            foreach (CoursePoint p in route.points) uv.Add(UV(p));
            if (number < controls.Count) uv.Add(UV(controls[number]));
            Color colour = RouteChoiceGame.Colours[Mathf.Clamp(route.colour, 0, RouteChoiceGame.Colours.Length - 1)];
            // As thick as in the route choice game, the fastest thickest (2026-11-29, the user: a bit too thin)
            UIRouteLine edge = UIRouteLine.Make("Edge " + i, overlay, new Color(0.08f, 0.08f, 0.08f, 0.6f), fastest ? 14f : 10.5f);
            edge.Set(uv, false);
            UIRouteLine line = UIRouteLine.Make("Route " + i, overlay, colour, fastest ? 9f : 6.5f);
            line.Set(uv, false);
            if (fastest) { edge.transform.SetAsLastSibling(); line.transform.SetAsLastSibling(); }
            legLines.Add(edge);
            legLines.Add(line);
            legRoutes.Add(new LegRoute { edge = edge, line = line, uv = uv, colour = colour, lineWidth = fastest ? 9f : 6.5f, edgeWidth = fastest ? 14f : 10.5f });
        }

        // The routes, fastest first, with how much slower each is and who picked it
        List<int> order = new List<int>();
        for (int i = 0; i < shownLeg.routes.Count; i++) order.Add(i);
        // (the times are kept in whole seconds: of two the same, the fastest one is still first)
        order.Sort((a, b) => a == b ? 0 : a == shownLeg.fastest ? -1 : b == shownLeg.fastest ? 1 : shownLeg.routes[a].seconds.CompareTo(shownLeg.routes[b].seconds));
        float best = shownLeg.routes[order[0]].seconds;
        foreach (int i in order)
        {
            ChoiceRoute route = shownLeg.routes[i];
            string colourName = RouteChoiceGame.ColourNames[Mathf.Clamp(route.colour, 0, RouteChoiceGame.ColourNames.Length - 1)];
            string head = "<b>" + colourName + "</b>  " + (i == shownLeg.fastest ? "fastest" : "+" + RelayStats.Gap(RouteChoiceGame.SlowerBy(route.seconds, best)));
            List<string> who = new List<string>();
            foreach (Runner r in runners)
            {
                ChoiceLeg theirs = r.legs.Find(l => l.leg == number);
                if (theirs != null && theirs.pick == i) who.Add(r.name + (theirs.points > 0 ? " (+" + theirs.points + ")" : ""));
            }
            Image row = AddPickRow(RouteChoiceGame.Colours[Mathf.Clamp(route.colour, 0, RouteChoiceGame.Colours.Length - 1)], head,
                who.Count > 0 ? string.Join(", ", who) : "nobody");
            int routeIndex = i;
            legRoutes[i].row = row;
            row.raycastTarget = true;
            OnHover(row, on =>
            {
                if (on) routeListHover = routeIndex;
                else if (routeListHover == routeIndex) routeListHover = -1;
            });
        }
        List<string> late = new List<string>();
        foreach (Runner r in runners)
        {
            ChoiceLeg theirs = r.legs.Find(l => l.leg == number);
            if (theirs != null && theirs.pick < 0) late.Add(r.name);
        }
        if (late.Count > 0) AddPickRow(CourseUI.InkMuted, "<b>Time ran out</b>", string.Join(", ", late));
        // The leg up the screen, the whole of it in view (2026-12-03, the user: no more dragging the map to find it)
        Fit();
    }

    Image AddPickRow(Color colour, string head, string who)
    {
        Image row = CourseUI.Panel("Pick", legList, CourseUI.Soft);
        CourseUI.Size(row, 96);
        Image swatch = CourseUI.Panel("Colour", row.transform, colour);
        CourseUI.Place(swatch.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(12, 0), new Vector2(12, 72));
        TextMeshProUGUI text = CourseUI.Text("Text", row.transform, head + "\n<size=83%>" + who + "</size>", 23, CourseUI.Ink);
        text.richText = true;
        // Many runners on one route (no limit since 2026-11-26): the names shrink to fit
        text.enableAutoSizing = true;
        text.fontSizeMin = 11;
        text.fontSizeMax = 23;
        text.raycastTarget = false;
        CourseUI.Stretch(text.rectTransform, 36, 12, 8, 8);
        return row;
    }

    // The < and > buttons only where there is somewhere to go
    void ShowLegButtons(int at, int first, int last)
    {
        if (previousLegButton != null) previousLegButton.interactable = at > first;
        if (nextLegButton != null) nextLegButton.interactable = at < last;
    }

    // ---- Every frame ----

    void Update()
    {
        if (!ringsCut) DrawMarks();     // the rings get their gaps when the map's objects have been read
        HandleInput();
        Glide();
        FindMapHover();
        ShowHighlight();
        if (routeChoice)
        {
            if (KeyBinds.Down(KeyBinds.Act.NextLeg)) ShowLeg(legIndex + 1);
            if (KeyBinds.Down(KeyBinds.Act.PreviousLeg)) ShowLeg(legIndex - 1);
        }
        else if (raceLegs > 0 && KeyBinds.Down(KeyBinds.Act.NextLeg)) ShowRaceLeg(raceLeg + 1);
        else if (raceLegs > 0 && KeyBinds.Down(KeyBinds.Act.PreviousLeg)) ShowRaceLeg(raceLeg - 1);
        if (!routeChoice && playing && background != null)
        {
            time += Time.unscaledDeltaTime * PackRunning.GameSecondsPerSecond * speed;
            if (time >= PlayEnd)
            {
                time = PlayEnd;
                playing = false;
                CourseUI.SetButtonText(playButton, "Play");
            }
            Apply();
        }
        if (!gliding) FollowCenter();
        if (Input.GetKeyDown(KeyCode.Escape)) Close();
    }

    public void Close()
    {
        Destroy(gameObject);
        onClose?.Invoke();
    }
}
