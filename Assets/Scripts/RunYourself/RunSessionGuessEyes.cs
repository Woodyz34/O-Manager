using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// "Where did you start?" through another player's eyes (2026-12-31, Anders: "se vad han gör och även vad han är i kartan med sin mus").
// Those who are out, and those who came while the game was on, click a name and see all that player sees: the 3D world with its head and
// zoom, and its map as it has it, with the mouse on it and the pins. In elimination one goes between this and the page with
// everybody's pins; in the other games between this and running round oneself.
// A player tells all this only while somebody watches it (run3dWatch): else nothing is sent.
public partial class RunSession
{
    // In run3dFlags: tells what it sees, has the mouse on the big map (FlagMapUp: it is open), has a pin on it that is not a guess yet
    const int FlagEyes = 1 << 21, FlagEyeMouse = 1 << 22, FlagEyePin = 1 << 23;

    // ---- The one who plays ----

    bool eyesTold;

    // Every frame
    void TellEyes()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (!Told(local) || !local.Object.HasStateAuthority) return;
        bool plays = guessPlaying && !guessShown && GuessIn && player != null && lead.Stage == GuessPlaceGame.Stage.Play && lead.Round == guessRound;
        if (!plays || !WatchedByOthers(local))
        {
            if (!eyesTold) return;
            eyesTold = false;
            local.run3dFlags = 0;
            return;
        }
        eyesTold = true;
        local.SetRun3dAt(player.e, player.n);
        local.run3dYaw = player.yaw;
        local.run3dPitch = player.pitch;
        local.run3dSpeed = player.speed;
        local.guessEyeZoom = guessZoom;
        int flags = FlagEyes | (player.OverTunnel ? FlagOver : 0) | (player.Fallen ? FlagFallen : 0);
        if (guessMapOpen)
        {
            flags |= FlagMapUp;
            local.guessEyeMap = guessMap.Eye;
            if (guessMap.MouseAt(out Vector2 mouse))
            {
                flags |= FlagEyeMouse;
                local.guessEyeMouse = mouse;
            }
        }
        if (guessHasPin && !guessDone)
        {
            flags |= FlagEyePin;
            local.guessEyePin = guessMap.PartOf(guessPin);
        }
        if (local.run3dFlags != flags) local.run3dFlags = flags;
    }

    // ---- The one who watches ----

    NetworkPlayer eyes;                 // the one whose eyes these are
    bool eyesFree;                      // runs round itself instead (not in elimination)
    GameObject eyesPage;
    TextMeshProUGUI eyesName, eyesUnder, eyesClock;
    CompassStrip eyesCompass;
    RectTransform eyesList;
    GuessMapView eyesMap;
    RectTransform eyesHand;
    bool eyesMapOpen, eyesReady, eyesPlaced, eyesHandOn;
    Vector2 eyesAt, eyesHandAt;         // the runner, from the round's start; the mouse, as a part of the map
    Vector3 eyesMapAt;
    float eyesPitch, eyesZoom, eyesWaited, eyesListAt;
    int eyesFrame = -1;
    string eyesListShown, eyesPinsShown;
    readonly NetGlide eyesGlide = new NetGlide();

    // Plays this round, and can be watched
    bool HasEyes(NetworkPlayer p) => Told(p) && !p.Object.HasStateAuthority && NetworkPlayer.Races(p) && !LinkWatch.Lost(p)
        && (guessKnock ? KnockIn(p) : Alive(p)) && p.guessState >> 2 == guessRound;

    NetworkPlayer FirstEyes() => Players().Find(HasEyes);

    void OpenEyes(NetworkPlayer p)
    {
        if (GuessIn || !guessPlaying || player == null || world == null || !HasEyes(p)) return;
        if (eyesPage == null)
        {
            CloseGuessPages();
            guessPlayPage.SetActive(false);
            BuildEyes();
            player.cam.enabled = true;
            player.puppet = true;
            guessMapOpen = false;
        }
        eyesFree = false;
        eyes = p;
        eyesReady = eyesPlaced = false;
        eyesWaited = 0f;
        eyesListAt = 0f;
        eyesPinsShown = null;
        eyesFrame = -1;
        eyesName.text = BearMode.Name(p);
        NetworkPlayer local = NetworkPlayer.Local;
        if (Told(local) && local.Object.HasStateAuthority) local.run3dWatch = p.Object.StateAuthority.PlayerId + 1;
        guessLoad.Say(BearMode.Name(p), "You see what " + BearMode.Name(p) + " sees");
    }

    // Those who only watch are with somebody from the beginning, if they have not chosen to run round themselves. (It can take a moment
    // before the others have told that they are in the new round)
    void WatchFirst()
    {
        if (GuessIn || eyesFree || eyesPage != null || !Online) return;
        NetworkPlayer first = FirstEyes();
        if (first != null) OpenEyes(first);
    }

    // (called whenever another page comes)
    void CloseEyes()
    {
        if (eyesPage == null) return;
        Destroy(eyesPage);
        eyesPage = null;
        eyesMap = null;
        eyes = null;
        guessLoad.Hide();
        NetworkPlayer local = NetworkPlayer.Local;
        if (Told(local) && local.Object.HasStateAuthority) local.run3dWatch = 0;
        if (player == null) return;
        player.puppet = player.puppetFallen = false;
        player.puppetSpeed = player.speed = 0f;
        guessZoom = guessZoomWanted = 1f;
    }

    // Elimination: the page with everybody's pins; else out in the world oneself, from where the other one was
    void LeaveEyes(bool chosen = true)
    {
        CloseEyes();
        if (guessKnock)
        {
            ShowKnockWatch();
            return;
        }
        if (chosen) eyesFree = true;
        guessPlayPage.SetActive(true);
        OpenGuessMap(false);
        guessListShown = null;
        guessListAt = 0f;
        GuessSay(EyesHint, 4f);
    }

    static string EyesHint => "Press " + KeyBinds.Text(KeyBinds.Act.GpsView) + " to see what the others see";

    void BuildEyes()
    {
        eyesPage = Page("Eyes");
        Transform page = eyesPage.transform;
        Image title = Chip("Who", page, new Vector2(0f, 1f), new Vector2(28f, -20f), new Vector2(440f, 92f));
        eyesName = CourseUI.Text("Name", title.transform, "", 30, Color.white, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(eyesName.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -9f), new Vector2(396f, 40f));
        eyesName.richText = false;
        eyesUnder = CourseUI.Text("Under", title.transform, "", 21, GuessInk, FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Place(eyesUnder.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -50f), new Vector2(396f, 30f));
        foreach (TextMeshProUGUI t in new[] { eyesName, eyesUnder })
        {
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
        }
        eyesCompass = CompassStrip.Create(page);
        Image clock = Chip("Clock", page, new Vector2(0.5f, 1f), new Vector2(0f, -84f), new Vector2(168f, 58f));
        eyesClock = CourseUI.Text("Time", clock.transform, "", 36, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Stretch(eyesClock.rectTransform);

        // Everybody one can watch, down the left side: clear of the big map
        Image box = Chip("Players", page, new Vector2(0f, 1f), new Vector2(28f, -126f), new Vector2(440f, 730f));
        box.raycastTarget = true;
        eyesList = CourseUI.ScrollList("List", box.transform, out ScrollRect scroll);
        CourseUI.Stretch((RectTransform)scroll.transform, 12, 8, 12, 12);
        CourseUI.Column(eyesList.gameObject, 6, new RectOffset(0, 10, 0, 0));
        FastScroll.Add(scroll);
        eyesListShown = null;

        eyesMap = GuessMapView.Create(page);
        eyesMap.interactive = false;
        eyesMap.Show(mapDef);
        eyesHand = eyesMap.AddHand();
        eyesMapOpen = false;

        Button back = CourseUI.Button("Leave the eyes", page, (guessKnock ? "Everybody on the map" : GuessMoves ? "Run around yourself" : "Look around yourself") + "  <color=#5B7563>" + KeyBinds.Text(KeyBinds.Act.GpsView) + "</color>",
            CourseUI.ButtonKind.Light, () => LeaveEyes(), 25);
        back.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.94f);
        CourseUI.Place((RectTransform)back.transform, Vector2.zero, Vector2.zero, new Vector2(28f, 28f), new Vector2(440f, 64f));
    }

    // Every frame while somebody is watched
    void EyesTick(float dt)
    {
        if (!menuOpen && KeyBinds.Down(KeyBinds.Act.GpsView))
        {
            LeaveEyes();
            return;
        }
        if (!HasEyes(eyes))
        {
            NetworkPlayer next = FirstEyes();
            if (next == null)
            {
                LeaveEyes(false);
                return;
            }
            OpenEyes(next);
        }
        CoursePoint start = lead.Spot;
        int flags = eyes.run3dFlags;
        bool told = (flags & FlagEyes) != 0;
        Vector2 at = eyes.Run3dFrom(start.e, start.n);
        if (told)
        {
            // Another place all at once (just chosen, or it went back to the start): there at once
            bool jump = !eyesPlaced || (at - eyesAt).sqrMagnitude > 400f;
            if (jump)
            {
                if (!eyesPlaced || (at - eyesAt).sqrMagnitude > 1600f)
                {
                    eyesReady = false;
                    eyesWaited = 0f;
                }
                eyesAt = at;
                eyesGlide.Reset();
                player.yaw = eyes.run3dYaw;
                eyesPitch = eyes.run3dPitch;
                eyesZoom = Mathf.Max(1f, eyes.guessEyeZoom);
                eyesPlaced = true;
            }
            else eyesAt = eyesGlide.Step(eyesAt, at, Time.unscaledTime, dt, 12f);
            float follow = 1f - Mathf.Exp(-dt * 14f);
            player.yaw = Mathf.LerpAngle(player.yaw, eyes.run3dYaw, follow);
            eyesPitch = Mathf.LerpAngle(eyesPitch, eyes.run3dPitch, follow);
            eyesZoom = Mathf.Lerp(eyesZoom, Mathf.Max(1f, eyes.guessEyeZoom), follow);
        }
        if (eyesPlaced)
        {
            player.e = start.e + eyesAt.x;
            player.n = start.n + eyesAt.y;
            player.pitch = eyesPitch;
            player.SetOver((flags & FlagOver) != 0);
            player.puppetSpeed = told ? eyes.run3dSpeed : 0f;
            player.puppetFallen = (flags & FlagFallen) != 0;
            player.cam.fieldOfView = 2f * Mathf.Atan(Mathf.Tan(GuessFov * 0.5f * Mathf.Deg2Rad) / eyesZoom) * Mathf.Rad2Deg;
            player.Tick(Time.deltaTime);
            eyesCompass.Set(player.yaw);
        }
        if (!eyesReady)
        {
            // The world round it is built behind the sheet
            eyesWaited += dt;
            float share = eyesPlaced ? world.Ready(player.e, player.n, 70f) : 0f;
            guessLoad.Set("You see what " + BearMode.Name(eyes) + " sees", share);
            if (eyesPlaced && share >= 1f && eyesWaited > 0.15f || eyesWaited > 8f)
            {
                eyesReady = true;
                guessLoad.Hide();
            }
        }
        EyesMap(flags, dt);
        EyesWords();
    }

    // Its map as it has it
    void EyesMap(int flags, float dt)
    {
        bool open = (flags & FlagMapUp) != 0, done = MarkOf(eyes, guessRound) >= GuessPlaceGame.Mark.NoGuess;
        int frame = !open ? 0 : done ? 1 : 2;
        bool opened = open && (!eyesMapOpen || eyesFrame < 0);
        eyesMapOpen = open;
        if (frame != eyesFrame)
        {
            // (the same sizes as in OpenGuessMap)
            eyesFrame = frame;
            if (open) eyesMap.Frame(new Vector2(1f, 0f), new Vector2(-28f, done ? 24f : 110f), new Vector2(1216f, done ? 902f : 816f));
            else
            {
                eyesMap.Frame(new Vector2(1f, 0f), new Vector2(-28f, 28f), new Vector2(340f, 390f));
                eyesMap.FitWhole();
            }
        }
        if (open)
        {
            Vector3 to = eyes.guessEyeMap;
            float k = opened ? 1f : 1f - Mathf.Exp(-dt * 14f);
            if (to.z > 0f)
            {
                float close = opened || eyesMapAt.z <= 0f ? to.z : eyesMapAt.z * Mathf.Pow(to.z / eyesMapAt.z, k);
                Vector2 middle = Vector2.Lerp(eyesMapAt, to, k);
                eyesMapAt = new Vector3(middle.x, middle.y, close);
                eyesMap.Eye = eyesMapAt;
            }
        }

        // The pins: the one it has put there, its guess, and in teams those of its mates
        bool pending = (flags & FlagEyePin) != 0, guessed = HasPinNow(eyes);
        var mates = guessTeams && eyes.guessTeam > 0 ? Players().FindAll(p => p != eyes && p.guessTeam == eyes.guessTeam && HasPinNow(p)) : new List<NetworkPlayer>();
        var sign = new System.Text.StringBuilder(open + "|" + (pending ? eyes.guessEyePin.ToString("R") : "") + "|" + (guessed ? eyes.guessPinE + "," + eyes.guessPinN + "," + eyes.guessMetres : ""));
        foreach (NetworkPlayer p in mates) sign.Append('|').Append(p.guessPinE).Append(',').Append(p.guessPinN);
        if (sign.ToString() != eyesPinsShown)
        {
            eyesPinsShown = sign.ToString();
            eyesMap.ClearMarks();
            if (guessSetup.level == GuessPlaceGame.Level.Easy)
            {
                GuessPlaceGame.Ring(mapDef, lead.Spot, guessRound, out CoursePoint middle, out double radius);
                eyesMap.AddRing(middle, radius, new Color(0.72f, 0.05f, 0.5f));
            }
            List<NetworkPlayer> all = Players();
            foreach (NetworkPlayer p in mates) eyesMap.AddPin(new CoursePoint(p.guessPinE / 100.0, p.guessPinN / 100.0), ColourOf(p, all.IndexOf(p)), false, open ? BearMode.Name(p) : null, 44f);
            Color colour = ColourOf(eyes, all.IndexOf(eyes));
            // (in teams the pin is told to the team as it is placed: that one is it)
            if (guessed && (guessKnock || !pending)) eyesMap.AddPin(new CoursePoint(eyes.guessPinE / 100.0, eyes.guessPinN / 100.0), colour, false, open && guessKnock ? Metres(eyes.guessMetres) : null, 48f);
            if (pending) eyesMap.AddPin(eyesMap.PlaceOf(eyes.guessEyePin), colour, false, null, 50f);
        }

        // The mouse
        bool hand = open && (flags & FlagEyeMouse) != 0;
        if (eyesHand.gameObject.activeSelf != hand) eyesHand.gameObject.SetActive(hand);
        if (hand)
        {
            eyesHandAt = !eyesHandOn ? eyes.guessEyeMouse : Vector2.Lerp(eyesHandAt, eyes.guessEyeMouse, 1f - Mathf.Exp(-dt * 18f));
            eyesMap.PutHand(eyesHand, eyesHandAt);
        }
        eyesHandOn = hand;
    }

    // The clock, how it goes for the one watched, and the names to choose from
    void EyesWords()
    {
        float left = guessKnock ? knockRest : guessLeft;
        bool timed = left < float.MaxValue;
        GameObject chip = eyesClock.transform.parent.gameObject;
        if (chip.activeSelf != timed) chip.SetActive(timed);
        if (timed)
        {
            string text = Clock(left);
            if (eyesClock.text != text) eyesClock.text = text;
        }
        if (Time.unscaledTime < eyesListAt) return;
        eyesListAt = Time.unscaledTime + 0.25f;
        var order = new List<NetworkPlayer>();
        var says = new List<string>();
        if (guessKnock)
        {
            foreach (KnockSeat s in KnockSeats())
            {
                if (!HasEyes(s.p)) continue;
                order.Add(s.p);
                says.Add(s.has ? Metres(s.metres) : "no guess");
                if (s.p == eyes) SetText(eyesUnder, RoundName + "  ·  " + (s.has ? Metres(s.metres) : "no guess") + "  ·  " + Guesses(s.shots) + " left");
            }
        }
        else
        {
            foreach (NetworkPlayer p in Players())
            {
                if (!HasEyes(p)) continue;
                order.Add(p);
                bool done = MarkOf(p, guessRound) >= GuessPlaceGame.Mark.NoGuess;
                says.Add(done ? "guessed" : guessLives ? Many(p.guessLife) + " life" : Many(p.guessTotal) + " p");
                if (p == eyes) SetText(eyesUnder, RoundName + "  ·  " + (done ? "has guessed" : guessLives ? Many(p.guessLife) + " life left" : Many(p.guessTotal) + " points"));
            }
        }
        var sign = new System.Text.StringBuilder();
        for (int i = 0; i < order.Count; i++) sign.Append(order[i].Object.StateAuthority.PlayerId).Append(order[i] == eyes ? "*" : ":").Append(says[i]).Append(',');
        if (sign.ToString() == eyesListShown) return;
        eyesListShown = sign.ToString();
        foreach (Transform child in eyesList) Destroy(child.gameObject);
        List<NetworkPlayer> all = Players();
        for (int i = 0; i < order.Count; i++) AddEyesRow(order[i], says[i], all.IndexOf(order[i]));
        // No taller than the names need
        ((RectTransform)eyesList.GetComponentInParent<ScrollRect>().transform.parent).sizeDelta = new Vector2(440f, Mathf.Min(730f, order.Count * 54f + 18f));
    }

    static void SetText(TextMeshProUGUI at, string text)
    {
        if (at.text != text) at.text = text;
    }

    void AddEyesRow(NetworkPlayer p, string says, int index)
    {
        bool on = p == eyes;
        Image row = CourseUI.Panel("Player", eyesList, on ? new Color(1f, 1f, 1f, 0.26f) : new Color(1f, 1f, 1f, 0.07f));
        CourseUI.Size(row, 48f);
        Button button = row.gameObject.AddComponent<Button>();
        button.targetGraphic = row;
        button.onClick.AddListener(() => { if (p != eyes) OpenEyes(p); });
        HoverTip.Add(button, "See what " + BearMode.Name(p) + " sees");
        Dot(row, ColourOf(p, index), 16f, 15f);
        TextMeshProUGUI name = Put(row, BearMode.Name(p), 23, Color.white, 46f, 0f, 210f, 48f, TextAlignmentOptions.MidlineLeft);
        name.richText = false;
        name.overflowMode = TextOverflowModes.Ellipsis;
        Put(row, says, 21, on ? Color.white : GuessInk, -16f, 0f, 130f, 48f, TextAlignmentOptions.MidlineRight);
    }
}
