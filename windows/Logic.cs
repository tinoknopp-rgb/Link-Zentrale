using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LinkZentrale;

/// <summary>Reine Logik ohne Oberfläche – wird mit Tests geprüft (windows.Tests)</summary>
public static class Logic
{
    /// <summary>„HandyPutz-1.4.apk“ → „HandyPutz“</summary>
    public static string ProjectOf(string file) => Regex.Replace(Path.GetFileNameWithoutExtension(file), @"[-_ ]?v?\d+(\.\d+)*$", "");

    public static int Stars(string t) => t.Count(ch => ch == '★');

    public static string Kind(string t) =>
        t.Contains("Bewertung", StringComparison.OrdinalIgnoreCase) || t.Contains('★') || t.Contains("⭐") ? "⭐" :
        t.Contains("Vorschlag", StringComparison.OrdinalIgnoreCase) || t.Contains("💡") ? "💡" :
        t.Contains("Fehler", StringComparison.OrdinalIgnoreCase) || t.Contains("Absturz", StringComparison.OrdinalIgnoreCase) || t.Contains("🐞") ? "🐞" : "💬";

    /// <summary>Alte Link-Zentrale-Einträge liegen im HandyPutz-Repo → nach Titel trennen</summary>
    public static bool Belongs(string? project, string title) =>
        project == null || (project == "Link-Zentrale" ? title.StartsWith("Link-Zentrale") : !title.StartsWith("Link-Zentrale"));

    /// <summary>„max/WunschFinder-Updates“ → „max/WunschFinder“ (dort laufen die Builds)</summary>
    public static string SrcRepo(string repo) => repo.EndsWith("-Updates") ? repo[..^8] : repo;

    /// <summary>Kleiner Hinweis unter Tester-Nachrichten</summary>
    public static string PromoLine(string appRepo) => $"Gesendet mit Link-Zentrale: https://github.com/{appRepo}";

    /// <summary>„android, GitHub Tools“ → ["android", "github-tools"]</summary>
    public static List<string> Topics(string s) =>
        s.Split(',').Select(t => t.Trim().ToLowerInvariant().Replace(' ', '-')).Where(t => t != "").Distinct().ToList();

    /// <summary>Versionsnummer aus Tag „v1.21“ / „link-v1.21“ → 21</summary>
    public static int? TagCode(string tag) { var m = Regex.Match(tag, @"(\d+)$"); return m.Success ? int.Parse(m.Groups[1].Value) : null; }
}

// ======================= Verschlüsselung mit Ersatzweg =======================
/// <summary>
/// Token/Tresor verschlüsseln. Erst Windows-Schutz (DPAPI); geht der nicht („Zugriff verweigert“, z. B. durch Virenschutz
/// oder Profil-Probleme), dann AES-GCM mit eigenem Schlüssel im Benutzerordner. Alte Dateien (reines DPAPI) bleiben lesbar.
/// </summary>
public static class Schutz
{
    static readonly byte[] KopfDpapi = { (byte)'L', (byte)'Z', 1 }, KopfAes = { (byte)'L', (byte)'Z', 2 };

    /// <param name="dpapi">(Daten, verschlüsseln?) → Ergebnis; wirft bei Fehler</param>
    /// <param name="schluessel">liefert den 32-Byte-Ersatzschlüssel (wird beim ersten Mal angelegt)</param>
    public static byte[] Zu(byte[] daten, Func<byte[], bool, byte[]> dpapi, Func<byte[]> schluessel)
    {
        try { return [.. KopfDpapi, .. dpapi(daten, true)]; }
        catch { return [.. KopfAes, .. AesZu(schluessel(), daten)]; }
    }

    public static byte[] Auf(byte[] f, Func<byte[], bool, byte[]> dpapi, Func<byte[]> schluessel)
    {
        if (f.Length > 3 && f[0] == 'L' && f[1] == 'Z' && f[2] == 1) return dpapi(f[3..], false);
        if (f.Length > 3 && f[0] == 'L' && f[1] == 'Z' && f[2] == 2) return AesAuf(schluessel(), f[3..]);
        return dpapi(f, false);   // alte Datei ohne Kopf
    }

