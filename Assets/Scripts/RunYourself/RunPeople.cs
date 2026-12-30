using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

// The people of a town in the run-yourself game mode (sprint maps, 2026-11-20, Anders: people who watch, sit and walk
// with fun animations). TvWorldBuilderTown puts them out (TvWorld.people).
// Here, for the pieces round the runner only:
//  - watchers stand by the street, shifting their weight and looking about, some at their phones; when the runner
//    comes within 25 m they turn to follow, within 12 m they cheer with their arms up, clap or wave (children jump);
//  - sitters (kind 3) rest on the benches, looking about and at the runner;
//  - walkers stroll back and forth along the street, their steps in time with the ground they cover.
// The bodies, faces and animations are TvCityShapes.Person / Animate (TV/TvPeople.cs).
// Nothing is moved further than 70 m from the runner. Each pose is one small shared mesh; a person is one renderer.
public class RunPeople : MonoBehaviour
{
    // 2026-11-26 (Anders: sprint still lagged, fewer or simpler people is fine): half the people, 16 looks instead
    // of 64 (a quarter of the bodies to make), moving only within 50 m (far ones a third of the frames), and
    // nobody drawn further than 110 m away.
    // Whether a place is hidden behind a house (RunWorld): one standing there is not drawn, nor moved
    public Func<Vector3, bool> Behind;

    const float AnimateReach = 50f, TurnReach = 25f, CheerReach = 12f, FilmReach = 17f, NearEveryFrame = 25f, DrawReach = 110f;
    const int Looks = 16;
    int frameNo;

