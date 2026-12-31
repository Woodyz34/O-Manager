using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Run it yourself online: watching the others after the finish (2026-11-19, Anders). Waiting at the finish for the
// rest was dull, so a list of the runners shows on the left (only after the finish; while running it would only take
// up the screen). Click a runner to see through their eyes: their head, their map when they hold it up (the leg they
// look at, turned, zoomed and dragged as they have it), their running. The list says how far everyone has got ("Leg 3 of 7") and the
// times of those in. The clock is the race clock everyone shares (everyone started together).
// Someone is always followed (2026-12-26, Anders: "man vill alltid kolla på en person"): the first runner still out at
// once, another when that one is in or leaves. Only when there is nobody at all does the camera stand by itself.
public partial class RunSession
{
    Canvas watchCanvas;
    RectTransform watchList;
    TextMeshProUGUI watchTitle;
    NetworkPlayer watching;
    float nextWatchRefresh;
    float watchedDoneSince = -1f;
    float shownPitch;
    RectTransform watchCard;
    Button watchTab;
    static readonly float[] WatchWidths = { 300f, 400f, 520f, 640f };
    int watchWidthStep = 1;
    bool watchOpen = true;
    float watchSlide = 1f;       // 1 = pushed out, 0 = pushed in
    int inOrder;                 // controls punched in order so far (for "Leg 3 of 7" on the others' lists)
    int watchedPunched;          // the controls the runner watched had punched, to beep when they punch the next
    bool watchedIn;              // the runner watched was in, to beep once at their finish

    bool Watching => watching != null && remotes.ContainsKey(watching);

    // The list of runners on the left, built when this runner is in and others still run
    void OpenWatchList()
    {
        if (watchCanvas != null) return;
        watchCanvas = new GameObject("Run watch", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
        watchCanvas.transform.SetParent(transform, false);
        watchCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        watchCanvas.sortingOrder = 60;
        own.Add(watchCanvas);
        ScreenSettings.Fit(watchCanvas.GetComponent<CanvasScaler>());

        // Flush against the left edge like a leaderboard (2026-11-23): can be pushed in and out with the tab on its
        // right edge, and made narrower or wider with the - and + buttons
        Image card = CourseUI.CardPanel("Runners", watchCanvas.transform);
        watchCard = card.rectTransform;
        watchCard.anchorMin = new Vector2(0f, 0f);
        watchCard.anchorMax = new Vector2(0f, 1f);
        watchCard.pivot = new Vector2(0f, 0.5f);
        watchCard.sizeDelta = new Vector2(WatchWidths[watchWidthStep], -200f);
        watchCard.anchoredPosition = new Vector2(watchOpen ? 0f : -WatchWidths[watchWidthStep], 0f);
        watchSlide = watchOpen ? 1f : 0f;
        card.gameObject.AddComponent<MakesRoomForChat>();

        watchTitle = CourseUI.Text("Title", card.transform, "Watch a runner", 28, CourseUI.Ink, FontStyles.Bold);
        RectTransform titleRect = watchTitle.rectTransform;
        titleRect.anchorMin = new Vector2(0f, 1f);
        titleRect.anchorMax = new Vector2(1f, 1f);
        titleRect.pivot = new Vector2(0.5f, 1f);
        titleRect.offsetMin = new Vector2(18f, watchOnly ? -86f : -112f);
        titleRect.offsetMax = new Vector2(-104f, -14f);
        watchTitle.richText = true;

        Button smaller = CourseUI.IconButton("Smaller", card.transform, CourseUI.Icon.Minus, CourseUI.ButtonKind.Light, () => ResizeWatch(-1), 20);
        CourseUI.Place((RectTransform)smaller.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-54f, -22f), new Vector2(42f, 42f));
        HoverTip.Add(smaller, "Make the list narrower");
        Button larger = CourseUI.IconButton("Larger", card.transform, CourseUI.Icon.Plus, CourseUI.ButtonKind.Light, () => ResizeWatch(1), 20);
        CourseUI.Place((RectTransform)larger.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-8f, -22f), new Vector2(42f, 42f));
        HoverTip.Add(larger, "Make the list wider");

        Button tab = CourseUI.IconButton("Tab", card.transform, CourseUI.Icon.Arrow, CourseUI.ButtonKind.Secondary, () => { watchOpen = !watchOpen; }, 22);
        watchTab = tab;
        CourseUI.Place((RectTransform)tab.transform, new Vector2(1f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(46f, 120f));
        HoverTip.Add(tab, "Show or hide the list");

        watchList = CourseUI.ScrollList("List", card.transform, out ScrollRect scroll);
        RectTransform viewport = scroll.GetComponent<RectTransform>();
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(14f, 16f);
        viewport.offsetMax = new Vector2(-28f, watchOnly ? -96f : -122f);
        CourseUI.Column(watchList.gameObject, 6, new RectOffset(0, 0, 0, 6));
        FastScroll.Add(scroll)?.OnLightCard();
        nextWatchRefresh = 0f;
    }

