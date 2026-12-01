using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;

namespace App;

static class Program
{
    [STAThread]
    static void Main() { ApplicationConfiguration.Initialize(); Application.Run(new MainForm()); }
}

public class MainForm : Form
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    static int CurrentCode => Assembly.GetExecutingAssembly().GetName().Version?.Minor ?? 0;
    static string Repo => Secrets.APP_REPO;

    public MainForm()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("{{APP}}");
        Text = $"{{APP}} 1.{CurrentCode}"; ClientSize = new Size(640, 420); StartPosition = FormStartPosition.CenterScreen; Font = new Font("Segoe UI", 10);
        var menu = new MenuStrip();
        var m = new ToolStripMenuItem("☰ Menü");
        m.DropDownItems.Add("⬆ Update suchen", null, async (_, _) => await CheckUpdate(true));
        m.DropDownItems.Add("⭐ Bewerten", null, async (_, _) => await Rate());
        m.DropDownItems.Add("🐞 Fehler melden", null, async (_, _) => await Report());
        m.DropDownItems.Add($"ℹ Version 1.{CurrentCode}", null, (_, _) => { });
        menu.Items.Add(m);
        // ===== Hier kommt die eigentliche App hin (Claude ersetzt diesen Teil) =====
        var body = new Label { Text = "{{APP}}\n\n{{BESCHREIBUNG}}", Dock = DockStyle.Fill, Padding = new Padding(24), Font = new Font("Segoe UI", 13) };
        Controls.Add(body); Controls.Add(menu); MainMenuStrip = menu;
        Shown += async (_, _) => await CheckUpdate(false);
    }

    // ---------- Update: neue exe laden, nach dem Beenden austauschen, neu starten ----------
    async Task CheckUpdate(bool manual)
    {
        if (Repo == "") { if (manual) MessageBox.Show("Kein Update-Server eingestellt"); return; }
        try
        {
            var rel = JsonNode.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"))!;
            var code = Logic.VersionOf(rel["tag_name"]?.ToString());
            if (code <= CurrentCode) { if (manual) MessageBox.Show($"Du hast die neueste Version (1.{CurrentCode})."); return; }
            if (MessageBox.Show($"Version 1.{code} ist da. Jetzt aktualisieren?", "{{APP}}", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            var url = $"https://github.com/{Repo}/releases/latest/download/{{APP}}.exe";
            var neu = Path.Combine(Path.GetTempPath(), "{{APP}}-neu.exe");
            await File.WriteAllBytesAsync(neu, await Http.GetByteArrayAsync(url));
            var me = Environment.ProcessPath!;
            var cmd = Path.Combine(Path.GetTempPath(), "{{APP}}-update.cmd");
            await File.WriteAllTextAsync(cmd, "@echo off\r\ntimeout /t 2 /nobreak >nul\r\n" + $"move /y \"{neu}\" \"{me}\" >nul\r\nstart \"\" \"{me}\"\r\ndel \"%~f0\"\r\n", Encoding.Default);
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmd}\"") { CreateNoWindow = true, UseShellExecute = false });
            Application.Exit();
        }
        catch { if (manual) MessageBox.Show("Update-Server nicht erreichbar"); }
    }

    // ---------- Bewertung / Fehlerbericht (Issues im Update-Repo → Link-Zentrale) ----------
    async Task Rate()
    {
        var stars = Ask("Bewerten", "Wie viele Sterne (1–5)?"); if (stars == null) return;
        var text = Ask("Bewerten", "Was gefällt dir, was fehlt?") ?? "";
        await Send(Logic.RatingTitle(int.TryParse(stars, out var s) ? s : 5, text), text);
    }

    async Task Report()
    {
        var text = Ask("Fehler melden", "Was ist passiert? Wo genau?"); if (string.IsNullOrWhiteSpace(text)) return;
        await Send(Logic.BugTitle(text), text);
    }

    async Task Send(string title, string text)
    {
        var body = text + $"\n\n---\nApp: {{APP}} 1.{CurrentCode} · Windows {Environment.OSVersion.Version}";
        if (Repo == "") return;
        if (Secrets.FEEDBACK_TOKEN == "")
        {
            Process.Start(new ProcessStartInfo($"https://github.com/{Repo}/issues/new?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}") { UseShellExecute = true });
            return;
        }
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://api.github.com/repos/{Repo}/issues");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Secrets.FEEDBACK_TOKEN);
        req.Content = new StringContent(new JsonObject { ["title"] = title, ["body"] = body }.ToJsonString(), Encoding.UTF8, "application/json");
        try { var r = await Http.SendAsync(req); MessageBox.Show(r.IsSuccessStatusCode ? "Danke! Gesendet." : $"Senden fehlgeschlagen ({(int)r.StatusCode})"); }
        catch { MessageBox.Show("Keine Verbindung"); }
    }

    static string? Ask(string title, string label)
    {
        using var f = new Form { Text = title, ClientSize = new Size(420, 140), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false };
        var l = new Label { Text = label, AutoSize = true, Location = new Point(12, 12) };
        var t = new TextBox { Location = new Point(12, 40), Width = 396 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(248, 90) };
        var no = new Button { Text = "Abbrechen", DialogResult = DialogResult.Cancel, Location = new Point(330, 90) };
        f.Controls.AddRange(new Control[] { l, t, ok, no }); f.AcceptButton = ok; f.CancelButton = no;
        return f.ShowDialog() == DialogResult.OK ? t.Text.Trim() : null;
    }
}
