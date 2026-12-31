#ifndef TV_ROOMS_INCLUDED
#define TV_ROOMS_INCLUDED

// What one sees through the town's windows (2026-12-30, Anders: "fler roliga detaljer på husen så att man kan se mer när man
// tittar in i fönsterna"): homes with a sofa, bookshelves, a kitchen or a child's room, a lamp in the ceiling, somebody at
// home now and then, and pots, lamps, a cat or a model ship on the sill; and shops that show what their sign says they sell.
// Nothing here is a triangle: the view ray from TvTownLit is met with a few upright planes in the room, and the things
// stand on them as shapes worked out from distances, their edges as wide as a pixel (aa). Only asked for close by
// (TvTownLit _BumpFar). All colours linear. Uses TvHash (TvTownLit) and TvNoise.

// How much of a pixel lies inside, from the distance to the edge (below 0 inside)
float TvInk (float d, float aa) { return saturate(0.5 - d / aa); }
float TvBlock (float2 p, float2 mid, float2 half_, float aa)
{
    float2 d = abs(p - mid) - half_;
    return TvInk(max(d.x, d.y), aa);
}
float TvDot (float2 p, float2 mid, float r, float aa) { return TvInk(length(p - mid) - r, aa); }
float TvOval (float2 p, float2 mid, float2 r, float aa) { return TvInk((length((p - mid) / r) - 1.0) * min(r.x, r.y), aa); }
// How far from the line a to b
float TvLine (float2 p, float2 a, float2 b)
{
    float2 u = p - a, v = b - a;
    return length(u - v * saturate(dot(u, v) / dot(v, v)));
}
void TvLay (inout float3 c, inout float cover, float3 col, float ink)
{
    c = lerp(c, col, ink);
    cover = max(cover, ink);
}

// Quiet colours of things in a home, and the brighter ones of what is on show in a shop
float3 TvHomeColour (float h)
{
    return h < 0.16 ? float3(0.42, 0.13, 0.08) : h < 0.32 ? float3(0.10, 0.20, 0.27) : h < 0.48 ? float3(0.50, 0.36, 0.13)
         : h < 0.64 ? float3(0.13, 0.24, 0.16) : h < 0.80 ? float3(0.55, 0.50, 0.40) : float3(0.24, 0.14, 0.20);
}
float3 TvGayColour (float h)
{
    return h < 0.17 ? float3(0.62, 0.08, 0.06) : h < 0.34 ? float3(0.05, 0.22, 0.50) : h < 0.50 ? float3(0.75, 0.48, 0.05)
         : h < 0.67 ? float3(0.07, 0.36, 0.17) : h < 0.84 ? float3(0.72, 0.68, 0.60) : float3(0.55, 0.18, 0.35);
}

// Books on shelves. p: along the wall and up from the floor; shelves row high
float3 TvBooks (float2 p, float row, float seed, float aa)
{
    float r = floor(p.y / row), y = p.y - r * row, wide = 0.035 + 0.02 * TvHash(float3(r, seed, 2.0));
    float b = floor(p.x / wide), h = TvHash(float3(b, r, seed)), h2 = TvHash(float3(r, b, seed + 4.0));
    float3 wood = float3(0.20, 0.12, 0.065);
    if (y < 0.03) return wood * 1.3;
    float3 back = wood * 0.28;
    // (a gap with something else in it here and there)
    float group = TvHash(float3(floor(b / 7.0), r, seed + 9.0));
    if (group < 0.14) return lerp(back, TvHomeColour(h2 * 0.2 + group * 5.0), TvOval(float2(p.x - (floor(b / 7.0) + 0.5) * 7.0 * wide, y), float2(0.0, 0.12), float2(0.06, 0.09), aa));
    float tall = row * (0.58 + 0.27 * h);
    float3 spine = TvHomeColour(h2) * (0.7 + 0.7 * h);
    spine *= 1.0 - 0.45 * saturate(abs(frac(p.x / wide) - 0.5) * 2.0 - 0.7) * 3.0;
    if (h > 0.5) spine = lerp(spine, float3(0.55, 0.42, 0.18), TvIn(y, tall * 0.72, tall * 0.78, aa));
    // far off only their mean
    float fine = saturate(1.6 - aa / wide * 1.6);
    return lerp(float3(0.17, 0.12, 0.09), lerp(back, spine, TvInk(y - tall, aa)), fine);
}

// A picture in its frame, middle at c: hills under a sky, or a few fields of colour
float3 TvPicture (float3 wall, float2 p, float2 mid, float2 half_, float seed, float aa)
{
    float rim = TvBlock(p, mid, half_, aa), inside = TvBlock(p, mid, half_ - 0.035, aa);
    float2 q = (p - mid) / half_;
    float3 art;
    if (seed < 0.5)
    {
        float hill = 0.15 * sin(q.x * 3.0 + seed * 40.0) + 0.1 * sin(q.x * 7.0);
        art = q.y > hill ? lerp(float3(0.62, 0.55, 0.40), float3(0.25, 0.42, 0.58), saturate(q.y)) : q.y > hill - 0.5 ? float3(0.12, 0.24, 0.12) : float3(0.40, 0.33, 0.12);
        art = lerp(art, float3(0.85, 0.62, 0.25), TvDot(q, float2(0.4, 0.5), 0.16, 0.06));
    }
    else
    {
        art = float3(0.62, 0.58, 0.50);
        art = lerp(art, TvGayColour(frac(seed * 13.0)), TvDot(q, float2(-0.2, 0.1), 0.5, 0.06));
        art = lerp(art, TvGayColour(frac(seed * 29.0)), TvBlock(q, float2(0.35, -0.3), float2(0.4, 0.3), 0.06));
    }
    float3 frame = frac(seed * 7.0) < 0.5 ? float3(0.38, 0.26, 0.10) : float3(0.03, 0.03, 0.03);
    return lerp(lerp(wall, frame, rim), art, inside);
}

// Somebody in the room. p: from their feet; they shift their weight a little, and some of them wave
float4 TvSomebody (float2 p, float seed, float aa)
{
    float t = _Time.y, h1 = frac(seed * 17.0), h2 = frac(seed * 43.0), h3 = frac(seed * 71.0);
    float tall = 1.56 + 0.26 * h1;
    p.x -= sin(t * (0.5 + 0.4 * h2) + seed * 30.0) * 0.035 * saturate(p.y);
    p /= tall / 1.7;
    float3 skin = h3 < 0.72 ? float3(0.58, 0.36, 0.25) : h3 < 0.88 ? float3(0.30, 0.16, 0.09) : float3(0.42, 0.25, 0.15);
    float3 shirt = TvGayColour(h2) * 0.8, hair = h1 < 0.3 ? float3(0.42, 0.28, 0.10) : h1 < 0.7 ? float3(0.09, 0.05, 0.03) : float3(0.32, 0.31, 0.29);
    float3 c = shirt;
    float cover = 0.0;
    TvLay(c, cover, float3(0.05, 0.06, 0.10), TvBlock(p, float2(0.0, 0.42), float2(0.13, 0.43), aa));
    // shoulders narrower down to the waist
    float wide = lerp(0.145, 0.20, saturate((p.y - 0.85) / 0.45)) * (1.0 - 0.75 * smoothstep(1.34, 1.47, p.y));
    TvLay(c, cover, shirt * (0.85 + 0.25 * saturate(0.5 + p.x * 3.0)), TvInk(max(abs(p.x) - wide, max(0.82 - p.y, p.y - 1.46)), aa));
    // one arm along the body, the other along it too, or up and waving
    TvLay(c, cover, shirt * 0.8, TvInk(TvLine(p, float2(-0.19, 1.35), float2(-0.24, 1.02)) - 0.045, aa));
    if (h3 > 0.45)
    {
        float2 el = float2(0.33, 1.28), hand = el + float2(0.10 * sin(t * 7.0 + seed * 9.0), 0.27) * 1.0;
        float ink = max(TvInk(TvLine(p, float2(0.18, 1.36), el) - 0.045, aa), TvInk(TvLine(p, el, hand) - 0.036, aa));
        TvLay(c, cover, shirt * 0.95, ink);
        TvLay(c, cover, skin, TvDot(p, hand, 0.05, aa));
    }
    else
    {
        // a cup in the hand
        TvLay(c, cover, shirt * 0.95, max(TvInk(TvLine(p, float2(0.19, 1.35), float2(0.25, 1.08)) - 0.045, aa), TvInk(TvLine(p, float2(0.25, 1.08), float2(0.12, 1.14)) - 0.036, aa)));
        TvLay(c, cover, float3(0.75, 0.73, 0.68), TvBlock(p, float2(0.09, 1.18), float2(0.032, 0.045), aa));
    }
    TvLay(c, cover, skin * 0.8, TvBlock(p, float2(0.0, 1.48), float2(0.045, 0.06), aa));
    TvLay(c, cover, hair, TvOval(p, float2(0.0, 1.625), h2 < 0.5 ? float2(0.105, 0.125) : float2(0.115, 0.14), aa));
    if (h2 > 0.5) TvLay(c, cover, hair, TvBlock(p, float2(0.0, 1.53), float2(0.105, 0.09), aa));
    TvLay(c, cover, skin, TvOval(p, float2(0.0, 1.595), float2(0.08, 0.105), aa));
    float face = saturate(1.6 - aa * 60.0);
    c = lerp(c, float3(0.03, 0.02, 0.02), face * max(TvDot(p, float2(-0.03, 1.615), 0.010, aa), TvDot(p, float2(0.03, 1.615), 0.010, aa)));
    c = lerp(c, float3(0.32, 0.08, 0.06), face * TvInk(TvLine(p, float2(-0.028, 1.553), float2(0.028, 1.553)) - 0.006, aa));
    return float4(c, cover);
}

