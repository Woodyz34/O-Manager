using System;
using System.Collections.Generic;
using UnityEngine;

// The sounds of the run-yourself game mode. Footsteps, landings, the rustle of a thicket and the groans of a fall are
// real recordings (Resources/RunSounds, from "Oculus Audio Pack 01" by Oculus VR, LLC, CC BY 4.0: the credit is
// shown under Settings > Sound and in Docs/run-sounds-credits.md). The kind of ground decides which recording is
// played and how (earth, grass, hard ground, a squelch in a marsh, a splash in a stream). The breathing is made in
// code (no free recording of a running breath was to be found) and follows the steps, as a runner's does; a
// recorded breath can replace it: put breath_man_1.wav ... breath_woman_10.wav (one whole breath each) in
// Resources/RunSounds. The beeps of the punching units and the start clock are made in code too.
public partial class RunSounds : MonoBehaviour
{
    const int Rate = 44100;
    public const string Credit = "Footsteps and voices: \"Oculus Audio Pack 01\" by Oculus VR, LLC, CC BY 4.0. "
        + "Woodpecker by Benboncan, CC BY 4.0. Steps in a bog by Justin Bennett, blackbird by Vlatko Blažek and chaffinch by "
        + "Vincent Duseigne (Radio Aporee), CC BY 3.0. Shortened.";

    AudioSource steps, under, wet, breath, voice;
    // The beeps have their own sources, each playing one beep at a time on the audio clock (PlayScheduled), so a beep
    // is never cut, stolen by the footsteps or swallowed by the next one: two controls punched a moment apart give
    // two beeps, the second just after the first (2026-11-27, Anders: some controls gave no beep)
    readonly List<AudioSource> beepSources = new List<AudioSource>();
    int nextBeepSource;
    double beepFreeAt;
    const double BeepGap = 0.08;   // seconds of quiet between two beeps that follow each other
    AudioClip[] dirt, grass, hard, landDirt, landGrass, landHard, brush, squelch, splash;
    AudioClip[] inhale, exhale, wholeBreaths, groans, grunts;
    AudioClip punch, finish, startShort, startLong;
    System.Random random = new System.Random();
    int stepsInBreath;
    bool breathIn = true;
    float effortNow;

    public static RunSounds Create(Transform parent, bool woman, int seed)
    {
        RunSounds s = new GameObject("Run sounds").AddComponent<RunSounds>();
        s.transform.SetParent(parent, false);
        s.random = new System.Random(seed);
        s.Make(woman);
        return s;
    }

    readonly System.Collections.Generic.List<(AudioSource source, float level, RunSettings.Sound kind)> sources =
        new System.Collections.Generic.List<(AudioSource, float, RunSettings.Sound)>();
    float nextVolume;
    // A TV control (TvSounds): all of it with the picture, and the runner by how near it is (not the beeps)
    public float air = 1f, near = 1f;
    float airNow = 1f, nearNow = 1f;

    AudioSource Source(float volume, RunSettings.Sound kind)
    {
        AudioSource a = gameObject.AddComponent<AudioSource>();
        a.playOnAwake = false;
        a.spatialBlend = 0f;
        sources.Add((a, volume, kind));
        a.volume = Mathf.Clamp01(volume * RunSettings.Gain(kind));
        return a;
    }

    // The sound sliders count at once, also while the settings are open in a race
    void Update()
    {
        if (Time.unscaledTime < nextVolume && air == airNow && near == nearNow) return;
        airNow = air;
        nearNow = near;
        nextVolume = Time.unscaledTime + 0.2f;
        foreach (var s in sources) s.source.volume = Mathf.Clamp01(s.level * RunSettings.Gain(s.kind)) * air * (s.kind == RunSettings.Sound.Beeps ? 1f : near);
    }

