using System.Collections.Generic;
using System.Threading.Tasks;
using MapImport;
using UnityEngine;

// The sounds round the runner in the run-yourself game mode: birds that sing here and there, owls at night, and the
// streams one passes. All are recordings made by others with a free licence (Docs/run-sounds-credits.md) in
// Resources/RunSounds; none are made in code (2026-12-22, Anders: only real and really good sounds).
//
// 2026-12-23, after Anders' first test: no loops of birds, wind or traffic any more (the same birds round and round, and a
// wind that was too loud), and no dog that cannot be seen. It is quiet in the forest; one hears one's own steps, and now
// and then a bird begins to sing from a tree nearby, a few songs with pauses, never the same recording twice in a row.
//
//   bird_<name>_1.., owl_<name>_1..   single songs (up to 9 of each); a file taken out is simply not heard
//   amb_stream                        goes round without a seam; how loud and how far off by the water (RunWaterSound)
public class RunAmbience : MonoBehaviour
{
    const float LookEvery = 0.4f;       // seconds between two looks at the map
    const int MaxOfEach = 9;
    const float SongLevel = 0.75f;      // a bird close by, before the slider
    const float NearSong = 22f;         // metres: as loud as it gets
    const float FarSong = 120f;         // metres: a bird left behind is not heard any more

    // One kind of bird: how common it is in a forest and in a town, and its pauses between two songs
    class Kind
    {
        public string file;
        public float forest, town, pauseMin, pauseMax;
        public int songsMax;
        public AudioClip[] clips;
        public int last = -1;           // the recording heard last
    }

    // One bird sitting somewhere and singing
    class Singer
    {
        public AudioSource source;
        public AudioLowPassFilter air;  // far off the high notes are lost on the way
        public Kind kind;               // null = nobody here
        public Vector3 at;
        public int songsLeft;
        public float next, pitch, level;
    }

    // Where one hears from, and where on the map a place in the scene is: the runner's eyes, or a TV control's camera
    public delegate void OnMap(Vector3 at, out double e, out double n);
    System.Func<Camera> listener;
    OnMap onMap;
    bool tv;                            // the race's own time is slowed down then: real seconds
    float Now => tv ? Time.unscaledTime : Time.time;
    public float level = 1f;            // 0..1, from outside (TvSounds fades it with the picture)
    WorldLayer layer;
    Task<RunWaterSound> waters;         // where water runs, worked out on a thread of its own
    AudioSource stream;
    ResourceRequest streamRequest;
    float streamTarget, streamNow, sideTarget, sideNow;
    float menuFade = 1f;                // 0 = the Esc menu is open
    float seenFade;                     // 0 = the 3D world is not on the screen

    readonly List<Kind> kinds = new List<Kind>();
    Singer[] singers;
    Kind lastKind;
    float nextSinger, newMin, newMax;

    float trees, houses;                // 0..1: how much of each there is round the runner
    float nextLook;

    public static RunAmbience Create(Transform parent, RunWorld world, WorldLayer layer, TvHeights heights, bool sprint)
    {
        return Make(parent, () => world != null ? world.viewCamera : null, world.FromScene, layer, heights, sprint, false);
    }

    // The sounds of a TV control
    public static RunAmbience Create(Transform parent, System.Func<Camera> listener, OnMap onMap, WorldLayer layer, TvHeights heights, bool sprint)
        => Make(parent, listener, onMap, layer, heights, sprint, true);

    static RunAmbience Make(Transform parent, System.Func<Camera> listener, OnMap onMap, WorldLayer layer, TvHeights heights, bool sprint, bool tv)
    {
        RunAmbience a = new GameObject("Run ambience").AddComponent<RunAmbience>();
        a.transform.SetParent(parent, false);
        a.listener = listener;
        a.onMap = onMap;
        a.tv = tv;
        a.layer = layer;
        a.Make(heights, sprint);
        return a;
    }

    // Somewhere else all at once (another TV control): the birds of the last place are not heard there
    public void Moved()
    {
        foreach (Singer s in singers)
        {
            s.source.Stop();
            s.kind = null;
        }
        nextLook = 0f;
        nextSinger = Now + Random.Range(0.3f, 2.5f);
    }

