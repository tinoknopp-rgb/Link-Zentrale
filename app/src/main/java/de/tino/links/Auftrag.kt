package de.tino.links

import android.content.ClipboardManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

private val A_SOFT = Color(0xFFA9C3E0)
private val A_BLUE = Color(0xFF8FD3FF)
private val A_PINK = Color(0xFFFF5C8A)

/** Führt einen geprüften Auftrag aus – Schritt für Schritt, stoppt beim ersten Fehler */
object AuftragRun {
    class Hinweis(val titel: String, val text: String, val url: String, val felder: List<Pair<String, String>> = emptyList())

    /**
     * Führt alle Schritte aus. start = Nummer des ersten Schritts (beim Fortsetzen), fertig = nach jedem erfolgreichen Schritt.
     * Bei einer GitHub-Sperre wartet die App selbst (3 × 5 Min.), solange sie offen ist.
     * stand(Index im ganzen Auftrag, Zustand): 'l' läuft · 'w' wartet (Sperre) · 'o' erledigt · 'x' Fehler – für die Fortschrittsanzeige.
     */
    fun run(p: Auftrag.Plan, token: String, vault: (String) -> String, log: (String) -> Unit, hint: (Hinweis) -> Unit,
            start: Int = 0, gesamt: Int = p.schritte.size, stand: (Int, Char) -> Unit = { _, _ -> },
            fertig: (Auftrag.Schritt, String) -> Unit = { _, _ -> }): Boolean {
        p.schritte.forEachIndexed { i, s ->
            val nr = "${start + i + 1}/$gesamt"
            stand(start + i, 'l')
            if (i > 0 && s.aktion == "repo") Thread.sleep(3000)   // GitHub sperrt bei vielen neuen Repos in kurzer Zeit
            var versuch = 0
            while (true) {
                try { val r = step(s, token, vault, hint); log("$nr $r"); stand(start + i, 'o'); fertig(s, r); break }
                catch (e: Exception) {
                    if (Pflege.istSperre(e.message) && versuch < 3) {
                        versuch++; log("⏳ $nr GitHub-Sperre – warte 5 Min. und versuche es nochmal ($versuch/3) …")
                        stand(start + i, 'w'); Thread.sleep(5 * 60_000L); stand(start + i, 'l'); continue
                    }
                    log("❌ $nr ${Auftrag.describe(s)}: ${e.message}"); stand(start + i, 'x'); return false
                }
            }
        }
        return true
    }

    private fun step(s: Auftrag.Schritt, token: String, vault: (String) -> String, hint: (Hinweis) -> Unit): String = when (s.aktion) {
        "repo" -> if (Api.exists(s.repo)) "ℹ️ Repo ${Auftrag.short(s.repo)} gibt es schon"
                  else Api.createRepo(Auftrag.short(s.repo), s.s("beschreibung"), s.b("oeffentlich") != true)
        "dateien" -> Api.commitFiles(Api.repoOf(s.repo), s.s("nachricht").ifBlank { "Auftrag aus der Link-Zentrale" }, s.dateien)
        "ordner" -> Api.createFolder(Api.repoOf(s.repo), s.s("pfad"))
        "secret" -> {
            val w = s.s("wert")
            val v = Auftrag.ref(w)?.let { if (it.equals("token", true)) token else vault(it) } ?: w
            if (v.isBlank()) throw Exception("Wert fehlt")
            Api.setSecret(Api.repoOf(s.repo), s.s("name").uppercase(), v)
        }
        "einstellungen" -> Api.patchMeta(Api.repoOf(s.repo), s)
        "build" -> {
            val r = Api.repoOf(s.repo)
            try { Api.build(r) } catch (_: Exception) { Thread.sleep(6000); Api.build(r) }   // neuer Workflow braucht kurz
        }
        "neueste" -> Api.repoOf(s.repo).let { Api.makeLatest(it, Api.relByTag(it, s.s("tag"))) }
        "version_loeschen" -> Api.repoOf(s.repo).let { Api.deleteRelease(it, Api.relByTag(it, s.s("tag"))) }
        "text" -> { hint(Hinweis(s.s("titel").ifBlank { "Text" }, s.s("text"), s.s("url"))); "📝 ${s.s("titel")} – unten kopieren/öffnen" }
        "formular" -> { hint(Hinweis(s.s("titel").ifBlank { "Formular" }, s.s("text"), s.s("url"), Auftrag.felder(s))); "🧾 ${s.s("titel")} – unten öffnen und Felder kopieren" }
        "workflow" -> {
            val r = Api.repoOf(s.repo)
            try { Api.build(r, s.s("datei")) } catch (e: Exception) { if (e.message?.contains("nicht gefunden") == true) throw e; Thread.sleep(6000); Api.build(r, s.s("datei")) }
        }
        "github_issue" -> Api.githubIssue(s.repo, s.s("titel"), s.s("text"))
        "github_pr" -> Api.githubPr(s.repo, s.s("pfad"), s.s("zeile"), s.s("nach"), s.s("titel"), s.s("text"))
        "codeberg_issue" -> Api.codebergIssue(s.repo, s.s("titel"), s.s("text"), key(s, vault))
        "gitlab_issue" -> Api.gitlabIssue(s.repo, s.s("titel"), s.s("text"), key(s, vault))
        "mastodon" -> Api.mastodon(s.s("instanz"), s.s("text"), key(s, vault))
        "devto" -> Api.devto(s.s("titel"), s.s("text"), s.o.optJSONArray("tags"), s.b("entwurf") != false, key(s, vault))
        else -> throw Exception("unbekannt")
    }

