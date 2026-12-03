package de.tino.links

import android.content.Context
import android.util.Base64
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

private val P_SOFT = Color(0xFFA9C3E0)
private val P_BLUE = Color(0xFF8FD3FF)
private val P_PINK = Color(0xFFFF5C8A)
private val P_GREEN = Color(0xFF5FD39A)

/** Übergabe eines fertigen Auftrags-Texts an die Auftrag-Karte (z. B. von „🆕 Neue App“) */
object AuftragBus { var text by mutableStateOf<String?>(null) }

fun heute(): String = SimpleDateFormat("yyyy-MM-dd", Locale.GERMANY).format(Date())

// ======================= GitHub-Abfragen für Check, Vorlagen, Build-Fehler =======================
object PflegeApi {
    private fun ok(r: Api.R) = r.code in 200..299

    /** Text-Datei aus einem Repo (auch privat, mit Token) */
    fun datei(full: String, pfad: String): String {
        val enc = pfad.trim('/').split('/').joinToString("/") { java.net.URLEncoder.encode(it, "UTF-8").replace("+", "%20") }
        val o = JSONObject(Api.need(Api.call("GET", "/repos/$full/contents/$enc"), "Datei $pfad lesen").body)
        return String(Base64.decode(o.getString("content"), Base64.DEFAULT), Charsets.UTF_8)
    }

    /** Alle Dateien einer Vorlage (vorlagen/<typ>/…) aus dem Link-Zentrale-Repo des eigenen Kontos */
    fun vorlage(typ: String): Map<String, String> {
        val repo = if (UPDATE_REPO.isNotBlank()) UPDATE_REPO.removeSuffix("-Updates") else "$USER/Link-Zentrale"
        val tree = JSONObject(Api.need(Api.call("GET", "/repos/$repo/git/trees/HEAD?recursive=1"), "Vorlagen lesen").body).getJSONArray("tree")
        val pre = "vorlagen/$typ/"
        val out = linkedMapOf<String, String>()
        for (i in 0 until tree.length()) {
            val e = tree.getJSONObject(i)
            if (e.getString("type") != "blob" || !e.getString("path").startsWith(pre)) continue
            val b = JSONObject(Api.need(Api.call("GET", "/repos/$repo/git/blobs/${e.getString("sha")}"), "Vorlage lesen").body)
            out[e.getString("path").removePrefix(pre)] = String(Base64.decode(b.getString("content"), Base64.DEFAULT), Charsets.UTF_8)
        }
        if (out.isEmpty()) throw Exception("Keine Vorlage „$typ“ gefunden")
        return out
    }

    /** Die wichtigsten Fehlerzeilen des ersten fehlgeschlagenen Jobs eines Laufs */
    fun fehler(full: String, runId: Long): List<String> {
        val jobs = JSONObject(Api.need(Api.call("GET", "/repos/$full/actions/runs/$runId/jobs"), "Jobs lesen").body).getJSONArray("jobs")
        val bad = (0 until jobs.length()).map { jobs.getJSONObject(it) }.filter { it.optString("conclusion") == "failure" }
        if (bad.isEmpty()) return listOf("Kein fehlgeschlagener Job gefunden")
        return bad.flatMap { j ->
            val step = j.optJSONArray("steps")?.let { s -> (0 until s.length()).map { s.getJSONObject(it) }.firstOrNull { it.optString("conclusion") == "failure" }?.optString("name") }
            val log = Api.call("GET", "/repos/$full/actions/jobs/${j.getLong("id")}/logs")
            listOf("▶ Job „${j.optString("name")}“" + (step?.let { " – Schritt „$it“" } ?: "")) +
                if (ok(log)) Pflege.fehlerZeilen(log.body) else listOf("(Protokoll nicht lesbar: ${log.code})")
        }
    }

    class Ergebnis(val projekt: String, val punkte: List<Pflege.Punkt>, val runId: Long?) { val ampel get() = Pflege.ampel(punkte) }

