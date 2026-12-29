using System.Collections.Generic;
using UnityEngine;

// A runner in the 3D views (TV controls, run-yourself mass starts): a real-looking orienteer in the team's colours.
// Since 2026-11-25 (Anders: "the same type of person, as human as possible") the runner is one smooth skinned body
// (TV/TvHuman.cs: a sculpted body, face, hair and clothes, since 2026-12-23 with pictures: an orienteering suit in one
// of four patterns with a number bib, tights or shorts and long socks) moved by 16 bones in a SkinnedMeshRenderer, and runs in one of twelve running
// styles (TV/TvRunnerGait.cs: hips and shoulders turning, arms tight, flapping or crossing, heel or forefoot landing,
// heel kick, bounce). It holds a paper map in one hand. Looks and style are picked from the
// name, so the same runner always looks and runs the same way. Near the control the runner slows its stride and
// reaches for the punching unit with the other hand. (Named "stick figure" from its first version.)
public class TvStickFigure
{
    static Mesh mapMesh, ballMesh;
    static Material paintedMaterial, peopleMaterial;
    static readonly int[] Levels = { TvHuman.Close, TvHuman.Mid, TvHuman.Far };
    static readonly float[] Reach = { 9f, 28f };    // metres to the next level

    readonly GameObject root;
    readonly Transform map, ball;
    readonly Transform[] bones = new Transform[TvHuman.BoneCount];
    readonly SkinnedMeshRenderer[] skins = new SkinnedMeshRenderer[Levels.Length];
    readonly float[] gripped = new float[8];           // how closed each hand (left, right) is round each thing (TvHandGrip.Kind)
    readonly Mesh[] bodyMeshes = new Mesh[Levels.Length];
    readonly TvRunnerGait gait;
    readonly TvHuman.Body body;

    public float phase { get => gait.phase; set => gait.phase = value; }
    public Vector3 forward = Vector3.forward;
    public Vector3 position;
    public bool placed;
    // Going up to the flag to punch (TvWorldView.ToThePunch): 0 = on its route, 1 = to the flag, 2 = back to the route
    public int punch;
    public bool punched, tracked, finishing;
    // The runner's real punch of this control (TvPunchLog number, 0 = none) and the last one the figure has shown: it
    // goes up to the flag only for a real punch it has not shown yet, never for being near the control
    public int realPunch, shownPunch;
    public bool everPunched;    // has touched the punching unit on this pass (for the split time on TV)
    public float shownX, shownZ, realX, realZ, headX, headZ, punchedAt, swerveX, swerveZ;
    public float nearest = float.MaxValue;
    public float Pace => gait.Pace;
    public float slope, hop, hopHeight = 0.4f;     // smoothed: the ground's rise ahead, and how far into a jump over a trunk
    // After the finish: tired (0..1, bent over with the hands on the knees getting the breath back) and walking (0..1)
    public float tired, walk;
    public int readMode = -1;        // -1 reads the map now and then by itself; 1 reading (the player holds it up); 0 not
    public float leaveX, leaveZ;     // the way it walks off after the finish
    // The map stays in one hand (the left for most runners); the other hand punches
    public int mapHand { get => gait.mapHand; set => gait.mapHand = value; }
    // A fall, the ice, snowballs (TvRunnerGait.fall/sink/struggle/pack/aim/throwT), set before Pose
    public float fall, sink, struggle, pack, aim, throwT = -1f;