    void Make(bool woman)
    {
        steps = Source(0.7f, RunSettings.Sound.Steps);
        under = Source(0.45f, RunSettings.Sound.Steps);
        // Water and bog: as loud as the steps themselves (2026-12-23, Anders did not hear them at all: they lay about
        // 15 dB under the step)
        wet = Source(0.95f, RunSettings.Sound.Water);
        breath = Source(0.32f, RunSettings.Sound.Breathing);
        voice = Source(0.85f, RunSettings.Sound.Voice);
        for (int i = 0; i < 4; i++)
        {
            AudioSource b = Source(0.6f, RunSettings.Sound.Beeps);
            // The most important sound of the race: first in line for Unity's voices, and no effects on it
            b.priority = 0;
            b.bypassEffects = true;
            b.bypassListenerEffects = true;
            b.bypassReverbZones = true;
            beepSources.Add(b);
        }

        dirt = Load("run_dirt", 5);
        grass = Load("run_grass", 5);
        hard = Load("run_hard", 5);
        landDirt = Load("land_dirt", 2);
        landGrass = Load("land_grass", 2);
        landHard = Load("land_hard", 2);
        brush = Load("brush", 4);
        // Recorded wet mud and water (2026-12-22); made in code only if the recordings are taken out
        squelch = Load("squelch", 9);
        if (squelch.Length == 0) squelch = Made("squelch", 4, Squelch);
        splash = Load("splash", 9);
        if (splash.Length == 0) splash = Made("splash", 4, Splash);

        // Two recorded voices for each, one picked at random for the race
        string who = (woman ? "woman" : "man") + (1 + random.Next(2));
        groans = Load("groan_" + who, 3);
        grunts = Load("grunt_" + who, 1);

        // The breath: recorded whole breaths if there are any, otherwise made for one of five people
        wholeBreaths = Load("breath_" + (woman ? "woman" : "man"), 10);
        int person = random.Next(5);
        float tract = (woman ? 1.18f : 1f) * (0.92f + 0.04f * person);
        inhale = Made("inhale", 4, i => Breath(0.32f, false, tract, i));
        exhale = Made("exhale", 4, i => Breath(0.42f, true, tract, i));

        punch = Tone(2730f, 0.16f, 0.5f);
        finish = Tone(2730f, 0.5f, 0.55f);
        startShort = Tone(1000f, 0.18f, 0.5f);
        startLong = Tone(1400f, 0.75f, 0.55f);
    }

    static AudioClip[] Load(string name, int count)
    {
        var list = new List<AudioClip>();
        for (int i = 1; i <= count; i++)
        {
            AudioClip clip = Resources.Load<AudioClip>("RunSounds/" + name + "_" + i);
            if (clip != null) list.Add(clip);
        }
        return list.ToArray();
    }

    AudioClip[] Made(string name, int count, Func<int, float[]> make)
    {
        var list = new AudioClip[count];
        for (int i = 0; i < count; i++) list[i] = ToClip(name + " " + i, make(i));
        return list;
    }