    Material material;
    bool shadows;
    // Whether they throw shadows of their own (when the world's standing shadows cost nothing for each picture, RunShade)
    public bool Throwing;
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
        public int kind, look, shown = -1;   // kind: 0 watcher, 1 walker, 2 child, 3 sitting on a bench
        public int level = 2;           // of detail: 0 close by, 1, 2 far away (Levels)
        public float hitAt = -100f;     // when a snowball hit them (Time.time)
        public Vector3 hitHome;         // where they stood when hit (a walker stops there)
        public float hitWalked;         // a walker: how far along its walk it was when hit
        public bool resume;             // a walker hit: goes on walking from where it stopped
        public bool booer;              // hit by your ball: boos at you from now on instead of cheering
        public float booAt = -100f;     // when the last "Bu!" was heard
        public Live live;               // near the runner: moves smoothly (below)
        public bool behind;             // a house stands in front (Behind)
        public float face;              // how far the head is turned to the runner (radians)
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
                bool sits = p.kind == 3;
                Vector3 body = feet + Vector3.up * (small ? 0.65f : sits ? 0.8f : 1.1f);
                float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(body - a, ab) / ab.sqrMagnitude) : 0f;
                Vector3 q = a + ab * t - body;
                if (new Vector2(q.x, q.z).magnitude > (small ? 0.35f : 0.45f) || q.y < (small ? -0.65f : sits ? -0.8f : -1.1f) || q.y > (small ? 0.5f : 0.7f)) continue;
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
            Show(p, p.kind == 3 ? TvCityShapes.Act.Sit : TvCityShapes.Act.Idle, p.phase);
            Place(p, at, p.turned + Mathf.Sin(since * 45f) * 0.3f * (1f - since / FlinchSeconds), p.kind == 3 ? 0f : -0.06f);
            return;
        }
        if (p.kind == 3)
        {
            // Stays on the bench
            Show(p, TvCityShapes.Act.SitFist, time * 2.2f + p.phase);
            Place(p, at, p.yaw, 0f);
            return;
        }
        float want = Mathf.Atan2(-dx, -dz);
        p.turned = Mathf.LerpAngle(p.turned * Mathf.Rad2Deg, want * Mathf.Rad2Deg, Mathf.Clamp01(Time.deltaTime * 6f)) * Mathf.Deg2Rad;
        // Shakes a fist at the runner (2026-12-18, Anders: "hytta med näven"; children too: their stamping looked like
        // cheering)
        Show(p, TvCityShapes.Act.Fist, time * (p.kind == 2 ? 2.8f : 2.2f) + p.phase);
        Place(p, at, p.turned, 0f);
    }

    TvCityShapes.Season season = TvCityShapes.Season.Summer;

    // winter: the season of the race (2026-12-26, Anders: winter jackets when it is winter, summer clothes and hats
    // when it is summer)
    public void Init(bool shadows, bool winter)
    {
        season = winter ? TvCityShapes.Season.Winter : TvCityShapes.Season.Summer;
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
                made[key] = new TvPeopleMaterial.Arrays(TvCityShapes.Person(new TvRandom(look * 13 + 5), look, child, TvCityShapes.Animate(act, frame, look), Levels[level], season));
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
            : p.kind == 3 ? new[] { TvCityShapes.Act.Sit }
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
        for (int i = 0, n = 0; i + 5 < d.Count; i += 6)
        {
            bool sits = (int)d[i + 3] == 3;
            if (!sits && (n++ & 1) == 1) continue;   // every second person only (all those on benches)
            var person = new Person
            {
                world = world,
                home = new Vector3(d[i], 0f, d[i + 1]),
                yaw = d[i + 2],
                kind = (int)d[i + 3],
                look = (int)d[i + 4] % Looks,
                len = d[i + 5],
                phase = (float)((i * 0.61803) % 1.0) * 10f,
                index = i / 6
            };
            person.ground = sits ? person.len : world.HeightAt(person.home.x, person.home.z);
            person.at = root.TransformPoint(person.home);
            person.turned = person.yaw;
            var go = new GameObject("Person");
            go.transform.SetParent(root, false);
            person.t = go.transform;
            person.filter = go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = Throwing ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.receiveShadows = shadows;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            person.renderer = r;
            AskAhead(person);
            Show(person, person.kind == 1 ? TvCityShapes.Act.Walk : sits ? TvCityShapes.Act.Sit : TvCityShapes.Act.Idle, 0f);
            Place(person, person.home, person.yaw, 0f);
            list.Add(person);
        }
        byPiece[key] = list;
    }

    public void Despawn(long key)
    {
        if (!byPiece.TryGetValue(key, out List<Person> list)) return;
        foreach (Person p in list)
        {
            Release(p);
            if (p.t != null) Destroy(p.t.gameObject);
        }
        byPiece.Remove(key);
    }

    void Show(Person p, TvCityShapes.Act act, float cycles)
    {
        if (p.live != null) { Move(p.live, p, act, cycles); return; }
        int frame = Frame(cycles);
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

    // ---- The ones nearest the runner move smoothly (2026-12-23, Anders: clapping, waving and filming looked odd) ----
    // Eight still pictures a loop are fine from afar but jerky close by. The nearest few are bodies on bones instead, as
    // the runners are: posed every frame, going softly from one thing they do to the next, never quite repeating a loop.

    const int MostLive = 12;
    const float LiveReach = 20f, LiveLeave = 24f;    // metres: becomes one within, stops being one beyond
    const float Blend = 0.4f;                        // seconds from one act to the next

    // A look's body on bones, shared by everyone with that look
    class Model
    {
        public TvHuman.Body body;
        public volatile bool ready;     // the slow part, done on a background thread
        public Mesh near, mid;
        public Matrix4x4[] bind;
    }

    class Live
    {
        public GameObject root;
        public readonly Transform[] bones = new Transform[TvHuman.BoneCount];
        public SkinnedMeshRenderer skin;
        public Model model;
        public Transform thing;         // the phone or flag in the hand
        public MeshFilter thingMesh;
        public TvHuman.Rig from, rig;   // the pose it left, and the one shown
        public TvCityShapes.Act act;
        public float since;             // when it began this act
        public bool begun, holds, phone;
        public Vector3 heldFrom, held;
        public Quaternion heldTurnFrom, heldTurn;
    }

    readonly Dictionary<int, Model> models = new Dictionary<int, Model>();
    readonly Stack<Live> spare = new Stack<Live>();
    readonly List<Person> nearest = new List<Person>();
    readonly List<Person> alive = new List<Person>();
    Mesh phoneMesh, flagMesh;

    static bool Seen(Person p) => p.live != null ? p.live.skin.isVisible : p.renderer.isVisible;

    float Far2(Person p)
    {
        Vector3 at = p.t.position;
        float dx = player.x - at.x, dz = player.z - at.z;
        return dx * dx + dz * dz;
    }

    void ChooseLive()
    {
        for (int i = alive.Count - 1; i >= 0; i--)
        {
            Person p = alive[i];
            if (p.t == null || p.live == null) { alive.RemoveAt(i); continue; }
            if (Far2(p) > LiveLeave * LiveLeave) Release(p);
        }
        nearest.Clear();
        foreach (List<Person> list in byPiece.Values)
            foreach (Person p in list)
                if (p.live == null && p.t != null && p.shown >= 0 && Far2(p) < LiveReach * LiveReach) nearest.Add(p);
        if (nearest.Count == 0) return;
        nearest.Sort((a, b) => Far2(a).CompareTo(Far2(b)));
        foreach (Person p in nearest)
        {
            if (alive.Count >= MostLive)
            {
                // Full: takes the place of the furthest one, when clearly nearer
                Person last = alive[0];
                foreach (Person q in alive) if (Far2(q) > Far2(last)) last = q;
                if (Far2(p) > Far2(last) * 0.6f) return;
                Release(last);
            }
            Model m = ModelOf(p);
            if (m == null) continue;    // being made
            Enliven(p, m);
            return;                     // one at a time
        }
    }

    Model ModelOf(Person p)
    {
        bool child = p.kind == 2;
        bool sits = p.kind == 3;
        int key = p.look * 4 + (sits ? 2 : 0) + (child ? 1 : 0), look = p.look;
        if (!models.TryGetValue(key, out Model m))
        {
            models[key] = m = new Model();
            Model making = m;
            Task.Run(() =>
            {
                try
                {
                    making.body = TvCityShapes.TownBody(look, child, sits, season);
                    making.body.Skin(Levels[0]);
                    making.body.Skin(Levels[1]);
                    making.ready = true;
                }
                catch (Exception e) { Debug.LogWarning("RunPeople: " + e.Message); }
            });
        }
        if (!m.ready) return null;
        if (m.near == null)
        {
            m.bind = new Matrix4x4[TvHuman.BoneCount];
            for (int b = 0; b < m.bind.Length; b++)
            {
                TvHuman.Frame f = m.body.restFrames[b];
                m.bind[b] = Matrix4x4.TRS(V(f.o), Turn(f), Vector3.one).inverse;
            }
            m.near = TvPeopleMaterial.Skinned(m.body, Levels[0], m.bind);
            m.mid = TvPeopleMaterial.Skinned(m.body, Levels[1], m.bind);
        }
        return m;
    }

    static Vector3 V(V3 v) => new Vector3(v.x, v.y, v.z);
    static Quaternion Turn(TvHuman.Frame f) => Quaternion.LookRotation(V(f.z), V(f.y));

    Live NewLive()
    {
        var l = new Live { root = new GameObject("Live person") };
        for (int b = 0; b < l.bones.Length; b++)
        {
            l.bones[b] = new GameObject("Bone " + b).transform;
            l.bones[b].SetParent(l.root.transform, false);
        }
        var body = new GameObject("Body");
        body.transform.SetParent(l.root.transform, false);
        l.skin = body.AddComponent<SkinnedMeshRenderer>();
        l.skin.bones = l.bones;
        l.skin.rootBone = l.bones[TvHuman.Pelvis];
        l.skin.localBounds = new Bounds(Vector3.zero, new Vector3(2.4f, 2.6f, 2.4f));
        l.skin.quality = SkinQuality.Bone2;
        Plain(l.skin);
        if (phoneMesh == null)
        {
            phoneMesh = ThingMesh(true);
            flagMesh = ThingMesh(false);
        }
        var thing = new GameObject("Held");
        l.thing = thing.transform;
        l.thing.SetParent(l.root.transform, false);
        l.thingMesh = thing.AddComponent<MeshFilter>();
        Plain(thing.AddComponent<MeshRenderer>());
        return l;
    }

    Mesh ThingMesh(bool phone)
    {
        var none = new TvPeopleShape { positions = new float[0], normals = new float[0], colors = new byte[0], uvs = new float[0], tints = new float[0], triangles = new int[0] };
        Mesh mesh = TvPeopleMaterial.ToMesh(new TvPeopleMaterial.Arrays(none.With(TvCityShapes.HeldShape(new TvRandom(3), phone, false))), phone ? "Phone" : "Flag");
        mesh.UploadMeshData(true);
        return mesh;
    }

    void Plain(Renderer r)
    {
        r.sharedMaterial = material;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = shadows;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
    }

    void Enliven(Person p, Model m)
    {
        Live l = spare.Count > 0 ? spare.Pop() : NewLive();
        l.model = m;
        l.root.layer = p.t.gameObject.layer;
        l.root.transform.SetParent(p.t, false);
        l.root.transform.localPosition = Vector3.zero;
        l.root.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // the town's shapes face -z
        l.skin.sharedMesh = p.level == 0 ? m.near : m.mid;
        l.begun = l.holds = false;
        l.thing.gameObject.SetActive(false);
        // It starts in the pose that was shown
        int shown = p.shown / Levels.Length;
        var act = (TvCityShapes.Act)(shown / TvCityShapes.Frames);
        p.live = l;
        p.face = 0f;
        Move(l, p, act, shown % TvCityShapes.Frames / (float)TvCityShapes.Frames);
        l.root.SetActive(true);
        p.renderer.forceRenderingOff = true;
        l.skin.forceRenderingOff = p.behind;
        alive.Add(p);
    }

    // The world is being closed: nothing can be hung under this object any more
    bool closing;
    public void Closing() { closing = true; }

    void Release(Person p)
    {
        if (p.live == null) return;
        Live l = p.live;
        p.live = null;
        alive.Remove(p);
        if (p.t != null) p.renderer.forceRenderingOff = p.behind;
        if (l.root == null || closing) return;     // went with its piece of the world, or the whole world is on its way out
        l.root.SetActive(false);
        l.root.transform.SetParent(transform, false);
        spare.Push(l);
    }

    // One frame of a live person: the act's pose now, on the way from the last act's
    void Move(Live l, Person p, TvCityShapes.Act act, float cycles)
    {
        float time = Time.time;
        Mesh mesh = p.level == 0 ? l.model.near : l.model.mid;
        if (l.skin.sharedMesh != mesh) l.skin.sharedMesh = mesh;
        if (!l.begun || act != l.act)
        {
            l.from = l.begun ? l.rig : null;
            l.heldFrom = l.held;
            l.heldTurnFrom = l.heldTurn;
            l.act = act;
            l.since = time;
        }
        TvCityShapes.Joints j = TvCityShapes.Move(act, cycles, p.look, time + p.phase + 1f);
        // The head follows the runner, as far as a neck turns
        if (act != TvCityShapes.Act.Phone)
        {
            Vector3 at = p.t.position;
            float dx = player.x - at.x, dz = player.z - at.z, off = Mathf.DeltaAngle(p.turned * Mathf.Rad2Deg, Mathf.Atan2(-dx, -dz) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            float want = dx * dx + dz * dz < 14f * 14f && Mathf.Abs(off) < 1.9f ? Mathf.Clamp(off, -0.95f, 0.95f) : 0f;
            p.face = Mathf.Lerp(p.face, want, Mathf.Clamp01(Time.deltaTime * 5f));
            j.headYaw = Mathf.Lerp(j.headYaw, p.face, Mathf.Clamp01(Mathf.Abs(p.face) * 3f));
        }
        TvHuman.Rig rig = TvCityShapes.TownRig(l.model.body, j);
        float k = l.from == null ? 1f : Mathf.Clamp01((time - l.since) / Blend);
        k = k * k * (3f - 2f * k);
        if (k < 1f) rig = TvCityShapes.Between(l.from, rig, k);
        else l.from = null;
        l.rig = rig;
        l.begun = true;
        TvHuman.Frame[] frames = TvHuman.Frames(rig);
        for (int b = 0; b < frames.Length; b++)
        {
            l.bones[b].localPosition = V(frames[b].o);
            l.bones[b].localRotation = Turn(frames[b]);
        }

        bool holds = j.phone || j.flag;
        if (l.holds != holds) l.thing.gameObject.SetActive(holds);
        if (holds)
        {
            Mesh thing = j.phone ? phoneMesh : flagMesh;
            if (l.thingMesh.sharedMesh != thing) l.thingMesh.sharedMesh = thing;
            TvHuman.Frame f = TvCityShapes.HeldAt(rig, j);
            Vector3 at = V(f.o);
            Quaternion turn = Turn(f);
            if (j.film) turn *= Quaternion.Euler(0f, 0f, 90f);       // held lying down to film
            if (k < 1f && l.holds && l.phone == j.phone)
            {
                at = Vector3.Lerp(l.heldFrom, at, k);
                turn = Quaternion.Slerp(l.heldTurnFrom, turn, k);
            }
            l.held = at;
            l.heldTurn = turn;
            l.phone = j.phone;
            l.thing.localPosition = at;
            l.thing.localRotation = turn;
        }
        l.holds = holds;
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
        if (frameNo % 6 == 0) ChooseLive();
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
                // (not the walkers: they walk out from behind a house by themselves)
                if (Behind != null && p.kind != 1 && (frameNo + p.index) % 4 == 0 && d2 < DrawReach * DrawReach)
                {
                    p.behind = Behind(p.t.position);
                    if (p.live != null) p.live.skin.forceRenderingOff = p.behind;
                    else p.renderer.forceRenderingOff = p.behind;
                }
                p.level = LevelAt(p.level, d2);
                if (time - p.hitAt < UpsetSeconds) { Upset(p, time, dx, dz); continue; }
                // A walker goes on from where it stood (2026-12-18, Anders: it jumped to where it would have been)
                if (p.resume) { p.resume = false; p.phase = p.hitWalked - time * WalkPace; }
                if (d2 > AnimateReach * AnimateReach) continue;
                // Not in the picture (behind the runner, or beside it): nobody sees them move (2026-11-26)
                if ((p.behind || !Seen(p)) && p.shown >= 0) continue;
                // Far ones move a third of the frames (each on its own frame, so the work is spread out)
                if (d2 > NearEveryFrame * NearEveryFrame && (frameNo + p.index) % 3 != 0) continue;
                if (p.kind == 1) Walk(p, time);
                else if (p.kind == 3) Show(p, TvCityShapes.Act.Sit, time * 0.12f + p.phase);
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
        // Not all of them start at the same moment
        float cheer = CheerReach + (p.index * 7 + p.look * 3) % 6 - 2f;
        bool close = d2 < cheer * cheer, phone = p.look % 4 == 3 && p.kind != 2;
        float lift = 0f;
        if (close && p.booer)
        {
            // Cupped hands, leaning into a long "Bu!" (the pose sways slowly)
            Show(p, TvCityShapes.Act.Boo, time * 0.5f + p.phase);
            if (time - p.booAt > BooEvery)
            {
                p.booAt = time + UnityEngine.Random.Range(0f, 0.8f);
                Booing?.Invoke(Mathf.Sqrt(d2), p.kind == 2, (p.look & 1) == 0, VoiceOf(p));
            }
        }
        else if (phone && d2 < FilmReach * FilmReach && !p.booer)
        {
            // The ones with a phone film the runner going by
            Show(p, TvCityShapes.Act.Photo, time * 0.2f + p.phase);
        }
        else if (!close)
        {
            // A slow loop of about five seconds
            Show(p, phone ? TvCityShapes.Act.Phone : TvCityShapes.Act.Idle, time * 0.2f + p.phase);
        }
        else if (p.kind == 2)
        {
            float cyc = time * 1.4f + p.phase;
            Show(p, TvCityShapes.Act.Jump, cyc);
            lift = 0.3f * Mathf.Max(0f, Mathf.Cos(cyc * 2f * Mathf.PI));
        }
        else
        {
            // Each at their own pace (loops a second: one clap, one wave to and fro)
            float own = 0.9f + 0.2f * (p.index * 0.37f % 1f);
            switch (p.look % 3)
            {
                case 0: Show(p, TvCityShapes.Act.Cheer, time * 1.05f * own + p.phase); break;
                case 1: Show(p, TvCityShapes.Act.Clap, time * 3.1f * own + p.phase); break;
                default: Show(p, TvCityShapes.Act.Wave, time * 1.5f * own + p.phase); break;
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
        // Turning round at the ends takes a moment
        float way = back ? p.yaw + Mathf.PI : p.yaw;
        p.turned = p.live == null ? way : Mathf.LerpAngle(p.turned * Mathf.Rad2Deg, way * Mathf.Rad2Deg, Mathf.Clamp01(Time.deltaTime * 6f)) * Mathf.Deg2Rad;
        Show(p, TvCityShapes.Act.Walk, walked / Stride);
        Place(p, at, p.turned, 0f);
    }

    void OnDestroy()
    {
        foreach (Mesh m in meshes.Values) if (m != null) Destroy(m);
        meshes.Clear();
        foreach (Model m in models.Values) if (m.near != null) { Destroy(m.near); Destroy(m.mid); }
        models.Clear();
        if (phoneMesh != null) { Destroy(phoneMesh); Destroy(flagMesh); }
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
