using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LinkZentrale;

public record Ergebnis(string Projekt, List<Punkt> Punkte, long? RunId)
{
    public string Ampel => Pflege.Ampel(Punkte);
}

/// <summary>GitHub-Abfragen für Projekt-Check, Vorlagen, Build-Fehler, Kommentare</summary>
public static class PflegeApi
{
    static bool Ok(Gh.R r) => r.Code is >= 200 and < 300;

    static string Enc(string pfad) => string.Join("/", pfad.Trim('/').Split('/').Select(Uri.EscapeDataString));

    /// <summary>Text-Datei aus einem Repo (auch privat, mit Token)</summary>
    public static async Task<string> Datei(string full, string pfad)
    {
        var o = Gh.J(Gh.Need(await Gh.Call("GET", $"/repos/{full}/contents/{Enc(pfad)}"), $"Datei {pfad} lesen"));
        return Encoding.UTF8.GetString(Convert.FromBase64String(o["content"]!.ToString().Replace("\n", "")));
    }

    /// <summary>Alle Dateien einer Vorlage (vorlagen/&lt;typ&gt;/…) aus dem Link-Zentrale-Repo des eigenen Kontos</summary>
    public static async Task<Dictionary<string, string>> Vorlage(string typ)
    {
        var repo = Gh.UPDATE_REPO != "" ? Logic.SrcRepo(Gh.UPDATE_REPO) : $"{Gh.USER}/Link-Zentrale";
        var tree = Gh.J(Gh.Need(await Gh.Call("GET", $"/repos/{repo}/git/trees/HEAD?recursive=1"), "Vorlagen lesen"))["tree"]!.AsArray();
        var pre = $"vorlagen/{typ}/";
        var outD = new Dictionary<string, string>();
        foreach (var e in tree)
        {
            var path = e!["path"]!.ToString();
            if (e["type"]!.ToString() != "blob" || !path.StartsWith(pre)) continue;
            var b = Gh.J(Gh.Need(await Gh.Call("GET", $"/repos/{repo}/git/blobs/{e["sha"]}"), "Vorlage lesen"));
            outD[path[pre.Length..]] = Encoding.UTF8.GetString(Convert.FromBase64String(b["content"]!.ToString().Replace("\n", "")));
        }
        if (outD.Count == 0) throw new Exception($"Keine Vorlage „{typ}“ gefunden");
        return outD;
    }

    /// <summary>Die wichtigsten Fehlerzeilen der fehlgeschlagenen Jobs eines Laufs</summary>
    public static async Task<List<string>> Fehler(string full, long runId)
    {
        var jobs = Gh.J(Gh.Need(await Gh.Call("GET", $"/repos/{full}/actions/runs/{runId}/jobs"), "Jobs lesen"))["jobs"]!.AsArray();
        var bad = jobs.Where(j => j!["conclusion"]?.ToString() == "failure").ToList();
        if (bad.Count == 0) return new() { "Kein fehlgeschlagener Job gefunden" };
        var outL = new List<string>();
        foreach (var j in bad)
        {
            var step = j!["steps"]?.AsArray().FirstOrDefault(x => x!["conclusion"]?.ToString() == "failure")?["name"]?.ToString();
            outL.Add($"▶ Job „{j["name"]}“" + (step != null ? $" – Schritt „{step}“" : ""));
            var log = await Gh.Call("GET", $"/repos/{full}/actions/jobs/{j["id"]}/logs");
            if (Ok(log)) outL.AddRange(Pflege.FehlerZeilen(log.Body)); else outL.Add($"(Protokoll nicht lesbar: {log.Code})");
        }
        return outL;
    }

