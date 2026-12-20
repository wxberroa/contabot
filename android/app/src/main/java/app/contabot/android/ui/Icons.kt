package app.contabot.android.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.size
import androidx.compose.ui.draw.clip
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Matrix
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.vector.PathParser
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

/**
 * Los mismos iconos de trazo que usa la web (`Ico.razor`, rejilla 24, trazo 1,7 redondeado): los datos SVG se
 * convierten una vez a [Path] y se dibujan escalados. Sin imágenes ni librerías de iconos.
 */
private fun rect(x: Double, y: Double, w: Double, h: Double, r: Double) =
    "M${x + r} ${y}H${x + w - r}a$r $r 0 0 1 $r ${r}V${y + h - r}a$r $r 0 0 1 -$r ${r}H${x + r}a$r $r 0 0 1 -$r -${r}V${y + r}a$r $r 0 0 1 $r -${r}z"

private fun circle(cx: Double, cy: Double, r: Double) = "M${cx - r} ${cy}a$r $r 0 1 0 ${2 * r} 0a$r $r 0 1 0 -${2 * r} 0z"

private val shapes: Map<String, String> = mapOf(
    "dash" to rect(3.0, 3.0, 7.0, 9.0, 1.5) + rect(14.0, 3.0, 7.0, 5.0, 1.5) + rect(14.0, 12.0, 7.0, 9.0, 1.5) + rect(3.0, 16.0, 7.0, 5.0, 1.5),
    "card" to rect(2.0, 5.0, 20.0, 14.0, 2.5) + "M2 10h20",
    "swap" to "M7 4 3 8l4 4M3 8h14m0 4 4 4-4 4M21 16H7",
    "chart" to "M4 20h16M7 20v-6M12 20V5M17 20v-10",
    "plus" to "M12 5v14M5 12h14",
    "search" to circle(11.0, 11.0, 7.0) + "m20 20-3.5-3.5",
    "edit" to "M4 20h4L19 9l-4-4L4 16zM13.5 6.5l4 4",
    "trash" to "M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13",
    "close" to "M6 6l12 12M18 6 6 18",
    "check" to "m5 12.5 4.5 4.5L19 7.5",
    "arrow" to "M5 12h14m-6-6 6 6-6 6",
    "back" to "M19 12H5m6-6-6 6 6 6",
    "chevron" to "m9 6 6 6-6 6",
    "bell" to "M6 9a6 6 0 0 1 12 0c0 6 2.5 7.5 2.5 7.5h-17S6 15 6 9zM10 20a2 2 0 0 0 4 0",
    "eye" to "M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z" + circle(12.0, 12.0, 3.0),
    "eyeoff" to "M3 3l18 18M10.6 6.1A9.8 9.8 0 0 1 12 5c6.5 0 10 7 10 7a17 17 0 0 1-3.2 4.2M6.6 6.7A17 17 0 0 0 2 12s3.5 7 10 7a9.6 9.6 0 0 0 4.4-1M9.9 9.9a3 3 0 0 0 4.2 4.2",
    "logo" to "M5 16.5 10 11l3.5 3.5L19 8M14.5 8H19v4.5",
    "sun" to circle(12.0, 12.0, 4.0) + "M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4",
    "moon" to "M20 14.5A8 8 0 1 1 9.5 4 6.5 6.5 0 0 0 20 14.5z",
    "user" to circle(12.0, 8.0, 4.0) + "M4.5 20.5a7.5 7.5 0 0 1 15 0",
    "logout" to "M9 4H5a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h4M16 8l4 4-4 4M20 12H9",
    "wallet" to "M3 7a2 2 0 0 1 2-2h13v4M3 7v11a2 2 0 0 0 2 2h14a1 1 0 0 0 1-1v-9a1 1 0 0 0-1-1H5a2 2 0 0 1-2-2z" + circle(16.0, 14.5, 1.2),
    "clip" to "m21 11.5-8.6 8.6a5.5 5.5 0 0 1-7.8-7.8l8.6-8.6a3.7 3.7 0 0 1 5.2 5.2l-8.6 8.6a1.8 1.8 0 0 1-2.6-2.6l7.9-7.9",
    "file" to "M14 3H7a1 1 0 0 0-1 1v16a1 1 0 0 0 1 1h10a1 1 0 0 0 1-1V7zM14 3v4h4M9 13h6M9 17h6",
    "lock" to rect(4.5, 10.5, 15.0, 10.0, 2.5) + "M8 10.5V8a4 4 0 0 1 8 0v2.5",
    "shield" to "M12 3 20 6v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z",
    "repeat" to "M17 2l4 4-4 4M3 11V9a3 3 0 0 1 3-3h15M7 22l-4-4 4-4M21 13v2a3 3 0 0 1-3 3H3",
    "refresh" to "M20 11a8 8 0 1 0-2.3 5.7M20 4v7h-7",
    "chat" to "M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z",
    "target" to circle(12.0, 12.0, 9.0) + circle(12.0, 12.0, 5.0) + circle(12.0, 12.0, 1.2),
)

private val parsed: Map<String, Path> by lazy { shapes.mapValues { (_, d) -> PathParser().parsePathString(d).toPath() } }

@Composable
fun Ico(name: String, color: Color, size: Dp = 20.dp, modifier: Modifier = Modifier) {
    val path = remember(name) { parsed[name] ?: Path() }
    Canvas(modifier.size(size)) {
        val s = this.size.width / 24f
        val scaled = Path().also { it.addPath(path); it.transform(Matrix().apply { scale(s, s) }) }
        drawPath(scaled, color, style = Stroke(width = 1.7f * s, cap = StrokeCap.Round, join = StrokeJoin.Round))
    }
}

/** Marca: cuadrado redondeado con el degradado héroe y el icono del medidor. */
@Composable
fun Logo(size: Dp = 28.dp, modifier: Modifier = Modifier) {
    androidx.compose.foundation.layout.Box(
        modifier.size(size).clip9(size).background9(),
        contentAlignment = androidx.compose.ui.Alignment.Center,
    ) { Ico("logo", HeroInk, size * 0.64f) }
}

private fun Modifier.clip9(size: Dp) = this.then(Modifier.clip(androidx.compose.foundation.shape.RoundedCornerShape(size * 0.32f)))
private fun Modifier.background9() = this.then(Modifier.background(DarkTokens.hero))