    void Make(TvHeights heights, bool sprint)
    {
        bool night = ExtraModes.Night, snow = ExtraModes.Snow;
        // Under snow the streams are frozen
        if (!snow)
        {
            WorldLayer map = layer;
            waters = Task.Run(() => new RunWaterSound(map, heights, sprint));
            streamRequest = Resources.LoadAsync<AudioClip>("RunSounds/amb_stream");
        }

        if (night)
        {
            // Tawny owls: the male's long hoot, and the female's short call
            Add("owl_male", 1f, 0.3f, 12f, 28f, 3);
            Add("owl_female", 0.7f, 0.3f, 6f, 18f, 4);
        }
        else if (snow) Add("bird_woodpecker", 1f, 0.1f, 9f, 22f, 3);
        else
        {
            Add("bird_chaffinch", 1f, 0.5f, 5f, 11f, 4);
            Add("bird_willowwarbler", 1f, 0.3f, 5f, 11f, 4);
            Add("bird_blackbird", 0.7f, 1f, 4f, 9f, 4);
            Add("bird_robin", 0.8f, 0.5f, 5f, 11f, 4);
            Add("bird_songthrush", 0.6f, 0.2f, 3f, 7f, 4);
            Add("bird_blackcap", 0.6f, 0.5f, 5f, 11f, 3);
            Add("bird_wren", 0.6f, 0.4f, 6f, 13f, 3);
            Add("bird_woodwarbler", 0.6f, 0f, 6f, 12f, 3);
            Add("bird_cuckoo", 0.35f, 0f, 4f, 12f, 2);
            Add("bird_woodpecker", 0.4f, 0f, 9f, 22f, 3);
        }
        // Seconds from one bird beginning to the next one
        newMin = night ? 12f : snow ? 40f : 3f;
        newMax = night ? 45f : snow ? 120f : 14f;
        nextSinger = Now + (tv ? Random.Range(0.3f, 2.5f) : Random.Range(1f, newMin + 3f));

        singers = new Singer[night || snow ? 2 : 3];
        for (int i = 0; i < singers.Length; i++)
        {
            // An object each: the filter takes every source on its object
            GameObject o = new GameObject("Bird " + (i + 1));
            o.transform.SetParent(transform, false);
            singers[i] = new Singer { source = Source(o), air = o.AddComponent<AudioLowPassFilter>() };
        }
    }

    void Add(string file, float forest, float town, float pauseMin, float pauseMax, int songsMax)
    {
        var clips = new List<AudioClip>();
        for (int i = 1; i <= MaxOfEach; i++)
        {
            AudioClip clip = Resources.Load<AudioClip>("RunSounds/" + file + "_" + i);
            if (clip != null) clips.Add(clip);
        }
        if (clips.Count > 0)
            kinds.Add(new Kind { file = file, forest = forest, town = town, pauseMin = pauseMin, pauseMax = pauseMax, songsMax = songsMax, clips = clips.ToArray() });
    }

    // Plain 2D sources: which ear and how loud is worked out here, so it does not matter where the scene's listener is
    // (a 3D source was not heard at all in the race, 2026-12-18)
    static AudioSource Source(GameObject on)
    {
        AudioSource a = on.AddComponent<AudioSource>();
        a.playOnAwake = false;
        a.spatialBlend = 0f;
        a.volume = 0f;
        a.priority = 200;               // the first to go if there are too many sounds: steps and beeps matter more
        return a;
    }

    void Update()
    {
        Camera eyes = listener();
        // Only heard while the 3D world is on the screen (2026-12-31, Anders: birds were heard on the result after each round
        // of "Where did you start?"). A page that covers the world has its camera switched off; a TV control's camera
        // is switched on and off by its own picture, and TvSounds fades that one
        bool seen = eyes != null && (tv ? EndScreenUI.Current == null : eyes.isActiveAndEnabled && !WorldLoading.Showing);
        seenFade = Mathf.MoveTowards(seenFade, seen ? 1f : 0f, Time.unscaledDeltaTime / 0.25f);
        if (eyes == null || (!seen && seenFade <= 0f))
        {
            Quiet();
            return;
        }
        Transform ears = eyes.transform;
        if (Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + LookEvery;
            Look(ears);
        }
        // Quiet while the Esc menu or the settings are open (2026-12-23, Anders: no birds chirping in the menu)
        menuFade = Mathf.MoveTowards(menuFade, EscMenu.IsOpen ? 0f : 1f, Time.unscaledDeltaTime / 0.25f);
        float air = menuFade * seenFade * level;
        float gain = RunSettings.Gain(RunSettings.Sound.Nature) * air;
        PlayStream(RunSettings.Gain(RunSettings.Sound.Water) * air);

        if (Now >= nextSinger)
        {
            nextSinger = Now + Random.Range(newMin, newMax);
            NewSinger(ears);
        }
        foreach (Singer s in singers) if (s.kind != null) Sing(s, ears, gain);
    }

    // The world is not seen: nothing goes on unheard, and it begins afresh when the world is back
    void Quiet()
    {
        seenFade = 0f;
        Moved();
        if (stream != null && stream.isPlaying) stream.Pause();
    }

    // ---- Birds ----

    // A bird begins to sing somewhere near the way ahead, if a place is free and it is at home here
    void NewSinger(Transform ears)
    {
        Singer free = null;
        foreach (Singer s in singers) if (s.kind == null) { free = s; break; }
        if (free == null || !Perch(ears, out Vector3 at)) return;

        float sum = 0f;
        foreach (Kind k in kinds) sum += Weight(k);
        // In the open and among houses there are fewer of them
        if (sum <= 0f || Random.value > Mathf.Max(trees, 0.45f)) return;
        float pick = Random.value * sum;
        Kind chosen = null;
        foreach (Kind k in kinds)
        {
            float w = Weight(k);
            if (w <= 0f) continue;
            chosen = k;
            pick -= w;
            if (pick <= 0f) break;
        }
        if (chosen == null) return;
        lastKind = chosen;
        free.kind = chosen;
        free.at = at;
        free.songsLeft = Random.Range(1, chosen.songsMax + 1);
        free.next = Now;
        free.pitch = Random.Range(0.97f, 1.03f);     // each bird its own voice
        free.level = Random.Range(0.7f, 1f);
    }

