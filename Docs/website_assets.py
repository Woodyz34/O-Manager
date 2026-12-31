"""Builds the optimized pictures for website/.

Run from the repo root:  python Docs/website_assets.py <folder with source screenshots>
Every picture is written as AVIF + WebP in two widths (small for phones, large for desktops).
"""
import os, sys
from PIL import Image

SRC = sys.argv[1] if len(sys.argv) > 1 else "/mnt/project-files"
OUT = "website/assets/img"
os.makedirs(OUT, exist_ok=True)

# name: (source, crop box as fractions (l, t, r, b) or None). Crops are cut to the shape the page shows (16:9
# unless noted). New game screenshots from 2026-12-26 are in hemsida/spelbilder/ny: to swap a picture, put the new
# screenshot there under the same name and run with ONLY=<name>.
B = "hemsida/spelbilder/"
N = B + "ny/"
C3 = (0.035, 0.0, 0.965, 0.93)        # 3D views: cuts away the key help at the bottom, keeps 16:9
RC = (0.31, 0.0, 0.975, 1.0)          # route choice game: the map beside the question panel (about 6:5)
PICS = {
    # Menus and screens
    "menu":      (N + "huvudmeny.png", None),
    "lobby":     (N + "lobby.png", None),
    "builder":   (N + "banlaggare.png", None),
    "ranking":   (N + "varldsranking.png", None),
    "shop":      (N + "paketbutik.png", None),
    "runners":   (N + "mina-lopare.png", None),
    "card":      (N + "lopare-kort.png", None),
    "live":      (N + "live-delad.png", (0.0, 0.0, 1.0, 0.96)),
    # Not changed in the game since the last version of the page
    "aicourse":  (N + "ai-bana.png", None),
    "maps":      (N + "valj-bana.png", None),
    "route":     (B + "rita-vagval.png", None),
    "race":      (B + "folj-loparen.png", None),
    "finished":  (B + "tavling-slut.png", None),
    "reward":    (B + "belooning.png", None),
    "rcforest":  (B + "vagvalsspel-skog.png", None),
    "race2":     (B + "folj-loparen-2.png", None),
    "race3":     (B + "folj-loparen-3.png", None),
    "contestday":   (B + "tavlingar-idag.png", (0.0024, 0.0043, 0.9984, 0.9986)),
    "contestweek":  (B + "tavlingar-vecka.png", (0.0, 0.0017, 0.9962, 0.995)),
    "contestboard": (B + "tavlingar-topplista-2.png", (0.19, 0.205, 0.81, 0.795)),
    # The route choice game: the same leg before and after the answer
    "rcq1": (N + "vagval-fraga-1.png", RC),  "rca1": (N + "vagval-svar-1.png", RC),
    "rcq8": (N + "vagval-fraga-8.png", RC),  "rca8": (N + "vagval-svar-8.png", RC),
    "rcq10": (N + "vagval-fraga-10.png", RC), "rca10": (N + "vagval-svar-10.png", RC),
    "rcpanel": (N + "vagval-svar-8.png", None),
    # 3D: forest
    "maphand":   (N + "3d-karta-skog.png", C3),
    "maphills":  (N + "3d-karta-hojder.png", C3),
    "mapcliff":  (N + "3d-karta-berg.png", C3),
    "stream":    (N + "3d-skog-back.png", C3),
    "path":      (N + "3d-skog-stig.png", C3),
    "grass":     (N + "3d-skog-gras.png", C3),
    "spruce":    (N + "3d-skog-granar.png", C3),
    "cabins":    (N + "3d-skog-stugor.png", C3),
    "fireweed":  (N + "3d-skog-mjolkort.png", C3),
    "rockhill":  (N + "3d-skog-berg.png", C3),
    # 3D: town
    "square":    (N + "3d-stad-torg-flagga.png", C3),
    "crowd":     (N + "3d-stad-publik.png", C3),
    "hill":      (N + "3d-stad-backe.png", C3),
    "maptown":   (N + "3d-karta-stad.png", C3),
    "mapvillas": (N + "3d-karta-villor.png", C3),
    "pier":      (N + "3d-stad-brygga.png", C3),
    "shops":     (N + "3d-stad-butiker.png", C3),
    "pizzeria":  (N + "3d-stad-pizzeria.png", C3),
    "houses":    (N + "3d-stad-hus.png", C3),
    "school":    (N + "3d-stad-skola.png", C3),
    "garden":    (N + "3d-stad-tradgard.png", C3),
    # Big backgrounds (start page slides and the heads of the sub pages): the game clock at the top is cut away too
    "bg-stream":   (N + "3d-skog-back.png", (0.06, 0.09, 0.94, 0.93)),
    "bg-square":   (N + "3d-stad-torg-flagga.png", (0.06, 0.09, 0.94, 0.93)),
    "bg-path":     (N + "3d-skog-stig.png", (0.06, 0.09, 0.94, 0.93)),
    "bg-wsquare":  (N + "vinter-torg.png", (0.06, 0.09, 0.94, 0.93)),
    "bg-crowd":    (N + "3d-stad-publik.png", (0.06, 0.09, 0.94, 0.93)),
    "bg-fireweed": (N + "3d-skog-mjolkort.png", (0.06, 0.09, 0.94, 0.93)),
    # TV controls (relays)
    "tvrunner":   (N + "tv-kontroll-gul.png", (0.24, 0.0, 0.90, 0.93)),
    "tvred":      (N + "tv-kontroll-rod.png", (0.035, 0.0, 0.965, 0.93)),
    "tvblue":     (N + "tv-kontroll-bla.png", (0.035, 0.0, 0.965, 0.93)),
    "tvrock":     (N + "tv-kontroll-sten.png", None),
    "tvlive":     (N + "tv-sandning.png", None),
    "tvfinish":   (N + "tv-mal.png", (0.0, 0.28, 1.0, 0.80)),
    # Game modes and runner cards
    "runnerswomen": (N + "mina-lopare-dam.png", (0.0, 0.0, 1.0, 0.975)),
    "bear":      (N + "bjorn.png", None),
    "imposter":  (N + "imposter.png", None),
    # "Where did you start?", the 3D relay and running as your card (2.9.0). Drawn sketches until there are real
    # screenshots: put the screenshot in ny/ under the same name and run with ONLY=<name>.
    "gpview":    (N + "gissa-se.png", None),
    "gpguess":   (N + "gissa-karta.png", None),
    "gpresult":  (N + "gissa-resultat.png", None),
    "gpknock":   (N + "gissa-utslagning.png", None),
    "bg-guess":  (N + "gissa-se.png", (0.14, 0.14, 0.80, 0.80)),
    "relay3d":   (N + "3d-stafett-vanta.png", None),
    "runcard":   (N + "3d-kort.png", None),
    # Winter and night
    "wice":      (N + "vinter-is.png", C3),
    "wsnowball": (N + "vinter-snoboll.png", C3),
    "wnight":    (N + "vinter-natt-hygge.png", C3),
    "wcabin":    (N + "vinter-natt-stuga.png", C3),
    "walley":    (N + "vinter-grand.png", C3),
    "wstairs":   (N + "vinter-trappa.png", C3),
    "wsleigh":   (N + "vinter-slade.png", C3),
    "wsquare":   (N + "vinter-torg.png", C3),
    "wstreet":   (N + "vinter-gata.png", C3),
}
# ONLY=name1,name2 rebuilds just those pictures and skips the rest of the script
ONLY = [n for n in os.environ.get("ONLY", "").split(",") if n]
WIDTHS = [(800, "s"), (1600, "l")]