    /** Schlüssel für fremde Seiten kommt nur aus dem Tresor */
    private fun key(s: Auftrag.Schritt, vault: (String) -> String): String {
        val n = Auftrag.ref(s.s("token")) ?: throw Exception("token fehlt")
        return vault(n).ifBlank { throw Exception("Wert für $n fehlt im Tresor") }
    }
}

/** Text, den man in jeden Claude-Chat kopieren kann */
fun auftragVorlage() = "Bitte gib mir Änderungen an GitHub immer als EINEN Code-Block „LZ-AUFTRAG“ für meine Link-Zentrale " +
    "(Format: https://github.com/$USER/Link-Zentrale/blob/main/AUFTRAG.md). Ich kopiere ihn komplett und füge ihn in der Link-Zentrale unter 📥 Auftrag ein."

@Composable
fun AuftragSection(status: (String) -> Unit) {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    var raw by remember { mutableStateOf("") }
    var plan by remember { mutableStateOf<Auftrag.Plan?>(null) }
    var err by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var ask by remember { mutableStateOf(false) }
    val missing = remember { mutableStateMapOf<String, String>() }
    val log = remember { mutableStateListOf<String>() }
    val hints = remember { mutableStateListOf<AuftragRun.Hinweis>() }
    var vaultCount by remember { mutableStateOf(Sec.vaultNames(ctx).size) }
    var vaultMsg by remember { mutableStateOf("") }

    var weiterAb by remember { mutableStateOf<Int?>(null) }   // 3) Fortsetzen ab Schritt (0-basiert)
    // Fortschritt: Zustand je Schritt ('l' läuft, 'w' wartet, 'o' erledigt, 'x' Fehler), Laufzeit, Wartezeit bei GitHub-Sperre
    val zustand = remember { mutableStateMapOf<Int, Char>() }
    var startMs by remember { mutableLongStateOf(0L) }
    var sek by remember { mutableLongStateOf(0L) }
    var warteBis by remember { mutableLongStateOf(0L) }
    LaunchedEffect(busy) { while (busy) { sek = (System.currentTimeMillis() - startMs) / 1000; delay(1000) } }

    fun ready(p: Auftrag.Plan) { plan = p; err = ""; weiterAb = null; Auftrag.needs(p).filter { Sec.vault(ctx, it).isBlank() }.forEach { missing[it] = "" } }

    fun check(t: String) {
        raw = t; log.clear(); hints.clear(); missing.clear(); weiterAb = null; zustand.clear()
        if (t.isBlank()) { plan = null; err = ""; return }
        try {
            val p0 = Auftrag.parse(t, USER)
            if (p0.schritte.none { it.aktion == "laden" }) ready(p0)
            else {   // 4) große Aufträge: Datei aus dem eigenen Repo nachladen
                plan = null; err = "⏳ Lade Auftrag-Datei …"
                scope.launch {
                    try { Api.token = Sec.token(ctx); ready(withContext(Dispatchers.IO) { Auftrag.expand(p0, USER) { r, f -> PflegeApi.datei(r, f) } }) }
                    catch (e: Exception) { plan = null; err = "❌ ${e.message}" }
                }
            }
        } catch (e: Exception) { plan = null; err = "❌ ${e.message}" }
    }

    // 2) „🆕 Neue App“ schickt seinen fertigen Auftrag hierher
    LaunchedEffect(AuftragBus.text) { AuftragBus.text?.let { check(it); AuftragBus.text = null } }

    fun go(ab: Int = 0) {
        val voll = plan ?: return
        val p = Auftrag.ab(voll, ab)
        val token = Sec.token(ctx)
        if (token.isBlank()) { err = "❌ Zuerst Token eintragen (Reiter 👤 Konto)"; return }
        if (missing.any { it.value.isBlank() }) { err = "❌ Bitte alle Werte unten eintragen"; return }
        missing.forEach { (k, v) -> Sec.setVault(ctx, k, v) }
        vaultCount = Sec.vaultNames(ctx).size
        if (ab == 0) zustand.clear() else zustand.keys.filter { it >= ab }.forEach { zustand.remove(it) }
        startMs = System.currentTimeMillis(); sek = 0; warteBis = 0
        busy = true; err = ""; log.clear(); hints.clear()
        status("⏳ Auftrag „${p.titel}“ läuft …")
        scope.launch {
            val ok = withContext(Dispatchers.IO) {
                Api.token = token
                AuftragRun.run(p, token, { Sec.vault(ctx, it) }, { l -> scope.launch { log.add(l) } }, { h -> scope.launch { hints.add(h) } },
                    start = ab, gesamt = voll.schritte.size,
                    stand = { i, z -> scope.launch { zustand[i] = z; warteBis = if (z == 'w') System.currentTimeMillis() + 5 * 60_000L else 0L } }) { s, r ->
                    // 5) Veröffentlichen-Schritte in die Liste
                    Pflege.eintragFuer(s, voll.titel, r, heute())?.let { Liste.merken(ctx, it) }
                }
            }
            busy = false
            weiterAb = if (ok) null else Pflege.fehlerSchritt(log)
            status(if (ok) "✅ Auftrag „${p.titel}“ erledigt" else "❌ Auftrag abgebrochen – siehe Liste")
        }
    }

    Section("📥 Auftrag von Claude") {
        Text("Claude schreibt dir einen Code-Block oder eine Datei (beginnt mit LZ-AUFTRAG). Kopieren und einfügen oder Datei laden – die App trägt alles selbst in die richtigen Masken ein.", color = A_SOFT, fontSize = 13.sp)
        Btn("📋 Aus Zwischenablage einfügen", A_PINK) {
            val cm = ctx.getSystemService(ClipboardManager::class.java)
            check(cm?.primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(ctx)?.toString() ?: "")
        }
        // Auftrag als Text-Datei (z. B. LZ-AUFTRAG-….txt aus Downloads) laden
        val pickFile = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
            if (uri != null) scope.launch {
                val t = withContext(Dispatchers.IO) {
                    try { ctx.contentResolver.openInputStream(uri)?.use { it.readBytes().toString(Charsets.UTF_8) } } catch (e: Exception) { null }
                }
                if (t == null) err = "❌ Datei konnte nicht gelesen werden" else { check(t.removePrefix("\uFEFF")); status("📂 Auftrag aus Datei geladen") }
            }
        }
        Btn("📂 Aus Datei laden (.txt)", A_PINK) { pickFile.launch(arrayOf("text/*", "application/json", "application/octet-stream", "*/*")) }
        val big = raw.length > 4000
        OutlinedTextField(if (big) "" else raw, { check(it) }, modifier = Modifier.fillMaxWidth().heightIn(max = 160.dp), maxLines = 6,
            label = { Text(if (big) "Auftrag eingefügt (${raw.length / 1024} KB)" else "… oder hier einfügen") })
        if (!busy && raw.isNotEmpty()) TextButton(onClick = { check(""); vaultMsg = ""; status("🗑 Auftrag geleert – bereit für den nächsten") },
            modifier = Modifier.heightIn(min = 48.dp)) { Text("🗑 Leeren", color = A_PINK) }
        if (err.isNotEmpty()) Text(err, color = A_PINK, fontSize = 14.sp)
        plan?.let { p ->
            Text("„${p.titel}“ – ${p.schritte.size} Schritte:", color = Color.White, fontWeight = FontWeight.Bold)
            p.schritte.forEachIndexed { i, s -> SchrittZeile(i, Auftrag.describe(s), zustand[i], busy) }
            // direkt über dem Knopf, damit man nach dem Tippen sofort sieht, dass gearbeitet wird
            if (busy || zustand.isNotEmpty()) Fortschritt(p.schritte.size, zustand, busy, sek, warteBis)
            missing.keys.sorted().forEach { k ->
                Field(missing[k] ?: "", "Wert für $k (wird verschlüsselt gemerkt)", secret = true) { missing[k] = it.trim() }
            }
            Btn(if (busy) "⏳ Läuft … ${Auftrag.dauer(sek)}" else "▶ Ausführen") { if (!busy) { if (Auftrag.warnings(p).isNotEmpty()) ask = true else go() } }
        }
        log.forEach { Text(it, color = if (it.startsWith("❌")) A_PINK else Color.White, fontSize = 13.sp) }
        weiterAb?.let { i -> if (!busy && plan != null) Btn("▶ Ab Schritt ${i + 1} weiter", A_PINK) { go(i) } }
        hints.forEach { h ->
            Column(Modifier.padding(vertical = 4.dp)) {
                Text(h.titel, color = Color.White, fontWeight = FontWeight.SemiBold)
                if (h.text.isNotBlank()) Text(h.text.take(400), color = A_SOFT, fontSize = 12.sp)
                Row {
                    if (h.url.isNotBlank()) TextButton(onClick = { open(ctx, h.url) }) { Text("↗ Seite öffnen", color = A_BLUE) }
                    if (h.text.isNotBlank()) TextButton(onClick = { copy(ctx, h.text) }) { Text("📋 Kopieren", color = A_BLUE) }
                }
                h.felder.forEach { (n, w) ->
                    Row(verticalAlignment = androidx.compose.ui.Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text(n, color = Color.White, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                            Text(w.take(160), color = A_SOFT, fontSize = 12.sp)
                        }
                        TextButton(onClick = { copy(ctx, w) }, modifier = Modifier.a11y("Kopieren")) { Sym("📋", color = A_BLUE) }
                    }
                }
            }
        }
        // Alles leeren: Auftrag, Liste, Ergebnisse – ohne App-Neustart (nicht während ein Auftrag läuft)
        if (!busy && (raw.isNotEmpty() || log.isNotEmpty() || hints.isNotEmpty() || err.isNotEmpty())) {
            OutlinedButton(onClick = { check(""); vaultMsg = ""; status("🗑 Auftrag geleert – bereit für den nächsten") },
                modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp)) { Text("🗑 Alles leeren", color = A_PINK) }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedButton(onClick = { copy(ctx, auftragVorlage()) }, modifier = Modifier.weight(1f)) { Text("📋 Satz für Claude", color = A_BLUE, fontSize = 12.sp) }
            OutlinedButton(onClick = {
                val n = Sec.vaultNames(ctx).size
                if (n == 0) vaultMsg = "ℹ️ Tresor ist leer – es ist nichts gespeichert"
                else { Sec.clearVault(ctx); vaultMsg = "✅ Tresor geleert ($n Werte gelöscht)"; status(vaultMsg) }
                vaultCount = Sec.vaultNames(ctx).size
            }, modifier = Modifier.weight(1f)) {
                Text(if (vaultCount == 0) "🔐 Tresor leer" else "🔐 Tresor leeren ($vaultCount)", color = A_PINK, fontSize = 12.sp)
            }
        }
        if (vaultMsg.isNotEmpty()) Text(vaultMsg, color = A_SOFT, fontSize = 13.sp)
        Text("Im Tresor merkt sich die App Werte wie KEYSTORE_B64, die ein Auftrag mit „@NAME“ braucht. Er füllt sich erst, wenn ein Auftrag danach fragt.", color = A_SOFT, fontSize = 12.sp)
    }

    if (ask) plan?.let { p ->
        AlertDialog(
            onDismissRequest = { ask = false },
            title = { Text("Wirklich ausführen?") },
            text = { Text("Diese Schritte lassen sich nicht einfach rückgängig machen:\n" + Auftrag.warnings(p).joinToString("\n") { "• $it" }) },
            confirmButton = { TextButton(onClick = { ask = false; go() }) { Text("Ja, ausführen", color = A_PINK) } },
            dismissButton = { TextButton(onClick = { ask = false }) { Text("Abbrechen") } }
        )
    }
}

