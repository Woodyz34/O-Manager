using System;
using UnityEngine;

// The sounds of the result of a round in "Where did you start?" (2026-12-29, Anders: ticks as the map zooms out and as the points
// and the life are counted, and a sound of its own when somebody is out). Made here, like the fanfare of JackpotShow: no sound files.
public class GuessSounds : MonoBehaviour
{
    const int Rate = 32000;
    static AudioClip tick, count, drain, pin, start, more, gone;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => tick = count = drain = pin = start = more = gone = null;

    AudioSource[] voices;       // several, so that a tick with another pitch does not bend the one before
    int next;

    public static GuessSounds Add(GameObject to)
    {
        GuessSounds s = to.AddComponent<GuessSounds>();
        s.voices = new AudioSource[6];
        for (int i = 0; i < s.voices.Length; i++)
        {
            s.voices[i] = to.AddComponent<AudioSource>();
            s.voices[i].playOnAwake = false;
            s.voices[i].spatialBlend = 0f;
        }
        if (tick == null) Make();
        return s;
    }

    void Play(AudioClip clip, float level, float pitch = 1f)
    {
        AudioSource v = voices[next++ % voices.Length];
        v.Stop();
        v.clip = clip;
        v.volume = level;
        v.pitch = pitch;
        v.Play();
    }

    // k: how far it has come (0-1); it climbs a little
    public void Tick(float k) => Play(tick, 0.6f, 0.9f + 0.35f * k);
    public void Count(float k) => Play(count, 0.3f, 0.9f + 0.6f * k);
    public void Drain(float k) => Play(drain, 0.45f, 1.1f - 0.4f * k);
    public void Flag() => Play(start, 0.6f);
    // A pin lands; the first one highest
    public void Pin(int number) => Play(pin, 0.6f, Mathf.Pow(2f, -Mathf.Min(number, 7) / 12f * 2f));
    // A player falls out of the list; lower for every one
    public void Fall(int number) => Play(pin, 0.8f, 0.62f - 0.04f * Mathf.Min(number, 6));
    public void More() => Play(more, 0.55f);
    public void Gone() => Play(gone, 0.9f);

    static void Make()
    {
        var noise = new System.Random(3);
        float Hiss() => (float)noise.NextDouble() * 2f - 1f;
        float Tone(float hz, float t) => Mathf.Sin(6.2831853f * hz * t);
        float Ring(float t, float rise, float fall) => Mathf.Min(1f, t / rise) * Mathf.Exp(-t / fall);
        // A small block of wood
        tick = Clip("Tick", 0.09f, t => 0.7f * Ring(t, 0.0008f, 0.011f) * (Tone(1900f, t) + 0.5f * Tone(3150f, t)) + 0.35f * Ring(t, 0.0005f, 0.003f) * Hiss());
        count = Clip("Count", 0.06f, t => 0.6f * Ring(t, 0.001f, 0.012f) * (Tone(1320f, t) + 0.3f * Tone(2640f, t)));
        drain = Clip("Drain", 0.09f, t => 0.8f * Ring(t, 0.001f, 0.018f) * (Tone(300f, t) + 0.4f * Tone(610f, t)) + 0.15f * Ring(t, 0.0005f, 0.004f) * Hiss());
        pin = Clip("Pin", 0.45f, t => 0.45f * Ring(t, 0.002f, 0.10f) * (Tone(1046.5f, t) + 0.4f * Tone(2093f, t)) + 0.5f * Ring(t, 0.001f, 0.03f) * Tone(190f - 300f * t, t));
        start = Clip("Start", 0.6f, t => 0.6f * Ring(t, 0.003f, 0.13f) * (Tone(523.25f, t) + 0.5f * Tone(784f, t)) + 0.5f * Ring(t, 0.001f, 0.05f) * Tone(120f, t));
        // Two steps up: the multiplier goes from 1 to 2
        more = Clip("More", 0.5f, t => 0.42f * (Ring(t, 0.003f, 0.06f) * Tone(392f, t) + (t > 0.11f ? Ring(t - 0.11f, 0.003f, 0.12f) * (Tone(587.3f, t) + 0.35f * Tone(1174.7f, t)) : 0f)));
        // Out: a heavy blow, a falling note and a low toll that dies away
        float slide = 0f, low = 0f;
        gone = Clip("Out", 2.4f, t =>
        {
            low += (Hiss() - low) * (0.02f + 0.3f * Mathf.Exp(-t * 18f));
            slide += Mathf.Lerp(311f, 98f, Mathf.Clamp01(t / 0.75f)) / Rate;
            float s = 0.9f * Ring(t, 0.001f, 0.16f) * low + 0.75f * Ring(t, 0.001f, 0.2f) * Tone(62f, t);
            s += 0.26f * Mathf.Min(1f, t / 0.02f) * Mathf.Exp(-t * 1.9f) * (Tone(1f, slide) + 0.45f * Tone(2f, slide) + 0.25f * Tone(3f, slide)) * (1f + 0.18f * Tone(6f, t));
            if (t > 0.75f) s += 0.5f * Ring(t - 0.75f, 0.004f, 0.42f) * (Tone(98f, t) + 0.5f * Tone(116.5f, t) + 0.3f * Tone(233f, t));
            return s;
        });
    }

    static AudioClip Clip(string name, float seconds, Func<float, float> at)
    {
        var samples = new float[(int)(Rate * seconds)];
        for (int i = 0; i < samples.Length; i++)
        {
            float end = Mathf.Clamp01((samples.Length - i) / (0.01f * Rate));     // (no click as it ends)
            samples[i] = (float)Math.Tanh(at(i / (float)Rate)) * end;
        }
        AudioClip clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
