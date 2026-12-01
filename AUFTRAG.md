# 📥 LZ-AUFTRAG – ein Code-Block für alles (Regeln für Claude-Chats)

Der Nutzer kopiert **einen** Code-Block komplett und fügt ihn in der Link-Zentrale ein
(🛠 Werkzeuge → **📥 Auftrag von Claude** → „Aus Zwischenablage einfügen“ **oder** „📂 Aus Datei laden (.txt)“ → **▶ Ausführen**).
Große Aufträge (ab ca. 50 KB) gibt Claude als Datei `LZ-AUFTRAG-<Projekt>.txt` statt als Code-Block – sonst wird der Chat abgeschnitten.
Die App erkennt selbst, was in welche Maske gehört, zeigt vorher alle Schritte und führt sie dann mit dem gespeicherten Token aus.

**Für Claude:** Alles, was auf GitHub passieren soll (Dateien, Repos, Secrets, Builds, Versionen, Einstellungen, Veröffentlichen),
**nicht** Zeile für Zeile erklären, sondern als EINEN solchen Block ausgeben. Darüber höchstens 1–2 Sätze, was er bewirkt.

## Aufbau

````
```
LZ-AUFTRAG
{
  "version": 1,
  "titel": "MeinTV: Update 1.5 vorbereiten",
  "schritte": [
    { "aktion": "repo", "repo": "MeinTV-Updates", "oeffentlich": true, "beschreibung": "Updates für MeinTV" },
    { "aktion": "dateien", "repo": "MeinTV", "nachricht": "[MeinTV] Suche verbessert", "dateien": [
        { "pfad": "app/src/main/java/de/tino/meintv/Suche.kt", "inhalt": "…ganzer Dateiinhalt…" },
        { "pfad": "dateien/logo.png", "base64": "iVBORw0…" },
        { "pfad": "alt/Unnoetig.kt", "loeschen": true }
    ]},
    { "aktion": "secret", "repo": "MeinTV", "name": "UPDATE_TOKEN", "wert": "@token" },
    { "aktion": "secret", "repo": "MeinTV", "name": "KEYSTORE_B64", "wert": "@KEYSTORE_B64" },
    { "aktion": "build", "repo": "MeinTV" },
    { "aktion": "text", "titel": "Text für F-Droid", "text": "…zum Kopieren…", "url": "https://gitlab.com/fdroid/rfp/-/issues/new" }
  ]
}
```
````

## Aktionen

| aktion | Felder | Wirkung (Maske) |
|---|---|---|
| `repo` | `repo`, `oeffentlich` (Standard: privat), `beschreibung` | Repo anlegen (3) – gibt es es schon, wird übersprungen |
| `dateien` | `repo`, `nachricht`, `dateien[]` mit `pfad` + `inhalt` (Text) **oder** `base64` (Bilder/Binär) **oder** `loeschen: true`; optional `ausfuehrbar: true` | Alle Dateien in **einem** Commit (6) – ganze Dateien, keine Ausschnitte. `gradlew`/`*.sh` werden automatisch ausführbar |
| `ordner` | `repo`, `pfad` | Ordner anlegen (5) |
| `secret` | `repo`, `name`, `wert` | Secret (4). **Nie echte Schlüssel in den Auftrag!** `"@token"` = gespeicherter Token, `"@NAME"` = Wert aus dem Tresor der App (wird beim ersten Mal abgefragt und verschlüsselt gemerkt) |
| `einstellungen` | `repo`, optional `oeffentlich`, `beschreibung`, `themen` [ ], `webseite` | Repo-Einstellungen (9) – nur angegebene Felder ändern sich |
| `build` | `repo` | Build starten (7) |
| `neueste` | `repo`, `tag` | Version als neueste markieren (8) |
| `version_loeschen` | `repo`, `tag` | Version löschen (8) |
| `text` | `titel`, `text`, `url` | Ein Text zum Kopieren + Seite öffnen |
| `workflow` | `repo`, `datei` (z. B. `winget.yml`) | Genau diesen Workflow starten (z. B. winget-Anmeldung) |
| `laden` | `repo` (eigenes), `pfad` (z. B. `auftraege/tag2.txt`) | **Großer Auftrag als Datei:** Claude legt die Datei per `dateien` ins Repo, du kopierst nur diese eine Zeile. Die App lädt die Schritte nach und zeigt sie vorher an (nur eigene Repos, eine Ebene tief) |

### 📣 Veröffentlichen auf anderen Seiten
| aktion | Felder | Wirkung |
|---|---|---|
| `github_issue` | `repo` (auch fremd, `besitzer/repo`), `titel`, `text` | Eintrag (Issue) auf GitHub anlegen – mit dem GitHub-Token |
| `github_pr` | `repo` (fremde Liste, z. B. `pcqpcq/open-source-android-apps`), `pfad`, `zeile`, `nach` (Zeile, hinter der eingefügt wird), `titel`, `text` | **Awesome-Listen:** Fork → Zweig → Zeile einfügen → Pull-Request, alles automatisch |
| `codeberg_issue` | `repo` (z. B. `IzzyOnDroid/repodata`), `titel`, `text`, `token: "@CODEBERG_TOKEN"` | **IzzyOnDroid**-Anfrage |
| `gitlab_issue` | `repo` (z. B. `fdroid/rfp`), `titel`, `text`, `token: "@GITLAB_TOKEN"` | **F-Droid**-Anfrage (RFP) |
| `mastodon` | `instanz` (z. B. `mastodon.social`), `text`, `token: "@MASTODON_TOKEN"` | Beitrag posten |
| `devto` | `titel`, `text` (Markdown), `tags` [ ], `entwurf` (Standard **true**), `token: "@DEVTO_KEY"` | Artikel – als Entwurf, du veröffentlichst selbst |
| `formular` | `titel`, `url`, `text`, `felder` [ {`name`, `wert`} ] | Für Seiten **ohne** Schnittstelle (Reddit, Hacker News, Product Hunt, Uptodown, APKPure, Samsung, AlternativeTo, Foren, Chip/heise/Softpedia, X, LinkedIn): Knopf „↗ Seite öffnen“ + jedes Feld einzeln mit 📋 |

