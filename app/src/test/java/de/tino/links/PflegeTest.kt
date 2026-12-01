package de.tino.links

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Projekt-Check, Fortsetzen, Veröffentlichen-Liste, Build-Fehler, Neue App, Auftrag laden */
class PflegeTest {
    @Test fun projekteUndAmpel() {
        assertEquals(listOf("bankvergleich", "MeinTV"), Pflege.projekte(listOf("MeinTV", "MeinTV-Updates", "bankvergleich", "bankvergleich-Updates")))
        assertEquals("✅", Pflege.ampel(listOf(Pflege.Punkt("a", true))))
        assertEquals("⚠️", Pflege.ampel(listOf(Pflege.Punkt("a", true), Pflege.Punkt("b", false, pflicht = false))))
        assertEquals("❌", Pflege.ampel(listOf(Pflege.Punkt("a", false))))
        val t = Pflege.reparaturText("max", "MeinTV", listOf(Pflege.Punkt("Secret UPDATE_TOKEN fehlt", false), Pflege.Punkt("Build ok", true)))
        assertTrue(t.contains("MeinTV") && t.contains("UPDATE_TOKEN") && !t.contains("Build ok"))
    }

    @Test fun fortsetzen() {
        assertTrue(Pflege.istSperre("Repo anlegen: GitHub-Sperre – zu viele …"))
        assertFalse(Pflege.istSperre("Token ungültig"))
        assertEquals(2, Pflege.fehlerSchritt(listOf("1/5 ✅ a", "2/5 ✅ b", "❌ 3/5 Repo x: kaputt")))
        assertNull(Pflege.fehlerSchritt(listOf("1/1 ✅")))
        val p = Auftrag.parse("{\"schritte\":[{\"aktion\":\"build\",\"repo\":\"a\"},{\"aktion\":\"build\",\"repo\":\"b\"},{\"aktion\":\"build\",\"repo\":\"c\"}]}", "max")
        assertEquals(listOf("max/b", "max/c"), Auftrag.ab(p, 1).schritte.map { it.repo })
    }

    @Test fun liste() {
        val p = Auftrag.parse("""{"titel":"MeinTV: Tag 1","schritte":[
            {"aktion":"github_pr","repo":"x/awesome","pfad":"R.md","zeile":"- a","titel":"Add"},
            {"aktion":"formular","titel":"Uptodown","url":"https://developers.uptodown.com"},
            {"aktion":"workflow","repo":"MeinTV","datei":"winget.yml"},
            {"aktion":"build","repo":"MeinTV"}]}""", "max")
        val e0 = Pflege.eintragFuer(p.schritte[0], p.titel, "✅ Pull-Request erstellt: https://github.com/x/awesome/pull/7", "2026-12-01")!!
        assertEquals("MeinTV", e0.app); assertEquals("ok", e0.status); assertEquals("https://github.com/x/awesome/pull/7", e0.link)
        val e1 = Pflege.eintragFuer(p.schritte[1], p.titel, "🧾 Uptodown – unten", "2026-12-01")!!
        assertEquals("offen", e1.status); assertEquals("https://developers.uptodown.com", e1.link)
        assertEquals("winget", Pflege.eintragFuer(p.schritte[2], p.titel, "🚀", "d")!!.ziel)
        assertNull(Pflege.eintragFuer(p.schritte[3], p.titel, "🚀", "d"))
        var l = Pflege.merken(emptyList(), e1)
        l = Pflege.merken(l, e1.mit(status = "ok", link = "https://reddit.com/r/a/comments/abc/x/"))
        assertEquals(1, l.size)
        val back = Pflege.listeLesen(Pflege.listeSchreiben(l))
        assertEquals("ok", back[0].status)
    }