    static AudioClip ToClip(string name, float[] data)
    {
        AudioClip clip = AudioClip.Create(name, data.Length, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    AudioClip Pick(AudioClip[] clips) => clips == null || clips.Length == 0 ? null : clips[random.Next(clips.Length)];

    float Vary(float around, float spread) => around * (1f - spread + 2f * spread * (float)random.NextDouble());

    // ---- Playing ----

    // One footstep. strength 0..1: how fast the runner goes.
    public void Footstep(RunTerrain.Surface surface, float strength)
    {
        float loud = Mathf.Clamp(0.45f + 0.55f * strength, 0.25f, 1f);
        if (ExtraModes.Snow && SnowStep(surface, loud)) { Breathing(); return; }
        AudioClip clip;
        float pitch, volume = loud, extra = 0f;
        AudioClip layer = null;
        switch (surface)
        {
            case RunTerrain.Surface.Road: case RunTerrain.Surface.Paved: clip = Pick(hard); pitch = 1f; volume *= 0.75f; break;
            case RunTerrain.Surface.Rock: clip = Pick(hard); pitch = 1.12f; volume *= 0.55f; break;
            case RunTerrain.Surface.Path: case RunTerrain.Surface.Sand: clip = Pick(dirt); pitch = 1f; break;
            case RunTerrain.Surface.Forest: clip = Pick(dirt); pitch = 0.86f; volume *= 0.8f; break;   // soft moss and needles
            case RunTerrain.Surface.Open: clip = Pick(grass); pitch = 1f; break;
            case RunTerrain.Surface.Rough: clip = Pick(grass); pitch = 0.92f; layer = random.NextDouble() < 0.35 ? Pick(brush) : null; extra = 0.35f; break;
            case RunTerrain.Surface.Thicket: clip = Pick(grass); pitch = 0.88f; layer = Pick(brush); extra = 0.75f; break;
            case RunTerrain.Surface.Marsh: clip = Pick(grass); pitch = 0.8f; volume *= 0.35f; break;
            case RunTerrain.Surface.Water: clip = Pick(dirt); pitch = 0.8f; volume *= 0.3f; break;
            default: clip = Pick(dirt); pitch = 1f; break;
        }
        if (clip != null)
        {
            steps.pitch = Vary(pitch, 0.06f);
            steps.PlayOneShot(clip, Vary(volume, 0.12f));
        }
        if (layer != null)
        {
            under.pitch = Vary(1f, 0.1f);
            under.PlayOneShot(layer, Vary(extra * loud, 0.2f));
        }
        if (surface == RunTerrain.Surface.Marsh)
        {
            Wet(squelch, loud);
            if (random.NextDouble() < 0.3) Wet(splash, 0.45f * loud);    // a pool now and then
        }
        else if (surface == RunTerrain.Surface.Water) Wet(splash, loud);
        // The first steps out of a stream still drip
        else if (Time.time < wetUntil) Wet(splash, 0.45f * loud);

        Breathing();
    }

    // ---- Water and bog (2026-12-23, Anders: "det klafsiga, plaskande ljudet när man springer på vatten") ----

    const float DripTime = 0.45f;
    float wetUntil, nextPlunge;
    bool inWater;
    int lastSplash = -1, lastSquelch = -1;

    void Wet(AudioClip[] clips, float level)
    {
        if (clips == null || clips.Length == 0) return;
        bool water = clips == splash;
        int last = water ? lastSplash : lastSquelch, i = random.Next(clips.Length);
        if (i == last) i = (i + 1) % clips.Length;
        if (water) lastSplash = i; else lastSquelch = i;
        wet.pitch = Vary(1f, 0.08f);
        wet.PlayOneShot(clips[i], Mathf.Clamp01(Vary(level, 0.12f)));
    }

    // Every frame: what is under the feet (feet = false in the air or lying). A stream is so narrow that the runner is over it
    // in a step or less, often without setting a foot down in it, so the splash comes as soon as the feet reach the water
    public void Underfoot(RunTerrain.Surface surface, bool feet)
    {
        bool water = feet && !ExtraModes.Snow && surface == RunTerrain.Surface.Water;
        if (water)
        {
            wetUntil = Time.time + DripTime;
            if (!inWater && Time.time >= nextPlunge)
            {
                nextPlunge = Time.time + 0.25f;
                Wet(splash, 1f);
            }
        }
        inWater = water;
    }

    // The breath follows the steps: in over a few steps, out over a few, fewer steps the harder the work
    void Breathing()
    {
        stepsInBreath++;
        int stepsPerHalf = effortNow > 0.7f ? 2 : effortNow > 0.35f ? 3 : 4;
        if (stepsInBreath >= stepsPerHalf || (breathIn && stepsInBreath >= stepsPerHalf - 1 && effortNow > 0.85f))
        {
            stepsInBreath = 0;
            Breath(breathIn);
            breathIn = !breathIn;
        }
    }

    public void Land(RunTerrain.Surface surface)
    {
        if (ExtraModes.Snow && SnowStep(surface, 1f)) return;
        AudioClip[] set = surface == RunTerrain.Surface.Road || surface == RunTerrain.Surface.Paved || surface == RunTerrain.Surface.Rock ? landHard
                        : surface == RunTerrain.Surface.Path || surface == RunTerrain.Surface.Forest || surface == RunTerrain.Surface.Sand ? landDirt : landGrass;
        AudioClip clip = Pick(set);
        if (clip == null) return;
        steps.pitch = Vary(1f, 0.05f);
        steps.PlayOneShot(clip, 0.9f);
        if (surface == RunTerrain.Surface.Water) { nextPlunge = Time.time + 0.25f; Wet(splash, 1f); }
        else if (surface == RunTerrain.Surface.Marsh) Wet(squelch, 1f);
    }

    // effort 0..1: resting to flat out. Standing still the breath goes on by itself; running it follows the steps.
    float nextStillBreath;

    public void Breathe(float effort, bool running)
    {
        effortNow = Mathf.Clamp01(effort);
        if (running) return;
        if (Time.time < nextStillBreath) return;
        Breath(breathIn);
        breathIn = !breathIn;
        float cycle = Mathf.Lerp(3.2f, 1.1f, effortNow);
        nextStillBreath = Time.time + cycle * (breathIn ? 0.55f : 0.45f) * Vary(1f, 0.08f);
    }

    void Breath(bool inward)
    {
        float level = 0.08f + 0.92f * effortNow * effortNow;
        if (wholeBreaths.Length > 0)
        {
            if (!inward) return;   // a recorded breath has both halves
            breath.pitch = Vary(1f, 0.04f);
            breath.PlayOneShot(Pick(wholeBreaths), level);
            return;
        }
        breath.pitch = Vary(1f + 0.06f * effortNow, 0.04f);
        breath.PlayOneShot(Pick(inward ? inhale : exhale), level * (inward ? 0.7f : 1f));
    }

    public void Groan()
    {
        AudioClip clip = Pick(groans);
        if (clip == null) return;
        voice.pitch = Vary(1f, 0.04f);
        voice.PlayOneShot(clip, 1f);
        stepsInBreath = -4;
    }

    public void Grunt()
    {
        AudioClip clip = Pick(grunts);
        if (clip == null) return;
        voice.pitch = Vary(1.05f, 0.05f);
        voice.PlayOneShot(clip, 0.55f);
    }

    // ---- Snow (RunSessionSnow, 2026-12-17): made by SnowSounds, no recordings ----
    AudioClip[] snowPack, snowThrow, snowHit, snowGotHit, snowSteps, packedSteps, iceSteps;

    void MakeSnow()
    {
        if (snowPack == null) snowPack = Made("snow pack", 3, i => SnowSounds.Pack3(SnowSounds.PackChoice, i));
        if (snowHit == null) snowHit = Made("snow hit", 2, i => SnowSounds.Hit2(SnowSounds.HitChoice, i));
        if (snowGotHit == null) snowGotHit = Made("snow got hit", 2, i => SnowSounds.GotHit2(SnowSounds.GotHitChoice, i));
        if (snowThrow != null) return;
        // The throw: a short whoosh
        snowThrow = Made("snow throw", 2, i =>
        {
            var r = new System.Random(4200 + i);
            int len = (int)(Rate * 0.3f);
            var d = new float[len];
            float lp = 0f, lp2 = 0f;
            for (int s = 0; s < len; s++)
            {
                float t = (float)s / len, env = Mathf.Sin(Mathf.PI * t) * Mathf.Sin(Mathf.PI * t);
                lp += ((float)r.NextDouble() * 2f - 1f - lp) * (0.08f + 0.25f * t);
                lp2 += (lp - lp2) * 0.5f;
                d[s] = (lp - lp2) * env * 0.9f;
            }
            return d;
        });
    }

    // Steps in snow and on ice (2026-12-17, Anders: snow should sound like snow, in the forest and in town)
    void MakeSnowSteps()
    {
        if (snowSteps != null) return;
        snowSteps = Made("snow step", 8, i => SnowSounds.Step3(SnowSounds.StepChoice, false, i));
        packedSteps = Made("packed snow step", 8, i => SnowSounds.Step3(SnowSounds.StepChoice, true, i));
        iceSteps = Made("ice step", 6, i => SnowSounds.IceStep2(SnowSounds.IceChoice, i));
    }

    // A step when the world is under snow; false when the surface has no snow sound
    bool SnowStep(RunTerrain.Surface surface, float loud)
    {
        MakeSnowSteps();
        switch (surface)
        {
            case RunTerrain.Surface.Water:
                // Frozen stream or lake: a dull knock and a little snow
                steps.pitch = Vary(1f, 0.06f);
                steps.PlayOneShot(Pick(iceSteps), Vary(loud * 0.5f, 0.12f));
                return true;
            case RunTerrain.Surface.Road: case RunTerrain.Surface.Paved: case RunTerrain.Surface.Path: case RunTerrain.Surface.Rock:
                steps.pitch = Vary(1f, 0.07f);
                steps.PlayOneShot(Pick(packedSteps), Vary(loud * 0.5f, 0.12f));
                return true;
            default:
                steps.pitch = Vary(surface == RunTerrain.Surface.Thicket ? 0.9f : 1f, 0.07f);
                steps.PlayOneShot(Pick(snowSteps), Vary(loud * 0.5f, 0.12f));
                if (surface == RunTerrain.Surface.Thicket || (surface == RunTerrain.Surface.Rough && random.NextDouble() < 0.35))
                {
                    under.pitch = Vary(1f, 0.1f);
                    under.PlayOneShot(Pick(brush), Vary(0.5f * loud, 0.2f));
                }
                return true;
        }
    }

    public void SnowPack() { MakeSnow(); voice.PlayOneShot(Pick(snowPack), 1f); }
    public void SnowThrow() { MakeSnow(); voice.PlayOneShot(Pick(snowThrow), 0.7f); }
    // A hit heard from the place it happened (the thrower, or anyone near); level by distance
    // (2026-12-18, Anders: the ding was too quiet beside the person's "aj": through the voice's louder source now)
    public void SnowHit(float level) { MakeSnow(); if (level > 0.02f) voice.PlayOneShot(Pick(snowHit), Mathf.Clamp01(level)); }
    // One of the town's people hit by your ball: "aj!", heard from where they stand. Recorded voices (2026-12-18,
    // Anders: the voices made by code sounded like robots, and no grumble after it): the short grunts and groans of the
    // voice recordings; a child is a woman's voice pitched up
    static AudioClip[] ouchMan, ouchWoman;
    // A few sources taken in turn (2026-12-18 review: one shared source's pitch, set for the next person, also bent the
    // voice of the one still sounding)
    readonly AudioSource[] people = new AudioSource[4];
    int nextPerson;

    AudioSource PersonSource(float pitch)
    {
        int i = nextPerson;
        for (int k = 0; k < people.Length; k++)
        {
            int j = (nextPerson + k) % people.Length;
            if (people[j] == null || !people[j].isPlaying) { i = j; break; }
        }
        nextPerson = (i + 1) % people.Length;
        if (people[i] == null) people[i] = Source(0.75f, RunSettings.Sound.Voice);
        people[i].pitch = pitch;
        return people[i];
    }

    // A person's own clip and pitch from their voice number: the same every time for that person (2026-12-18, Anders:
    // the same person must not change voice), different people get different clips and a slightly different pitch
    static AudioClip VoiceClip(AudioClip[] clips, int voice) => clips == null || clips.Length == 0 ? null : clips[voice % clips.Length];
    static float VoicePitch(int voice) => 0.94f + 0.03f * ((voice / 11) % 5);

    public void Ouch(float distance, bool child, bool man, int voice)
    {
        if (ouchMan == null)
        {
            var men = new List<AudioClip>();
            men.AddRange(Load("grunt_man1", 1)); men.AddRange(Load("grunt_man2", 1));
            foreach (string n in new[] { "groan_man1_3", "groan_man2_2", "groan_man2_3" })
            {
                AudioClip c = Resources.Load<AudioClip>("RunSounds/" + n);
                if (c != null) men.Add(c);
            }
            var women = new List<AudioClip>();
            foreach (string n in new[] { "groan_woman2_1", "groan_woman2_2", "groan_woman2_3", "groan_woman1_3" })
            {
                AudioClip c = Resources.Load<AudioClip>("RunSounds/" + n);
                if (c != null) women.Add(c);
            }
            ouchMan = men.ToArray();
            ouchWoman = women.ToArray();
        }
        AudioClip clip = VoiceClip(child || !man ? ouchWoman : ouchMan, voice);
        if (clip == null) return;
        // Through a source of its own, like the other sounds of the race (2026-12-18, Anders heard nothing from the 3D
        // sound at the person's place): quieter the further off
        // (2026-12-18, Anders: far off it should be faint): full within 5 m, a quarter at 20 m, nearly nothing at 40 m
        AudioSource person = PersonSource((child ? 1.35f : 1f) * VoicePitch(voice));
        float near = Mathf.Clamp01(1f - (distance - 5f) / 35f);
        person.PlayOneShot(clip, Mathf.Max(0.03f, near * near));
    }

    // One you hit boos at you when you pass again (2026-12-18, Anders: "Bu!"): recordings in Resources/RunSounds,
    // boo_man_1.. / boo_woman_1.. (up to 10 each; voices made by code sounded like robots). Quieter the further off
    static AudioClip[] booMan, booWoman;

    public void Boo(float distance, bool child, bool man, int voice)
    {
        if (booMan == null) { booMan = Load("boo_man", 10); booWoman = Load("boo_woman", 10); }
        // (2026-12-18: Anders recorded "Bu!" himself; the woman's are his lighter ones pitched up a little)
        bool high = child || !man, borrowed = high && booWoman.Length == 0;
        AudioClip clip = VoiceClip(high && !borrowed ? booWoman : booMan, voice);
        if (clip == null) return;
        AudioSource person = PersonSource((child ? 1.2f : 1f) * (borrowed ? 1.2f : 1f) * VoicePitch(voice));
        float near = Mathf.Clamp01(1f - (distance - 5f) / 35f);
        person.PlayOneShot(clip, Mathf.Max(0.03f, near * near) * 0.8f);
    }

    // ---- Ice (RunSessionIce, 2026-12-18, Anders: "det knakar jättemycket och sen så bara puff!") ----
    // Recorded sounds (Oculus Audio Pack: glass, wood creaks, water) worked with sound made in code: cracks that run
    // through the ice with the lake's falling "pew", groaning ice, the break, splashes and the water round you
    static AudioClip[] iceCracks, iceBreaks, icePlunges, iceSplashes;
    static AudioClip iceWater;
    AudioSource ice, iceBreak, water;

    void MakeIce()
    {
        // The recordings are shared by all races, the sources below are this race's own (the second race in the snow
        // had no ice sounds: it returned here without making them)
        if (iceCracks == null)
        {
            iceCracks = Load("ice_crack", 5);
            icePlunges = Load("ice_plunge", 1);
            iceBreaks = Load("ice_break", 1);
            iceSplashes = Load("ice_splash", 3);
            iceWater = Resources.Load<AudioClip>("RunSounds/ice_water_loop");
        }
        if (ice == null) ice = Source(0.9f, RunSettings.Sound.Steps);
        // The break on a source of its own, at its own pitch (2026-12-18 review: a crack or splash of another runner on
        // the shared source bent its pitch, and so moved the plunge away from hitting the water)
        if (iceBreak == null) iceBreak = Source(0.9f, RunSettings.Sound.Steps);
    }

    // level: 1 under the own feet, less for another runner further off
    public void IceCrack(float level) { MakeIce(); Play(ice, Pick(iceCracks), level, 0.15f); }
    // (2026-12-18, Anders chose: crunching that builds to the top, then a soft plunge and bubbles; no bangs.) The break
    // clip's plunge is BreakPlunge seconds in: started that long before the eyes reach the water
    public const float BreakPlunge = 1.9f;
    public void IceBreak(float level) { MakeIce(); Play(iceBreak, Pick(iceBreaks), level, 0f); }
    // Into the water without the crunch before it (an open hole, or another runner far off)
    public void IcePlunge(float level) { MakeIce(); Play(ice, Pick(icePlunges), level, 0.05f); }
    // Off the ice in time: the crunch stops
    public void IceHush() { if (ice != null) ice.Stop(); if (iceBreak != null) iceBreak.Stop(); }
    public void IceSplash(float level) { MakeIce(); Play(ice, Pick(iceSplashes), level * 0.7f, 0.12f); }

    void Play(AudioSource a, AudioClip clip, float level, float spread)
    {
        if (a == null || clip == null || level < 0.02f) return;
        a.pitch = Vary(1f, spread);
        a.PlayOneShot(clip, Mathf.Clamp01(level));
    }

    // In the water: lapping round you while you are in (0 = out)
    public void InWater(float level)
    {
        MakeIce();
        if (water == null)
        {
            if (iceWater == null) return;
            water = Source(0.6f, RunSettings.Sound.Steps);
            water.clip = iceWater;
            water.loop = true;
        }
        water.mute = level <= 0.01f;
        if (level > 0.01f && !water.isPlaying) water.Play();
        if (level <= 0.01f && water.isPlaying) water.Stop();
    }

    // Hit by a ball yourself: close and loud
    public void SnowGotHit() { MakeSnow(); under.PlayOneShot(Pick(snowGotHit), 1f); }

    public void Punch() => Beep(punch);
    public void Finish() => Beep(finish);
    public void StartBeep(bool last) => Beep(last ? startLong : startShort);

    // A beep at once, or right after the one still sounding
    void Beep(AudioClip clip)
    {
        if (clip == null || beepSources.Count == 0) return;
        double now = AudioSettings.dspTime + 0.01;
        double at = Math.Max(now, beepFreeAt);
        AudioSource source = beepSources[nextBeepSource];
        nextBeepSource = (nextBeepSource + 1) % beepSources.Count;
        source.Stop();
        source.clip = clip;
        source.PlayScheduled(at);
        beepFreeAt = at + clip.length + BeepGap;
    }

    // ---- Making the sounds ----

    float Noise() => (float)random.NextDouble() * 2f - 1f;

    // A two-pole band-pass filter (a resonance), as in the audio cookbook
    class Band
    {
        float b0, b2, a1, a2, x1, x2, y1, y2;

        public Band(float freq, float q)
        {
            float w = 2f * Mathf.PI * Mathf.Clamp(freq, 20f, Rate * 0.45f) / Rate, alpha = Mathf.Sin(w) / (2f * q), a0 = 1f + alpha;
            b0 = alpha / a0;
            b2 = -alpha / a0;
            a1 = -2f * Mathf.Cos(w) / a0;
            a2 = (1f - alpha) / a0;
        }

        public float Run(float x)
        {
            float y = b0 * x + b2 * x2 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = x;
            y2 = y1; y1 = y;
            return y;
        }
    }

    static float[] Normalize(float[] d, float peak)
    {
        float max = 0.0001f;
        foreach (float v in d) max = Mathf.Max(max, Mathf.Abs(v));
        for (int i = 0; i < d.Length; i++) d[i] *= peak / max;
        return d;
    }

    float[] Squelch(int variant)
    {
        var d = new float[(int)(0.22f * Rate)];
        var low = new Band(380f + 80f * variant, 2.2f);
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Clamp01(t / 0.025f) * Mathf.Exp(-t / 0.07f);
            float wobble = 0.6f + 0.4f * Mathf.Sin(2f * Mathf.PI * (28f + 6f * variant) * t);
            d[i] = low.Run(Noise()) * env * wobble;
        }
        return Normalize(d, 0.75f);
    }

    float[] Splash(int variant)
    {
        var d = new float[(int)(0.3f * Rate)];
        var high = new Band(1800f + 400f * variant, 0.6f);
        var drops = new Band(3200f, 4f);
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Clamp01(t / 0.006f) * Mathf.Exp(-t / 0.09f);
            float v = high.Run(Noise()) * env;
            if (t > 0.05f && random.NextDouble() < 0.002f) v += drops.Run(Noise() * 4f);
            else v += drops.Run(0f) * 0.9f;
            d[i] = v;
        }
        return Normalize(d, 0.75f);
    }

