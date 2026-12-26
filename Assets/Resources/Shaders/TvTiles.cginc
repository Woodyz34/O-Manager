#ifndef TV_TILES_INCLUDED
#define TV_TILES_INCLUDED

// Which of the forest atlas's tiles are what (TvAtlas), in one place for the shaders (TvAtlasLit, TvShade): 47-63 are plants (Docs/plant_tiles.py), 43-46 solid things
bool TvIsPlant (float t)     // lit softly through, cut out
{
    return (t >= 4.5 && t < 13.5) || (t >= 14.5 && t < 19.5) || (t >= 32.5 && t < 34.5) || (t >= 35.5 && t < 37.5) || (t >= 38.5 && t < 42.5) || (t >= 46.5 && t < 63.5) || (t > 23.5 && t < 24.5);
}
bool TvIsWindy (float t) { return TvIsPlant(t) && !(t >= 35.5 && t < 36.5) && !(t > 23.5 && t < 24.5) && !(t > 38.5 && t < 39.5); }        // (slash, moss and lichen lie still)
bool TvIsNeedles (float t) { return (t > 4.5 && t < 6.5) || (t > 17.5 && t < 18.5) || (t > 47.5 && t < 48.5); }
// Gone in winter: the leafy trees' leaves, the green undergrowth and the litter under the snow
bool TvIsGone (float t)
{
    return (t > 6.5 && t < 13.5) || (t > 15.5 && t < 17.5) || (t > 18.5 && t < 19.5) || (t > 32.5 && t < 33.5) || (t > 35.5 && t < 37.5)
        || (t > 38.5 && t < 40.5) || (t > 23.5 && t < 24.5) || (t > 48.5 && t < 63.5) || (t > 46.5 && t < 47.5);
}
// Never cut out: bark, stone, wood, walls (a path, 23, has frayed edges: drawn whole, the picture's cut-out edge showed as a hard rim with dots)
bool TvIsOpaque (float t) { return t < 4.5 || (t > 13.5 && t < 14.5) || (t > 19.5 && t < 22.5) || (t > 24.5 && t < 32.5) || (t > 34.5 && t < 35.5) || (t > 42.5 && t < 46.5) || (t > 61.5 && t < 62.5); }
// In winter the leafy trees' and bushes' cards carry bare twigs instead of leaves (2026-12-23: only the thickest
// limbs were left, like sticks): 41 for oak, aspen and rowan, 42 the birches' hanging ones (Docs/winter_twigs.py)
float TvInWinter (float t) { return (t > 7.5 && t < 8.5) || (t > 48.5 && t < 49.5) ? 41.0 : t > 6.5 && t < 7.5 ? 42.0 : t; }
// With relief: those, and the moss at a trunk's foot (32), churned soil (38)
bool TvIsSolid (float t) { return t > -0.5 && t < 61.5 && (TvIsOpaque(t) || (t > 22.5 && t < 23.5) || (t > 37.5 && t < 38.5)); }

#endif