    public static byte[] AesZu(byte[] key, byte[] daten)
    {
        var nonce = System.Security.Cryptography.RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16]; var c = new byte[daten.Length];
        using var g = new System.Security.Cryptography.AesGcm(key, 16);
        g.Encrypt(nonce, daten, c, tag);
        return [.. nonce, .. tag, .. c];
    }

    public static byte[] AesAuf(byte[] key, byte[] f)
    {
        var p = new byte[f.Length - 28];
        using var g = new System.Security.Cryptography.AesGcm(key, 16);
        g.Decrypt(f[..12], f[28..], f[12..28], p);
        return p;
    }
}

// ======================= Auftrag von Claude =======================
// EIN Code-Block (LZ-AUFTRAG), den die App selbst auf die richtigen Masken verteilt. Format: AUFTRAG.md

public record Datei(string Pfad, string? Inhalt, string? Base64, bool Loeschen, string Mode);

public record Schritt(string Aktion, string Repo, JsonObject O)
{
    public string S(string k) => O[k] is JsonNode n ? n.ToString() : "";
    public bool? B(string k) => O[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
    public bool Has(string k) => O.ContainsKey(k);
    public List<Datei> Dateien => O["dateien"] is JsonArray a
        ? a.Select(x => x as JsonObject).Where(x => x != null).Select(d =>
        {
            var p = (d!["pfad"]?.ToString() ?? "").Trim().Trim('/');
            var exec = d["ausfuehrbar"] is JsonValue ev && ev.TryGetValue<bool>(out var eb) && eb;
            var del = d["loeschen"] is JsonValue dv && dv.TryGetValue<bool>(out var db) && db;
            return new Datei(p, d.ContainsKey("inhalt") ? d["inhalt"]?.ToString() ?? "" : null, d.ContainsKey("base64") ? d["base64"]?.ToString() : null, del, Auftrag.Mode(p, exec));
        }).ToList()
        : new();
}

public record Plan(string Titel, List<Schritt> Schritte);

public static class Auftrag
{
    public const string MARKE = "LZ-AUFTRAG";
    public const int VERSION = 1;
    public static readonly string[] AKTIONEN = { "repo", "dateien", "ordner", "secret", "einstellungen", "build", "neueste", "version_loeschen", "text",
        // Veröffentlichen auf anderen Seiten
        "laden", "workflow", "github_issue", "github_pr", "codeberg_issue", "gitlab_issue", "mastodon", "devto", "formular" };
    /// <summary>Schritte ohne eigenes Repo-Ziel des Kontos</summary>
    static readonly string[] OHNE_REPO = { "text", "formular", "mastodon", "devto", "codeberg_issue", "gitlab_issue" };
    /// <summary>Schritte, die etwas öffentlich auf fremden Seiten posten → vorher nachfragen</summary>
    public static readonly string[] OEFFENTLICH = { "github_issue", "github_pr", "codeberg_issue", "gitlab_issue", "mastodon", "devto" };