    /** Prüft ein Projekt auf alles, was die Link-Zentrale braucht */
    fun check(owner: String, projekt: String): Ergebnis {
        val p = "$owner/$projekt"; val u = "$owner/$projekt-Updates"
        val pk = mutableListOf<Pflege.Punkt>()
        val uRepo = Api.call("GET", "/repos/$u")
        val uOk = ok(uRepo)
        pk += Pflege.Punkt("Update-Repo $projekt-Updates vorhanden", uOk)
        if (uOk) pk += Pflege.Punkt("Update-Repo öffentlich", !JSONObject(uRepo.body).optBoolean("private"), "sonst können Tester nichts laden")
        val rel = if (uOk) Api.call("GET", "/repos/$u/releases/latest") else null
        val assets = rel?.takeIf { ok(it) }?.let { JSONObject(it.body).optJSONArray("assets") }?.let { a -> (0 until a.length()).map { a.getJSONObject(it).getString("name") } } ?: emptyList()
        pk += Pflege.Punkt("Version (Release) mit Datei", assets.any { Regex(".*\\.(apk|exe|zip|msi|pdf)$", RegexOption.IGNORE_CASE).matches(it) },
            if (assets.isEmpty()) "noch nichts veröffentlicht" else assets.joinToString())
        val tree = Api.call("GET", "/repos/$p/git/trees/HEAD?recursive=1").let { if (ok(it)) JSONObject(it.body).optJSONArray("tree") else null }
        val pfade = tree?.let { t -> (0 until t.length()).map { t.getJSONObject(it).getString("path") } } ?: emptyList()
        val android = pfade.any { it.endsWith("build.gradle.kts") || it.endsWith("build.gradle") } || assets.any { it.endsWith(".apk") }
        pk += Pflege.Punkt("Build-Workflow (.github/workflows)", pfade.any { it.startsWith(".github/workflows/") && it.endsWith(".yml") })
        val run = Api.call("GET", "/repos/$p/actions/runs?per_page=1").let { if (ok(it)) JSONObject(it.body).optJSONArray("workflow_runs")?.optJSONObject(0) else null }
        if (run != null) pk += Pflege.Punkt("Letzter Build erfolgreich", run.optString("conclusion") == "success" || run.optString("status") != "completed",
            if (run.optString("conclusion") == "failure") "🔍 Fehler unten ansehen" else run.optString("conclusion"))
        val sec = Api.call("GET", "/repos/$p/actions/secrets?per_page=100").let { r ->
            if (ok(r)) JSONObject(r.body).optJSONArray("secrets")?.let { a -> (0 until a.length()).map { a.getJSONObject(it).getString("name") } } else null
        }
        if (sec == null) pk += Pflege.Punkt("Secrets lesbar", false, "Token braucht Recht „repo“")
        else {
            pk += Pflege.Punkt("Secret UPDATE_TOKEN", "UPDATE_TOKEN" in sec, "sonst wird nichts veröffentlicht")
            val festerSchluessel = pfade.any { it.endsWith(".jks") || it.endsWith(".keystore") }
            if (android && festerSchluessel) {
                // Fester Schlüssel im Repo (z. B. WunschFinder): Updates gehen drüber – nur nie öffentlich machen
                val pub = Api.call("GET", "/repos/$p").let { ok(it) && !JSONObject(it.body).optBoolean("private") }
                pk += Pflege.Punkt("Fester Signatur-Schlüssel im Repo – Code nicht öffentlich machen", !pub, "Schlüssel ist für alle sichtbar → auf KEYSTORE-Secrets umstellen", pflicht = pub)
            } else if (android) {
                pk += Pflege.Punkt("Secret KEYSTORE_B64", "KEYSTORE_B64" in sec, "sonst lassen sich Updates nicht drüber installieren")
                pk += Pflege.Punkt("Secret KEYSTORE_PASS", "KEYSTORE_PASS" in sec)
            }
            pk += Pflege.Punkt("Secret FEEDBACK_TOKEN", "FEEDBACK_TOKEN" in sec, "Bewertungen ohne GitHub-Anmeldung", pflicht = false)
        }
        if (uOk) pk += Pflege.Punkt("link-zentrale.json (Beschreibung, Tester-Text)", ok(Api.call("GET", "/repos/$u/contents/link-zentrale.json")), pflicht = false)
        return Ergebnis(projekt, pk, run?.takeIf { it.optString("conclusion") == "failure" }?.optLong("id"))
    }

    /** Aktuelle Kommentar-Zahl eines Beitrags (−1 = nicht prüfbar) */
    fun kommentare(link: String): Int {
        val (art, url) = Pflege.kommentarQuelle(link) ?: return -1
        val r = if (art == "github") Api.call("GET", url.removePrefix("https://api.github.com")) else Api.ext("GET", url, emptyMap(), null)
        return if (ok(r)) Pflege.kommentarZahl(art, r.body) else -1
    }
}