    /// <summary>Prüft ein Projekt auf alles, was die Link-Zentrale braucht</summary>
    public static async Task<Ergebnis> Check(string owner, string projekt)
    {
        string p = $"{owner}/{projekt}", u = $"{owner}/{projekt}-Updates";
        var pk = new List<Punkt>();
        var uRepo = await Gh.Call("GET", $"/repos/{u}");
        var uOk = Ok(uRepo);
        pk.Add(new Punkt($"Update-Repo {projekt}-Updates vorhanden", uOk));
        if (uOk) pk.Add(new Punkt("Update-Repo öffentlich", Gh.J(uRepo)["private"]?.GetValue<bool>() != true, "sonst können Tester nichts laden"));
        var assets = new List<string>();
        if (uOk)
        {
            var rel = await Gh.Call("GET", $"/repos/{u}/releases/latest");
            if (Ok(rel)) assets = Gh.J(rel)["assets"]!.AsArray().Select(a => a!["name"]!.ToString()).ToList();
        }
        pk.Add(new Punkt("Version (Release) mit Datei", assets.Any(a => Regex.IsMatch(a, @"\.(apk|exe|zip|msi|pdf)$", RegexOptions.IgnoreCase)),
            assets.Count == 0 ? "noch nichts veröffentlicht" : string.Join(", ", assets)));
        var treeR = await Gh.Call("GET", $"/repos/{p}/git/trees/HEAD?recursive=1");
        var pfade = Ok(treeR) ? Gh.J(treeR)["tree"]!.AsArray().Select(e => e!["path"]!.ToString()).ToList() : new List<string>();
        var android = pfade.Any(x => x.EndsWith("build.gradle.kts") || x.EndsWith("build.gradle")) || assets.Any(a => a.EndsWith(".apk"));
        pk.Add(new Punkt("Build-Workflow (.github/workflows)", pfade.Any(x => x.StartsWith(".github/workflows/") && x.EndsWith(".yml"))));
        var runR = await Gh.Call("GET", $"/repos/{p}/actions/runs?per_page=1");
        var run = Ok(runR) ? Gh.J(runR)["workflow_runs"]?.AsArray().FirstOrDefault() : null;
        if (run != null)
        {
            var c = run["conclusion"]?.ToString();
            pk.Add(new Punkt("Letzter Build erfolgreich", c == "success" || run["status"]?.ToString() != "completed", c == "failure" ? "🔍 Fehler ansehen" : c ?? ""));
        }
        var secR = await Gh.Call("GET", $"/repos/{p}/actions/secrets?per_page=100");
        if (!Ok(secR)) pk.Add(new Punkt("Secrets lesbar", false, "Token braucht Recht „repo“"));
        else
        {
            var sec = Gh.J(secR)["secrets"]!.AsArray().Select(x => x!["name"]!.ToString()).ToHashSet();
            pk.Add(new Punkt("Secret UPDATE_TOKEN", sec.Contains("UPDATE_TOKEN"), "sonst wird nichts veröffentlicht"));
            var festerSchluessel = pfade.Any(x => x.EndsWith(".jks") || x.EndsWith(".keystore"));
            if (android && festerSchluessel)
            {
                // Fester Schlüssel im Repo (z. B. WunschFinder): Updates gehen drüber – nur nie öffentlich machen
                var pr = await Gh.Call("GET", $"/repos/{p}");
                var pub = Ok(pr) && Gh.J(pr)["private"]?.GetValue<bool>() == false;
                pk.Add(new Punkt("Fester Signatur-Schlüssel im Repo – Code nicht öffentlich machen", !pub, "Schlüssel ist für alle sichtbar → auf KEYSTORE-Secrets umstellen", pub));
            }
            else if (android)
            {
                pk.Add(new Punkt("Secret KEYSTORE_B64", sec.Contains("KEYSTORE_B64"), "sonst lassen sich Updates nicht drüber installieren"));
                pk.Add(new Punkt("Secret KEYSTORE_PASS", sec.Contains("KEYSTORE_PASS")));
            }
            pk.Add(new Punkt("Secret FEEDBACK_TOKEN", sec.Contains("FEEDBACK_TOKEN"), "Bewertungen ohne GitHub-Anmeldung", false));
        }
        if (uOk) pk.Add(new Punkt("link-zentrale.json (Beschreibung, Tester-Text)", Ok(await Gh.Call("GET", $"/repos/{u}/contents/link-zentrale.json")), "", false));
        long? failId = run?["conclusion"]?.ToString() == "failure" ? run["id"]!.GetValue<long>() : null;
        return new Ergebnis(projekt, pk, failId);
    }

    /// <summary>Aktuelle Kommentar-Zahl eines Beitrags (−1 = nicht prüfbar)</summary>
    public static async Task<int> Kommentare(string link)
    {
        if (Pflege.KommentarQuelle(link) is not var (art, url)) return -1;
        var r = art == "github" ? await Gh.Call("GET", url.Replace("https://api.github.com", "")) : await Gh.Ext("GET", url, new(), null);
        return Ok(r) ? Pflege.KommentarZahl(art, r.Body) : -1;
    }
}

/// <summary>Veröffentlichen-Liste in %APPDATA%\Link-Zentrale\veroeff.json</summary>
public static class Liste
{
    static readonly string F = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Link-Zentrale", "veroeff.json");
    public static List<Eintrag> Alle() { try { return JsonSerializer.Deserialize<List<Eintrag>>(File.ReadAllText(F)) ?? new(); } catch { return new(); } }
    public static void Speichern(List<Eintrag> l) { Directory.CreateDirectory(Path.GetDirectoryName(F)!); File.WriteAllText(F, JsonSerializer.Serialize(l)); }
    public static void Merken(Eintrag e) => Speichern(Pflege.Merken(Alle(), e));

    public static async Task<List<(Eintrag E, int Neu)>> NeueKommentare()
    {
        var neu = new List<(Eintrag, int)>(); var upd = new List<Eintrag>();
        foreach (var e in Alle())
        {
            int n; try { n = await PflegeApi.Kommentare(e.Link); } catch { n = -1; }
            if (n >= 0 && e.Kommentare >= 0 && n > e.Kommentare) neu.Add((e, n - e.Kommentare));
            upd.Add(n >= 0 ? e with { Kommentare = n } : e);
        }
        Speichern(upd);
        return neu;
    }
}