    /// <summary>Nimmt den ganzen kopierten Text (auch mit ``` oder Chat-Text drumherum)</summary>
    public static Plan Parse(string text, string owner)
    {
        int s = text.IndexOf('{'), e = text.LastIndexOf('}');
        if (s < 0 || e <= s) throw new Exception("Kein Auftrag gefunden – bitte den ganzen Code-Block von Claude kopieren");
        JsonObject o;
        try { o = JsonNode.Parse(text[s..(e + 1)]) as JsonObject ?? throw new Exception(); }
        catch { throw new Exception("Auftrag unvollständig kopiert – bitte den Code-Block nochmal ganz kopieren"); }
        if (o["version"] is JsonValue vv && vv.TryGetValue<int>(out var ver) && ver > VERSION) throw new Exception("Auftrag ist neuer als diese App – erst Link-Zentrale aktualisieren");
        if (o["schritte"] is not JsonArray arr) throw new Exception("Auftrag ohne „schritte“");
        var list = new List<Schritt>();
        for (int i = 0; i < arr.Count; i++)
        {
            if (arr[i] is not JsonObject st) throw new Exception($"Schritt {i + 1} ist kein Objekt");
            var a = (st["aktion"]?.ToString() ?? "").Trim().ToLowerInvariant();
            if (!AKTIONEN.Contains(a)) throw new Exception($"Schritt {i + 1}: unbekannte Aktion „{a}“ – erst Link-Zentrale aktualisieren");
            var r = (st["repo"]?.ToString() ?? "").Trim();
            if (!OHNE_REPO.Contains(a) && r == "") throw new Exception($"Schritt {i + 1} ({a}): „repo“ fehlt");
            if (r != "" && owner == "" && !r.Contains('/')) throw new Exception("Erst Konto eintragen (👤 Konto)");
            // Codeberg/GitLab-Ziele bleiben wie angegeben (fremde Seite), GitHub-Repos bekommen das Konto
            var step = new Schritt(a, r == "" || a is "codeberg_issue" or "gitlab_issue" ? r : FullRepo(owner, r), st);
            switch (a)
            {
                case "dateien": if (step.Dateien.Count == 0 || step.Dateien.Any(d => d.Pfad == "")) throw new Exception($"Schritt {i + 1}: Dateien ohne Pfad"); break;
                case "secret": if (step.S("name") == "" || step.S("wert") == "") throw new Exception($"Schritt {i + 1}: Secret ohne Name/Wert"); break;
                case "ordner": if (step.S("pfad") == "") throw new Exception($"Schritt {i + 1}: Ordner ohne Pfad"); break;
                case "neueste": case "version_loeschen": if (step.S("tag") == "") throw new Exception($"Schritt {i + 1}: „tag“ fehlt"); break;
                case "workflow": if (step.S("datei") == "") throw new Exception($"Schritt {i + 1}: „datei“ (Workflow) fehlt"); break;
                case "laden": if (step.S("pfad") == "" || !step.Repo.StartsWith(owner + "/", StringComparison.OrdinalIgnoreCase))
                    throw new Exception($"Schritt {i + 1}: Auftrag-Datei nur aus deinen eigenen Repos (repo + pfad)"); break;
                case "github_issue": case "codeberg_issue": case "gitlab_issue": case "devto":
                    if (step.S("titel") == "") throw new Exception($"Schritt {i + 1}: „titel“ fehlt"); break;
                case "github_pr":
                    if (step.S("pfad") == "" || step.S("zeile") == "" || step.S("titel") == "") throw new Exception($"Schritt {i + 1}: Pull-Request braucht „pfad“, „zeile“ und „titel“"); break;
                case "mastodon": if (step.S("instanz") == "" || step.S("text") == "") throw new Exception($"Schritt {i + 1}: Mastodon braucht „instanz“ und „text“"); break;
            }
            if (a is "codeberg_issue" or "gitlab_issue" or "mastodon" or "devto" && Ref(step.S("token")) == null)
                throw new Exception($"Schritt {i + 1}: „token“ muss ein Tresor-Name sein, z. B. \"@CODEBERG_TOKEN\" – nie der echte Schlüssel");
            list.Add(step);
        }
        if (list.Count == 0) throw new Exception("Auftrag hat keine Schritte");
        var titel = o["titel"]?.ToString() ?? "";
        return new Plan(titel == "" ? "Auftrag" : titel, list);
    }

    /// <summary>„MeinTV“ → „konto/MeinTV“, „x/y“ bleibt</summary>
    public static string FullRepo(string owner, string r)
    {
        var t = r.Replace("https://github.com/", "").Trim().Trim('/');
        return t.Contains('/') ? t : $"{owner}/{t}";
    }

    public static string Short(string full) => full.Contains('/') ? full[(full.IndexOf('/') + 1)..] : full;

    /// <summary>gradlew / *.sh brauchen das Ausführ-Recht</summary>
    public static string Mode(string path, bool exec) => exec || path.Split('/').Last() == "gradlew" || path.EndsWith(".sh") ? "100755" : "100644";

    /// <summary>„@token“ = gespeicherter Token, „@NAME“ = Wert aus dem Tresor, sonst der Wert selbst</summary>
    public static string? Ref(string wert) => wert.StartsWith("@") ? wert[1..] : null;

    public static List<string> Needs(Plan p) => p.Schritte.SelectMany(s => new[] { s.S("wert"), s.S("token") }).Select(Ref)
        .Where(n => !string.IsNullOrEmpty(n) && !n.Equals("token", StringComparison.OrdinalIgnoreCase)).Select(n => n!).Distinct().ToList();

    /// <summary>Zeile in eine Liste einfügen: nach der ersten Zeile, die „nach“ enthält – sonst ans Ende</summary>
    public static string InsertLine(string text, string line, string nach)
    {
        var ls = text.Split('\n').ToList();
        if (ls.Any(l => l.Trim() == line.Trim())) throw new Exception("Eintrag steht schon in der Datei");
        var i = nach == "" ? -1 : ls.FindIndex(l => l.Contains(nach));
        if (i >= 0) ls.Insert(i + 1, line);
        else { while (ls.Count > 0 && string.IsNullOrWhiteSpace(ls[^1])) ls.RemoveAt(ls.Count - 1); ls.Add(line); ls.Add(""); }
        return string.Join("\n", ls);
    }