for name, (src, crop) in PICS.items():
    if ONLY and name not in ONLY:
        continue
    im = Image.open(os.path.join(SRC, src)).convert("RGB")
    if crop:
        w, h = im.size
        im = im.crop((int(crop[0]*w), int(crop[1]*h), int(crop[2]*w), int(crop[3]*h)))
    for width, tag in WIDTHS:
        t = im if im.width <= width else im.resize((width, round(im.height*width/im.width)), Image.LANCZOS)
        t.save(f"{OUT}/{name}-{tag}.webp", quality=80, method=6)
        t.save(f"{OUT}/{name}-{tag}.avif", quality=58)
    # Full size for the zoom viewer (opened only when someone clicks a picture)
    im.save(f"{OUT}/{name}-x.webp", quality=82, method=6)
    print(name, im.size)

if ONLY:
    sys.exit(0)

# The portraits the game shows for the three runners in the card stack (Emblems.cs picks them by runner id)
for name in ["Herr_08", "Herr_06", "Herr_16"]:
    p = Image.open(f"Assets/Resources/Basbilder/{name}.png")
    p = p.resize((360, 540), Image.LANCZOS)
    p.save(f"{OUT}/card-{name.lower()}.webp", quality=82, method=6)

ico = Image.open("Assets/Art/Icon/OManagerIcon.png").convert("RGBA")
for s in (32, 180, 192, 512):
    ico.resize((s, s), Image.LANCZOS).save(f"website/assets/icon-{s}.png", optimize=True)
ico.resize((128, 128), Image.LANCZOS).save(f"{OUT}/logo.webp", quality=90)

# Social share picture 1200x630
share = Image.open(os.path.join(SRC, N + "3d-skog-back.png")).convert("RGB")
w, h = share.size
share = share.crop((int(w*0.06), int(h*0.09), int(w*0.94), int(h*0.93)))   # no game clock at the top
w, h = share.size
cw = min(w, int(h*1200/630)); ch = int(cw*630/1200)
share.crop(((w-cw)//2, (h-ch)//2, (w+cw)//2, (h+ch)//2)).resize((1200, 630), Image.LANCZOS).save("website/assets/share.jpg", quality=82)