// ======================= Veröffentlichen-Liste (auf dem Gerät gespeichert) =======================
object Liste {
    private fun sp(c: Context) = c.getSharedPreferences("links", Context.MODE_PRIVATE)
    fun alle(c: Context) = Pflege.listeLesen(sp(c).getString("veroeff", "[]") ?: "[]")
    fun speichern(c: Context, l: List<Pflege.Eintrag>) = sp(c).edit().putString("veroeff", Pflege.listeSchreiben(l)).apply()
    fun merken(c: Context, e: Pflege.Eintrag) = speichern(c, Pflege.merken(alle(c), e))

    /** Prüft alle Beiträge mit Link auf neue Kommentare; Rückgabe: Einträge mit mehr Kommentaren als vorher */
    fun neueKommentare(c: Context): List<Pair<Pflege.Eintrag, Int>> {
        val l = alle(c); val neu = mutableListOf<Pair<Pflege.Eintrag, Int>>()
        val upd = l.map { e ->
            val n = try { PflegeApi.kommentare(e.link) } catch (_: Exception) { -1 }
            if (n >= 0 && e.kommentare >= 0 && n > e.kommentare) neu += e to (n - e.kommentare)
            if (n >= 0) e.mit(kommentare = n) else e
        }
        speichern(c, upd)
        return neu
    }
}

// ======================= Oberfläche =======================

/** 2) Neue App mit einem Tipp */
@Composable
fun NeueAppSection(status: (String) -> Unit) {
    val scope = rememberCoroutineScope()
    var name by remember { mutableStateOf("") }
    var desc by remember { mutableStateOf("") }
    var typ by remember { mutableStateOf("android") }
    var pub by remember { mutableStateOf(false) }
    var msg by remember { mutableStateOf("") }
    Section("🆕 Neue App") {
        Text("Legt Quell-Repo + öffentliches Update-Repo an, mit Build, Update-Funktion, Bewertung und Fehlerbericht. Danach schickt Claude nur noch den eigentlichen App-Code.", color = P_SOFT, fontSize = 13.sp)
        Field(name, "Name (z. B. Wetter, ohne Leerzeichen)") { name = it.trim().replace(' ', '-') }
        Field(desc, "Kurzbeschreibung") { desc = it }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilterChip(typ == "android", { typ = "android" }, label = { Text("📱 Android") })
            FilterChip(typ == "windows", { typ = "windows" }, label = { Text("💻 Windows") })
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Switch(pub, { pub = it }); Text(if (pub) "  🌍 Code öffentlich" else "  🔒 Code privat (Update-Repo ist immer öffentlich)", color = Color.White, fontSize = 13.sp)
        }
        Btn("🧩 Auftrag erzeugen") {
            if (!Pflege.gueltigerName(name)) { msg = "❌ Name: nur Buchstaben, Ziffern, „-“, mit Buchstabe am Anfang"; return@Btn }
            msg = "⏳ Lade Vorlage …"
            scope.launch {
                msg = try {
                    val v = withContext(Dispatchers.IO) { PflegeApi.vorlage(typ) }
                    AuftragBus.text = Pflege.neueApp(USER, name, typ, pub, desc.trim(), v)
                    status("🧩 Auftrag „$name“ steht oben unter 📥 – dort ▶ Ausführen"); "✅ Auftrag erzeugt – oben unter 📥 Auftrag von Claude prüfen und ▶ Ausführen"
                } catch (e: Exception) { "❌ ${e.message}" }
            }
        }
        if (msg.isNotEmpty()) Text(msg, color = if (msg.startsWith("❌")) P_PINK else P_SOFT, fontSize = 13.sp)
    }
}

/** Fehlerzeilen eines Builds als Dialog mit „An Claude schicken“ */
@Composable
fun FehlerDialog(titel: String, zeilen: List<String>, text: String, onClose: () -> Unit) {
    val ctx = LocalContext.current
    AlertDialog(
        onDismissRequest = onClose,
        title = { Text(titel) },
        text = {
            Column(Modifier.heightIn(max = 420.dp).verticalScroll(rememberScrollState())) {
                zeilen.forEach { androidx.compose.material3.Text(it, fontSize = 11.sp, fontFamily = androidx.compose.ui.text.font.FontFamily.Monospace) }
            }
        },
        confirmButton = { TextButton(onClick = { copy(ctx, text) }) { Text("📋 An Claude schicken", color = P_PINK) } },
        dismissButton = { TextButton(onClick = onClose) { Text("Schließen") } }
    )
}

