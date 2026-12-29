# The player's own 3D hand (run yourself)

One hand with a forearm (shape from MakeHuman's CC0 body), posed for everything the player holds, seen with their own eyes.
Made 2026-12-29 after Anders' photo of his thumb on the compass. In the game: `RunHand.cs`, `RunHand.shader`, `Resources/Hands`.

1. `base.py` takes the hand out of MakeHuman's CC0 body (base.npz)
2. `fitmap.py`, `grips.py match|box|lantern`, `gt3.py`, `gball.py` find the grips (map, match, box, torch, lantern, ball, flat .npz)
3. `bake.py NAME` makes the fine mesh with normals and how open every place is
4. `tex.py`, `skin.py`, `skin2.py` make HandSkin.png and HandRelief.png
5. `export.py` writes Hands3D.bytes, the strap and HandShadow.png
6. `scenes*.py` and `view.py scenes.json` draw it as the game does (the shader's own shading)

All grips are for the left hand, in Unity's axes and metres, 0 where the thing is held; the right hand is its mirror image.
Look at close-ups of every grip before sending it: Anders wants fingers that never go into each other or into what they hold.