    public TvStickFigure(Transform parent, string name, Color color, int seed, bool? female = null)
    {
        MakeShared();
        root = new GameObject("Runner " + name);
        root.transform.SetParent(parent, false);
        var random = new System.Random(seed);
        Color32 c = color;
        TvHuman.Look look = TvHuman.RunnerLook(random, new TvColor(c.r, c.g, c.b), female);
        body = TvHuman.Make(look);
        gait = new TvRunnerGait(body, random);

        // The skin on 16 bones, in three levels of detail (2026-12-23): close by about 9 000 triangles, further off 2 500,
        // far away 1 700. Only the level that is drawn is worked out (LODGroup)
        var bind = new Matrix4x4[TvHuman.BoneCount];
        for (int b = 0; b < TvHuman.BoneCount; b++)
        {
            TvHuman.Frame f = body.restFrames[b];
            var go = new GameObject("Bone " + b);
            go.transform.SetParent(root.transform, false);
            bones[b] = go.transform;
            bind[b] = Matrix4x4.TRS(V(f.o), Turn(f), Vector3.one).inverse;
        }
        var lods = new LOD[Levels.Length];
        var grips = ExtraModes.Night ? new[] { TvHandGrip.Kind.Map, TvHandGrip.Kind.Torch, TvHandGrip.Kind.Lantern, TvHandGrip.Kind.Match } : new[] { TvHandGrip.Kind.Map };
        // (the lower graphics levels have a smaller lodBias; half of that counts here too)
        float bias = Mathf.Sqrt(Mathf.Max(0.05f, QualitySettings.lodBias));
        for (int k = 0; k < Levels.Length; k++)
        {
            bodyMeshes[k] = TvPeopleMaterial.Skinned(body, Levels[k], bind, grips);
            var skinGo = new GameObject("Body " + k);
            skinGo.transform.SetParent(root.transform, false);
            var skin = skinGo.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = bodyMeshes[k];
            skin.bones = bones;
            skin.rootBone = bones[TvHuman.Pelvis];
            skin.localBounds = new Bounds(Vector3.zero, new Vector3(2.4f, 2.4f, 2.4f));
            skin.quality = SkinQuality.Bone2;
            skin.sharedMaterial = peopleMaterial;
            skin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            // how much of the picture's height 1.8 m takes at that distance (60 degrees up and down)
            skins[k] = skin;
            lods[k] = new LOD(k == Levels.Length - 1 ? 0f : 1.56f / Reach[k] * bias, new Renderer[] { skin });
        }
        var group = root.AddComponent<LODGroup>();
        group.fadeMode = LODFadeMode.None;
        group.SetLODs(lods);
        group.localReferencePoint = new Vector3(0f, 0.9f, 0f);
        group.size = 1.8f;
        Pose(bones, body.restFrames);

        map = Part("Map", mapMesh);
        ball = Part("Snowball", ballMesh);
        ball.localScale = Vector3.one * 0.065f;
        ball.gameObject.SetActive(false);
    }

    void Grip(int shape, float much)
    {
        if (Mathf.Abs(gripped[shape] - much) < 0.002f && (much > 0f || gripped[shape] == 0f)) return;
        gripped[shape] = much;
        foreach (SkinnedMeshRenderer s in skins)
            if (shape < s.sharedMesh.blendShapeCount) s.SetBlendShapeWeight(shape, much * 100f);
    }

    static Vector3 V(V3 v) => new Vector3(v.x, v.y, v.z);
    static V3 V(Vector3 v) => new V3(v.x, v.y, v.z);
    static Quaternion Turn(TvHuman.Frame f) => Quaternion.LookRotation(V(f.z), V(f.y));

    static void Pose(Transform[] bones, TvHuman.Frame[] frames, Vector3 from = default)
    {
        for (int b = 0; b < frames.Length; b++)
        {
            bones[b].localPosition = V(frames[b].o) - from;
            bones[b].localRotation = Turn(frames[b]);
        }
    }

