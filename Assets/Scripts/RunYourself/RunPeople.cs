using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

// The people of a town in the run-yourself game mode (sprint maps, 2026-11-20, Anders: people who watch, sit and walk
// with fun animations). TvWorldBuilderTown puts them out (TvWorld.people); those sitting on benches are part of the
// street and never move. Here, for the pieces round the runner only:
//  - watchers stand by the street, shifting their weight and looking about, some at their phones; when the runner
//    comes within 25 m they turn to follow, within 12 m they cheer with their arms up, clap or wave (children jump);
//  - walkers stroll back and forth along the street, their steps in time with the ground they cover.
// The bodies, faces and animations are TvCityShapes.Person / Animate (TV/TvPeople.cs).
// Nothing is moved further than 70 m from the runner. Each pose is one small shared mesh; a person is one renderer.
public class RunPeople : MonoBehaviour
{
    // 2026-11-26 (Anders: sprint still lagged, fewer or simpler people is fine): half the people, 16 looks instead
    // of 64 (a quarter of the bodies to make), moving only within 50 m (far ones a third of the frames), and
    // nobody drawn further than 110 m away.
    const float AnimateReach = 50f, TurnReach = 25f, CheerReach = 12f, NearEveryFrame = 25f, DrawReach = 110f;
    const int Looks = 16;
    int frameNo;

    Material material;
    bool shadows;
    readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();
    readonly Dictionary<long, List<Person>> byPiece = new Dictionary<long, List<Person>>();
    Vector3 player;
    bool hasPlayer;

    class Person
    {
        public Transform t;
        public MeshFilter filter;
        public TvWorld world;
        public Vector3 home;            // in the piece's metres
        public Vector3 at;              // where in the scene (pieces never move)
        public MeshRenderer renderer;
        public float ground;            // the ground's height at home
        public int index;
        public float yaw, len, phase, turned;
        public int kind, look, shown = -1;
        public int level = 2;           // of detail: 0 close by, 1, 2 far away (Levels)
        public float hitAt = -100f;     // when a snowball hit them (Time.time)
        public Vector3 hitHome;         // where they stood when hit (a walker stops there)
        public float hitWalked;         // a walker: how far along its walk it was when hit
        public bool resume;             // a walker hit: goes on walking from where it stopped
        public bool booer;              // hit by your ball: boos at you from now on instead of cheering
        public float booAt = -100f;     // when the last "Bu!" was heard
    }

    // ---- Snowballs (2026-12-18, Anders: throw snowballs at the town's people; they say "aj" and get cross) ----
    const float UpsetSeconds = 5f, FlinchSeconds = 0.7f;
    const float WalkPace = 1.3f;   // metres a second
    const float BooEvery = 2.6f;   // seconds between one person's "Bu!"
    // A "Bu!" heard: distance (m), child, man, the person's voice. Set by the session (its sounds)
    public Action<float, bool, bool, int> Booing;

    // The person's own voice (2026-12-18, Anders: a random voice for each person, but always the same one for that
    // person): a fixed number from who they are, the sounds pick the clip and pitch from it
    static int VoiceOf(Person p) => (p.index * 7919 + p.look * 104729 + Mathf.RoundToInt(p.home.x * 13f) * 31 + Mathf.RoundToInt(p.home.z * 17f)) & 0x7fffffff;

