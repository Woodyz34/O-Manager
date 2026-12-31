// The forest's paths (2026-12-31, Anders with photos of real ones: all paths looked alike, and flat). A path is a strip on the
// ground (TvWorldBuilder.PathStrips) that wears tile 43, trodden earth with stones in it laid out by the place in the
// world, and everything else is worked out here from the place, so no two metres of any path are the same: its frayed edges,
// needles and leaves along them, damp dark hollows, stones, and grass and moss where nobody steps.
// Needs _FloorTex (the forest floor: needles, and moss in alpha) and TvNoise.cginc.
#ifndef TV_PATH_INCLUDED
#define TV_PATH_INCLUDED

// The kinds, in the tile's fraction (TvWorldBuilder.PathLook): 0 small path, 1 large path, 2 cart track, 3 faint path, 4 ride
// or drag path
bool TvIsPath (float t) { return t > 42.5 && t < 43.5; }
#define TV_PATH_UV 0.83

// c: the ground's colour here, from the tile's picture (its alpha: how high a stone stands). across: -1..1 over the strip.
// Returns false where the path has ended and the forest floor shows. stony: how much of a stone's relief to show
bool TvPath (float kind, float across, float3 wp, float3 dpx, float3 dpy, float fw, half4 tex, out float3 c, out float stony)
{
    float half_ = kind < 0.5 ? 0.72 : kind < 1.5 ? 1.2 : kind < 2.5 ? 1.7 : kind < 3.5 ? 0.52 : 1.3;      // (as PathLook)
    float x = across * half_, off = abs(x);
    float big = TvNoise(wp * 0.37 + 5.0), mid = TvNoise(wp * 1.3 + 11.0), low = TvNoise(wp * 4.3 + 2.0);
    half4 bed = tex2Dgrad(_FloorTex, wp.xz * 0.4, dpx.xz * 0.4, dpy.xz * 0.4) * 2.2;
    half needles = dot(bed.rgb, half3(0.3, 0.5, 0.2));
    c = float3(0.0, 0.0, 0.0); stony = 0.0;
    // In from the edge (m), frayed: bays and tongues of half a metre, crumbs and needles
    float in_ = half_ - off - (mid * 0.62 + low * 0.38) * (kind > 2.5 && kind < 3.5 ? 0.20 : min(0.62, half_ * 0.50)) - (TvNoiseAA(wp * 17.0, fw * 17.0) - 0.5) * 0.10 + (needles - 0.9) * 0.05;
    // A faint path is gone here and there, a drag path has moss growing over it
    if (kind > 2.5) in_ -= kind < 3.5 ? 0.26 * smoothstep(0.58, 0.78, big) : 0.0;
    if (in_ < 0.0) return false;

    // The two wheel ruts of a cart track and of a drag path, winding a little, and what grows between them
    float ruts = 0.0, ridge = 0.0;
    if (kind > 3.5 || (kind > 1.5 && kind < 2.5))
    {
        float at = off - (kind > 3.5 ? 0.62 : 0.78) + (big - 0.5) * 0.18;
        ruts = 1.0 - smoothstep(0.10, 0.36, abs(at));
        ridge = smoothstep(0.42, 0.16, off + (low - 0.5) * 0.34 + (mid - 0.5) * 0.3);
        // beside a drag path's ruts the forest floor comes in over it, tongue by tongue
        if (kind > 3.5) { in_ -= smoothstep(0.20, 0.50, at + (low - 0.5) * 0.4) * 0.5 * mid; if (in_ < 0.0) return false; ridge *= smoothstep(0.30, 0.52, mid * 0.6 + big * 0.4); }
        else ridge *= smoothstep(0.36, 0.55, big * 0.6 + mid * 0.4);
    }

    // The earth: dark mould on small paths, sandy brown on large ones, pale grit on a cart track
    float3 earth = kind < 0.5 ? float3(0.104, 0.069, 0.045) : kind < 1.5 ? float3(0.138, 0.095, 0.061) : kind < 2.5 ? float3(0.132, 0.103, 0.074) : kind < 3.5 ? float3(0.092, 0.063, 0.040) : float3(0.078, 0.052, 0.033);
    earth *= 0.72 + 0.56 * big;
    // damp and dark in the hollows, dry and pale on the bumps
    float damp = smoothstep(0.52, 0.74, mid * 0.55 + (1.0 - big) * 0.45 + ruts * 0.10);
    earth *= 1.0 - 0.45 * damp;
    earth *= 0.80 + 0.40 * low;

    // Stones: many on a cart track, few on a small path, more where the path is worn to the bone
    float show = (kind < 0.5 ? 0.12 : kind < 1.5 ? 0.42 : kind < 2.5 ? 0.80 : kind < 3.5 ? 0.0 : 0.22) + (low * 0.4 + mid * 0.6 - 0.5) * 1.1;
    show = saturate(show);
    float stone = smoothstep(1.0 - show, 1.08 - show, tex.a) * step(0.03, tex.a) * lerp(0.35, 1.0, saturate(1.7 - fw * 60.0));     // (far off the small ones ran together to white specks)
    float grit = smoothstep(0.02, 0.10, tex.a);
    float3 soil = earth * lerp(tex.rgb * 3.4, float3(1.0, 1.0, 1.0), grit * (1.0 - stone));
    c = lerp(soil, tex.rgb * (0.42 + 0.3 * mid), stone);
    stony = stone;

    // Needles, old leaves and bits of bark: thick along the edges, in drifts further in
    float drift = smoothstep(0.42, 0.70, low * 0.35 + mid * 0.35 + needles * 0.16 + (kind > 1.5 && kind < 2.5 ? -0.10 : 0.06));
    float lie = saturate(max(smoothstep(0.30, 0.02, in_) * 0.9, drift * 0.8) * (1.0 - 0.8 * stone) * (1.0 - 0.5 * ruts));
    float3 fallen = lerp(float3(0.150, 0.088, 0.046), float3(0.215, 0.135, 0.072), mid) * bed.rgb;
    c = lerp(c, fallen, lie);
    // the bed's own twigs and needles a little everywhere
    c *= lerp(1.0, 0.55 + 0.5 * needles, 0.55 * (1.0 - stone));

    // Moss and short grass where nobody steps
    if (ridge > 0.01)
    {
        half shoots = tex2Dgrad(_FloorTex, wp.xz * 0.83 + 0.37, dpx.xz * 0.83, dpy.xz * 0.83).a * 2.2;
        float3 green = lerp(float3(0.034, 0.046, 0.012), float3(0.072, 0.080, 0.024), low) * (0.15 + 0.95 * shoots) * (0.6 + 0.7 * mid);
        c = lerp(c, green, smoothstep(0.35, 0.65, ridge + (shoots - 0.9) * 0.35 + (TvNoiseAA(wp * 13.0, fw * 13.0) - 0.5) * 0.5));
        stony *= 1.0 - ridge;
    }
    // it slopes down from the forest floor all along its edge: a soft shade
    c *= 0.72 + 0.28 * smoothstep(0.0, 0.14, in_);
    return true;
}

// How uneven the trodden ground is (as TvLumps for stones): knobs of 25 cm, clods and crumbs
float TvPathLumps (float3 p, float fw)
{
    return TvNoise(p * 3.1 + 3.0) * 0.55 + TvNoiseAA(p * 9.0, fw * 9.0) * 0.28 + TvNoiseAA(p * 33.0, fw * 33.0) * 0.17;
}

#endif
