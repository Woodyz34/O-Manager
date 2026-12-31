"""Makes the English pages of the website (website/en/) and sitemap.xml from the Swedish pages.

Every text on the site is written once, in the Swedish page, in both languages (data-l="sv" and data-l="en"). Search
engines need an address of its own for each language, so this script writes an English copy of every page with only the
English texts, its own title, description and addresses. Run it after every change in website/*.html:

    python Docs/website_english.py

Never edit the files in website/en/ by hand.
"""
import datetime, html, json, os, re

ROOT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "website")
SITE = "https://o-manager.se"
IMAGE_ALT = "The orienteering game O-Manager: dense forest with a stream in 3D"

# Swedish file: (Swedish path, English path, English file, English title, English description)
PAGES = {
    "index.html": ("/", "/en/", "index.html",
        "O-Manager – Free Orienteering Game and 3D Simulator",
        "Free orienteering game for Windows, Mac and Linux. Orienteer in 3D, train route choice on real orienteering maps, guess the spot and race your friends."),
    "vagvalsspelet.html": ("/vagvalsspelet", "/en/route-choice-game", "route-choice-game.html",
        "Orienteering Route Choice Game – Free Training | O-Manager",
        "Train your orienteering route choices: guess which route is fastest, in sprint and forest. Try three legs in your browser and see how the computer thinks."),
    "spellagen.html": ("/spellagen", "/en/game-modes", "game-modes.html",
        "Orienteering Game Modes: Imposter, Bears, Relay | O-Manager",
        "Imposter, secret tasks, bears, moved controls, route analysis and relay. How the game modes work in the free orienteering game O-Manager."),
    "gissa-platsen.html": ("/gissa-platsen", "/en/where-did-you-start", "where-did-you-start.html",
        "Where Did You Start? Orienteering Map Guessing Game | O-Manager",
        "Guess where you started on the orienteering map. Look around in 3D, drop your pin and play alone, in teams or in elimination. Free orienteering game."),
    "vinter.html": ("/vinter", "/en/winter-night", "winter-night.html",
        "Night-O and Winter Orienteering in 3D | O-Manager",
        "Run night orienteering with a headlamp, leave footprints in the snow, throw snowballs and dare the ice. Winter and night in the orienteering game O-Manager."),
}
LABELS = {
    "Meny": "Menu", "Bild / Picture": "Picture", "Byt språk / Change language": "Byt till svenska / Change to Swedish",
    "Föregående / Previous": "Previous", "Nästa / Next": "Next", "Stäng / Close": "Close",
    "Zooma in / Zoom in": "Zoom in", "Zooma ut / Zoom out": "Zoom out", "Scrolla ner": "Scroll down",
}


def without_swedish(s):
    """Takes away every <span data-l="sv">...</span>, also those with other spans inside."""
    out, at = [], 0
    while True:
        i = s.find('<span data-l="sv"', at)
        if i < 0:
            return "".join(out) + s[at:]
        out.append(s[at:i])
        depth = 0
        for m in re.compile(r"<span\b|</span>").finditer(s, i):
            depth += 1 if m[0] != "</span>" else -1
            if depth == 0:
                at = m.end()
                break
        else:
            raise SystemExit("A <span data-l=\"sv\"> is never closed: " + s[i:i + 80])


def one(pattern, new, s):
    s, n = re.subn(pattern, lambda m: new, s, flags=re.S)
    assert n >= 1, "Not found: " + pattern
    return s


