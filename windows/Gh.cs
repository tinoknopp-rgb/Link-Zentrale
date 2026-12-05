using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LinkZentrale;

public record Link(string Name, string Url, string Info = "", bool Own = false, string Project = "")
{
    /// <summary>Beschreibung / Tester-Text aus link-zentrale.json – keine eigene Karte</summary>
    public bool IsMeta => Url.StartsWith("desc:") || Url.StartsWith("tester:");
}
public record Repo(string Full, string Name, bool Private, string Branch, string Html)
{
    public override string ToString() => (Private ? "🔒 " : "🌍 ") + Name;
}
public record RunInfo(long Id, string Title, string Status, string Url);
public record Rel(long Id, string Tag, string Name, bool Latest, List<string> Files);
public record Issue(int Number, string Title, string Body, string User, string Date, bool Open, int Comments, string Url);
public record Comment(string User, string Body, string Date);
public record Info(string Project, string Repo, int Unread, int Ratings, double Avg, int Bugs, int Downloads, string Build, string BuildUrl);
public record AppUpdate(int Code, string Name, string Url);

/// <summary>Einstellungen in %APPDATA%\Link-Zentrale (Token mit Windows-Schutz verschlüsselt)</summary>
public static class Store
{
    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Link-Zentrale");
    static string F(string n) => Path.Combine(Dir, n);

    // Verschlüsselung: Windows-Schutz, bei „Zugriff verweigert“ Ersatzschlüssel (siehe Schutz in Logic.cs)
    static byte[] Dpapi(byte[] d, bool zu) => zu ? ProtectedData.Protect(d, null, DataProtectionScope.CurrentUser) : ProtectedData.Unprotect(d, null, DataProtectionScope.CurrentUser);
    static byte[] Schluessel()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Link-Zentrale");
        var f = Path.Combine(dir, "schluessel.bin");
        if (File.Exists(f)) { var k = File.ReadAllBytes(f); if (k.Length == 32) return k; }
        Directory.CreateDirectory(dir);
        var n = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(f, n);
        try { File.SetAttributes(f, FileAttributes.Hidden); } catch { }
        return n;
    }
    static byte[] Zu(byte[] d) => Schutz.Zu(d, Dpapi, Schluessel);
    static byte[] Auf(byte[] d) => Schutz.Auf(d, Dpapi, Schluessel);

    public static string Token
    {
        get
        {
            try { return Encoding.UTF8.GetString(Auf(File.ReadAllBytes(F("token.bin")))); }
            catch { return ""; }
        }
        set
        {
            Directory.CreateDirectory(Dir);
            if (string.IsNullOrWhiteSpace(value)) { try { File.Delete(F("token.bin")); } catch { } return; }
            File.WriteAllBytes(F("token.bin"), Zu(Encoding.UTF8.GetBytes(value)));
        }
    }

    /// <summary>„Gesendet mit Link-Zentrale“ unter Tester-Nachrichten (abschaltbar)</summary>
    public static bool Promo
    {
        get => !File.Exists(F("promo_off"));
        set { Directory.CreateDirectory(Dir); if (value) { try { File.Delete(F("promo_off")); } catch { } } else File.WriteAllText(F("promo_off"), "1"); }
    }

    /// <summary>Gewähltes GitHub-Konto</summary>
    public static string Owner
    {
        get { try { return File.ReadAllText(F("owner.txt")).Trim(); } catch { return ""; } }
        set { Directory.CreateDirectory(Dir); File.WriteAllText(F("owner.txt"), value.Trim().Replace("https://github.com/", "").Trim('/')); }
    }

    /// <summary>Tresor für Aufträge: Secret-Werte (z. B. KEYSTORE_B64) einmal eingeben, danach automatisch (Windows-Schutz)</summary>
    static Dictionary<string, string> VaultAll()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(Encoding.UTF8.GetString(Auf(File.ReadAllBytes(F("vault.bin"))))) ?? new(); }
        catch { return new(); }
    }
    public static string Vault(string name) => VaultAll().GetValueOrDefault(name.ToUpperInvariant(), "");
    public static void SetVault(string name, string value)
    {
        var d = VaultAll(); d[name.ToUpperInvariant()] = value;
        Directory.CreateDirectory(Dir);
        File.WriteAllBytes(F("vault.bin"), Zu(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(d))));
    }
    public static int VaultCount => VaultAll().Count;
    public static void ClearVault() { try { File.Delete(F("vault.bin")); } catch { } }

    public static List<Link> Load(string name)
    {
        try { return JsonSerializer.Deserialize<List<Link>>(File.ReadAllText(F(name))) ?? new(); } catch { return new(); }
    }
    public static void Save(string name, List<Link> l)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(F(name), JsonSerializer.Serialize(l));
    }
}