/** Balken + Zeile „Schritt 3 von 8 · 25 % · 0:42“ – TalkBack liest Änderungen vor */
@Composable
private fun Fortschritt(gesamt: Int, zustand: Map<Int, Char>, busy: Boolean, sek: Long, warteBis: Long) {
    val fertig = zustand.count { it.value == 'o' }
    val fehler = zustand.values.any { it == 'x' }
    val aktiv = zustand.entries.firstOrNull { it.value == 'l' || it.value == 'w' }?.key
    val farbe = when { fehler -> Lz.accent; !busy && fertig == gesamt -> Lz.success; else -> Lz.primary }
    val zeile = when {
        fehler && !busy -> "❌ Abgebrochen bei Schritt ${(zustand.entries.first { it.value == 'x' }.key) + 1} · $fertig von $gesamt erledigt · ${Auftrag.dauer(sek)}"
        !busy -> "✅ Alle $gesamt Schritte erledigt · ${Auftrag.dauer(sek)}"
        warteBis > 0 -> "⏸ GitHub-Sperre – nächster Versuch in ${Auftrag.dauer(((warteBis - System.currentTimeMillis()) / 1000).coerceAtLeast(0))}"
        else -> "⏳ " + Auftrag.laufText((aktiv ?: fertig) + 1, gesamt, fertig, sek)
    }
    Column(Modifier.fillMaxWidth().padding(vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        if (busy && fertig == 0 && warteBis == 0L)   // noch nichts erledigt → laufender Balken, damit man sofort Bewegung sieht
            LinearProgressIndicator(Modifier.fillMaxWidth().height(6.dp), color = farbe, trackColor = Lz.bg)
        else
            LinearProgressIndicator({ if (gesamt == 0) 0f else fertig / gesamt.toFloat() }, Modifier.fillMaxWidth().height(6.dp), color = farbe, trackColor = Lz.bg)
        Text(zeile, color = if (fehler && !busy) Lz.accent else Lz.text, fontSize = 14.sp, fontWeight = FontWeight.SemiBold,
            modifier = Modifier.semantics { liveRegion = LiveRegionMode.Polite })
    }
}

/** Eine Schritt-Zeile mit Zustand: ○ offen · Kreisel läuft · ⏸ wartet · ✅ erledigt · ❌ Fehler */
@Composable
private fun SchrittZeile(i: Int, text: String, z: Char?, busy: Boolean) {
    val name = when (z) { 'l' -> "läuft"; 'w' -> "wartet"; 'o' -> "erledigt"; 'x' -> "Fehler"; else -> "offen" }
    Row(Modifier.fillMaxWidth().heightIn(min = 28.dp).semantics(mergeDescendants = true) { stateDescription = tr(name) }, verticalAlignment = androidx.compose.ui.Alignment.CenterVertically) {
        Box(Modifier.width(28.dp), contentAlignment = androidx.compose.ui.Alignment.Center) {
            when (z) {
                'l' -> CircularProgressIndicator(Modifier.size(16.dp), color = Lz.primary, strokeWidth = 2.dp)
                'w' -> Sym("⏸", fontSize = 13.sp)
                'o' -> Sym("✅", fontSize = 13.sp)
                'x' -> Sym("❌", fontSize = 13.sp)
                else -> Sym("○", color = Lz.muted, fontSize = 13.sp)
            }
        }
        val laeuft = z == 'l' || z == 'w'
        Text("${i + 1}. $text", fontSize = 13.sp,
            color = when { z == 'x' -> Lz.accent; laeuft -> Lz.primary; z == null && busy -> Lz.muted; else -> Lz.text },
            fontWeight = if (laeuft) FontWeight.SemiBold else FontWeight.Normal,
            modifier = Modifier.weight(1f))
    }
}
