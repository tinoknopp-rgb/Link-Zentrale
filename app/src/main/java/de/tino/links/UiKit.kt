package de.tino.links

import androidx.compose.foundation.layout.requiredHeight
import androidx.compose.foundation.layout.sizeIn
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp

/**
 * Gemeinsame Design-Bausteine der Link-Zentrale (UI-Regeln: siehe Skill „app-ui-ux“).
 * Farben mit geprüftem Kontrast (WCAG): Text ≥ 4,5:1 auf Hintergrund und Karten.
 */
object Lz {
    val bg = Color(0xFF0A2540)          // Grund
    val card = Color(0xFF11325A)        // Karte
    val cardHigh = Color(0xFF1B4A80)    // hervorgehobene Karte (Projekt-Kopf)
    val text = Color.White              // 12,9:1 auf Karte
    val muted = Color(0xFFA9C3E0)       // 7,1:1 auf Karte, 4,9:1 auf cardHigh
    val primary = Color(0xFF8FD3FF)     // Hauptaktion
    val accent = Color(0xFFFF5C8A)      // Hinweis/Gefahr – Text darauf immer onAccent
    val onAccent = Color(0xFF0A2540)    // 5,3:1 auf accent (weiß wäre nur 2,9:1)
    val success = Color(0xFF5FD39A)
    val onPrimary = Color(0xFF0A2540)   // 9,6:1 auf primary
}

/** Symbol-Knopf: Name für TalkBack + Mindestgröße 48 dp */
fun Modifier.a11y(label: String): Modifier =
    this.sizeIn(minWidth = 48.dp, minHeight = 48.dp).semantics { contentDescription = tr(label) }

/** Symbol (Emoji) in einem Knopf – wird vom Screenreader übersprungen, der Knopf trägt den Namen */
@Composable
fun Sym(s: String, color: Color = Color.Unspecified, fontSize: TextUnit = TextUnit.Unspecified) =
    androidx.compose.material3.Text(s, color = color, fontSize = fontSize, modifier = Modifier.clearAndSetSemantics { })

/** Inhalt bleibt erhalten (laufende Aufträge!), ist aber unsichtbar und für TalkBack ausgeblendet */
fun Modifier.sichtbar(v: Boolean): Modifier =
    if (v) this else this.requiredHeight(0.dp).clipToBounds().clearAndSetSemantics { }
