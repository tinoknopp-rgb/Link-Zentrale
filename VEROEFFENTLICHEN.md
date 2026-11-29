# 📣 Apps bekannt machen – per LZ-AUFTRAG (für alle Apps)

Claude schreibt für die jeweilige App **einen** `LZ-AUFTRAG` (Format: `AUFTRAG.md`), der Nutzer fügt ihn in der Link-Zentrale unter 📥 ein.
Vorlage mit allen Texten: `dateien/werbung.md`. Update-Repo = `<App>-Updates` (Releases mit APK/EXE).

## 1. Grundlage (zuerst) – alles per `dateien` / `einstellungen`
- Quell-Repo öffentlich (vorher prüfen: keine Passwörter/Schlüssel), Beschreibung, Themen, Webseite → `einstellungen`
- README (Englisch) mit Screenshots `docs/screenshot-N.jpg`, Download-Links, Obtainium-Link `https://apps.obtainium.imranr.dev/redirect?r=obtainium://add/https://github.com/<konto>/<App>-Updates`, MIT-`LICENSE`
- `DATENSCHUTZ.md` im Update-Repo
- Fastlane: `fastlane/metadata/android/<de-DE|en-US>/title.txt, short_description.txt, full_description.txt, images/phoneScreenshots/`
- `app/build.gradle.kts`: `dependenciesInfo { includeInApk = false; includeInBundle = false }`
- Hinweis „Gesendet mit <App>“ (abschaltbar)
- Windows-exe: `.github/workflows/winget.yml` (Vorlage: Link-Zentrale) → danach `workflow` mit `datei: winget.yml`

## 2. Verzeichnisse
| Wo | Aktion |
|---|---|
| Obtainium | nichts – nur Link in README |
| IzzyOnDroid | `codeberg_issue` → `IzzyOnDroid/repodata`, Titel `[AppRequest] <App>` |
| F-Droid | `gitlab_issue` → `fdroid/rfp` (später) |
| winget | `workflow` → `winget.yml` |
| Awesome-Listen | `github_pr` (z. B. `pcqpcq/open-source-android-apps`, `offa/android-foss`) |
| Uptodown / APKPure / Samsung Galaxy Store / AlternativeTo / Chip / heise / Softpedia | `formular` (Seite + Felder: Name, Kurz-/Langbeschreibung, Kategorie, Download-Link …) |

(Google Play: bewusst nicht.)

## 3. Vorstellen
| Wo | Aktion |
|---|---|
| Reddit r/androidapps (Flair „Dev“), r/SideProject, r/opensource, r/github, r/de_EDV, r/Android_DE | `formular` mit `https://www.reddit.com/r/<sub>/submit?title=…&text=…` – über mehrere Tage verteilen |
| Hacker News | `formular` `https://news.ycombinator.com/submitlink?u=<Quell-Repo>&t=Show%20HN%3A%20…` + Feld „Erster Kommentar“ (Di–Do 15–17 Uhr) |
| Product Hunt | `formular` `https://www.producthunt.com/posts/new` (Tagline ≤ 60 Zeichen, Di/Mi 9:01 Uhr US) |
| dev.to | `devto` (Entwurf) |
| Mastodon | `mastodon` |
| X / LinkedIn | `formular` `https://twitter.com/intent/tweet?text=…` / `https://www.linkedin.com/sharing/share-offsite/?url=…` |
| Foren (android-hilfe.de, ComputerBase, XDA) | `formular` |
| Video 30 s | `text` mit Szenen-Ablauf |

## 4. Reihenfolge
Grundlage → IzzyOnDroid, Uptodown, APKPure, winget → Reddit + Foren → Show HN → Product Hunt + Video → Awesome-Listen, dev.to, F-Droid, Samsung.
Lieber mehrere kleine Aufträge (pro Tag einer) als einen riesigen. In den ersten Stunden nach jedem Beitrag auf Kommentare antworten.
