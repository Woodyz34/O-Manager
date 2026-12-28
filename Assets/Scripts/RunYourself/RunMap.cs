using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// The map in the runner's hand (run-yourself game mode). The competition scene's own 2D map with the course drawn on
// it is filmed by a camera of its own into a picture printed on a sheet of paper held in the runner's hand, in 3D in
// front of the eyes, with a thumb compass on the thumb (2026-11-19, Anders, after Catching Features: the hand and the
// thumb are seen, the arm is not; the map is turned so the leg runs from the bottom to the top; the compass needle
// always points to the real north, so the runner can turn until it lies along the map's north lines and run on the
// bearing). Left mouse lifts the map up or lowers it, with the hand bringing it up and taking it down. The scroll
// wheel zooms, the right mouse button held drags it, Q / E show the leg before or after the one shown.
// The map is held in the left hand unless the player picks the right (RunSettings.RightHand); standing still, the
// other hand takes hold too. The map shakes as RunPlayer.Shake says: running fast, downhill, in rough ground or a
// thicket it is hard to read; standing, uphill or on a road it is steady.
// Everything in the hand is drawn by a camera of its own after the world, so trees never cut through the map.
public class RunMap : MonoBehaviour
{
    public const int HandLayer = 30;
    const float PaperW = 0.30f, PaperH = 0.33f;     // metres: the printed map, big and close, so reading it fills the view
    const float Aspect = PaperW / PaperH;

    RunPlayer player;
    MapDefinition map;
    List<CoursePoint> points;
    float unitsPerMetre = 1f;

    Camera mapCam, handCam;
    RenderTexture texture;
    Transform rig, held, otherHand;
    RectTransform needle;
    Transform compass;
    bool rightHand;
    int mask;

    public bool Up { get; private set; }
    float lift;                      // 0 down .. 1 up (animated)
    float otherGrip;                 // 0 .. 1: the second hand on the map (standing still)
    public int Leg { get; private set; }

    Vector3 lookAt, lookAtTarget;    // the 2D world point at the middle of the map
    float size, sizeTarget;          // the camera's orthographic size (2D world units)
    float turn, turnTarget;          // degrees the map is turned (the leg's bearing: the leg points up)
    float minSize, maxSize;

    static Mesh cube, capsule, cylinder;
    // The own runner's hands as the others see it in a mass start (2026-12-18, Anders: the same hand everywhere): skin,
    // sleeve and cuff, set by RunSession before Create
    public static Color Skin = new Color32(0xe0, 0xb1, 0x8f, 255), Sleeve = new Color32(0x24, 0x3b, 0x2c, 255), Band = new Color32(0xe8, 0x74, 0x2a, 255);
    static Material skinMaterial;

    public static RunMap Create(RunPlayer player, MapDefinition map, List<CoursePoint> points, int cullingMask)
    {
        RunMap m = new GameObject("Run map").AddComponent<RunMap>();
        m.player = player;
        m.map = map;
        m.points = points;
        m.mask = cullingMask;
        m.rightHand = RunSettings.RightHand;
        m.Build();
        return m;
    }

