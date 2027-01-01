using System.Collections.Generic;
using UnityEngine;

// Every key in the game that can be changed (2026-11-29, Anders: "a Key bindings menu that lists every control, also
// the hidden ones like right mouse to hide the routes in the Route choice game, and lets you change them").
// Each action has a first key and maybe a second one; both are saved on this computer (PlayerPrefs "Keys.<id>.<slot>").
// The Key bindings page (Esc > Settings, SettingsPages) lists them in groups, with the keys that cannot be changed shown as text.
// The Route choice game's colour keys and hide keys keep their own saved keys (RouteChoiceGame.Key / HideKey).
// EVERY NEW KEY GOES ON THIS PAGE (2026-12-17, Anders): a changeable one in All (and KeyBinds.Down in the game), a fixed one
// in Fixed.
public static class KeyBinds
{
    public enum Act
    {
        // General
        Fullscreen,
        FpsCounter,
        Chat,
        Talk,
        // Leg views (route choice game, route analysis, replays)
        PreviousLeg,
        NextLeg,
        // Run it yourself (3D)
        RunForward,
        RunBack,
        RunLeft,
        RunRight,
        Jump,
        MapUpDown,
        MapMove,
        MapTurnLeft,
        MapTurnRight,
        MapNextLeg,
        MapPreviousLeg,
        RunFacts,
        GpsView,
        Snowball,
        SnowballThrow,
        LampRepair,
        LampLight,
        // Where did you start?
        GuessMap,
        GuessBack,
        // Course builder
        BuilderFork,
        BuilderFinish,
        BuilderFree,
        BuilderEverywhere,
    }

    public class Bind
    {
        public Act act;
        public string group;
        public string label;
        public string tip;
        public KeyCode first, second;   // the defaults
        public bool allowMouse;         // a mouse button may be chosen (the left one too where leftMouse is set)
        public bool leftMouse;
    }

    public const string General = "General", Legs = "Leg views and replays", Map2D = "Race map (2D)",
        RouteChoice = "Route choice game", Run3D = "Run it yourself (3D)", Guess = GuessPlaceGame.Title, Builder = "Course builder", Tv = "TV view";

    // The order the groups are shown in
    public static readonly string[] Groups = { General, Map2D, RouteChoice, Legs, Run3D, Guess, Builder, Tv };