// ---- A home ----

// The wall facing the window. p: along it from the window's middle, up from the floor; kind 0..5
float3 TvHomeWall (float2 p, float kind, float3 paint, float3 h, float aa, inout float3 shine)
{
    float3 c = paint;
    // wallpaper: stripes, or a row of small flowers; a skirting board
    if (h.z < 0.35) c *= 0.93 + 0.12 * TvIn(frac(p.x / 0.16), 0.0, 0.5, min(aa / 0.16, 1.0));
    else if (h.z < 0.55) c = lerp(c, c * float3(0.75, 0.85, 0.70), TvDot(frac(p / 0.18 + float2(0.0, 0.5 * floor(p.x / 0.18))), float2(0.5, 0.5), 0.22, max(aa / 0.18, 0.05)) * saturate(1.5 - aa * 12.0));
    c = lerp(c, float3(0.60, 0.58, 0.53), TvIn(p.y, 0.0, 0.12, aa));
    p.x += (h.x - 0.5) * 0.7;
    if (kind < 0.5)
    {
        // a sofa with cushions, a picture over it, a standing lamp beside it
        c = TvPicture(c, p, float2(0.05, 1.62), float2(0.48, 0.30), h.y, aa);
        float3 cloth = TvHomeColour(h.x);
        float back = TvInk(max(abs(p.x) - 0.95, abs(p.y - 0.50) - 0.34) - 0.02, aa), arms = TvInk(max(abs(abs(p.x) - 0.95) - 0.10, abs(p.y - 0.36) - 0.24), aa);
        c = lerp(c, cloth * (0.75 + 0.35 * saturate(p.y)), back);
        c = lerp(c, cloth * (p.y > 0.42 ? 1.25 : 0.85), TvBlock(p, float2(0.0, 0.32), float2(0.88, 0.14), aa));
        c = lerp(c, cloth * 1.05, arms);
        c = lerp(c, TvGayColour(h.z), TvBlock(p, float2(-0.62, 0.60), float2(0.17, 0.15), aa));
        c = lerp(c, TvGayColour(frac(h.z * 5.0)), TvBlock(p, float2(0.55, 0.58), float2(0.16, 0.14), aa));
        c = lerp(c, float3(0.10, 0.08, 0.05), TvBlock(p, float2(1.30, 0.75), float2(0.012, 0.75), aa));
        float shade = TvInk(max(abs(p.x - 1.30) - (0.24 - 0.35 * (p.y - 1.42)), abs(p.y - 1.56) - 0.14), aa);
        c = lerp(c, float3(0.80, 0.68, 0.45), shade);
        shine += float3(1.0, 0.72, 0.36) * shade;
    }
    if (kind > 0.5 && kind < 1.5)
    {
        // a wall of books
        float ink = TvBlock(p, float2(0.0, 1.10), float2(1.25, 1.10), aa);
        c = lerp(c, TvBooks(p, 0.33, h.x * 60.0, aa), ink);
        c = lerp(c, float3(0.24, 0.145, 0.08), max(TvInk(abs(abs(p.x) - 1.25) - 0.025, aa), TvInk(abs(p.x) - 0.02, aa)) * TvIn(p.y, 0.0, 2.2, aa));
    }
    if (kind > 1.5 && kind < 2.5)
    {
        // a kitchen: cupboards low and high, tiles between them, a hood, pots and jars on the worktop
        float3 door = h.x < 0.4 ? float3(0.62, 0.61, 0.57) : h.x < 0.7 ? float3(0.20, 0.31, 0.26) : float3(0.17, 0.25, 0.36);
        float seam = TvInk(abs(frac(p.x / 0.5) - 0.5) * 0.5 - 0.237, aa);      // 1 on a door, 0 between two
        float knob = TvDot(float2((frac(p.x / 0.5) - 0.5) * 0.5, p.y), float2(0.18, 0.72), 0.018, aa) + TvDot(float2((frac(p.x / 0.5) - 0.5) * 0.5, p.y), float2(0.18, 1.58), 0.018, aa);
        c = lerp(c, lerp(door * 0.45, door, seam), TvIn(p.y, 0.12, 0.88, aa));
        c = lerp(c, lerp(float3(0.60, 0.60, 0.56), float3(0.42, 0.42, 0.40), saturate(TvIn(frac(p.x / 0.12), 0.0, 0.08, max(aa / 0.12, 0.02)) + TvIn(frac(p.y / 0.12), 0.0, 0.08, max(aa / 0.12, 0.02)))), TvIn(p.y, 0.93, 1.45, aa));
        c = lerp(c, float3(0.26, 0.16, 0.085), TvIn(p.y, 0.88, 0.93, aa));
        c = lerp(c, lerp(door * 0.45, door, seam), TvIn(p.y, 1.45, 2.15, aa));
        c = lerp(c, float3(0.45, 0.36, 0.20), saturate(knob));
        // the stove, its hood and a copper pot
        c = lerp(c, float3(0.05, 0.05, 0.055), TvBlock(p, float2(0.45, 0.50), float2(0.28, 0.36), aa));
        c = lerp(c, float3(0.40, 0.41, 0.42), TvInk(max(abs(p.x - 0.45) - 0.16 - 0.30 * saturate((1.85 - p.y) * 1.6), abs(p.y - 1.80) - 0.36), aa));
        c = lerp(c, float3(0.50, 0.20, 0.08), TvBlock(p, float2(0.36, 1.00), float2(0.10, 0.07), aa));
        float jar = floor(p.x / 0.15), hj = TvHash(float3(jar, h.x * 31.0, 3.0));
        if (p.x < 0.1 && hj > 0.35) c = lerp(c, TvGayColour(frac(hj * 9.0)), TvBlock(p, float2((jar + 0.5) * 0.15, 0.93 + 0.05 + 0.05 * hj), float2(0.045, 0.05 + 0.05 * hj), aa));
    }
    if (kind > 2.5 && kind < 3.5)
    {
        // a bed's head with pillows, a picture, a wardrobe
        c = TvPicture(c, p, float2(-0.35, 1.70), float2(0.30, 0.24), h.y, aa);
        c = lerp(c, float3(0.24, 0.15, 0.085), TvBlock(p, float2(-0.35, 0.60), float2(0.82, 0.45), aa));
        c = lerp(c, float3(0.70, 0.69, 0.66), TvInk(length(max(abs(float2(abs(p.x + 0.35) - 0.38, p.y - 0.72)) - float2(0.24, 0.08), 0.0)) - 0.06, aa));
        c = lerp(c, TvHomeColour(h.x) * (0.9 + 0.2 * TvIn(frac(p.x / 0.2), 0.0, 0.5, max(aa * 5.0, 0.05))), TvBlock(p, float2(-0.35, 0.36), float2(0.80, 0.24), aa));
        float3 wood = h.z < 0.5 ? float3(0.60, 0.58, 0.53) : float3(0.27, 0.17, 0.095);
        c = lerp(c, wood * (1.0 - 0.6 * TvInk(abs(p.x - 1.15) - 0.008, aa)), TvBlock(p, float2(1.15, 1.02), float2(0.48, 1.02), aa));
    }
    if (kind > 3.5 && kind < 4.5)
    {
        // a child's room: a string of flags, a shelf of toys, a bear on the floor and a map of the world... of the forest
        float sag = 2.02 + 0.10 * p.x * p.x, fx = frac(p.x / 0.22) - 0.5, fy = sag - p.y;
        c = lerp(c, TvGayColour(TvHash(float3(floor(p.x / 0.22), h.x * 9.0, 5.0))), TvInk(max(abs(fx) * 0.22 - 0.09 * (1.0 - fy / 0.2), max(-fy, fy - 0.2)), aa));
        c = lerp(c, float3(0.26, 0.16, 0.09), TvBlock(p, float2(0.3, 1.18), float2(0.8, 0.015), aa));
        float slot = floor(p.x / 0.2), ht = TvHash(float3(slot, h.x * 17.0, 8.0));
        float2 tq = float2(p.x - (slot + 0.5) * 0.2, p.y - 1.195);
        if (abs(p.x - 0.3) < 0.8) c = lerp(c, TvGayColour(frac(ht * 7.0)), ht < 0.35 ? TvDot(tq, float2(0.0, 0.075), 0.075, aa) : ht < 0.75 ? TvBlock(tq, float2(0.0, 0.06 + 0.08 * ht), float2(0.065, 0.06 + 0.08 * ht), aa) : 0.0);
        // the bear
        float2 bq = p - float2(-0.75, 0.0);
        float3 fur = float3(0.34, 0.19, 0.08);
        c = lerp(c, fur, max(TvOval(bq, float2(0.0, 0.28), float2(0.20, 0.27), aa), max(TvDot(bq, float2(0.0, 0.66), 0.17, aa), max(TvDot(bq, float2(-0.14, 0.80), 0.06, aa), TvDot(bq, float2(0.14, 0.80), 0.06, aa)))));
        c = lerp(c, fur * 1.8, max(TvOval(bq, float2(0.0, 0.27), float2(0.12, 0.17), aa), TvOval(bq, float2(0.0, 0.61), float2(0.07, 0.05), aa)));
        c = lerp(c, float3(0.02, 0.02, 0.02), max(TvDot(bq, float2(0.0, 0.63), 0.02, aa), max(TvDot(bq, float2(-0.06, 0.71), 0.015, aa), TvDot(bq, float2(0.06, 0.71), 0.015, aa))));
    }
    if (kind > 4.5)
    {
        // a dining room: a sideboard with candlesticks, a wall clock, pictures
        c = TvPicture(c, p, float2(-0.55, 1.60), float2(0.26, 0.34), h.y, aa);
        c = TvPicture(c, p, float2(0.10, 1.60), float2(0.22, 0.30), frac(h.y * 3.7), aa);
        c = lerp(c, float3(0.25, 0.14, 0.07), TvBlock(p, float2(-0.2, 0.46), float2(0.85, 0.40), aa));
        c = lerp(c, float3(0.12, 0.065, 0.03), TvBlock(p, float2(-0.2, 0.46), float2(0.010, 0.36), aa));
        c = lerp(c, float3(0.70, 0.68, 0.60), max(TvBlock(p, float2(-0.75, 0.98), float2(0.012, 0.12), aa), TvBlock(p, float2(-0.62, 0.98), float2(0.012, 0.12), aa)));
        c = lerp(c, TvGayColour(h.x), TvOval(p, float2(0.25, 0.97), float2(0.10, 0.11), aa));
        c = lerp(lerp(c, float3(0.20, 0.11, 0.05), TvDot(p, float2(0.85, 1.75), 0.20, aa)), float3(0.72, 0.70, 0.64), TvDot(p, float2(0.85, 1.75), 0.165, aa));
        float2 k = p - float2(0.85, 1.75);
        c = lerp(c, float3(0.03, 0.03, 0.03), max(TvInk(TvLine(k, float2(0.0, 0.0), float2(0.07, 0.05)) - 0.009, aa), TvInk(TvLine(k, float2(0.0, 0.0), float2(-0.03, 0.13)) - 0.006, aa)));
    }
    return c;
}