    /// <summary>Felder eines Formular-Schritts: [{name, wert}]</summary>
    public static List<(string Name, string Wert)> Felder(Schritt s) => s.O["felder"] is JsonArray a
        ? a.OfType<JsonObject>().Select(f => (f["name"]?.ToString() ?? "", f["wert"]?.ToString() ?? "")).ToList() : new();

    public static string Describe(Schritt s)
    {
        var r = Short(s.Repo);
        switch (s.Aktion)
        {
            case "repo": return $"➕ Repo {r} anlegen (" + (s.B("oeffentlich") == true ? "🌍 öffentlich" : "🔒 privat") + ")";
            case "dateien":
                var d = s.Dateien;
                return $"📄 {d.Count} Datei(en) → {r}: " + string.Join(", ", d.Take(3).Select(x => (x.Loeschen ? "🗑 " : "") + x.Pfad)) + (d.Count > 3 ? $" … (+{d.Count - 3})" : "");
            case "ordner": return $"📂 Ordner {s.S("pfad")} in {r}";
            case "secret":
                var rf = Ref(s.S("wert"));
                return $"🔐 Secret {s.S("name")} → {r}" + (rf == null ? "" : rf.Equals("token", StringComparison.OrdinalIgnoreCase) ? " (gespeicherter Token)" : $" (aus Tresor: {rf})");
            case "einstellungen":
                var parts = new List<string>();
                if (s.B("oeffentlich") is bool pub) parts.Add(pub ? "🌍 öffentlich" : "🔒 privat");
                if (s.Has("beschreibung")) parts.Add("Beschreibung");
                if (s.O["themen"] is JsonArray th) parts.Add($"{th.Count} Themen");
                if (s.Has("webseite")) parts.Add("Webseite");
                return $"⚙ {r}: " + string.Join(", ", parts);
            case "build": return $"🚀 Build in {r} starten";
            case "neueste": return $"⭐ {s.S("tag")} in {r} als neueste Version";
            case "version_loeschen": return $"🗑 Version {s.S("tag")} in {r} löschen";
            case "text": var t = s.S("titel"); return "📝 " + (t == "" ? "Text zum Kopieren" : t);
            case "formular": var ft = s.S("titel"); return "🧾 " + (ft == "" ? "Formular" : ft) + $" – Seite öffnen + {Felder(s).Count} Felder zum Kopieren";
            case "workflow": return $"⚙️ Workflow {s.S("datei")} in {r} starten";
            case "laden": return $"📥 Auftrag laden: {r}/{s.S("pfad")}";
            case "github_issue": return $"🐙 Eintrag in {s.Repo}: {s.S("titel")}";
            case "github_pr": return $"🔀 Pull-Request an {s.Repo} ({s.S("pfad")}): {s.S("titel")}";
            case "codeberg_issue": return $"🏔 Codeberg-Eintrag in {s.Repo}: {s.S("titel")}";
            case "gitlab_issue": return $"🦊 GitLab-Eintrag in {s.Repo}: {s.S("titel")}";
            case "mastodon": return $"🐘 Mastodon-Beitrag auf {s.S("instanz")}";
            case "devto": return $"✍️ dev.to-Artikel: {s.S("titel")}" + (s.B("entwurf") != false ? " (Entwurf)" : "");
            default: return s.Aktion;
        }
    }

    /// <summary>Schritte, die man nicht einfach rückgängig machen kann → extra nachfragen</summary>
    /// <summary>Ersetzt „laden“-Schritte durch die Schritte der geladenen Datei (nur eine Ebene tief)</summary>
    public static async Task<Plan> Expand(Plan p, string owner, Func<string, string, Task<string>> fetch)
    {
        if (!p.Schritte.Any(s => s.Aktion == "laden")) return p;
        var outL = new List<Schritt>();
        foreach (var s in p.Schritte)
        {
            if (s.Aktion != "laden") { outL.Add(s); continue; }
            var sub = Parse(await fetch(s.Repo, s.S("pfad")), owner);
            if (sub.Schritte.Any(x => x.Aktion == "laden")) throw new Exception("Eine geladene Auftrag-Datei darf nicht weiter laden");
            outL.AddRange(sub.Schritte);
        }
        return new Plan(p.Titel, outL);
    }