    @Test fun kommentare() {
        assertEquals("https://hacker-news.firebaseio.com/v0/item/42.json", Pflege.kommentarQuelle("https://news.ycombinator.com/item?id=42")!!.second)
        assertEquals("https://www.reddit.com/r/androidapps/comments/abc/.json", Pflege.kommentarQuelle("https://www.reddit.com/r/androidapps/comments/abc/my_app/")!!.second)
        assertEquals("https://api.github.com/repos/x/y/issues/5", Pflege.kommentarQuelle("https://github.com/x/y/pull/5")!!.second)
        assertNull(Pflege.kommentarQuelle("https://developers.uptodown.com"))
        assertEquals(7, Pflege.kommentarZahl("hn", "{\"descendants\":7}"))
        assertEquals(3, Pflege.kommentarZahl("reddit", "[{\"data\":{\"children\":[{\"data\":{\"num_comments\":3}}]}}]"))
        assertEquals(2, Pflege.kommentarZahl("github", "{\"comments\":2}"))
        assertEquals(-1, Pflege.kommentarZahl("hn", "kaputt"))
    }

    @Test fun buildFehler() {
        val log = "2026-12-01T10:00:00.1Z > Task :app:compileReleaseKotlin\n" +
            "2026-12-01T10:00:01.2Z e: file:///x/Main.kt:12:5 Unresolved reference: foo\n" +
            "2026-12-01T10:00:02.0Z warning: something deprecated\n" +
            "2026-12-01T10:00:03.0Z * What went wrong:\n2026-12-01T10:00:03.1Z Execution failed for task ':app:compileReleaseKotlin'.\n" +
            "2026-12-01T10:00:04.0Z ##[error]Process completed with exit code 1."
        val z = Pflege.fehlerZeilen(log)
        assertTrue(z.any { it.startsWith("e: file:///x/Main.kt:12:5") })
        assertTrue(z.contains("Execution failed for task ':app:compileReleaseKotlin'."))
        assertFalse(z.any { it.contains("warning") })
        assertTrue(Pflege.fehlerText("max/A", "#3", z).contains("```"))
    }

    @Test fun neueApp() {
        assertEquals("io.github.tinoknopprgb.meintv", Pflege.paket("tinoknopp-rgb", "MeinTV"))
        assertTrue(Pflege.gueltigerName("Mein-TV2")); assertFalse(Pflege.gueltigerName("2x")); assertFalse(Pflege.gueltigerName("A-Updates"))
        val t = Pflege.neueApp("max", "Wetter", "android", false, "Zeigt das Wetter",
            mapOf("app/src/main/java/{{PAKETPFAD}}/MainActivity.java" to "package {{PAKET}}; // {{APP}}"))
        val p = Auftrag.parse(t, "max")
        assertEquals("Wetter: neue App anlegen", p.titel)
        assertEquals("max/Wetter-Updates", p.schritte[1].repo)
        assertTrue(p.schritte[1].b("oeffentlich") == true)
        val code = p.schritte.last()
        assertEquals("app/src/main/java/io/github/max/wetter/MainActivity.java", code.dateien[0].pfad)
        assertEquals("package io.github.max.wetter; // Wetter", code.dateien[0].inhalt)
        assertEquals(listOf("FEEDBACK_TOKEN", "KEYSTORE_B64", "KEYSTORE_PASS"), Auftrag.needs(p))
        assertEquals(JSONObject(p.schritte[2].dateien[1].inhalt!!).optString("beschreibung"), "Zeigt das Wetter")
        // Windows braucht keinen Keystore
        assertEquals(listOf("FEEDBACK_TOKEN"), Auftrag.needs(Auftrag.parse(Pflege.neueApp("max", "Tool", "windows", true, "", mapOf("a.txt" to "")), "max")))
    }

    @Test fun laden() {
        val p = Auftrag.parse("{\"schritte\":[{\"aktion\":\"laden\",\"repo\":\"MeinTV\",\"pfad\":\"auftraege/tag2.txt\"},{\"aktion\":\"build\",\"repo\":\"MeinTV\"}]}", "max")
        val x = Auftrag.expand(p, "max") { r, f -> assertEquals("max/MeinTV", r); assertEquals("auftraege/tag2.txt", f); "LZ-AUFTRAG {\"schritte\":[{\"aktion\":\"ordner\",\"repo\":\"MeinTV\",\"pfad\":\"docs\"}]}" }
        assertEquals(listOf("ordner", "build"), x.schritte.map { it.aktion })
        val fremd = try { Auftrag.parse("{\"schritte\":[{\"aktion\":\"laden\",\"repo\":\"boese/x\",\"pfad\":\"a\"}]}", "max"); "" } catch (e: Exception) { e.message ?: "" }
        assertTrue(fremd.contains("eigenen"))
    }
}
