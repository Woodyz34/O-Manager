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
    public float Lifted => lift;
    float otherGrip;                 // 0 .. 1: the second hand on the map (standing still)
    public int Leg { get; private set; }

    Vector3 lookAt, lookAtTarget;    // the 2D world point at the middle of the map
    float size, sizeTarget;          // the camera's orthographic size (2D world units)
    float turn, turnTarget;          // degrees the map is turned (the leg's bearing: the leg points up)
    float minSize, maxSize;

    // The own runner as the others see them in a mass start (2026-12-18, Anders: the same hand everywhere), set by RunSession
    // before Create
    public static TvHuman.Look Look;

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
        RunHand.Daylight();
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
        // The same picture blurred, a little and a lot, laid over it for the first moment (RunSkill.Blur)
        if (player.skill == null || player.skill.BlurSeconds <= 0f) return;
        for (int i = 0; i < haze.Length; i++)
        {
            haze[i] = new GameObject("Blurred map").AddComponent<RawImage>();
            haze[i].transform.SetParent(rect, false);
            haze[i].raycastTarget = false;
            haze[i].enabled = false;
            CourseUI.Stretch(haze[i].rectTransform, 6, 6, 6, 6);
        }
    }

    // ---- The blur of the map just raised, for a runner with low technique (RunSkill) ----

    readonly RawImage[] haze = new RawImage[2];
    // Halved again and again and then brought up again: soft without a shader of its own. hazeOut: the little and the lot
    readonly List<RenderTexture> halves = new List<RenderTexture>(), hazeOut = new List<RenderTexture>();
    static readonly int[] HazeSteps = { 3, 5 };

    void Haze()
    {
        if (haze[0] == null) return;
        float blur = Up && player.skill != null && !player.puppet ? player.skill.Blur : 0f;
        haze[0].enabled = haze[1].enabled = blur > 0f;
        if (blur <= 0f) return;
        if (hazeOut.Count == 0) MakeHaze();
        RenderTexture was = RenderTexture.active;
        for (int k = 0; k < HazeSteps.Length; k++)
        {
            RenderTexture from = texture;
            for (int i = 0; i < HazeSteps[k]; i++) { Graphics.Blit(from, halves[i]); from = halves[i]; }
            for (int i = HazeSteps[k] - 2; i >= 1; i--) { Graphics.Blit(from, halves[i]); from = halves[i]; }
            Graphics.Blit(from, hazeOut[k]);
        }
        RenderTexture.active = was;
        // First the lot, then the little, then the clear map
        haze[1].color = Shade(Mathf.Clamp01(blur * 2f - 1f));
        haze[0].color = Shade(Mathf.Clamp01(blur * 2f));
    }

    Color Shade(float alpha) => new Color(light, light, light, alpha);

    void MakeHaze()
    {
        int w = texture.width, h = texture.height;
        for (int i = 0; i < HazeSteps[HazeSteps.Length - 1]; i++)
        {
            w = Mathf.Max(1, w / 2);
            h = Mathf.Max(1, h / 2);
            halves.Add(new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "Run map blur", filterMode = FilterMode.Bilinear });
        }
        for (int k = 0; k < haze.Length; k++)
        {
            hazeOut.Add(new RenderTexture(texture.width / 2, texture.height / 2, 0, RenderTextureFormat.ARGB32) { name = "Run map blurred", filterMode = FilterMode.Bilinear });
            haze[k].texture = hazeOut[k];
        }
    }

    // A hand holding the map as on Anders' photo (2026-12-29): the thumb and the palm's side on top of the map, the fingers
    // gripping round behind it, and the map in between. The runner's own 3D hand (RunHand), drawn once behind the sheet and once
    // before it. The hand with the compass has its strap round the thumb.
    Transform BuildHand(Transform parent, bool right, bool withCompass)
    {
        Transform hand = new GameObject(right ? "Right hand" : "Left hand").transform;
        hand.SetParent(parent, false);
        hand.localPosition = HandSpot(right);
        // Behind the map's own sheet, and over it (its shadow first)
        RunHand.Make("Fingers", hand, RunHand.Grip.Map, right, Look, HandLayer, RunHand.Behind, 4);
        RunHand.Shadow(hand, right, HandLayer, 11, PaperW * 0.5f + 0.006f - Mathf.Abs(hand.localPosition.x), PaperH * 0.5f + 0.006f + hand.localPosition.y);
        RunHand.Make("Thumb", hand, RunHand.Grip.Map, right, Look, HandLayer, RunHand.Before, 12);
        if (withCompass)
        {
            RunHand.Strap(hand, right, HandLayer, 13);
            BuildCompass(parent, right ? 1f : -1f);
        }
        return hand;
    }

    readonly List<RawImage> compassPictures = new List<RawImage>();

    // Held further off, so that a lantern has room in front of it (Night-O, RunSessionLamp; 2026-12-29, Anders: the lantern
    // stood in the map)
    public float Back;

    // Where the map is when it is held up, before the eyes
    static readonly Vector3 HeldAt = new Vector3(0f, -0.012f, 0.285f);
    static readonly Quaternion HeldUp = Quaternion.Euler(10f, 0f, 0f);

    // The middle of the compass's capsule on the sheet; the hand lies round it as on the photo, the sheet's edge in between the
    // thumb and the first finger (the compass well in over the map: 2026-12-29, Anders)
    static Vector3 HandSpot(bool right) => new Vector3((right ? 1f : -1f) * (PaperW * 0.5f - 0.073f), -0.0815f, 0f);

    // A thumb compass, as orienteers use: a clear plate on the thumb with a strap and a red direction arrow,
    // and a clear capsule with a long needle, red to the north and white to the south, that always points to the real
    // north. Drawn as pictures on a small sheet laid on the map (sharp at any size), the needle turned every frame.
    void BuildCompass(Transform parent, float side)
    {
        Canvas canvas = new GameObject("Thumb compass", typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = handCam;
        compass = canvas.transform;
        RectTransform rect = (RectTransform)compass;
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(RunCompassArt.PlateW, RunCompassArt.PlateH);   // mm
        // The picture's own millimetre origin (the thumb's middle) is the pivot
        rect.pivot = new Vector2(RunCompassArt.OriginX / RunCompassArt.PlateW, RunCompassArt.OriginY / RunCompassArt.PlateH);
        // Drawn for the left thumb, the plate reaching in over the map; the right thumb wears the mirror image
        // 1.7 times the real size (2026-11-22, Anders: too small to read; 1.5 until the hand from the photo came)
        const float mm = 0.001f * CompassSize;
        rect.localScale = new Vector3(side < 0f ? mm : -mm, mm, mm);
        // As on Anders' photo (2026-12-29): the plate lies on the map under the thumb, with the strap round the thumb over it and
        // the capsule beside the thumb, in over the map.
        // Not turned with the thumb: the straight edge lies exactly along the leg, which runs straight up the map
        // (2026-11-22, Anders: it was turned 12 degrees with the leaning thumb, so the edge pointed right of the
        // control and he ran off to the right following it)
        rect.localPosition = HandSpot(side > 0f) - new Vector3(-side * RunCompassArt.CapsuleX * mm, RunCompassArt.CapsuleY * mm, 0.0015f);
        rect.localRotation = Quaternion.identity;

        // Drawn after the map; the thumb and its strap, nearer the eyes, cover it
        canvas.overrideSorting = true;
        canvas.sortingOrder = 10;
        RawImage plate = Picture("Baseplate", rect, RunCompassArt.Baseplate());
        CourseUI.Stretch(plate.rectTransform);
        RawImage capsuleFace = Picture("Capsule", rect, RunCompassArt.Capsule());
        float d = RunCompassArt.CapsulePicture;
        CourseUI.Place(capsuleFace.rectTransform, new Vector2(0f, 0f), new Vector2(0.5f, 0.5f),
            new Vector2(RunCompassArt.OriginX + RunCompassArt.CapsuleX, RunCompassArt.OriginY + RunCompassArt.CapsuleY), new Vector2(d, d));
        RawImage arrow = Picture("Needle", capsuleFace.rectTransform, RunCompassArt.Needle());
        needle = arrow.rectTransform;
        CourseUI.Place(needle, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(RunCompassArt.NeedleW, RunCompassArt.NeedleH));
    }

    const float CompassSize = 1.7f;

    RawImage Picture(string name, Transform parent, Texture2D texture)
    {
        RawImage image = new GameObject(name).AddComponent<RawImage>();
        image.transform.SetParent(parent, false);
        image.texture = texture;
        image.raycastTarget = false;
        compassPictures.Add(image);
        return image;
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
            foreach (RawImage p in compassPictures) p.color = new Color(light, light, light);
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

        Haze();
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
        Vector3 down = new Vector3(side * 0.14f, -0.46f, 0.26f), up = HeldAt + new Vector3(0f, 0f, Back);
        Vector3 position = Vector3.Lerp(down, up, t) + new Vector3(0f, -Mathf.Sin(Mathf.PI * t) * 0.03f, Mathf.Sin(Mathf.PI * t) * 0.04f);
        // Held up, the map is not rolled at all: rolled, the leg on it leaned off straight ahead, and with the map
        // oriented by the needle the runner ran that much off the leg (2026-11-22: 1.5 degrees, to the right in the left hand)
        Quaternion rotation = Quaternion.Slerp(Quaternion.Euler(70f, side * 25f, side * -30f), HeldUp, t);

        // The hand moves with the steps, and more the harder the running is
        float shake = player.Shake + player.Jolt * 0.6f;
        float phase = player.StepPhase * Mathf.PI * 2f;
        float time = Time.time;
        float nx = Mathf.PerlinNoise(time * 7.3f, 0.3f) - 0.5f, ny = Mathf.PerlinNoise(0.7f, time * 6.1f) - 0.5f;
        float nr = Mathf.PerlinNoise(time * 5.2f, 2.9f) - 0.5f;
        position += new Vector3(Mathf.Sin(phase) * 0.006f + nx * 0.016f, Mathf.Abs(Mathf.Cos(phase)) * 0.008f + ny * 0.014f, 0f) * shake;
        rotation *= Quaternion.Euler(ny * 6f * shake, nx * 4f * shake, (Mathf.Sin(phase) * 2f + nr * 8f) * shake);
        // A runner with low technique cannot hold the map still (RunSkill)
        RunSkill skill = player.puppet ? null : player.skill;
        if (skill != null)
        {
            position += new Vector3(skill.X, skill.Y, 0f) * t;
            rotation *= Quaternion.Euler(skill.Tilt * t, 0f, skill.Roll * t);
        }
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
            if (skill != null) heading -= skill.Needle * Mathf.Deg2Rad;   // (not settled yet, for a runner with low technique)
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
        foreach (RenderTexture t in halves) { t.Release(); Destroy(t); }
        foreach (RenderTexture t in hazeOut) { t.Release(); Destroy(t); }
    }
}
