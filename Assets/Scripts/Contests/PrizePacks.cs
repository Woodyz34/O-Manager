using System;
using System.Collections.Generic;
using UnityEngine;

// Runner packs won in the weekly and daily contests (2026-11-19, the user). The cloud says which packs a place wins
// (Docs/cloud-code/Contests.js, PRIZES); they wait here, saved on this computer, until the player opens them.
//   Golden pack (id weekly): won by 1st in a weekly contest.
//   Silver pack (id daily): won by 2nd and 3rd in a weekly contest and 1st-3rd in a daily one (2026-11-26).
//   Bronze pack (id normal): the shop's pack. Won by 2nd in a weekly contest, together with a Silver pack.
// They are drawn like the shop's packs (PackShop.Draw, 2026-12-30): the pack's own fixed odds (PackShop.Percent), only
// runners the player does not have yet, and money instead when the player has every runner of the tier that came up.
public static class PrizePacks
{
    public const string Weekly = "weekly";
    public const string Daily = "daily";
    public const string Normal = "normal";

    // 2026-11-24 (the user): the packs are named by metal. The weekly prize is the Golden pack, the daily prize the
// Silver pack and the shop's pack the Bronze pack. The ids above stay (the cloud and saved games use them).
    public static string KindOf(string kind) => kind == Weekly ? PackKinds.Gold : kind == Daily ? PackKinds.Silver : PackKinds.Bronze;
    public static string Name(string kind) => PackKinds.Name(KindOf(kind));

    // "Elite 15 %, Gold 35 %, Silver 50 %"
    public static string Odds(string kind)
    {
        List<string> parts = new List<string>();
        for (int i = (int)RunnerTier.Elite; i >= 0; i--)
        {
            int percent = PackShop.Percent(KindOf(kind), (RunnerTier)i);
            if (percent > 0) parts.Add(RunnerCards.TierName((RunnerTier)i) + " " + percent + " %");
        }
        return string.Join(", ", parts);
    }

    // ---- Waiting packs, saved so a closed game does not lose them ----

    const string Key = "Contests.PrizePacks";

    public static event Action Changed;

    public static List<string> Waiting()
    {
        string saved = PlayerPrefs.GetString(LocalPrefs.Key(Key), "");
        List<string> kinds = new List<string>();
        foreach (string kind in saved.Split(','))
        {
            if (kind == Weekly || kind == Daily || kind == Normal) kinds.Add(kind);
        }
        return kinds;
    }

    public static int Count => Waiting().Count;

    static void Save(List<string> kinds)
    {
        PlayerPrefs.SetString(LocalPrefs.Key(Key), string.Join(",", kinds));
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static void Add(IEnumerable<string> kinds)
    {
        if (kinds == null) return;
        List<string> waiting = Waiting();
        foreach (string kind in kinds)
        {
            if (kind == Weekly || kind == Daily || kind == Normal) waiting.Add(kind);
        }
        Save(waiting);
    }

    // The waiting packs from the cloud (CloudProgress)
    public static void Replace(List<string> kinds) => Save(kinds);

    static void Remove(string kind)
    {
        List<string> waiting = Waiting();
        if (waiting.Remove(kind)) Save(waiting);
    }

    // The best pack is opened first
    static int Rank(string kind) => kind == Weekly ? 0 : kind == Daily ? 1 : 2;

    // ---- Opening them all, one show after another ----

    static bool opening;
    static PackOpening showing;     // gone when its scene was left in the middle of the show

    public static void OpenAll(Action done = null)
    {
        if (opening && showing != null) return;   // (the button used to stay dead after a show that was cut off)
        opening = true;
        OpenNext(done);
    }

    static void OpenNext(Action done)
    {
        List<string> waiting = Waiting();
        if (waiting.Count == 0)
        {
            opening = false;
            done?.Invoke();
            return;
        }
        waiting.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
        string kind = waiting[0];
        PackResult result = PackShop.Draw(KindOf(kind), 0);
        PackOpening prefab = Resources.Load<PackOpening>("UI/PackOpening");
        if (result == null)
        {
            Debug.LogWarning("PrizePacks: the game has no runners, the packs wait.");
            opening = false;
            done?.Invoke();
            return;
        }
        if (prefab == null)
        {
            Debug.LogWarning("PrizePacks: PackOpening prefab is missing; the pack is given without the show.");
            Remove(kind);
            PackShop.Commit(result);
            OpenNext(done);
            return;
        }
        int after = waiting.Count - 1;
        PackOpening show = UnityEngine.Object.Instantiate(prefab);
        showing = show;
        // The runner (or the money) is the player's the moment the pack is opened, like a bought pack
        show.Opened = () =>
        {
            Remove(kind);
            PackShop.Commit(result);
        };
        show.PlayPrize(result, Name(kind).ToUpperInvariant(), after > 0 ? "Next pack (" + after + " left)" : "Done", () =>
        {
            UnityEngine.Object.Destroy(show.gameObject);
            OpenNext(done);
        }, KindOf(kind));
    }
}
