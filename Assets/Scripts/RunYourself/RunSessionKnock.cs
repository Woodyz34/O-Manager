using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Elimination in "Where did you start?" (2026-12-30, Anders; the numbers: GuessPlaceGame.Knock).
//   - Everyone has 5 guesses to begin with and one more for every round; those not used are kept. A guess tells at once how far off it was,
//     everybody sees how close everybody's best is, and the closest of one's guesses counts.
//   - Those furthest off when the round ends go out, few in the beginning and half of them at the end of a big game.
//     No guess at all: out. The last ones, five at most, play the final: the closest one wins.
//   - The round ends when the time is up, or as soon as none of those who would go out can do anything about it.
//   - Buy guesses (the host's choice): before a round, without seeing the place, guesses can be bought for a part of one's own time in it.
//   - Bluff (the host's choice): once in the game a player can hide the distance from the others for the rest of a round.
//   - Those who are out see everybody's pins and the start, and tip before every round who goes out in it. They can also leave, and are paid as they go.
// The rounds themselves are the same as in the other games (RunSessionGuess): here is what is different.
public partial class RunSession
{
    bool guessKnock;                        // this game is elimination
    int myShots;                            // guesses left
    int myBought;                           // of them bought for this round
    float knockRest;                        // what is left of the round's time (guessLeft: of one's own, less when guesses were bought)
    float knockSettledFor;                  // the host: so long none of those who go out could change it
    bool knockFinal;                        // this round is the final
    bool knockWatching;                     // the page for those who are out is up
    float knockLookAt;
    int knockDanger;                        // as this player stood the last time it was looked at (KnockDanger)

    // My guesses this round
    class KnockTry
    {
        public CoursePoint at;
        public float metres;
        public GuessMapView.Mark mark;
    }

    readonly List<KnockTry> knockTries = new List<KnockTry>();
    KnockTry knockBest;

    // Out for good, or lives: players leave the game as it goes on
    bool GuessGoesOut => guessLives || guessKnock;
    bool KnockBuys => guessKnock && guessSetup.buy;
    float KnockLimit => GuessPlaceGame.Setup.Seconds[guessSetup.time];
    // The time between two rounds when guesses are bought, and those who are out tip who goes next
    bool KnockBuying => guessKnock && lead.Stage == GuessPlaceGame.Stage.None && lead.Round > 1;

    // How a player stands in the round right now
    class KnockSeat
    {
        public NetworkPlayer p;
        public int id, shots, index;
        public bool me, has, done, hidden;
        public float metres;
        public bool Stuck => shots <= 0 || done;        // can not get any closer
    }

    // Still in the game: also when it has not told so in this round yet
    bool KnockIn(NetworkPlayer p)
    {
        if (!Alive(p)) return false;
        GuessRow row = guessRounds.Count > 0 ? guessRounds[guessRounds.Count - 1].rows.Find(r => r.id == p.Object.StateAuthority.PlayerId) : null;
        return row == null || row.life > 0;
    }

    // Everyone who is in, the closest first, those without a guess last
    List<KnockSeat> KnockSeats()
    {
        var seats = new List<KnockSeat>();
        int index = -1;
        foreach (NetworkPlayer p in Players())
        {
            index++;
            if (!KnockIn(p)) continue;
            bool here = p.guessState >> 2 == guessRound, me = p.Object.HasStateAuthority;
            seats.Add(new KnockSeat
            {
                p = p, id = p.Object.StateAuthority.PlayerId, index = index, me = me,
                shots = here ? p.guessShots : 1, done = here && MarkOf(p, guessRound) >= GuessPlaceGame.Mark.NoGuess,
                has = here && p.guessPinRound == guessRound, metres = p.guessMetres,
                // (those who are out see through it)
                hidden = !me && GuessIn && here && p.guessBluff == guessRound
            });
        }
        seats.Sort((a, b) => a.has != b.has ? b.has.CompareTo(a.has) : a.has && a.metres != b.metres ? a.metres.CompareTo(b.metres) : a.id.CompareTo(b.id));
        return seats;
    }

    // One who leaves in the middle of a round is one of those who go: how many stay was decided as it began
    int KnockOuts(int left) => Mathf.Max(0, left - Mathf.Max(1, lead.keep));

    // The host, as a round begins: how many stay after it
    void KnockDecide()
    {
        int left = Players().FindAll(KnockIn).Count;
        if (lead.Round == 1) lead.started = left;
        lead.keep = GuessPlaceGame.Knock.Keep(Mathf.Max(lead.started, left), left, lead.Round);
    }

    // None of those who would go out can get any closer: the others can only get closer still, so it is decided
    bool KnockSettled(List<KnockSeat> seats)
    {
        int outs = KnockOuts(seats.Count);
        for (int i = seats.Count - outs; i < seats.Count; i++) if (!seats[i].Stuck) return false;
        // (and nobody else is without a guess, which is out too, but could still make one)
        return !seats.Exists(s => !s.has && !s.Stuck);
    }

    // ---- The round ----

    void KnockBegin(int round)
    {
        myBought = 0;
        NetworkPlayer local = NetworkPlayer.Local;
        if (KnockBuys && Told(local) && local.guessBuy >> 4 == round) myBought = Mathf.Min(local.guessBuy & 15, GuessPlaceGame.Knock.MostBought);
        // (a computer that stood still for a round has still been given its guess)
        myShots = guessRound == 0 ? GuessPlaceGame.Knock.FirstGuesses + (round - 1) * GuessPlaceGame.Knock.GuessesEachRound
            : myShots + (round - guessRound) * GuessPlaceGame.Knock.GuessesEachRound;
        myShots += myBought;
        knockTries.Clear();
        knockBest = null;
        knockSettledFor = 0f;
        knockDanger = 0;
        // (a tip was made before the round)
        if (knockTipFor != round) knockTip = 0;
        knockWatching = false;
        // (for the loading page; the host says it as the round begins)
        knockFinal = GuessPlaceGame.Knock.Final(guessRounds.Count > 0 ? KnockLeft(guessRounds[guessRounds.Count - 1]) : Players().Count, round);
    }

