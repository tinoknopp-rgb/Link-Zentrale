package de.tino.links

import org.json.JSONArray
import org.json.JSONObject

/**
 * Reine Logik für: Projekt-Check, Fortsetzen nach Fehler, Veröffentlichen-Liste, Build-Fehler, Neue App.
 * Ohne Android – getestet in PflegeTest.
 */
object Pflege {

    // ======================= 1) Projekt-Check =======================
    class Punkt(val name: String, val ok: Boolean, val hinweis: String = "", val pflicht: Boolean = true)

    /** Eigene Projekte = alle Repos ohne „-Updates“ am Ende */
    fun projekte(repoNamen: List<String>): List<String> =
        repoNamen.filter { !it.endsWith("-Updates", true) }.distinct().sortedBy { it.lowercase() }

    fun ampel(p: List<Punkt>) = when {
        p.any { it.pflicht && !it.ok } -> "❌"
        p.any { !it.ok } -> "⚠️"
        else -> "✅"
    }

    /** Text für Claude: „bitte reparieren“ mit allem, was fehlt */
    fun reparaturText(owner: String, projekt: String, p: List<Punkt>): String {
        val fehlt = p.filter { !it.ok }
        if (fehlt.isEmpty()) return "Projekt „$projekt“ ist vollständig – nichts zu reparieren."
        return "Bitte gib mir einen LZ-AUFTRAG, der das Projekt „$projekt“ (GitHub-Konto $owner) für die Link-Zentrale vollständig macht. " +
            "Der Projekt-Check meldet:\n" + fehlt.joinToString("\n") { "- ${it.name}" + if (it.hinweis.isNotBlank()) " (${it.hinweis})" else "" } +
            "\nSecrets bitte nur als @-Tresor-Namen (z. B. \"@KEYSTORE_B64\"). Update-, Bewertungs- und Fehlerbericht-Funktion müssen in der App sein."
    }

    // ======================= 3) Fortsetzen / GitHub-Sperre =======================
    fun istSperre(msg: String?) = msg != null && (msg.contains("GitHub-Sperre") || msg.contains("rate limit", true))

    /** Ab welchem Schritt (0-basiert) es weitergeht: aus der Log-Zeile „❌ 3/7 …“ */
    fun fehlerSchritt(log: List<String>): Int? =
        log.lastOrNull { it.startsWith("❌") }?.let { Regex("❌\\s*(\\d+)/").find(it)?.groupValues?.get(1)?.toIntOrNull()?.minus(1) }

    // ======================= 5) Veröffentlichen-Liste =======================
    class Eintrag(val app: String, val ziel: String, val status: String, val datum: String, val link: String, val kommentare: Int = -1) {
        val key get() = "$app|$ziel"
        fun json(): JSONObject = JSONObject().put("app", app).put("ziel", ziel).put("status", status).put("datum", datum)
            .put("link", link).put("kommentare", kommentare)
        fun mit(status: String = this.status, link: String = this.link, kommentare: Int = this.kommentare) =
            Eintrag(app, ziel, status, datum, link, kommentare)
        companion object {
            fun von(o: JSONObject) = Eintrag(o.optString("app"), o.optString("ziel"), o.optString("status"), o.optString("datum"),
                o.optString("link"), o.optInt("kommentare", -1))
        }
    }

    fun listeLesen(json: String): List<Eintrag> = try {
        val a = JSONArray(json); (0 until a.length()).map { Eintrag.von(a.getJSONObject(it)) }
    } catch (_: Exception) { emptyList() }

    fun listeSchreiben(l: List<Eintrag>): String = JSONArray().apply { l.forEach { put(it.json()) } }.toString()

    /** Neuer/aktualisierter Eintrag ersetzt den alten mit gleichem App+Ziel */
    fun merken(l: List<Eintrag>, e: Eintrag): List<Eintrag> = l.filter { it.key != e.key } + e

    /** Letzte Adresse aus einem Ergebnis-Text („✅ Pull-Request erstellt: https://…“) */
    fun linkAus(text: String): String = Regex("https?://\\S+").findAll(text).lastOrNull()?.value?.trimEnd('.', ')', ',') ?: ""