    /// <summary>Teil eines Auftrags ab Schritt i (0-basiert) – zum Fortsetzen nach einem Fehler</summary>
    public static Plan Ab(Plan p, int i) => new(p.Titel, p.Schritte.Skip(Math.Clamp(i, 0, p.Schritte.Count)).ToList());

    /// <summary>Dauer als „0:42“ / „12:05“</summary>
    public static string Dauer(long sek) => $"{sek / 60}:{sek % 60:00}";

    /// <summary>Fortschritt-Zeile während der Ausführung, z. B. „Schritt 3 von 8 · 25 % · 0:42“</summary>
    public static string LaufText(int nr, int gesamt, int fertig, long sek) =>
        $"Schritt {nr} von {gesamt} · {(gesamt == 0 ? 0 : fertig * 100 / gesamt)} % · {Dauer(sek)}";

    public static List<string> Warnings(Plan p) => p.Schritte.Where(s =>
        (OEFFENTLICH.Contains(s.Aktion) && !(s.Aktion == "devto" && s.B("entwurf") != false)) || s.Aktion == "version_loeschen" || (s.Aktion == "einstellungen" && s.B("oeffentlich") == true) ||
        (s.Aktion == "dateien" && s.Dateien.Any(d => d.Loeschen))).Select(Describe).ToList();
}

// ======================= Pflege: Projekt-Check, Fortsetzen, Veröffentlichen-Liste, Build-Fehler, Neue App =======================

public record Punkt(string Name, bool Ok, string Hinweis = "", bool Pflicht = true);

public record Eintrag(string App, string Ziel, string Status, string Datum, string Link, int Kommentare = -1)
{
    public string Key => $"{App}|{Ziel}";
}

public static class Pflege
{
    // ---- 1) Projekt-Check ----
    public static List<string> Projekte(IEnumerable<string> namen) =>
        namen.Where(n => !n.EndsWith("-Updates", StringComparison.OrdinalIgnoreCase)).Distinct().OrderBy(n => n.ToLowerInvariant()).ToList();

    public static string Ampel(List<Punkt> p) => p.Any(x => x.Pflicht && !x.Ok) ? "❌" : p.Any(x => !x.Ok) ? "⚠️" : "✅";

    public static string ReparaturText(string owner, string projekt, List<Punkt> p)
    {
        var fehlt = p.Where(x => !x.Ok).ToList();
        if (fehlt.Count == 0) return $"Projekt „{projekt}“ ist vollständig – nichts zu reparieren.";
        return $"Bitte gib mir einen LZ-AUFTRAG, der das Projekt „{projekt}“ (GitHub-Konto {owner}) für die Link-Zentrale vollständig macht. Der Projekt-Check meldet:\n" +
            string.Join("\n", fehlt.Select(x => "- " + x.Name + (x.Hinweis != "" ? $" ({x.Hinweis})" : ""))) +
            "\nSecrets bitte nur als @-Tresor-Namen (z. B. \"@KEYSTORE_B64\"). Update-, Bewertungs- und Fehlerbericht-Funktion müssen in der App sein.";
    }

    // ---- 3) Fortsetzen ----
    public static bool IstSperre(string? m) => m != null && (m.Contains("GitHub-Sperre") || m.Contains("rate limit", StringComparison.OrdinalIgnoreCase));

    public static int? FehlerSchritt(List<string> log)
    {
        var l = log.LastOrDefault(x => x.StartsWith("❌")); if (l == null) return null;
        var m = Regex.Match(l, @"❌\s*(\d+)/"); return m.Success ? int.Parse(m.Groups[1].Value) - 1 : null;
    }

    // ---- 5) Veröffentlichen-Liste ----
    public static List<Eintrag> Merken(List<Eintrag> l, Eintrag e) => l.Where(x => x.Key != e.Key).Append(e).ToList();

    public static string LinkAus(string t)
    {
        var m = Regex.Matches(t, @"https?://\S+"); return m.Count == 0 ? "" : m[^1].Value.TrimEnd('.', ')', ',');
    }

