using System;
using System.Collections.Generic;

// Where the chat can stand without covering anything that can be clicked (2026-12-31, Anders: the replay's Pause button lay behind
// the chat's button). Only numbers here, so that it can be tried without Unity; what is on the screen is found by LobbyChat.
public static class ChatPlace
{
    public struct Box
    {
        public float x0, y0, x1, y1;
        public Box(float x0, float y0, float x1, float y1) { this.x0 = x0; this.y0 = y0; this.x1 = x1; this.y1 = y1; }
        public bool Empty => x1 <= x0 || y1 <= y0;
        public Box Cut(Box b) => new Box(Math.Max(x0, b.x0), Math.Max(y0, b.y0), Math.Min(x1, b.x1), Math.Min(y1, b.y1));
    }

    public const float Air = 10f;       // left free round every button
    const float Edge = 4f;              // and to the upper and lower edge of the screen
    const float CardCost = 400f;        // to lie wholly over a card counts as much as to move this far

    // The free place nearest to its home. buttons: never covered; cards: what the buttons are on, avoided when there is room beside.
    // edge: it only goes up and down (the tab in the edge). No place at all: it stays at home
    public static void Find(float homeX, float homeY, float width, float height, float screenWidth, float screenHeight, List<Box> buttons, List<Box> cards, bool edge, out float x, out float y)
    {
        x = homeX;
        y = homeY;
        float best = Cost(homeX, homeY, width, height, buttons, cards, 0f, float.MaxValue);
        if (best <= 0f) return;
        var xs = new List<float> { homeX };
        var ys = new List<float> { homeY };
        for (int k = 0; k < 2; k++)
            foreach (Box b in k == 0 ? buttons : cards)
            {
                Add(ys, b.y1 + Air, Edge, screenHeight - Edge - height);
                Add(ys, b.y0 - Air - height, Edge, screenHeight - Edge - height);
                if (edge) continue;
                Add(xs, b.x1 + Air, 0f, screenWidth - width);
                Add(xs, b.x0 - Air - width, 0f, screenWidth - width);
            }
        foreach (float tryX in xs)
            foreach (float tryY in ys)
            {
                float far = Math.Abs(tryX - homeX) + Math.Abs(tryY - homeY);
                if (far >= best) continue;
                float cost = Cost(tryX, tryY, width, height, buttons, cards, far, best);
                if (cost >= best) continue;
                best = cost;
                x = tryX;
                y = tryY;
            }
    }

    static void Add(List<float> to, float value, float least, float most)
    {
        if (value < least || value > most) return;
        foreach (float v in to) if (Math.Abs(v - value) < 1f) return;
        to.Add(value);
    }

    // float.MaxValue: over a button
    static float Cost(float x, float y, float width, float height, List<Box> buttons, List<Box> cards, float far, float best)
    {
        const float Near = Air - 0.5f;
        foreach (Box b in buttons)
            if (x < b.x1 + Near && x + width > b.x0 - Near && y < b.y1 + Near && y + height > b.y0 - Near) return float.MaxValue;
        float cost = far;
        foreach (Box c in cards)
        {
            Box over = c.Cut(new Box(x, y, x + width, y + height));
            if (over.Empty) continue;
            cost += 60f + CardCost * (over.x1 - over.x0) * (over.y1 - over.y0) / (width * height);
            if (cost >= best) return cost;
        }
        return cost;
    }
}