    // A breath: only air, no voice. Pink noise (as rushing air sounds) through the broad resonances of the mouth and
    // throat; out through the mouth with a quick start and a long fall, in with more hiss and a softer start. The
    // loudness wavers a little, as a real breath does.
    float[] Breath(float length, bool outward, float tract, int variant)
    {
        length = Vary(length, 0.15f);
        var d = new float[(int)(length * Rate)];
        float f1 = (outward ? 620f : 900f) * tract * Vary(1f, 0.08f), f2 = (outward ? 1500f : 2300f) * tract * Vary(1f, 0.08f);
        var r1 = new Band(f1, 0.8f);
        var r2 = new Band(f2, 1.1f);
        var hiss = new Band(outward ? 3800f : 5200f, 0.9f);
        float b0 = 0f, b1 = 0f, b2 = 0f, flutter = 0f;
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate, u = t / length;
            // Pink noise (Paul Kellet's economy filter)
            float white = Noise();
            b0 = 0.99765f * b0 + white * 0.0990460f;
            b1 = 0.96300f * b1 + white * 0.2965164f;
            b2 = 0.57000f * b2 + white * 1.0526913f;
            float pink = (b0 + b1 + b2 + white * 0.1848f) * 0.25f;
            float env = outward ? Mathf.Clamp01(u / 0.12f) * Mathf.Pow(1f - u, 1.4f)
                                : Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(u)), 1.3f);
            if ((i & 255) == 0) flutter = 0.85f + 0.3f * (float)random.NextDouble();
            float v = r1.Run(pink) * 1.0f + r2.Run(pink) * 0.6f + hiss.Run(white) * (outward ? 0.12f : 0.3f) + pink * 0.15f;
            d[i] = v * env * flutter;
        }
        // Soften the edges of the flutter steps
        for (int i = 1; i < d.Length; i++) d[i] = d[i] * 0.6f + d[i - 1] * 0.4f;
        return Normalize(d, outward ? 0.7f : 0.5f);
    }

    static AudioClip Tone(float freq, float length, float level)
    {
        var d = new float[(int)(length * Rate)];
        for (int i = 0; i < d.Length; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Clamp01(t / 0.005f) * Mathf.Clamp01((length - t) / 0.01f);
            // A little square in the sine, as a small piezo beeper sounds
            float s = Mathf.Sin(2f * Mathf.PI * freq * t);
            d[i] = (s * 0.8f + Mathf.Sign(s) * 0.2f) * env * level;
        }
        return ToClip("Beep " + freq, d);
    }
}
