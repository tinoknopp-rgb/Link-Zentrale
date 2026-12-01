using System.Text.RegularExpressions;

namespace App;

/// <summary>Reine Logik ohne Oberfläche – getestet in tests/</summary>
public static class Logic
{
    /// <summary>„v1.23“ → 23, ungültig → 0</summary>
    public static int VersionOf(string? tag) { var m = Regex.Match(tag ?? "", @"(\d+)$"); return m.Success ? int.Parse(m.Groups[1].Value) : 0; }

    /// <summary>Titel wie die Link-Zentrale ihn erwartet: [⭐ Bewertung ★★★★☆] …</summary>
    public static string RatingTitle(int stars, string? text)
    {
        var s = Math.Clamp(stars, 1, 5);
        return $"[⭐ Bewertung {new string('★', s)}{new string('☆', 5 - s)}] " + Shorten(text, "{{APP}}");
    }

    public static string BugTitle(string? text) => "[🐞 Fehler] " + Shorten(text, "Fehler in {{APP}}");

    static string Shorten(string? text, string fallback)
    {
        var t = Regex.Replace((text ?? "").Trim(), @"\s+", " ");
        return t == "" ? fallback : t.Length > 60 ? t[..57] + "…" : t;
    }
}
