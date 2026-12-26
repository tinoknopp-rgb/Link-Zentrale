using System.Diagnostics;

namespace LinkZentrale;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Nur eine Link-Zentrale: läuft schon eine, wird sie nach vorne geholt; hängt sie, wird sie beendet (kein Task-Manager nötig)
        using var mx = new Mutex(true, "Link-Zentrale-" + Environment.UserName, out var frei);
        if (!frei && !Instanz.Uebernehmen(mx)) return;
        ApplicationConfiguration.Initialize();
        Crash.Install();
        Application.Run(new MainForm());
    }
}

static class Instanz
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

    /// <summary>true = diese Instanz soll starten (die alte hing und wurde beendet); false = alte läuft gut und ist jetzt vorne</summary>
    public static bool Uebernehmen(Mutex mx)
    {
        using var ich = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(ich.ProcessName).Where(p => p.Id != ich.Id))
        {
            try
            {
                if (p.MainWindowHandle != IntPtr.Zero && p.Responding)
                {
                    if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9);   // SW_RESTORE
                    SetForegroundWindow(p.MainWindowHandle);
                    return false;
                }
                if (DateTime.Now - p.StartTime < TimeSpan.FromSeconds(15)) return false;   // startet gerade erst (Doppelklick) → nicht stören
                p.Kill(true); p.WaitForExit(5000);   // hängt oder hat kein Fenster mehr → beenden
            }
            catch { }
        }
        try { mx.WaitOne(5000); } catch (AbandonedMutexException) { }
        return true;
    }
}

public class MainForm : Form
{
    internal static readonly Color BG = Color.FromArgb(10, 37, 64), CARD = Color.FromArgb(17, 50, 90), INPUT = Color.FromArgb(8, 28, 50),
        SOFT = Color.FromArgb(169, 195, 224), BLUE = Color.FromArgb(143, 211, 255), PINK = Color.FromArgb(255, 92, 138), GREEN = Color.FromArgb(37, 211, 102);
    internal const int W = 700;

    readonly Label status = new();
    readonly Button btnUpdate;
    readonly FlowLayoutPanel linksPanel = Stack(), repoLinks = Stack(), runsPanel = Stack(), relsPanel = Stack();
    readonly ComboBox cbRepo = Combo(), cbFolder = Combo(), cbUpDir = Combo();
    readonly List<Label> targets = new();

    List<Link> links = Store.Load("cache.json"), own = Store.Load("own.json");
    List<Repo> repos = new();
    Repo? repo;
    List<string> assets = new();
    AppUpdate? update;
    Dictionary<string, Info> infos = new();
    readonly Button btnReviews = Wide("💬 Bewertungen lesen & beantworten", () => { }, CARD);

    void PickReviews()
    {
        var projs = links.Where(l => l.Project != "").GroupBy(l => l.Project).Select(g => (g.Key, Repo: RepoOf(g.ToList()))).Where(x => x.Repo != null).ToList();
        if (projs.Count == 0) { SetStatus("Noch keine Projekte geladen – oben ↻ klicken"); return; }
        var m = new ContextMenuStrip { Font = new Font("Segoe UI", 11) };
        foreach (var (p, r) in projs)
        {
            var n = infos.GetValueOrDefault(p)?.Unread ?? 0;
            m.Items.Add($"📦 {p}" + (n > 0 ? Tr.T($"   ({n} neu)") : ""), null, (_, _) =>
            {
                using (var f = new ReviewsForm(p, r!)) f.ShowDialog(this);
                _ = CountBadges();
            });
        }
        m.Show(btnReviews, new Point(0, btnReviews.Height));
    }

    static string? RepoOf(List<Link> ls) =>
        ls.Select(l => System.Text.RegularExpressions.Regex.Match(l.Url, @"github\.com/([^/]+/[^/]+)/releases")).FirstOrDefault(m => m.Success)?.Groups[1].Value;

    async Task CountBadges()
    {
        // alle Projekte gleichzeitig abfragen statt nacheinander
        var proj = links.Where(l => l.Project != "").GroupBy(l => l.Project).Select(g => (g.Key, Repo: RepoOf(g.ToList()))).Where(x => x.Repo != null).ToList();
        var res = await Task.WhenAll(proj.Select(async x => { try { return await Gh.ProjectInfo(x.Key, x.Repo!); } catch { return null; } }));
        var m = res.Where(i => i != null).ToDictionary(i => i!.Project, i => i!);
        infos = m;
        var total = m.Values.Sum(i => i.Unread);
        var bad = m.Values.Where(i => i.Build == "❌").Select(i => i.Project).ToList();
        if (bad.Count > 0) SetStatus("❌ Build fehlgeschlagen: " + string.Join(", ", bad), true);
        btnReviews.Text = Tr.T(total > 0 ? $"💬 Bewertungen – {total} neu" : "💬 Bewertungen lesen & beantworten");
        btnReviews.BackColor = total > 0 ? PINK : CARD; btnReviews.ForeColor = total > 0 ? BG : Color.White;
        Text = $"Link-Zentrale 1.{Gh.CurrentCode}" + (total > 0 ? Tr.T($"  •  💬 {total} neu") : "");
        RenderLinks();
    }

    public MainForm()
    {
        Text = $"Link-Zentrale 1.{Gh.CurrentCode}";
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }
        BackColor = BG; ForeColor = Color.White; Font = new Font("Segoe UI", 10);
        ClientSize = new Size(W + 60, 860); MinimumSize = new Size(W + 60, 500);
        StartPosition = FormStartPosition.CenterScreen;

