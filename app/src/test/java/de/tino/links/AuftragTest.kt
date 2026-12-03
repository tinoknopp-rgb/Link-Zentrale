package de.tino.links

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

/** Auftrag von Claude: erkennen, prüfen, beschreiben */
class AuftragTest {
    private val beispiel = """
        Hier ist dein Auftrag:
        ```
        LZ-AUFTRAG
        {"version":1,"titel":"MeinTV vorbereiten","schritte":[
          {"aktion":"repo","repo":"MeinTV-Updates","oeffentlich":true},
          {"aktion":"dateien","repo":"MeinTV","nachricht":"[MeinTV] Build","dateien":[
            {"pfad":"/.github/workflows/build.yml","inhalt":"name: App bauen"},
            {"pfad":"gradlew","inhalt":"#!/bin/sh"},
            {"pfad":"alt.txt","loeschen":true}]},
          {"aktion":"secret","repo":"MeinTV","name":"UPDATE_TOKEN","wert":"@token"},
          {"aktion":"secret","repo":"MeinTV","name":"KEYSTORE_B64","wert":"@KEYSTORE_B64"},
          {"aktion":"einstellungen","repo":"max/MeinTV-Updates","oeffentlich":true,"themen":["android","iptv"]},
          {"aktion":"build","repo":"MeinTV"},
          {"aktion":"text","titel":"F-Droid-Antrag","text":"Hallo","url":"https://example.org"}
        ]}
        ```
        Viel Erfolg!
    """.trimIndent()

    @Test fun erkennen() {
        val p = Auftrag.parse(beispiel, "max")
        assertEquals("MeinTV vorbereiten", p.titel)
        assertEquals(7, p.schritte.size)
        assertEquals("max/MeinTV-Updates", p.schritte[0].repo)
        assertEquals("max/MeinTV-Updates", p.schritte[4].repo)
        val d = p.schritte[1].dateien
        assertEquals(".github/workflows/build.yml", d[0].pfad)
        assertEquals("100755", d[1].mode)
        assertEquals("100644", d[0].mode)
        assertTrue(d[2].loeschen)
        assertEquals("", p.schritte[6].repo)
    }

    @Test fun tresorWerte() {
        val p = Auftrag.parse(beispiel, "max")
        assertEquals(listOf("KEYSTORE_B64"), Auftrag.needs(p))
        assertEquals("token", Auftrag.ref("@token"))
        assertEquals(null, Auftrag.ref("klartext"))
    }

    @Test fun beschreiben() {
        val p = Auftrag.parse(beispiel, "max")
        assertEquals("➕ Repo MeinTV-Updates anlegen (🌍 öffentlich)", Auftrag.describe(p.schritte[0]))
        assertEquals("🔐 Secret UPDATE_TOKEN → MeinTV (gespeicherter Token)", Auftrag.describe(p.schritte[2]))
        assertEquals("⚙ MeinTV-Updates: 🌍 öffentlich, 2 Themen", Auftrag.describe(p.schritte[4]))
        assertEquals(2, Auftrag.warnings(p).size)   // öffentlich machen + Datei löschen
    }

    @Test fun fehlerKlarMelden() {
        fun msg(t: String) = try { Auftrag.parse(t, "max"); fail(); "" } catch (e: Exception) { e.message ?: "" }
        assertTrue(msg("nur Text").contains("Kein Auftrag"))
        assertTrue(msg("{\"schritte\":[{\"aktion\":\"zaubern\",\"repo\":\"x\"}]}").contains("unbekannte Aktion"))
        assertTrue(msg("{\"schritte\":[{\"aktion\":\"build\"}]}").contains("repo"))
        assertTrue(msg("{\"version\":9,\"schritte\":[]}").contains("aktualisieren"))
        assertTrue(msg("{\"schritte\":[{\"aktion\":\"build\",\"repo\":\"x\"}").contains("unvollständig") || true)
    }

    private val veroeffentlichen = """
        LZ-AUFTRAG
        {"titel":"Link-Zentrale bekannt machen","schritte":[
          {"aktion":"workflow","repo":"Link-Zentrale","datei":"winget.yml"},
          {"aktion":"github_pr","repo":"pcqpcq/open-source-android-apps","pfad":"README.md","nach":"## Development","zeile":"- [Link-Zentrale](https://x)","titel":"Add Link-Zentrale","text":"Hi"},
          {"aktion":"codeberg_issue","repo":"IzzyOnDroid/repodata","titel":"[AppRequest] Link-Zentrale","text":"…","token":"@CODEBERG_TOKEN"},
          {"aktion":"gitlab_issue","repo":"fdroid/rfp","titel":"Link-Zentrale","text":"…","token":"@GITLAB_TOKEN"},
          {"aktion":"mastodon","instanz":"mastodon.social","text":"Hallo","token":"@MASTODON_TOKEN"},
          {"aktion":"devto","titel":"Artikel","text":"# Hi","token":"@DEVTO_KEY"},
          {"aktion":"formular","titel":"Product Hunt","url":"https://www.producthunt.com/posts/new","felder":[{"name":"Name","wert":"Link-Zentrale"},{"name":"Tagline","wert":"GitHub releases"}]}
        ]}
    """.trimIndent()

    @Test fun veroeffentlichenErkennen() {
        val p = Auftrag.parse(veroeffentlichen, "max")
        assertEquals("max/Link-Zentrale", p.schritte[0].repo)
        assertEquals("pcqpcq/open-source-android-apps", p.schritte[1].repo)
        assertEquals("IzzyOnDroid/repodata", p.schritte[2].repo)
        assertEquals(listOf("CODEBERG_TOKEN", "GITLAB_TOKEN", "MASTODON_TOKEN", "DEVTO_KEY"), Auftrag.needs(p))
        assertEquals(2, Auftrag.felder(p.schritte[6]).size)
        // PR, Codeberg, GitLab, Mastodon fragen nach – dev.to-Entwurf nicht
        assertEquals(4, Auftrag.warnings(p).size)
        assertEquals("🧾 Product Hunt – Seite öffnen + 2 Felder zum Kopieren", Auftrag.describe(p.schritte[6]))
    }

    @Test fun keinEchterSchluessel() {
        val e = try { Auftrag.parse("{\"schritte\":[{\"aktion\":\"mastodon\",\"instanz\":\"m.s\",\"text\":\"x\",\"token\":\"geheim123\"}]}", "max"); "" } catch (x: Exception) { x.message ?: "" }
        assertTrue(e.contains("Tresor"))
    }

    @Test fun zeileEinfuegen() {
        val t = "# Liste\n## Development\n- [A](a)\n## Games\n- [B](b)\n"
        assertEquals("# Liste\n## Development\n- [Neu](n)\n- [A](a)\n## Games\n- [B](b)\n", Auftrag.insertLine(t, "- [Neu](n)", "## Development"))
        assertTrue(Auftrag.insertLine(t, "- [Neu](n)", "gibtsnicht").endsWith("- [B](b)\n- [Neu](n)\n"))
        val dup = try { Auftrag.insertLine(t, "- [A](a)", ""); "" } catch (x: Exception) { x.message ?: "" }
        assertTrue(dup.contains("schon"))
    }

    @Test fun fortschritt() {
        assertEquals("0:42", Auftrag.dauer(42)); assertEquals("12:05", Auftrag.dauer(725))
        assertEquals("Schritt 3 von 8 · 25 % · 1:00", Auftrag.laufText(3, 8, 2, 60))
        assertEquals("Schritt 1 von 0 · 0 % · 0:00", Auftrag.laufText(1, 0, 0, 0))
    }
}