// What stands on the sill, just inside the pane. p: from the opening's lower middle; wide: the opening's width.
// Its colour, and how much of the pixel it covers; shine: light of its own
float4 TvSill (float2 p, float wide, float high, float3 h, float winter, float aa, inout float3 shine)
{
    float3 c = float3(0, 0, 0);
    float cover = 0.0;
    p.y -= 0.05;
    if (winter > 0.5 && h.y < 0.62)
    {
        // Christmas: seven lights in a row like a gable in most windows, a paper star in others
        if (h.y < 0.44)
        {
            float3 wood = h.x < 0.6 ? float3(0.62, 0.60, 0.55) : float3(0.42, 0.06, 0.05);
            TvLay(c, cover, wood, TvBlock(p, float2(0.0, 0.035), float2(0.24, 0.02), aa));
            float k = clamp(floor(p.x / 0.075 + 0.5), -3.0, 3.0), up = 0.30 - 0.055 * abs(k);
            TvLay(c, cover, wood, TvInk(max(abs(abs(p.x) * 0.733 + p.y - 0.225) - 0.014, abs(p.x) - 0.235), aa));
            TvLay(c, cover, float3(0.70, 0.68, 0.62), TvBlock(p, float2(k * 0.075, up - 0.045), float2(0.009, 0.04), aa));
            float flame = TvOval(p, float2(k * 0.075, up + 0.018), float2(0.011, 0.024), aa);
            TvLay(c, cover, float3(1.0, 0.80, 0.42), flame);
            shine += float3(2.4, 1.55, 0.65) * flame + float3(0.30, 0.17, 0.06) * exp(-14.0 * length(p - float2(k * 0.075, up)));
        }
        else
        {
            float2 q = p - float2(0.0, high * 0.60);
            float ang = frac(atan2(q.x, q.y) / 6.2831853 * 7.0 + 0.5) - 0.5, r = length(q);
            float star = TvInk(r - 0.24 * (1.0 - 1.35 * abs(ang)), aa);
            TvLay(c, cover, float3(0.10, 0.08, 0.06), TvInk(max(abs(q.x) - 0.004, -q.y), aa));
            float3 paper = h.x < 0.5 ? float3(0.90, 0.72, 0.45) : float3(0.85, 0.22, 0.12);
            TvLay(c, cover, paper * (ang > 0.0 ? 1.0 : 0.72), star);
            shine += paper * star * (1.2 - 2.6 * r) * (ang > 0.0 ? 1.0 : 0.72);
        }
        return float4(c, cover);
    }
    if (h.z < 0.22) return float4(c, 0.0);
    // Two to four places along the sill, something on about half of them
    float n = clamp(floor(wide / 0.36), 1.0, 7.0), step_ = wide / n, k = clamp(floor(p.x / step_ + n * 0.5), 0.0, n - 1.0);
    float a = TvHash(float3(k, h.x * 71.0, h.y * 13.0)), b = TvHash(float3(h.y * 37.0, k, h.z * 11.0));
    float2 q = float2(p.x - (k + 0.5 - n * 0.5) * step_, p.y);
    float3 clay = b < 0.5 ? float3(0.42, 0.17, 0.08) : b < 0.75 ? float3(0.62, 0.60, 0.55) : TvHomeColour(frac(b * 9.0));
    // (which thing it is, as a number: see TvWare)
    float what = a < 0.36 ? 0.0 : a < 0.45 ? 1.0 : a < 0.61 ? 3.0 : a < 0.67 ? 4.0 : a < 0.74 ? 5.0 : 6.0;
    if (what > 2.5 && what < 3.5 && a < 0.53 && k < 0.5 + floor(n * 0.5) && k > floor(n * 0.5) - 1.5) what = 2.0;
    if (what < 0.5)
    {
        float rough = 0.05 * (TvNoise(float3(q * 28.0, k + h.x * 20.0)) - 0.5);
        if (a < 0.20)
        {
            // a geranium
            float bush = TvInk((length((q - float2(0.0, 0.24)) / float2(1.15, 1.0)) - 0.115) - rough, aa);
            TvLay(c, cover, lerp(float3(0.035, 0.10, 0.025), float3(0.12, 0.25, 0.06), TvNoise(float3(q * 42.0, 1.0))), bush);
            float2 fq = q * 21.0, fi = floor(fq);
            float hf = TvHash(float3(fi, k + h.y * 40.0));
            float bloom = hf > 0.45 && q.y > 0.20 ? TvDot(frac(fq), float2(0.5, 0.5), 0.40, max(aa * 21.0, 0.1)) * TvInk(length(q - float2(0.0, 0.27)) - 0.12, aa) : 0.0;
            TvLay(c, cover, b < 0.4 ? float3(0.70, 0.04, 0.05) : b < 0.7 ? float3(0.75, 0.28, 0.42) : float3(0.80, 0.76, 0.72), bloom);
        }
        else
        {
            // long leaves up and out of the pot, or a round cactus
            if (a < 0.31)
            {
                float leaf = 1.0;
                for (float l = -2.0; l < 2.5; l += 1.0)
                {
                    float tall = 0.42 - 0.05 * abs(l), t = saturate((q.y - 0.12) / tall), x = q.x - l * (0.014 + 0.075 * t * t);
                    leaf = min(leaf, max(abs(x) - 0.024 * (1.0 - t * t) - 0.002, max(0.10 - q.y, q.y - 0.12 - tall)));
                }
                TvLay(c, cover, float3(0.06, 0.17, 0.05) * (0.8 + 0.8 * TvNoise(float3(q.x * 90.0, q.y * 12.0, k))), TvInk(leaf, aa));
            }
            else
            {
                float ball = TvOval(q, float2(0.0, 0.20), float2(0.065, 0.10), aa);
                TvLay(c, cover, float3(0.08, 0.20, 0.08) * (0.7 + 0.6 * abs(sin(q.x * 110.0))), ball);
                TvLay(c, cover, float3(0.75, 0.15, 0.35), TvDot(q, float2(0.01, 0.305), 0.022, aa));
            }
        }
        float body = TvInk(max(abs(q.x) - 0.055 - 0.20 * q.y, max(-q.y, q.y - 0.12)), aa), lip = TvBlock(q, float2(0.0, 0.118), float2(0.085, 0.014), aa);
        TvLay(c, cover, clay * (1.15 - 6.0 * abs(q.x + 0.02)), body);
        TvLay(c, cover, clay * 1.2, lip);
    }
    if (what > 0.5 && what < 1.5)
    {
        // a small lamp, lit in the evenings
        TvLay(c, cover, clay, max(TvOval(q, float2(0.0, 0.09), float2(0.055, 0.075), aa), TvBlock(q, float2(0.0, 0.17), float2(0.010, 0.05), aa)));
        float shade = TvInk(max(abs(q.x) - 0.075 - 0.30 * (0.36 - q.y), abs(q.y - 0.28) - 0.08), aa);
        TvLay(c, cover, float3(0.78, 0.70, 0.55), shade);
        shine += float3(1.7, 1.15, 0.55) * shade * (1.0 - 1.6 * abs(q.x) / 0.2);
    }
    if (what > 1.5 && what < 2.5)
    {
        // a cat that looks out: its tail lies along the sill and flicks now and then
        float3 fur = b < 0.3 ? float3(0.030, 0.028, 0.030) : b < 0.6 ? float3(0.45, 0.20, 0.06) : b < 0.8 ? float3(0.20, 0.19, 0.18) : float3(0.66, 0.63, 0.58);
        float turn = sin(_Time.y * 0.35 + h.x * 40.0) * 0.012, flick = sin(_Time.y * 2.3 + h.y * 20.0) * saturate(sin(_Time.y * 0.45 + h.x * 9.0) * 3.0);
        float2 head = float2(turn, 0.285);
        float tail = min(TvLine(q, float2(0.05, 0.022), float2(0.135, 0.022)), TvLine(q, float2(0.135, 0.022), float2(0.165, 0.045 + 0.022 * flick)));
        float ink = max(max(TvOval(q, float2(0.0, 0.10), float2(0.085, 0.12), aa), TvOval(q, float2(0.0, 0.19), float2(0.058, 0.085), aa)), max(TvOval(q, head, float2(0.062, 0.052), aa), TvInk(tail - 0.016, aa)));
        float2 e = float2(abs(q.x - head.x) - 0.040, q.y - head.y - 0.040);
        ink = max(ink, TvInk(max(abs(e.x) - 0.022 * (1.0 - e.y / 0.052), max(-e.y, e.y - 0.052)), aa));
        TvLay(c, cover, fur * (0.8 + 0.5 * saturate(q.y * 3.0)) * (b > 0.3 && b < 0.8 ? 0.8 + 0.35 * sin(q.y * 130.0 + q.x * 20.0) : 1.0), ink);
        float fine = saturate(1.6 - aa * 90.0);
        c = lerp(c, float3(0.70, 0.68, 0.62), fine * TvOval(q, float2(0.0, 0.17), float2(0.028, 0.05), aa) * (b < 0.8 ? 0.8 : 0.0));
        c = lerp(c, float3(0.62, 0.60, 0.10), fine * max(TvOval(q - head, float2(-0.024, 0.006), float2(0.012, 0.013), aa), TvOval(q - head, float2(0.024, 0.006), float2(0.012, 0.013), aa)));
        c = lerp(c, float3(0.01, 0.01, 0.01), fine * max(TvOval(q - head, float2(-0.024, 0.006), float2(0.004, 0.012), aa), TvOval(q - head, float2(0.024, 0.006), float2(0.004, 0.012), aa)));
        c = lerp(c, float3(0.45, 0.16, 0.15), fine * TvDot(q - head, float2(0.0, -0.014), 0.007, aa));
    }
    if (what > 2.5 && what < 3.5)
    {
        // a vase of tulips
        for (float l = -1.0; l < 1.5; l += 1.0)
        {
            float2 top = float2(l * 0.062, 0.34 - 0.03 * abs(l));
            TvLay(c, cover, float3(0.08, 0.20, 0.05), TvInk(TvLine(q, float2(l * 0.015, 0.14), top) - 0.006, aa));
            TvLay(c, cover, TvGayColour(frac(b * 5.0)), TvOval(q, top, float2(0.024, 0.034), aa));
        }
        TvLay(c, cover, TvHomeColour(frac(b * 3.0)) * (1.4 - 9.0 * abs(q.x + 0.012)), TvInk(max(abs(q.x) - 0.030 - 0.028 * sin(saturate(q.y / 0.17) * 3.1), max(-q.y, q.y - 0.17)), aa));
    }
    if (what > 3.5 && what < 4.5)
    {
        // a model ship with all sails set
        float3 hull = b < 0.5 ? float3(0.22, 0.10, 0.04) : float3(0.05, 0.10, 0.20);
        TvLay(c, cover, float3(0.16, 0.09, 0.04), max(TvInk(abs(q.x) - 0.004, aa) * TvIn(q.y, 0.05, 0.34, aa), TvBlock(q, float2(0.0, 0.01), float2(0.05, 0.01), aa)));
        float2 s = float2(abs(q.x), q.y);
        TvLay(c, cover, float3(0.74, 0.70, 0.60), TvInk(max(q.x > 0.0 ? q.x - 0.105 * (1.0 - (q.y - 0.10) / 0.22) : -q.x - 0.13 * (1.0 - (q.y - 0.10) / 0.24), max(0.10 - q.y, 0.007 - s.x)), aa) * (q.y < 0.34 ? 1.0 : 0.0));
        TvLay(c, cover, hull, TvInk(max(abs(q.y - 0.055) - 0.028, s.x - 0.085 - 0.9 * (q.y - 0.027)), aa));
        TvLay(c, cover, float3(0.65, 0.06, 0.05), TvBlock(q, float2(0.018, 0.335), float2(0.018, 0.010), aa));
    }
    if (what > 4.5 && what < 5.5)
    {
        // a pile of books with a cup on it, or a pair of candlesticks
        if (b < 0.5)
        {
            float row = floor(q.y / 0.032);
            TvLay(c, cover, TvHomeColour(TvHash(float3(row, k, h.x * 40.0))) * 1.2, row > -0.5 && row < 3.5 ? TvInk(abs(q.x - 0.012 * sin(row * 5.0)) - 0.085 + 0.008 * row, aa) * TvIn(frac(q.y / 0.032), 0.0, 0.88, max(aa / 0.032, 0.05)) : 0.0);
            TvLay(c, cover, float3(0.74, 0.73, 0.70), TvBlock(q, float2(0.01, 0.165), float2(0.032, 0.036), aa));
        }
        else
        {
            float2 s = float2(abs(q.x) - 0.06, q.y);
            TvLay(c, cover, float3(0.48, 0.33, 0.12), max(TvBlock(s, float2(0.0, 0.01), float2(0.034, 0.010), aa), TvBlock(s, float2(0.0, 0.07), float2(0.008, 0.06), aa)));
            TvLay(c, cover, float3(0.74, 0.72, 0.66), TvBlock(s, float2(0.0, 0.20), float2(0.010, 0.075), aa));
            float flame = TvOval(s, float2(0.0, 0.295), float2(0.008, 0.018), aa);
            shine += float3(2.4, 1.5, 0.6) * flame;
        }
    }
    return float4(c, cover);
}

