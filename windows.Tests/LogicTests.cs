using LinkZentrale;
using Xunit;

/// <summary>Läuft bei jedem Build – schlägt ein Test fehl, wird nichts veröffentlicht</summary>
public class LogicTests
{
    [Theory]
    [InlineData("HandyPutz.apk", "HandyPutz")]
    [InlineData("HandyPutz-1.4.apk", "HandyPutz")]
    [InlineData("WunschFinder_v2.apk", "WunschFinder")]
    [InlineData("Link-Zentrale.exe", "Link-Zentrale")]
    public void ProjektnameAusDatei(string file, string expected) => Assert.Equal(expected, Logic.ProjectOf(file));

    [Fact] public void Sterne() { Assert.Equal(4, Logic.Stars("[⭐ Bewertung ★★★★☆] super")); Assert.Equal(0, Logic.Stars("[🐞 Fehler]")); }

    [Fact]
    public void Art()
    {
        Assert.Equal("⭐", Logic.Kind("[⭐ Bewertung ★★★★★] toll"));
        Assert.Equal("💡", Logic.Kind("[💡 Vorschlag] mehr"));
        Assert.Equal("🐞", Logic.Kind("[🐞 Absturz] x"));
        Assert.Equal("💬", Logic.Kind("Frage"));
    }

    [Fact]
    public void Trennen()
    {
        Assert.True(Logic.Belongs("Link-Zentrale", "Link-Zentrale: [⭐ Bewertung]"));
        Assert.False(Logic.Belongs("HandyPutz", "Link-Zentrale: [⭐ Bewertung]"));
        Assert.True(Logic.Belongs(null, "x"));
    }

    [Fact] public void QuellRepo() => Assert.Equal("max/WunschFinder", Logic.SrcRepo("max/WunschFinder-Updates"));
    [Fact] public void Versionsnummer() { Assert.Equal(21, Logic.TagCode("v1.21")); Assert.Equal(20, Logic.TagCode("link-v1.20")); Assert.Null(Logic.TagCode("link-zentrale")); }
}

public class MoreTests
{
    [Fact] public void Hinweis() => Assert.Equal("Gesendet mit Link-Zentrale: https://github.com/max/Link-Zentrale-Updates", Logic.PromoLine("max/Link-Zentrale-Updates"));
    [Fact] public void Themen() => Assert.Equal(new[] { "android", "github-tools" }, Logic.Topics("Android, GitHub Tools, android,"));
}

public class AuftragTests
{
    const string Beispiel = """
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
        """;

    [Fact]
    public void Erkennen()
    {
        var p = Auftrag.Parse(Beispiel, "max");
        Assert.Equal("MeinTV vorbereiten", p.Titel);
        Assert.Equal(7, p.Schritte.Count);
        Assert.Equal("max/MeinTV-Updates", p.Schritte[0].Repo);
        Assert.Equal("max/MeinTV-Updates", p.Schritte[4].Repo);
        var d = p.Schritte[1].Dateien;
        Assert.Equal(".github/workflows/build.yml", d[0].Pfad);
        Assert.Equal("100755", d[1].Mode);
        Assert.True(d[2].Loeschen);
        Assert.Equal("", p.Schritte[6].Repo);
    }

    [Fact]
    public void Beschreiben()
    {
        var p = Auftrag.Parse(Beispiel, "max");
        Assert.Equal(new[] { "KEYSTORE_B64" }, Auftrag.Needs(p));
        Assert.Equal("➕ Repo MeinTV-Updates anlegen (🌍 öffentlich)", Auftrag.Describe(p.Schritte[0]));
        Assert.Equal("🔐 Secret UPDATE_TOKEN → MeinTV (gespeicherter Token)", Auftrag.Describe(p.Schritte[2]));
        Assert.Equal("⚙ MeinTV-Updates: 🌍 öffentlich, 2 Themen", Auftrag.Describe(p.Schritte[4]));
        Assert.Equal(2, Auftrag.Warnings(p).Count);
    }

