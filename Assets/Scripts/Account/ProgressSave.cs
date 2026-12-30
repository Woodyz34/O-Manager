using System;
using System.Collections.Generic;

// What a player has earned: money, trophies, runners and packs that are not opened yet. This is what lies in the cloud
// (CloudProgress), and how two versions of it become one. Nothing here knows of Unity, so it can be tested on its own.
public class ProgressSave
{
    public int v = 1;
    public int money;
    public int trophy;
    public int packsOpened;
    public Dictionary<string, int> runners = new Dictionary<string, int>();   // name -> copies
    public Dictionary<string, int> packs = new Dictionary<string, int>();     // kind (PrizePacks) -> how many wait
    public string nick;           // the name in lobbies
    public string contestName;    // the name in contests
    public long savedAt;          // unix seconds
    // The last saves that are part of this one. A computer that never got the answer to its save looks for it here, so
    // the same money is not added twice.
    public List<string> stamps = new List<string>();

    const int KeptStamps = 30;

    public bool IsEmpty => money == 0 && trophy == 0 && packsOpened == 0 && runners.Count == 0 && packs.Count == 0;

    public ProgressSave Copy() => new ProgressSave
    {
        v = v, money = money, trophy = trophy, packsOpened = packsOpened, nick = nick, contestName = contestName, savedAt = savedAt,
        runners = new Dictionary<string, int>(runners), packs = new Dictionary<string, int>(packs), stamps = new List<string>(stamps)
    };

    // After reading: nothing missing, nothing below zero
    public ProgressSave Mend()
    {
        if (runners == null) runners = new Dictionary<string, int>();
        if (packs == null) packs = new Dictionary<string, int>();
        if (stamps == null) stamps = new List<string>();
        foreach (var counts in new[] { runners, packs })
            foreach (string key in new List<string>(counts.Keys)) if (counts[key] <= 0) counts.Remove(key);
        money = Math.Max(0, money);
        trophy = Math.Max(0, trophy);
        packsOpened = Math.Max(0, packsOpened);
        return this;
    }

    public void Stamp(string stamp)
    {
        stamps.Add(stamp);
        if (stamps.Count > KeptStamps) stamps.RemoveRange(0, stamps.Count - KeptStamps);
    }

    // The cloud's save with everything that has happened on this computer since the two were last the same (before).
    // So playing on two computers adds up, instead of one of them winning.
    public static ProgressSave Merge(ProgressSave cloud, ProgressSave here, ProgressSave before)
    {
        ProgressSave sum = cloud.Copy();
        sum.money = Add(cloud.money, here.money, before.money);
        sum.trophy = Add(cloud.trophy, here.trophy, before.trophy);
        sum.packsOpened = Add(cloud.packsOpened, here.packsOpened, before.packsOpened);
        foreach (string runner in Keys(here.runners, before.runners))
        {
            int inCloud = Of(cloud.runners, runner), now = Of(here.runners, runner), change = now - Of(before.runners, runner);
            // A runner found on both computers is still one card
            Set(sum.runners, runner, change > 0 ? Math.Max(inCloud, now) : inCloud + change);
        }
        foreach (string kind in Keys(here.packs, before.packs))
            Set(sum.packs, kind, Add(Of(cloud.packs, kind), Of(here.packs, kind), Of(before.packs, kind)));
        sum.nick = Name(cloud.nick, here.nick, before.nick);
        sum.contestName = Name(cloud.contestName, here.contestName, before.contestName);
        return sum;
    }

    // The same money, runners, packs and names (not when or how it was saved)
    public bool SameAs(ProgressSave other) => other != null && money == other.money && trophy == other.trophy && packsOpened == other.packsOpened
        && (nick ?? "") == (other.nick ?? "") && (contestName ?? "") == (other.contestName ?? "")
        && Same(runners, other.runners) && Same(packs, other.packs);

    static int Add(int cloud, int here, int before) => (int)Math.Min(int.MaxValue, Math.Max(0L, (long)cloud + here - before));

    static string Name(string cloud, string here, string before)
    {
        if (string.IsNullOrEmpty(here)) return cloud;
        return string.IsNullOrEmpty(cloud) || here != (before ?? "") ? here : cloud;
    }

    static int Of(Dictionary<string, int> counts, string key) => counts.TryGetValue(key, out int n) ? n : 0;

    static void Set(Dictionary<string, int> counts, string key, int n)
    {
        if (n > 0) counts[key] = n;
        else counts.Remove(key);
    }

    static HashSet<string> Keys(Dictionary<string, int> a, Dictionary<string, int> b)
    {
        var keys = new HashSet<string>(a.Keys);
        keys.UnionWith(b.Keys);
        return keys;
    }

    static bool Same(Dictionary<string, int> a, Dictionary<string, int> b)
    {
        foreach (string key in Keys(a, b)) if (Of(a, key) != Of(b, key)) return false;
        return true;
    }
}