    public static readonly Bind[] All =
    {
        new Bind { act = Act.Fullscreen, group = General, label = "Fullscreen / window", first = KeyCode.F11, tip = "Alt + Enter works too." },
        new Bind { act = Act.FpsCounter, group = General, label = "Frame rate (FPS)", first = KeyCode.F3, tip = "Shows how many pictures a second the game draws." },
        new Bind { act = Act.Chat, group = General, label = "Chat: open / close", first = KeyCode.T, tip = "In the lobby and during a multiplayer race, in 3D too. Enter starts writing; new messages are shown beside the closed chat." },
        new Bind { act = Act.Talk, group = General, label = "Voice chat: talk (hold)", first = KeyCode.V, tip = "In a multiplayer game: the others hear you while you hold it, also when your microphone is off. The Mic button in Voice chat turns it on for good." },

        new Bind { act = Act.PreviousLeg, group = Legs, label = "Previous leg", first = KeyCode.LeftArrow, tip = "In the Route choice game, Route analysis and the replays after a race." },
        new Bind { act = Act.NextLeg, group = Legs, label = "Next leg", first = KeyCode.RightArrow, tip = "In the Route choice game, Route analysis and the replays after a race." },

        new Bind { act = Act.RunForward, group = Run3D, label = "Run forward", first = KeyCode.W, second = KeyCode.UpArrow },
        new Bind { act = Act.RunBack, group = Run3D, label = "Run back", first = KeyCode.S, second = KeyCode.DownArrow },
        new Bind { act = Act.RunLeft, group = Run3D, label = "Run left", first = KeyCode.A, second = KeyCode.LeftArrow },
        new Bind { act = Act.RunRight, group = Run3D, label = "Run right", first = KeyCode.D, second = KeyCode.RightArrow },
        new Bind { act = Act.Jump, group = Run3D, label = "Jump", first = KeyCode.Space, tip = "Snow: through the ice, press it fast to climb out of the water." },
        new Bind { act = Act.MapUpDown, group = Run3D, label = "Map up / down", first = KeyCode.Mouse0, allowMouse = true, leftMouse = true },
        new Bind { act = Act.MapMove, group = Run3D, label = "Move the map (hold)", first = KeyCode.Mouse1, allowMouse = true, tip = "With the map up: hold and move the mouse." },
        new Bind { act = Act.MapTurnLeft, group = Run3D, label = "Turn the map left", first = KeyCode.Q, tip = "With the map up." },
        new Bind { act = Act.MapTurnRight, group = Run3D, label = "Turn the map right", first = KeyCode.E, tip = "With the map up." },
        new Bind { act = Act.MapNextLeg, group = Run3D, label = "Map: next leg", first = KeyCode.LeftShift, second = KeyCode.RightShift, tip = "With the map up." },
        new Bind { act = Act.MapPreviousLeg, group = Run3D, label = "Map: previous leg", first = KeyCode.LeftControl, second = KeyCode.RightControl, tip = "With the map up." },
        new Bind { act = Act.RunFacts, group = Run3D, label = "Speed and ground", first = KeyCode.F4, tip = "Shows your pace and the ground under your feet." },
        new Bind { act = Act.Snowball, group = Run3D, label = "Snowball: make", first = KeyCode.F, tip = "Snow only. Press to slow down, bend and make a snowball; with the ball in your hand F throws it (Snowball: throw). A new one as soon as the last has left the hand." },
        new Bind { act = Act.SnowballThrow, group = Run3D, label = "Snowball: throw", first = KeyCode.Mouse0, second = KeyCode.F, allowMouse = true, leftMouse = true, tip = "Snow only. Throws the snowball in your hand at the cross: the left mouse button or F. On the same key as the map, that key throws while you hold a ball; on a key of its own, the map can go up with a ball in the hand." },
        new Bind { act = Act.LampRepair, group = Run3D, label = "Night-O: repair the lantern", first = KeyCode.R, tip = "With the old lantern: it breaks if you fall. Look at it on the ground and press the key." },
        new Bind { act = Act.LampLight, group = Run3D, label = "Night-O: light the lantern / a match", first = KeyCode.T, tip = "Only when the game asks for it; else the key opens the chat, if they are the same." },
        new Bind { act = Act.GpsView, group = Run3D, label = "Watching: 3D / Split / GPS", first = KeyCode.G, tip = "While you watch the others (after your finish, or as a spectator): switches between the 3D view, half 3D and half live GPS, and the live GPS map. In \"Where did you start?\": another player's view, or back from it." },

        new Bind { act = Act.GuessMap, group = Guess, label = "Open the map", first = KeyCode.Mouse0, second = KeyCode.M, allowMouse = true, leftMouse = true, tip = "The big map, where you click where you started. A key of the keyboard closes it too." },
        new Bind { act = Act.GuessBack, group = Guess, label = "Back to the start", first = KeyCode.B, tip = "Puts you back where the round began." },

        new Bind { act = Act.BuilderFork, group = Builder, label = "New fork after the last control", first = KeyCode.G, tip = "Relay courses only." },
        new Bind { act = Act.BuilderFinish, group = Builder, label = "Last control becomes the finish", first = KeyCode.F, tip = "With the mouse over the last control." },
        new Bind { act = Act.BuilderFree, group = Builder, label = "Place freely (hold)", first = KeyCode.LeftShift, second = KeyCode.RightShift, tip = "Places without grabbing a mark or snapping to another leg." },
        new Bind { act = Act.BuilderEverywhere, group = Builder, label = "Move on every leg (hold)", first = KeyCode.LeftAlt, second = KeyCode.RightAlt, tip = "Held while moving a control: it moves on every leg that has it." },
    };