    [Theory]
    [InlineData("nur Text", "Kein Auftrag")]
    [InlineData("{\"schritte\":[{\"aktion\":\"zaubern\",\"repo\":\"x\"}]}", "unbekannte Aktion")]
    [InlineData("{\"schritte\":[{\"aktion\":\"build\"}]}", "repo")]
    [InlineData("{\"version\":9,\"schritte\":[]}", "aktualisieren")]
    public void FehlerKlar(string t, string teil) => Assert.Contains(teil, Assert.ThrowsAny<Exception>(() => Auftrag.Parse(t, "max")).Message);
}

public class VeroeffentlichenTests
{
    const string V = """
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
        """;

    [Fact]
    public void Erkennen()
    {
        var p = Auftrag.Parse(V, "max");
        Assert.Equal("max/Link-Zentrale", p.Schritte[0].Repo);
        Assert.Equal("pcqpcq/open-source-android-apps", p.Schritte[1].Repo);
        Assert.Equal("IzzyOnDroid/repodata", p.Schritte[2].Repo);
        Assert.Equal(new[] { "CODEBERG_TOKEN", "GITLAB_TOKEN", "MASTODON_TOKEN", "DEVTO_KEY" }, Auftrag.Needs(p));
        Assert.Equal(2, Auftrag.Felder(p.Schritte[6]).Count);
        Assert.Equal(4, Auftrag.Warnings(p).Count);
        Assert.Equal("🧾 Product Hunt – Seite öffnen + 2 Felder zum Kopieren", Auftrag.Describe(p.Schritte[6]));
    }

    [Fact]
    public void KeinEchterSchluessel() =>
        Assert.Contains("Tresor", Assert.ThrowsAny<Exception>(() => Auftrag.Parse("{\"schritte\":[{\"aktion\":\"mastodon\",\"instanz\":\"m.s\",\"text\":\"x\",\"token\":\"geheim123\"}]}", "max")).Message);

    [Fact]
    public void ZeileEinfuegen()
    {
        var t = "# Liste\n## Development\n- [A](a)\n## Games\n- [B](b)\n";
        Assert.Equal("# Liste\n## Development\n- [Neu](n)\n- [A](a)\n## Games\n- [B](b)\n", Auftrag.InsertLine(t, "- [Neu](n)", "## Development"));
        Assert.EndsWith("- [B](b)\n- [Neu](n)\n", Auftrag.InsertLine(t, "- [Neu](n)", "gibtsnicht"));
        Assert.Contains("schon", Assert.ThrowsAny<Exception>(() => Auftrag.InsertLine(t, "- [A](a)", "")).Message);
    }
}

public class PflegeTests
{
    [Fact]
    public void ProjekteUndAmpel()
    {
        Assert.Equal(new[] { "bankvergleich", "MeinTV" }, Pflege.Projekte(new[] { "MeinTV", "MeinTV-Updates", "bankvergleich", "bankvergleich-Updates" }));
        Assert.Equal("✅", Pflege.Ampel(new() { new Punkt("a", true) }));
        Assert.Equal("⚠️", Pflege.Ampel(new() { new Punkt("a", true), new Punkt("b", false, Pflicht: false) }));
        Assert.Equal("❌", Pflege.Ampel(new() { new Punkt("a", false) }));
        var t = Pflege.ReparaturText("max", "MeinTV", new() { new Punkt("Secret UPDATE_TOKEN fehlt", false), new Punkt("Build ok", true) });
        Assert.True(t.Contains("MeinTV") && t.Contains("UPDATE_TOKEN") && !t.Contains("Build ok"));
    }

    [Fact]
    public void Fortsetzen()
    {
        Assert.True(Pflege.IstSperre("Repo anlegen: GitHub-Sperre – zu viele …"));
        Assert.False(Pflege.IstSperre("Token ungültig"));
        Assert.Equal(2, Pflege.FehlerSchritt(new() { "1/5 ✅ a", "2/5 ✅ b", "❌ 3/5 Repo x: kaputt" }));
        Assert.Null(Pflege.FehlerSchritt(new() { "1/1 ✅" }));
        var p = Auftrag.Parse("{\"schritte\":[{\"aktion\":\"build\",\"repo\":\"a\"},{\"aktion\":\"build\",\"repo\":\"b\"},{\"aktion\":\"build\",\"repo\":\"c\"}]}", "max");
        Assert.Equal(new[] { "max/b", "max/c" }, Auftrag.Ab(p, 1).Schritte.Select(s => s.Repo));
    }