    static int KnockLeft(GuessRound round) => round.sides.FindAll(r => r.life > 0 && !Gone(r)).Count;

    void KnockTimes()
    {
        knockFinal = lead.keep == 1;
        knockRest = guessLeft;
        guessLeft = Mathf.Max(10f, guessLeft - myBought * GuessPlaceGame.Knock.CostSeconds(KnockLimit));
    }

    // The Guess button: how far off it was is told at once, and the next one can be placed
    void KnockGuess()
    {
        if (guessDone || !GuessIn || !guessHasPin || myShots <= 0 || GuessCounting || !guessPlaying) return;
        float metres = (float)Apart(guessPin, lead.Spot);
        var made = new KnockTry { at = guessPin, metres = metres };
        bool better = knockBest == null || metres < knockBest.metres;
        knockTries.Add(made);
        myShots--;
        if (better) knockBest = made;
        NetworkPlayer local = NetworkPlayer.Local;
        if (Told(local) && local.Object.HasStateAuthority)
        {
            if (better)
            {
                TellPin(local);
                local.guessMetres = metres;
                local.guessPoints = GuessPlaceGame.Points(metres, mapDef);
            }
            local.guessShots = myShots;
        }
        if (sounds != null) sounds.Punch();
        guessHasPin = false;
        if (myPinMark != null) guessMap.Remove(myPinMark);
        myPinMark = null;
        DrawKnockTries();
        KnockButtons();
        // (what is said of the place among the others comes from there)
        List<KnockSeat> seats = KnockSeats();
        knockDanger = KnockDanger(seats, out string stands);
        GuessSay(better ? Metres(metres) + " from the start!\n<size=75%>" + stands + "</size>" : Metres(metres) + ": no closer\n<size=75%>Your best is still " + Metres(knockBest.metres) + "</size>", 4f);
        knockLookAt = 0f;
        guessListAt = 0f;
    }

    // No more this round: the time is up or the round is over. The guesses left are always kept (2026-12-31, Anders: no Done button)
    void KnockDone()
    {
        if (guessDone || !GuessIn) return;
        // A pin that lay there when the time ran out counts, for one who has not guessed at all
        if (knockBest == null && guessHasPin) KnockGuess();
        guessDone = true;
        Say(knockBest != null ? GuessPlaceGame.Mark.Guessed : GuessPlaceGame.Mark.NoGuess);
        OpenGuessMap(false);
    }

    // What a player's own frame has besides the usual: the round's clock, how one stands, the page for those who are out
    void KnockTick(float dt)
    {
        knockRest = Mathf.Max(0f, knockRest - dt);
        if (Time.unscaledTime < knockLookAt) return;
        knockLookAt = Time.unscaledTime + 0.25f;
        List<KnockSeat> seats = KnockSeats();
        bool settled = KnockSettled(seats);
        knockSettledFor = settled ? knockSettledFor + 0.25f : 0f;
        if (knockWatching)
        {
            FillKnockWatch(seats);
            return;
        }
        if (!GuessIn) return;
        int was = knockDanger;
        knockDanger = KnockDanger(seats, out string stands);
        KnockTitle(stands);
        if (settled && seats.Count > 1) GuessSay("It is decided!", 2f);
        // Somebody went past: now is the time for another guess
        else if (was < 2 && knockDanger == 2 && knockBest != null && !guessDone && myShots > 0)
        {
            GuessSay((knockFinal ? "Somebody is closer!" : "You go out as it stands!") + "\n<size=75%>You have " + Guesses(myShots) + " left</size>", 4f);
            if (sounds != null) sounds.StartBeep(false);
        }
    }

    // How this player stands, as far as it can see: 0 safe, 1 maybe (somebody bluffs), 2 out if the round ended now
    int KnockDanger(List<KnockSeat> seats, out string says)
    {
        int all = seats.Count, keep = all - KnockOuts(all), hidden = seats.FindAll(s => s.hidden).Count, at = seats.FindAll(s => !s.hidden).FindIndex(s => s.me);
        KnockSeat me = seats.Find(s => s.me);
        if (me == null || at < 0)
        {
            says = "";
            return 0;
        }
        if (!me.has)
        {
            says = "Without a guess you go out";
            return 1;
        }
        int best = at + 1, worst = best + hidden;
        string place = "You are " + CompetitionFlow.Ordinal(best) + (hidden > 0 ? " to " + CompetitionFlow.Ordinal(worst) : "") + " of " + all;
        int danger = best > keep ? 2 : worst > keep ? 1 : 0;
        says = place + (danger == 2 ? (knockFinal ? ": not enough as it stands" : ": you go out as it stands") : danger == 1 ? ": maybe safe" : knockFinal ? ": you win as it stands" : ": safe as it stands");
        return danger;
    }

    static string Guesses(int n) => n == 1 ? "1 guess" : n + " guesses";

    // ---- A round that is over before its time ----

    KnockEnding knockEnding;
    int knockEndedFor;

