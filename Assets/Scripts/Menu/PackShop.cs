using System.Collections.Generic;
using UnityEngine;

// What came out of a pack.
public class PackResult
{
    public CardData card;
    public bool isNew;
    public int paid;
    public bool committed;   // paid for and added to the collection (PackShop.Commit)
    public int money;        // above 0: the tier was already complete, so the pack pays this much instead of a new runner
}

// Prices and odds for runner packs. One pack holds one runner the player does not have yet, so there are never
// duplicates. If the tier that was drawn is already complete, the pack pays money instead (MoneyForTier).
public static class PackShop
{
    public const int PackPrice = 200;

    // The very first pack costs nothing, so a new player gets a runner to start with
    public static readonly bool FirstPackFree = true;

    // The chance of each tier in each kind of pack, in percent: the one list, the same wherever the pack comes from (the
    // shop, the contests, the "Open packs" runner pool) and whatever runners the player has (2026-12-30, Anders: "Bronze
    // pack ska alltid ha den här statistiken"). Fixed since 2026-11-19 for Bronze: Elite 1 % instead of about 2 %.
    public static int Percent(string pack, RunnerTier tier)
    {
        switch (pack)
        {
            case PackKinds.Gold:
                switch (tier) { case RunnerTier.Elite: return 15; case RunnerTier.Gold: return 35; case RunnerTier.Silver: return 50; default: return 0; }
            case PackKinds.Silver:
                switch (tier) { case RunnerTier.Elite: return 5; case RunnerTier.Gold: return 25; case RunnerTier.Silver: return 70; default: return 0; }
            default:
                switch (tier) { case RunnerTier.Elite: return 1; case RunnerTier.Gold: return 5; case RunnerTier.Silver: return 14; default: return 80; }
        }
    }

    // Money a pack pays when its tier is already completely collected (2026-11-27, the user: the odds stay fixed, so
    // Elite does not get easier to get, and a complete tier gives money instead)
    public static int MoneyForTier(RunnerTier tier)
    {
        switch (tier)
        {
            case RunnerTier.Elite: return 2000;
            case RunnerTier.Gold: return 800;
            case RunnerTier.Silver: return 300;
            default: return 50;
        }
    }

    public static int CurrentPrice()
    {
        return FirstPackFree && RunnerCollection.PacksOpened == 0 ? 0 : PackPrice;
    }

    public static bool CanBuy()
    {
        return Money.Instance != null && !AllCollected() && Money.Instance.GetMoney() >= CurrentPrice();
    }

    // The runners a pack can hold: in the packs and not owned yet
    public static List<CardData> Available()
    {
        List<CardData> left = new List<CardData>();
        foreach (CardData card in RunnerCards.InPacks())
        {
            if (!RunnerCollection.Owns(card.RunnerName))
            {
                left.Add(card);
            }
        }
        return left;
    }

    // True when the player has every runner that packs can hold
    public static bool AllCollected()
    {
        return Available().Count == 0;
    }

    // The chance, from 0 to 1, that a pack bought in the shop rolls this tier
    public static float Chance(RunnerTier tier)
    {
        return Percent(PackKinds.Bronze, tier) / 100f;
    }

    // Picks the runner a pack will hold, without paying or adding anything yet. The pack is paid for and its runner
    // added by Commit, the moment the player actually opens it in the pack opening. Before (until 2026-11-14) the
    // runner was added at once, so a pack opening that never got shown (game closed, error) still gave the runner
    // and used up the free pack. Returns null when the player cannot afford it.
    public static PackResult Buy()
    {
        if (!CanBuy())
        {
            return null;
        }
        return Draw(PackKinds.Bronze, CurrentPrice());
    }

    // Pays for the pack and puts its runner in the collection. Safe to call more than once.
    public static void Commit(PackResult result)
    {
        if (result == null || result.committed) return;
        result.committed = true;
        if (result.paid > 0 && Money.Instance != null)
        {
            Money.Instance.AddMoney(-result.paid);
        }
        if (result.money > 0)
        {
            // Tier already complete: money, and the runner shown is one the player owns
            result.isNew = false;
            if (Money.Instance != null) Money.Instance.AddMoney(result.money);
        }
        else
        {
            result.isNew = RunnerCollection.AddFromPack(result.card.RunnerName);
        }
        GameAnalytics.Record("pack_opened", "tier", RunnerCards.Tier(result.card).ToString(), "paid", result.paid, "is_new", result.isNew, "money", result.money);
    }

    // A tier by the pack's odds
    static RunnerTier Roll(string pack)
    {
        int roll = Random.Range(0, 100);
        for (int i = (int)RunnerTier.Elite; i > 0; i--)
        {
            roll -= Percent(pack, (RunnerTier)i);
            if (roll < 0) return (RunnerTier)i;
        }
        return RunnerTier.Bronze;
    }

    // First the tier, by the pack's fixed odds (every tier counts, also complete ones); then any runner of that tier the
    // player does not have yet. If the tier is complete the pack pays money and shows a runner of the tier. The packs won
    // in contests (PrizePacks) are drawn here too, for nothing. Null only when the game has no runners at all.
    public static PackResult Draw(string pack, int price)
    {
        RunnerTier picked = Roll(pack);
        List<CardData> unowned = Available().FindAll(c => RunnerCards.Tier(c) == picked);
        PackResult result = new PackResult { paid = price, isNew = true };
        if (unowned.Count > 0)
        {
            result.card = unowned[Random.Range(0, unowned.Count)];
            return result;
        }
        // Complete tier: money, and show one of the tier's runners (the player owns it); if the tier has no runner at
        // all, any runner of the collection
        List<CardData> shown = RunnerCards.InPacks().FindAll(c => RunnerCards.Tier(c) == picked);
        if (shown.Count == 0) shown = RunnerCards.InPacks();
        if (shown.Count == 0) return null;
        result.card = shown[Random.Range(0, shown.Count)];
        result.money = MoneyForTier(picked);
        result.isNew = false;
        return result;
    }

    // A runner from these by a pack's odds ("Open packs", where a leg may ask for a woman or a man). When none of these is
    // of the tier that was rolled, the odds are rolled again.
    public static CardData DrawFrom(List<CardData> cards, string pack)
    {
        for (int attempt = 0; attempt < 200 && cards.Count > 0; attempt++)
        {
            RunnerTier picked = Roll(pack);
            List<CardData> ofTier = cards.FindAll(c => RunnerCards.Tier(c) == picked);
            if (ofTier.Count > 0) return ofTier[Random.Range(0, ofTier.Count)];
        }
        return cards.Count > 0 ? cards[Random.Range(0, cards.Count)] : null;
    }
}