    [Fact]
    public void Liste()
    {
        var p = Auftrag.Parse("""{"titel":"MeinTV: Tag 1","schritte":[{"aktion":"github_pr","repo":"x/awesome","pfad":"R.md","zeile":"- a","titel":"Add"},{"aktion":"formular","titel":"Uptodown","url":"https://developers.uptodown.com"},{"aktion":"workflow","repo":"MeinTV","datei":"winget.yml"},{"aktion":"build","repo":"MeinTV"}]}""", "max");
        var e0 = Pflege.EintragFuer(p.Schritte[0], p.Titel, "✅ Pull-Request erstellt: https://github.com/x/awesome/pull/7", "2026-12-01")!;
        Assert.Equal("MeinTV", e0.App); Assert.Equal("ok", e0.Status); Assert.Equal("https://github.com/x/awesome/pull/7", e0.Link);
        var e1 = Pflege.EintragFuer(p.Schritte[1], p.Titel, "🧾 Uptodown", "d")!;
        Assert.Equal("offen", e1.Status); Assert.Equal("https://developers.uptodown.com", e1.Link);
        Assert.Equal("winget", Pflege.EintragFuer(p.Schritte[2], p.Titel, "🚀", "d")!.Ziel);
        Assert.Null(Pflege.EintragFuer(p.Schritte[3], p.Titel, "🚀", "d"));
        var l = Pflege.Merken(new(), e1); l = Pflege.Merken(l, e1 with { Status = "ok" });
        Assert.Single(l); Assert.Equal("ok", l[0].Status);
    }

    [Fact]
    public void Kommentare()
    {
        Assert.Equal("https://hacker-news.firebaseio.com/v0/item/42.json", Pflege.KommentarQuelle("https://news.ycombinator.com/item?id=42")!.Value.Url);
        Assert.Equal("https://www.reddit.com/r/androidapps/comments/abc/.json", Pflege.KommentarQuelle("https://www.reddit.com/r/androidapps/comments/abc/my_app/")!.Value.Url);
        Assert.Equal("https://api.github.com/repos/x/y/issues/5", Pflege.KommentarQuelle("https://github.com/x/y/pull/5")!.Value.Url);
        Assert.Null(Pflege.KommentarQuelle("https://developers.uptodown.com"));
        Assert.Equal(7, Pflege.KommentarZahl("hn", "{\"descendants\":7}"));
        Assert.Equal(3, Pflege.KommentarZahl("reddit", "[{\"data\":{\"children\":[{\"data\":{\"num_comments\":3}}]}}]"));
        Assert.Equal(-1, Pflege.KommentarZahl("hn", "kaputt"));
    }

    [Fact]
    public void BuildFehler()
    {
        var log = "2026-12-01T10:00:00.1Z > Task :app:compileReleaseKotlin\n2026-12-01T10:00:01.2Z e: file:///x/Main.kt:12:5 Unresolved reference: foo\n" +
            "2026-12-01T10:00:02.0Z warning: something deprecated\n2026-12-01T10:00:03.0Z * What went wrong:\n2026-12-01T10:00:03.1Z Execution failed for task ':app:compileReleaseKotlin'.\n" +
            "2026-12-01T10:00:04.0Z ##[error]Process completed with exit code 1.";
        var z = Pflege.FehlerZeilen(log);
        Assert.Contains(z, x => x.StartsWith("e: file:///x/Main.kt:12:5"));
        Assert.Contains("Execution failed for task ':app:compileReleaseKotlin'.", z);
        Assert.DoesNotContain(z, x => x.Contains("warning"));
    }

