package de.tino.links

import org.json.JSONObject

/**
 * Auftrag von Claude: EIN Code-Block, den die App selbst auf die richtigen Masken verteilt.
 * Format siehe AUFTRAG.md im Repo. Reine Logik ohne Android – getestet in AuftragTest.
 */
object Auftrag {
    const val MARKE = "LZ-AUFTRAG"
    const val VERSION = 1
    val AKTIONEN = listOf("repo", "dateien", "ordner", "secret", "einstellungen", "build", "neueste", "version_loeschen", "text",
        // Veröffentlichen auf anderen Seiten
        "laden", "workflow", "github_issue", "github_pr", "codeberg_issue", "gitlab_issue", "mastodon", "devto", "formular")
    /** Schritte ohne eigenes Repo-Ziel des Kontos */
    private val OHNE_REPO = listOf("text", "formular", "mastodon", "devto", "codeberg_issue", "gitlab_issue")
    /** Schritte, die etwas öffentlich auf fremden Seiten posten → vorher nachfragen */
    val OEFFENTLICH = listOf("github_issue", "github_pr", "codeberg_issue", "gitlab_issue", "mastodon", "devto")

    data class Datei(val pfad: String, val inhalt: String?, val base64: String?, val loeschen: Boolean, val mode: String)

    class Schritt(val aktion: String, val repo: String, val o: JSONObject) {
        fun s(k: String): String = if (o.has(k) && !o.isNull(k)) o.optString(k) else ""
        fun b(k: String): Boolean? = if (o.has(k) && !o.isNull(k)) o.optBoolean(k) else null
        val dateien: List<Datei>
            get() {
                val a = o.optJSONArray("dateien") ?: return emptyList()
                return (0 until a.length()).map {
                    val d = a.getJSONObject(it)
                    val p = d.optString("pfad").trim().trim('/')
                    Datei(p, if (d.has("inhalt")) d.optString("inhalt") else null, if (d.has("base64")) d.optString("base64") else null,
                        d.optBoolean("loeschen"), mode(p, d.optBoolean("ausfuehrbar")))
                }
            }
    }

    class Plan(val titel: String, val schritte: List<Schritt>)

    /** Nimmt den ganzen kopierten Text (auch mit ``` oder Chat-Text drumherum) */
    fun parse(text: String, owner: String): Plan {
        val s = text.indexOf('{'); val e = text.lastIndexOf('}')
        if (s < 0 || e <= s) throw Exception("Kein Auftrag gefunden – bitte den ganzen Code-Block von Claude kopieren")
        val o = try { JSONObject(text.substring(s, e + 1)) } catch (x: Exception) {
            throw Exception("Auftrag unvollständig kopiert – bitte den Code-Block nochmal ganz kopieren")
        }
        if (o.optInt("version", 1) > VERSION) throw Exception("Auftrag ist neuer als diese App – erst Link-Zentrale aktualisieren")
        val arr = o.optJSONArray("schritte") ?: throw Exception("Auftrag ohne „schritte“")
        val list = (0 until arr.length()).map { i ->
            val st = arr.optJSONObject(i) ?: throw Exception("Schritt ${i + 1} ist kein Objekt")
            val a = st.optString("aktion").trim().lowercase()
            if (a !in AKTIONEN) throw Exception("Schritt ${i + 1}: unbekannte Aktion „$a“ – erst Link-Zentrale aktualisieren")
            val r = st.optString("repo").trim()
            if (a !in OHNE_REPO && r.isBlank()) throw Exception("Schritt ${i + 1} ($a): „repo“ fehlt")
            if (r.isNotBlank() && owner.isBlank() && '/' !in r) throw Exception("Erst Konto eintragen (👤 Konto)")
            // Codeberg/GitLab-Ziele bleiben wie angegeben (fremde Seite), GitHub-Repos bekommen das Konto
            val step = Schritt(a, if (r.isBlank() || a == "codeberg_issue" || a == "gitlab_issue") r else fullRepo(owner, r), st)
            when (a) {
                "dateien" -> if (step.dateien.isEmpty() || step.dateien.any { it.pfad.isBlank() }) throw Exception("Schritt ${i + 1}: Dateien ohne Pfad")
                "secret" -> if (step.s("name").isBlank() || step.s("wert").isBlank()) throw Exception("Schritt ${i + 1}: Secret ohne Name/Wert")
                "ordner" -> if (step.s("pfad").isBlank()) throw Exception("Schritt ${i + 1}: Ordner ohne Pfad")
                "neueste", "version_loeschen" -> if (step.s("tag").isBlank()) throw Exception("Schritt ${i + 1}: „tag“ fehlt")
                "workflow" -> if (step.s("datei").isBlank()) throw Exception("Schritt ${i + 1}: „datei“ (Workflow) fehlt")
                "laden" -> if (step.s("pfad").isBlank() || !step.repo.startsWith("$owner/", true))
                    throw Exception("Schritt ${i + 1}: Auftrag-Datei nur aus deinen eigenen Repos (repo + pfad)")
                "github_issue", "codeberg_issue", "gitlab_issue", "devto" ->
                    if (step.s("titel").isBlank()) throw Exception("Schritt ${i + 1}: „titel“ fehlt")
                "github_pr" -> if (step.s("pfad").isBlank() || step.s("zeile").isBlank() || step.s("titel").isBlank())
                    throw Exception("Schritt ${i + 1}: Pull-Request braucht „pfad“, „zeile“ und „titel“")
                "mastodon" -> if (step.s("instanz").isBlank() || step.s("text").isBlank()) throw Exception("Schritt ${i + 1}: Mastodon braucht „instanz“ und „text“")
            }
            if (a in listOf("codeberg_issue", "gitlab_issue", "mastodon", "devto") && ref(step.s("token")) == null)
                throw Exception("Schritt ${i + 1}: „token“ muss ein Tresor-Name sein, z. B. \"@CODEBERG_TOKEN\" – nie der echte Schlüssel")
            step
        }
        if (list.isEmpty()) throw Exception("Auftrag hat keine Schritte")
        return Plan(o.optString("titel").ifBlank { "Auftrag" }, list)
    }

