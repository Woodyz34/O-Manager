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

## Birds, owls, stream, water and bog (2026-12-23)

All are real recordings, shortened, filtered from rumble and hiss and levelled by `Docs/run_ambience.py`. "PD" = the recordist
marked it public domain. aporee = Radio Aporee sound map, `https://archive.org/details/aporee_<number>`.

| File | Recording | By | Licence |
| --- | --- | --- | --- |
| amb_stream | "stream2.wav", small stream in the woods, https://freesound.org/s/333987/ | gluckose | CC0 |
| bird_blackbird | Blackbird (koltrast), aporee_27735_31967 | Vlatko Blažek | CC BY 3.0 |
| bird_blackcap | Blackcap (svarthätta), Vogelsang, Germany, aporee_68236_79004 | Peter Cusack | PD |
| bird_chaffinch | Chaffinch (bofink), aporee_35990_41274 | Vincent Duseigne | CC BY 3.0 |
| bird_cuckoo_1, _2 | Cuckoo (gök), aporee_44137_50206 | rubicana | PD |
| bird_cuckoo_3 | Cuckoo (gök), aporee_13560_15816 | Peter Cusack | PD |
| bird_robin | Robin (rödhake), aporee_45005_51135 | Yponomeutaneko | PD |
| bird_songthrush | Song thrush (taltrast), aporee_54486_62318 | Tomáš Šenkyřík | PD |
| bird_willowwarbler | Willow warbler (lövsångare), aporee_27850_32096 | Peter Cusack | PD |
| bird_woodpecker | Great spotted woodpecker (hackspett), https://freesound.org/s/66955/ | Benboncan | CC BY 4.0 |
| bird_woodwarbler | Wood warbler (grönsångare), Giruliai forest, Lithuania, aporee_49373_56277 | Kristijonas Lučinskas | PD |
| bird_wren | Wren (gärdsmyg), aporee_27784_32017 | TonyW | PD |
| owl_male | Tawny owl (kattuggla), male, Colombier, France, aporee_43984_50047 | jeff42 | PD |
| owl_female | Tawny owl (kattuggla), female, aporee_52802_60322 | david.j.pitt | PD |
| splash | Wading in water, aporee_43750_49804 | Kay Westhues, Angel Soto | PD |
| squelch_1 - squelch_6 | Walk on a bog, Glasson Moss, aporee_17617_20495 | Justin Bennett | CC BY 3.0 |
| squelch_7 - squelch_9 | "Wet mud Shoes", aporee_15132_17655 | Andreas Usenbenz | PD |

amb_stream was taken from github.com/rafaelmardojai/blanket, and the woodpecker from github.com/AntumMT/mod-sounds, which
carry the same recordings.

## Drawing a route (2026-12-28)

Sounds/draw_start, draw_pen and draw_end are cut by `Docs/draw_sounds.py` from "Highlighter on Paper SFX 2" by OxidVideos,
sent by Anders 2026-12-31. The file name (oxidvideos-highlighter-on-paper-sfx-2-483868.mp3) is Pixabay's way of naming; its
page was not found, so the source is not confirmed. Pixabay Content License (https://pixabay.com/service/license-summary/):
free to use and adapt without naming the author, not to be passed on as a sound by itself.
Sounds/draw_done (the pling) is made in code by the same script.