    // Every frame from the host's word that the round is over until its result is shown: true while the ending is up
    bool KnockEnds()
    {
        if (!guessKnock || !guessPlaying || lead.Stage != GuessPlaceGame.Stage.Result || lead.Round != guessRound) return false;
        if (knockEndedFor != guessRound)
        {
            knockEndedFor = guessRound;
            // (the time ran out: everybody saw that coming)
            if (knockRest <= 0.5f) return false;
            // What I have is told now, so that nobody waits for it afterwards
            if (!guessDone && GuessIn) SendGuess();
            List<KnockSeat> seats = KnockSeats();
            if (seats.Count < 2) return false;
            int keep = seats.Count - KnockOuts(seats.Count);
            GuessSay("", 0f);
            var lines = new List<KnockEnding.Line>();
            for (int i = 0; i < seats.Count; i++)
            {
                KnockSeat s = seats[i];
                lines.Add(new KnockEnding.Line
                {
                    name = s.me ? "You" : BearMode.Name(s.p), place = (i + 1).ToString(), distance = s.has ? Metres(s.metres) : "no guess",
                    colour = s.me ? TrackColour() : ColourOf(s.p, s.index), me = s.me, outs = i >= keep || !s.has, bluffs = s.hidden
                });
            }
            bool spent = seats.TrueForAll(s => s.shots <= 0 || seats.IndexOf(s) < keep);
            int outs = lines.FindAll(l => l.outs).Count;
            knockEnding = KnockEnding.Play(guessCanvas.transform, spent ? "No guesses left" : "It is decided!",
                knockFinal ? "The closest one wins" : outs == 1 ? "The one under the red line goes out" : "The " + outs + " under the red line go out", lines);
        }
        if (knockEnding == null) return false;
        if (!knockEnding.Over) return true;
        CloseKnockEnding();
        return false;
    }

    void CloseKnockEnding()
    {
        if (knockEnding != null) Destroy(knockEnding.gameObject);
        knockEnding = null;
    }

    // ---- Who goes out ----

    // As Score, for elimination. Everybody works it out from what all have told
    void ScoreKnock(List<GuessRow> rows, int round)
    {
        float nearest = float.MaxValue;
        foreach (GuessRow r in rows) if (r.pin) nearest = Mathf.Min(nearest, r.metres);
        List<GuessRow> inside = rows.FindAll(r => !r.wasOut);
        inside.Sort(ByMetres);
        int outs = KnockOuts(inside.Count);
        // Nobody guessed at all: nobody goes out, and there is another round
        bool any = inside.Exists(r => r.pin || r.ahead && r.lifeAhead > 0);
        for (int i = 0; i < inside.Count; i++)
        {
            GuessRow r = inside[i];
            bool goes = r.ahead ? r.lifeAhead <= 0 : any && inside.Count > 1 && (i >= inside.Count - outs || !r.pin);
            r.life = goes ? 0 : 1;
            if (!goes) continue;
            r.outRound = round;
            r.outBy = r.pin ? r.metres : float.MaxValue;
        }
        bool final = inside.FindAll(r => r.life > 0).Count == 1;
        foreach (GuessRow r in inside) r.inFinal = final;
        foreach (GuessRow r in rows)
        {
            r.closest = r.pin && r.metres <= nearest;
            r.total += r.points;
            r.timesAfter = r.times;
            if (r.wasOut) r.life = 0;
        }
        // Those who have been out the longest last
        rows.Sort((a, b) => a.wasOut != b.wasOut ? a.wasOut.CompareTo(b.wasOut) : !a.wasOut ? ByMetres(a, b)
            : a.outRound != b.outRound ? b.outRound.CompareTo(a.outRound) : a.outBy != b.outBy ? a.outBy.CompareTo(b.outBy) : a.id.CompareTo(b.id));
    }

    // (one who is in the next round already was not among those who went out; how far off is not known any more)
    static int ByMetres(GuessRow a, GuessRow b)
    {
        int Kind(GuessRow r) => r.ahead ? (r.lifeAhead > 0 ? 0 : 3) : r.pin ? 1 : 2;
        int by = Kind(a).CompareTo(Kind(b));
        return by != 0 ? by : a.pin && b.pin && a.metres != b.metres ? a.metres.CompareTo(b.metres) : a.id.CompareTo(b.id);
    }

    // ---- Before a round: buying guesses, and tips from those who are out ----

    GameObject knockShop;
    float knockShopSince;
    int knockShopFor, knockWants;
    bool knockShopDone;

    // Every frame between two rounds. The page is up until the host goes on
    void KnockShopTick()
    {
        if (knockShopFor != lead.Round)
        {
            knockShopFor = lead.Round;
            knockShopSince = Time.unscaledTime;
            knockWants = 0;
            knockShopDone = !GuessIn || !KnockBuys;
            knockTipsShut = false;
            if (knockTipFor != lead.Round) knockTip = 0;
            knockTipWins = GuessPlaceGame.Knock.Final(KnockNext().Count, lead.Round);
            CloseGuessPages();
            BuildKnockShop();
        }
        float left = (KnockBuys && !KnockTipping ? GuessPlaceGame.Knock.BuySeconds : GuessPlaceGame.Knock.TipSeconds) - (Time.unscaledTime - knockShopSince);
        if (KnockTipping && !knockTipsShut && left <= 0f)
        {
            // Not in time: that is fine, there is a new one before the next round
            knockTipsShut = true;
            KnockTipTold();
            BuildKnockShop();
        }
        if (!knockShopDone && left <= 0f) KnockBuy();
        if (knockShopClock != null)
        {
            CountBuyers(out int done, out int all);
            bool open = KnockTipping ? !knockTipsShut : !knockShopDone || !KnockBuys;
            string text = open ? Mathf.Max(0, Mathf.CeilToInt(left)) + " s left" : done < all ? "Waiting for the others (" + done + " of " + all + " have decided)" : "The round is about to begin";
            if (knockShopClock.text != text) knockShopClock.text = text;
        }
    }

    void CountBuyers(out int done, out int all)
    {
        done = all = 0;
        if (!KnockBuys) return;
        foreach (NetworkPlayer p in Players())
        {
            if (!KnockIn(p) || LinkWatch.Lost(p)) continue;
            all++;
            if (p.guessBuy >> 4 == lead.Round) done++;
        }
    }

