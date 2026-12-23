using System.Collections.Generic;
using MapImport;
using UnityEngine;

// The sounds round the runner in the run-yourself game mode: wind in the trees, a town's quiet hum, a stream one passes,
// and now and then a bird, a woodpecker or a dog somewhere off to the side. All are recordings made by others with a free
// licence (Docs/run-sounds-credits.md) in Resources/RunSounds; none are made in code (2026-12-22, Anders: only real and
// really good sounds). A recording that is not there is simply not heard, so one can be swapped or taken out by its file.
//
//   amb_forest (wind), amb_birds, amb_town, amb_town_night, amb_stream   loops that go round without a seam
//   bird_1.., woodpecker_1.., owl_1.., dog_1..   single calls (up to 12 of each)
//
// What is heard follows the map's ground round the camera, so it is right for a runner being watched too.
public class RunAmbience : MonoBehaviour
{
    const float LookEvery = 0.4f;       // seconds between two looks at the map
    const float StreamReach = 40f;      // metres a stream is heard
    const int MaxOfEach = 12;

    // A sound that goes on all the time, louder and quieter with the place
    class Loop
    {
        public string file;
        public float level;             // at its loudest, before the slider
        public ResourceRequest request;
        public AudioSource source;
        public float target, now;
    }

    // Single calls now and then, each from a place of its own
    class Calls
    {
        public string file;
        public float level, minGap, maxGap;     // seconds between two calls
        public float near, far;                 // metres from the runner
        public System.Func<RunAmbience, float> share;   // how much at home it is here (0 = never heard)
        public AudioClip[] clips;
        public float next;
        public int last = -1;
    }

    RunWorld world;
    WorldLayer layer;
    readonly List<WorldLine> streams = new List<WorldLine>();
    Loop forest, birds, town, stream;
    Loop[] loops;
    Calls[] calls;

    // Only one call at a time is heard: a wood is mostly quiet
    AudioSource call;
    Vector3 callAt;
    float callLevel, callSpan;

    float trees, houses, brook;         // 0..1: how much of each there is round the runner
    float nextLook;

    public static RunAmbience Create(Transform parent, RunWorld world, WorldLayer layer)
    {
        RunAmbience a = new GameObject("Run ambience").AddComponent<RunAmbience>();
        a.transform.SetParent(parent, false);
        a.world = world;
        a.layer = layer;
        a.Make();
        return a;
    }

    void Make()
    {
        bool night = ExtraModes.Night, snow = ExtraModes.Snow;
        foreach (WorldLine l in layer.lines)
            if (l.kind == WorldLineKind.Stream || l.kind == WorldLineKind.SmallStream) streams.Add(l);

        forest = new Loop { file = "amb_forest", level = 0.5f };
        birds = new Loop { file = "amb_birds", level = 0.4f };
        town = new Loop { file = night ? "amb_town_night" : "amb_town", level = 0.4f };
        stream = new Loop { file = "amb_stream", level = 0.6f };
        loops = new[] { forest, birds, town, stream };
        foreach (Loop l in loops)
        {
            // Under snow the streams are frozen; the song birds are there by day in summer only
            if (snow && l == stream) continue;
            if ((snow || night) && l == birds) continue;
            if (l == stream && streams.Count == 0) continue;
            l.request = Resources.LoadAsync<AudioClip>("RunSounds/" + l.file);
        }

        var list = new List<Calls>();
        if (!night && !snow)
            list.Add(new Calls { file = "bird", level = 0.5f, minGap = 12f, maxGap = 35f, near = 15f, far = 60f, share = a => Mathf.Max(a.trees, 0.5f * (1f - a.houses)) });
        if (!night)
            list.Add(new Calls { file = "woodpecker", level = 0.5f, minGap = 50f, maxGap = 140f, near = 30f, far = 80f, share = a => a.trees });
        else list.Add(new Calls { file = "owl", level = 0.5f, minGap = 35f, maxGap = 100f, near = 40f, far = 90f, share = a => a.trees });
        list.Add(new Calls { file = "dog", level = 0.4f, minGap = 60f, maxGap = 170f, near = 40f, far = 90f, share = a => a.houses });
        calls = list.ToArray();
        foreach (Calls c in calls)
        {
            var clips = new List<AudioClip>();
            for (int i = 1; i <= MaxOfEach; i++)
            {
                AudioClip clip = Resources.Load<AudioClip>("RunSounds/" + c.file + "_" + i);
                if (clip != null) clips.Add(clip);
            }
            c.clips = clips.ToArray();
            // Not everything at once at the start
            c.next = Time.time + Random.Range(0.3f, 1f) * c.maxGap;
        }
        call = Source();
    }

    // Plain 2D sources: which ear and how loud is worked out here, so it does not matter where the scene's listener is
    // (a 3D source was not heard at all in the race, 2026-12-18)
    AudioSource Source()
    {
        AudioSource a = gameObject.AddComponent<AudioSource>();
        a.playOnAwake = false;
        a.spatialBlend = 0f;
        a.volume = 0f;
        a.priority = 200;               // the first to go if there are too many sounds: steps and beeps matter more
        return a;
    }