    public static string? Ziel(Schritt s) => s.Aktion switch
    {
        "github_pr" => "Liste " + s.Repo,
        "github_issue" => "GitHub " + s.Repo,
        "codeberg_issue" => s.Repo.Contains("IzzyOnDroid", StringComparison.OrdinalIgnoreCase) ? "IzzyOnDroid" : "Codeberg " + s.Repo,
        "gitlab_issue" => s.Repo.Contains("fdroid", StringComparison.OrdinalIgnoreCase) ? "F-Droid" : "GitLab " + s.Repo,
        "mastodon" => "Mastodon " + s.S("instanz"),
        "devto" => "dev.to",
        "workflow" => s.S("datei").Contains("winget", StringComparison.OrdinalIgnoreCase) ? "winget" : "Workflow " + s.S("datei"),
        "formular" => s.S("titel") == "" ? "Formular" : s.S("titel"),
        _ => null
    };

    public static string App(Schritt s, string planTitel)
    {
        if (s.S("app") != "") return s.S("app");
        var t = planTitel.Split(':')[0].Trim(); return t == "" ? "Allgemein" : t;
    }

    public static Eintrag? EintragFuer(Schritt s, string planTitel, string ergebnis, string datum)
    {
        var z = Ziel(s); if (z == null) return null;
        var offen = s.Aktion == "formular" || (s.Aktion == "devto" && s.B("entwurf") != false);
        var link = LinkAus(ergebnis); if (link == "") link = s.S("url");
        return new Eintrag(App(s, planTitel), z, offen ? "offen" : "ok", datum, link);
    }

    public static (string Art, string Url)? KommentarQuelle(string link)
    {
        var m = Regex.Match(link, @"news\.ycombinator\.com/item\?id=(\d+)");
        if (m.Success) return ("hn", $"https://hacker-news.firebaseio.com/v0/item/{m.Groups[1].Value}.json");
        m = Regex.Match(link, @"(https://(www\.|old\.)?reddit\.com/r/[^/]+/comments/[^/?#]+)");
        if (m.Success) return ("reddit", m.Groups[1].Value + "/.json");
        m = Regex.Match(link, @"github\.com/([^/]+/[^/]+)/(issues|pull)/(\d+)");
        if (m.Success) return ("github", $"https://api.github.com/repos/{m.Groups[1].Value}/issues/{m.Groups[3].Value}");
        m = Regex.Match(link, @"codeberg\.org/([^/]+/[^/]+)/(issues|pulls)/(\d+)");
        if (m.Success) return ("codeberg", $"https://codeberg.org/api/v1/repos/{m.Groups[1].Value}/issues/{m.Groups[3].Value}");
        m = Regex.Match(link, @"gitlab\.com/(.+?)/-/issues/(\d+)");
        if (m.Success) return ("gitlab", $"https://gitlab.com/api/v4/projects/{Uri.EscapeDataString(m.Groups[1].Value)}/issues/{m.Groups[2].Value}");
        return null;
    }

    public static int KommentarZahl(string art, string json)
    {
        try
        {
            var n = JsonNode.Parse(json)!;
            return art switch
            {
                "hn" => n["descendants"]?.GetValue<int>() ?? 0,
                "reddit" => n[0]!["data"]!["children"]![0]!["data"]!["num_comments"]!.GetValue<int>(),
                "gitlab" => n["user_notes_count"]?.GetValue<int>() ?? 0,
                _ => n["comments"]?.GetValue<int>() ?? 0
            };
        }
        catch { return -1; }
    }

    // ---- 6) Build-Fehler ----
    static readonly Regex Zeit = new(@"^\d{4}-\d\d-\d\dT[\d:.]+Z\s?");
    static readonly Regex Fehler = new(@"##\[error]|\berror\b|^e: |FAILED|Exception|What went wrong|BUILD FAILED|exit code [1-9]|error CS\d+|Unresolved reference", RegexOptions.IgnoreCase);

    public static List<string> FehlerZeilen(string log, int max = 40)
    {
        var ls = log.Split('\n').Select(l => Zeit.Replace(l.TrimEnd('\r'), "").TrimEnd()).ToList();
        var outL = new List<string>();
        void Add(string x) { x = x.Trim(); if (x != "" && !outL.Contains(x)) outL.Add(x); }
        for (int i = 0; i < ls.Count; i++)
        {
            var l = ls[i];
            if (!Fehler.IsMatch(l) || l.Contains("warning", StringComparison.OrdinalIgnoreCase)) continue;
            Add(l);
            if (l.Contains("What went wrong", StringComparison.OrdinalIgnoreCase)) foreach (var n in ls.Skip(i + 1).Take(3)) Add(n);
        }
        return outL.Skip(Math.Max(0, outL.Count - max)).ToList();
    }