/** 1) Projekt-Check: was fehlt jedem Projekt für die Link-Zentrale? */
@Composable
fun ProjektCheckSection(status: (String) -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var busy by remember { mutableStateOf(false) }
    var info by remember { mutableStateOf("") }
    val res = remember { mutableStateListOf<PflegeApi.Ergebnis>() }
    var offen by remember { mutableStateOf<String?>(null) }
    var fehler by remember { mutableStateOf<Triple<String, List<String>, String>?>(null) }
    Section("🩺 Projekt-Check") {
        Text("Prüft jedes Projekt: Update-Repo, Version, Build, Secrets, link-zentrale.json. Was fehlt, schickst du mit einem Tipp an Claude.", color = P_SOFT, fontSize = 13.sp)
        Btn(if (busy) "⏳ Prüfe … $info" else "🩺 Alle Projekte prüfen") {
            if (busy) return@Btn
            if (Sec.token(ctx).isBlank()) { info = "❌ Zuerst Token eintragen (Reiter 👤 Konto)"; return@Btn }
            busy = true; res.clear()
            scope.launch {
                try {
                    Api.token = Sec.token(ctx)
                    val namen = withContext(Dispatchers.IO) { Pflege.projekte(Api.repos().map { it.name }) }
                    namen.forEachIndexed { i, n ->
                        info = "${i + 1}/${namen.size} $n"
                        val e = withContext(Dispatchers.IO) { try { PflegeApi.check(USER, n) } catch (x: Exception) { PflegeApi.Ergebnis(n, listOf(Pflege.Punkt("Prüfen fehlgeschlagen", false, x.message ?: "")), null) } }
                        res += e
                    }
                    val bad = res.count { it.ampel == "❌" }
                    status(if (bad == 0) "✅ Alle ${res.size} Projekte vollständig" else "🩺 $bad von ${res.size} Projekten brauchen Reparatur"); info = ""
                } catch (e: Exception) { info = "❌ ${e.message}" }
                busy = false
            }
        }
        if (info.startsWith("❌")) Text(info, color = P_PINK, fontSize = 13.sp)
        res.sortedBy { when (it.ampel) { "❌" -> 0; "⚠️" -> 1; else -> 2 } }.forEach { e ->
            Column(Modifier.fillMaxWidth().padding(vertical = 2.dp)) {
                TextButton(onClick = { offen = if (offen == e.projekt) null else e.projekt }, contentPadding = PaddingValues(0.dp)) {
                    Text("${e.ampel}  ${e.projekt}  " + if (offen == e.projekt) "▴" else "▾", color = Color.White, fontWeight = FontWeight.SemiBold)
                }
                if (offen == e.projekt) {
                    e.punkte.forEach { p ->
                        Text((if (p.ok) "✅ " else if (p.pflicht) "❌ " else "⚠️ ") + p.name + if (!p.ok && p.hinweis.isNotBlank()) " – ${p.hinweis}" else "",
                            color = if (p.ok) P_SOFT else Color.White, fontSize = 13.sp)
                    }
                    Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                        if (e.ampel != "✅") TextButton(onClick = { copy(ctx, Pflege.reparaturText(USER, e.projekt, e.punkte)) }) { Text("📋 Reparatur bei Claude anfragen", color = P_PINK, fontSize = 13.sp) }
                        e.runId?.let { id ->
                            TextButton(onClick = {
                                scope.launch {
                                    val z = withContext(Dispatchers.IO) { try { PflegeApi.fehler("$USER/${e.projekt}", id) } catch (x: Exception) { listOf("❌ ${x.message}") } }
                                    fehler = Triple("🔍 Build-Fehler: ${e.projekt}", z, Pflege.fehlerText("$USER/${e.projekt}", "Lauf $id", z))
                                }
                            }) { Text("🔍 Build-Fehler", color = P_BLUE, fontSize = 13.sp) }
                        }
                    }
                }
            }
        }
    }
    fehler?.let { (t, z, txt) -> FehlerDialog(t, z, txt) { fehler = null } }
}

