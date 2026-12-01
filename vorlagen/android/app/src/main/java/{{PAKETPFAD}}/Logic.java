package {{PAKET}};

/** Reine Logik ohne Android – getestet in LogicTest. */
public final class Logic {
    private Logic() {}

    /** "v1.23" → 23, ungültig → 0 */
    public static int versionOf(String tag) {
        if (tag == null) return 0;
        String t = tag.trim();
        int dot = t.lastIndexOf('.');
        try { return Integer.parseInt(dot >= 0 ? t.substring(dot + 1) : t.replaceAll("\\D", "")); }
        catch (NumberFormatException e) { return 0; }
    }

    /** Titel wie die Link-Zentrale ihn erwartet: [⭐ Bewertung ★★★★☆] … */
    public static String ratingTitle(int stars, String text) {
        int s = Math.max(1, Math.min(5, stars));
        StringBuilder b = new StringBuilder();
        for (int i = 0; i < 5; i++) b.append(i < s ? '★' : '☆');
        return "[⭐ Bewertung " + b + "] " + shorten(text, "{{APP}}");
    }

    public static String bugTitle(String text) { return "[🐞 Fehler] " + shorten(text, "Fehler in {{APP}}"); }

    static String shorten(String text, String fallback) {
        String t = text == null ? "" : text.trim().replaceAll("\\s+", " ");
        if (t.isEmpty()) return fallback;
        return t.length() > 60 ? t.substring(0, 57) + "…" : t;
    }
}