    public static string FehlerText(string repo, string lauf, List<string> z) =>
        $"Build-Fehler in {repo} ({lauf}):\n```\n" + (z.Count == 0 ? "(keine Fehlerzeilen gefunden – bitte Protokoll ansehen)" : string.Join("\n", z)) +
        "\n```\nBitte reparieren und als LZ-AUFTRAG schicken.";

    // ---- 2) Neue App ----
    public static string Paket(string owner, string app)
    {
        static string Teil(string s) { var t = Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", ""); return t == "" || char.IsDigit(t[0]) ? "a" + t : t; }
        return $"io.github.{Teil(owner)}.{Teil(app)}";
    }

    public static bool GueltigerName(string app) => Regex.IsMatch(app, "^[A-Za-z][A-Za-z0-9-]{1,40}$") && !app.EndsWith("-Updates", StringComparison.OrdinalIgnoreCase);

    public static string Ersetze(string t, Dictionary<string, string> v) { foreach (var (k, w) in v) t = t.Replace("{{" + k + "}}", w); return t; }

    public static string NeueApp(string owner, string app, string typ, bool oeffentlich, string beschreibung, Dictionary<string, string> vorlage)
    {
        var pk = Paket(owner, app);
        var besch = beschreibung == "" ? app : beschreibung;
        var v = new Dictionary<string, string> { ["APP"] = app, ["PAKET"] = pk, ["PAKETPFAD"] = pk.Replace('.', '/'), ["KONTO"] = owner, ["BESCHREIBUNG"] = Regex.Replace(besch.Replace("\\", "\\\\").Replace("\"", "\\\""), @"\s+", " ") };   // sicher im Code-Text
        var dateien = new JsonArray();
        foreach (var (pfad, inhalt) in vorlage) dateien.Add(new JsonObject { ["pfad"] = Ersetze(pfad, v), ["inhalt"] = Ersetze(inhalt, v) });
        var datei = typ == "windows" ? app + ".exe" : app + ".apk";
        var readme = $"# {app}\n\n{besch}\n\n## ⬇ Download\n[{datei}](https://github.com/{owner}/{app}-Updates/releases/latest/download/{datei}) – immer die neueste Version.\n\n" +
            "Updates kommen automatisch über die App. Bewertungen und Fehlerberichte direkt aus der App (☰ Menü).\n";
        var lz = new JsonObject { ["beschreibung"] = besch, ["tester_text"] = "Bitte alles ausprobieren und über ⭐ Bewerten / 🐞 Fehler melden Rückmeldung geben.", ["links"] = new JsonArray() };
        JsonObject Sec(string n, string w) => new() { ["aktion"] = "secret", ["repo"] = app, ["name"] = n, ["wert"] = w };
        var s = new JsonArray
        {
            new JsonObject { ["aktion"] = "repo", ["repo"] = app, ["oeffentlich"] = oeffentlich, ["beschreibung"] = beschreibung },
            new JsonObject { ["aktion"] = "repo", ["repo"] = app + "-Updates", ["oeffentlich"] = true, ["beschreibung"] = "Updates für " + app },
            new JsonObject { ["aktion"] = "dateien", ["repo"] = app + "-Updates", ["nachricht"] = $"[{app}] Update-Repo eingerichtet", ["dateien"] = new JsonArray
                { new JsonObject { ["pfad"] = "README.md", ["inhalt"] = readme }, new JsonObject { ["pfad"] = "link-zentrale.json", ["inhalt"] = lz.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) } } },
            Sec("UPDATE_TOKEN", "@token"), Sec("FEEDBACK_TOKEN", "@FEEDBACK_TOKEN")
        };
        if (typ != "windows") { s.Add(Sec("KEYSTORE_B64", "@KEYSTORE_B64")); s.Add(Sec("KEYSTORE_PASS", "@KEYSTORE_PASS")); }
        // Code zuletzt: der Push startet den Build – dann sind die Secrets schon da
        s.Add(new JsonObject { ["aktion"] = "dateien", ["repo"] = app, ["nachricht"] = $"[{app}] Grundgerüst mit Update, Bewertung und Fehlerbericht", ["dateien"] = dateien });
        return Auftrag.MARKE + "\n" + new JsonObject { ["version"] = 1, ["titel"] = app + ": neue App anlegen", ["schritte"] = s }.ToJsonString();
    }
}