    // A ball that flew from a to b (scene): the first person it hits, if any; where (scene) and whether a child
    public bool HitBy(Vector3 a, Vector3 b, out Vector3 where, out bool child, out bool man, out int voice)
    {
        where = Vector3.zero;
        voice = 0;
        child = man = false;
        Vector3 ab = b - a;
        foreach (List<Person> list in byPiece.Values)
        {
            foreach (Person p in list)
            {
                if (p.t == null || !p.renderer.enabled) continue;
                Vector3 feet = p.t.position;
                if ((feet - b).sqrMagnitude > 900f) continue;
                bool small = p.kind == 2;
                Vector3 body = feet + Vector3.up * (small ? 0.65f : 1.1f);
                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(body - a, ab) / ab.sqrMagnitude) : 0f;
                Vector3 q = a + ab * t - body;
                if (new Vector2(q.x, q.z).magnitude > (small ? 0.35f : 0.45f) || q.y < (small ? -0.65f : -1.1f) || q.y > (small ? 0.5f : 0.7f)) continue;
                if (Time.time - p.hitAt > FlinchSeconds)
                {
                    p.hitHome = new Vector3(p.t.localPosition.x, 0f, p.t.localPosition.z);
                    p.hitWalked = Time.time * WalkPace + p.phase;
                    p.resume = p.kind == 1;
                }
                p.hitAt = Time.time;
                // (2026-12-18, Anders: one you hit never cheers for you again; it boos, hands to its mouth. Only the
                // thrower's own game knows of the hit, so other runners still get cheered)
                p.booer = true;
                where = body;
                child = small;
                man = (p.look & 1) == 0;
                voice = VoiceOf(p);
                return true;
            }
        }
        return false;
    }

    // Hit: a flinch (a shake, ducking a little), then cross: turned to the runner, shaking a fist
    void Upset(Person p, float time, float dx, float dz)
    {
        float since = time - p.hitAt;
        Vector3 at = p.kind == 1 ? p.hitHome : p.home;
        if (since < FlinchSeconds)
        {
            Show(p, TvCityShapes.Act.Idle, 0);
            Place(p, at, p.turned + Mathf.Sin(since * 45f) * 0.3f * (1f - since / FlinchSeconds), -0.06f);
            return;
        }
        float want = Mathf.Atan2(-dx, -dz);
        p.turned = Mathf.LerpAngle(p.turned * Mathf.Rad2Deg, want * Mathf.Rad2Deg, Mathf.Clamp01(Time.deltaTime * 6f)) * Mathf.Deg2Rad;
        // Shakes a fist at the runner (2026-12-18, Anders: "hytta med näven"; children too: their stamping looked like
        // cheering)
        Show(p, TvCityShapes.Act.Fist, Frame(time * (p.kind == 2 ? 2.8f : 2.2f) + p.phase));
        Place(p, at, p.turned, 0f);
    }

    public void Init(bool shadows)
    {
        // Their own material (2026-12-23, TvPeople.shader; no snow on it, 2026-12-18, Anders: snow lay on the people's
        // heads and knees), with the world's fog
        if (material == null) material = TvPeopleMaterial.New(12f);
        this.shadows = shadows;
    }

    public void SetFog(float start, float end)
    {
        material.SetFloat("_FogStart", start);
        material.SetFloat("_FogEnd", end);
    }

    public void SetPlayer(Vector3 scene)
    {
        player = scene;
        hasPlayer = true;
    }

    // One mesh per person look, animation and frame, made when first needed. The body (TvCityShapes.Person) is put
    // together on a background thread and only a few are handed to the graphics card a frame (2026-11-26: made on the
    // main thread, a street full of new people cost 50-150 ms a frame on sprint maps); until a pose is ready the
    // person keeps the one shown.
    // (2026-11-26: the corners are also put in Unity's order on the background thread, and the hand-over stops after
    // 2 ms a frame; up to 139 ms a frame went to people on sprint maps)
    readonly ConcurrentDictionary<int, TvPeopleMaterial.Arrays> made = new ConcurrentDictionary<int, TvPeopleMaterial.Arrays>();
    readonly System.Diagnostics.Stopwatch uploadWatch = new System.Diagnostics.Stopwatch();
    readonly HashSet<int> asked = new HashSet<int>();
    int uploadsLeft;
    const int UploadsPerFrame = 6;

    // (2026-12-23) Each in three levels of detail: close by, a little further off and far away
    static readonly int[] Levels = { TvHuman.Town, TvHuman.Mid, TvHuman.Far };
    static readonly float[] LevelReach = { 9f, 26f };

    static int KeyOf(TvCityShapes.Act act, int frame, int look, bool child, int level) =>
        ((((int)act * TvCityShapes.Frames + frame) * Looks + look) * 2 + (child ? 1 : 0)) * Levels.Length + level;

    Mesh MeshFor(TvCityShapes.Act act, int frame, int look, bool child, int level)
    {
        int key = KeyOf(act, frame, look, child, level);
        if (meshes.TryGetValue(key, out Mesh mesh)) return mesh;
        if (made.TryGetValue(key, out TvPeopleMaterial.Arrays shape))
        {
            if (uploadsLeft <= 0 || uploadWatch.ElapsedTicks > 2 * System.Diagnostics.Stopwatch.Frequency / 1000) return null;
            uploadsLeft--;
            made.TryRemove(key, out _);
            mesh = TvPeopleMaterial.ToMesh(shape, "Person");
            mesh.UploadMeshData(true);
            meshes[key] = mesh;
            return mesh;
        }
        Ask(act, frame, look, child, level, key);
        return null;
    }

    void Ask(TvCityShapes.Act act, int frame, int look, bool child, int level, int key)
    {
        if (!asked.Add(key)) return;
        Task.Run(() =>
        {
            try
            {
                made[key] = new TvPeopleMaterial.Arrays(TvCityShapes.Person(new TvRandom(look * 13 + 5), look, child, TvCityShapes.Animate(act, frame, look), Levels[level]));
            }
            catch (Exception e) { Debug.LogWarning("RunPeople: " + e.Message); }
        });
    }

    // All the frames of the poses a person may take, asked for ahead (when the person is put out) as they look from
    // far; the nearer levels are made when somebody comes that near
    void AskAhead(Person p)
    {
        bool child = p.kind == 2;
        var acts = p.kind == 1 ? new[] { TvCityShapes.Act.Walk }
            : child ? new[] { TvCityShapes.Act.Idle, TvCityShapes.Act.Jump }
            : new[] { TvCityShapes.Act.Idle, p.look % 4 == 3 ? TvCityShapes.Act.Phone : TvCityShapes.Act.Idle,
                      p.look % 3 == 0 ? TvCityShapes.Act.Cheer : p.look % 3 == 1 ? TvCityShapes.Act.Clap : TvCityShapes.Act.Wave };
        foreach (TvCityShapes.Act act in acts)
            for (int f = 0; f < TvCityShapes.Frames; f++)
            {
                int key = KeyOf(act, f, p.look, child, Levels.Length - 1);
                if (!meshes.ContainsKey(key)) Ask(act, f, p.look, child, Levels.Length - 1, key);
            }
    }

    public void Spawn(long key, Transform root, TvWorld world)
    {
        if (byPiece.ContainsKey(key) || root == null) return;
        var list = new List<Person>();
        List<float> d = world.people;
        for (int i = 0, n = 0; i + 5 < d.Count; i += 6, n++)
        {
            if ((n & 1) == 1) continue;   // every second person only
            var person = new Person
            {
                world = world,
                home = new Vector3(d[i], 0f, d[i + 1]),
                yaw = d[i + 2],
                kind = (int)d[i + 3],
                look = (int)d[i + 4] % Looks,
                len = d[i + 5],
                phase = (float)((i * 0.61803) % 1.0) * 10f,
                index = n
            };
            person.ground = world.HeightAt(person.home.x, person.home.z);
            person.at = root.TransformPoint(person.home);
            person.turned = person.yaw;
            var go = new GameObject("Person");
            go.transform.SetParent(root, false);
            person.t = go.transform;
            person.filter = go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = shadows;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            person.renderer = r;
            AskAhead(person);
            Show(person, person.kind == 1 ? TvCityShapes.Act.Walk : TvCityShapes.Act.Idle, 0);
            Place(person, person.home, person.yaw, 0f);
            list.Add(person);
        }
        byPiece[key] = list;
    }

    public void Despawn(long key)
    {
        if (!byPiece.TryGetValue(key, out List<Person> list)) return;
        foreach (Person p in list) if (p.t != null) Destroy(p.t.gameObject);
        byPiece.Remove(key);
    }

    void Show(Person p, TvCityShapes.Act act, int frame)
    {
        int shown = ((int)act * TvCityShapes.Frames + frame) * Levels.Length + p.level;
        if (p.shown == shown) return;
        // The level for the distance or, until that is made, a simpler one of the same pose
        Mesh mesh = null;
        int level = p.level;
        for (; level < Levels.Length && mesh == null; level++) mesh = MeshFor(act, frame, p.look, p.kind == 2, level);
        if (mesh == null) return;     // not made yet: the pose shown stays (none at first: not drawn)
        p.shown = shown - p.level + level - 1;
        p.filter.sharedMesh = mesh;
    }

    // The level of detail at a distance (squared); a little further out than in, so nobody flickers at the border
    static int LevelAt(int now, float d2)
    {
        for (int k = 0; k < LevelReach.Length; k++)
        {
            float r = LevelReach[k] * (now <= k ? 1.12f : 1f);
            if (d2 < r * r) return k;
        }
        return LevelReach.Length;
    }

    static int Frame(float cycles) => ((int)(cycles * TvCityShapes.Frames) % TvCityShapes.Frames + TvCityShapes.Frames) % TvCityShapes.Frames;

    void Place(Person p, Vector3 at, float yaw, float lift)
    {
        float y = (p.kind == 1 ? p.world.HeightAt(at.x, at.z) : p.ground) + lift;
        p.t.localPosition = new Vector3(at.x, y, at.z);
        p.t.localRotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);
    }

    void Update()
    {
        uploadsLeft = UploadsPerFrame;
        uploadWatch.Restart();
        if (!hasPlayer) return;
        float time = Time.time, dt = Time.deltaTime;
        frameNo++;
        bool drawCheck = frameNo % 10 == 0;
        foreach (List<Person> list in byPiece.Values)
        {
            foreach (Person p in list)
            {
                if (p.t == null) continue;
                Vector3 at = p.at;
                float dx = player.x - at.x, dz = player.z - at.z, d2 = dx * dx + dz * dz;
                if (drawCheck)
                {
                    bool draw = d2 < DrawReach * DrawReach;
                    if (p.renderer.enabled != draw) p.renderer.enabled = draw;
                }
                p.level = LevelAt(p.level, d2);
                if (time - p.hitAt < UpsetSeconds) { Upset(p, time, dx, dz); continue; }
                // A walker goes on from where it stood (2026-12-18, Anders: it jumped to where it would have been)
                if (p.resume) { p.resume = false; p.phase = p.hitWalked - time * WalkPace; }
                if (d2 > AnimateReach * AnimateReach) continue;
                // Not in the picture (behind the runner, or beside it): nobody sees them move (2026-11-26)
                if (!p.renderer.isVisible && p.shown >= 0) continue;
                // Far ones move a third of the frames (each on its own frame, so the work is spread out)
                if (d2 > NearEveryFrame * NearEveryFrame && (frameNo + p.index) % 3 != 0) continue;
                if (p.kind == 1) Walk(p, time);
                else Watch(p, time, dt * (d2 > NearEveryFrame * NearEveryFrame ? 3f : 1f), dx, dz, d2);
            }
        }
    }

    // Standing by the street: looking about (or at a phone); turning to follow the runner within 25 m; cheering,
    // clapping or waving within 12 m (each by their own look); children jump up and down
    void Watch(Person p, float time, float dt, float dx, float dz, float d2)
    {
        float want = p.yaw + Mathf.Sin(time * 0.4f + p.phase) * 0.25f;
        if (d2 < TurnReach * TurnReach) want = Mathf.Atan2(-dx, -dz);
        p.turned = Mathf.LerpAngle(p.turned * Mathf.Rad2Deg, want * Mathf.Rad2Deg, Mathf.Clamp01(dt * 4f)) * Mathf.Deg2Rad;
        bool close = d2 < CheerReach * CheerReach;
        float lift = 0f;
        if (close && p.booer)
        {
            // Cupped hands, leaning into a long "Bu!" (the pose sways slowly)
            Show(p, TvCityShapes.Act.Boo, Frame(time * 0.5f + p.phase));
            if (time - p.booAt > BooEvery)
            {
                p.booAt = time + UnityEngine.Random.Range(0f, 0.8f);
                Booing?.Invoke(Mathf.Sqrt(d2), p.kind == 2, (p.look & 1) == 0, VoiceOf(p));
            }
        }
        else if (!close)
        {
            // A slow loop of about five seconds
            Show(p, p.look % 4 == 3 && p.kind != 2 ? TvCityShapes.Act.Phone : TvCityShapes.Act.Idle, Frame(time * 0.2f + p.phase));
        }
        else if (p.kind == 2)
        {
            float cyc = time * 1.4f + p.phase;
            Show(p, TvCityShapes.Act.Jump, Frame(cyc));
            lift = 0.3f * Mathf.Max(0f, Mathf.Cos(cyc * 2f * Mathf.PI));
        }
        else
        {
            switch (p.look % 3)
            {
                case 0:
                    float cyc = time * 1.2f + p.phase;
                    Show(p, TvCityShapes.Act.Cheer, Frame(cyc));
                    lift = Mathf.Abs(Mathf.Sin(cyc * 2f * Mathf.PI)) * 0.07f;
                    break;
                case 1: Show(p, TvCityShapes.Act.Clap, Frame(time * 1.1f + p.phase)); break;
                default: Show(p, TvCityShapes.Act.Wave, Frame(time * 1.0f + p.phase)); break;
            }
        }
        Place(p, p.home, p.turned, lift);
    }

    // Back and forth along the street at an easy pace, the steps in time with the ground covered
    void Walk(Person p, float time)
    {
        const float Stride = 1.35f;   // metres a full step cycle (two steps)
        float len = Mathf.Max(1f, p.len), walked = time * WalkPace + p.phase, cycle = walked % (2f * len);
        bool back = cycle > len;
        float s = (back ? 2f * len - cycle : cycle) - len / 2f;
        // Facing: local -z along the street, the other way on the way back
        float fx = -Mathf.Sin(p.yaw), fz = -Mathf.Cos(p.yaw);
        Vector3 at = p.home + new Vector3(fx, 0f, fz) * s;
        Show(p, TvCityShapes.Act.Walk, Frame(walked / Stride));
        Place(p, at, back ? p.yaw + Mathf.PI : p.yaw, 0f);
    }

    void OnDestroy()
    {
        foreach (Mesh m in meshes.Values) if (m != null) Destroy(m);
        meshes.Clear();
        if (material != null) Destroy(material);
    }

    // ---- The grain of a town's streets (repeated every 5 m by the shader) ----

    static Texture2D cobbles, asphalt;

    // Rounded stones about 20 cm across with dark joints between them
    public static Texture2D Cobbles()
    {
        if (cobbles != null) return cobbles;
        const int Size = 256, Cells = 26;
        var random = new System.Random(11);
        var px = new float[Cells * Cells];
        var pz = new float[Cells * Cells];
        var tone = new float[Cells * Cells];
        for (int i = 0; i < px.Length; i++)
        {
            px[i] = (float)random.NextDouble() * 0.7f + 0.15f;
            pz[i] = (float)random.NextDouble() * 0.7f + 0.15f;
            tone[i] = 0.8f + 0.2f * (float)random.NextDouble();
        }
        var pixels = new Color32[Size * Size];
        float scale = Cells / (float)Size;
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float gx = x * scale, gy = y * scale;
                int cx = (int)gx, cy = (int)gy;
                float best = 9f, second = 9f;
                int which = 0;
                for (int oy = -1; oy <= 1; oy++)
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int nx = cx + ox, ny = cy + oy, wx = (nx + Cells) % Cells, wy = (ny + Cells) % Cells, k = wy * Cells + wx;
                        float ddx = nx + px[k] - gx, ddy = ny + pz[k] - gy, d = ddx * ddx + ddy * ddy;
                        if (d < best) { second = best; best = d; which = k; }
                        else if (d < second) second = d;
                    }
                float edge = Mathf.Sqrt(second) - Mathf.Sqrt(best);
                float stone = tone[which] * (1f - 0.18f * Mathf.Sqrt(best));
                float joint = Mathf.Clamp01((edge - 0.05f) / 0.11f);
                float v = Mathf.Lerp(0.5f, stone, joint * joint * (3f - 2f * joint)) + ((float)random.NextDouble() - 0.5f) * 0.05f;
                byte b = (byte)Mathf.Clamp(v * 255f, 0f, 255f);
                pixels[y * Size + x] = new Color32(b, b, b, 255);
            }
        }
        cobbles = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "Town cobbles", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        cobbles.SetPixels32(pixels);
        cobbles.Apply(true, true);
        return cobbles;
    }

    // Fine stones in tar, with a few lighter specks
    public static Texture2D Asphalt()
    {
        if (asphalt != null) return asphalt;
        const int Size = 256;
        var random = new System.Random(23);
        var pixels = new Color32[Size * Size];
        for (int i = 0; i < pixels.Length; i++)
        {
            float v = 0.82f + 0.12f * (float)random.NextDouble();
            if (random.NextDouble() < 0.04) v = 1f;
            byte b = (byte)(v * 255f);
            pixels[i] = new Color32(b, b, b, 255);
        }
        asphalt = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "Town asphalt", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
        asphalt.SetPixels32(pixels);
        asphalt.Apply(true, true);
        return asphalt;
    }
}
