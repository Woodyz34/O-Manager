# The people of the game

Everything here starts from MakeHuman's own CC0 data (base mesh, shape targets, skins, hair, clothes, shoes),
taken from the npm package `ara3d-data` 1.4.0. It is not kept in this repository.

    npm pack ara3d-data@1.4.0                    # unpack it in a folder of its own
    export MH_ASSETS=<that folder>/package/assets
    pip install bpy moderngl meshoptimizer numpy scipy pillow

Do not use `shoes06`: it shows a real brand's logo.

## 3D people (runners and the people of the sprint towns)

    python3 build_people.py [out folder]         # about 20 s; writes Assets/Resources/People

- `People.bytes`: a man, a woman and a child in pieces (head, hands, clothes, hair, shoes ...), each at three levels of
  detail, with the shapes that make faces and bodies differ. Read by `TvPeopleData.cs`, put together by `TvHuman.cs`.
- `PeopleAtlas.png`, `PeopleRelief.png`: the pictures and the relief, drawn by `TvPeople.shader`. A picture's colour is a
  ratio to the person's own colour, so one picture serves every skin, hair and club colour.

## Portraits (Assets/Resources/Basbilder)

    python3 portraits.py <out folder> [first last [Herr|Dam]]    # about 1.5 min a picture; QUICK=1 for tests

    python3 finish.py <out folder> ../../Assets/Resources/Basbilder    # a little lighter, more contrast

`portraits.py` (skin, eyes, tops, light), `styles.py` (hair styles and beards), `hair.py` (how hair grows and falls),
`mh.py` (reads the MakeHuman data). Who the 60 people are is still decided in `../blender_basbilder.py`.
