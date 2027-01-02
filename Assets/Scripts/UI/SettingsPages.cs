using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// What is on each page of the Settings window (SettingsWindow). A new setting: one more row on the page it belongs to,
// with a short line under its name, and the longer explanation as the tip that shows when the mouse rests on it.
public partial class SettingsWindow
{
    static readonly string[] OnOff = { "On", "Off" };

    static string Percent(float share) => Mathf.RoundToInt(share * 100f) + " %";
    static string Decimal(float value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    // ---- General ----

    void BuildGeneral()
    {
        Header("General", "Saved on this computer.");
        string key = KeyBinds.Text(KeyBinds.Act.Fullscreen);
        ChoiceRow("Screen", key + " also switches between them.", new[] { "Fullscreen", "Window" },
            () => ScreenSettings.Fullscreen ? 0 : 1, i => ScreenSettings.SetFullscreen(i == 0),
            "Fullscreen fills the whole screen. A window can be moved and made larger or smaller.", true, 240f, true);
        SliderRow("Volume", "Every sound in the game. More sliders under Sound.", 0f, 1f, false,
            () => EscMenu.Volume, v => EscMenu.Volume = v, Percent);
        SliderRow("Mouse look", "How quickly the mouse turns your head in 3D.", 0.3f, 6f, false,
            () => RunSettings.MouseSpeed, v => RunSettings.MouseSpeed = v, Decimal);
        ChoiceRow("Your runner", "How the others see you in a 3D mass start.", new[] { "Man", "Woman" },
            () => RunSettings.Woman ? 1 : 0, i => RunSettings.Woman = i == 1,
            "Also whose voice you have when you fall. In the middle of a race it counts from the next one.");
        ChoiceRow("Map hand", "The hand that holds the map in 3D.", new[] { "Left", "Right" },
            () => RunSettings.RightHand ? 1 : 0, i => RunSettings.RightHand = i == 1,
            "The thumb compass is in the same hand. In the middle of a race it counts from the next one.");

        ChoiceRow("Direction drift", "In 3D you slowly turn off your line in the forest.", OnOff,
            () => RunSettings.Drift ? 0 : 1, i => RunSettings.Drift = i == 0,
            "Check the compass now and then to keep your direction. There is none on roads and paths. Always on online and in contests.");

        Heading("Other");
        ChoiceRow("Rude words in the chat", "Hidden as stars, Swedish and English.", new[] { "Hide", "Show" },
            () => ChatFilter.On ? 0 : 1, i => ChatFilter.On = i == 0,
            "Sexual words, slurs and hard insults. Mild swearing is not hidden. Only for what you see.");
        ChoiceRow("Usage statistics", "Anonymous: how many play and what is played. No names.", OnOff,
            () => GameAnalytics.Enabled ? 0 : 1, i => GameAnalytics.SetEnabled(i == 0), "They help make the game better.");
    }

    // ---- Sound ----

    void BuildSound()
    {
        Header("Sound", "The top slider turns everything up or down.");
        SliderRow("All sounds", "", 0f, 1f, false, () => EscMenu.Volume, v => EscMenu.Volume = v, Percent);
        Heading("One by one");
        SoundRow(RunSettings.Sound.Nature, "Birds and owls", "", "Around you in the 3D run. Quiet while a menu is open.");
        SoundRow(RunSettings.Sound.Water, "Water", "Streams, and your steps in water and bogs.", "In the 3D run.");
        SoundRow(RunSettings.Sound.Steps, "Footsteps", "", "Your own, in the 3D run.");
        SoundRow(RunSettings.Sound.Voice, "Voice", "Groans and landings when you fall or jump.", "Your own, in the 3D run.");
        SoundRow(RunSettings.Sound.Beeps, "Beeps", "Start, controls and finish.", null);
        SoundRow(RunSettings.Sound.Menus, "Menus", "Button clicks and packs.", null);
        // Voice chat in multiplayer games (VoiceChat, 2027-01-01)
        voiceHeading = Heading("Voice chat");
        ChoiceRow("Voice chat", "Talk with the others in a multiplayer game.", OnOff,
            () => VoiceChat.Enabled ? 0 : 1, i => VoiceChat.Enabled = i == 0,
            "Off: you are not in the voice chat at all, and hear nobody. Your microphone always starts off in a new lobby; use the Talk key "
            + "(" + KeyBinds.Text(KeyBinds.Act.Talk) + ") or the Mic button.");
        ChoiceRow("Talk key", KeyBinds.Text(KeyBinds.Act.Talk) + ": change it under Key bindings.", new[] { "Hold", "On / off" },
            () => VoiceChat.KeyToggles ? 1 : 0, i => VoiceChat.KeyToggles = i == 1,
            "Hold: the others hear you while you hold the key. On / off: press it once and the microphone stays on, press it again and it is off (like the Mic button).");
        SliderRow("Voices", "How loud you hear the others.", 0f, 2f, false, () => VoiceChat.Volume, v => VoiceChat.Volume = v, Percent,
            "100 % is as loud as they speak. Players can also be muted one by one with the Voice button.");
        SliderRow("Your microphone", "How loud the others hear you.", 0f, 2f, false, () => VoiceChat.MicVolume, v => VoiceChat.MicVolume = v, Percent);
        RectTransform micRow = Row("Microphone", "The one the others hear you through.",
            "Automatic: the one the computer's sound settings use. All microphones show when you are in a lobby's voice chat.");
        Button pick = null;
        pick = CourseUI.Button("Pick", micRow, "", CourseUI.ButtonKind.Light, () => VoicePanel.PickMicrophone((RectTransform)pick.transform), 20);
        CourseUI.Size(pick, 52, 320);
        TextMeshProUGUI pickText = pick.GetComponentInChildren<TextMeshProUGUI>();
        pickText.textWrappingMode = TextWrappingModes.NoWrap;
        pickText.overflowMode = TextOverflowModes.Ellipsis;
        pick.gameObject.AddComponent<MicrophoneLabel>().label = pickText;
        Note(RunSounds.Credit);
    }

    void SoundRow(RunSettings.Sound kind, string name, string text, string tip) =>
        SliderRow(name, text, 0f, 1f, false, () => RunSettings.Volume(kind), v => RunSettings.SetVolume(kind, v), Percent, tip);

    // ---- 3D graphics ----

    void BuildGraphics()
    {
        Header("3D graphics", "Changes at once, also in the middle of a race.");
        var names = new string[4];
        for (int i = 0; i < names.Length; i++) names[i] = RunSettings.QualityName((RunSettings.Quality)i);
        ChoiceRow("Graphics", "High is for good laptops. Ultra needs a strong graphics card.", names,
            () => (int)RunSettings.Level, i => RunSettings.Level = (RunSettings.Quality)i,
            "Low: no shadows, plainer plants, flat bark. For weak computers. Medium: hard shadows, a sky with clouds, relief on bark and stones close by. "
            + "High: soft shadows further out, dense undergrowth, drifting clouds, sharp bark. "
            + "Ultra: sunbeams through the trees, true reflections in water, shadows far off that soften as in real life. "
            + "The green areas hide just as much on every level.");
        SliderRow("View distance", "How far you see. Shorten it first if the game lags.",
            RunSettings.ViewMin / RunSettings.ViewStep, RunSettings.ViewMax / RunSettings.ViewStep, true,
            () => Mathf.Round(RunSettings.ViewDistance / RunSettings.ViewStep), v => RunSettings.ViewDistance = v * RunSettings.ViewStep,
            v => Mathf.RoundToInt(v * RunSettings.ViewStep) + " m",
            "How far you see before the haze, on every graphics level. Over 600 m is for strong computers. On Ultra the shadows reach about half as far as you see.");
        ChoiceRow("When the computer cannot keep up", "A little softer picture for a while, or always the sharpest.", new[] { "Keep it smooth", "Always sharpest" },
            () => RunSettings.KeepSmooth ? 0 : 1, i => RunSettings.KeepSmooth = i == 0,
            "Keep it smooth: the 3D picture gets a little softer while the graphics card is behind, and sharp again when it has time. The map and the text always stay sharp.", true, 210f);
        ChoiceRow("Frame rate", "Shows how many pictures a second the game draws (" + KeyBinds.Text(KeyBinds.Act.FpsCounter) + ").", OnOff,
            () => PerfOverlay.Shown ? 0 : 1, i => PerfOverlay.Shown = i == 0, "In the top right corner of the screen.");
    }

    // ---- Key bindings (2026-11-29: every key in the game, KeyBinds; the ones that cannot be changed are shown as text) ----

    // The names of the groups in the list on the left
    static string ShortName(string group) => group == KeyBinds.Legs ? "Legs" : group == KeyBinds.Run3D ? "3D run" : group;

    const int LongestLine = 90;    // letters: a longer explanation only shows when the mouse rests on it

    void BuildKeys()
    {
        Header("Key bindings", "Click a key, then press the new one. Esc keeps the old key, Backspace takes a second key away.", 250f);
        HeaderButton("Reset all keys", CourseUI.ButtonKind.Light, () =>
        {
            rebinding = null;
            KeyBinds.ResetAll();
            ShowKeys();
        }, "Every key back to how it was from the start.");

        foreach (string group in KeyBinds.Groups)
        {
            Heading(group, ShortName(group));
            if (group == KeyBinds.RouteChoice) RouteChoiceKeys();
            foreach (KeyBinds.Bind bind in KeyBinds.All)
            {
                if (bind.group != group) continue;
                KeyBinds.Act act = bind.act;
                var keys = new List<KeyRow>();
                for (int slot = 0; slot < 2; slot++)
                {
                    int s = slot;
                    keys.Add(new KeyRow
                    {
                        get = () => KeyBinds.Get(act, s),
                        set = key => KeyBinds.Set(act, s, key),
                        allowMouse = bind.allowMouse,
                        leftMouse = bind.leftMouse,
                        second = s == 1,
                    });
                }
                KeysRow(bind.label, bind.tip, keys);
            }
            foreach (var f in KeyBinds.Fixed)
            {
                if (f.group != group) continue;
                RectTransform row = Row(f.label, "", "This key cannot be changed.");
                TextMeshProUGUI text = CourseUI.Text("Keys", row, f.keys, 20, CourseUI.InkMuted, FontStyles.Normal, TextAlignmentOptions.MidlineRight);
                CourseUI.Size(text, 46, 440);
            }
        }
        ShowKeys();
    }

    void RouteChoiceKeys()
    {
        foreach (int colour in RouteChoiceGame.LeftToRight)
        {
            int c = colour;
            RectTransform row = KeysRow(RouteChoiceGame.ColourNames[c] + " route", "", new List<KeyRow>
            {
                new KeyRow { get = () => RouteChoiceGame.Key(c), set = key => RouteChoiceGame.SetKey(c, key) },
            });
            Image swatch = CourseUI.Panel("Colour", row, RouteChoiceGame.Colours[c]);
            CourseUI.Size(swatch, 20, 44);
            swatch.transform.SetAsFirstSibling();
        }
        var hide = new List<KeyRow>();
        for (int which = 0; which < 2; which++)
        {
            int w = which;
            hide.Add(new KeyRow { get = () => RouteChoiceGame.HideKey(w), set = key => RouteChoiceGame.SetHideKey(w, key), allowMouse = true, second = w == 1 });
        }
        KeysRow("Hide the routes (hold)", "Hold to see the clean map without the route lines.", hide);
    }

    RectTransform KeysRow(string name, string text, List<KeyRow> keys)
    {
        bool brief = string.IsNullOrEmpty(text) || text.Length <= LongestLine;
        RectTransform row = Row(name, brief ? text : "", brief ? null : text);
        RectTransform group = CourseUI.Rect("Keys", row);
        CourseUI.Row(group.gameObject, 8, new RectOffset(0, 0, 0, 0)).childForceExpandHeight = false;
        foreach (KeyRow key in keys)
        {
            KeyRow k = key;
            k.button = CourseUI.Button("Key", group, "", CourseUI.ButtonKind.Light, () => StartRebind(k), 20);
            CourseUI.Size(k.button, 46, 180);
            keyRows.Add(k);
        }
        return row;
    }

    // ---- Lobby (2026-11-19: the host's settings, HostSettings; every change counts at once for everyone, also in the race) ----

    // Who one is: alone (one's own settings, for the next lobby), the host, one of the others (can only look), or in the Monday
    // relay, which has no host: there everyone can suggest a change and the lobby votes on it (MondayRelayChanges)
    enum Role { Alone, Host, Guest, Suggest }

    Role lobbyRole;
    HostSettings.Values suggestion;

    static Role LobbyRole() => NetworkPlayer.Local == null ? Role.Alone : MondayRelay.Active ? Role.Suggest
        : CompetitionFlow.LocalIsHost() ? Role.Host : Role.Guest;

    HostSettings.Values Lobby => lobbyRole == Role.Suggest ? suggestion : lobbyRole == Role.Guest ? HostSettings.Current : HostSettings.Mine;

    void Change(HostSettings.Values values)
    {
        if (lobbyRole == Role.Suggest) suggestion = values;
        else if (lobbyRole != Role.Guest) HostSettings.Mine = values;
    }

    void BuildLobby()
    {
        lobbyRole = LobbyRole();
        if (lobbyRole == Role.Suggest)
        {
            suggestion = HostSettings.Current;
            Header("Lobby", "Change something and press Suggest: everyone in the lobby votes on it.", 250f);
            HeaderButton("Suggest", CourseUI.ButtonKind.Primary, () =>
            {
                string problem = MondayRelayChanges.Suggest(suggestion);
                if (problem != null) UIToast.Show(problem, 3f);
                else Close();
            }, "Asks everyone in the lobby.");
        }
        else if (lobbyRole == Role.Guest) Header("Lobby", "The host's settings. Only the host can change them.");
        else
        {
            Header("Lobby", lobbyRole == Role.Host ? "Only the host changes these. They count for everyone at once." : "For the lobbies where you are the host.", 250f);
            HeaderButton("Defaults", CourseUI.ButtonKind.Light, () => HostSettings.Mine = HostSettings.Defaults, "All of these back to how they were from the start.");
        }

        // (2027-01-02, Anders: here and not among the many buttons of "Run it yourself". Not in the Monday relay, which is in 2D)
        if (lobbyRole != Role.Suggest)
        {
            Heading("Voice chat", "Voice chat");
            ChoiceRow("Out running in 3D, you hear", "Only those near: within " + VoiceChat.NearReach + " m, louder the closer they are. Those who watch hear the runners they follow, "
                + "but the runners don't hear them. For the mass start and the relay.",
                new[] { "Everyone", "Only those near" }, () => Lobby.nearVoice ? 1 : 0,
                i => { HostSettings.Values v = Lobby; v.nearVoice = i == 1; Change(v); }, null, lobbyRole != Role.Guest, 185f);
        }

        Heading("Speed", "Speed");
        LobbySlider("Race speed on the map", "How fast the 2D runners run. 3D always has its own pace.",
            HostSettings.MinRaceSpeed, HostSettings.MaxRaceSpeed, v => v.raceSpeedTenths, (v, x) => { v.raceSpeedTenths = x; return v; }, Times);
        LobbySlider("Running speed on TV", "While a TV control is on, times real running pace.",
            HostSettings.MinTvSpeed, HostSettings.MaxTvSpeed, v => v.tvSpeedTenths, (v, x) => { v.tvSpeedTenths = x; return v; }, Times);

        Heading("TV controls in relays", "TV controls in relays");
        LobbySlider("Length of every TV shot", "Shorter shots make the relay go faster.",
            HostSettings.MinShotPercent / 10, HostSettings.MaxShotPercent / 10, v => v.tvShotPercent / 10, (v, x) => { v.tvShotPercent = x * 10; return v; }, x => x * 10 + " %");
        ShownSlider("Runners shown at every TV control", "Only the first ones to get there are filmed.", v => v.tvControlShown, (v, x) => { v.tvControlShown = x; return v; });
        LobbySwitch("Start of every leg on TV", "Off: only the start of the first leg.", v => v.tvStartEveryLeg, (v, on) => { v.tvStartEveryLeg = on; return v; });
        ShownSlider("Runners shown at the start", "Only the first ones off are filmed.", v => v.tvStartShown, (v, x) => { v.tvStartShown = x; return v; });
        LobbySwitch("Finish of every leg on TV", "Off: only the finish of the last leg.", v => v.tvFinishEveryLeg, (v, on) => { v.tvFinishEveryLeg = on; return v; });
        ShownSlider("Runners shown at the finish", "Only the first ones in are filmed.", v => v.tvFinishShown, (v, x) => { v.tvFinishShown = x; return v; });

        // The Monday relay has no game modes
        if (lobbyRole == Role.Suggest) return;
        Heading("Game modes", "Game modes");
        LobbySlider("Bears per player and leg", "Bears: how many everyone can hide on every leg.",
            1, HostSettings.MaxPerLeg, v => v.bearsPerLeg, (v, x) => { v.bearsPerLeg = x; return v; }, x => x.ToString());
        LobbySlider("Control moves per player and leg", "Move a control: how many everyone can move on every leg.",
            1, HostSettings.MaxPerLeg, v => v.movesPerLeg, (v, x) => { v.movesPerLeg = x; return v; }, x => x.ToString());
    }

    static string Times(int tenths) => Decimal(tenths / 10f) + "x";

    void LobbySlider(string name, string text, int min, int max, Func<HostSettings.Values, int> get, Func<HostSettings.Values, int, HostSettings.Values> set, Func<int, string> say) =>
        SliderRow(name, text, min, max, true, () => get(Lobby), x => Change(set(Lobby, Mathf.RoundToInt(x))), x => say(Mathf.RoundToInt(x)), null, lobbyRole != Role.Guest);

    // The first 1 to 10, or everyone (saved as 0) furthest to the right
    void ShownSlider(string name, string text, Func<HostSettings.Values, int> get, Func<HostSettings.Values, int, HostSettings.Values> set) =>
        LobbySlider(name, text, 1, HostSettings.MaxShown + 1, v => get(v) == 0 ? HostSettings.MaxShown + 1 : get(v),
            (v, x) => set(v, x > HostSettings.MaxShown ? 0 : x), x => x > HostSettings.MaxShown ? "All" : "Top " + x);

    void LobbySwitch(string name, string text, Func<HostSettings.Values, bool> get, Func<HostSettings.Values, bool, HostSettings.Values> set) =>
        ChoiceRow(name, text, OnOff, () => get(Lobby) ? 0 : 1, i => Change(set(Lobby, i == 0)), null, lobbyRole != Role.Guest);
}