    /** Welcher Auftrags-Schritt kommt in die Liste – und wie heißt das Ziel */
    fun ziel(s: Auftrag.Schritt): String? = when (s.aktion) {
        "github_pr" -> "Liste ${s.repo}"
        "github_issue" -> "GitHub ${s.repo}"
        "codeberg_issue" -> if (s.repo.contains("IzzyOnDroid", true)) "IzzyOnDroid" else "Codeberg ${s.repo}"
        "gitlab_issue" -> if (s.repo.contains("fdroid", true)) "F-Droid" else "GitLab ${s.repo}"
        "mastodon" -> "Mastodon ${s.s("instanz")}"
        "devto" -> "dev.to"
        "workflow" -> if (s.s("datei").contains("winget", true)) "winget" else "Workflow ${s.s("datei")}"
        "formular" -> s.s("titel").ifBlank { "Formular" }
        else -> null
    }

    /** App-Name eines Schritts: Feld „app“, sonst vorderer Teil des Auftrag-Titels („Link-Zentrale: …“) */
    fun app(s: Auftrag.Schritt, planTitel: String) = s.s("app").ifBlank { planTitel.substringBefore(':').trim().ifBlank { "Allgemein" } }

    fun eintragFuer(s: Auftrag.Schritt, planTitel: String, ergebnis: String, datum: String): Eintrag? {
        val z = ziel(s) ?: return null
        val offen = s.aktion == "formular" || (s.aktion == "devto" && s.b("entwurf") != false)
        return Eintrag(app(s, planTitel), z, if (offen) "offen" else "ok", datum, linkAus(ergebnis).ifBlank { s.s("url") })
    }

    /** Woher die Kommentar-Zahl kommt: (Art, Abfrage-Adresse) – null = nicht prüfbar */
    fun kommentarQuelle(link: String): Pair<String, String>? {
        Regex("news\\.ycombinator\\.com/item\\?id=(\\d+)").find(link)?.let { return "hn" to "https://hacker-news.firebaseio.com/v0/item/${it.groupValues[1]}.json" }
        Regex("(https://(www\\.|old\\.)?reddit\\.com/r/[^/]+/comments/[^/?#]+)").find(link)?.let { return "reddit" to it.groupValues[1] + "/.json" }
        Regex("github\\.com/([^/]+/[^/]+)/(issues|pull)/(\\d+)").find(link)?.let { return "github" to "https://api.github.com/repos/${it.groupValues[1]}/issues/${it.groupValues[3]}" }
        Regex("codeberg\\.org/([^/]+/[^/]+)/(issues|pulls)/(\\d+)").find(link)?.let { return "codeberg" to "https://codeberg.org/api/v1/repos/${it.groupValues[1]}/issues/${it.groupValues[3]}" }
        Regex("gitlab\\.com/(.+?)/-/issues/(\\d+)").find(link)?.let {
            return "gitlab" to "https://gitlab.com/api/v4/projects/${java.net.URLEncoder.encode(it.groupValues[1], "UTF-8")}/issues/${it.groupValues[2]}"
        }
        return null
    }

    fun kommentarZahl(art: String, json: String): Int = try {
        when (art) {
            "hn" -> JSONObject(json).optInt("descendants", 0)
            "reddit" -> JSONArray(json).getJSONObject(0).getJSONObject("data").getJSONArray("children").getJSONObject(0).getJSONObject("data").optInt("num_comments", 0)
            "gitlab" -> JSONObject(json).optInt("user_notes_count", 0)
            else -> JSONObject(json).optInt("comments", 0)
        }
    } catch (_: Exception) { -1 }

    // ======================= 6) Build-Fehler =======================
    private val ZEIT = Regex("^\\d{4}-\\d\\d-\\d\\dT[\\d:.]+Z\\s?")
    private val FEHLER = Regex("##\\[error]|\\berror\\b|^e: |FAILED|Exception|What went wrong|BUILD FAILED|exit code [1-9]|error CS\\d+|Unresolved reference", RegexOption.IGNORE_CASE)

    /** Nur die wichtigen Zeilen aus einem langen Build-Protokoll */
    fun fehlerZeilen(log: String, max: Int = 40): List<String> {
        val ls = log.lines().map { it.replace(ZEIT, "").trimEnd() }
        val out = LinkedHashSet<String>()
        ls.forEachIndexed { i, l ->
            if (FEHLER.containsMatchIn(l) && !l.contains("warning", true)) {
                out += l.trim()
                if (l.contains("What went wrong", true)) ls.drop(i + 1).take(3).filter { it.isNotBlank() }.forEach { out += it.trim() }
            }
        }
        return out.filter { it.isNotBlank() }.toList().takeLast(max)
    }