    // Somebody who is out is still here. waiting: and has not tipped before this round
    bool KnockTippers(bool waiting = false) => Players().Exists(p => !KnockIn(p) && !LinkWatch.Lost(p) && (!waiting || p.guessBuy >> 4 != lead.Round));

    // The host: everyone has decided, or the time to do it is up
    bool KnockBought()
    {
        if (knockShopFor != lead.Round) return false;
        CountBuyers(out int done, out int all);
        float since = Time.unscaledTime - knockShopSince;
        bool bought = done >= all || since > GuessPlaceGame.Knock.BuySeconds + 2f, tipped = !KnockTippers(true) || since > GuessPlaceGame.Knock.TipSeconds + 1f;
        return since > 0.5f && bought && tipped;
    }

    void KnockBuy()
    {
        if (knockShopDone) return;
        knockShopDone = true;
        NetworkPlayer local = NetworkPlayer.Local;
        if (Told(local) && local.Object.HasStateAuthority) local.guessBuy = lead.Round * 16 + knockWants;
        BuildKnockShop();
    }

    TextMeshProUGUI knockShopClock;

    void BuildKnockShop()
    {
        if (knockShop != null) Destroy(knockShop);
        guessPlayPage.SetActive(false);
        knockShop = Page("Before the round");
        Image back = knockShop.AddComponent<Image>();
        back.color = new Color(0.11f, 0.16f, 0.13f);
        ResultsPage.Backdrop(knockShop.transform, "Round " + lead.Round + " is next", "You see neither the map nor the place until everybody has decided", out _, out _);
        Image card = CourseUI.CardPanel("Card", knockShop.transform);
        CourseUI.Place(card.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, KnockTipping ? -45f : -20f), new Vector2(860f, KnockTipping ? 760f : 560f));
        TextMeshProUGUI Line(string text, float size, Color color, float down, float height, FontStyles style = FontStyles.Bold)
        {
            TextMeshProUGUI t = CourseUI.Text("Text", card.transform, text, size, color, style, TextAlignmentOptions.Center);
            Top(t.rectTransform, down, height);
            return t;
        }
        int has = myShots + GuessPlaceGame.Knock.GuessesEachRound;
        if (KnockTipping)
        {
            List<GuessRow> next = KnockNext();
            int outs = next.Count - GuessPlaceGame.Knock.Keep(Mathf.Max(lead.started, next.Count), next.Count, lead.Round);
            string right = MoneyLabel.Format(GuessPlaceGame.Knock.TipMoney);
            Line(knockTipWins ? "Who wins the final?" : "Who goes out in round " + lead.Round + "?", 44, CourseUI.Ink, 34f, 60f);
            Line((knockTipWins ? "" : outs == 1 ? "1 goes out. " : outs + " go out. ") + "A right tip gives " + right + (knockRight > 0 ? ". Right so far: " + knockRight : ""), 25, CourseUI.InkMuted, 98f, 36f, FontStyles.Normal);
            RectTransform rows = CourseUI.ScrollList("Rows", card.transform, out ScrollRect scroll);
            CourseUI.Stretch((RectTransform)scroll.transform, 34, 26, 150, 84);
            CourseUI.Column(rows.gameObject, 10, new RectOffset(0, 8, 0, 4));
            FastScroll.Add(scroll)?.OnLightCard();
            FillKnockTips(rows, next);
        }
        else if (!GuessIn || !KnockBuys)
        {
            Line(KnockBuys ? "The others are buying guesses" : "The tips are coming in", 40, CourseUI.Ink, 190f, 56f);
            if (!KnockBuys) Line("Those who are out tip who " + (knockTipWins ? "wins the final" : "goes out in round " + lead.Round), 25, CourseUI.InkMuted, 254f, 36f, FontStyles.Normal);
        }
        else
        {
            float cost = GuessPlaceGame.Knock.CostSeconds(KnockLimit);
            Line("Buy more guesses?", 44, CourseUI.Ink, 34f, 60f);
            Line("You have " + Guesses(has) + ": " + myShots + " saved and " + GuessPlaceGame.Knock.GuessesEachRound + " new", 25, CourseUI.InkMuted, 98f, 36f, FontStyles.Normal);
            TextMeshProUGUI many = Line("", 96, CourseUI.Ink, 160f, 110f), sum = Line("", 27, CourseUI.Ink, 290f, 40f), price = Line("", 22, CourseUI.InkMuted, 332f, 34f, FontStyles.Normal);
            Button fewer = null, more = null;
            void Say()
            {
                many.text = knockWants == 0 ? "0" : "+" + knockWants;
                sum.text = Guesses(has + knockWants) + " and " + Clock(KnockLimit - knockWants * cost) + " to use them in";
                price.text = "Each one costs " + Mathf.RoundToInt(cost) + " s of your time in the round";
                fewer.interactable = !knockShopDone && knockWants > 0;
                more.interactable = !knockShopDone && knockWants < GuessPlaceGame.Knock.MostBought;
            }
            Button Step(CourseUI.Icon icon, int by, float x)
            {
                Button b = CourseUI.IconButton(by < 0 ? "Fewer" : "More", card.transform, icon, CourseUI.ButtonKind.Light, () =>
                {
                    if (knockShopDone) return;
                    knockWants = Mathf.Clamp(knockWants + by, 0, GuessPlaceGame.Knock.MostBought);
                    Say();
                }, 34f);
                CourseUI.Place((RectTransform)b.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(x, -170f), new Vector2(110f, 90f));
                return b;
            }
            fewer = Step(CourseUI.Icon.Minus, -1, -200f);
            more = Step(CourseUI.Icon.Plus, 1, 200f);
            Say();
            Button ok = CourseUI.Button("OK", card.transform, knockShopDone ? "Decided" : "OK", CourseUI.ButtonKind.Primary, KnockBuy, 32);
            CourseUI.Place((RectTransform)ok.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 84f), new Vector2(420f, 76f));
            ok.interactable = !knockShopDone;
        }
        knockShopClock = CourseUI.Text("Clock", card.transform, "", 24, CourseUI.InkMuted, FontStyles.Bold, TextAlignmentOptions.Center);
        CourseUI.Place(knockShopClock.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 30f), new Vector2(800f, 36f));
    }

    // ---- The tips ----

    int knockTip, knockTipFor;              // the player they think goes out, and in which round
    bool knockTipWins;                      // the final: they tip the winner instead (all but one go out)
    bool knockTipsShut;                     // the time to tip is up
    int knockRight;                         // so many times right
    bool knockTipHit;

    bool KnockTipping => !watchOnly && myOut > 0;

    // Those who play the coming round, as they stood after the last one
    List<GuessRow> KnockNext() => guessRounds.Count == 0 ? new List<GuessRow>() : guessRounds[guessRounds.Count - 1].sides.FindAll(r => r.life > 0 && !Gone(r));

    void FillKnockTips(RectTransform list, List<GuessRow> next)
    {
        foreach (Transform child in list) Destroy(child.gameObject);
        foreach (GuessRow r in next)
        {
            int id = r.id;
            Image row = ResultRow(list, 78f, id == knockTip);
            Dot(row, r.color, 22f, 30f);
            Put(row, r.name, 27, CourseUI.Ink, 56f, 9f, 480f, 36f, TextAlignmentOptions.MidlineLeft).overflowMode = TextOverflowModes.Ellipsis;
            Put(row, "Last round: " + (r.pin ? Metres(r.metres) : "no guess"), 20, CourseUI.InkMuted, 56f, 43f, 480f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            if (id == knockTip) Put(row, "Your tip", 25, CourseUI.Accent, -22f, 20f, 200f, 38f, TextAlignmentOptions.MidlineRight);
            else if (!knockTipsShut)
            {
                Button b = CourseUI.Button("Tip", row.transform, knockTipWins ? "Wins" : "Goes out", CourseUI.ButtonKind.Light, () =>
                {
                    if (knockTipsShut || !KnockTipping || !KnockBuying) return;
                    knockTip = id;
                    knockTipFor = lead.Round;
                    KnockTipTold();
                    FillKnockTips(list, next);
                }, 22);
                CourseUI.Place((RectTransform)b.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(170f, 52f));
            }
        }
    }

    // The host need not wait for this one any more. (What is bought is told in the same place; one who is out buys nothing)
    void KnockTipTold()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (Told(local) && local.Object.HasStateAuthority) local.guessBuy = lead.Round * 16;
    }

    void CloseKnockShop()
    {
        if (knockShop != null) Destroy(knockShop);
        knockShop = null;
        knockShopClock = null;
    }

    static string Clock(float seconds)
    {
        int s = Mathf.CeilToInt(seconds);
        return s / 60 + ":" + (s % 60).ToString("00");
    }

    // ---- What a player who is in sees ----

    Button knockBluffButton;
    TextMeshProUGUI knockGuessText;

    void KnockBuildUI(Transform play)
    {
        if (!guessKnock) return;
        knockGuessText = guessButton.GetComponentInChildren<TextMeshProUGUI>();
        if (!guessSetup.bluff) return;
        knockBluffButton = CourseUI.Button("Bluff", play, "Bluff: hide my distance", CourseUI.ButtonKind.Secondary, KnockBluff, 25);
        CourseUI.Place((RectTransform)knockBluffButton.transform, Vector2.zero, Vector2.zero, new Vector2(28f, 104f), new Vector2(440f, 64f));
        HoverTip.Add(knockBluffButton, "Once in the game: for the rest of this round the others only see a question mark, not how far off you are.");
    }

    void KnockBluff()
    {
        NetworkPlayer local = NetworkPlayer.Local;
        if (!guessKnock || !guessSetup.bluff || !GuessIn || guessDone || !Told(local) || !local.Object.HasStateAuthority || local.guessBluff > 0) return;
        local.guessBluff = guessRound;
        KnockButtons();
        GuessSay("The others can't see how far off you are\n<size=75%>until the round is over</size>", 4f);
        guessListAt = 0f;
    }

    // The buttons round the big map, as they are now
    void KnockButtons()
    {
        if (!guessKnock) return;
        bool on = guessMapOpen && !guessDone && GuessIn;
        // (in the middle of the big map, clear of its X)
        guessSays.rectTransform.anchoredPosition = guessMapOpen ? new Vector2(324f, -166f) : new Vector2(0f, -160f);
        guessButton.interactable = guessHasPin && myShots > 0 && !GuessCounting;
        knockGuessText.text = myShots > 0 ? "Guess  <size=78%>(" + myShots + " left)</size>" : "No guesses left";
        if (knockBluffButton != null)
        {
            int bluffed = Told(NetworkPlayer.Local) ? NetworkPlayer.Local.guessBluff : 0;
            knockBluffButton.gameObject.SetActive(on && (bluffed == 0 || bluffed == guessRound));
            knockBluffButton.interactable = bluffed == 0;
            CourseUI.SetButtonText(knockBluffButton, bluffed == guessRound ? "You bluff this round" : "Bluff: hide my distance");
        }
        if (guessMapOpen) Tip(guessHasPin || guessDone || myShots <= 0 ? null : knockTries.Count == 0 ? "Click the map: place your pin" : "Click the map to try again", 340f);
        // (no room for the distances on the small map)
        foreach (KnockTry t in knockTries)
        {
            Transform label = t.mark != null && t.mark.pin != null ? t.mark.pin.transform.Find("Back") : null;
            if (label != null) label.gameObject.SetActive(guessMapOpen);
        }
    }

    // My guesses so far with how far off each was; the best in my colour, on top
    void DrawKnockTries()
    {
        foreach (KnockTry t in knockTries) if (t.mark != null) guessMap.Remove(t.mark);
        foreach (KnockTry t in knockTries) if (t != knockBest) t.mark = guessMap.AddPin(t.at, new Color(0.45f, 0.5f, 0.47f), false, Metres(t.metres), 38f);
        if (knockBest != null) knockBest.mark = guessMap.AddPin(knockBest.at, TrackColour(), false, Metres(knockBest.metres), 48f);
    }

    // At the top left: the round, how one stands and what one has left
    void KnockTitle(string stands)
    {
        string colour = knockDanger == 2 ? "FF9E8A" : knockDanger == 1 ? "FFD27A" : "8FD6A3";
        string text = RoundName + "  <color=#FFFFFFB0><size=88%>" + mapDef.displayName + "</size></color>\n<size=84%><color=#" + colour + ">" + stands + "</color>\n<color=#FFFFFFB0>"
            + (guessDone ? "Your time is up: " + Guesses(myShots) + " saved" : Guesses(myShots) + " left") + "</color></size>";
        if (guessTitle.text != text) guessTitle.text = text;
    }

    void ShowKnockPlay()
    {
        ((RectTransform)guessTitle.transform.parent).sizeDelta = new Vector2(564f, 118f);
        knockDanger = 0;
        KnockTitle(knockFinal ? "The closest one wins" : KnockGoing(KnockOuts(KnockSeats().Count)));
        KnockButtons();
    }

    static string KnockGoing(int outs) => outs == 1 ? "The one furthest off goes out" : "The " + outs + " furthest off go out";

    // Everybody who is in, the closest first; under the red line those who go out as it stands
    void FillKnockList()
    {
        List<KnockSeat> seats = KnockSeats(), seen = seats.FindAll(s => !s.hidden);
        int outs = KnockOuts(seats.Count), keep = seats.Count - outs, hidden = seats.Count - seen.Count;
        var sign = new System.Text.StringBuilder();
        foreach (KnockSeat s in seats) sign.Append(s.id).Append(s.hidden ? "?" : s.has ? Metres(s.metres) : "-").Append(s.shots).Append(s.done ? "d," : ",");
        if (sign.ToString() == guessListShown) return;
        guessListShown = sign.ToString();
        foreach (Transform child in guessList) Destroy(child.gameObject);
        guessListRows.Clear();
        knockListHigh = 30f + 22f;
        TextMeshProUGUI head = CourseUI.Text("Head", guessList, knockFinal ? "The closest one wins" : KnockGoing(outs), 19, new Color(1f, 1f, 1f, 0.72f), FontStyles.Bold, TextAlignmentOptions.MidlineLeft);
        CourseUI.Size(head, 26f);
        bool line = false;
        for (int i = 0; i < seen.Count; i++)
        {
            // (somebody who bluffs may lie anywhere: then the line is only where it is at best)
            bool below = i >= keep || !seen[i].has;
            if (below && !line && i > 0)
            {
                Image red = CourseUI.Panel("Line", guessList, CourseUI.Hex("FF5A46"));
                red.raycastTarget = false;
                CourseUI.Size(red, 4f);
                knockListHigh += 8f;
            }
            line |= below;
            KnockListRow(seen[i], hidden == 0 ? (i + 1).ToString() : "", below);
        }
        foreach (KnockSeat s in seats) if (s.hidden) KnockListRow(s, "?", false);
        LayGuessList();
    }

    float knockListHigh;

    void KnockListRow(KnockSeat s, string place, bool below)
    {
        Color ink = below ? CourseUI.Hex("FFB4A6") : Color.white;
        RectTransform line = CourseUI.Rect("Player", guessList);
        CourseUI.Size(line, GuessRowHeight);
        knockListHigh += GuessRowHeight + 4f;
        TextMeshProUGUI Put(string text, float size, Color color, float x, float width, TextAlignmentOptions align, FontStyles style)
        {
            TextMeshProUGUI t = CourseUI.Text("Text", line, text, size, color, style, align);
            t.enableWordWrapping = false;
            t.overflowMode = TextOverflowModes.Ellipsis;
            CourseUI.Place(t.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, GuessRowHeight));
            return t;
        }
        Put(place, 21, GuessInk, 0f, 34f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Image dot = CourseUI.Panel("Colour", line, s.me ? TrackColour() : ColourOf(s.p, s.index));
        dot.raycastTarget = false;
        CourseUI.Place(dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(36f, 0f), new Vector2(14f, 14f));
        Put(s.me ? "You" : BearMode.Name(s.p), 22, ink, 58f, 142f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        Put(s.done ? "time up" : s.shots + " left", 19, s.Stuck ? new Color(1f, 1f, 1f, 0.45f) : GuessInk, 204f, 70f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
        Put(s.hidden ? "bluff" : s.has ? Metres(s.metres) : "no guess", s.has || s.hidden ? 22 : 19, s.hidden ? CourseUI.Hex("FFD27A") : ink, 280f, 112f, TextAlignmentOptions.MidlineRight, s.has ? FontStyles.Bold : FontStyles.Normal);
    }

    // ---- What those who are out see ----

    RectTransform knockWatchList;
    TextMeshProUGUI knockTipSays;
    string knockWatchShown;
    Vector3 knockWatchView;
    readonly Dictionary<int, GuessMapView.Mark> knockPins = new Dictionary<int, GuessMapView.Mark>();

    // The start and everybody's best guess on the map, as they come, and the list with the red line
    void ShowKnockWatch()
    {
        GuessResultPage(RoundName, "");
        knockWatching = true;
        knockWatchShown = null;
        knockPins.Clear();
        guessResultMap.Show(mapDef);
        guessResultMap.AddPin(lead.Spot, CourseUI.Ink, true, null, 48f);
        knockWatchView = guessResultMap.View;
        knockWatchList = GuessCardList(130f, 230f);
        knockTipSays = CourseUI.Text("Tip", guessCard, "", 22, CourseUI.Ink, FontStyles.Bold, TextAlignmentOptions.Center);
        RectTransform r = knockTipSays.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = new Vector2(1f, 0f);
        r.pivot = new Vector2(0.5f, 0f);
        r.offsetMin = new Vector2(34f, 112f);
        r.offsetMax = new Vector2(-34f, 216f);
        PlaceCardButton(KnockLeaveButton());
        knockLookAt = 0f;
    }

    void FillKnockWatch(List<KnockSeat> seats)
    {
        int outs = KnockOuts(seats.Count), keep = seats.Count - outs;
        string rest = (watchOnly ? "You are watching" : "You are out") + "  ·  " + Clock(knockRest) + " left" + "  ·  " + (knockFinal ? "1 wins" : outs == 1 ? "1 goes out" : outs + " go out");
        if (guessUnder.text != rest) guessUnder.text = rest;

        // The pins, with the view on all of them until one moves the map oneself
        bool moved = false;
        var places = new List<CoursePoint> { lead.Spot };
        foreach (KnockSeat s in seats)
        {
            if (!s.has) continue;
            var at = new CoursePoint(s.p.guessPinE / 100.0, s.p.guessPinN / 100.0);
            places.Add(at);
            if (!knockPins.TryGetValue(s.id, out GuessMapView.Mark mark))
            {
                knockPins[s.id] = guessResultMap.AddPin(at, ColourOf(s.p, s.index), false, seats.Count <= 14 ? BearMode.Name(s.p) : null, 48f);
                moved = true;
            }
            else if (mark.at.e != at.e || mark.at.n != at.n)
            {
                guessResultMap.Move(mark, at);
                moved = true;
            }
        }
        if (moved && guessResultMap.View == knockWatchView)
        {
            guessResultMap.Fit(places);
            knockWatchView = guessResultMap.View;
        }

        var sign = new System.Text.StringBuilder(knockTip + "|");
        foreach (KnockSeat s in seats) sign.Append(s.id).Append(s.has ? Metres(s.metres) : "-").Append(s.shots).Append(s.done).Append(s.p.guessBluff == guessRound).Append(',');
        if (sign.ToString() == knockWatchShown) return;
        knockWatchShown = sign.ToString();
        foreach (Transform child in knockWatchList) Destroy(child.gameObject);
        for (int i = 0; i < seats.Count; i++)
        {
            KnockSeat s = seats[i];
            bool below = i >= keep || !s.has;
            if (below && i > 0 && !(i - 1 >= keep || !seats[i - 1].has)) KnockRedLine(knockWatchList);
            Image row = ResultRow(knockWatchList, 78f, s.id == knockTip);
            Put(row, (i + 1).ToString(), 26, CourseUI.Ink, 18f, 10f, 44f, 34f, TextAlignmentOptions.MidlineLeft);
            Dot(row, ColourOf(s.p, s.index), 60f, 18f);
            Put(row, BearMode.Name(s.p), 26, CourseUI.Ink, 90f, 10f, 290f, 34f, TextAlignmentOptions.MidlineLeft).overflowMode = TextOverflowModes.Ellipsis;
            Put(row, (s.done ? "Time up, " : "") + Guesses(s.shots) + " left" + (s.p.guessBluff == guessRound ? "  ·  <color=#C48A00>bluffs</color>" : "") + (s.id == knockTip ? "  ·  <color=#" + ColorUtility.ToHtmlStringRGB(CourseUI.Accent) + "><b>" + (knockTipWins ? "Your tip: wins" : "Your tip: goes out") + "</b></color>" : ""), 20, CourseUI.InkMuted, 60f, 42f, 460f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            Put(row, s.has ? Metres(s.metres) : "No guess", 25, below ? CourseUI.Danger : CourseUI.Ink, -18f, 10f, 120f, 34f, TextAlignmentOptions.MidlineRight);
        }
        if (watchOnly) knockTipSays.text = "You play from the next game";
        else
        {
            GuessRow tipped = guessRounds.Count > 0 ? guessRounds[guessRounds.Count - 1].rows.Find(r => r.id == knockTip) : null;
            string right = "\n<size=88%><color=#5B7563>" + (knockRight == 0 ? "A right tip gives " : "Right so far: " + knockRight + ". Each gives ") + MoneyLabel.Format(GuessPlaceGame.Knock.TipMoney) + "</color></size>";
            knockTipSays.text = (tipped != null ? "Your tip: " + tipped.name + (knockTipWins ? " wins" : " goes out") : "No tip from you this round") + right;
        }
    }

    static void KnockRedLine(RectTransform list)
    {
        Image red = CourseUI.Panel("Line", list, CourseUI.Hex("E0503C"));
        red.raycastTarget = false;
        CourseUI.Size(red, 5f);
    }

    // For those who are out: away to another game, with what one has earned
    Button KnockLeaveButton()
    {
        Button leave = null;
        float sure = -1f;
        leave = CourseUI.Button("Leave", guessCard, "Leave and play something else", CourseUI.ButtonKind.Light, () =>
        {
            if (Time.unscaledTime > sure)
            {
                sure = Time.unscaledTime + 5f;
                CourseUI.SetButtonText(leave, "Sure? Click again to leave");
                return;
            }
            NetworkPlayer local = NetworkPlayer.Local;
            if (local == null || local.Runner == null) return;
            if (myOut > 0) GuessPay();
            SceneLoader.LeaveSession(local.Runner, "MainMenu");
        }, 25);
        HoverTip.Add(leave, "You get your prize money now. The others play on without you.");
        return leave;
    }

    // Was the tip right? When the round has been worked out
    void KnockCheckTip(List<GuessRow> rows)
    {
        knockTipHit = false;
        if (knockTip == 0 || watchOnly) return;
        GuessRow tipped = rows.Find(r => r.id == knockTip);
        knockTipHit = tipped != null && !tipped.wasOut && (knockTipWins ? tipped.life > 0 && rows.FindAll(r => r.life > 0).Count == 1 : tipped.life <= 0);
        if (!knockTipHit) return;
        knockRight++;
        NetworkPlayer local = NetworkPlayer.Local;
        if (Told(local) && local.Object.HasStateAuthority) local.guessTips = knockRight;
    }

    // How many right tips a player has, and whether nobody has more
    static int KnockTipsOf(int id)
    {
        foreach (NetworkPlayer p in Players()) if (p.Object.StateAuthority.PlayerId == id) return p.guessTips;
        return 0;
    }

    static bool KnockBestTipster(int id)
    {
        int mine = KnockTipsOf(id);
        return mine > 0 && !Players().Exists(p => p.guessTips > mine);
    }

    int KnockTipMoney(int id) => !guessKnock ? 0 : KnockTipsOf(id) * GuessPlaceGame.Knock.TipMoney + (guessEnded && KnockBestTipster(id) ? GuessPlaceGame.Knock.BestTipsterMoney : 0);

    // ---- The result ----

    // A player's row on the card: how far off, and out or not (RunSessionGuessShow stamps OUT on those who go)
    GuessLine KnockResultRow(RectTransform list, GuessRow r, int place)
    {
        Image row = ResultRow(list, 78f, r.me);
        var line = new GuessLine { r = r, back = row, fade = row.gameObject.AddComponent<CanvasGroup>() };
        Put(row, place.ToString(), 26, CourseUI.Ink, 18f, 10f, 44f, 34f, TextAlignmentOptions.MidlineLeft);
        Dot(row, r.color, 60f, 18f);
        Put(row, r.Called, 26, r.wasOut ? CourseUI.InkMuted : CourseUI.Ink, 90f, 10f, 200f, 34f, TextAlignmentOptions.MidlineLeft).overflowMode = TextOverflowModes.Ellipsis;
        Put(row, r.wasOut ? "Out since round " + r.outRound : (r.used > 0 ? Guesses(r.used) + "  ·  " : "") + (r.times - r.used) + " saved" + (r.bluffed ? "  ·  <color=#C48A00>bluffed</color>" : ""),
            20, CourseUI.InkMuted, 60f, 42f, 330f, 28f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        if (r.wasOut) return line;
        Put(row, r.pin ? Metres(r.metres) : r.ahead ? "" : "No guess", 26, CourseUI.Ink, -110f, 10f, 150f, 34f, TextAlignmentOptions.MidlineRight);
        line.left = Put(row, r.life > 0 ? "" : r.inFinal ? CompetitionFlow.Ordinal(place) : "OUT", 28, r.inFinal ? CourseUI.Ink : CourseUI.Danger, -18f, 22f, 84f, 34f, TextAlignmentOptions.MidlineRight);
        line.left.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        line.left.rectTransform.anchoredPosition = new Vector2(-60f, -39f);
        return line;
    }

    // From when all pins are down: those who go get their stamp, then the sign over the map
    void KnockShowAt(GuessShow show, float time, bool quiet)
    {
        foreach (GuessLine l in show.lines)
        {
            if (l.left == null || l.r.life > 0) continue;
            float late = time - show.drained;
            l.left.alpha = late >= 0f ? 1f : 0f;
            if (late < 0f) continue;
            l.left.rectTransform.localScale = Vector3.one * (1f + 1.3f * Mathf.Exp(-late * 9f));
            if (!l.r.inFinal) l.back.color = Color.Lerp(l.back.color, new Color(0.93f, 0.77f, 0.72f, 1f), 0.2f);
        }
        if (show.outTold || time < show.drained) return;
        show.outTold = true;
        if (knockTipHit) UIToast.Show("Your tip was right: +" + MoneyLabel.Format(GuessPlaceGame.Knock.TipMoney), 4f, CourseUI.Forest);
        else if (knockTip != 0) UIToast.Show("Your tip was wrong this time", 3f, CourseUI.Ink);
        if (show.outs.Count == 0) return;
        List<GuessRow> left = show.round.sides.FindAll(r => r.life > 0);
        // Won: gold, fireworks and the fanfare, as for full points (2026-12-31, Anders: "du ska fira på något sätt")
        if (left.Count == 1 && left[0].me)
        {
            JackpotShow.Win(guessResultPage.transform, "THE BEST OF " + show.round.sides.Count, left[0].pin ? Metres(left[0].metres) + " from the start in the final" : "The last one left");
            return;
        }
        show.sounds.Gone();
        // The final: who won is what matters
        if (left.Count == 1) GuessOutSign.Play(guessResultMap.transform, guessResultPage.transform, null, false, false, left[0].name + " wins!");
        else GuessOutSign.Play(guessResultMap.transform, guessResultPage.transform, show.outs.ConvertAll(r => r.me ? "You" : r.name), show.outs.Exists(r => r.me));
    }

    // "Winner", "Out in round 3"
    static string KnockEnd(GuessRow r) => r.life > 0 ? "Winner" : "Out in round " + r.outRound;
}