// ---- Shops ----

// kind (TvTownAtlas.ShopOf): 0 this and that, 1 bread and cakes, 2 a café or a bar, 3 books, 4 flowers, 5 shoes, 6 clothes, 7 a
// hairdresser, 8 ice cream, 9 clocks, 10 bicycles, 11 toys, 12 music, 13 sport and maps, 14 spectacles and medicine, 15 old things
// What stands in a shop window, one thing in each place along it. q: from the middle of the place, up
// from the low shelf it stands on; slot: how wide the place is; hA, hB: the thing's own numbers
// (One "if" after the other and never a long chain of "else if": Unity reads a surface shader with a small parser first, which
// keeps every "else" it is inside of and gives up at about ten: "Parser stack overflow", and every house in the game was
// drawn flat and unlit, 2026-12-31. Docs/shader_parse checks it without Unity)
float4 TvWare (float kind, float2 q, float slot, float hA, float hB, float aa)
{
    float3 c = TvGayColour(hB);
    float cover = 0.0;
    if (kind < 1.5)
    {
        // A baker's: loaves in a basket, buns in heaps, a cake on a stand
        float3 crust = lerp(float3(0.36, 0.17, 0.055), float3(0.58, 0.34, 0.13), hB);
        if (hA < 0.4)
        {
            for (float l = -1.0; l < 1.5; l += 1.0)
                TvLay(c, cover, crust * (1.0 + 0.15 * l) * (0.75 + 0.5 * saturate((q.y - 0.12) * 5.0)), TvInk(TvLine(q, float2(l * 0.06, 0.08), float2(l * 0.10, 0.46 - 0.05 * abs(l))) - 0.036, aa));
            TvLay(c, cover, float3(0.32, 0.19, 0.08) * (0.7 + 0.5 * TvIn(frac(q.y / 0.03 + 0.5 * floor(q.x / 0.04)), 0.0, 0.5, max(aa / 0.03, 0.1))), TvInk(max(abs(q.x) - 0.11 - 0.2 * q.y, max(-q.y, q.y - 0.18)), aa));
        }
        else if (hA < 0.72)
        {
            float row = floor(q.y / 0.075), n = 3.0 - row, x = q.x / 0.10 + n * 0.5, i = floor(x);
            if (row > -0.5 && row < 2.5 && i > -0.5 && i < n - 0.5)
            {
                float2 b = float2((frac(x) - 0.5) * 0.10, q.y - row * 0.075);
                TvLay(c, cover, crust * (0.65 + 5.0 * saturate(b.y)) , TvOval(b, float2(0.0, 0.036), float2(0.050, 0.042), aa));
                TvLay(c, cover, float3(0.75, 0.72, 0.66), TvInk(abs(abs(b.x) + b.y - 0.065) - 0.004, aa) * TvOval(b, float2(0.0, 0.036), float2(0.044, 0.040), aa) * step(0.5, hB));
            }
        }
        else
        {
            TvLay(c, cover, float3(0.70, 0.69, 0.66), max(TvBlock(q, float2(0.0, 0.18), float2(0.17, 0.010), aa), max(TvBlock(q, float2(0.0, 0.09), float2(0.014, 0.09), aa), TvBlock(q, float2(0.0, 0.01), float2(0.07, 0.012), aa))));
            float3 cream = hB < 0.5 ? float3(0.30, 0.44, 0.16) : float3(0.72, 0.42, 0.42);
            TvLay(c, cover, cream, TvInk(max(abs(q.x) - 0.135, max(0.19 - q.y, q.y - 0.27 - 0.045 * sqrt(saturate(1.0 - q.x * q.x / 0.0182)))), aa));
            TvLay(c, cover, float3(0.75, 0.72, 0.68), TvInk(abs(q.x) - 0.135, aa) * TvIn(q.y, 0.19, 0.205, aa));
            TvLay(c, cover, float3(0.70, 0.05, 0.07), TvDot(q, float2(0.0, 0.335), 0.022, aa));
        }
    }
    if (kind > 1.5 && kind < 3.5)
    {
        // Books standing up, their covers to the street, some leaning in a pile
        float3 jacket = TvGayColour(hB) * (0.7 + 0.5 * hA);
        float half_ = min(slot * 0.40, 0.13), tall = 0.30 + 0.12 * hA;
        TvLay(c, cover, jacket, TvBlock(q, float2(0.0, tall * 0.5), float2(half_, tall * 0.5), aa));
        TvLay(c, cover, float3(0.75, 0.72, 0.62), max(TvBlock(q, float2(0.0, tall * 0.80), float2(half_ * 0.7, 0.014), aa), TvBlock(q, float2(0.0, tall * 0.70), float2(half_ * 0.45, 0.010), aa)) * cover);
        TvLay(c, cover, TvGayColour(frac(hB * 7.0)), TvDot(q, float2(0.0, tall * 0.36), half_ * 0.55, aa) * cover);
        TvLay(c, cover, jacket * 0.35, TvInk(abs(q.x + half_ * 0.9) - 0.006, aa) * cover);
    }
    if (kind > 3.5 && kind < 4.5)
    {
        // Flowers in zinc buckets
        float2 fq = q * 15.0;
        float hf = TvHash(float3(floor(fq), hA * 50.0));
        float crown = TvInk(length((q - float2(0.0, 0.44)) / float2(1.0, 0.95)) - min(slot * 0.46, 0.19) - 0.05 * (TvNoise(float3(q * 20.0, hA * 9.0)) - 0.5), aa);
        TvLay(c, cover, lerp(float3(0.03, 0.09, 0.02), float3(0.12, 0.24, 0.06), TvNoise(float3(q * 34.0, hB * 9.0))), max(crown, TvInk(max(abs(q.x) - 0.05 - 0.15 * (q.y - 0.2), abs(q.y - 0.30) - 0.10), aa)));
        float bloom = TvDot(frac(fq) + 0.25 * (hf - 0.5), float2(0.5, 0.5), 0.42, max(aa * 15.0, 0.1)) * step(0.25, hf) * crown * step(0.33, q.y);
        TvLay(c, cover, lerp(hB < 0.25 ? float3(0.75, 0.05, 0.08) : hB < 0.5 ? float3(0.85, 0.60, 0.08) : hB < 0.75 ? float3(0.75, 0.30, 0.48) : float3(0.80, 0.77, 0.74), float3(0.85, 0.7, 0.4), hf * 0.35) * (0.7 + 0.5 * hf), bloom);
        TvLay(c, cover, float3(0.33, 0.35, 0.37) * (1.25 - 5.0 * abs(q.x + 0.03)), TvInk(max(abs(q.x) - 0.075 - 0.15 * q.y, max(-q.y, q.y - 0.24)), aa));
    }
    if (kind > 4.5 && kind < 5.5)
    {
        // Shoes on small stands
        float stand = 0.05 + 0.26 * hA;
        TvLay(c, cover, float3(0.60, 0.56, 0.48), TvBlock(q, float2(0.0, stand * 0.5), float2(0.10, stand * 0.5), aa));
        float2 s = q - float2(0.0, stand);
        float3 leather = hB < 0.4 ? float3(0.20, 0.08, 0.03) : hB < 0.6 ? float3(0.02, 0.02, 0.022) : TvGayColour(hA);
        float up = 0.035 + 0.075 * smoothstep(0.02, -0.07, s.x) - 0.02 * smoothstep(0.08, 0.13, s.x);
        TvLay(c, cover, leather * (1.0 + 1.2 * saturate(s.y * 6.0)), TvInk(max(max(-0.12 - s.x, s.x - 0.13), max(0.012 - s.y, s.y - up)), aa));
        TvLay(c, cover, float3(0.70, 0.68, 0.62) * (hB < 0.6 ? 0.15 : 1.0), TvBlock(s, float2(0.005, 0.008), float2(0.13, 0.009), aa));
    }
    if (kind > 5.5 && kind < 6.5)
    {
        // Clothes on a tailor's dummy: a dress, or a jacket
        float up = q.y / 1.25;
        bool dress = hB < 0.5;
        float wide = up > 0.56 ? 0.10 + 0.075 * smoothstep(0.56, 0.80, up) - 0.13 * smoothstep(0.82, 0.92, up) : dress ? 0.10 + 0.36 * (0.56 - up) : 0.12 + 0.05 * (0.56 - up);
        float3 cloth = TvGayColour(frac(hA * 3.0)) * 0.9;
        TvLay(c, cover, float3(0.16, 0.10, 0.05), max(TvInk(abs(q.x) - 0.012, aa) * TvIn(q.y, 0.0, 0.5, aa), TvBlock(q, float2(0.0, 0.01), float2(0.12, 0.012), aa)));
        TvLay(c, cover, cloth * (1.15 - 2.2 * abs(q.x + 0.04)) * (0.9 + 0.12 * sin(q.x * 90.0) * saturate(0.5 - up) * 2.0), TvInk(max(abs(q.x) - wide, max((dress ? 0.16 : 0.34) - up, up - 0.92)), aa));
        TvLay(c, cover, float3(0.55, 0.45, 0.33), TvBlock(q, float2(0.0, 1.16), float2(0.035, 0.05), aa));
        if (dress) TvLay(c, cover, cloth * 0.35, TvIn(up, 0.545, 0.575, max(aa, 0.005)) * TvInk(abs(q.x) - wide, aa));
        else TvLay(c, cover, float3(0.74, 0.72, 0.68), TvInk(abs(q.x) - 0.045 * saturate((up - 0.62) / 0.26), aa) * TvIn(up, 0.62, 0.90, max(aa, 0.005)));
    }
    if (kind > 6.5 && kind < 8.5)
    {
        // Ice cream: big cones with two scoops
        TvLay(c, cover, float3(0.52, 0.29, 0.10) * (0.8 + 0.4 * TvIn(frac((q.x + q.y) / 0.035), 0.0, 0.5, max(aa / 0.035, 0.1))), TvInk(max(abs(q.x) - 0.30 * (q.y - 0.02), max(0.02 - q.y, q.y - 0.36)), aa));
        TvLay(c, cover, hB < 0.35 ? float3(0.72, 0.30, 0.34) : hB < 0.7 ? float3(0.78, 0.72, 0.52) : float3(0.20, 0.09, 0.045), TvDot(q, float2(0.0, 0.43), 0.115, aa));
        TvLay(c, cover, hA < 0.35 ? float3(0.36, 0.58, 0.32) : hA < 0.7 ? float3(0.80, 0.77, 0.70) : float3(0.70, 0.18, 0.22), TvDot(q, float2(0.0, 0.56), 0.095, aa));
        TvLay(c, cover, float3(0.70, 0.04, 0.05), TvDot(q, float2(0.02, 0.665), 0.022, aa));
    }
    if (kind > 8.5 && kind < 9.5)
    {
        // Clocks: all of them right, each its own size
        float r = 0.09 + 0.06 * hA, y = 0.05 + r + 0.20 * hB;
        float2 s = q - float2(0.0, y);
        TvLay(c, cover, float3(0.22, 0.12, 0.05), TvInk(max(abs(q.x) - 0.06 - 0.10 * saturate(1.0 - q.y / y), max(-q.y, q.y - y)), aa));
        TvLay(c, cover, hB < 0.5 ? float3(0.52, 0.35, 0.10) : float3(0.35, 0.36, 0.37), TvDot(s, float2(0.0, 0.0), r, aa));
        TvLay(c, cover, float3(0.78, 0.76, 0.70), TvDot(s, float2(0.0, 0.0), r * 0.84, aa));
        float t = _Time.y / 60.0 * 6.2831853;
        TvLay(c, cover, float3(0.02, 0.02, 0.02), max(TvInk(TvLine(s, float2(0.0, 0.0), float2(sin(0.8 + t / 60.0), cos(0.8 + t / 60.0)) * r * 0.45) - 0.007, aa), TvInk(TvLine(s, float2(0.0, 0.0), float2(sin(5.2 + t), cos(5.2 + t)) * r * 0.70) - 0.004, aa)));
    }
    if (kind > 9.5 && kind < 11.5)
    {
        // Toys: a tower of blocks, a ball, a wooden train, a teddy bear
        if (hA < 0.28)
        {
            float row = floor(q.y / 0.10);
            if (row > -0.5 && row < 3.5) TvLay(c, cover, TvGayColour(TvHash(float3(row, hB * 30.0, 2.0))), TvInk(abs(q.x - 0.02 * sin(row * 4.0 + hB * 9.0)) - 0.046, aa) * TvIn(frac(q.y / 0.10), 0.02, 0.96, max(aa * 10.0, 0.02)));
        }
        else if (hA < 0.48)
        {
            float2 s = q - float2(0.0, 0.13);
            TvLay(c, cover, frac(atan2(s.x, s.y) / 6.2831853 * 3.0 + 0.1) < 0.5 ? TvGayColour(hB) : float3(0.78, 0.76, 0.70), TvDot(s, float2(0.0, 0.0), 0.13, aa));
        }
        else if (hA < 0.72)
        {
            TvLay(c, cover, TvGayColour(hB), max(TvBlock(q, float2(-0.02, 0.10), float2(0.13, 0.045), aa), max(TvBlock(q, float2(-0.09, 0.19), float2(0.055, 0.06), aa), TvBlock(q, float2(0.07, 0.18), float2(0.018, 0.045), aa))));
            TvLay(c, cover, float3(0.70, 0.48, 0.06), max(TvDot(q, float2(-0.09, 0.045), 0.045, aa), max(TvDot(q, float2(0.0, 0.035), 0.035, aa), TvDot(q, float2(0.08, 0.035), 0.035, aa))));
        }
        else
        {
            float3 fur = lerp(float3(0.36, 0.19, 0.07), float3(0.58, 0.44, 0.28), hB);
            TvLay(c, cover, fur, max(TvOval(q, float2(0.0, 0.14), float2(0.105, 0.14), aa), max(TvDot(q, float2(0.0, 0.33), 0.088, aa), max(TvDot(q, float2(-0.07, 0.40), 0.032, aa), TvDot(q, float2(0.07, 0.40), 0.032, aa)))));
            TvLay(c, cover, fur * 0.8, max(TvOval(q, float2(-0.10, 0.045), float2(0.055, 0.045), aa), TvOval(q, float2(0.10, 0.045), float2(0.055, 0.045), aa)));
            TvLay(c, cover, fur * 1.6, TvOval(q, float2(0.0, 0.305), float2(0.038, 0.028), aa));
            TvLay(c, cover, float3(0.01, 0.01, 0.01), max(TvDot(q, float2(0.0, 0.315), 0.011, aa), max(TvDot(q, float2(-0.032, 0.352), 0.009, aa), TvDot(q, float2(0.032, 0.352), 0.009, aa))));
            TvLay(c, cover, float3(0.62, 0.05, 0.05), TvInk(max(abs(abs(q.x) - 0.022) - 0.02, abs(q.y - 0.243) - 0.014), aa));
        }
    }
    if (kind > 11.5 && kind < 12.5)
    {
        // Guitars and violins standing
        float s = 0.75 + 0.35 * hA;
        float2 g = q / s;
        float3 wood = hB < 0.6 ? lerp(float3(0.42, 0.18, 0.05), float3(0.60, 0.38, 0.14), hB) : TvGayColour(hA);
        TvLay(c, cover, float3(0.05, 0.03, 0.02), max(TvInk(abs(g.x) - 0.018, aa) * TvIn(g.y, 0.35, 0.92, aa), TvBlock(g, float2(0.0, 0.95), float2(0.032, 0.05), aa)));
        TvLay(c, cover, wood * (1.1 - 1.8 * abs(g.x + 0.04)), max(TvOval(g, float2(0.0, 0.16), float2(0.17, 0.155), aa), TvOval(g, float2(0.0, 0.36), float2(0.125, 0.12), aa)));
        TvLay(c, cover, float3(0.03, 0.02, 0.01), max(TvDot(g, float2(0.0, 0.29), 0.045, aa), TvBlock(g, float2(0.0, 0.12), float2(0.06, 0.009), aa)));
        TvLay(c, cover, float3(0.62, 0.58, 0.45), TvInk(abs(abs(g.x) - 0.007) - 0.0015, aa) * TvIn(g.y, 0.12, 0.92, aa) * saturate(1.5 - aa * 80.0));
    }
    if (kind > 12.5 && kind < 13.5)
    {
        // Orienteering and other sport: a control flag on its stand, a compass, a ball, a cup
        if (hA < 0.42)
        {
            TvLay(c, cover, float3(0.35, 0.36, 0.37), TvInk(abs(q.x) - 0.008, aa) * TvIn(q.y, 0.0, 0.72, aa));
            float2 s = q - float2(0.0, 0.50);
            TvLay(c, cover, s.x + s.y > 0.0 ? float3(0.80, 0.78, 0.74) : float3(0.78, 0.20, 0.02), TvBlock(s, float2(0.0, 0.0), float2(0.15, 0.15), aa));
        }
        else if (hA < 0.62)
        {
            TvLay(c, cover, float3(0.60, 0.63, 0.62), TvBlock(q, float2(0.0, 0.16), float2(0.075, 0.15), aa));
            TvLay(c, cover, float3(0.75, 0.74, 0.70), TvDot(q, float2(0.0, 0.20), 0.065, aa));
            TvLay(c, cover, float3(0.70, 0.04, 0.03), TvInk(max(abs(q.x) - 0.014 * (1.0 - (q.y - 0.20) / 0.055), max(0.20 - q.y, q.y - 0.255)), aa));
            TvLay(c, cover, float3(0.04, 0.05, 0.08), TvInk(max(abs(q.x) - 0.014 * (1.0 - (0.20 - q.y) / 0.055), max(q.y - 0.20, 0.145 - q.y)), aa));
        }
        else if (hA < 0.80)
        {
            float2 s = q - float2(0.0, 0.12);
            float spot = max(TvDot(s, float2(0.0, 0.0), 0.036, aa), TvInk(0.024 - abs(frac(atan2(s.x, s.y) / 6.2831853 * 5.0) - 0.5) * 0.10, aa) * TvInk(0.095 - length(s), aa));
            TvLay(c, cover, lerp(float3(0.78, 0.77, 0.73), float3(0.03, 0.03, 0.03), spot), TvDot(s, float2(0.0, 0.0), 0.12, aa));
        }
        else
        {
            float3 gold = float3(0.62, 0.40, 0.09) * (1.3 - 5.0 * abs(q.x + 0.02));
            TvLay(c, cover, gold * 0.7, TvInk(abs(length((q - float2(0.0, 0.30)) / float2(1.0, 0.75)) - 0.115) - 0.011, aa));
            TvLay(c, cover, gold, max(TvInk(max(abs(q.x) - 0.095 * sqrt(saturate((q.y - 0.17) / 0.2)), max(0.17 - q.y, q.y - 0.38)), aa), TvBlock(q, float2(0.0, 0.12), float2(0.013, 0.06), aa)));
            TvLay(c, cover, float3(0.10, 0.06, 0.03), TvBlock(q, float2(0.0, 0.035), float2(0.065, 0.035), aa));
        }
    }
    if (kind > 13.5 && kind < 14.5)
    {
        // Spectacles on small white heads' stands, bottles between them
        if (hA < 0.6)
        {
            TvLay(c, cover, float3(0.64, 0.62, 0.57), max(TvBlock(q, float2(0.0, 0.11), float2(0.012, 0.11), aa), TvBlock(q, float2(0.0, 0.01), float2(0.06, 0.012), aa)));
            float2 s = float2(abs(q.x) - 0.062, q.y - 0.245);
            TvLay(c, cover, float3(0.25, 0.32, 0.34), TvOval(s, float2(0.0, 0.0), float2(0.050, 0.042), aa));
            TvLay(c, cover, TvGayColour(hB) * 0.6, max(TvInk(abs(length(s / float2(1.0, 0.84)) - 0.050) - 0.007, aa), TvBlock(q, float2(0.0, 0.255), float2(0.014, 0.006), aa)));
        }
        else
        {
            float up = saturate(q.y / 0.30);
            TvLay(c, cover, lerp(float3(0.10, 0.28, 0.16), float3(0.20, 0.10, 0.04), step(0.5, hB)) * (1.4 - 9.0 * abs(q.x + 0.015)), TvInk(max(abs(q.x) - (up < 0.68 ? 0.052 : 0.020), max(-q.y, q.y - 0.30)), aa));
            TvLay(c, cover, float3(0.75, 0.72, 0.64), TvBlock(q, float2(0.0, 0.11), float2(0.044, 0.045), aa));
        }
    }
    if (kind > 14.5)
    {
        // Old things and tools: a lamp, a copper kettle, a watering can, a chest
        if (hA < 0.3)
        {
            TvLay(c, cover, float3(0.42, 0.28, 0.10), max(TvBlock(q, float2(0.0, 0.17), float2(0.012, 0.16), aa), TvOval(q, float2(0.0, 0.02), float2(0.08, 0.03), aa)));
            TvLay(c, cover, hB < 0.5 ? float3(0.08, 0.26, 0.14) : float3(0.62, 0.52, 0.34), TvInk(max(abs(q.x) - 0.05 - 0.55 * (0.48 - q.y), abs(q.y - 0.41) - 0.07), aa));
        }
        else if (hA < 0.65)
        {
            float3 copper = hB < 0.5 ? float3(0.52, 0.21, 0.08) : float3(0.30, 0.33, 0.35);
            TvLay(c, cover, copper * 0.7, max(TvInk(abs(length(q - float2(0.0, 0.20)) - 0.10) - 0.009, aa) * step(0.2, q.y), TvInk(TvLine(q, float2(0.08, 0.10), float2(0.18, 0.22)) - 0.014, aa)));
            TvLay(c, cover, copper * (1.35 - 5.0 * abs(q.x + 0.04)), TvInk(max(abs(q.x) - 0.115 + 0.25 * saturate(q.y - 0.10), max(-q.y, q.y - 0.19)), aa));
        }
        else
        {
            float3 wood = float3(0.24, 0.13, 0.06) * (0.8 + 0.6 * hB);
            TvLay(c, cover, wood, TvBlock(q, float2(0.0, 0.13), float2(min(slot * 0.42, 0.18), 0.13), aa));
            TvLay(c, cover, float3(0.10, 0.09, 0.08), max(TvInk(abs(q.y - 0.17) - 0.008, aa), TvInk(abs(abs(q.x) - 0.11) - 0.012, aa)) * TvBlock(q, float2(0.0, 0.13), float2(min(slot * 0.42, 0.18), 0.13), aa));
            TvLay(c, cover, float3(0.50, 0.36, 0.12), TvBlock(q, float2(0.0, 0.16), float2(0.018, 0.022), aa));
        }
    }
    return float4(c, cover);
}