    Transform Part(string name, Mesh mesh)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = paintedMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        return go.transform;
    }

    public void SetVisible(bool visible)
    {
        if (root.activeSelf != visible) root.SetActive(visible);
    }

    public void Destroy()
    {
        Lit.Remove(this);
        Object.Destroy(root);
        foreach (Mesh m in bodyMeshes) Object.Destroy(m);
        if (lampMesh != null) Object.Destroy(lampMesh);
    }

    // ---- Night-O: the runner's lamp (2026-12-06; 2026-12-28: five kinds, NightLamps) ----
    // A headlamp made to fit this runner's own head and hair (TvLamps.Wear) or a lamp held in the hand without the map
    // (TvLampItem), and its glow, a soft dot turned to the camera that is seen far into the dark. Its light on the world
    // is one of NightLight's lights.

    // Every runner with a lit lamp now (RunWorld and TvWorldView give their light to the shaders)
    public static readonly HashSet<TvStickFigure> Lit = new HashSet<TvStickFigure>();

    // Figures whose objects went with the last scene (a race that ended) are still in Lit: they were never Destroy()ed
    // one by one. Reading such a figure's Root threw, and in the next Night-O race RunWorld's lamp code stopped before
    // it told the shaders it was night, so the whole world was lit by day (2026-12-08, Anders). Called before each use.
    public static void PruneLit()
    {
        if (Lit.Count > 0) Lit.RemoveWhere(f => f == null || f.root == null);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetLit()
    {
        Lit.Clear();
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= ClearLitOnNewScene;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += ClearLitOnNewScene;
    }

    static void ClearLitOnNewScene(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        if (mode == UnityEngine.SceneManagement.LoadSceneMode.Single) PruneLit();
    }

    Transform lamp, glow;
    MeshRenderer glowRenderer;
    MaterialPropertyBlock glowBlock;

    public Transform Root => root != null ? root.transform : null;
    public float lampDistance;      // (squared, to the eyes now: RunWorld picks the nearest lamps)
    public LampKind Lamp { get; private set; }
    TvLampItem item;                // a lamp in the hand
    Mesh lampMesh;                  // a headlamp, this head's own
    bool lampLit, lampDown;
    Vector3 downAt;                 // where a dropped lantern lies, and the way it was carried
    Quaternion downTurn = Quaternion.identity;

    public void SetLamp(LampKind kind)
    {
        if (kind == Lamp) return;
        if (lamp != null) Object.Destroy(lamp.gameObject);
        if (lampMesh != null) Object.Destroy(lampMesh);
        item?.Destroy();
        lamp = glow = null;
        glowRenderer = null;
        lampMesh = null;
        item = null;
        Lamp = kind;
        lampLit = lampDown = gait.handsBusy = false;
        gait.hold = LampKind.None;
        Lit.Remove(this);
        if (kind == LampKind.None) return;
        if (NightLamps.InHand(kind))
        {
            item = new TvLampItem(kind, root.transform, paintedMaterial, true, root.layer);
            gait.hold = kind;
        }
        else
        {
            TvLamps.Worn worn = TvLamps.Wear(body, kind);
            lampMesh = TvWorldView.ToMesh(worn.shape, "Headlamp");
            var go = new GameObject("Headlamp") { layer = root.layer };
            go.transform.SetParent(bones[TvHuman.Head], false);
            go.AddComponent<MeshFilter>().sharedMesh = lampMesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = paintedMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            lamp = go.transform;
            var g = new GameObject("Headlamp glow") { layer = root.layer };
            g.transform.SetParent(lamp, false);
            g.transform.localPosition = V(worn.lens) + new Vector3(0f, 0f, 0.012f);
            g.AddComponent<MeshFilter>().sharedMesh = NightLight.Quad();
            glowRenderer = g.AddComponent<MeshRenderer>();
            glowRenderer.sharedMaterial = NightLight.GlowMaterial();
            glowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            glowRenderer.receiveShadows = false;
            glowBlock = new MaterialPropertyBlock();
            glow = g.transform;
        }
        LampState(true, false);
    }

    // lit: it shines (a match or a candle may be out). down: the lantern is dropped and lies broken on the ground
    public void LampState(bool lit, bool down)
    {
        if (Lamp == LampKind.None) return;
        down &= Lamp == LampKind.Lantern;
        lit &= !down;
        if (lit != lampLit)
        {
            lampLit = lit;
            if (lit) Lit.Add(this); else Lit.Remove(this);
            item?.SetLit(lit);
        }
        if (down == lampDown || item == null) return;
        lampDown = down;
        gait.hold = down ? LampKind.None : Lamp;
        gait.handsBusy = down;
        item.SetBroken(down);
        if (down)
        {
            Vector3 f = new Vector3(forward.x, 0f, forward.z);
            f = f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
            downAt = position + f * 0.7f;
            // on its back, the door up
            downTurn = Quaternion.LookRotation(Vector3.up, f);
        }
    }

    // How far down the runner looks (degrees), for the torch and the headlamps' beams
    public float lookDown;

    // Where the lamp shines from and the way it points (a little down, as a headlamp is worn)
    public Vector3 LampPosition => item != null ? item.LightAt : lamp != null ? glow.position : position + Vector3.up * 1.7f;
    public Vector3 LampForward
    {
        get
        {
            if (item != null) return item.root.forward;
            Transform head = bones[TvHuman.Head];
            return Quaternion.AngleAxis(NightLamps.Of(Lamp).tilt + 6f, head.right) * head.forward;
        }
    }

    // The glow turned to the camera at `eye`: bright when the runner looks towards it, faint from the side, none from
    // behind; it grows a little with distance so a far lamp is still a dot of light
    public void FaceGlow(Vector3 eye)
    {
        if (!root.activeInHierarchy) return;
        if (item != null)
        {
            item.Face(eye, 0.6f, NightLamps.Flicker(Time.time, root.GetInstanceID() & 63));
            return;
        }
        if (glow == null) return;
        Vector3 to = eye - glow.position;
        float d = to.magnitude;
        if (d < 1e-3f) return;
        to /= d;
        float facing = Vector3.Dot(LampForward, to);
        float strength = Mathf.Clamp01((facing + 0.15f) / 0.75f);
        glowRenderer.enabled = strength > 0.02f && d > 0.6f;
        if (!glowRenderer.enabled) return;
        glow.rotation = Quaternion.LookRotation(-to, Vector3.up);
        float size = (0.1f + Mathf.Min(d, 250f) * 0.006f) * (0.5f + 0.5f * strength) * (Lamp == LampKind.Small ? 0.7f : 1f);
        Vector3 parentScale = glow.parent.lossyScale;
        glow.localScale = new Vector3(size / Mathf.Max(parentScale.x, 1e-4f), size / Mathf.Max(parentScale.y, 1e-4f), 1f);
        glowBlock.SetColor("_Color", new Color(1f, 0.97f, 0.88f, strength));
        glowRenderer.SetPropertyBlock(glowBlock);
    }

    // ---- Meshes, made once ----

    static void MakeShared()
    {
        TvPeopleMaterial.Ensure();
        if (peopleMaterial == null) peopleMaterial = TvPeopleMaterial.New();
        if (mapMesh != null) return;
        paintedMaterial = TvWorldView.NewMaterial(Color.white);   // the colours are in the meshes

        // The map: a sheet of paper with yellow open land, green thickets, brown contours and the purple course
        var b = new TvShapeBuilder(new TvRandom(5));
        b.Box(-0.085f, -0.002f, -0.11f, 0.085f, 0.002f, 0.11f, TvColor.Hex("#f6f4ec"));
        b.Box(-0.075f, 0.002f, -0.09f, -0.01f, 0.003f, -0.03f, TvColor.Hex("#f6c54a"));
        b.Box(0.015f, 0.002f, 0.0f, 0.07f, 0.003f, 0.08f, TvColor.Hex("#8cc96a"));
        b.Box(-0.07f, 0.002f, 0.05f, -0.03f, 0.003f, 0.09f, TvColor.Hex("#8cc96a"));
        b.Box(0.03f, 0.002f, -0.095f, 0.075f, 0.003f, -0.045f, TvColor.Hex("#f6c54a"));
        b.Box(-0.02f, 0.003f, -0.06f, -0.016f, 0.0035f, 0.04f, TvColor.Hex("#b06a2a"));
        b.Box(0.012f, 0.003f, -0.08f, 0.016f, 0.0035f, -0.01f, TvColor.Hex("#b06a2a"));
        b.Box(-0.004f, 0.0035f, -0.07f, 0.002f, 0.0042f, 0.06f, TvColor.Hex("#a8327c"));
        b.Box(-0.02f, 0.0035f, 0.05f, 0.02f, 0.0042f, 0.056f, TvColor.Hex("#a8327c"));
        mapMesh = TvWorldView.ToMesh(b.Done(), "Map");

        // A snowball (scaled down where it is used)
        b = new TvShapeBuilder(new TvRandom(7));
        b.Blob(1f, 1f, 1f, 1f, 0f, 0f, 0f, 0.08f, 1, false, TvColor.Hex("#eef2f8"));
        ballMesh = TvWorldView.ToMesh(b.Done(), "Snowball");
    }


    // Moves the runner (on the ground at x, z) by the distance it ran since the last frame and poses it.
    // ground: the ground's height there; unit: the punching unit; near: 0 far from the control, 1 at it.
    // slope: how much the ground rises per metre ahead (negative downhill); hop: 0..1 through a jump over a fallen trunk.
    public void Pose(float x, float ground, float z, float moved, Vector3 unit, float near, float dt = 0f, float slope = 0f, float hop = 0f, float hurdle = 0.4f)
    {
        gait.forward = V(forward);
        gait.tired = tired;
        gait.walk = walk;
        gait.readMode = readMode;
        gait.fall = fall; gait.sink = sink; gait.struggle = struggle; gait.pack = pack; gait.aim = aim; gait.throwT = throwT;
        gait.look = lookDown * Mathf.Deg2Rad;
        gait.Pose(x, ground, z, moved, V(unit), near, dt, slope, hop, hurdle);
        position = V(gait.position);
        // The figure's own object goes with the runner and the parts are placed from it: Unity measures from that object
        // which level of detail to draw. It used to stay at the corner of the map, so in a mass start nearly everybody
        // was drawn with the body made for far away, however close they ran (2026-12-28, Anders: ugly, no shorts)
        root.transform.localPosition = position;
        Pose(bones, TvHuman.Frames(gait.rig), position);
        for (int i = 0; i < 2; i++)
        {
            Grip(i, gait.mapGrip[i]);
            if (!ExtraModes.Night) continue;
            for (int k = 1; k < 4; k++) Grip(k * 2 + i, k == (int)gait.lampKind ? gait.lampGrip[i] : 0f);
        }
        map.localPosition = V(gait.mapPos) - position;
        map.localRotation = Quaternion.LookRotation(V(gait.mapFwd), V(gait.mapUp));
        if (ball.gameObject.activeSelf != gait.ballShown) ball.gameObject.SetActive(gait.ballShown);
        if (gait.ballShown) ball.localPosition = V(gait.ballPos) - position;
        if (item == null) return;
        if (lampDown)
        {
            // Left where it fell, while the runner moves about it
            item.root.localPosition = downAt - position + Vector3.up * 0.067f - downTurn * new Vector3(0f, -0.2f, 0f);
            item.root.localRotation = downTurn;
        }
        else
        {
            item.root.localPosition = V(gait.holdPos) - position;
            item.root.localRotation = Quaternion.LookRotation(V(gait.holdFwd), V(gait.holdUp));
        }
    }
}