    /** „MeinTV“ → „konto/MeinTV“, „x/y“ bleibt */
    fun fullRepo(owner: String, r: String): String {
        val t = r.removePrefix("https://github.com/").trim().trim('/')
        return if ('/' in t) t else "$owner/$t"
    }

    fun short(full: String) = full.substringAfter('/')

    /** gradlew / *.sh brauchen das Ausführ-Recht */
    fun mode(path: String, exec: Boolean) = if (exec || path.substringAfterLast('/') == "gradlew" || path.endsWith(".sh")) "100755" else "100644"

    /** „@token“ = gespeicherter Token, „@NAME“ = Wert aus dem Tresor der App, sonst der Wert selbst */
    fun ref(wert: String): String? = if (wert.startsWith("@")) wert.drop(1) else null

    /** Tresor-Werte, die der Auftrag braucht (ohne @token) */
    fun needs(p: Plan): List<String> = p.schritte.flatMap { listOf(it.s("wert"), it.s("token")) }.mapNotNull { ref(it) }
        .filter { it.isNotBlank() && !it.equals("token", true) }.distinct()

    /** Zeile in eine Liste einfügen: nach der ersten Zeile, die „nach“ enthält – sonst ans Ende */
    fun insertLine(text: String, line: String, nach: String): String {
        if (text.lines().any { it.trim() == line.trim() }) throw Exception("Eintrag steht schon in der Datei")
        val ls = text.split("\n").toMutableList()
        val i = if (nach.isBlank()) -1 else ls.indexOfFirst { it.contains(nach) }
        if (i >= 0) ls.add(i + 1, line)
        else { while (ls.isNotEmpty() && ls.last().isBlank()) ls.removeAt(ls.size - 1); ls.add(line); ls.add("") }
        return ls.joinToString("\n")
    }

    /** Felder eines Formular-Schritts: [{name, wert}] */
    fun felder(s: Schritt): List<Pair<String, String>> {
        val a = s.o.optJSONArray("felder") ?: return emptyList()
        return (0 until a.length()).mapNotNull { a.optJSONObject(it) }.map { it.optString("name") to it.optString("wert") }
    }