    void Build()
    {
        CoursePoint a = points[0];
        Vector3 wa = map.ToWorld(a), wb = map.ToWorld(new CoursePoint(a.e + 100.0, a.n));
        unitsPerMetre = Mathf.Max(1e-5f, Mathf.Abs(wb.x - wa.x) / 100f);
        minSize = 40f * unitsPerMetre;
        maxSize = 2500f * unitsPerMetre;

        // The picture of the map: sharp enough to read at the size it is held
        int pixelsHigh = Mathf.Clamp(Mathf.RoundToInt(Screen.height * 0.85f), 480, 1500);
        int pixelsWide = Mathf.RoundToInt(pixelsHigh * Aspect);
        texture = new RenderTexture(pixelsWide, pixelsHigh, 16, RenderTextureFormat.ARGB32) { name = "Run map", antiAliasing = 2 };

        mapCam = new GameObject("Run map camera").AddComponent<Camera>();
        mapCam.transform.SetParent(transform, false);
        mapCam.orthographic = true;
        mapCam.cullingMask = mask & ~(1 << HandLayer) & ~(1 << 28);   // not the live GPS tracks (RunGps.GpsLayer)
        mapCam.clearFlags = CameraClearFlags.SolidColor;
        mapCam.backgroundColor = Color.white;
        mapCam.nearClipPlane = 0.01f;
        mapCam.farClipPlane = 100f;
        mapCam.targetTexture = texture;
        mapCam.allowHDR = false;
        mapCam.aspect = Aspect;
        mapCam.enabled = false;

        // The eyes for what is in the hand, drawn on top of the world
        player.cam.cullingMask &= ~(1 << HandLayer);
        handCam = new GameObject("Run hand camera").AddComponent<Camera>();
        // Not on the runner's camera: the world lies thousands of metres from the origin, where a float can't hold
        // millimetres, and the hand and the map trembled and flickered (2026-11-19). The hand camera stands still near
        // the origin and only turns as the head turns.
        handCam.transform.SetParent(transform, false);
        handCam.transform.SetPositionAndRotation(HandCamSpot, player.cam.transform.rotation);
        handCam.clearFlags = CameraClearFlags.Depth;
        handCam.cullingMask = 1 << HandLayer;
        handCam.fieldOfView = player.cam.fieldOfView;
        handCam.nearClipPlane = 0.02f;
        handCam.farClipPlane = 4f;
        handCam.depth = player.cam.depth + 1;
        handCam.allowHDR = false;
        handCam.allowMSAA = player.cam.allowMSAA;
        handCam.useOcclusionCulling = false;

        rig = new GameObject("Hand rig").transform;
        rig.SetParent(handCam.transform, false);
        held = new GameObject("Map in hand").transform;
        held.SetParent(rig, false);
        BuildPaper();
        BuildHand(held, rightHand, true);
        otherHand = BuildHand(held, !rightHand, false);
        foreach (Transform t in rig.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = HandLayer;

        FrameLeg(0, true);
        Place(0f);
    }

    // ---- The paper and the hands ----

    void BuildPaper()
    {
        // A world-space canvas, 1 unit = 1 mm, with the map picture on a white sheet
        Canvas canvas = new GameObject("Paper", typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = handCam;
        // After everything else seen through in the hand, whatever its own order (2026-12-28, Anders: the match's flame
        // behind the raised map was seen on top of it). The compass comes after this (BuildCompass)
        canvas.sortingOrder = 5;
        RectTransform rect = (RectTransform)canvas.transform;
        rect.SetParent(held, false);
        rect.sizeDelta = new Vector2(PaperW * 1000f + 12f, PaperH * 1000f + 12f);
        rect.localScale = Vector3.one * 0.001f;
        rect.localPosition = Vector3.zero;
        Image sheet = new GameObject("Sheet").AddComponent<Image>();
        sheet.transform.SetParent(rect, false);
        sheet.color = new Color(0.97f, 0.96f, 0.93f);
        sheet.raycastTarget = false;
        paper = sheet;
        CourseUI.Stretch(sheet.rectTransform);
        RawImage picture = new GameObject("Map").AddComponent<RawImage>();
        picture.transform.SetParent(rect, false);
        picture.texture = texture;
        picture.raycastTarget = false;
        print = picture;
        CourseUI.Stretch(picture.rectTransform, 6, 6, 6, 6);
    }

    // A hand holding the side edge of the map, a little below the middle (2026-11-19, Anders: the hands hold the
    // edges): the thumb on the front, the fingers behind it, the palm and a cuff outside the edge.
    // The holding hand carries the thumb compass.
    Transform BuildHand(Transform parent, bool right, bool withCompass)
    {
        Transform hand = new GameObject(right ? "Right hand" : "Left hand").transform;
        hand.SetParent(parent, false);
        float side = right ? 1f : -1f;
        hand.localPosition = HandSpot(right);
        Color skin = Skin, sleeve = Sleeve, band = Band;

        // The fingers are behind the sheet and not seen: only the thumb shows on the front (2026-11-19, Anders)
        // The palm and the wrist outside the edge, the arm going down and out of sight
        Part(cube, skin, hand, new Vector3(side * 0.042f, -0.008f, 0.016f), new Vector3(0.04f, 0.072f, 0.022f), Quaternion.Euler(0f, 0f, side * 8f));
        Part(cube, band, hand, new Vector3(side * 0.05f, -0.065f, 0.02f), new Vector3(0.056f, 0.012f, 0.036f), Quaternion.Euler(0f, side * -20f, side * 14f));
        Part(cube, sleeve, hand, new Vector3(side * 0.058f, -0.12f, 0.025f), new Vector3(0.06f, 0.1f, 0.04f), Quaternion.Euler(0f, side * -20f, side * 14f));
        // The thumb on the front of the sheet, along the edge, pointing straight up the map like the compass on it
        Part(capsule, skin, hand, new Vector3(-side * 0.004f, -0.006f, -0.008f), new Vector3(0.0145f, 0.027f, 0.012f), Quaternion.identity);

        if (withCompass) BuildCompass(hand, side);
        return hand;
    }

    static Vector3 HandSpot(bool right) => new Vector3((right ? 1f : -1f) * (PaperW * 0.5f + 0.004f), -PaperH * 0.12f, 0f);

    // A thumb compass, as orienteers use: a clear plate on the thumb with a strap and a red direction arrow,
    // and a clear capsule with a long needle, red to the north and white to the south, that always points to the real
    // north. Drawn as pictures on a small sheet laid on the map (sharp at any size), the needle turned every frame.
    void BuildCompass(Transform hand, float side)
    {
        Canvas canvas = new GameObject("Thumb compass", typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = handCam;
        compass = canvas.transform;
        RectTransform rect = (RectTransform)compass;
        rect.SetParent(hand, false);
        rect.sizeDelta = new Vector2(RunCompassArt.PlateW, RunCompassArt.PlateH);   // mm
        // The picture's own millimetre origin (the thumb's middle) is the pivot
        rect.pivot = new Vector2(RunCompassArt.OriginX / RunCompassArt.PlateW, RunCompassArt.OriginY / RunCompassArt.PlateH);
        // Drawn for the left thumb, the plate reaching in over the map; the right thumb wears the mirror image
        // 1.5 times the real size (2026-11-22, Anders: too small to read)
        const float mm = 0.001f * CompassSize;
        rect.localScale = new Vector3(side < 0f ? mm : -mm, mm, mm);
        // On the thumb (2026-11-20, Anders' photos of a real one): the strap round the thumb, the plate under its tip, the
        // capsule beside the tip on the map, drawn over the thumb so the thumb shows through the clear plate.
        // Not turned with the thumb: the straight edge lies exactly along the leg, which runs straight up the map
        // (2026-11-22, Anders: it was turned 12 degrees with the leaning thumb, so the edge pointed right of the
        // control and he ran off to the right following it)
        rect.localPosition = new Vector3(-side * 0.004f, -0.004f, -0.024f);
        rect.localRotation = Quaternion.identity;

        // Always drawn last and over everything in the hand, the map and the thumb included
        canvas.overrideSorting = true;
        canvas.sortingOrder = 10;
        RawImage plate = Picture("Baseplate", rect, RunCompassArt.Baseplate());
        CourseUI.Stretch(plate.rectTransform);
        RawImage capsuleFace = Picture("Capsule", rect, RunCompassArt.Capsule());
        float d = RunCompassArt.CapsuleD;
        CourseUI.Place(capsuleFace.rectTransform, new Vector2(0f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(RunCompassArt.OriginX + RunCompassArt.CapsuleX, RunCompassArt.OriginY + RunCompassArt.CapsuleY), new Vector2(d, d));
        RawImage arrow = Picture("Needle", capsuleFace.rectTransform, RunCompassArt.Needle());
        needle = arrow.rectTransform;
        CourseUI.Place(needle, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(7f, 28f));
    }

    const float CompassSize = 1.5f;
    static Material onTop;

    // The UI material without the depth test, so the compass is never cut by the sheet or the thumb
    static Material OnTop()
    {
        if (onTop != null) return onTop;
        onTop = new Material(Canvas.GetDefaultCanvasMaterial()) { name = "Compass on top" };
        onTop.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        return onTop;
    }

    static RawImage Picture(string name, Transform parent, Texture2D texture)
    {
        RawImage image = new GameObject(name).AddComponent<RawImage>();
        image.transform.SetParent(parent, false);
        image.texture = texture;
        image.raycastTarget = false;
        image.material = OnTop();
        return image;
    }

    static void Part(Mesh shape, Color color, Transform parent, Vector3 position, Vector3 scale, Quaternion rotation)
    {
        Prepare();
        GameObject go = new GameObject("Part");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localRotation = rotation;
        go.transform.localScale = scale;
        go.AddComponent<MeshFilter>().sharedMesh = shape;
        MeshRenderer r = go.AddComponent<MeshRenderer>();
        Material m = new Material(skinMaterial) { color = color };
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    // Unity's own cube, capsule and cylinder, white in every corner (the world's shader takes its colour from them)
    static void Prepare()
    {
        if (skinMaterial == null)
        {
            skinMaterial = TvWorldView.NewMaterial(Color.white);
            // The hands holding the map are in the headlamp's light, also at night (Night-O): lit as by day
            skinMaterial.SetFloat("_DayAlways", 1f);
        }
        if (cube == null) cube = White(Resources.GetBuiltinResource<Mesh>("Cube.fbx"));
        if (capsule == null) capsule = White(Resources.GetBuiltinResource<Mesh>("Capsule.fbx"));
        if (cylinder == null) cylinder = White(Resources.GetBuiltinResource<Mesh>("Cylinder.fbx"));
    }

    static Mesh White(Mesh source)
    {
        Mesh m = Instantiate(source);
        var colors = new Color32[m.vertexCount];
        for (int i = 0; i < colors.Length; i++) colors[i] = new Color32(255, 255, 255, 255);
        m.colors32 = colors;
        return m;
    }

    // ---- Legs ----

    static float Bearing(CoursePoint a, CoursePoint b) => Mathf.Atan2((float)(b.e - a.e), (float)(b.n - a.n)) * Mathf.Rad2Deg;

    public void FrameLeg(int leg, bool at = false)
    {
        Leg = Mathf.Clamp(leg, 0, points.Count - 2);
        Vector3 a = map.ToWorld(points[Leg]), b = map.ToWorld(points[Leg + 1]);
        lookAtTarget = (a + b) * 0.5f;
        // Turned so the leg runs from the bottom of the map to the top
        // (measured on the map picture itself, so the leg is exactly upright on the paper and along the compass edge)
        float bearing = (b - a).sqrMagnitude > 1e-12f ? Mathf.Atan2(b.x - a.x, b.y - a.y) * Mathf.Rad2Deg : Bearing(points[Leg], points[Leg + 1]);
        turnTarget = turn + Mathf.DeltaAngle(turn, bearing);
        float length = (b - a).magnitude;
        sizeTarget = Mathf.Clamp(length * 0.5f * 1.3f + 90f * unitsPerMetre, minSize, maxSize);
        if (at)
        {
            lookAt = lookAtTarget;
            size = sizeTarget;
            turn = turnTarget;
        }
    }

    // Watching another runner: their leg and the way they turned the map
    public float Turn => turnTarget;
    public Vector2 LookAt => lookAtTarget;
    public float Size => sizeTarget;

    // Their zoom and where they dragged the map follow too (0 size: not known yet, the leg is framed instead)
    public void Follow(int leg, float turned, Vector2 at, float zoom)
    {
        if (leg != Leg) FrameLeg(leg);
        turnTarget = turned;
        if (zoom > 0f)
        {
            lookAtTarget = new Vector3(at.x, at.y, lookAtTarget.z);
            sizeTarget = Mathf.Clamp(zoom, minSize, maxSize);
        }
    }

    // The part of the screen the hand is drawn in (live GPS split view, RunGps), and whether it is drawn at all
    public void SetViewport(Rect rect, bool on)
    {
        if (handCam == null) return;
        handCam.rect = rect;
        handCam.enabled = on;
    }

    // Night-O (RunSessionLamp): what is held before the eyes is drawn here, the lamp's hand does not take hold of the map,
    // and with a weak light or none the map is hard to read
    public Transform EyeSpace => handCam.transform;
    public bool OtherHandBusy;
    float light = 1f;
    Image paper;
    RawImage print;
    public float Light
    {
        set
        {
            if (Mathf.Abs(value - light) < 0.004f) return;
            light = value;
            if (paper != null) paper.color = new Color(0.97f * light, 0.96f * light, 0.93f * light);
            if (print != null) print.color = new Color(light, light, light);
        }
    }

    // A snowball in the hand (RunSessionSnow): the map can't be raised, and the map key throws instead
    public bool blockUp;

    public void SetUp(bool up)
    {
        Up = up;
        player.mapUp = up;
    }

    static readonly Vector3 HandCamSpot = new Vector3(0f, 300f, 0f);

    // ---- Every frame ----

    public void Tick(float dt, bool input)
    {
        if (input)
        {
            if (KeyBinds.Down(KeyBinds.Act.MapUpDown) && !(blockUp && !Up)) SetUp(!Up);
            if (Up)
            {
                float scroll = Input.mouseScrollDelta.y;
                if (Mathf.Abs(scroll) > 0.01f) sizeTarget = Mathf.Clamp(sizeTarget * Mathf.Pow(0.87f, scroll), minSize, maxSize);
                // Q / E turn the map (to lay it along the compass when going on a bearing); Shift / Ctrl show the
                // next / previous leg (2026-11-19, Anders)
                float spin = (KeyBinds.Held(KeyBinds.Act.MapTurnRight) ? 1f : 0f) - (KeyBinds.Held(KeyBinds.Act.MapTurnLeft) ? 1f : 0f);
                if (spin != 0f)
                {
                    turnTarget += spin * 110f * Time.unscaledDeltaTime;
                    turn = turnTarget;
                }
                if (KeyBinds.Down(KeyBinds.Act.MapNextLeg)) FrameLeg(Leg + 1);
                if (KeyBinds.Down(KeyBinds.Act.MapPreviousLeg)) FrameLeg(Leg - 1);
            }
        }
        bool drag = input && Up && KeyBinds.Held(KeyBinds.Act.MapMove);
        player.lookHeld = drag;
        if (drag)
        {
            // The map follows the mouse, in the map's own turned directions
            float k = 0.035f * size;   // 2026-11-19, Anders: was too slow
            Vector3 move = Quaternion.Euler(0f, 0f, -turn) * new Vector3(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"), 0f) * k;
            lookAtTarget -= move;
            lookAt -= move;
        }

        float follow = 1f - Mathf.Exp(-dt * 10f);
        lookAt = Vector3.Lerp(lookAt, lookAtTarget, follow);
        size = Mathf.Lerp(size, sizeTarget, follow);
        turn = Mathf.Lerp(turn, turnTarget, 1f - Mathf.Exp(-dt * 7f));

        lift = Mathf.MoveTowards(lift, Up ? 1f : 0f, dt * 2.6f);
        bool still = player.speed < 0.4f && !player.Fallen;
        otherGrip = Mathf.MoveTowards(otherGrip, still && Up && !OtherHandBusy ? 1f : 0f, dt * 3f);
        handCam.transform.SetPositionAndRotation(HandCamSpot, player.cam.transform.rotation);
        handCam.fieldOfView = player.cam.fieldOfView;
        Place(dt);

        mapCam.enabled = lift > 0.001f;
        if (!mapCam.enabled) return;
        mapCam.orthographicSize = size;
        mapCam.transform.position = new Vector3(lookAt.x, lookAt.y, -10f);
        // The camera turned the leg's way round: the leg's direction is up in the picture
        mapCam.transform.rotation = Quaternion.Euler(0f, 0f, -turn);
    }

    // Where the hand holds the map: brought up in an arc from below, tilted back to be read, with the shake
    void Place(float dt)
    {
        float t = Mathf.SmoothStep(0f, 1f, lift);
        float side = rightHand ? 1f : -1f;
        // Up: held straight in front of the eyes and close, so the map fills the view (2026-11-19, Anders: in real life
        // you only see the map when you read it)
        Vector3 down = new Vector3(side * 0.14f, -0.46f, 0.26f), up = new Vector3(0f, -0.012f, 0.285f);
        Vector3 position = Vector3.Lerp(down, up, t) + new Vector3(0f, -Mathf.Sin(Mathf.PI * t) * 0.03f, Mathf.Sin(Mathf.PI * t) * 0.04f);
        // Held up, the map is not rolled at all: rolled, the leg on it leaned off straight ahead, and with the map
        // oriented by the needle the runner ran that much off the leg (2026-11-22: 1.5 degrees, to the right in the left hand)
        Quaternion rotation = Quaternion.Slerp(Quaternion.Euler(70f, side * 25f, side * -30f), Quaternion.Euler(10f, 0f, 0f), t);

        // The hand moves with the steps, and more the harder the running is
        float shake = player.Shake + player.Jolt * 0.6f;
        float phase = player.StepPhase * Mathf.PI * 2f;
        float time = Time.time;
        float nx = Mathf.PerlinNoise(time * 7.3f, 0.3f) - 0.5f, ny = Mathf.PerlinNoise(0.7f, time * 6.1f) - 0.5f;
        float nr = Mathf.PerlinNoise(time * 5.2f, 2.9f) - 0.5f;
        position += new Vector3(Mathf.Sin(phase) * 0.006f + nx * 0.016f, Mathf.Abs(Mathf.Cos(phase)) * 0.008f + ny * 0.014f, 0f) * shake;
        rotation *= Quaternion.Euler(ny * 6f * shake, nx * 4f * shake, (Mathf.Sin(phase) * 2f + nr * 8f) * shake);
        rig.localPosition = position;
        rig.localRotation = rotation;
        rig.gameObject.SetActive(lift > 0.001f);

        // Standing still, the other hand comes up to hold the other corner
        if (otherHand != null)
        {
            otherHand.gameObject.SetActive(otherGrip > 0.01f);
            float g = Mathf.SmoothStep(0f, 1f, otherGrip);
            otherHand.localPosition = HandSpot(!rightHand) + new Vector3(0f, -(1f - g) * 0.25f, 0f);
        }

        // The needle points to the real north, whichever way the map and the runner are turned: as on a map held flat in
        // front of you, the top of the map ahead. (It used to take north straight through the upright map in front of
        // the eyes, which bent the needle far over to the side whenever north was a little to the side ahead: the map
        // could not be oriented by it, 2026-11-22.) North is `heading` degrees to the left of where the eyes look,
        // so on the paper it is that much to the left of straight up; mirrored on the right thumb by the scale.
        if (needle != null)
        {
            Vector3 f = player.cam.transform.forward;
            float heading = Mathf.Atan2(f.x, f.z);
            Vector3 onScreen = handCam.transform.TransformDirection(new Vector3(-Mathf.Sin(heading), Mathf.Cos(heading), 0f));
            Vector3 north = needle.parent.InverseTransformVector(onScreen);
            if (north.x * north.x + north.y * north.y > 1e-12f) needle.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(-north.x, north.y) * Mathf.Rad2Deg);
        }
    }

    // The hands and the map out of sight for a while (in the water, through the ice)
    public void ShowHands(bool on)
    {
        if (rig != null && rig.gameObject.activeSelf != on) rig.gameObject.SetActive(on);
    }

    public void Hide()
    {
        SetUp(false);
        lift = 0f;
        mapCam.enabled = false;
        rig.gameObject.SetActive(false);
    }

    // The 2D view for the replay: the hand camera off
    public void SetVisible(bool on)
    {
        if (handCam != null) handCam.enabled = on;
    }

    void OnDestroy()
    {
        if (texture != null)
        {
            texture.Release();
            Destroy(texture);
        }
    }
}
