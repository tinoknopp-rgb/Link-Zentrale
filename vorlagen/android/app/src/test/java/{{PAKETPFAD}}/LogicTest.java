package {{PAKET}};

import static org.junit.Assert.assertEquals;
import org.junit.Test;

public class LogicTest {
    @Test public void version() {
        assertEquals(23, Logic.versionOf("v1.23"));
        assertEquals(0, Logic.versionOf("kaputt"));
        assertEquals(0, Logic.versionOf(null));
    }
    @Test public void titles() {
        assertEquals("[⭐ Bewertung ★★★★☆] Super", Logic.ratingTitle(4, " Super "));
        assertEquals("[⭐ Bewertung ★☆☆☆☆] {{APP}}", Logic.ratingTitle(0, ""));
        assertEquals("[🐞 Fehler] Fehler in {{APP}}", Logic.bugTitle(null));
    }
}