// A bicycle for sale, across the window (q: from its middle, up from the floor it stands on)
float4 TvBike (float2 q, float h, float aa)
{
    float3 c = float3(0.02, 0.02, 0.02), paint = TvGayColour(h);
    float cover = 0.0;
    float2 s = float2(abs(q.x) - 0.52, q.y - 0.33);
    float r = length(s);
    TvLay(c, cover, float3(0.02, 0.02, 0.02), TvInk(abs(r - 0.32) - 0.016, aa));
    TvLay(c, cover, float3(0.42, 0.43, 0.44), TvInk((0.5 - abs(frac(atan2(s.x, s.y) / 6.2831853 * 14.0) - 0.5)) * r * 0.42 - 0.002, aa) * TvInk(r - 0.30, aa) * saturate(1.4 - aa * 60.0));
    float frame = min(min(TvLine(q, float2(-0.52, 0.33), float2(-0.08, 0.29)), TvLine(q, float2(-0.08, 0.29), float2(-0.20, 0.80))), min(TvLine(q, float2(-0.17, 0.70), float2(0.36, 0.76)), TvLine(q, float2(-0.08, 0.29), float2(0.38, 0.66))));
    frame = min(frame, min(TvLine(q, float2(-0.52, 0.33), float2(-0.18, 0.70)), TvLine(q, float2(0.52, 0.33), float2(0.35, 0.92))));
    TvLay(c, cover, paint, TvInk(frame - 0.017, aa));
    TvLay(c, cover, float3(0.06, 0.04, 0.03), max(TvOval(q, float2(-0.23, 0.83), float2(0.13, 0.035), aa), TvInk(min(TvLine(q, float2(0.35, 0.92), float2(0.44, 0.97)), TvLine(q, float2(0.44, 0.97), float2(0.30, 0.99))) - 0.014, aa)));
    return float4(c, cover);
}