public static class Gh
{
    /// <summary>Gewähltes Konto (wird gespeichert, nichts fest im Code)</summary>
    public static string USER => Store.Owner;
    public static string UPDATE_REPO => Secrets.APP_REPO;
    /// <summary>Nur nötige Rechte; „delete_repo“ nur wer Repos löschen will</summary>
    public const string TOKEN_URL = "https://github.com/settings/tokens/new?description=Link-Zentrale-PC&scopes=repo,workflow";
    public const string TOKEN_URL_DELETE = "https://github.com/settings/tokens/new?description=Link-Zentrale-PC&scopes=repo,workflow,delete_repo";

    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(60) };
    public static string Token = "";

    static Gh() { http.DefaultRequestHeaders.UserAgent.ParseAdd("Link-Zentrale-Windows"); }

    public record R(int Code, string Body, string Scopes);

    internal static async Task<R> Call(string method, string path, JsonNode? body = null, bool auth = true)
    {
        var url = path.StartsWith("http") ? path : "https://api.github.com" + path;
        using var req = new HttpRequestMessage(new HttpMethod(method), url);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        req.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        if (Token != "") req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var res = await http.SendAsync(req);
        var txt = await res.Content.ReadAsStringAsync();
        var scopes = res.Headers.TryGetValues("X-OAuth-Scopes", out var v) ? string.Join(",", v) : "";
        return new R((int)res.StatusCode, txt, scopes);
    }

    internal static R Need(R r, string what)
    {
        if (r.Code is >= 200 and < 300) return r;
        string m;
        try { m = JsonNode.Parse(r.Body)?["message"]?.ToString() ?? ""; } catch { m = r.Body.Length > 120 ? r.Body[..120] : r.Body; }
        if (r.Code is 403 or 429 && m.Contains("rate limit", StringComparison.OrdinalIgnoreCase))
            throw new Exception($"{what}: GitHub-Sperre – zu viele Aktionen kurz hintereinander. In ca. 1 Stunde denselben Auftrag nochmal ausführen (Fertiges wird übersprungen).");
        var hint = r.Code switch
        {
            401 => " – Token ungültig",
            403 or 404 => " – fehlt dem Token ein Haken (repo / workflow / delete_repo)?",
            _ => ""
        };
        throw new Exception($"{what} fehlgeschlagen ({r.Code}): {m}{hint}");
    }

    internal static JsonNode J(R r) => JsonNode.Parse(r.Body)!;

    // ---------------- Öffentliche Download-Links ----------------
    public static async Task<List<Link>> Downloads()
    {
        if (USER == "") return new();
        var r = await Call("GET", $"/users/{USER}/repos?per_page=100&sort=pushed", auth: false);
        if (r.Code is < 200 or >= 300) throw new Exception($"GitHub nicht erreichbar ({r.Code})");
        // Releases aller Repos gleichzeitig holen (max. 6 auf einmal) statt nacheinander – Start ist so viel schneller
        var oeffentlich = J(r).AsArray().Where(x => !x!["private"]!.GetValue<bool>()).ToList();
        using var tor = new SemaphoreSlim(6);
        var latest = await Task.WhenAll(oeffentlich.Select(async x =>
        {
            await tor.WaitAsync();
            try { return await Call("GET", $"/repos/{x!["full_name"]}/releases/latest", auth: false); }
            catch { return new R(0, "", ""); }
            finally { tor.Release(); }
        }));
        var outL = new List<Link>();
        for (int k = 0; k < oeffentlich.Count; k++)
        {
            var repo = oeffentlich[k]!;
            var full = repo["full_name"]!.ToString();
            var rr = latest[k];
            if (rr.Code is < 200 or >= 300) continue;
            var rel = J(rr);
            var assets = rel["assets"]!.AsArray();
            foreach (var a in assets)
            {
                var name = a!["name"]!.ToString();
                if (!Regex.IsMatch(name, @"\.(apk|zip|exe|msi|pdf)$", RegexOptions.IgnoreCase)) continue;
                var size = a["size"]!.GetValue<long>();
                var relName = rel["name"]?.ToString();
                outL.Add(new Link(Icon(name) + " " + Path.GetFileNameWithoutExtension(name),
                    $"https://github.com/{full}/releases/latest/download/{name}",
                    $"{(string.IsNullOrEmpty(relName) ? rel["tag_name"] : relName)} • {Size(size)}", false, ProjectOf(name)));
            }
            if (assets.Count > 0)
            {
                var rn = repo["name"]!.ToString();
                var proj = outL.Select(l => l.Project).Distinct().FirstOrDefault(p => p != "" && rn.StartsWith(p)) ?? rn;
                outL.Add(new Link($"📄 {rn} – Infoseite", repo["html_url"]!.ToString(), "Anleitung & alle Versionen", false, proj));
                outL.AddRange(await Extras(full, proj));
            }
        }
        return outL;
    }

    /// <summary>Projekt-eigene Erweiterung: link-zentrale.json im Update-Repo (beschreibung, tester_text, links[])</summary>
    static async Task<List<Link>> Extras(string full, string proj)
    {
        var l = new List<Link>();
        try
        {
            var r = await Call("GET", $"https://raw.githubusercontent.com/{full}/HEAD/link-zentrale.json", auth: false);
            if (r.Code is < 200 or >= 300) return l;
            var o = JsonNode.Parse(r.Body)!;
            var d = o["beschreibung"]?.ToString(); if (!string.IsNullOrWhiteSpace(d)) l.Add(new Link(d, "desc:" + proj, "", false, proj));
            var t = o["tester_text"]?.ToString(); if (!string.IsNullOrWhiteSpace(t)) l.Add(new Link(t, "tester:" + proj, "", false, proj));
            foreach (var x in o["links"]?.AsArray() ?? new JsonArray())
            {
                var u = x?["url"]?.ToString() ?? "";
                if (u.StartsWith("http")) l.Add(new Link(x!["name"]?.ToString() ?? "🔗 Link", u, x["info"]?.ToString() ?? "", false, proj));
            }
        }
        catch { }
        return l;
    }

    static string Size(long b) => b > 1048576 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1024} KB";

    /// <summary>„HandyPutz-1.4.apk“ → „HandyPutz“</summary>
    public static string ProjectOf(string file) => Logic.ProjectOf(file);

    /// <summary>Fertige Nachricht für Testpersonen</summary>
    public static string TestMsg(string project, List<Link> links)
    {
        var files = links.Where(l => !l.Name.Contains("Infoseite") && !l.IsMeta).ToList();
        var sb = new StringBuilder($"🧪 Hallo! Bitte teste meine App „{project}“.\r\n\r\n");
        foreach (var l in files) sb.Append(l.Name[(l.Name.IndexOf(' ') + 1)..]).Append(":\r\n").Append(l.Url).Append("\r\n\r\n");
        if (files.Any(l => l.Url.EndsWith(".apk"))) sb.Append("📱 Android: Link öffnen → Datei laden → öffnen → installieren (falls gefragt: „Unbekannte Apps installieren“ erlauben).\r\n");
        if (files.Any(l => l.Url.EndsWith(".exe"))) sb.Append("💻 Windows: Datei laden → Doppelklick → bei der blauen Warnung „Weitere Informationen“ → „Trotzdem ausführen“.\r\n");
        var info = links.FirstOrDefault(l => l.Name.Contains("Infoseite"));
        if (info != null) sb.Append("ℹ️ Infos & Anleitung: ").Append(info.Url).Append("\r\n");
        var tt = links.FirstOrDefault(l => l.Url.StartsWith("tester:"));
        if (tt != null) sb.Append("\r\n").Append(tt.Name).Append("\r\n");
        sb.Append("\r\nUpdates kommen automatisch. Danke für deine Rückmeldung! 🙏");
        if (Store.Promo && UPDATE_REPO != "") sb.Append("\r\n\r\n— ").Append(Logic.PromoLine(UPDATE_REPO));
        return Tr.T(sb.ToString());
    }

    static string Icon(string n) => Path.GetExtension(n).ToLower() switch { ".apk" => "📱", ".exe" or ".msi" => "💻", ".pdf" => "📄", _ => "📦" };

    // ---------------- Selbst-Update ----------------
    public static int CurrentCode => Assembly.GetExecutingAssembly().GetName().Version?.Minor ?? 0;

    public static async Task<AppUpdate?> SelfUpdate()
    {
        if (UPDATE_REPO == "") return null;
        var r = await Call("GET", $"/repos/{UPDATE_REPO}/releases?per_page=30", auth: false);
        if (r.Code is < 200 or >= 300) return null;
        foreach (var o in J(r).AsArray())
        {
            var tag = o!["tag_name"]!.ToString();
            if (o["draft"]?.GetValue<bool>() == true || o["prerelease"]?.GetValue<bool>() == true) continue;
            if (Logic.TagCode(tag) is not int vc) continue;
            if (vc <= CurrentCode) return null;
            foreach (var a in o["assets"]!.AsArray())
                if (a!["name"]!.ToString() == "Link-Zentrale.exe")
                    return new AppUpdate(vc, o["name"]?.ToString() ?? tag, a["browser_download_url"]!.ToString());
        }
        return null;
    }

    /// <summary>Lädt die neue exe, ersetzt die laufende nach dem Beenden und startet neu</summary>
    /// <summary>Vorgänger-Version (wird bei jedem Update aufgehoben)</summary>
    public static string Backup => Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, "Link-Zentrale.alt.exe");

    /// <summary>Vorgänger wiederherstellen und neu starten</summary>
    public static void Restore()
    {
        var me = Environment.ProcessPath!;
        var cmd = Path.Combine(Path.GetTempPath(), "link-zentrale-restore.cmd");
        File.WriteAllText(cmd, "@echo off\r\ntimeout /t 2 /nobreak >nul\r\n" + $"copy /y \"{Backup}\" \"{me}\" >nul\r\nstart \"\" \"{me}\"\r\ndel \"%~f0\"\r\n");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmd}\"") { CreateNoWindow = true, UseShellExecute = false });
        Environment.Exit(0);
    }

    public static async Task InstallUpdate(AppUpdate u)
    {
        var me = Environment.ProcessPath!;
        var neu = Path.Combine(Path.GetTempPath(), "Link-Zentrale-neu.exe");
        var bytes = await http.GetByteArrayAsync(u.Url);
        await File.WriteAllBytesAsync(neu, bytes);
        var cmd = Path.Combine(Path.GetTempPath(), "link-zentrale-update.cmd");
        await File.WriteAllTextAsync(cmd,
            "@echo off\r\n" +
            // warten, bis die alte Link-Zentrale wirklich beendet ist (sonst ist die exe noch gesperrt)
            $":warte\r\ntasklist /fi \"PID eq {Environment.ProcessId}\" | find \"{Environment.ProcessId}\" >nul && (timeout /t 1 /nobreak >nul & goto warte)\r\n" +
            $"copy /y \"{me}\" \"{Backup}\" >nul\r\n" +
            $"move /y \"{neu}\" \"{me}\" >nul\r\n" +
            $"start \"\" \"{me}\"\r\n" +
            "del \"%~f0\"\r\n", Encoding.Default);
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmd}\"") { CreateNoWindow = true, UseShellExecute = false });
        Application.Exit();
    }

    // ---------------- Werkzeuge (mit Token) ----------------
    public static async Task<string> Me()
    {
        var r = Need(await Call("GET", "/user"), "Anmeldung");
        return $"✅ Angemeldet als {J(r)["login"]} • Rechte: {(r.Scopes == "" ? "–" : r.Scopes)}";
    }

    public static async Task<List<Repo>> Repos()
    {
        var r = Need(await Call("GET", "/user/repos?per_page=100&sort=pushed&affiliation=owner"), "Repos laden");
        return J(r).AsArray().Select(o => new Repo(o!["full_name"]!.ToString(), o["name"]!.ToString(),
            o["private"]!.GetValue<bool>(), o["default_branch"]?.ToString() ?? "main", o["html_url"]!.ToString())).ToList();
    }

    public static async Task<string> CreateRepo(string name, string desc, bool priv)
    {
        var r = Need(await Call("POST", "/user/repos", new JsonObject { ["name"] = name, ["description"] = desc, ["private"] = priv, ["auto_init"] = true }), "Repo anlegen");
        return "✅ Repo angelegt: " + J(r)["html_url"];
    }

    public static async Task<string> DeleteRepo(Repo r) { Need(await Call("DELETE", $"/repos/{r.Full}"), "Repo löschen"); return $"🗑 {r.Full} gelöscht"; }

    public static async Task<List<string>> Folders(Repo r)
    {
        var t = await Call("GET", $"/repos/{r.Full}/git/trees/{r.Branch}?recursive=1");
        if (t.Code is < 200 or >= 300) return new();
        return J(t)["tree"]!.AsArray().Where(e => e!["type"]!.ToString() == "tree").Select(e => e!["path"]!.ToString()).ToList();
    }

    public static async Task<string> CreateFolder(Repo r, string path)
    {
        var p = path.Trim().Trim('/');
        // Gibt es den Ordner schon (Datei darin vorhanden)? Dann nichts überschreiben
        var chk = await Call("GET", $"/repos/{r.Full}/contents/{p}?ref={r.Branch}");
        if (chk.Code is >= 200 and < 300) return $"ℹ️ Ordner „{p}“ gibt es in {r.Name} schon";
        var put = await Call("PUT", $"/repos/{r.Full}/contents/{p}/.gitkeep", new JsonObject { ["message"] = $"Ordner {p} angelegt", ["content"] = "", ["branch"] = r.Branch });
        if (put.Code == 422) return $"ℹ️ Ordner „{p}“ gibt es in {r.Name} schon";   // .gitkeep liegt schon dort
        Need(put, "Ordner anlegen");
        return $"✅ Ordner „{p}“ in {r.Name} angelegt";
    }

    /// <summary>Lädt eine Datei hoch (oder ersetzt sie als neue Version)</summary>
    public static async Task<string> UploadFile(Repo r, string folder, string name, byte[] bytes)
    {
        if (bytes.Length > 50 * 1024 * 1024) throw new Exception($"„{name}“ ist zu groß (max. 50 MB)");
        var dir = folder.Trim().Trim('/');
        var path = (dir == "" ? "" : dir + "/") + name.Trim().Trim('/');
        var enc = string.Join("/", path.Split('/').Select(Uri.EscapeDataString));
        var old = await Call("GET", $"/repos/{r.Full}/contents/{enc}?ref={r.Branch}");
        var body = new JsonObject { ["message"] = $"Upload {path}", ["branch"] = r.Branch, ["content"] = Convert.ToBase64String(bytes) };
        if (old.Code == 200) try { body["sha"] = J(old)["sha"]!.ToString(); } catch { }
        Need(await Call("PUT", $"/repos/{r.Full}/contents/{enc}", body), "Hochladen");
        return (old.Code == 200 ? "♻ " : "✅ ") + path;
    }

    public static async Task<string> DeleteFolder(Repo r, string path)
    {
        var p = path.Trim().Trim('/');
        var head = J(Need(await Call("GET", $"/repos/{r.Full}/git/ref/heads/{r.Branch}"), "Stand lesen"))["object"]!["sha"]!.ToString();
        var tree = J(Need(await Call("GET", $"/repos/{r.Full}/git/commits/{head}"), "Commit lesen"))["tree"]!["sha"]!.ToString();
        var all = J(Need(await Call("GET", $"/repos/{r.Full}/git/trees/{tree}?recursive=1"), "Dateien lesen"))["tree"]!.AsArray();
        var del = new JsonArray();
        foreach (var e in all)
            if (e!["type"]!.ToString() == "blob" && e["path"]!.ToString().StartsWith(p + "/"))
                del.Add(new JsonObject { ["path"] = e["path"]!.ToString(), ["mode"] = e["mode"]!.ToString(), ["type"] = "blob", ["sha"] = null });
        if (del.Count == 0) throw new Exception($"Ordner „{p}“ nicht gefunden oder leer");
        var n = del.Count;
        var newTree = J(Need(await Call("POST", $"/repos/{r.Full}/git/trees", new JsonObject { ["base_tree"] = tree, ["tree"] = del }), "Löschen vorbereiten"))["sha"]!.ToString();
        var commit = J(Need(await Call("POST", $"/repos/{r.Full}/git/commits", new JsonObject { ["message"] = $"Ordner {p} gelöscht", ["tree"] = newTree, ["parents"] = new JsonArray(head) }), "Commit"))["sha"]!.ToString();
        Need(await Call("PATCH", $"/repos/{r.Full}/git/refs/heads/{r.Branch}", new JsonObject { ["sha"] = commit }), "Speichern");
        return $"🗑 Ordner „{p}“ gelöscht ({n} Dateien)";
    }

    public static async Task<string> SetSecret(Repo r, string name, string value)
    {
        var k = J(Need(await Call("GET", $"/repos/{r.Full}/actions/secrets/public-key"), "Schlüssel holen"));
        var sealedBox = Sodium.SealedPublicKeyBox.Create(Encoding.UTF8.GetBytes(value), Convert.FromBase64String(k["key"]!.ToString()));
        Need(await Call("PUT", $"/repos/{r.Full}/actions/secrets/{name}", new JsonObject
        {
            ["encrypted_value"] = Convert.ToBase64String(sealedBox),
            ["key_id"] = k["key_id"]!.ToString()
        }), "Secret speichern");
        return $"✅ Secret {name} in {r.Name} gespeichert";
    }

    public static async Task<List<string>> Assets(Repo r)
    {
        var rel = await Call("GET", $"/repos/{r.Full}/releases/latest");
        if (rel.Code is < 200 or >= 300) return new();
        return J(rel)["assets"]!.AsArray().Select(a => a!["name"]!.ToString()).ToList();
    }

    public static async Task<List<RunInfo>> Runs(Repo r)
    {
        var t = await Call("GET", $"/repos/{r.Full}/actions/runs?per_page=8");
        if (t.Code is < 200 or >= 300) return new();
        return J(t)["workflow_runs"]!.AsArray().Select(o =>
        {
            var st = o!["conclusion"]?.ToString() switch
            {
                "success" => "✅", "failure" => "❌", "cancelled" => "⏹", "skipped" => "⏭",
                _ => o["status"]?.ToString() == "completed" ? "•" : "⏳"
            };
            var title = o["display_title"]?.ToString() ?? "";
            if (title.Length > 50) title = title[..50];
            return new RunInfo(o["id"]!.GetValue<long>(), $"#{o["run_number"]} {title}", st, o["html_url"]!.ToString());
        }).ToList();
    }

    /// <summary>datei = z. B. „winget.yml“ → genau diesen Workflow starten, sonst den ersten</summary>
    public static async Task<string> Build(Repo r, string datei = "")
    {
        var a = J(Need(await Call("GET", $"/repos/{r.Full}/actions/workflows"), "Workflows lesen"))["workflows"]!.AsArray();
        if (a.Count == 0) throw new Exception($"{r.Name} hat keinen Build (Workflow)");
        var wf = datei == "" ? a[0]! : a.FirstOrDefault(w => (w!["path"]?.ToString() ?? "").EndsWith("/" + datei.Trim('/')))
            ?? throw new Exception($"Workflow {datei} in {r.Name} nicht gefunden");
        Need(await Call("POST", $"/repos/{r.Full}/actions/workflows/{wf["id"]}/dispatches", new JsonObject { ["ref"] = r.Branch }), "Build starten");
        return $"🚀 Build „{wf["name"]}“ in {r.Name} gestartet";
    }

    public static async Task<string> Rerun(Repo r, RunInfo x) { Need(await Call("POST", $"/repos/{r.Full}/actions/runs/{x.Id}/rerun"), "Wiederholen"); return $"🔁 {x.Title} wird wiederholt"; }
    public static async Task<string> Cancel(Repo r, RunInfo x) { Need(await Call("POST", $"/repos/{r.Full}/actions/runs/{x.Id}/cancel"), "Abbrechen"); return $"⏹ {x.Title} abgebrochen"; }

    public static async Task<List<Rel>> Releases(Repo r)
    {
        var t = await Call("GET", $"/repos/{r.Full}/releases?per_page=30");
        if (t.Code is < 200 or >= 300) return new();
        var l = await Call("GET", $"/repos/{r.Full}/releases/latest");
        long latest = l.Code is >= 200 and < 300 ? J(l)["id"]!.GetValue<long>() : -1;
        return J(t).AsArray().Select(o =>
        {
            var tag = o!["tag_name"]!.ToString();
            var name = o["name"]?.ToString();
            return new Rel(o["id"]!.GetValue<long>(), tag, string.IsNullOrEmpty(name) ? tag : name, o["id"]!.GetValue<long>() == latest,
                o["assets"]!.AsArray().Select(a => a!["name"]!.ToString()).ToList());
        }).ToList();
    }

    public static async Task<string> MakeLatest(Repo r, Rel v)
    {
        Need(await Call("PATCH", $"/repos/{r.Full}/releases/{v.Id}", new JsonObject { ["make_latest"] = "true" }), "Als neueste markieren");
        return $"⭐ {v.Name} ist jetzt die neueste Version";
    }

    // ---------------- Repo-Einstellungen ----------------
    public record Meta(bool Private, string Description, List<string> Topics, string Homepage);

    public static async Task<Meta> GetMeta(Repo r)
    {
        var o = J(Need(await Call("GET", $"/repos/{r.Full}"), "Einstellungen lesen"));
        return new Meta(o["private"]!.GetValue<bool>(), o["description"]?.ToString() ?? "",
            o["topics"]?.AsArray().Select(t => t!.ToString()).ToList() ?? new(), o["homepage"]?.ToString() ?? "");
    }

    public static async Task<string> SaveMeta(Repo r, bool priv, string desc, List<string> topics, string home)
    {
        Need(await Call("PATCH", $"/repos/{r.Full}", new JsonObject { ["private"] = priv, ["description"] = desc, ["homepage"] = home }), "Einstellungen speichern");
        var arr = new JsonArray(); foreach (var t in topics) arr.Add(t);
        Need(await Call("PUT", $"/repos/{r.Full}/topics", new JsonObject { ["names"] = arr }), "Themen speichern");
        return $"✅ {r.Name}: " + (priv ? "🔒 privat" : "🌍 öffentlich") + $" • {topics.Count} Themen";
    }

    // ---------------- Für Aufträge von Claude ----------------
    public static async Task<bool> Exists(string full) => (await Call("GET", $"/repos/{full}")).Code == 200;

    public static async Task<Repo> RepoOf(string full)
    {
        var o = J(Need(await Call("GET", $"/repos/{full}"), $"Repo {full} lesen"));
        return new Repo(o["full_name"]!.ToString(), o["name"]!.ToString(), o["private"]!.GetValue<bool>(), o["default_branch"]?.ToString() ?? "main", o["html_url"]!.ToString());
    }

    /// <summary>Viele Dateien in EINEM Commit (ein Build statt vieler)</summary>
    public static async Task<string> CommitFiles(Repo r, string msg, List<Datei> files)
    {
        var refR = await Call("GET", $"/repos/{r.Full}/git/ref/heads/{r.Branch}");
        if (refR.Code is < 200 or >= 300)   // ganz leeres Repo: Datei für Datei
        {
            foreach (var f in files.Where(f => !f.Loeschen))
            {
                var bytes = f.Base64 != null ? Convert.FromBase64String(f.Base64) : Encoding.UTF8.GetBytes(f.Inhalt ?? "");
                var i = f.Pfad.LastIndexOf('/');
                await UploadFile(r, i < 0 ? "" : f.Pfad[..i], i < 0 ? f.Pfad : f.Pfad[(i + 1)..], bytes);
            }
            return $"✅ {files.Count} Datei(en) in {r.Name} gespeichert";
        }
        var head = J(refR)["object"]!["sha"]!.ToString();
        var tree = J(Need(await Call("GET", $"/repos/{r.Full}/git/commits/{head}"), "Commit lesen"))["tree"]!["sha"]!.ToString();
        var entries = new JsonArray();
        foreach (var f in files)
        {
            var e = new JsonObject { ["path"] = f.Pfad, ["mode"] = f.Mode, ["type"] = "blob" };
            if (f.Loeschen) e["sha"] = null;
            else if (f.Base64 != null)
                e["sha"] = J(Need(await Call("POST", $"/repos/{r.Full}/git/blobs", new JsonObject { ["content"] = f.Base64, ["encoding"] = "base64" }), $"Datei {f.Pfad}"))["sha"]!.ToString();
            else e["content"] = f.Inhalt ?? "";
            entries.Add(e);
        }
        var newTree = J(Need(await Call("POST", $"/repos/{r.Full}/git/trees", new JsonObject { ["base_tree"] = tree, ["tree"] = entries }), "Dateien vorbereiten"))["sha"]!.ToString();
        var commit = J(Need(await Call("POST", $"/repos/{r.Full}/git/commits", new JsonObject { ["message"] = msg, ["tree"] = newTree, ["parents"] = new JsonArray(head) }), "Commit"))["sha"]!.ToString();
        Need(await Call("PATCH", $"/repos/{r.Full}/git/refs/heads/{r.Branch}", new JsonObject { ["sha"] = commit }), "Speichern");
        return $"✅ {files.Count} Datei(en) in {r.Name} gespeichert (1 Commit)";
    }

    /// <summary>Nur die angegebenen Einstellungen ändern</summary>
    public static async Task<string> PatchMeta(Repo r, Schritt s)
    {
        var p = new JsonObject();
        if (s.B("oeffentlich") is bool pub) p["private"] = !pub;
        if (s.Has("beschreibung")) p["description"] = s.S("beschreibung");
        if (s.Has("webseite")) p["homepage"] = s.S("webseite");
        if (p.Count > 0) Need(await Call("PATCH", $"/repos/{r.Full}", p), "Einstellungen speichern");
        if (s.O["themen"] is JsonArray th)
        {
            var arr = new JsonArray(); foreach (var t in th) arr.Add(t?.ToString());
            Need(await Call("PUT", $"/repos/{r.Full}/topics", new JsonObject { ["names"] = arr }), "Themen speichern");
        }
        return $"✅ Einstellungen von {r.Name} gespeichert";
    }

    // ---------------- Veröffentlichen auf anderen Seiten ----------------
    /// <summary>Anfrage an eine fremde Seite (Codeberg, GitLab, Mastodon, dev.to) – nie mit dem GitHub-Token</summary>
    internal static async Task<R> Ext(string method, string url, Dictionary<string, string> headers, JsonNode? body)
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), url);
        req.Headers.Accept.ParseAdd("application/json");
        foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
        if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var res = await http.SendAsync(req);
        return new R((int)res.StatusCode, await res.Content.ReadAsStringAsync(), "");
    }

    static R NeedExt(R r, string what)
    {
        if (r.Code is >= 200 and < 300) return r;
        string m;
        try { var o = JsonNode.Parse(r.Body); m = o?["message"]?.ToString() ?? o?["error"]?.ToString() ?? ""; } catch { m = r.Body.Length > 120 ? r.Body[..120] : r.Body; }
        throw new Exception($"{what} fehlgeschlagen ({r.Code}): {m}" + (r.Code is 401 or 403 ? " – Schlüssel im Tresor prüfen" : ""));
    }

    static string Field(R r, string key) { try { return JsonNode.Parse(r.Body)?[key]?.ToString() ?? ""; } catch { return ""; } }

    public static async Task<string> GithubIssue(string full, string title, string body) =>
        "✅ Eintrag angelegt: " + Field(Need(await Call("POST", $"/repos/{full}/issues", new JsonObject { ["title"] = title, ["body"] = body }), "Eintrag anlegen"), "html_url");

    /// <summary>Eine Zeile per Pull-Request in eine fremde Liste eintragen (z. B. Awesome-Listen): Fork → Zweig → Datei → PR</summary>
    public static async Task<string> GithubPr(string up, string pfad, string zeile, string nach, string title, string body)
    {
        var baseB = J(Need(await Call("GET", $"/repos/{up}"), $"Repo {up} lesen"))["default_branch"]?.ToString() ?? "main";
        var fork = J(Need(await Call("POST", $"/repos/{up}/forks", new JsonObject { ["default_branch_only"] = true }), "Fork anlegen"))["full_name"]!.ToString();
        var ok = false;
        for (int i = 0; i < 15 && !ok; i++) { ok = (await Call("GET", $"/repos/{fork}")).Code == 200; if (!ok) await Task.Delay(2000); }
        if (!ok) throw new Exception($"Fork {fork} ist noch nicht fertig – Auftrag gleich nochmal ausführen");
        var enc = string.Join("/", pfad.Trim('/').Split('/').Select(Uri.EscapeDataString));
        var f = J(Need(await Call("GET", $"/repos/{up}/contents/{enc}?ref={baseB}"), $"Datei {pfad} lesen"));
        var old = Encoding.UTF8.GetString(Convert.FromBase64String(f["content"]!.ToString().Replace("\n", "")));
        var neu = Auftrag.InsertLine(old, zeile, nach);
        var sha = J(Need(await Call("GET", $"/repos/{up}/git/ref/heads/{baseB}"), "Stand lesen"))["object"]!["sha"]!.ToString();
        var branch = "link-zentrale-" + DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Need(await Call("POST", $"/repos/{fork}/git/refs", new JsonObject { ["ref"] = "refs/heads/" + branch, ["sha"] = sha }), "Zweig anlegen");
        Need(await Call("PUT", $"/repos/{fork}/contents/{enc}", new JsonObject
            { ["message"] = title, ["branch"] = branch, ["sha"] = f["sha"]!.ToString(), ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(neu)) }), "Datei ändern");
        var pr = Need(await Call("POST", $"/repos/{up}/pulls", new JsonObject
            { ["title"] = title, ["body"] = body, ["head"] = fork.Split('/')[0] + ":" + branch, ["base"] = baseB }), "Pull-Request");
        return "✅ Pull-Request erstellt: " + Field(pr, "html_url");
    }

    public static async Task<string> CodebergIssue(string repo, string title, string body, string key) =>
        "✅ Codeberg: " + Field(NeedExt(await Ext("POST", $"https://codeberg.org/api/v1/repos/{repo.Trim('/')}/issues",
            new() { ["Authorization"] = "token " + key }, new JsonObject { ["title"] = title, ["body"] = body }), "Codeberg-Eintrag"), "html_url");

    public static async Task<string> GitlabIssue(string project, string title, string body, string key) =>
        "✅ GitLab: " + Field(NeedExt(await Ext("POST", $"https://gitlab.com/api/v4/projects/{Uri.EscapeDataString(project.Trim('/'))}/issues",
            new() { ["PRIVATE-TOKEN"] = key }, new JsonObject { ["title"] = title, ["description"] = body }), "GitLab-Eintrag"), "web_url");

    public static async Task<string> Mastodon(string instanz, string text, string key) =>
        "✅ Mastodon: " + Field(NeedExt(await Ext("POST", $"https://{instanz.Replace("https://", "").Trim('/')}/api/v1/statuses",
            new() { ["Authorization"] = "Bearer " + key }, new JsonObject { ["status"] = text }), "Mastodon-Beitrag"), "url");

    public static async Task<string> Devto(string title, string md, JsonArray? tags, bool draft, string key)
    {
        var art = new JsonObject { ["title"] = title, ["body_markdown"] = md, ["published"] = !draft };
        if (tags != null) art["tags"] = tags.DeepClone();
        return "✅ dev.to" + (draft ? " (Entwurf): " : ": ") + Field(NeedExt(await Ext("POST", "https://dev.to/api/articles",
            new() { ["api-key"] = key }, new JsonObject { ["article"] = art }), "dev.to-Artikel"), "url");
    }

    public static async Task<Rel> RelByTag(Repo r, string tag) =>
        (await Releases(r)).FirstOrDefault(x => x.Tag == tag) ?? throw new Exception($"Version {tag} in {r.Name} nicht gefunden");

    public static async Task<string> DeleteRelease(Repo r, Rel v)
    {
        Need(await Call("DELETE", $"/repos/{r.Full}/releases/{v.Id}"), "Version löschen");
        await Call("DELETE", $"/repos/{r.Full}/git/refs/tags/{v.Tag}");
        return $"🗑 {v.Name} gelöscht";
    }
    // ---------------- Bewertungen (Issues im Update-Repo) ----------------
    public static async Task<List<Issue>> Issues(string repo, string? project = null)
    {
        var r = await Call("GET", $"/repos/{repo}/issues?state=all&per_page=60&sort=created&direction=desc");
        if (r.Code == 404) return new();
        return J(Need(r, "Bewertungen laden")).AsArray().Where(o => o!["pull_request"] == null && Belongs(project, o["title"]?.ToString() ?? "")).Select(o => new Issue(
            o!["number"]!.GetValue<int>(), o["title"]?.ToString() ?? "", o["body"]?.ToString() ?? "", o["user"]?["login"]?.ToString() ?? "",
            (o["created_at"]?.ToString() ?? "").PadRight(10)[..10], o["state"]?.ToString() == "open", o["comments"]!.GetValue<int>(), o["html_url"]!.ToString())).ToList();
    }

    public static async Task<List<Comment>> Comments(string repo, int n) =>
        J(Need(await Call("GET", $"/repos/{repo}/issues/{n}/comments?per_page=100"), "Antworten laden")).AsArray().Select(o => new Comment(
            o!["user"]?["login"]?.ToString() ?? "", o["body"]?.ToString() ?? "", (o["created_at"]?.ToString() ?? "").Replace('T', ' ').PadRight(16)[..16])).ToList();

    public static async Task Reply(string repo, int n, string text)
    {
        if (Token == "") throw new Exception("Zum Antworten zuerst im Reiter 🛠 Werkzeuge den Token speichern");
        Need(await Call("POST", $"/repos/{repo}/issues/{n}/comments", new JsonObject { ["body"] = text }), "Antwort senden");
    }

    public static async Task SetOpen(string repo, int n, bool open)
    {
        if (Token == "") throw new Exception("Dafür zuerst im Reiter 🛠 Werkzeuge den Token speichern");
        Need(await Call("PATCH", $"/repos/{repo}/issues/{n}", new JsonObject { ["state"] = open ? "open" : "closed" }), "Status ändern");
    }

    /// <summary>Die Link-Zentrale teilt sich das Update-Repo mit HandyPutz → Einträge nach Titel trennen</summary>
    public static bool Belongs(string? project, string title) => Logic.Belongs(project, title);
    public static string SrcRepo(string project, string repo) => Logic.SrcRepo(repo);
    public static int Stars(string t) => Logic.Stars(t);

    /// <summary>Statistik je Projekt: neu, Sterne, offene Fehler, Downloads, letzter Build</summary>
    public static async Task<Info> ProjectInfo(string project, string repo)
    {
        var issues = new List<Issue>();
        try { issues = await Issues(repo, project); } catch { }
        var rated = issues.Where(i => Stars(i.Title) > 0).ToList();
        int dl = 0;
        try
        {
            var r = await Call("GET", $"/repos/{repo}/releases?per_page=100");
            if (r.Code is >= 200 and < 300)
                foreach (var rel in J(r).AsArray())
                {
                    if (rel!["tag_name"]!.ToString().StartsWith("link-")) continue;   // alte Link-Zentrale-Versionen im HandyPutz-Repo
                    foreach (var a in rel["assets"]!.AsArray())
                        if (ProjectOf(a!["name"]!.ToString()) == project) dl += a!["download_count"]!.GetValue<int>();
                }
        }
        catch { }
        string build = "", url = "";
        try
        {
            var r = await Call("GET", $"/repos/{SrcRepo(project, repo)}/actions/runs?per_page=1");
            var o = r.Code is >= 200 and < 300 ? J(r)["workflow_runs"]?.AsArray().FirstOrDefault() : null;
            if (o != null)
            {
                build = o["conclusion"]?.ToString() switch { "success" => "✅", "failure" => "❌", "cancelled" => "⏹", _ => o["status"]?.ToString() == "completed" ? "•" : "⏳" };
                url = o["html_url"]!.ToString();
            }
        }
        catch { }
        return new Info(project, repo, issues.Count(i => Seen.IsNew(repo, i)), rated.Count, rated.Count == 0 ? 0 : rated.Average(i => Stars(i.Title)),
            issues.Count(i => i.Open && Kind(i.Title) == "🐞"), dl, build, url);
    }

    // ---------------- Feedback aus der Link-Zentrale ----------------

    /// <summary>Ohne Token: GitHub-Seite „Neuer Eintrag“ mit vorausgefülltem Text</summary>
    public static string IssueUrl(string title, string body) =>
        $"https://github.com/{UPDATE_REPO}/issues/new?title={Uri.EscapeDataString("Link-Zentrale: " + title)}&body={Uri.EscapeDataString(body)}";

    /// <summary>true = gesendet; false = kein Zugang (dann im Browser) – nur der eigene Token, kein eingebauter Schlüssel</summary>
    public static async Task<bool> SendFeedback(string title, string body)
    {
        var key = Token;
        if (key == "" || UPDATE_REPO == "") return false;
        var old = Token;
        try
        {
            Token = key;
            var r = await Call("POST", $"/repos/{UPDATE_REPO}/issues", new JsonObject
            {
                ["title"] = ("Link-Zentrale: " + title).Length > 200 ? ("Link-Zentrale: " + title)[..200] : "Link-Zentrale: " + title,
                ["body"] = body + "\n\n---\nApp: Link-Zentrale 1." + CurrentCode + " • Windows " + Environment.OSVersion.Version
            });
            return r.Code is >= 200 and < 300;
        }
        catch { return false; }
        finally { Token = old; }
    }

    public static string Kind(string t) => Logic.Kind(t);

    /// <summary>Login-Name zum Token</summary>
    public static async Task<string?> Login()
    {
        try { var r = await Call("GET", "/user"); return r.Code == 200 ? J(r)["login"]?.ToString() : null; } catch { return null; }
    }
}

/// <summary>Merkt sich pro Eintrag die gelesene Anzahl Antworten → „neu“-Zähler</summary>
public static class Seen
{
    static readonly string F = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Link-Zentrale", "seen.json");
    static Dictionary<string, int>? map;
    static Dictionary<string, int> M
    {
        get
        {
            if (map != null) return map;
            try { map = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(F)); } catch { }
            return map ??= new();
        }
    }
    public static bool IsNew(string repo, Issue i) => !M.TryGetValue($"{repo}#{i.Number}", out var c) || c < i.Comments;
    public static void Mark(string repo, Issue i, int comments)
    {
        M[$"{repo}#{i.Number}"] = comments;
        try { Directory.CreateDirectory(Path.GetDirectoryName(F)!); File.WriteAllText(F, JsonSerializer.Serialize(M)); } catch { }
    }
}