    fun describe(s: Schritt): String {
        val r = short(s.repo)
        return when (s.aktion) {
            "repo" -> "➕ Repo $r anlegen (" + (if (s.b("oeffentlich") == true) "🌍 öffentlich" else "🔒 privat") + ")"
            "dateien" -> {
                val d = s.dateien
                val names = d.take(3).joinToString(", ") { (if (it.loeschen) "🗑 " else "") + it.pfad } + if (d.size > 3) " … (+${d.size - 3})" else ""
                "📄 ${d.size} Datei(en) → $r: $names"
            }
            "ordner" -> "📂 Ordner ${s.s("pfad")} in $r"
            "secret" -> "🔐 Secret ${s.s("name")} → $r" + (ref(s.s("wert"))?.let { if (it.equals("token", true)) " (gespeicherter Token)" else " (aus Tresor: $it)" } ?: "")
            "einstellungen" -> "⚙ $r: " + listOfNotNull(
                s.b("oeffentlich")?.let { if (it) "🌍 öffentlich" else "🔒 privat" },
                if (s.o.has("beschreibung")) "Beschreibung" else null,
                s.o.optJSONArray("themen")?.let { "${it.length()} Themen" },
                if (s.o.has("webseite")) "Webseite" else null
            ).joinToString(", ")
            "build" -> "🚀 Build in $r starten"
            "neueste" -> "⭐ ${s.s("tag")} in $r als neueste Version"
            "version_loeschen" -> "🗑 Version ${s.s("tag")} in $r löschen"
            "text" -> "📝 " + s.s("titel").ifBlank { "Text zum Kopieren" }
            "formular" -> "🧾 " + s.s("titel").ifBlank { "Formular" } + " – Seite öffnen + ${felder(s).size} Felder zum Kopieren"
            "workflow" -> "⚙️ Workflow ${s.s("datei")} in $r starten"
            "laden" -> "📥 Auftrag laden: $r/${s.s("pfad")}"
            "github_issue" -> "🐙 Eintrag in ${s.repo}: ${s.s("titel")}"
            "github_pr" -> "🔀 Pull-Request an ${s.repo} (${s.s("pfad")}): ${s.s("titel")}"
            "codeberg_issue" -> "🏔 Codeberg-Eintrag in ${s.repo}: ${s.s("titel")}"
            "gitlab_issue" -> "🦊 GitLab-Eintrag in ${s.repo}: ${s.s("titel")}"
            "mastodon" -> "🐘 Mastodon-Beitrag auf ${s.s("instanz")}"
            "devto" -> "✍️ dev.to-Artikel: ${s.s("titel")}" + if (s.b("entwurf") != false) " (Entwurf)" else ""
            else -> s.aktion
        }
    }

    /** Schritte, die man nicht einfach rückgängig machen kann → extra nachfragen */
    /** Ersetzt „laden“-Schritte durch die Schritte der geladenen Datei (nur eine Ebene tief); fetch(repo, pfad) → Text */
    fun expand(p: Plan, owner: String, fetch: (String, String) -> String): Plan {
        if (p.schritte.none { it.aktion == "laden" }) return p
        val out = mutableListOf<Schritt>()
        p.schritte.forEach { s ->
            if (s.aktion != "laden") out += s
            else {
                val sub = parse(fetch(s.repo, s.s("pfad")), owner)
                if (sub.schritte.any { it.aktion == "laden" }) throw Exception("Eine geladene Auftrag-Datei darf nicht weiter laden")
                out += sub.schritte
            }
        }
        return Plan(p.titel, out)
    }

    /** Teil eines Auftrags ab Schritt i (0-basiert) – zum Fortsetzen nach einem Fehler */
    fun ab(p: Plan, i: Int) = Plan(p.titel, p.schritte.drop(i.coerceIn(0, p.schritte.size)))

    /** Dauer als „0:42“ / „12:05“ */
    fun dauer(sek: Long): String = "${sek / 60}:${(sek % 60).toString().padStart(2, '0')}"

    /** Fortschritt-Zeile während der Ausführung, z. B. „Schritt 3 von 8 · 25 % · 0:42“ (fertig = schon erledigte Schritte) */
    fun laufText(nr: Int, gesamt: Int, fertig: Int, sek: Long): String =
        "Schritt $nr von $gesamt · ${if (gesamt == 0) 0 else fertig * 100 / gesamt} % · ${dauer(sek)}"

    fun warnings(p: Plan): List<String> = p.schritte.filter {
        (it.aktion in OEFFENTLICH && !(it.aktion == "devto" && it.b("entwurf") != false)) || it.aktion == "version_loeschen" || (it.aktion == "einstellungen" && it.b("oeffentlich") == true) ||
            (it.aktion == "dateien" && it.dateien.any { d -> d.loeschen })
    }.map { describe(it) }
}