// A shop's far wall. p: along it, up from the floor
float3 TvShopWall (float kind, float2 p, float3 paint, float seed, float aa)
{
    if (kind > 2.5 && kind < 3.5) return p.y < 2.5 ? TvBooks(p, 0.36, seed, aa) * 1.5 : paint;
    float3 c = paint;
    if (kind > 6.5 && kind < 7.5)
    {
        // a hairdresser's: round mirrors with lamps round them, a chair before each
        float2 s = float2((frac(p.x / 1.3) - 0.5) * 1.3, p.y);
        c = lerp(c, float3(0.70, 0.62, 0.42), TvDot(s, float2(0.0, 1.62), 0.42, aa));
        c = lerp(c, float3(0.42, 0.50, 0.54) * (0.8 + 0.5 * TvIn(frac((s.x + s.y) * 1.6), 0.2, 0.45, 0.1)), TvDot(s, float2(0.0, 1.62), 0.37, aa));
        c = lerp(c, float3(0.62, 0.60, 0.55), TvBlock(s, float2(0.0, 1.05), float2(0.5, 0.03), aa));
        c = lerp(c, float3(0.34, 0.05, 0.045), max(TvBlock(s, float2(0.0, 0.85), float2(0.24, 0.26), aa), TvBlock(s, float2(0.0, 0.52), float2(0.30, 0.08), aa)));
        c = lerp(c, float3(0.40, 0.41, 0.42), TvBlock(s, float2(0.0, 0.22), float2(0.04, 0.22), aa));
        return c;
    }
    if (kind > 5.5 && kind < 6.5)
    {
        // clothes on a rail
        float g = floor(p.x / 0.085), hg = TvHash(float3(g, seed, 4.0));
        c = lerp(c, TvGayColour(frac(hg * 5.0)) * (0.65 + 0.4 * frac(p.x / 0.085)), TvIn(p.y, 0.75 + 0.35 * hg, 1.60, aa));
        c = lerp(c, float3(0.42, 0.43, 0.44), TvIn(p.y, 1.66, 1.69, aa));
        return c;
    }
    // shelves with the shop's things on them, small and many
    float row = floor(p.y / 0.48), cell = 0.24;
    if (row > 0.5 && row < 4.5)
    {
        float k = floor(p.x / cell), hA = TvHash(float3(k, row, seed)), hB = TvHash(float3(row, k, seed + 3.0));
        float2 q = float2(p.x - (k + 0.5) * cell, p.y - row * 0.48 - 0.03);
        c *= 0.75;
        float4 ware;
        if (kind > 1.5 && kind < 2.5)
        {
            // a bar's bottles
            float up = saturate(q.y / (0.26 + 0.08 * hA));
            float2 b = float2((frac(p.x / 0.08) - 0.5) * 0.08, q.y);
            ware = float4(TvGayColour(TvHash(float3(floor(p.x / 0.08), row, seed + 6.0))) * 0.7, TvInk(max(abs(b.x) - (up < 0.65 ? 0.026 : 0.011), max(-q.y, q.y - 0.26 - 0.08 * hA)), aa));
        }
        else ware = TvWare(kind, q * 1.35, cell * 1.35, hA, hB, aa * 1.35);
        c = lerp(c, ware.rgb, ware.a);
        c = lerp(c, float3(0.30, 0.19, 0.10), TvIn(p.y - row * 0.48, 0.0, 0.03, aa));
    }
    // the counter
    c = lerp(c, float3(0.26, 0.155, 0.08) * (0.8 + 0.3 * TvIn(frac(p.x / 0.6), 0.04, 0.96, 0.03)), TvIn(p.y, 0.0, 0.95, aa));
    return lerp(c, float3(0.50, 0.46, 0.38), TvIn(p.y, 0.95, 1.0, aa));
}

#endif