    fun fehlerText(repo: String, lauf: String, zeilen: List<String>) =
        "Build-Fehler in $repo ($lauf):\n```\n" + zeilen.joinToString("\n").ifBlank { "(keine Fehlerzeilen gefunden – bitte Protokoll ansehen)" } +
            "\n```\nBitte reparieren und als LZ-AUFTRAG schicken."

    // ======================= 2) Neue App =======================
    /** Gültiger Paketname ohne festes Konto: io.github.<konto>.<app> */
    fun paket(owner: String, app: String): String {
        fun teil(s: String) = s.lowercase().replace(Regex("[^a-z0-9]"), "").let { if (it.isEmpty() || it[0].isDigit()) "a$it" else it }
        return "io.github.${teil(owner)}.${teil(app)}"
    }

    fun gueltigerName(app: String) = Regex("^[A-Za-z][A-Za-z0-9-]{1,40}$").matches(app) && !app.endsWith("-Updates", true)

    fun ersetze(t: String, v: Map<String, String>): String { var r = t; v.forEach { (k, w) -> r = r.replace("{{$k}}", w) }; return r }

    /**
     * Fertiger LZ-AUFTRAG für eine neue App aus den Vorlage-Dateien (Pfad → Inhalt, mit {{APP}}, {{PAKET}}, {{PAKETPFAD}}, {{KONTO}}).
     * typ = "android" oder "windows"
     */
    fun neueApp(owner: String, app: String, typ: String, oeffentlich: Boolean, beschreibung: String, vorlage: Map<String, String>): String {
        val pk = paket(owner, app)
        val v = mapOf("APP" to app, "PAKET" to pk, "PAKETPFAD" to pk.replace('.', '/'), "KONTO" to owner,
            "BESCHREIBUNG" to beschreibung.ifBlank { app }.replace("\\", "\\\\").replace("\"", "\\\"").replace(Regex("\\s+"), " "))   // sicher im Java-Text
        val dateien = JSONArray()
        vorlage.forEach { (pfad, inhalt) -> dateien.put(JSONObject().put("pfad", ersetze(pfad, v)).put("inhalt", ersetze(inhalt, v))) }
        val datei = if (typ == "windows") "$app.exe" else "$app.apk"
        val readme = "# $app\n\n${beschreibung.ifBlank { app }}\n\n## ⬇ Download\n" +
            "[$datei](https://github.com/$owner/$app-Updates/releases/latest/download/$datei) – immer die neueste Version.\n\n" +
            "Updates kommen automatisch über die App. Bewertungen und Fehlerberichte direkt aus der App (☰ Menü).\n"
        val lz = JSONObject().put("beschreibung", beschreibung.ifBlank { app }).put("tester_text", "Bitte alles ausprobieren und über ⭐ Bewerten / 🐞 Fehler melden Rückmeldung geben.")
            .put("links", JSONArray())
        val s = JSONArray()
            .put(JSONObject().put("aktion", "repo").put("repo", app).put("oeffentlich", oeffentlich).put("beschreibung", beschreibung))
            .put(JSONObject().put("aktion", "repo").put("repo", "$app-Updates").put("oeffentlich", true).put("beschreibung", "Updates für $app"))
            .put(JSONObject().put("aktion", "dateien").put("repo", "$app-Updates").put("nachricht", "[$app] Update-Repo eingerichtet").put("dateien", JSONArray()
                .put(JSONObject().put("pfad", "README.md").put("inhalt", readme))
                .put(JSONObject().put("pfad", "link-zentrale.json").put("inhalt", lz.toString(2)))))
            .put(JSONObject().put("aktion", "secret").put("repo", app).put("name", "UPDATE_TOKEN").put("wert", "@token"))
            .put(JSONObject().put("aktion", "secret").put("repo", app).put("name", "FEEDBACK_TOKEN").put("wert", "@FEEDBACK_TOKEN"))
        if (typ != "windows") {
            s.put(JSONObject().put("aktion", "secret").put("repo", app).put("name", "KEYSTORE_B64").put("wert", "@KEYSTORE_B64"))
            s.put(JSONObject().put("aktion", "secret").put("repo", app).put("name", "KEYSTORE_PASS").put("wert", "@KEYSTORE_PASS"))
        }
        // Code zuletzt: der Push startet den Build – dann sind die Secrets schon da
        s.put(JSONObject().put("aktion", "dateien").put("repo", app).put("nachricht", "[$app] Grundgerüst mit Update, Bewertung und Fehlerbericht").put("dateien", dateien))
        return "${Auftrag.MARKE}\n" + JSONObject().put("version", 1).put("titel", "$app: neue App anlegen").put("schritte", s).toString()
    }
}