    // Keys that work but cannot be changed, shown as text on the Key bindings page: (group, what, keys)
    public static readonly (string group, string label, string keys)[] Fixed =
    {
        (General, "Menu / back", "Esc"),
        (General, "Fullscreen / window", "Alt + Enter"),
        (General, "Long lists: top / bottom", "Home / End"),
        (General, "Long lists: page up / down", "Page Up / Page Down"),
        (General, "Pack opening: go on", "Space / Enter"),
        (General, "Chat: write / send", "Enter"),
        (General, "Chat: stop writing and close it", "Esc"),
        (Map2D, "Draw your route", "Left mouse"),
        (Map2D, "Move the map", "Right or middle mouse (drag)"),
        (Map2D, "Zoom", "Mouse wheel"),
        (Map2D, "Bears / Move a control: put the tool away", "Right mouse"),
        (RouteChoice, "Previous / next leg, also", "Up / Down"),
        (RouteChoice, "Back to the table", "Enter / Backspace"),
        (Run3D, "Look round", "Mouse"),
        (Run3D, "Zoom the map", "Mouse wheel (map up)"),
        (Run3D, "Live GPS: follow a runner", "Left mouse on the dot"),
        (Run3D, "Live GPS: zoom / move the map", "Mouse wheel / drag"),
        (Guess, "Zoom in on something far away", "Mouse wheel"),
        (Guess, "Map: place your pin", "Left mouse"),
        (Guess, "Map: zoom / move it", "Mouse wheel / right mouse (drag)"),
        (Guess, "Map: close it", "Click beside it"),
        (Builder, "Place or drag a mark", "Left mouse"),
        (Builder, "Remove a mark / cancel a move", "Right mouse (click)"),
        (Builder, "Move the map", "Right or middle mouse (drag), arrows, W A S D"),
        (Builder, "Zoom", "Mouse wheel"),
        (Builder, "Undo", "Ctrl + Z"),
        (Builder, "Branch done / close an area", "Enter"),
        (Builder, "Remove the last corner of an area", "Backspace"),
        (Builder, "Stop drawing branches / let go", "Esc"),
        (Tv, "Free camera: turn", "Left mouse (drag)"),
        (Tv, "Free camera: move", "Right or middle mouse (drag), W A S D, arrows"),
        (Tv, "Free camera: zoom", "Mouse wheel"),
        (Tv, "Close the full TV view", "Esc"),
    };