def english(name):
    sv_path, en_path, _, title, text = PAGES[name]
    s = open(os.path.join(ROOT, name), encoding="utf-8").read()
    t, d, a = html.escape(title), html.escape(text), html.escape(IMAGE_ALT)
    s = one(r'<html lang="sv">', '<html lang="en">', s)
    s = one(r"<title>.*?</title>", f"<title>{t}</title>", s)
    s = one(r'<meta name="description" content="[^"]*">', f'<meta name="description" content="{d}">', s)
    s = one(r'<meta property="og:title" content="[^"]*">', f'<meta property="og:title" content="{t}">', s)
    s = one(r'<meta property="og:description" content="[^"]*">', f'<meta property="og:description" content="{d}">', s)
    s = one(r'<meta property="og:image:alt" content="[^"]*">', f'<meta property="og:image:alt" content="{a}">', s)
    s = one(r'<meta name="twitter:image:alt" content="[^"]*">', f'<meta name="twitter:image:alt" content="{a}">', s)
    s = one(r'<meta property="og:url" content="[^"]*">', f'<meta property="og:url" content="{SITE}{en_path}">', s)
    s = one(r'<link rel="canonical" href="[^"]*">', f'<link rel="canonical" href="{SITE}{en_path}">', s)
    s = one(r'<meta property="og:locale" content="sv_SE">\n<meta property="og:locale:alternate" content="en_GB">',
            '<meta property="og:locale" content="en_GB">\n<meta property="og:locale:alternate" content="sv_SE">', s)
    # Someone who opens an English address gets English, whatever language the browser has
    s = one(r"<script>\s*// Language:.*?</script>", '<script>document.documentElement.classList.add("js");</script>', s)

    def data(m):
        j = json.loads(m[1])
        if "description" in j: j["description"] = text
        j["url"] = SITE + en_path
        j["inLanguage"] = "en"
        return '<script type="application/ld+json">' + json.dumps(j, ensure_ascii=False) + "</script>"
    s = re.sub(r'<script type="application/ld\+json">(.*?)</script>', data, s, flags=re.S)

    s = without_swedish(s)
    s = re.sub(r'alt="[^"]*" data-alt-en="([^"]*)"', r'alt="\1"', s)
    s = re.sub(r'aria-label="([^"]*)"', lambda m: f'aria-label="{LABELS.get(m[1], m[1])}"', s)
    s = s.replace("<b>0 kr</b>", "<b>€0</b>")
    # The button to the other language, the other pages and the shared files
    s = one(r'id="lang" href="[^"]*" hreflang="en"', f'id="lang" href="{sv_path}" hreflang="sv"', s)
    paths = {p[0]: p[1] for p in PAGES.values()}
    s = re.sub(r'<a (?![^>]*id="lang")([^>]*?)href="(/[a-z]*)(#[a-z0-9]+)?"',
               lambda m: f'<a {m[1]}href="{paths[m[2]]}{m[3] or ""}"', s)
    s = re.sub(r'(["\s,])(assets/|styles\.css|config\.js|main\.js|vagval\.js)', r"\1/\2", s)
    left = re.findall(r'data-l="sv"|data-alt-en', s) + re.findall(r'>[^<]*[åäöÅÄÖ][^<]*<', s[s.index("<body"):])
    if left: print("  Swedish left in", name, left)
    return s.replace("<!doctype html>\n", f"<!doctype html>\n<!-- Made by Docs/website_english.py from {name}. Do not edit here. -->\n", 1)


def main():
    os.makedirs(os.path.join(ROOT, "en"), exist_ok=True)
    today = datetime.date.today().isoformat()
    urls = []
    for name, (sv, en, file, title, text) in PAGES.items():
        page = english(name)
        with open(os.path.join(ROOT, "en", file), "w", encoding="utf-8", newline="\n") as f: f.write(page)
        print(f"en/{file}: title {len(title)}, description {len(text)} characters")
        links = "".join(f'\n    <xhtml:link rel="alternate" hreflang="{l}" href="{SITE}{p}"/>' for l, p in (("sv", sv), ("en", en), ("x-default", en)))
        urls += [f"  <url>\n    <loc>{SITE}{p}</loc>\n    <lastmod>{today}</lastmod>{links}\n  </url>\n" for p in (sv, en)]
    with open(os.path.join(ROOT, "sitemap.xml"), "w", encoding="utf-8", newline="\n") as f:
        f.write('<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" '
                'xmlns:xhtml="http://www.w3.org/1999/xhtml">\n' + "".join(urls) + "</urlset>\n")


main()
