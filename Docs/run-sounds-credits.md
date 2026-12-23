# Sounds in "Run it yourself (3D)"

The footsteps, landings, clothing rustle and voices (groans, grunts) in `Assets/Resources/RunSounds` come from:

"Oculus Audio Pack 01" by Oculus VR, LLC (https://developers.meta.com/vr/downloads/package/oculus-audio-pack-1/),
licensed under CC BY 4.0. Files renamed; OGG previews transcoded from the original WAVs.
Taken from github.com/facebookincubator/Meta-open-sound (corpora/oculus-audio-pack).

The credit is shown in the game in the "3D settings" window (RunSounds.Credit).
The breathing and the beeps are made in code. Recorded breaths can be added as breath_man_1 .. breath_man_10 and
breath_woman_1 .. breath_woman_10 (one whole breath, in and out, per file).

Ice (2026-12-18): ice_crack_*, ice_groan_*, ice_break_1, ice_splash_*, ice_water_loop are made from the same pack
(GLASBrk glass breaks, WOODFric creaks, WOODImpt wood drop, WATRBubl bubbles, WATRLap lapping; pitched, filtered and
mixed) with cracks, "pew" ice chirps and splashes made in code. The boo_* voices are the user's own recording.

## Ambience, calls, mud and water (2026-12-22)

All are real recordings, shortened, filtered from rumble and levelled by `Docs/run_ambience.py`. "PD" = the recordist marked it
public domain. aporee = Radio Aporee sound map, `https://archive.org/details/aporee_<number>`.

| File | Recording | By | Licence |
| --- | --- | --- | --- |
| amb_birds | Spring birds in a Swedish forest, Rölö, aporee_58546_67176 | Øivind Weingaarde | PD |
| amb_forest | Conifer forest, trees in the wind, Ulflingen (Luxembourg), aporee_14433_16800 | Frank Schulte | PD |
| amb_town | Vikingsbergsparken, Helsingborg, aporee_63000_72467 | nielsen.jesp | PD |
| amb_town_night | Evening street, Karl X Gustavs gata, Helsingborg, aporee_62974_72441 | nielsen.jesp | PD |
| amb_stream | "stream2.wav", small stream in the woods, https://freesound.org/s/333987/ | gluckose | CC0 |
| bird_1, bird_2 | Wood warbler (grönsångare), Giruliai forest, Lithuania, aporee_49373_56277 | Kristijonas Lučinskas | PD |
| bird_3 - bird_5 | Blackcap (svarthätta), Vogelsang, Germany, aporee_68236_79004 | Peter Cusack | PD |
| owl_1 - owl_3 | Tawny owl (kattuggla), Colombier, France, aporee_43984_50047 | jeff42 | PD |
| squelch_1 - squelch_4 | "Wet mud Shoes", aporee_15132_17655 | Andreas Usenbenz | PD |
| woodpecker_1 | Great spotted woodpecker, https://freesound.org/s/66955/ | Benboncan | CC BY 4.0 |
| splash_1 - splash_4 | "Water slosh spashing", https://freesound.org/s/20432/, 20434, 20437 | AGFX | CC BY 4.0 |
| dog_1 | "Barking_Dog_2.wav", https://freesound.org/s/328730/ | ivolipa | CC0 |

amb_stream was taken from github.com/rafaelmardojai/blanket, and the woodpecker, splashes and dog from
github.com/AntumMT/mod-sounds, which carry the same recordings.