/** 5) Veröffentlichen-Liste: wo ist welche App schon eingetragen? */
@Composable
fun VeroeffentlichenSection(status: (String) -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var liste by remember { mutableStateOf(Liste.alle(ctx)) }
    var busy by remember { mutableStateOf(false) }
    var linkFuer by remember { mutableStateOf<Pflege.Eintrag?>(null) }
    LaunchedEffect(Unit) { liste = Liste.alle(ctx) }
    Section("📣 Veröffentlichen-Liste") {
        Text("Füllt sich automatisch aus Aufträgen. ⏳ = noch selbst abschicken (Formular), danach ✔ antippen und Link zum Beitrag eintragen – dann meldet die App neue Kommentare.", color = P_SOFT, fontSize = 13.sp)
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Btn(if (busy) "⏳ Prüfe …" else "💬 Kommentare prüfen", modifier = Modifier.weight(1f)) {
                if (busy) return@Btn
                busy = true
                scope.launch {
                    val neu = withContext(Dispatchers.IO) { Api.token = Sec.token(ctx); Liste.neueKommentare(ctx) }
                    liste = Liste.alle(ctx); busy = false
                    status(if (neu.isEmpty()) "💬 Keine neuen Kommentare" else "💬 Neue Kommentare: " + neu.joinToString { "${it.first.app} · ${it.first.ziel} (+${it.second})" })
                }
            }
            OutlinedButton(onClick = { liste = Liste.alle(ctx) }, modifier = Modifier.a11y("Neu laden").heightIn(min = 48.dp)) { Sym("↻", color = P_BLUE) }
        }
        if (liste.isEmpty()) Text("Noch leer – kommt mit dem ersten Veröffentlichen-Auftrag.", color = P_SOFT, fontSize = 13.sp)
        liste.groupBy { it.app }.forEach { (app, l) ->
            Text("📦 $app  (${l.count { it.status == "ok" }}/${l.size} erledigt)", color = Color.White, fontWeight = FontWeight.Bold, modifier = Modifier.padding(top = 6.dp))
            l.sortedBy { it.datum }.forEach { e ->
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text((if (e.status == "ok") "✅ " else "⏳ ") + e.ziel, color = Color.White, fontSize = 14.sp)
                        Text(e.datum + (if (e.kommentare >= 0) " · 💬 ${e.kommentare}" else ""), color = P_SOFT, fontSize = 12.sp)
                    }
                    if (e.link.isNotBlank()) TextButton(onClick = { open(ctx, e.link) }, modifier = Modifier.a11y("Öffnen")) { Sym("↗", color = P_BLUE) }
                    TextButton(onClick = {
                        val neu = e.mit(status = if (e.status == "ok") "offen" else "ok"); Liste.merken(ctx, neu); liste = Liste.alle(ctx)
                        if (neu.status == "ok") linkFuer = neu
                    }, modifier = Modifier.a11y(if (e.status == "ok") "Wieder öffnen" else "Als erledigt markieren")) { Sym(if (e.status == "ok") "↺" else "✔", color = P_GREEN) }
                    TextButton(onClick = { Liste.speichern(ctx, liste.filter { it.key != e.key }); liste = Liste.alle(ctx) }, modifier = Modifier.a11y("Löschen")) { Sym("🗑", color = P_PINK) }
                }
            }
        }
    }
    linkFuer?.let { e ->
        var u by remember { mutableStateOf(if (Pflege.kommentarQuelle(e.link) != null) e.link else "") }
        AlertDialog(
            onDismissRequest = { linkFuer = null },
            title = { Text("✔ ${e.ziel} erledigt") },
            text = { Column {
                Text("Link zu deinem Beitrag (Reddit, Hacker News, GitHub …) – dann meldet die App neue Kommentare. Leer lassen geht auch.", fontSize = 13.sp)
                OutlinedTextField(u, { u = it.trim() }, singleLine = true, label = { Text("https://…") }, modifier = Modifier.fillMaxWidth().padding(top = 6.dp))
            } },
            confirmButton = { TextButton(onClick = {
                val link = u; linkFuer = null
                if (link.startsWith("http")) scope.launch {
                    val n = withContext(Dispatchers.IO) { try { PflegeApi.kommentare(link) } catch (_: Exception) { -1 } }
                    Liste.merken(ctx, e.mit(link = link, kommentare = n)); liste = Liste.alle(ctx)
                }
            }) { Text("Speichern") } },
            dismissButton = { TextButton(onClick = { linkFuer = null }) { Text("Ohne Link") } }
        )
    }
}