    [Fact]
    public void NeueApp()
    {
        Assert.Equal("io.github.tinoknopprgb.meintv", Pflege.Paket("tinoknopp-rgb", "MeinTV"));
        Assert.True(Pflege.GueltigerName("Mein-TV2")); Assert.False(Pflege.GueltigerName("2x")); Assert.False(Pflege.GueltigerName("A-Updates"));
        var p = Auftrag.Parse(Pflege.NeueApp("max", "Wetter", "android", false, "Zeigt das Wetter",
            new() { ["app/src/main/java/{{PAKETPFAD}}/MainActivity.java"] = "package {{PAKET}}; // {{APP}}" }), "max");
        Assert.Equal("Wetter: neue App anlegen", p.Titel);
        Assert.Equal("max/Wetter-Updates", p.Schritte[1].Repo);
        var code = p.Schritte[^1];
        Assert.Equal("app/src/main/java/io/github/max/wetter/MainActivity.java", code.Dateien[0].Pfad);
        Assert.Equal("package io.github.max.wetter; // Wetter", code.Dateien[0].Inhalt);
        Assert.Equal(new[] { "FEEDBACK_TOKEN", "KEYSTORE_B64", "KEYSTORE_PASS" }, Auftrag.Needs(p));
        Assert.Equal(new[] { "FEEDBACK_TOKEN" }, Auftrag.Needs(Auftrag.Parse(Pflege.NeueApp("max", "Tool", "windows", true, "", new() { ["a.txt"] = "" }), "max")));
    }

    [Fact]
    public async Task Laden()
    {
        var p = Auftrag.Parse("{\"schritte\":[{\"aktion\":\"laden\",\"repo\":\"MeinTV\",\"pfad\":\"auftraege/tag2.txt\"},{\"aktion\":\"build\",\"repo\":\"MeinTV\"}]}", "max");
        var x = await Auftrag.Expand(p, "max", (r, f) => Task.FromResult("LZ-AUFTRAG {\"schritte\":[{\"aktion\":\"ordner\",\"repo\":\"MeinTV\",\"pfad\":\"docs\"}]}"));
        Assert.Equal(new[] { "ordner", "build" }, x.Schritte.Select(s => s.Aktion));
        Assert.Contains("eigenen", Assert.ThrowsAny<Exception>(() => Auftrag.Parse("{\"schritte\":[{\"aktion\":\"laden\",\"repo\":\"boese/x\",\"pfad\":\"a\"}]}", "max")).Message);
    }

    [Fact] public void Fortschritt()
    {
        Assert.Equal("0:42", Auftrag.Dauer(42)); Assert.Equal("12:05", Auftrag.Dauer(725));
        Assert.Equal("Schritt 3 von 8 · 25 % · 1:00", Auftrag.LaufText(3, 8, 2, 60));
        Assert.Equal("Schritt 1 von 0 · 0 % · 0:00", Auftrag.LaufText(1, 0, 0, 0));
    }

    [Fact] public void Verschluesselung()
    {
        var key = new byte[32]; key[0] = 7;
        var daten = System.Text.Encoding.UTF8.GetBytes("ghp_geheim");
        byte[] Kaputt(byte[] d, bool zu) => throw new System.Security.Cryptography.CryptographicException("Zugriff verweigert");
        byte[] Spiegel(byte[] d, bool zu) => d.Reverse().ToArray();
        // DPAPI verweigert → Ersatzschlüssel, trotzdem lesbar
        var f = Schutz.Zu(daten, Kaputt, () => key);
        Assert.Equal(2, f[2]);
        Assert.Equal(daten, Schutz.Auf(f, Kaputt, () => key));
        // DPAPI geht → Kopf 1
        var g = Schutz.Zu(daten, Spiegel, () => key);
        Assert.Equal(1, g[2]); Assert.Equal(daten, Schutz.Auf(g, Spiegel, () => key));
        // alte Datei ohne Kopf
        Assert.Equal(daten, Schutz.Auf(daten.Reverse().ToArray(), Spiegel, () => key));
        // falscher Schlüssel fällt auf
        Assert.ThrowsAny<Exception>(() => Schutz.Auf(f, Kaputt, () => new byte[32]));
    }
}
