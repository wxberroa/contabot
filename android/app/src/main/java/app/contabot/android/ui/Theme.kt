package app.contabot.android.ui

import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.ColorScheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.Immutable
import androidx.compose.runtime.ReadOnlyComposable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontVariation
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.sp
import app.contabot.android.R

/**
 * Tokens del sistema de diseño de Contabot (los mismos valores que `wwwroot/app.css`):
 * lienzo → superficie 1 → superficie 2, hairlines, texto en tres niveles, UN acento (menta) y rojo solo para deuda/salida.
 */
@Immutable
class Tokens(
    val dark: Boolean,
    val bg: Color, val bg1: Color, val bg2: Color,
    val line: Color, val line2: Color,
    val t1: Color, val t2: Color, val t3: Color,
    val acc: Color, val accInk: Color, val accSoft: Color, val accLine: Color,
    val neg: Color, val scrim: Color,
    val hero: Brush,
)

val DarkTokens = Tokens(
    dark = true,
    bg = Color(0xFF0B0E12), bg1 = Color(0xFF12171D), bg2 = Color(0xFF1A2028),
    line = Color(0x12FFFFFF), line2 = Color(0x21FFFFFF),
    t1 = Color(0xFFE7E9EC), t2 = Color(0xFFA0A8B1), t3 = Color(0xFF6B737C),
    acc = Color(0xFF5EEAD4), accInk = Color(0xFF04201B), accSoft = Color(0x1F5EEAD4), accLine = Color(0x665EEAD4),
    neg = Color(0xFFF08A8A), scrim = Color(0x8C000000),
    hero = Brush.linearGradient(listOf(Color(0xFF0E5B52), Color(0xFF0C4350), Color(0xFF14305A))),
)

val LightTokens = Tokens(
    dark = false,
    bg = Color(0xFFF6F8FA), bg1 = Color(0xFFFFFFFF), bg2 = Color(0xFFEDF0F3),
    line = Color(0x170D1014), line2 = Color(0x2B0D1014),
    t1 = Color(0xFF12161B), t2 = Color(0xFF4B535C), t3 = Color(0xFF6F7882),
    acc = Color(0xFF0A7F6D), accInk = Color(0xFFFFFFFF), accSoft = Color(0x1A0A7F6D), accLine = Color(0x730A7F6D),
    neg = Color(0xFFC2413F), scrim = Color(0x660D1014),
    hero = Brush.linearGradient(listOf(Color(0xFF0A7F6D), Color(0xFF0B6679), Color(0xFF1B4D8F))),
)

/** Sobre la tarjeta héroe todo es blanco (igual que `.cell.hero` en la web). */
val HeroInk = Color.White
val HeroInk2 = Color(0xC7FFFFFF)
val HeroInk3 = Color(0xA3FFFFFF)
val HeroAcc = Color(0xFF7FF3DF)
val HeroNeg = Color(0xFFFFC2C2)

private val LocalTokens = compositionLocalOf { DarkTokens }

object CTheme {
    val c: Tokens @Composable @ReadOnlyComposable get() = LocalTokens.current
}

/** Inter variable (la misma fuente que la web), con cifras tabulares para los importes. */
@OptIn(androidx.compose.ui.text.ExperimentalTextApi::class)
@Suppress("NewApi")
private fun inter(weight: Int) = Font(R.font.inter, weight = FontWeight(weight), variationSettings = FontVariation.Settings(FontVariation.weight(weight)))

@OptIn(androidx.compose.ui.text.ExperimentalTextApi::class)
val Inter = FontFamily(inter(400), inter(500), inter(600), inter(650), inter(700))

/** Escala (≈ ×1.25 sobre 14): 11 etiqueta · 12 meta · 14 cuerpo · 16 título · 22 pantalla · 32 cifra héroe. */
object Type {
    private fun base(size: Int, weight: Int, tracking: Double = 0.0, line: Double = 1.4) = TextStyle(
        fontFamily = Inter, fontSize = size.sp, fontWeight = FontWeight(weight), letterSpacing = tracking.sp, lineHeight = (size * line).sp,
    )
    val label = base(11, 500, 0.66)        // MAYÚSCULAS, 11px, tracking .06em
    val meta = base(12, 400)
    val body = base(14, 400)
    val bodyStrong = base(14, 500)
    val title = base(16, 600, -0.1)
    val page = base(22, 600, -0.3, 1.2)
    val value = base(20, 600, -0.4, 1.2)
    val hero = base(32, 650, -1.0, 1.1)
    val amount = base(44, 600, -1.3, 1.1)

    /** Cifras tabulares y cero con barra: todos los importes (`.mono` de la web). */
    fun mono(style: TextStyle) = style.copy(fontFeatureSettings = "tnum, zero")
}

@Composable
fun ContabotTheme(darkMode: Boolean? = null, content: @Composable () -> Unit) {
    val dark = darkMode ?: isSystemInDarkTheme()
    val t = if (dark) DarkTokens else LightTokens
    // Material solo aporta la hoja inferior y el selector de fecha; sus colores salen de nuestros tokens.
    val scheme: ColorScheme = (if (dark) darkColorScheme() else lightColorScheme()).copy(
        primary = t.acc, onPrimary = t.accInk, background = t.bg, onBackground = t.t1,
        surface = t.bg1, onSurface = t.t1, surfaceVariant = t.bg2, onSurfaceVariant = t.t2,
        surfaceContainerHigh = t.bg1, surfaceContainerHighest = t.bg2, surfaceContainerLow = t.bg1, surfaceContainer = t.bg1,
        outline = t.line2, outlineVariant = t.line, scrim = t.scrim, secondaryContainer = t.accSoft, onSecondaryContainer = t.acc,
    )
    CompositionLocalProvider(LocalTokens provides t) {
        MaterialTheme(colorScheme = scheme, content = content)
    }
}