    // Not a kind that is singing already, and seldom the same as the last one
    float Weight(Kind k)
    {
        foreach (Singer s in singers) if (s.kind == k) return 0f;
        float w = Mathf.Lerp(k.forest, k.town, houses);
        return k == lastKind && kinds.Count > 2 ? w * 0.15f : w;
    }

    // A place 15 to 70 metres off, mostly ahead, where a bird can sit: not on water or in a house
    bool Perch(Transform ears, out Vector3 at)
    {
        for (int i = 0; i < 6; i++)
        {
            float turn = Random.Range(-1f, 1f);
            turn = turn * Mathf.Abs(turn) * 180f;    // most of them within 90 degrees of where one looks
            float distance = Random.Range(15f, 70f);
            Vector3 way = Quaternion.Euler(0f, ears.eulerAngles.y + turn, 0f) * Vector3.forward;
            at = ears.position + way * distance;
            onMap(at, out double e, out double n);
            int cell = layer.At(e, n) & WorldCell.BaseMask;
            if (cell != WorldCell.Water && cell != WorldCell.Building && cell != WorldCell.Paved) return true;
        }
        at = default;
        return false;
    }

    void Sing(Singer s, Transform ears, float gain)
    {
        Vector3 to = s.at - ears.position;
        to.y = 0f;
        float distance = Mathf.Max(1f, to.magnitude);
        if (distance > FarSong && !s.source.isPlaying) { s.kind = null; return; }

        // From its place: the ear it is nearest to, quieter the further off and a little quieter behind
        float ahead = Vector3.Dot(to / distance, ears.forward);
        float close = Mathf.InverseLerp(2f, 10f, distance);     // right under the tree it is heard in both ears
        s.source.panStereo = Mathf.Clamp(Vector3.Dot(to / distance, ears.right), -1f, 1f) * 0.75f * close;
        float loud = Mathf.Min(1f, NearSong / distance) * Mathf.InverseLerp(FarSong, FarSong * 0.7f, distance);
        s.source.volume = Mathf.Clamp01(SongLevel * s.level * gain * loud * (ahead < 0f ? 1f + 0.2f * ahead : 1f));
        s.air.cutoffFrequency = Mathf.Lerp(16000f, 5000f, distance / FarSong);

        if (s.source.isPlaying || Now < s.next) return;
        if (s.songsLeft <= 0) { s.kind = null; return; }
        Kind k = s.kind;
        int i = Random.Range(0, k.clips.Length);
        if (i == k.last) i = (i + 1) % k.clips.Length;
        k.last = i;
        s.songsLeft--;
        s.source.clip = k.clips[i];
        s.source.pitch = s.pitch;
        s.source.Play();
        s.next = Now + k.clips[i].length / s.pitch + Random.Range(k.pauseMin, k.pauseMax);
    }

    // ---- The stream ----

    void PlayStream(float gain)
    {
        if (stream == null)
        {
            if (streamRequest == null || !streamRequest.isDone) return;
            AudioClip clip = streamRequest.asset as AudioClip;
            streamRequest = null;
            if (clip == null) return;
            stream = Source(gameObject);
            stream.priority = 110;          // (goes on all the time while one is near: it must not come and go with the birds)
            stream.clip = clip;
            stream.loop = true;
            stream.time = Random.Range(0f, clip.length * 0.9f);
        }
        streamNow = Mathf.MoveTowards(streamNow, streamTarget, Time.unscaledDeltaTime);
        sideNow = Mathf.MoveTowards(sideNow, sideTarget, 2f * Time.unscaledDeltaTime);
        stream.volume = Mathf.Clamp01(streamNow * gain);
        stream.panStereo = sideNow;
        // Out of earshot it is paused, so it costs nothing
        if (streamNow <= 0f && streamTarget <= 0f) { if (stream.isPlaying) stream.Pause(); }
        else if (!stream.isPlaying) { stream.UnPause(); if (!stream.isPlaying) stream.Play(); }
    }

    // ---- What is round the runner ----

    static readonly float[] Rings = { 0f, 12f, 28f, 50f };

    void Look(Transform ears)
    {
        onMap(ears.position, out double e, out double n);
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
        // A few houses are enough for a town; one road through a wood is not
        houses = Mathf.Clamp01((built / all - 0.15f) / 0.35f);
        trees = Mathf.Clamp01(wood / all / 0.6f);
        streamTarget = 0f;
        if (waters == null || !waters.IsCompleted) return;
        if (waters.IsFaulted)
        {
            Debug.LogWarning("RunAmbience: no water is heard (" + waters.Exception.InnerException + ")");
            waters = null;
            return;
        }
        streamTarget = waters.Result.Hear((float)e, (float)n, out float ve, out float vn);
        sideTarget = Mathf.Clamp(ve * ears.right.x + vn * ears.right.z, -1f, 1f) * 0.6f;
    }
}