- Schlüssel für fremde Seiten **nur** als Tresor-Name (`"@CODEBERG_TOKEN"`) – die App fragt beim ersten Mal danach und merkt ihn verschlüsselt. Echte Schlüssel im Auftrag werden abgelehnt.
- Wo holt man die Schlüssel: Codeberg → Einstellungen → Anwendungen → Token (Recht `write:issue`) · GitLab → Preferences → Access Tokens (`api`) · Mastodon → Einstellungen → Entwicklung → Neue Anwendung (`write:statuses`) · dev.to → Settings → Extensions → API Key.
- Vor jedem öffentlichen Beitrag (Issue, Pull-Request, Mastodon, veröffentlichter dev.to-Artikel) fragt die App extra nach.
- Formular-Adressen gern mit vorausgefüllten Feldern, z. B. Reddit `https://www.reddit.com/r/androidapps/submit?title=…&text=…`, Hacker News `https://news.ycombinator.com/submitlink?u=…&t=…` (Werte URL-kodiert).
- Reihenfolge, Seitenliste und Regeln für Beiträge: siehe `VEROEFFENTLICHEN.md`.

## Regeln
- `repo` ohne Konto (`MeinTV`) → das in der App eingestellte Konto. Kein Konto/Name fest einbauen.
- Dateien immer **vollständig**, UTF-8, JSON richtig escapen (`\n`, `\"`, `\\`).
- Schritte laufen der Reihe nach; beim ersten Fehler stoppt die App und zeigt ihn an.
- Vor „öffentlich machen“, „Version löschen“ und „Datei löschen“ fragt die App extra nach.
- Repos löschen geht absichtlich **nicht** per Auftrag (nur Maske 10).
- Unbekannte Aktion / `version` größer als die App kennt → App meldet „erst Link-Zentrale aktualisieren“.
- Sehr große Aufträge (> ca. 5 MB) besser auf mehrere Blöcke aufteilen.

## 🆕 Neue App – immer gleich mitliefern (Regel für alle Chats)
Beim Erstellen einer App gibt Claude **sofort** einen LZ-AUFTRAG mit, der alles auf GitHub anlegt:
1. `repo` Quell-Repo `<App>` (privat oder öffentlich) + `repo` `<App>-Updates` (**öffentlich**)
2. `dateien` – kompletter Code inkl. `.github/workflows/build.yml` (baut, testet, veröffentlicht `v1.N` mit `<App>.apk`/`.exe` ins Update-Repo; Vorlage: Link-Zentrale / bankvergleich)
3. `secret` – `UPDATE_TOKEN: "@token"`, `FEEDBACK_TOKEN`, `KEYSTORE_B64: "@KEYSTORE_B64"`, `KEYSTORE_PASS: "@KEYSTORE_PASS"`
4. `dateien` ins Update-Repo: `README.md`, `link-zentrale.json` (Beschreibung, Tester-Text, Links)
5. `build`
In der App selbst immer eingebaut: **Update-Funktion** (prüft `<App>-Updates/releases/latest`), **Bewertung** und **Fehlerbericht** (als Issues `[⭐ Bewertung ★★★★☆] …` / `[🐞 Fehler] …` im Update-Repo).

## 🛠 Weitere Helfer in der App (Werkzeuge)
- **🆕 Neue App:** Name + Typ (Android/Windows) → die App erzeugt selbst den LZ-AUFTRAG aus `vorlagen/<typ>/` (Platzhalter `{{APP}}`, `{{PAKET}}`, `{{PAKETPFAD}}`, `{{KONTO}}`, `{{BESCHREIBUNG}}`; Paket `io.github.<konto>.<app>`). Claude schickt danach nur noch den eigentlichen App-Code (`dateien`). Die Vorlagen werden bei jedem Link-Zentrale-Build mitgebaut (Job `vorlagen`).
- **🩺 Projekt-Check:** prüft alle Projekte (Update-Repo öffentlich, Release mit Datei, Workflow, letzter Build, Secrets, link-zentrale.json). „📋 Reparatur bei Claude anfragen“ kopiert eine fertige Bitte – Claude antwortet mit einem LZ-AUFTRAG, der genau die fehlenden Teile ergänzt.
- **🔍 Build-Fehler:** zeigt die wichtigen Zeilen aus dem Protokoll; „📋 An Claude schicken“ → Claude repariert per LZ-AUFTRAG.
- **▶ Ab Schritt X weiter:** nach einem Fehler geht es dort weiter. Bei einer GitHub-Sperre wartet die App selbst (3 × 5 Min.).
- **📣 Veröffentlichen-Liste:** Veröffentlichen-Schritte landen automatisch dort (Feld `app` im Schritt, sonst der Teil des Auftrag-Titels vor „:“ – Titel also „<App>: …“). Mit Link zum Beitrag meldet die App neue Kommentare (Reddit, Hacker News, GitHub, Codeberg, GitLab).