    static readonly Dictionary<Act, Bind> byAct = new Dictionary<Act, Bind>();
    static readonly Dictionary<Act, KeyCode[]> cache = new Dictionary<Act, KeyCode[]>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        cache.Clear();
    }

    public static Bind Of(Act act)
    {
        if (byAct.Count == 0) foreach (Bind b in All) byAct[b.act] = b;
        return byAct[act];
    }

    static string PrefKey(Act act, int slot) => "Keys." + act + "." + slot;

    // The key in a slot (0 = first, 1 = second; None when there is none)
    public static KeyCode Get(Act act, int slot)
    {
        if (!cache.TryGetValue(act, out KeyCode[] keys))
        {
            Bind b = Of(act);
            keys = new[] { Read(act, 0, b.first), Read(act, 1, b.second) };
            cache[act] = keys;
        }
        return keys[slot];
    }

    static KeyCode Read(Act act, int slot, KeyCode fallback)
    {
        string saved = PlayerPrefs.GetString(PrefKey(act, slot), "");
        if (saved.Length > 0 && System.Enum.TryParse(saved, out KeyCode key)) return key;
        return fallback;
    }

    // Changes one key. Another action in the same group that had this key gets this one's old key, so a key never
    // does two things at once in the same place.
    public static void Set(Act act, int slot, KeyCode key)
    {
        KeyCode old = Get(act, slot);
        Bind bind = Of(act);
        if (key != KeyCode.None)
        {
            foreach (Bind other in All)
            {
                // (the general keys work everywhere)
                if (other.group != bind.group && other.group != General && bind.group != General) continue;
                for (int s = 0; s < 2; s++)
                {
                    if (other.act == act && s == slot) continue;
                    // (throwing a snowball and the map may share a key: with a ball in the hand that key throws)
                    if (Shared(act, other.act)) continue;
                    if (Get(other.act, s) != key) continue;
                    // The first key of an action is never left empty (then both keep the key)
                    if (old == KeyCode.None && s == 0) continue;
                    Store(other.act, s, old);
                }
            }
        }
        Store(act, slot, key);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    // (lighting a lamp may share its key with the chat, which gives way when the lamp asks for it; throwing a snowball may share
    // a key with the map and with making one: 2026-12-18, Anders: "kasta med F")
    static bool Shared(Act a, Act b) => (a == Act.LampLight && b == Act.Chat) || (b == Act.LampLight && a == Act.Chat)
        || (a == Act.SnowballThrow && (b == Act.MapUpDown || b == Act.Snowball))
        || (b == Act.SnowballThrow && (a == Act.MapUpDown || a == Act.Snowball));

    // Does a key of one action also do another (one of its two keys is one of the other's)?
    public static bool SameKey(Act a, Act b)
    {
        for (int i = 0; i < 2; i++)
            for (int j = 0; j < 2; j++)
                if (Get(a, i) != KeyCode.None && Get(a, i) == Get(b, j)) return true;
        return false;
    }

    static void Store(Act act, int slot, KeyCode key)
    {
        PlayerPrefs.SetString(PrefKey(act, slot), key.ToString());
        cache.Remove(act);
    }

    // Every changeable key back to how it was from the start (the Route choice game's keys too)
    public static void ResetAll()
    {
        foreach (Bind b in All)
        {
            PlayerPrefs.DeleteKey(PrefKey(b.act, 0));
            PlayerPrefs.DeleteKey(PrefKey(b.act, 1));
        }
        cache.Clear();
        RouteChoiceGame.ResetKeys();
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static event System.Action Changed;

    // ---- Used in the game ----

    public static bool Held(Act act) => Is(Get(act, 0), Input.GetKey) || Is(Get(act, 1), Input.GetKey);
    public static bool Down(Act act) => Is(Get(act, 0), Input.GetKeyDown) || Is(Get(act, 1), Input.GetKeyDown);
    public static bool Up(Act act) => Is(Get(act, 0), Input.GetKeyUp) || Is(Get(act, 1), Input.GetKeyUp);

    // While the player writes in the chat, the keyboard's letters belong to the message (mouse buttons still work)
    static bool Is(KeyCode key, System.Func<KeyCode, bool> test) => key != KeyCode.None && !(key < KeyCode.Mouse0 && LobbyChat.Typing) && test(key);

    // The keys as text, for hints on screen: "W / Up"
    public static string Text(Act act)
    {
        KeyCode a = Get(act, 0), b = Get(act, 1);
        if (a == KeyCode.None) return b == KeyCode.None ? "-" : Name(b);
        return b == KeyCode.None ? Name(a) : Name(a) + " / " + Name(b);
    }

    public static string Name(KeyCode key)
    {
        if (key == KeyCode.None) return "-";
        switch (key)
        {
            case KeyCode.Mouse0: return "Left mouse";
            case KeyCode.LeftShift: return "Left Shift";
            case KeyCode.RightShift: return "Right Shift";
            case KeyCode.LeftControl: return "Left Ctrl";
            case KeyCode.RightControl: return "Right Ctrl";
            case KeyCode.LeftAlt: return "Left Alt";
            case KeyCode.RightAlt: return "Right Alt";
            case KeyCode.Return: return "Enter";
            case KeyCode.Space: return "Space";
        }
        return RouteChoiceGame.KeyName(key);
    }
}
