# O-Manager hemsida

En vanlig statisk hemsida. Inget att bygga, inga paket. Startsidan är `index.html`, flikarna är `vagvalsspelet.html`
(med `vagval.js`), `spellagen.html` och `vinter.html`. Sidhuvud och sidfot finns i alla fyra, så ändra på alla ställen.
Sidan finns på svenska och engelska (knappen SV/EN uppe till höger). Alla texter skrivs på båda språken i de svenska
filerna. De engelska sidorna i `en/` görs av ett skript, så att Google hittar dem på egna adresser (`/en/`). **Kör
`python Docs/website_english.py` efter varje ändring i en `.html`-fil** och ändra aldrig i `en/` för hand. Skriptet har
också de engelska titlarna och beskrivningarna, och gör om `sitemap.xml`.

## Lägga till en nyhet
Öppna `news.json` och lägg en ny rad **överst**:

```json
{
  "date": "2026-12-01",
  "tag": "new",
  "title": { "sv": "Rubrik på svenska", "en": "Headline in English" },
  "text":  { "sv": "En eller två meningar.", "en": "One or two sentences." }
},
```

`tag` kan vara `new` (Nytt), `update` (Uppdatering) eller `fix`. Den översta nyheten visas stort.
När ändringen är på `main` uppdateras hemsidan av sig själv efter någon minut.

## Släppa en ny version av spelet
Spelet laddas ner som `O-Manager-Setup.exe` från GitHub Releases i det **publika** repot som står i `config.js`
(`Woodyz34/O-Manager-Download`). Själva spelkoden ligger kvar privat. Hela gången steg för steg finns i
[`installer/README.md`](../installer/README.md): kortversionen är **Tools > O-Manager > Build release** i Unity,
dra in `O-Manager-Setup.exe` på GitHub-sidan som öppnas och tryck **Publish release**.

Ladda ner-knappen pekar alltid på den senaste versionen och visar versionsnummer, storlek och datum.
Spelen som redan är installerade uppdaterar sig själva nästa gång de startas.

## Publicera hemsidan (Cloudflare Pages, gratis)
1. Skapa ett gratis konto på https://dash.cloudflare.com/sign-up.
2. Workers & Pages > Create > Pages > **Connect to Git** > välj GitHub och repot `Woodyz34/O-Manager`.
3. Production branch: `main`. Framework preset: **None**. Build command: lämna tomt.
   Build output directory: `website`.
4. Under Build watch paths, ta med bara `website/*` så att sidan bara byggs om när hemsidan ändras.
5. Save and Deploy. Sidan hamnar på `https://<namn>.pages.dev`.

## Koppla o-manager.se (köpt hos Loopia)
Domänen stannar hos Loopia (där betalar du den varje år), men Cloudflare får sköta DNS:en.
Du behöver inget webbhotell hos Loopia.

1. Cloudflare: **Add a domain** > skriv `o-manager.se` > välj **Free**. Cloudflare visar två namnservrar,
   t.ex. `anna.ns.cloudflare.com` och `bob.ns.cloudflare.com`.
2. Loopia Kundzon: klicka på `o-manager.se` > **Namnservrar / DNS-servrar** > byt Loopias namnservrar mot
   Cloudflares två. Det kan ta från några minuter upp till ett dygn innan det slår igenom.
3. Cloudflare: Workers & Pages > ditt Pages-projekt > **Custom domains** > lägg till `o-manager.se`
   och sedan `www.o-manager.se`. Cloudflare skapar DNS-posterna och HTTPS-certifikatet själv.
4. (Valfritt) Gör samma steg 1–2 för `omanager.se` och lägg en Redirect Rule som skickar allt till
   `https://o-manager.se`, så hamnar folk rätt även om de skriver utan bindestreck.

Adressen `https://<namn>.pages.dev` fortsätter fungera. Domänen går att byta eller lägga till när som helst
utan att något i hemsidan ändras.

## Byta en bild
Skärmdumparna ligger i projektets filer under `hemsida/spelbilder/` (de nya i `ny/`). Lägg den nya bilden där med
samma namn och kör `ONLY=namn python Docs/website_assets.py <mappen>`, där `namn` är namnet i listan `PICS` i skriptet
(flera namn skiljs med komma). Det gör om bilden till små AVIF/WebP-filer. `Docs/website_contours.py` gör höjdkurvorna
i bakgrunden.

Webbläsare sparar bilderna i 7 dagar. Byter du en bild men behåller filnamnet, öka siffran i `?v=4`
efter bildadresserna i alla fyra sidorna (sök och ersätt `?v=4` med `?v=5`, och kör sedan `website_english.py`), annars ser besökare den gamla bilden.
