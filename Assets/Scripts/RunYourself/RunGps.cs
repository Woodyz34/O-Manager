using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Live GPS while watching a run-yourself race (2026-12-16, Anders: "live gps när man spectatear hade varit väldigt
// kul"): after your own finish, or when you only watch, the screen can show
//   - 3D:    what the runner you follow sees (as before),
//   - Split: the GPS map in the left half and the 3D view squeezed into the right half (the view is moved, not
//            covered),
//   - GPS:   the whole screen is the map, with every runner's dot and the last minute of their track.
// The three buttons at the top right (or G) switch between them. On the map the scroll wheel zooms and a drag moves
// it; clicking a runner's dot follows that runner (their eyes in the 3D view, the map kept on them) until the map is
// dragged. The map is the competition scene's own 2D map with the course, filmed by a camera of its own.
public partial class RunSession
{
    enum GpsView { ThreeD, Split, Gps }

    const int GpsLayer = 28;            // the tracks: only the GPS camera sees them (not the map in the hand)
    const float GpsTail = 60f;          // seconds of track behind each dot

    GpsView gpsView = GpsView.ThreeD;
    Camera gpsCam;
    Canvas gpsCanvas;
    RectTransform gpsDots;
    readonly Dictionary<NetworkPlayer, (RectTransform dot, TextMeshProUGUI name, LineRenderer tail)> gpsMarks =
        new Dictionary<NetworkPlayer, (RectTransform, TextMeshProUGUI, LineRenderer)>();
    Button[] gpsButtons;
    Vector2 gpsAt;
    float gpsSize = -1f, gpsUnits = 1f;
    bool gpsFollow = true, gpsDragging;
    Vector3 gpsDragFrom;
    Material gpsLineMaterial;
    Button gpsFollowButton;

    // The three buttons, on the watch list's canvas (built when the list opens)
    void GpsButtons()
    {
        if (watchCanvas == null || gpsButtons != null) return;
        var bar = new GameObject("GPS views", typeof(RectTransform), typeof(HorizontalLayoutGroup)).GetComponent<RectTransform>();
        bar.SetParent(watchCanvas.transform, false);
        CourseUI.Place(bar, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(420f, 56f));
        HorizontalLayoutGroup row = bar.GetComponent<HorizontalLayoutGroup>();
        row.spacing = 8f;
        row.childForceExpandWidth = true;
        row.childForceExpandHeight = true;
        string[] labels = { "3D", "Split", "GPS" };
        string[] tips =
        {
            "See what the runner you follow sees (G switches)",
            "The live GPS map on the left half, the runner's view on the right half",
            "Live GPS: everyone's dot and track on the map. Scroll to zoom, drag to move, click a dot to follow"
        };
        gpsButtons = new Button[3];
        for (int i = 0; i < 3; i++)
        {
            GpsView v = (GpsView)i;
            gpsButtons[i] = CourseUI.Button(labels[i], bar, labels[i], CourseUI.ButtonKind.Light, () => SetGpsView(v), 22);
            HoverTip.Add(gpsButtons[i], tips[i]);
        }
        PaintGpsButtons();
    }

    void PaintGpsButtons()
    {
        if (gpsButtons == null) return;
        for (int i = 0; i < gpsButtons.Length; i++)
        {
            if (gpsButtons[i] == null) continue;
            Image img = gpsButtons[i].targetGraphic as Image;
            bool on = (int)gpsView == i;
            if (img != null) img.color = on ? CourseUI.Forest : CourseUI.Soft;
            TextMeshProUGUI t = gpsButtons[i].GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null) t.color = on ? Color.white : CourseUI.Ink;
        }
    }

    void SetGpsView(GpsView v)
    {
        gpsView = v;
        if (v != GpsView.ThreeD) MakeGps();
        PlaceViews();
        PaintGpsButtons();
    }

    // The cameras' parts of the screen for the view chosen
    void PlaceViews()
    {
        // (the GPS map on the left, the 3D view on the right: 2026-12-18, Anders)
        Rect threeD = gpsView == GpsView.Split ? new Rect(0.5f, 0f, 0.5f, 1f) : new Rect(0f, 0f, 1f, 1f);
        bool show3D = gpsView != GpsView.Gps;
        if (player != null && player.cam != null)
        {
            player.cam.rect = threeD;
            player.cam.enabled = show3D;
        }
        if (handMap != null) handMap.SetViewport(threeD, show3D);
        if (gpsCam != null)
        {
            gpsCam.enabled = gpsView != GpsView.ThreeD;
            gpsCam.rect = gpsView == GpsView.Split ? new Rect(0f, 0f, 0.5f, 1f) : new Rect(0f, 0f, 1f, 1f);
        }
        if (gpsCanvas != null) gpsCanvas.enabled = gpsView != GpsView.ThreeD;
    }

    void MakeGps()
    {
        if (gpsCam != null || mapDef == null || points == null || points.Count == 0) return;
        Vector3 wa = mapDef.ToWorld(points[0]), wb = mapDef.ToWorld(new CoursePoint(points[0].e + 100.0, points[0].n));
        gpsUnits = Mathf.Max(1e-5f, Mathf.Abs(wb.x - wa.x) / 100f);

        gpsCam = new GameObject("GPS camera").AddComponent<Camera>();
        gpsCam.transform.SetParent(transform, false);
        gpsCam.orthographic = true;
        gpsCam.cullingMask = (mainMask & ~(1 << RunMap.HandLayer) & ~(1 << 29) & ~(1 << 5)) | (1 << GpsLayer);
        gpsCam.clearFlags = CameraClearFlags.SolidColor;
        gpsCam.backgroundColor = Color.white;
        gpsCam.nearClipPlane = 0.01f;
        gpsCam.farClipPlane = 100f;
        gpsCam.allowHDR = false;
        gpsCam.depth = (player != null && player.cam != null ? player.cam.depth : 0f) + 5f;
        // The 3D eyes never see the tracks
        if (player != null && player.cam != null) player.cam.cullingMask &= ~(1 << GpsLayer);

        // Where the map starts: on the runner followed, or the whole course
        Bounds b = new Bounds(wa, Vector3.zero);
        foreach (CoursePoint p in points) b.Encapsulate(mapDef.ToWorld(p));
        gpsAt = b.center;
        gpsSize = Mathf.Max(b.extents.y, b.extents.x * 0.6f) * 1.15f + 60f * gpsUnits;

        gpsCanvas = new GameObject("GPS dots", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
        gpsCanvas.transform.SetParent(transform, false);
        gpsCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        gpsCanvas.sortingOrder = 55;   // under the watch list (60)
        own.Add(gpsCanvas);
        ScreenSettings.Fit(gpsCanvas.GetComponent<CanvasScaler>());
        gpsDots = new GameObject("Dots", typeof(RectTransform)).GetComponent<RectTransform>();
        gpsDots.SetParent(gpsCanvas.transform, false);
        gpsDots.anchorMin = Vector2.zero;
        gpsDots.anchorMax = Vector2.one;
        gpsDots.offsetMin = gpsDots.offsetMax = Vector2.zero;
        gpsLineMaterial = new Material(Shader.Find("Sprites/Default"));

        // Follow runner, at the top left of the map (2026-12-18, Anders): on, the map keeps the runner you follow in
        // the middle; a drag of the map turns it off, a click turns it on again
        gpsFollowButton = CourseUI.Button("Follow runner", gpsCanvas.transform, "", CourseUI.ButtonKind.Light, () =>
        {
            gpsFollow = !gpsFollow;
            PaintGpsFollow();
        }, 20);
        CourseUI.Place((RectTransform)gpsFollowButton.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(250f, 56f));
        HoverTip.Add(gpsFollowButton, "The map follows the runner you watch. Dragging the map turns it off; click to follow again");
        PaintGpsFollow();
    }

    void PaintGpsFollow()
    {
        if (gpsFollowButton == null) return;
        CourseUI.SetButtonText(gpsFollowButton, gpsFollow ? "Follow runner: ON" : "Follow runner: OFF");
        CourseUI.SetButtonColor(gpsFollowButton, gpsFollow ? CourseUI.ButtonKind.Primary : CourseUI.ButtonKind.Light);
    }

    void CloseGps()
    {
        gpsView = GpsView.ThreeD;
        PlaceViews();
        foreach (var m in gpsMarks.Values)
            if (m.tail != null) Destroy(m.tail.gameObject);
        gpsMarks.Clear();
        if (gpsCanvas != null) { own.Remove(gpsCanvas); Destroy(gpsCanvas.gameObject); }
        if (gpsCam != null) Destroy(gpsCam.gameObject);
        if (gpsLineMaterial != null) Destroy(gpsLineMaterial);
        gpsCanvas = null;
        gpsCam = null;
        gpsButtons = null;
        gpsLineMaterial = null;
        gpsFollowButton = null;
    }

    // Every frame while the watch list is open
    void GpsTick(float dt)
    {
        GpsButtons();
        if (KeyBinds.Down(KeyBinds.Act.GpsView) && !menuOpen) SetGpsView((GpsView)(((int)gpsView + 1) % 3));
        if (gpsCam == null || gpsView == GpsView.ThreeD) return;

        // The mouse on the map: zoom and drag
        Vector3 mouse = Input.mousePosition;
        Rect px = gpsCam.pixelRect;
        bool over = px.Contains(mouse) && !(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject() && !OverDot());
        float scroll = Input.mouseScrollDelta.y;
        if (over && Mathf.Abs(scroll) > 0.01f)
        {
            // Zoom round the point under the mouse
            Vector3 before = gpsCam.ScreenToWorldPoint(mouse);
            gpsSize = Mathf.Clamp(gpsSize * Mathf.Pow(0.85f, scroll), 30f * gpsUnits, 6000f * gpsUnits);
            gpsCam.orthographicSize = gpsSize;
            Vector3 after = gpsCam.ScreenToWorldPoint(mouse);
            gpsAt += (Vector2)(before - after);
        }
        if (over && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) && !OverDot())
        {
            gpsDragging = true;
            gpsDragFrom = mouse;
        }
        if (gpsDragging)
        {
            if (!(Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2))) gpsDragging = false;
            else
            {
                Vector3 d = mouse - gpsDragFrom;
                if (d.sqrMagnitude > 9f && gpsFollow) { gpsFollow = false; PaintGpsFollow(); }   // moved by hand: the map stays where it is put
                float perPixel = 2f * gpsCam.orthographicSize / Mathf.Max(1f, px.height);
                gpsAt -= new Vector2(d.x, d.y) * perPixel;
                gpsDragFrom = mouse;
            }
        }

        // On the runner followed
        if (gpsFollow)
        {
            NetworkPlayer f = Watching ? watching : NetworkPlayer.Local;
            Vector2 at = f != null && remotes.TryGetValue(f, out Remote r) ? r.shown : player != null ? new Vector2((float)player.e, (float)player.n) : Vector2.zero;
            if (at != Vector2.zero)
            {
                Vector3 w = mapDef.ToWorld(new CoursePoint(at.x, at.y));
                gpsAt = Vector2.Lerp(gpsAt, w, 1f - Mathf.Exp(-dt * 4f));
            }
        }
        gpsCam.orthographicSize = gpsSize;
        gpsCam.transform.SetPositionAndRotation(new Vector3(gpsAt.x, gpsAt.y, -10f), Quaternion.identity);
        GpsMarks();
    }

    bool OverDot()
    {
        if (EventSystem.current == null) return false;
        var hits = new List<RaycastResult>();
        var data = new PointerEventData(EventSystem.current) { position = Input.mousePosition };
        EventSystem.current.RaycastAll(data, hits);
        foreach (RaycastResult h in hits)
            if (h.gameObject != null && h.gameObject.transform.IsChildOf(gpsDots)) return true;
        return false;
    }

    // Every runner's dot, name and the last minute of their track
    void GpsMarks()
    {
        var seen = new HashSet<NetworkPlayer>();
        NetworkPlayer local = NetworkPlayer.Local;
        foreach (NetworkPlayer p in Runners())
        {
            Vector2 at;
            Color colour;
            RelayTrack t;
            if (p == local)
            {
                if (watchOnly || relay != null || player == null) continue;   // only watching: not in the race
                at = new Vector2((float)player.e, (float)player.n);
                if (ownSaved) at = new Vector2((float)ownE, (float)ownN);
                colour = ColourOf(p, 0);
                t = track;
            }
            else if (remotes.TryGetValue(p, out Remote r) && r.placed)
            {
                at = r.shown;
                colour = r.track.color;
                t = r.track;
            }
            else continue;
            seen.Add(p);
            if (!gpsMarks.TryGetValue(p, out var m) || m.dot == null) m = NewMark(p, colour);
            gpsMarks[p] = m;
            Vector3 w = mapDef.ToWorld(new CoursePoint(at.x, at.y));
            Vector3 screen = gpsCam.WorldToScreenPoint(w);
            bool inside = gpsCam.pixelRect.Contains(screen);
            m.dot.gameObject.SetActive(inside);
            if (inside && RectTransformUtility.ScreenPointToLocalPointInRectangle(gpsDots, screen, null, out Vector2 local2))
                m.dot.anchoredPosition = local2;
            // (the one followed keeps its size: 2026-12-18, Anders: a bigger circle is not needed)
            m.dot.localScale = Vector3.one;
            string label = p.nickName.ToString();
            if (string.IsNullOrWhiteSpace(label)) label = "Player " + p.Object.StateAuthority.PlayerId;
            if (relay != null)
            {
                RunRelayRace.Team side = relay.TeamOf(p.Object.StateAuthority.PlayerId);
                if (side != null) label += "  (" + GuessPlaceGame.TeamShort(side.number) + ")";
            }
            else if (p.raceFinished) label += "  " + RaceTime(p.relayTotals[0]);   // (a tick was an empty box: not in the font)
            if (m.name.text != label) m.name.text = label;
            Tail(m.tail, t, colour);
        }
        SpreadNames();
        // Gone from the race
        var gone = new List<NetworkPlayer>();
        foreach (var pair in gpsMarks) if (!seen.Contains(pair.Key)) gone.Add(pair.Key);
        foreach (NetworkPlayer p in gone)
        {
            var m = gpsMarks[p];
            if (m.dot != null) Destroy(m.dot.gameObject);
            if (m.tail != null) Destroy(m.tail.gameObject);
            gpsMarks.Remove(p);
        }
    }

    // Runners side by side (all of them at the finish): the names one under the other instead of on top of each other
    readonly List<Vector2> namesAt = new List<Vector2>();

    void SpreadNames()
    {
        const float high = 24f;
        namesAt.Clear();
        foreach (var m in gpsMarks.Values)
        {
            if (m.dot == null || !m.dot.gameObject.activeSelf) continue;
            Vector2 at = m.dot.anchoredPosition;
            float wide = m.name.preferredWidth, down = 0f;
            for (int i = 0; i < namesAt.Count; i++)
            {
                // Placed names as (left, middle) with their width in namesWide
                if (at.x >= namesAt[i].x + namesWide[i] || namesAt[i].x >= at.x + wide) continue;
                if (Mathf.Abs(at.y - down - namesAt[i].y) >= high - 0.5f) continue;
                down = at.y - namesAt[i].y + high;
                i = -1;   // the new place may lie on another name
            }
            if (namesAt.Count < namesWide.Count) namesWide[namesAt.Count] = wide;
            else namesWide.Add(wide);
            namesAt.Add(new Vector2(at.x, at.y - down));
            m.name.rectTransform.anchoredPosition = new Vector2(6f, -down);
        }
    }

    readonly List<float> namesWide = new List<float>();

    (RectTransform dot, TextMeshProUGUI name, LineRenderer tail) NewMark(NetworkPlayer p, Color colour)
    {
        Image dot = CourseUI.Panel("Runner", gpsDots, colour, true);
        RectTransform rect = dot.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(22f, 22f);
        Outline ring = dot.gameObject.AddComponent<Outline>();
        ring.effectColor = Color.white;
        ring.effectDistance = new Vector2(2f, -2f);
        Button button = dot.gameObject.AddComponent<Button>();
        button.targetGraphic = dot;
        NetworkPlayer who = p;
        button.onClick.AddListener(() =>
        {
            gpsFollow = true;
            PaintGpsFollow();
            if (!PickTeamOf(who)) Watch(who);   // the own dot, already in: goes on with the one followed
            nextWatchRefresh = 0f;
        });
        TextMeshProUGUI name = CourseUI.Text("Name", rect, "", 18, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Left);
        name.raycastTarget = false;
        name.outlineWidth = 0.25f;
        name.outlineColor = Color.white;
        CourseUI.Place(name.rectTransform, new Vector2(1f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(260f, 26f));

        var go = new GameObject("GPS track") { layer = GpsLayer };
        go.transform.SetParent(transform, false);
        LineRenderer tail = go.AddComponent<LineRenderer>();
        tail.useWorldSpace = true;
        tail.material = gpsLineMaterial;
        tail.numCapVertices = 2;
        tail.numCornerVertices = 2;
        tail.positionCount = 0;
        tail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        tail.receiveShadows = false;
        return (rect, name, tail);
    }

    // The last GpsTail seconds of a track. The clock goes on for one who is in, so the tail draws in to the finish and is
    // gone after GpsTail (2026-12-28, Anders: it froze at its length)
    void Tail(LineRenderer tail, RelayTrack t, Color colour)
    {
        if (tail == null || t == null) return;
        int n = t.positions.Count;
        if (n < 2) { tail.positionCount = 0; return; }
        float now = gameSeconds * player.gameSpeed / PackRunning.GameSecondsPerSecond;
        float last = t.times.Count > 0 ? Mathf.Max(now, t.times[t.times.Count - 1]) : 0f;
        int from = n - 1;
        while (from > 0 && from - 1 < t.times.Count && last - t.times[from - 1] <= GpsTail / PackRunning.GameSecondsPerSecond) from--;
        int count = n - from;
        if (count < 2) { tail.positionCount = 0; return; }
        tail.positionCount = count;
        for (int i = 0; i < count; i++)
        {
            Vector3 p = t.positions[from + i];
            tail.SetPosition(i, new Vector3(p.x, p.y, -1f));
        }
        // As wide as a runner's dot's radius on the screen (2026-12-18, Anders: "svansen så himla smal ... kanske
        // hälften av radien"); it was 2 pixels
        Canvas canvas = gpsDots != null ? gpsDots.GetComponentInParent<Canvas>() : null;
        float dotRadius = 11f * (canvas != null ? canvas.scaleFactor : 1f);
        // (twice that again: 2026-12-18, Anders: it looked like a quarter of the radius)
        float width = Mathf.Max(2f * gpsCam.orthographicSize / Mathf.Max(1f, gpsCam.pixelRect.height) * dotRadius, 0.5f * gpsUnits);
        tail.startWidth = tail.endWidth = width;
        // One solid colour the whole way, not faded (2026-12-18, Anders)
        colour.a = 1f;
        tail.startColor = colour;
        tail.endColor = colour;
    }
}
