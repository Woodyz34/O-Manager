# The people of the game

Everything here starts from MakeHuman's own CC0 data (base mesh, shape targets, skins, hair, clothes, shoes),
taken from the npm package `ara3d-data` 1.4.0. It is not kept in this repository.

    npm pack ara3d-data@1.4.0                    # unpack it in a folder of its own
    export MH_ASSETS=<that folder>/package/assets
    pip install bpy moderngl meshoptimizer numpy scipy pillow

Do not use `shoes06`: it shows a real brand's logo.

## 3D people (runners and the people of the sprint towns)

    python3 build_people.py [out folder]         # about 20 s; writes Assets/Resources/People

- `People.bytes`: a man, a woman and a child in pieces (head, hands, clothes, hair, shoes ...), each at four levels of
  detail (the last one for a crowd far off: TvCrowd.cs), with the shapes that make faces and bodies differ. Read by `TvPeopleData.cs`, put together by `TvHuman.cs`.
- `PeopleAtlas.png`, `PeopleRelief.png`, `PeopleHair.png` (strands drawn along the hair, their relief, and where there is hair): the pictures and the relief, drawn by `TvPeople.shader`. A picture's colour is a
  ratio to the person's own colour, so one picture serves every skin, hair and club colour.
- Hair (`HAIR`, 2026-12-30): a new hairstyle is one line, one of MakeHuman's or a reshaped one that shares its picture (`HAIR_OF`);
  a ponytail or a braid is listed in `TAIL`, then it swings (TvRunnerGait.Hair). Who gets which: TvHuman.cs, WomensHair and MensHair.
- The hands (`hands.py`, 2026-12-29) are bent joint by joint as the player's own (`hands3d`), with the same skin and nails: a loose
  fist, and the shapes `open`, `loose`, `map`, `torch`, `lantern` and `match` (TV/TvHandGrip.cs). `hands3d/gmap.py` works out the
  fist and the map, `hands3d/holds.py` prints the numbers of TvHandGrip.cs. After a change of HandSkin.png: run this again.
- How the town's people move (clapping, waving, filming ...) is in `TvPeople.cs` (`Move`); near the runner they are bodies
  on bones posed every frame (`RunPeople.cs`, `Live`), further off eight still pictures a loop.

## Faces (both the 3D people and the portraits)

- The faces stay near the people MakeHuman was measured on. `faces.py` can give a head any measures, but turned that far
  the heads became eggs with staring eyes (Anders, 2026-12-23), so neither the portraits nor the 3D people use it now.
- The hairline of the portraits (`styles.py`, `hairline`) is a round arch that comes down past the end of the brow at the
  temples; a high, straight one makes any hair look like a wig.
- `iris.py`: paints the eyes: a calm iris, a clear black pupil, whites that are not white.

## Portraits (Assets/Resources/Basbilder)

    python3 portraits.py <out folder> [first last [Herr|Dam]]    # about 1.5 min a picture; QUICK=1 for tests

    python3 finish.py <out folder> ../../Assets/Resources/Basbilder    # a little lighter, more contrast

`portraits.py` (skin, eyes, tops, light), `styles.py` (hair styles and beards), `hair.py` (how hair grows and falls),
`mh.py` (reads the MakeHuman data). Who the 60 people are is still decided in `../blender_basbilder.py`.