        // ---------- Kopfzeile ----------
        var head = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = BG, Padding = new Padding(16, 10, 16, 6) };
        var title = Lbl("Link-Zentrale", 22, true);
        title.Location = new Point(14, 6);
        status.AutoSize = true; status.ForeColor = SOFT; status.Location = new Point(18, 56); status.Text = "Aktualisiere …";
        status.MaximumSize = new Size(W - 120, 0);
        var refresh = Btn("↻", async () => await RefreshAll(), BLUE);
        refresh.Location = new Point(W - 20, 14);
        btnUpdate = Btn("⬆ Update", async () => await DoUpdate(), PINK);
        btnUpdate.Location = new Point(W - 150, 14); btnUpdate.Visible = false;
        head.Controls.AddRange(new Control[] { title, status, refresh, btnUpdate });

        // ---------- Reiter ----------
        var tabs = new TabControl { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11, FontStyle.Bold), Padding = new Point(16, 6) };
        var tLinks = new TabPage(Tr.T("🔗 Links")) { BackColor = BG };
        var tTools = new TabPage(Tr.T("🛠 Werkzeuge")) { BackColor = BG };
        tLinks.Controls.Add(Page(BuildLinks()));
        // Werkzeuge erst beim ersten Öffnen bauen (hunderte Steuerelemente) – das Fenster ist so beim Start sofort da
        var toolsGebaut = false;
        tabs.Selecting += (_, e) =>
        {
            if (toolsGebaut || e.TabPage != tTools) return;
            toolsGebaut = true;
            UseWaitCursor = true; tTools.SuspendLayout();
            try { tTools.Controls.Add(Page(BuildTools())); }
            finally { tTools.ResumeLayout(); UseWaitCursor = false; }
            if (cbRepo.SelectedItem is Repo r && repo == null) { repo = r; _ = LoadRepo(); } else UpdateTargets();
        };
        tabs.TabPages.AddRange(new[] { tLinks, tTools });

        Controls.Add(tabs);
        Controls.Add(head);

        btnReviews.ForeColor = Color.White;
        btnReviews.Click += (_, _) => PickReviews();
        RenderLinks();
        var timer = new System.Windows.Forms.Timer { Interval = 15 * 60_000 };
        timer.Tick += async (_, _) => { await CheckUpdate(); await KommentareCheck(false); };
        timer.Start();
        // Beim Zurückholen des Fensters höchstens alle 10 Min. nach Updates schauen (nicht bei jedem Klick ins Fenster)
        var letzteUpdatePruefung = DateTime.MinValue;
        Activated += async (_, _) =>
        {
            if (update != null || DateTime.Now - letzteUpdatePruefung < TimeSpan.FromMinutes(10)) return;
            letzteUpdatePruefung = DateTime.Now; await CheckUpdate();
        };
        // Erst nach dem Anzeigen laden: Fenster ist sofort da und bedienbar, Daten kommen nach
        Shown += async (_, _) =>
        {
            letzteUpdatePruefung = DateTime.Now;
            Gh.Token = Store.Token;
            await EnsureOwner();
            await RefreshAll();
            _ = Crash.SendPending();
            if (Gh.Token != "") { await Run("Anmelden", Gh.Me); await LoadRepos(); }
        };
    }

    // ======================= Bausteine =======================

    internal static FlowLayoutPanel Stack() => new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = new Padding(0), BackColor = Color.Transparent };

    internal static FlowLayoutPanel Page(params Control[] cs)
    {
        var p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14), BackColor = BG };
        p.Controls.AddRange(cs);
        return p;
    }

    internal static Label Lbl(string t, float size = 10, bool bold = false, Color? c = null) => new()
    {
        Text = Tr.T(t), AutoSize = true, MaximumSize = new Size(W - 30, 0), ForeColor = c ?? Color.White, BackColor = Color.Transparent,
        Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular), Margin = new Padding(3, 4, 3, 2)
    };

    /// <summary>Namen für reine Symbol-Knöpfe (Screenreader + Tooltip)</summary>
    static readonly Dictionary<string, string> SymbolNamen = new()
    {
        ["📋"] = "Kopieren", ["↗"] = "Öffnen", ["📧"] = "Per E-Mail senden", ["🔁"] = "Build wiederholen", ["⏹"] = "Build abbrechen",
        ["🔍"] = "Build-Fehler ansehen", ["🗑"] = "Löschen", ["↻"] = "Neu laden", ["✔"] = "Als erledigt markieren", ["↺"] = "Wieder öffnen"
    };
    static readonly ToolTip Tipp = new();

    internal static Button Btn(string t, Action a, Color? c = null, int w = 0)
    {
        var b = new Button
        {
            Text = Tr.T(t), Height = 38, FlatStyle = FlatStyle.Flat, BackColor = c ?? BLUE, ForeColor = Hell(c ?? BLUE) ? BG : Color.White, Cursor = Cursors.Hand,
            Font = new Font("Segoe UI", 10, FontStyle.Bold), Margin = new Padding(3), Padding = new Padding(8, 2, 8, 2)
        };
        b.FlatAppearance.BorderSize = 0;
        if (w > 0) b.Width = w; else { b.AutoSize = true; b.AutoSizeMode = AutoSizeMode.GrowAndShrink; b.MinimumSize = new Size(0, 38); }
        b.Click += (_, _) => a();
        if (SymbolNamen.TryGetValue(t.Trim(), out var name)) { b.AccessibleName = Tr.T(name); Tipp.SetToolTip(b, Tr.T(name)); b.MinimumSize = new Size(44, 38); }
        else b.AccessibleName = Tr.T(t);
        return b;
    }

    /// <summary>Heller Hintergrund → dunkle Schrift, dunkler → weiße (Kontrast ≥ 4,5:1)</summary>
    static bool Hell(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255 > 0.45;

    internal static Button Wide(string t, Action a, Color? c = null) => Btn(t, a, c, W - 30);

    internal static FlowLayoutPanel Row(params Control[] cs)
    {
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, MaximumSize = new Size(W - 20, 0), Margin = new Padding(0), BackColor = Color.Transparent };
        p.Controls.AddRange(cs);
        return p;
    }

    internal static TextBox Txt(string ph, bool pw = false) => new()
    {
        PlaceholderText = Tr.T(ph), UseSystemPasswordChar = pw, Width = W - 30, BackColor = INPUT, ForeColor = Color.White,
        BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 11), Margin = new Padding(3)
    };

    static ComboBox Combo() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = W - 80, BackColor = INPUT, ForeColor = Color.White,
        FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 11), Margin = new Padding(3)
    };

    internal static FlowLayoutPanel Card(string title)
    {
        var c = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = CARD,
            Padding = new Padding(10), Margin = new Padding(0, 6, 0, 6), MinimumSize = new Size(W, 0)
        };
        if (title != "") c.Controls.Add(Lbl(title, 13, true));
        return c;
    }

    internal static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    void Copy(string text)
    {
        try { Clipboard.SetText(text); SetStatus("✅ Kopiert – jetzt einfügen und senden"); } catch { SetStatus("❌ Zwischenablage belegt – nochmal versuchen", true); }
    }

    internal static void Mail(string subject, string body) =>
        Open($"mailto:?subject={Uri.EscapeDataString(subject)}&body={Uri.EscapeDataString(body)}");

    void SetStatus(string s, bool err = false) { s = Tr.T(s); status.Text = s; status.ForeColor = err || s.StartsWith("❌") ? PINK : SOFT; }

    async Task Run(string label, Func<Task<string>> f)
    {
        SetStatus($"⏳ {label} …");
        UseWaitCursor = true;
        try { SetStatus(await f()); }
        catch (Exception e) { SetStatus("❌ " + e.Message, true); }
        finally { UseWaitCursor = false; }
    }

    static string? Prompt(string title, string label, bool pw = false)
    {
        using var f = new Form
        {
            Text = Tr.T(title), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(460, 150), MaximizeBox = false, MinimizeBox = false, BackColor = BG, ForeColor = Color.White, Font = new Font("Segoe UI", 10)
        };
        var l = new Label { Text = Tr.T(label), AutoSize = true, Location = new Point(14, 14), MaximumSize = new Size(430, 0) };
        var t = new TextBox { Location = new Point(14, 50), Width = 430, UseSystemPasswordChar = pw, BackColor = INPUT, ForeColor = Color.White, BorderStyle = BorderStyle.FixedSingle };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(270, 100), Width = 80, BackColor = BLUE, ForeColor = BG, FlatStyle = FlatStyle.Flat };
        var no = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, Location = new Point(360, 100), Width = 84, FlatStyle = FlatStyle.Flat };
        f.Controls.AddRange(new Control[] { l, t, ok, no });
        f.AcceptButton = ok; f.CancelButton = no;
        return (Besitzer is { } b ? f.ShowDialog(b) : f.ShowDialog()) == DialogResult.OK ? t.Text.Trim() : null;
    }

    /// <summary>Fenster für Rückfragen – damit Dialoge nie hinter dem Hauptfenster verschwinden (App wirkt sonst „eingefroren“)</summary>
    internal static IWin32Window? Besitzer => Form.ActiveForm ?? Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Visible);

    internal static bool Ask(string q) => (Besitzer is { } b ? MessageBox.Show(b, Tr.T(q), "Link-Zentrale", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
        : MessageBox.Show(Tr.T(q), "Link-Zentrale", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)) == DialogResult.Yes;

    // ======================= Reiter 1: Links =======================

    Control BuildLinks()
    {
        var s = Stack();
        s.Controls.Add(Row(
            Btn("⭐ Feedback geben", () => { using var f = new FeedbackForm(); f.ShowDialog(this); }, Color.FromArgb(255, 201, 77)),
            Btn("❓ Anleitung", () => { if (Gh.UPDATE_REPO != "") Open($"https://github.com/{Gh.UPDATE_REPO}#readme"); }, SOFT),
            Btn(Tr.En ? "🇩🇪 Deutsch" : "🇬🇧 English", () => Tr.Set(!Tr.En), SOFT)));
        s.Controls.Add(Lbl("GitHub", 14, true));
        s.Controls.Add(Row(
            Btn("👤 Mein Konto", () => Open($"https://github.com/{Gh.USER}")),
            Btn("📚 Alle Repos", () => Open($"https://github.com/{Gh.USER}?tab=repositories")),
            Btn("🔔 Mitteilungen", () => Open("https://github.com/notifications")),
            Btn("🔑 Tokens", () => Open("https://github.com/settings/tokens"))));
        s.Controls.Add(btnReviews);
        s.Controls.Add(Lbl("Download-Links", 14, true));
        s.Controls.Add(Wide("📋 Alle Links auf einmal kopieren", () =>
            Copy(string.Join("\r\n\r\n", links.Concat(own).Where(l => !l.IsMeta).Select(l => Strip(l.Name) + ":\r\n" + l.Url))), PINK));
        s.Controls.Add(linksPanel);
        s.Controls.Add(Wide("➕ Eigenen Link hinzufügen", () =>
        {
            var n = Prompt("Eigener Link", "Name:"); if (string.IsNullOrWhiteSpace(n)) return;
            var u = Prompt("Eigener Link", "Adresse (https://…):"); if (u == null || !u.StartsWith("http")) return;
            own.Add(new Link("🔗 " + n, u, "", true)); Store.Save("own.json", own); RenderLinks();
        }, CARD));
        var hint = Lbl("Neue Apps in öffentlichen Repos mit Release erscheinen hier automatisch.", 9, false, SOFT);
        s.Controls.Add(hint);
        return s;
    }

    static string Strip(string name) => name.Contains(' ') ? name[(name.IndexOf(' ') + 1)..] : name;

    void RenderLinks()
    {
        linksPanel.SuspendLayout();
        linksPanel.Controls.Clear();
        foreach (var g in links.Concat(own).GroupBy(l => l.Own ? "Eigene Links" : (l.Project == "" ? "Sonstiges" : l.Project)))
        {
            var proj = g.Key; var ls = g.ToList();
            var h = Card("📦 " + proj);
            h.BackColor = Color.FromArgb(27, 74, 128); h.Margin = new Padding(0, 16, 0, 4);
            if (proj != "Eigene Links")
            {
                var repoP = RepoOf(ls);
                var inf = infos.GetValueOrDefault(proj);
                if (inf != null)
                {
                    var parts = new List<string>();
                    if (inf.Build != "") parts.Add(inf.Build + " Build");
                    parts.Add($"⬇ {inf.Downloads} Downloads");
                    if (inf.Ratings > 0) parts.Add($"★ {inf.Avg:0.0} ({inf.Ratings})");
                    if (inf.Bugs > 0) parts.Add($"🐞 {inf.Bugs} offene Fehler");
                    var st = Lbl(string.Join("  •  ", parts), 10, true);
                    if (inf.BuildUrl != "") { st.Cursor = Cursors.Hand; st.Click += (_, _) => Open(inf.BuildUrl); }
                    h.Controls.Add(st);
                }
                if (repoP != null)
                {
                    var n = inf?.Unread ?? 0;
                    h.Controls.Add(Btn(n > 0 ? $"💬 Bewertungen  ({n} neu)" : "💬 Bewertungen", () =>
                    {
                        using (var f = new ReviewsForm(proj, repoP)) f.ShowDialog(this);
                        _ = CountBadges();
                    }, n > 0 ? PINK : SOFT));
                }
                h.Controls.Add(Lbl("Test-Link zum Weitergeben – fertige Nachricht mit Anleitung", 9, false, SOFT));
                h.Controls.Add(Row(
                    Btn("📋 Test-Nachricht kopieren", () => Copy(Gh.TestMsg(proj, ls))),
                    Btn("📧 Per E-Mail an Tester", () => Mail(Tr.T($"Bitte teste: {proj}"), Gh.TestMsg(proj, ls)), GREEN),
                    Btn("🔳 QR-Code", () =>
                    {
                        var main = ls.FirstOrDefault(l => l.Url.EndsWith(".apk")) ?? ls.FirstOrDefault(l => !l.Name.Contains("Infoseite"));
                        if (main != null) using (var q = new QrForm(proj, main.Url)) q.ShowDialog(this);
                    }, SOFT)));
            }
            linksPanel.Controls.Add(h);
            var desc = ls.FirstOrDefault(l => l.Url.StartsWith("desc:"));
            if (desc != null) h.Controls.Add(Lbl(desc.Name, 10, false, SOFT));
            foreach (var l in ls.Where(l => !l.IsMeta).DistinctBy(l => l.Url + l.Own))   // doppelte Links nur einmal zeigen
            {
                var c = Card("");
                c.Controls.Add(Lbl(l.Name, 12, true));
                if (l.Info != "") c.Controls.Add(Lbl(l.Info, 9, false, SOFT));
                c.Controls.Add(Lbl(l.Url, 9, false, SOFT));
                var row = Row(
                    Btn("📋 Kopieren", () => Copy(l.Url)),
                    Btn("📧 Senden", () => Mail(Strip(l.Name), Strip(l.Name) + ": " + l.Url), GREEN),
                    Btn("↗ Öffnen", () => Open(l.Url), SOFT));
                if (l.Own) row.Controls.Add(Btn("🗑", () => { own.Remove(l); Store.Save("own.json", own); RenderLinks(); }, PINK));
                c.Controls.Add(row);
                linksPanel.Controls.Add(c);
            }
        }
        linksPanel.ResumeLayout();
    }

    /// <summary>Konto festlegen: aus dem Token, aus alten Daten oder durch Nachfragen</summary>
    async Task EnsureOwner()
    {
        if (Store.Owner != "") return;
        var guess = Gh.Token != "" ? await Gh.Login() : null;
        guess ??= links.Select(l => System.Text.RegularExpressions.Regex.Match(l.Url, @"github\.com/([^/]+)/")).FirstOrDefault(m => m.Success)?.Groups[1].Value;
        if (string.IsNullOrEmpty(guess)) guess = Prompt("Link-Zentrale", "Welches GitHub-Konto soll angezeigt werden? (Name)");
        if (!string.IsNullOrWhiteSpace(guess)) Store.Owner = guess;
    }

    async Task RefreshAll()
    {
        SetStatus("Aktualisiere …");
        try
        {
            links = await Gh.Downloads(); Store.Save("cache.json", links); RenderLinks();
            SetStatus("✅ Aktuell");
            await CountBadges();
        }
        catch { SetStatus("Offline – letzter Stand"); }
        await CheckUpdate();
    }

    int askedFor = 0;

    /// <summary>Nach neuer Version schauen – beim Start, alle 15 Minuten und beim Zurückholen des Fensters</summary>
    async Task CheckUpdate()
    {
        AppUpdate? u = null;
        try { u = await Gh.SelfUpdate(); } catch { }
        if (u == null) return;
        update = u;
        btnUpdate.Text = Tr.T("⬆ Jetzt aktualisieren") + $" ({u.Name.Replace("Link-Zentrale ", "")})";
        btnUpdate.Left = W - 30 - btnUpdate.Width; btnUpdate.Visible = true; btnUpdate.BringToFront();
        SetStatus($"⬆ Neue Version {u.Name}");
        if (askedFor != u.Code)
        {
            askedFor = u.Code;
            await DoUpdate();   // fragt einmal pro Version: „jetzt installieren?“
        }
    }

    async Task DoUpdate()
    {
        if (update == null || !Ask($"Neue Version „{update.Name}“ jetzt installieren?\nDie Link-Zentrale startet danach neu.")) return;
        await Run("Lade Update", async () => { await Gh.InstallUpdate(update); return "Neustart …"; });
    }

    // ======================= Reiter 2: Werkzeuge =======================

    Label Target() { var l = Lbl("Repo: – erst in Maske 2 wählen –", 9, false, SOFT); targets.Add(l); return l; }

    Control BuildTools()
    {
        var s = Stack();
        s.Controls.Add(BuildAuftrag());
        s.Controls.Add(BuildNeueApp());
        s.Controls.Add(BuildCheck());
        s.Controls.Add(BuildListe());

        // 1 — Token
        var c1 = Card("1 🔑 Token");
        c1.Controls.Add(Lbl("„Neuen Token erstellen“ öffnet GitHub mit fertig ausgefüllter Maske. Dort nur Ablauf wählen → Generate token → kopieren → hier einfügen.", 9, false, SOFT));
        var tbToken = Txt("Token hier einfügen (ghp_…)", true); tbToken.Text = Store.Token;
        c1.Controls.Add(Wide("🆕 Neuen Token erstellen", () => Open(Gh.TOKEN_URL)));
        c1.Controls.Add(tbToken);
        c1.Controls.Add(Row(
            Btn("💾 Speichern & prüfen", async () =>
            {
                Store.Token = tbToken.Text.Trim(); Gh.Token = tbToken.Text.Trim();
                await Run("Prüfen", Gh.Me); await LoadRepos();
            }),
            Btn("📋 Kopieren", () => { if (tbToken.Text != "") Copy(tbToken.Text); }),
            Btn("Token-Liste / löschen", () => Open("https://github.com/settings/tokens"), SOFT),
            Btn("Aus App entfernen", () =>
            {
                tbToken.Text = ""; Store.Token = ""; Gh.Token = ""; repos.Clear(); repo = null; cbRepo.Items.Clear(); SetStatus("Token aus der App entfernt");
            }, PINK)));
        s.Controls.Add(c1);

        // Konto
        var cA = Card("👤 Konto");
        cA.Controls.Add(Lbl("Diese App zeigt die Projekte dieses GitHub-Kontos.", 9, false, SOFT));
        var tbOwner = Txt("GitHub-Konto (Name)"); tbOwner.Text = Store.Owner;
        cA.Controls.Add(tbOwner);
        cA.Controls.Add(Wide("Konto übernehmen", async () =>
        {
            if (tbOwner.Text.Trim() == "") return;
            Store.Owner = tbOwner.Text.Trim(); SetStatus("✅ Konto: " + Store.Owner); await RefreshAll();
        }));
        var chkPromo = new CheckBox { Text = Tr.T("„Gesendet mit Link-Zentrale“ unter Tester-Nachrichten"), Checked = Store.Promo, AutoSize = true, ForeColor = Color.White, Margin = new Padding(3, 6, 3, 6) };
        chkPromo.CheckedChanged += (_, _) => Store.Promo = chkPromo.Checked;
        cA.Controls.Add(chkPromo);
        s.Controls.Add(cA);

        // 2 — Repo & Links
        var c2 = Card("2 📁 Repo & Links");
        cbRepo.SelectedIndexChanged += async (_, _) => { if (cbRepo.SelectedItem is Repo r) { repo = r; await LoadRepo(); } };
        c2.Controls.Add(Row(cbRepo, Btn("↻", async () => await LoadRepos())));
        c2.Controls.Add(repoLinks);
        s.Controls.Add(c2);

        // 3 — Neues Repo
        var c3 = Card("3 ➕ Neues Repo");
        var tbName = Txt("Name (z. B. MeinTV)"); var tbDesc = Txt("Beschreibung (optional)");
        var chkPriv = new CheckBox { Text = "🔒 Privat (aus = öffentlich, für Downloads ohne Anmeldung)", Checked = true, AutoSize = true, ForeColor = Color.White, Margin = new Padding(3, 6, 3, 6) };
        c3.Controls.AddRange(new Control[] { tbName, tbDesc, chkPriv });
        c3.Controls.Add(Wide("Repo anlegen", async () =>
        {
            var n = tbName.Text.Trim().Replace(' ', '-'); if (n == "") return;
            await Run("Anlegen", () => Gh.CreateRepo(n, tbDesc.Text.Trim(), chkPriv.Checked));
            tbName.Text = ""; tbDesc.Text = ""; await LoadRepos();
        }));
        s.Controls.Add(c3);

        // 4 — Secret
        var c4 = Card("4 🔐 Secret eintragen");
        c4.Controls.Add(Target());
        var tbSName = Txt("Name"); tbSName.Text = "UPDATE_TOKEN"; tbSName.CharacterCasing = CharacterCasing.Upper;
        var tbSVal = Txt("Wert", true);
        c4.Controls.Add(Row(new[] { "UPDATE_TOKEN", "FEEDBACK_TOKEN", "KEYSTORE_PASS", "KEYSTORE_B64" }
            .Select(n => (Control)Btn(n, () => tbSName.Text = n, SOFT)).ToArray()));
        c4.Controls.AddRange(new Control[] { tbSName, tbSVal });
        c4.Controls.Add(Row(
            Btn("🔑 Gespeicherten Token als Wert einsetzen", () => tbSVal.Text = Store.Token, SOFT),
            Btn("📂 Wert aus Datei…", () =>
            {
                using var d = new OpenFileDialog { Title = "Datei wählen (z. B. .jks wird automatisch Base64)" };
                if (d.ShowDialog() != DialogResult.OK) return;
                var bytes = File.ReadAllBytes(d.FileName);
                tbSVal.Text = d.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? File.ReadAllText(d.FileName).Trim() : Convert.ToBase64String(bytes);
            }, SOFT)));
        c4.Controls.Add(Wide("Secret speichern", async () =>
        {
            if (repo == null || tbSName.Text.Trim() == "" || tbSVal.Text == "") { SetStatus("❌ Repo, Name und Wert ausfüllen", true); return; }
            var r = repo; var n = tbSName.Text.Trim().Replace(' ', '_'); var v = tbSVal.Text.Trim();
            await Run("Secret speichern", () => Gh.SetSecret(r, n, v)); tbSVal.Text = "";
        }));
        s.Controls.Add(c4);

        // 5 — Ordner
        var c5 = Card("5 📂 Ordner im Repo");
        c5.Controls.Add(Target());
        var tbFolder = Txt("Neuer Ordner (z. B. dateien/bilder)");
        c5.Controls.Add(tbFolder);
        c5.Controls.Add(Wide("Ordner anlegen", async () =>
        {
            if (repo == null || tbFolder.Text.Trim() == "") return;
            var r = repo; var p = tbFolder.Text;
            await Run("Ordner anlegen", () => Gh.CreateFolder(r, p)); tbFolder.Text = ""; await LoadRepo();
        }));
        c5.Controls.Add(Lbl("Ordner zum Löschen:", 9, false, SOFT));
        c5.Controls.Add(cbFolder);
        c5.Controls.Add(Wide("🗑 Ordner löschen", async () =>
        {
            if (repo == null || cbFolder.SelectedItem is not string f) return;
            if (!Ask($"Ordner „{f}“ mit allem Inhalt löschen?\nDas kann nicht rückgängig gemacht werden.")) return;
            var r = repo;
            await Run("Ordner löschen", () => Gh.DeleteFolder(r, f)); await LoadRepo();
        }, PINK));
        s.Controls.Add(c5);

        // 9 — Dateien hochladen
        var c9 = Card("6 📤 Dateien hochladen");
        c9.Controls.Add(Target());
        c9.Controls.Add(Lbl("Zielordner:", 9, false, SOFT));
        cbUpDir.Items.Add("(Hauptordner)"); cbUpDir.SelectedIndex = 0;
        c9.Controls.Add(cbUpDir);
        string[] upFiles = Array.Empty<string>();
        var lbUp = Lbl("Noch keine Dateien gewählt", 9, false, Color.White);
        c9.Controls.Add(Wide("📎 Dateien auswählen", () =>
        {
            using var d = new OpenFileDialog { Multiselect = true, Title = Tr.T("Dateien zum Hochladen") };
            if (d.ShowDialog() != DialogResult.OK) return;
            upFiles = d.FileNames;
            lbUp.Text = Tr.T($"{upFiles.Length} Datei(en): ") + string.Join(", ", upFiles.Select(Path.GetFileName));
        }));
        c9.Controls.Add(lbUp);
        c9.Controls.Add(Wide("📤 Hochladen", async () =>
        {
            if (repo == null || upFiles.Length == 0) return;
            var r = repo; var files = upFiles;
            var dir = cbUpDir.SelectedIndex > 0 ? cbUpDir.SelectedItem as string ?? "" : "";
            await Run("Hochladen", async () =>
            {
                var res = new List<string>();
                foreach (var f in files)
                    try { res.Add(await Gh.UploadFile(r, dir, Path.GetFileName(f), await File.ReadAllBytesAsync(f))); }
                    catch (Exception e) { res.Add($"❌ {Path.GetFileName(f)}: {e.Message}"); }
                return string.Join("\n", res);
            });
            upFiles = Array.Empty<string>(); lbUp.Text = Tr.T("Noch keine Dateien gewählt"); await LoadRepo();
        }, PINK));
        c9.Controls.Add(Lbl("Gleicher Name = neue Version, die alte bleibt im Verlauf.", 9, false, SOFT));
        s.Controls.Add(c9);

        // 6 — Builds
        var c6 = Card("7 🚀 Builds");
        c6.Controls.Add(Target());
        c6.Controls.Add(Row(
            Btn("🚀 Neu bauen", async () => { if (repo != null) { var r = repo; await Run("Build starten", () => Gh.Build(r)); } }),
            Btn("↻ Liste laden", async () => await LoadRuns())));
        c6.Controls.Add(runsPanel);
        s.Controls.Add(c6);

        // 7 — Releases
        var c7 = Card("8 📦 Versionen (Releases)");
        c7.Controls.Add(Target());
        c7.Controls.Add(Wide("↻ Versionen laden", async () => await LoadRels()));
        c7.Controls.Add(relsPanel);
        s.Controls.Add(c7);

        // 10 — Repo-Einstellungen
        var c10 = Card("9 ⚙️ Repo-Einstellungen");
        c10.Controls.Add(Target());
        var chkPub = new CheckBox { Text = "🌍 Öffentlich", AutoSize = true, ForeColor = Color.White, Margin = new Padding(3, 6, 3, 6) };
        var tbMDesc = Txt("Beschreibung"); var tbTopics = Txt("Themen, mit Komma (z. B. android, github)"); var tbHome = Txt("Webseite (optional)");
        c10.Controls.Add(Wide("↻ Einstellungen laden", async () =>
        {
            if (repo == null) return; var r = repo;
            await Run("Einstellungen laden", async () =>
            {
                var m = await Gh.GetMeta(r);
                chkPub.Checked = !m.Private; tbMDesc.Text = m.Description; tbTopics.Text = string.Join(", ", m.Topics); tbHome.Text = m.Homepage;
                return "✅ " + r.Name;
            });
        }));
        c10.Controls.AddRange(new Control[] { chkPub, tbMDesc, tbTopics, tbHome });
        c10.Controls.Add(Lbl("Öffentlich = jeder kann den Code sehen. Vorher sicherstellen, dass keine Passwörter im Repo liegen.", 9, false, SOFT));
        c10.Controls.Add(Wide("💾 Einstellungen speichern", async () =>
        {
            if (repo == null) return; var r = repo;
            if (r.Private && chkPub.Checked && !Ask($"{r.Name} öffentlich machen?")) return;
            await Run("Speichern", () => Gh.SaveMeta(r, !chkPub.Checked, tbMDesc.Text.Trim(), Logic.Topics(tbTopics.Text), tbHome.Text.Trim()));
            await LoadRepos();
        }, PINK));
        s.Controls.Add(c10);

        // 8 — Repo löschen
        var c8 = Card("10 🗑 Repo löschen");
        c8.Controls.Add(Lbl("Löscht das in Maske 2 gewählte Repo endgültig. Zur Sicherheit musst du den Namen eintippen.", 9, false, SOFT));
        c8.Controls.Add(Lbl("Braucht einen Token mit Recht „delete_repo“:", 9, false, SOFT));
        c8.Controls.Add(Btn("🔑 Token mit Lösch-Recht erstellen", () => Open(Gh.TOKEN_URL_DELETE), SOFT));
        c8.Controls.Add(Target());
        c8.Controls.Add(Wide("Repo löschen", async () =>
        {
            if (repo == null) return;
            var r = repo;
            var typed = Prompt("Repo löschen", $"Repo {r.Full} endgültig löschen?\nZum Bestätigen „{r.Name}“ eintippen:");
            if (typed != r.Name) { if (typed != null) SetStatus("❌ Name stimmt nicht – nichts gelöscht", true); return; }
            await Run("Repo löschen", () => Gh.DeleteRepo(r)); repo = null; await LoadRepos();
        }, PINK));
        s.Controls.Add(c8);
        return Reiter(s);
    }

    /// <summary>Werkzeuge in 4 Bereiche statt einer langen Seite. Karten bleiben erhalten (laufende Aufträge, Eingaben), nur ausgeblendet.</summary>
    Control Reiter(FlowLayoutPanel alle)
    {
        var karten = alle.Controls.Cast<Control>().ToList();
        alle.Controls.Clear();
        // Reihenfolge in BuildTools: Auftrag, Neue App, Check, Liste, Token, Konto, danach die Repo-Masken
        var gruppen = new[] { (Name: "📥 Aufträge", Karten: karten.Take(2)), (Name: "🩺 Projekte", Karten: karten.Skip(2).Take(2)),
                              (Name: "📁 Repo", Karten: karten.Skip(6)), (Name: "👤 Konto", Karten: karten.Skip(4).Take(2)) }
            .Select(g => { var p = Stack(); p.Controls.AddRange(g.Karten.ToArray()); return (g.Name, Panel: p); }).ToList();
        var leiste = Row(); var knoepfe = new List<Button>();
        void Zeige(int i)
        {
            for (int k = 0; k < gruppen.Count; k++)
            {
                gruppen[k].Panel.Visible = k == i;
                knoepfe[k].BackColor = k == i ? BLUE : CARD; knoepfe[k].ForeColor = k == i ? BG : Color.White;
                knoepfe[k].AccessibleName = Tr.T(gruppen[k].Name) + (k == i ? Tr.T(" (ausgewählt)") : "");
            }
        }
        for (int i = 0; i < gruppen.Count; i++) { var n = i; var b = Btn(gruppen[i].Name, () => Zeige(n), CARD); knoepfe.Add(b); leiste.Controls.Add(b); }
        alle.Controls.Add(leiste);
        foreach (var g in gruppen) alle.Controls.Add(g.Panel);
        Zeige(Gh.Token == "" ? 3 : 0);
        return alle;
    }

    // ---------- 2) Neue App · 1) Projekt-Check · 5) Veröffentlichen-Liste · 6) Build-Fehler ----------
    Action<string>? setAuftrag;
    readonly FlowLayoutPanel checkPanel = Stack(), listePanel = Stack();

    Control BuildNeueApp()
    {
        var c = Card("🆕 Neue App");
        c.Controls.Add(Lbl("Legt Quell-Repo + öffentliches Update-Repo an, mit Build, Update-Funktion, Bewertung und Fehlerbericht. Danach schickt Claude nur noch den eigentlichen App-Code.", 9, false, SOFT));
        var tbN = Txt("Name (z. B. Wetter, ohne Leerzeichen)"); var tbD = Txt("Kurzbeschreibung");
        var rbA = new RadioButton { Text = "📱 Android", Checked = true, AutoSize = true, ForeColor = Color.White };
        var rbW = new RadioButton { Text = "💻 Windows", AutoSize = true, ForeColor = Color.White };
        var chkPub = new CheckBox { Text = Tr.T("🌍 Code öffentlich (Update-Repo ist immer öffentlich)"), AutoSize = true, ForeColor = Color.White, Margin = new Padding(3, 6, 3, 6) };
        c.Controls.AddRange(new Control[] { tbN, tbD, Row(rbA, rbW), chkPub });
        c.Controls.Add(Wide("🧩 Auftrag erzeugen", async () =>
        {
            var n = tbN.Text.Trim().Replace(' ', '-');
            if (!Pflege.GueltigerName(n)) { SetStatus("❌ Name: nur Buchstaben, Ziffern, „-“, mit Buchstabe am Anfang", true); return; }
            await Run("Vorlage laden", async () =>
            {
                var typ = rbW.Checked ? "windows" : "android";
                setAuftrag?.Invoke(Pflege.NeueApp(Gh.USER, n, typ, chkPub.Checked, tbD.Text.Trim(), await PflegeApi.Vorlage(typ)));
                return $"🧩 Auftrag „{n}“ steht oben unter 📥 – dort ▶ Ausführen";
            });
        }));
        return c;
    }

    Control BuildCheck()
    {
        var c = Card("🩺 Projekt-Check");
        c.Controls.Add(Lbl("Prüft jedes Projekt: Update-Repo, Version, Build, Secrets, link-zentrale.json. Was fehlt, schickst du mit einem Klick an Claude.", 9, false, SOFT));
        c.Controls.Add(Wide("🩺 Alle Projekte prüfen", async () =>
        {
            if (Gh.Token == "") { SetStatus("❌ Zuerst Token eintragen (Reiter 👤 Konto)", true); return; }
            checkPanel.Controls.Clear(); UseWaitCursor = true;
            try
            {
                var namen = Pflege.Projekte((await Gh.Repos()).Select(r => r.Name));
                var res = new List<Ergebnis>();
                for (int i = 0; i < namen.Count; i++)
                {
                    SetStatus($"⏳ Prüfe {i + 1}/{namen.Count} {namen[i]} …");
                    try { res.Add(await PflegeApi.Check(Gh.USER, namen[i])); }
                    catch (Exception e) { res.Add(new Ergebnis(namen[i], new() { new Punkt("Prüfen fehlgeschlagen", false, e.Message) }, null)); }
                }
                foreach (var e in res.OrderBy(x => x.Ampel switch { "❌" => 0, "⚠️" => 1, _ => 2 }))
                {
                    var box = Stack();
                    box.Controls.Add(Lbl($"{e.Ampel}  {e.Projekt}", 11, true));
                    foreach (var p in e.Punkte.Where(p => !p.Ok))
                        box.Controls.Add(Lbl((p.Pflicht ? "❌ " : "⚠️ ") + p.Name + (p.Hinweis != "" ? " – " + p.Hinweis : ""), 9));
                    var row = Row();
                    if (e.Ampel != "✅") row.Controls.Add(Btn("📋 Reparatur bei Claude anfragen", () => Copy(Pflege.ReparaturText(Gh.USER, e.Projekt, e.Punkte)), PINK));
                    if (e.RunId is long id) row.Controls.Add(Btn("🔍 Build-Fehler", async () => await ZeigeFehler($"{Gh.USER}/{e.Projekt}", id, $"Lauf {id}"), BLUE));
                    if (row.Controls.Count > 0) box.Controls.Add(row);
                    checkPanel.Controls.Add(box);
                }
                var bad = res.Count(x => x.Ampel == "❌");
                SetStatus(bad == 0 ? $"✅ Alle {res.Count} Projekte vollständig" : $"🩺 {bad} von {res.Count} Projekten brauchen Reparatur");
            }
            catch (Exception e) { SetStatus("❌ " + e.Message, true); }
            finally { UseWaitCursor = false; }
        }));
        c.Controls.Add(checkPanel);
        return c;
    }

    /// <summary>6) Fehlerzeilen eines Builds anzeigen, mit „An Claude schicken“</summary>
    async Task ZeigeFehler(string full, long runId, string lauf)
    {
        List<string> z;
        UseWaitCursor = true;
        try { z = await PflegeApi.Fehler(full, runId); } catch (Exception e) { z = new() { "❌ " + e.Message }; }
        finally { UseWaitCursor = false; }
        var text = Pflege.FehlerText(full, lauf, z);
        using var f = new Form { Text = "🔍 Build-Fehler: " + full, ClientSize = new Size(760, 480), StartPosition = FormStartPosition.CenterParent, BackColor = BG };
        var tbx = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 9), Text = string.Join("\r\n", z), BackColor = INPUT, ForeColor = Color.White };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, BackColor = BG };
        bar.Controls.Add(Btn("📋 An Claude schicken", () => Copy(text), PINK));
        bar.Controls.Add(Btn("Schließen", () => f.Close(), SOFT));
        f.Controls.Add(tbx); f.Controls.Add(bar);
        f.ShowDialog(this);
    }

    Control BuildListe()
    {
        var c = Card("📣 Veröffentlichen-Liste");
        c.Controls.Add(Lbl("Füllt sich automatisch aus Aufträgen. ⏳ = noch selbst abschicken (Formular), danach ✔ klicken und Link zum Beitrag eintragen – dann meldet die App neue Kommentare.", 9, false, SOFT));
        c.Controls.Add(Row(
            Btn("💬 Kommentare prüfen", async () => await KommentareCheck(true)),
            Btn("↻", RenderListe, SOFT)));
        c.Controls.Add(listePanel);
        RenderListe();
        return c;
    }

    void RenderListe()
    {
        listePanel.SuspendLayout(); listePanel.Controls.Clear();
        var l = Liste.Alle();
        if (l.Count == 0) listePanel.Controls.Add(Lbl("Noch leer – kommt mit dem ersten Veröffentlichen-Auftrag.", 9, false, SOFT));
        foreach (var g in l.GroupBy(e => e.App))
        {
            listePanel.Controls.Add(Lbl($"📦 {g.Key}  ({g.Count(e => e.Status == "ok")}/{g.Count()} erledigt)", 11, true));
            foreach (var e in g.OrderBy(e => e.Datum))
            {
                var row = Row(Lbl((e.Status == "ok" ? "✅ " : "⏳ ") + e.Ziel + $"  ·  {e.Datum}" + (e.Kommentare >= 0 ? $"  ·  💬 {e.Kommentare}" : ""), 10));
                row.Controls[0].MaximumSize = new Size(W - 220, 0);
                if (e.Link != "") row.Controls.Add(Btn("↗", () => Open(e.Link), SOFT, 44));
                row.Controls.Add(Btn(e.Status == "ok" ? "↺" : "✔", async () =>
                {
                    var neu = e with { Status = e.Status == "ok" ? "offen" : "ok" };
                    if (neu.Status == "ok")
                    {
                        var u = Prompt("✔ " + e.Ziel + " erledigt", "Link zu deinem Beitrag (Reddit, Hacker News, GitHub …) – dann meldet die App neue Kommentare. Leer lassen geht auch:");
                        if (!string.IsNullOrWhiteSpace(u) && u.StartsWith("http")) { int n; try { n = await PflegeApi.Kommentare(u); } catch { n = -1; } neu = neu with { Link = u, Kommentare = n }; }
                    }
                    Liste.Merken(neu); RenderListe();
                }, GREEN, 44));
                row.Controls.Add(Btn("🗑", () => { Liste.Speichern(Liste.Alle().Where(x => x.Key != e.Key).ToList()); RenderListe(); }, PINK, 44));
                listePanel.Controls.Add(row);
            }
        }
        listePanel.ResumeLayout();
    }

    async Task KommentareCheck(bool manual)
    {
        if (Liste.Alle().All(e => e.Link == "")) { if (manual) SetStatus("💬 Noch keine Beiträge mit Link in der Liste"); return; }
        try
        {
            var neu = await Liste.NeueKommentare();
            RenderListe();
            if (neu.Count > 0) { SetStatus("💬 Neue Kommentare: " + string.Join(", ", neu.Select(x => $"{x.E.App} · {x.E.Ziel} (+{x.Neu})"))); FlashWindow(); }
            else if (manual) SetStatus("💬 Keine neuen Kommentare");
        }
        catch (Exception e) { if (manual) SetStatus("❌ " + e.Message, true); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool FlashWindow(IntPtr h, bool invert);
    void FlashWindow() { try { if (!Focused) FlashWindow(Handle, true); } catch { } }

    // ---------- Auftrag von Claude: EIN Code-Block → alles automatisch in die richtigen Masken ----------
    readonly FlowLayoutPanel auftragPanel = Stack();

    Control BuildAuftrag()
    {
        var c = Card("📥 Auftrag von Claude");
        c.Controls.Add(Lbl("Claude schreibt dir einen Code-Block oder eine Datei (beginnt mit LZ-AUFTRAG). Kopieren und einfügen oder Datei laden – die App trägt alles selbst in die richtigen Masken ein.", 9, false, SOFT));
        var tb = new TextBox
        {
            Multiline = true, ScrollBars = ScrollBars.Vertical, Width = W - 30, Height = 110, BackColor = INPUT, ForeColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 9), Margin = new Padding(3), PlaceholderText = Tr.T("… oder hier einfügen (Strg+V)"), MaxLength = 0
        };
        Plan? plan = null;
        var btnVault = Btn($"🔐 Tresor leeren ({Store.VaultCount})", () => { }, PINK);
        int? weiterAb = null;   // 3) Fortsetzen ab Schritt (0-basiert)
        var busy = false;
        var btnGo = Btn("▶ Ausführen", () => { });
        var btnWeiter = Btn("▶ Weiter", () => { }, PINK); btnWeiter.Visible = false;
        async void Check()
        {
            auftragPanel.Controls.Clear(); plan = null; weiterAb = null; btnWeiter.Visible = false;
            if (tb.Text.Trim() == "") return;
            try
            {
                var p0 = Auftrag.Parse(tb.Text, Gh.USER);
                if (p0.Schritte.Any(x => x.Aktion == "laden"))   // 4) große Aufträge: Datei aus dem eigenen Repo nachladen
                {
                    SetStatus("⏳ Lade Auftrag-Datei …");
                    p0 = await Auftrag.Expand(p0, Gh.USER, (r, f) => PflegeApi.Datei(r, f));
                }
                plan = p0;
                auftragPanel.Controls.Add(Lbl($"„{plan.Titel}“ – {plan.Schritte.Count} Schritte:", 10, true));
                for (int i = 0; i < plan.Schritte.Count; i++) auftragPanel.Controls.Add(Lbl($"{i + 1}. {Auftrag.Describe(plan.Schritte[i])}", 9));
                SetStatus("✅ Auftrag erkannt – jetzt ▶ Ausführen");
            }
            catch (Exception e) { auftragPanel.Controls.Add(Lbl("❌ " + e.Message, 10, false, PINK)); }
        }
        setAuftrag = t => tb.Text = t;   // 2) „🆕 Neue App“ schickt seinen fertigen Auftrag hierher
        async Task Go(int ab = 0)
        {
            if (plan == null) Check();
            if (plan == null) return;
            var voll = plan;
            var p = Auftrag.Ab(voll, ab);
            btnWeiter.Visible = false;
            if (Gh.Token == "") { SetStatus("❌ Zuerst Token eintragen (Reiter 👤 Konto)", true); return; }
            var warn = Auftrag.Warnings(p);
            if (warn.Count > 0 && !Ask("Diese Schritte lassen sich nicht einfach rückgängig machen:\n" + string.Join("\n", warn.Select(w => "• " + w)) + "\n\nWirklich ausführen?")) return;
            foreach (var n in Auftrag.Needs(p).Where(n => Store.Vault(n) == ""))
            {
                var v = Prompt("Wert für den Auftrag", $"Wert für {n} (wird verschlüsselt gemerkt):", true);
                if (string.IsNullOrEmpty(v)) { SetStatus("❌ Auftrag abgebrochen – Wert fehlt", true); return; }
                Store.SetVault(n, v);
            }
            btnVault.Text = Tr.T($"🔐 Tresor leeren ({Store.VaultCount})");
            if (busy) return;
            busy = true; btnGo.Enabled = false; btnGo.Text = Tr.T("⏳ Läuft …");
            // Fortschritt: Balken + Zeile „Schritt 3 von 8 · 25 % · 0:42“ und je Schritt ○ / ⏳ / ✅ / ❌
            auftragPanel.Controls.Clear();
            int gesamt = voll.Schritte.Count, fertig = ab, aktiv = ab;
            auftragPanel.Controls.Add(Lbl($"„{voll.Titel}“ – {gesamt} Schritte:", 10, true));
            var zeilen = new List<Label>();
            for (int i = 0; i < gesamt; i++)
            {
                var z = Lbl($"{(i < ab ? "✅" : "○")}  {i + 1}. {Auftrag.Describe(voll.Schritte[i])}", 9, false, i < ab ? Color.White : SOFT);
                z.MaximumSize = new Size(W - 40, 0); zeilen.Add(z); auftragPanel.Controls.Add(z);
            }
            var bar = new ProgressBar { Width = W - 40, Height = 10, Maximum = Math.Max(gesamt, 1), Value = Math.Min(fertig, Math.Max(gesamt, 1)),
                Style = fertig == 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous, MarqueeAnimationSpeed = 30, Margin = new Padding(3, 10, 3, 3) };
            var lauf = Lbl("", 10, true, BLUE); lauf.AccessibleRole = AccessibleRole.StatusBar;
            auftragPanel.Controls.Add(bar); auftragPanel.Controls.Add(lauf);
            var uhr = System.Diagnostics.Stopwatch.StartNew();
            DateTime? warteBis = null;
            void Zeige()
            {
                var sek = (long)uhr.Elapsed.TotalSeconds;
                lauf.Text = warteBis is DateTime wb
                    ? Tr.T($"⏸ GitHub-Sperre – nächster Versuch in {Auftrag.Dauer(Math.Max(0, (long)(wb - DateTime.Now).TotalSeconds))}")
                    : Tr.T("⏳ " + Auftrag.LaufText(aktiv + 1, gesamt, fertig, sek));
                btnGo.Text = Tr.T($"⏳ Läuft … {Auftrag.Dauer(sek)}");
            }
            void Markiere(int i, string sym, Color c) { zeilen[i].Text = $"{sym}  {i + 1}. {Auftrag.Describe(voll.Schritte[i])}"; zeilen[i].ForeColor = c; zeilen[i].Font = new Font(zeilen[i].Font, sym == "⏳" ? FontStyle.Bold : FontStyle.Regular); }
            using var tick = new System.Windows.Forms.Timer { Interval = 1000 };
            tick.Tick += (_, _) => Zeige(); tick.Start();
            UseWaitCursor = true;
            var ok = true;
            for (int i = 0; i < p.Schritte.Count && ok; i++)
            {
                var st = p.Schritte[i]; var nr = $"{ab + i + 1}/{gesamt}";
                aktiv = ab + i; Markiere(aktiv, "⏳", BLUE); Zeige();
                SetStatus($"⏳ {nr} {Auftrag.Describe(st)}");
                if (i > 0 && st.Aktion == "repo") await Task.Delay(3000);   // GitHub sperrt bei vielen neuen Repos in kurzer Zeit
                for (int versuch = 0; ; versuch++)
                {
                    try
                    {
                        var res = await Step(st);
                        auftragPanel.Controls.Add(Lbl($"{nr} {res}", 9));
                        Markiere(aktiv, "✅", Color.White); fertig++;
                        bar.Style = ProgressBarStyle.Continuous; bar.Value = Math.Min(fertig, bar.Maximum); Zeige();
                        if (Pflege.EintragFuer(st, voll.Titel, res, DateTime.Now.ToString("yyyy-MM-dd")) is Eintrag ein) Liste.Merken(ein);   // 5) Veröffentlichen-Liste
                        break;
                    }
                    catch (Exception e) when (Pflege.IstSperre(e.Message) && versuch < 3)
                    {
                        auftragPanel.Controls.Add(Lbl($"⏳ {nr} GitHub-Sperre – warte 5 Min. und versuche es nochmal ({versuch + 1}/3) …", 9, false, SOFT));
                        Markiere(aktiv, "⏸", BLUE); warteBis = DateTime.Now.AddMinutes(5); Zeige();
                        await Task.Delay(TimeSpan.FromMinutes(5));
                        warteBis = null; Markiere(aktiv, "⏳", BLUE); Zeige();
                    }
                    catch (Exception e)
                    {
                        auftragPanel.Controls.Add(Lbl($"❌ {nr} {Auftrag.Describe(st)}: {e.Message}", 9, false, PINK)); ok = false;
                        Markiere(aktiv, "❌", PINK);
                        weiterAb = ab + i; btnWeiter.Text = Tr.T($"▶ Ab Schritt {ab + i + 1} weiter"); btnWeiter.Visible = true;
                        break;
                    }
                }
            }
            tick.Stop(); UseWaitCursor = false;
            var dauer = Auftrag.Dauer((long)uhr.Elapsed.TotalSeconds);
            bar.Style = ProgressBarStyle.Continuous;
            lauf.ForeColor = ok ? Color.White : PINK;
            lauf.Text = Tr.T(ok ? $"✅ Alle {gesamt} Schritte erledigt · {dauer}" : $"❌ Abgebrochen bei Schritt {aktiv + 1} · {fertig} von {gesamt} erledigt · {dauer}");
            busy = false; btnGo.Enabled = true; btnGo.Text = Tr.T("▶ Ausführen");
            SetStatus(ok ? $"✅ Auftrag „{p.Titel}“ erledigt" : "❌ Auftrag abgebrochen – siehe Liste", !ok);
            RenderListe();
            if (ok) await LoadRepos();
        }
        async Task<string> Step(Schritt st)
        {
            switch (st.Aktion)
            {
                case "repo":
                    return await Gh.Exists(st.Repo) ? $"ℹ️ Repo {Auftrag.Short(st.Repo)} gibt es schon"
                        : await Gh.CreateRepo(Auftrag.Short(st.Repo), st.S("beschreibung"), st.B("oeffentlich") != true);
                case "dateien": var m = st.S("nachricht"); return await Gh.CommitFiles(await Gh.RepoOf(st.Repo), m == "" ? "Auftrag aus der Link-Zentrale" : m, st.Dateien);
                case "ordner": return await Gh.CreateFolder(await Gh.RepoOf(st.Repo), st.S("pfad"));
                case "secret":
                    var w = st.S("wert"); var rf = Auftrag.Ref(w);
                    var v = rf == null ? w : rf.Equals("token", StringComparison.OrdinalIgnoreCase) ? Gh.Token : Store.Vault(rf);
                    if (v == "") throw new Exception("Wert fehlt");
                    return await Gh.SetSecret(await Gh.RepoOf(st.Repo), st.S("name").ToUpperInvariant(), v);
                case "einstellungen": return await Gh.PatchMeta(await Gh.RepoOf(st.Repo), st);
                case "build":
                    var r = await Gh.RepoOf(st.Repo);
                    try { return await Gh.Build(r); } catch { await Task.Delay(6000); return await Gh.Build(r); }   // neuer Workflow braucht kurz
                case "neueste": { var rr = await Gh.RepoOf(st.Repo); return await Gh.MakeLatest(rr, await Gh.RelByTag(rr, st.S("tag"))); }
                case "version_loeschen": { var rr = await Gh.RepoOf(st.Repo); return await Gh.DeleteRelease(rr, await Gh.RelByTag(rr, st.S("tag"))); }
                case "text":
                    var t = st.S("titel"); var txt = st.S("text"); var u = st.S("url");
                    var row = Row(Lbl("📝 " + t, 10, true));
                    if (txt != "") row.Controls.Add(Btn("📋 Kopieren", () => Copy(txt), BLUE));
                    if (u != "") row.Controls.Add(Btn("↗ Öffnen", () => Open(u), SOFT));
                    auftragPanel.Controls.Add(row);
                    return $"📝 {t} – Knöpfe oben: kopieren/öffnen";
                case "formular":
                {
                    var ft = st.S("titel"); var fu = st.S("url"); var fx = st.S("text");
                    var box = Stack();
                    box.Controls.Add(Lbl("🧾 " + ft, 10, true));
                    var top = Row();
                    if (fu != "") top.Controls.Add(Btn("↗ Seite öffnen", () => Open(fu), BLUE));
                    if (fx != "") top.Controls.Add(Btn("📋 Text kopieren", () => Copy(fx), SOFT));
                    box.Controls.Add(top);
                    foreach (var (fn, fw) in Auftrag.Felder(st))
                    {
                        var lw = Lbl($"{fn}: {(fw.Length > 120 ? fw[..120] + "…" : fw)}", 9, false, SOFT); lw.MaximumSize = new Size(W - 120, 0);
                        box.Controls.Add(Row(Btn("📋", () => Copy(fw), BLUE, 44), lw));
                    }
                    auftragPanel.Controls.Add(box);
                    return $"🧾 {ft} – Knöpfe oben: Seite öffnen, Felder kopieren";
                }
                case "workflow":
                {
                    var rr = await Gh.RepoOf(st.Repo);
                    try { return await Gh.Build(rr, st.S("datei")); }
                    catch (Exception e) when (!e.Message.Contains("nicht gefunden")) { await Task.Delay(6000); return await Gh.Build(rr, st.S("datei")); }
                }
                case "github_issue": return await Gh.GithubIssue(st.Repo, st.S("titel"), st.S("text"));
                case "github_pr": return await Gh.GithubPr(st.Repo, st.S("pfad"), st.S("zeile"), st.S("nach"), st.S("titel"), st.S("text"));
                case "codeberg_issue": return await Gh.CodebergIssue(st.Repo, st.S("titel"), st.S("text"), Key(st));
                case "gitlab_issue": return await Gh.GitlabIssue(st.Repo, st.S("titel"), st.S("text"), Key(st));
                case "mastodon": return await Gh.Mastodon(st.S("instanz"), st.S("text"), Key(st));
                case "devto": return await Gh.Devto(st.S("titel"), st.S("text"), st.O["tags"] as System.Text.Json.Nodes.JsonArray, st.B("entwurf") != false, Key(st));
                default: throw new Exception("unbekannt");
            }
        }
        // Schlüssel für fremde Seiten kommt nur aus dem Tresor
        static string Key(Schritt st)
        {
            var n = Auftrag.Ref(st.S("token")) ?? throw new Exception("token fehlt");
            var v = Store.Vault(n);
            return v != "" ? v : throw new Exception($"Wert für {n} fehlt im Tresor");
        }
        tb.TextChanged += (_, _) => Check();
        btnVault.Click += (_, _) =>
        {
            var n = Store.VaultCount;
            if (n == 0) { SetStatus("ℹ️ Tresor ist leer – es ist nichts gespeichert"); return; }
            if (!Ask("Alle gemerkten Auftrags-Werte löschen?")) return;
            Store.ClearVault();
            SetStatus(Store.VaultCount == 0 ? $"✅ Tresor geleert ({n} Werte gelöscht)" : "❌ Tresor konnte nicht geleert werden", Store.VaultCount != 0);
            btnVault.Text = Tr.T($"🔐 Tresor leeren ({Store.VaultCount})");
        };
        c.Controls.Add(Row(
            Btn("📋 Aus Zwischenablage einfügen", () => { try { tb.Text = Clipboard.GetText(); } catch { SetStatus("❌ Zwischenablage belegt – nochmal versuchen", true); } }, PINK),
            Btn("📂 Aus Datei laden (.txt)", () =>
            {
                using var d = new OpenFileDialog { Title = Tr.T("Auftrag-Datei wählen"), Filter = "Auftrag (*.txt;*.json)|*.txt;*.json|Alle Dateien (*.*)|*.*" };
                if (d.ShowDialog() != DialogResult.OK) return;
                try { tb.Text = System.IO.File.ReadAllText(d.FileName, System.Text.Encoding.UTF8).TrimStart('\uFEFF'); SetStatus("📂 Auftrag aus Datei geladen"); }
                catch (Exception ex) { SetStatus("❌ Datei konnte nicht gelesen werden: " + ex.Message, true); }
            }, PINK),
            btnGo,
            Btn("🗑 Leeren", () =>   // Alles leeren: Auftrag, Liste, Ergebnisse – ohne Neustart
            {
                if (busy) { SetStatus("⏳ Auftrag läuft noch – erst danach leeren"); return; }
                tb.Text = ""; auftragPanel.Controls.Clear(); btnWeiter.Visible = false; weiterAb = null; plan = null;
                SetStatus("🗑 Auftrag geleert – bereit für den nächsten"); tb.Focus();
            }, SOFT)));
        btnGo.Click += async (_, _) => await Go();
        btnWeiter.Click += async (_, _) => { if (weiterAb is int w) await Go(w); };
        c.Controls.Add(tb);
        c.Controls.Add(auftragPanel);
        c.Controls.Add(btnWeiter);
        c.Controls.Add(Row(
            Btn("📋 Satz für Claude", () => Copy(AuftragVorlage()), SOFT),
            btnVault));
        return c;
    }

    static string AuftragVorlage() => "Bitte gib mir Änderungen an GitHub immer als EINEN Code-Block „LZ-AUFTRAG“ für meine Link-Zentrale " +
        $"(Format: https://github.com/{Gh.USER}/Link-Zentrale/blob/main/AUFTRAG.md). Ich kopiere ihn komplett und füge ihn in der Link-Zentrale unter 📥 Auftrag ein.";

    async Task LoadRepos()
    {
        if (Gh.Token == "") return;
        try
        {
            repos = await Gh.Repos();
            var keep = repo?.Full;
            cbRepo.Items.Clear();
            foreach (var r in repos) cbRepo.Items.Add(r);
            var idx = repos.FindIndex(r => r.Full == keep);
            if (idx >= 0) cbRepo.SelectedIndex = idx;
            else { repo = null; repoLinks.Controls.Clear(); UpdateTargets(); }
            SetStatus($"✅ {repos.Count} Repos geladen");
        }
        catch (Exception e) { SetStatus("❌ " + e.Message, true); }
    }

    void UpdateTargets()
    {
        foreach (var t in targets) t.Text = repo == null ? "Repo: – erst in Maske 2 wählen –" : $"Repo: {repo.Name}";
    }

    async Task LoadRepo()
    {
        if (repo == null) return;
        var r = repo;
        UpdateTargets();
        runsPanel.Controls.Clear(); relsPanel.Controls.Clear();
        await Run($"{r.Name} laden", async () =>
        {
            assets = await Gh.Assets(r);
            var folders = await Gh.Folders(r);
            cbFolder.Items.Clear(); foreach (var f in folders) cbFolder.Items.Add(f);
            cbUpDir.Items.Clear(); cbUpDir.Items.Add("(Hauptordner)"); foreach (var f in folders.Where(x => !x.StartsWith("."))) cbUpDir.Items.Add(f); cbUpDir.SelectedIndex = 0;
            RenderRepoLinks(r);
            return $"✅ {r.Name}: {folders.Count} Ordner, {assets.Count} Dateien im neuesten Release";
        });
    }

    void RenderRepoLinks(Repo r)
    {
        var l = new List<(string, string)>
        {
            ("Repo", r.Html), ("Secrets-Seite", r.Html + "/settings/secrets/actions"), ("Builds (Actions)", r.Html + "/actions"),
            ("Versionen", r.Html + "/releases"), ("Klonen", r.Html + ".git")
        };
        l.AddRange(assets.Select(a => ("⬇ " + a, $"{r.Html}/releases/latest/download/{a}")));
        repoLinks.SuspendLayout();
        repoLinks.Controls.Clear();
        repoLinks.Controls.Add(Wide($"📋 Alle Links von {r.Name} kopieren", () => Copy(string.Join("\r\n", l.Select(x => $"{x.Item1}: {x.Item2}"))), PINK));
        foreach (var (n, u) in l)
        {
            var row = Row(Btn("📋", () => Copy(u), BLUE, 44), Btn("↗", () => Open(u), SOFT, 44));
            var txt = Stack();
            txt.Controls.Add(Lbl(n, 10, true));
            var ul = Lbl(u, 8, false, SOFT); ul.MaximumSize = new Size(W - 140, 0);
            txt.Controls.Add(ul);
            row.Controls.Add(txt);
            repoLinks.Controls.Add(row);
        }
        repoLinks.ResumeLayout();
    }

    async Task LoadRuns()
    {
        if (repo == null) return;
        var r = repo;
        await Run("Builds laden", async () =>
        {
            var runs = await Gh.Runs(r);
            runsPanel.Controls.Clear();
            foreach (var x in runs)
            {
                var row = Row(Lbl($"{x.Status} {x.Title}", 10));
                row.Controls[0].MaximumSize = new Size(W - 170, 0);
                if (x.Status == "❌") row.Controls.Add(Btn("🔍", async () => await ZeigeFehler(r.Full, x.Id, x.Title), BLUE, 44));   // 6) Build-Fehler lesen
                if (x.Status == "⏳") row.Controls.Add(Btn("⏹", async () => { await Run("Abbrechen", () => Gh.Cancel(r, x)); await LoadRuns(); }, PINK, 44));
                else row.Controls.Add(Btn("🔁", async () => { await Run("Wiederholen", () => Gh.Rerun(r, x)); await LoadRuns(); }, BLUE, 44));
                row.Controls.Add(Btn("↗", () => Open(x.Url), SOFT, 44));
                runsPanel.Controls.Add(row);
            }
            return $"✅ {runs.Count} letzte Builds";
        });
    }

    async Task LoadRels()
    {
        if (repo == null) return;
        var r = repo;
        await Run("Versionen laden", async () =>
        {
            var rels = await Gh.Releases(r);
            relsPanel.SuspendLayout();
            relsPanel.Controls.Clear();
            foreach (var v in rels)
            {
                relsPanel.Controls.Add(Lbl((v.Latest ? "⭐ " : "") + $"{v.Name}  ({v.Tag})", 11, true));
                foreach (var f in v.Files)
                {
                    var u = $"{r.Html}/releases/download/{v.Tag}/{f}";
                    relsPanel.Controls.Add(Row(Lbl("⬇ " + f, 9, false, SOFT), Btn("📋", () => Copy(u), BLUE, 44), Btn("📧", () => Mail(f, $"{f}: {u}"), GREEN, 44)));
                }
                var act = Row();
                if (!v.Latest) act.Controls.Add(Btn("⭐ Als neueste", async () => { await Run("Markieren", () => Gh.MakeLatest(r, v)); await LoadRels(); }, BLUE));
                act.Controls.Add(Btn("🗑 Löschen", async () =>
                {
                    if (!Ask($"Version {v.Name} löschen?")) return;
                    await Run("Version löschen", () => Gh.DeleteRelease(r, v)); await LoadRels();
                }, PINK));
                relsPanel.Controls.Add(act);
            }
            relsPanel.ResumeLayout();
            return $"✅ {rels.Count} Versionen";
        });
    }
}