    void Update()
    {
        Camera eyes = world != null ? world.viewCamera : null;
        if (eyes != null && Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + LookEvery;
            Look(eyes.transform.position);
        }

        float gain = RunSettings.Gain(RunSettings.Sound.Nature);
        float step = Time.unscaledDeltaTime * 0.5f;     // about two seconds from nothing to full
        foreach (Loop l in loops) Play(l, gain, step);

        if (eyes == null) return;
        foreach (Calls c in calls)
        {
            if (Time.time < c.next || c.clips.Length == 0) continue;
            c.next = Time.time + Random.Range(c.minGap, c.maxGap);
            if (call.isPlaying || Random.value > c.share(this)) continue;
            Call(c, eyes.transform.position);
        }
        if (call.isPlaying) Hear(eyes.transform, gain);
    }

    static void Play(Loop l, float gain, float step, AudioSource source)
    {
        l.now = Mathf.MoveTowards(l.now, l.target, step);
        source.volume = Mathf.Clamp01(l.now * l.level * gain);
        // Silent loops are paused, so they cost nothing
        if (l.now <= 0f && l.target <= 0f) { if (source.isPlaying) source.Pause(); }
        else if (!source.isPlaying) { source.UnPause(); if (!source.isPlaying) source.Play(); }
    }

    void Play(Loop l, float gain, float step)
    {
        if (l.source == null)
        {
            if (l.request == null || !l.request.isDone) return;
            AudioClip clip = l.request.asset as AudioClip;
            l.request = null;
            if (clip == null) return;
            l.source = Source();
            l.source.clip = clip;
            l.source.loop = true;
            l.source.time = Random.Range(0f, clip.length * 0.9f);
        }
        Play(l, gain, step, l.source);
    }

    // A call from somewhere round the runner; a different recording than the last time
    void Call(Calls c, Vector3 from)
    {
        int i = Random.Range(0, c.clips.Length);
        if (i == c.last) i = (i + 1) % c.clips.Length;
        c.last = i;
        float angle = Random.Range(0f, 2f * Mathf.PI), distance = Random.Range(c.near, c.far);
        callAt = from + new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
        callLevel = c.level;
        callSpan = c.near;
        call.Stop();
        call.clip = c.clips[i];
        call.pitch = Random.Range(0.96f, 1.04f);
        call.Play();
    }

    // The call from its place: the ear it is nearest to, quieter the further off and a little quieter behind
    void Hear(Transform eyes, float gain)
    {
        Vector3 to = callAt - eyes.position;
        to.y = 0f;
        float distance = Mathf.Max(1f, to.magnitude);
        float side = Vector3.Dot(to / distance, eyes.right);
        float ahead = Vector3.Dot(to / distance, eyes.forward);
        call.panStereo = Mathf.Clamp(side, -1f, 1f) * 0.75f;
        float near = Mathf.Min(1f, callSpan / distance);
        call.volume = Mathf.Clamp01(callLevel * gain * near * (ahead < 0f ? 1f + 0.2f * ahead : 1f));
    }

    // ---- What is round the runner ----

    static readonly float[] Rings = { 0f, 12f, 28f, 50f };

    void Look(Vector3 at)
    {
        world.FromScene(at, out double e, out double n);
        float all = 0f, wood = 0f, built = 0f;
        for (int r = 0; r < Rings.Length; r++)
        {
            int around = r == 0 ? 1 : 8;
            for (int k = 0; k < around; k++)
            {
                float a = (k + 0.5f * (r & 1)) * Mathf.PI / 4f;
                int cell = layer.At(e + Mathf.Cos(a) * Rings[r], n + Mathf.Sin(a) * Rings[r]) & WorldCell.BaseMask;
                all++;
                if (cell == WorldCell.Paved || cell == WorldCell.Building || cell == WorldCell.Plot) built++;
                else if (cell == WorldCell.Forest || (cell >= WorldCell.LightGreen && cell <= WorldCell.DarkGreen) || cell == WorldCell.Impassable) wood++;
                else if (cell == WorldCell.OpenTrees || cell == WorldCell.RoughOpenTrees) wood += 0.6f;
            }
        }
        // A few houses are enough for a town's sounds; one road through a wood is not
        houses = Mathf.Clamp01((built / all - 0.15f) / 0.35f);
        trees = Mathf.Clamp01(wood / all / 0.6f);
        float d = StreamDistance((float)e, (float)n);
        float close = Mathf.Clamp01(1f - d / StreamReach);
        brook = close * close;

        // Some wind everywhere, most among the trees; a town covers it
        forest.target = Mathf.Lerp(0.35f, 1f, trees) * (1f - 0.6f * houses);
        town.target = houses * (ExtraModes.Night ? 0.6f : 1f);
        stream.target = brook;
        birds.target = Mathf.Lerp(0.3f, 1f, trees) * (1f - houses);     // the town's own recording has its birds
    }

    float StreamDistance(float e, float n)
    {
        float best = StreamReach;
        foreach (WorldLine l in streams)
        {
            if (e < l.minE - best || e > l.maxE + best || n < l.minN - best || n > l.maxN + best) continue;
            for (int i = 0; i + 3 < l.xy.Length; i += 2)
            {
                float ax = l.xy[i], ay = l.xy[i + 1], dx = l.xy[i + 2] - ax, dy = l.xy[i + 3] - ay;
                float len = dx * dx + dy * dy;
                float t = len > 0f ? Mathf.Clamp01(((e - ax) * dx + (n - ay) * dy) / len) : 0f;
                float qx = ax + dx * t - e, qy = ay + dy * t - n;
                best = Mathf.Min(best, Mathf.Sqrt(qx * qx + qy * qy));
            }
        }
        return best;
    }
}
