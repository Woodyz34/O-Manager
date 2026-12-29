using UnityEngine;

// The lamps of Night-O (2026-12-28, Anders: "får välja i lobbyn vilken lampa man vill använda ... olika nivåer av
// svårigheter"): what light each gives, what it is called and which one the player has chosen. Their shapes are in
// TvLamps.cs, the player's own hand with one in RunYourself/RunSessionLamp.cs.
// The host may choose one lamp for all (ExtraModes: LampForAll); else everyone runs with the lamp of their own choice.
public static class NightLamps
{
    // strength: how bright it is, linear (RunWorld.Shine gives the real spot light the same). reach: metres to where nothing is left of it. angle: of the whole beam, in
    // degrees (0: lights all round). edge: cos of the angle where the beam begins to go out (TvNight.cginc). tilt:
    // degrees below where the runner looks
    public class Spec
    {
        public float strength, reach, angle, edge, tilt;
        public Color color;
        public bool Beam => angle > 0f;
        public Color Linear => color.linear;
    }

    static readonly Color Led = new Color(1f, 0.97f, 0.9f), Warm = new Color(1f, 0.74f, 0.46f);

    static readonly Spec[] specs =
    {
        new Spec { edge = 1f, color = Color.black },
        // The big one: about daylight at 6 m, dim at 40 m (2026-12-07, Anders: stones and cliffs far too bright: 2.6 -> 2)
        new Spec { strength = 3.2f, reach = 70f, angle = 70f, edge = 0.85f, tilt = 9f, color = Led },
        new Spec { strength = 1.5f, reach = 32f, angle = 66f, edge = 0.868f, tilt = 12f, color = Led },
        // Long but narrow
        new Spec { strength = 5f, reach = 80f, angle = 36f, edge = 0.954f, tilt = 3f, color = new Color(1f, 0.95f, 0.84f) },
        new Spec { strength = 2.4f, reach = 14f, edge = 1f, color = Warm },
        // (2026-12-29, Anders: too much light, above all on the ground: half of it. 2.6 before)
        new Spec { strength = 1.5f, reach = 5.5f, edge = 1f, color = Warm },
    };

    public static Spec Of(LampKind kind) => specs[Mathf.Clamp((int)kind, 0, specs.Length - 1)];

    public static readonly LampKind[] All = { LampKind.Race, LampKind.Small, LampKind.Torch, LampKind.Lantern, LampKind.Match };

    public static bool OnHead(LampKind kind) => kind == LampKind.Race || kind == LampKind.Small;

    public static bool InHand(LampKind kind) => kind >= LampKind.Torch;

    public static string Name(LampKind kind)
    {
        switch (kind)
        {
            case LampKind.Race: return "Race headlamp";
            case LampKind.Small: return "Small headlamp";
            case LampKind.Torch: return "Torch";
            case LampKind.Lantern: return "Old lantern";
            case LampKind.Match: return "Matches";
            default: return "Everyone chooses";
        }
    }

    // How hard it is to run with, in one or two words
    public static string Level(LampKind kind)
    {
        switch (kind)
        {
            case LampKind.Race: return "Easy";
            case LampKind.Small: return "Medium";
            case LampKind.Torch: return "Hard";
            case LampKind.Lantern: return "Very hard";
            case LampKind.Match: return "Extreme";
            default: return "";
        }
    }

    public static string About(LampKind kind)
    {
        switch (kind)
        {
            case LampKind.Race: return "A big orienteering headlamp. A wide, strong light that reaches far.";
            case LampKind.Small: return "A light headlamp. You see the ground ahead, but not far.";
            case LampKind.Torch: return "Held in your free hand and aimed where you look. Reaches far, but the light is narrow.";
            case LampKind.Lantern: return "A candle behind glass. A weak light all round you. It breaks if you fall: then repair it and light it again.";
            case LampKind.Match: return "Lights hardly anything and soon burns out. Then light a new one. You never run out of them.";
            default: return "Every runner picks a lamp in the lobby.";
        }
    }

    const string ChosenKey = "NightO.Lamp";
    static int chosen = -1;

    // The lamp this player has picked (kept on this computer)
    public static LampKind Chosen
    {
        get
        {
            if (chosen < 0) chosen = Mathf.Clamp(PlayerPrefs.GetInt(ChosenKey, (int)LampKind.Race), (int)LampKind.Race, (int)LampKind.Match);
            return (LampKind)chosen;
        }
        set
        {
            chosen = Mathf.Clamp((int)value, (int)LampKind.Race, (int)LampKind.Match);
            PlayerPrefs.SetInt(ChosenKey, chosen);
            PlayerPrefs.Save();
        }
    }

    // The lamp this player runs with in this race
    public static LampKind Mine
    {
        get
        {
            LampKind all = ExtraModes.LampForAll(ExtraModes.Active);
            return all != LampKind.None ? all : Chosen;
        }
    }

    // A candle's or a match's light is never still (0.8 - 1.1)
    public static float Flicker(float time, int who = 0)
    {
        float s = who * 7.31f;
        return 0.95f + 0.16f * (Mathf.PerlinNoise(time * 3.1f, s) - 0.5f) + 0.14f * (Mathf.PerlinNoise(time * 9.7f, s + 40f) - 0.5f);
    }
}