    void ResizeWatch(int by)
    {
        watchWidthStep = Mathf.Clamp(watchWidthStep + by, 0, WatchWidths.Length - 1);
        if (watchCard != null) watchCard.sizeDelta = new Vector2(WatchWidths[watchWidthStep], watchCard.sizeDelta.y);
    }

    // Slides the list in and out of the screen edge
    void SlideWatch()
    {
        if (watchCard == null) return;
        watchSlide = Mathf.MoveTowards(watchSlide, watchOpen ? 1f : 0f, Time.unscaledDeltaTime * 5f);
        float eased = watchSlide * watchSlide * (3f - 2f * watchSlide);
        // Shorter while the chat is open under it
        float under = Mathf.Max(100f, watchOpen ? LobbyChat.TopLeftOf(WatchWidths[watchWidthStep]) + 14f : 0f);
        watchCard.sizeDelta = new Vector2(watchCard.sizeDelta.x, -100f - under);
        watchCard.anchoredPosition = new Vector2(-WatchWidths[watchWidthStep] * (1f - eased), (under - 100f) * 0.5f);
        CourseUI.PointIcon(watchTab, !watchOpen);
    }

    void CloseWatchList()
    {
        StopWatching();
        CloseGps();
        if (watchCanvas != null)
        {
            own.Remove(watchCanvas);
            Destroy(watchCanvas.gameObject);
        }
        watchCanvas = null;
        watchCard = null;
    }

    double ownE, ownN;
    float ownYaw;
    bool ownSaved, ownOver;

    void Watch(NetworkPlayer p)
    {
        if (p == null || p == NetworkPlayer.Local || !remotes.ContainsKey(p)) return;
        // Where this runner stands, to go back there when the watching stops
        if (!ownSaved && player != null)
        {
            ownE = player.e;
            ownN = player.n;
            ownYaw = player.yaw;
            ownOver = player.OverTunnel;
            ownSaved = true;
        }
        watching = p;
        watchedDoneSince = -1f;
        // Their punches from now on: no beep for those already made
        watchedPunched = p.run3dPunched;
        watchedIn = In(p);
        shownPitch = p.run3dPitch;
        nextWatchRefresh = 0f;
    }

    void StopWatching()
    {
        watching = null;
        if (player != null)
        {
            player.puppet = false;
            if (ownSaved)
            {
                player.e = ownE;
                player.n = ownN;
                player.yaw = ownYaw;
                player.SetOver(ownOver);
                player.speed = 0f;
            }
        }
        ownSaved = false;
        if (handMap != null) handMap.SetUp(false);
    }

    // Every frame after the finish: the list now and then, and the eyes of the runner watched
    void WatchTick(float dt)
    {
        if (watchCanvas == null) return;
        SlideWatch();
        // Live GPS: 3D / split / GPS (RunGps). In a relay not while one's own team is out: one
        // could tell the runner where to go (2026-12-30, Anders)
        if (relay == null) GpsTick(dt);
        else RelayGps(dt);
        if (Time.unscaledTime >= nextWatchRefresh)
        {
            nextWatchRefresh = Time.unscaledTime + 0.5f;
            FillWatchList();
        }
        if (!CanFollow(watching))
        {
            // Nobody followed yet, or the one followed left: on to someone else by itself
            NetworkPlayer other = NextRunner() ?? AnyRunner();
            if (other == null)
            {
                if (!ReferenceEquals(watching, null)) StopWatching();
                return;
            }
            Watch(other);
        }
        Remote r = remotes[watching];
        // Their beeps, heard as if standing beside them (2026-11-27, Anders): a control punched, and the finish
        BeepForWatched();

        // A runner who is in: stay a moment, then on to someone still running
        if (In(watching))
        {
            if (watchedDoneSince < 0f) watchedDoneSince = Time.unscaledTime;
            if (Time.unscaledTime - watchedDoneSince > 4f)
            {
                NetworkPlayer next = NextRunner();
                if (next != null)
                {
                    Watch(next);
                    return;
                }
                // Nobody is out: stays with this one, and looks again in a while
                watchedDoneSince = Time.unscaledTime - 3f;
            }
        }

        // The runner's eyes: our own camera put where they are, looking where they look
        player.puppet = true;
        player.e = r.shown.x;
        player.n = r.shown.y;
        player.yaw = r.yaw;
        player.SetOver(r.over);
        shownPitch = Mathf.LerpAngle(shownPitch, watching.run3dPitch, 1f - Mathf.Exp(-dt * 12f));
        player.pitch = shownPitch;
        player.puppetSpeed = In(watching) ? 0f : watching.run3dSpeed;
        player.puppetFallen = (watching.run3dFlags & FlagFallen) != 0;
        // Their map, when they hold it up: the leg they look at, turned as they have it
        bool up = (watching.run3dFlags & FlagMapUp) != 0 && !In(watching);
        if (handMap.Up != up) handMap.SetUp(up);
        handMap.Follow(watching.run3dMapLeg, watching.run3dMapTurn, watching.run3dMapAt, watching.run3dMapSize);
    }

    // The runner watched punched a control (run3dPunched went up) or came in (raceFinished): the same beep as their own
    void BeepForWatched()
    {
        if (sounds == null || watching == null) return;
        if (In(watching))
        {
            if (!watchedIn) sounds.Finish();
            watchedIn = true;
            watchedPunched = watching.run3dPunched;
            return;
        }
        int punched = watching.run3dPunched;
        // The finish counts in run3dPunched too, but its beep comes with raceFinished
        int controls = world != null ? world.FlagCount - 1 : int.MaxValue;
        if (punched > watchedPunched && watchedPunched < controls)
        {
            sounds.Punch();
            if (punchGlow != null) punchGlow.Pulse();
        }
        watchedPunched = punched;
    }

    // The first runner still out, after the one watched now in the list's order
    NetworkPlayer NextRunner()
    {
        List<NetworkPlayer> all = Players();
        int start = Mathf.Max(0, all.IndexOf(watching));
        for (int k = 1; k <= all.Count; k++)
        {
            NetworkPlayer p = all[(start + k) % all.Count];
            if (CanFollow(p) && !In(p)) return p;
        }
        return null;
    }

    // Someone to stay with when nobody is out any more
    NetworkPlayer AnyRunner()
    {
        foreach (NetworkPlayer p in Players()) if (CanFollow(p)) return p;
        return null;
    }

    // Still in the race and out in the forest (one still loading it has no place yet)
    bool CanFollow(NetworkPlayer p) => p != null && p != NetworkPlayer.Local && p.Object != null && p.Object.IsValid
        && (p.run3dFlags & FlagReady) != 0 && (relay == null || relay.MayWatch(p)) && remotes.TryGetValue(p, out Remote r) && r.placed;

    void FillWatchList()
    {
        foreach (Transform child in watchList) Destroy(child.gameObject);
        if (relay != null)
        {
            FillRelayList();
            return;
        }
        int legs = world != null ? world.FlagCount : 1;
        List<NetworkPlayer> all = Players();
        // Those in first, quickest first, the disqualified after them; then those still out, the furthest first
        all.Sort((a, b) =>
        {
            if (a.raceFinished != b.raceFinished) return a.raceFinished ? -1 : 1;
            if (a.raceFinished && a.raceDisqualified != b.raceDisqualified) return a.raceDisqualified ? 1 : -1;
            if (a.raceFinished) return a.relayTotals[0].CompareTo(b.relayTotals[0]);
            return b.run3dPunched.CompareTo(a.run3dPunched);
        });
        int inCount = 0;
        foreach (NetworkPlayer p in all) if (p.raceFinished) inCount++;
        // Someone who joined in the middle of the race has no clock of the race (it started before they came)
        // (on a line of its own: beside the - and + buttons its last figure was cut off, 2026-12-28, Anders)
        string clock = watchOnly ? "" : "\nRace clock " + RaceTime(gameSeconds * player.gameSpeed);
        watchTitle.text = "Watch a runner\n<size=70%><color=#5B7563>" + inCount + " of " + all.Count + " in" + clock + "</color></size>";

        int place = 0;
        foreach (NetworkPlayer p in all)
        {
            bool me = p == NetworkPlayer.Local;
            string name = p.nickName.ToString();
            if (string.IsNullOrWhiteSpace(name)) name = "Player " + p.Object.StateAuthority.PlayerId;
            string state;
            if (p.raceFinished && p.raceDisqualified) state = "DSQ  " + RaceTime(p.relayTotals[0]);
            else if (p.raceFinished)
            {
                place++;
                state = place + ".  " + RaceTime(p.relayTotals[0]);
            }
            else state = "Leg " + Mathf.Min(p.run3dPunched + 1, legs) + " of " + legs;
            bool on = p == watching;
            Color colour = me ? ColourOf(p, 0) : remotes.TryGetValue(p, out Remote r) ? r.track.color : ColourOf(p, 1);
            AddWatchRow(p, name + (me ? " (you)" : ""), state, colour, on, CanFollow(p));
        }
    }

    void AddWatchRow(NetworkPlayer p, string name, string state, Color colour, bool on, bool canWatch)
    {
        Image row = CourseUI.Panel("Row", watchList, on ? CourseUI.Forest : CourseUI.Soft);
        CourseUI.Size(row, 62);
        if (canWatch)
        {
            Button button = row.gameObject.AddComponent<Button>();
            button.targetGraphic = row;
            button.onClick.AddListener(() => Watch(p));
            HoverTip.Add(button, "See what " + name + " sees");
        }
        Image dot = CourseUI.Panel("Colour", row.transform, colour, false);
        CourseUI.Place(dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(14f, 14f));
        dot.raycastTarget = false;
        TextMeshProUGUI text = CourseUI.Text("Name", row.transform, "<b>" + name + "</b>\n<size=80%>" + state + "</size>", 22,
            on ? Color.white : CourseUI.Ink);
        text.richText = true;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        CourseUI.Stretch(text.rectTransform, 38, 10, 4, 4);
    }
}
