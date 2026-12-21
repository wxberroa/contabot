package app.contabot.android.ui

import androidx.compose.animation.core.CubicBezierEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.ExperimentalMaterial3Api
import app.contabot.android.i18n.Tr
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.scale
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp

private val Ease = CubicBezierEasing(0.23f, 1f, 0.32f, 1f)

/** Pulsar = `scale(.97)` con la curva de la web, sin ondas de Material. */
fun Modifier.pressable(onClick: () -> Unit, enabled: Boolean = true, role: Role = Role.Button): Modifier = composed {
    val source = remember { MutableInteractionSource() }
    val pressed by source.collectIsPressedAsState()
    val scale by animateFloatAsState(if (pressed && enabled) 0.97f else 1f, tween(150, easing = Ease), label = "press")
    this.scale(scale).clickable(interactionSource = source, indication = null, enabled = enabled, role = role, onClick = onClick)
}

/** Texto con nuestra tipografía. */
@Composable
fun T(text: String, style: TextStyle = Type.body, color: Color = CTheme.c.t1, modifier: Modifier = Modifier, maxLines: Int = Int.MAX_VALUE, align: androidx.compose.ui.text.style.TextAlign? = null) =
    MText(text, modifier, color = color, style = style, maxLines = maxLines, overflow = TextOverflow.Ellipsis, textAlign = align)

/** Con «Ocultar saldos» activo, todo importe se dibuja como puntos. Los campos para escribir un importe lo desactivan. */
val LocalHideBalances = androidx.compose.runtime.compositionLocalOf { false }

const val HIDDEN_MONEY = "••••"

/** Importe: cifras tabulares. */
@Composable
fun Money(shown: String, style: TextStyle = Type.bodyStrong, color: Color = CTheme.c.t1, modifier: Modifier = Modifier, align: androidx.compose.ui.text.style.TextAlign? = null, reveal: Boolean = false) {
    val text = if (LocalHideBalances.current && !reveal) HIDDEN_MONEY else shown
    // Un importe nunca se corta: si no cabe en su sitio, la cifra se encoge hasta que quepa.
    var scale by remember(text) { androidx.compose.runtime.mutableFloatStateOf(1f) }
    val mono = Type.mono(style)
    MText(
        text, modifier, color = color, style = mono.copy(fontSize = mono.fontSize * scale), maxLines = 1, softWrap = false, textAlign = align,
        onTextLayout = { if (it.didOverflowWidth && scale > 0.5f) scale *= 0.93f },
    )
}

/** Etiqueta pequeña en mayúsculas (`.lbl`). */
@Composable
fun Lbl(text: String, color: Color = CTheme.c.t3, modifier: Modifier = Modifier) =
    MText(Tr.t(text).uppercase(), modifier, color = color, style = Type.label, maxLines = 1)

/** Tarjeta: superficie 1, radio 16 y un hairline interior (la profundidad es solo de bordes). */
@Composable
fun Card(modifier: Modifier = Modifier, onClick: (() -> Unit)? = null, padding: Dp = 16.dp, content: @Composable () -> Unit) {
    val shape = RoundedCornerShape(16.dp)
    val base = modifier.fillMaxWidth().clip(shape).background(CTheme.c.bg1).border(BorderStroke(1.dp, CTheme.c.line), shape)
    Box((if (onClick != null) base.pressable(onClick, role = Role.Button) else base).padding(padding)) { content() }
}

@Composable
fun Hairline(modifier: Modifier = Modifier) = Box(modifier.fillMaxWidth().height(1.dp).background(CTheme.c.line))

@Composable
fun Pill(text: String, tone: Tone = Tone.Neutral, modifier: Modifier = Modifier) {
    val c = CTheme.c
    val (fg, bg, border) = when (tone) {
        Tone.Ok -> Triple(c.acc, c.accSoft, null)
        Tone.Warn -> Triple(c.neg, Color.Transparent, c.neg)
        Tone.Neutral -> Triple(c.t2, c.bg2, null)
    }
    Box(
        modifier.clip(RoundedCornerShape(50)).background(bg).let { if (border != null) it.border(1.dp, border, RoundedCornerShape(50)) else it }
            .padding(horizontal = 8.dp, vertical = 2.dp),
    ) { MText(text, color = fg, style = Type.meta.copy(fontWeight = androidx.compose.ui.text.font.FontWeight(500), fontSize = androidx.compose.ui.unit.TextUnit(11f, androidx.compose.ui.unit.TextUnitType.Sp)), maxLines = 1) }
}

enum class Tone { Ok, Warn, Neutral }

/** Chip de filtro en cápsula (`.chip`): 40 dp de alto táctil en móvil. */
@Composable
fun Chip(text: String, selected: Boolean, onClick: () -> Unit, modifier: Modifier = Modifier) {
    val c = CTheme.c
    val shape = RoundedCornerShape(50)
    Box(
        modifier.heightIn(min = 36.dp).clip(shape)
            .background(if (selected) c.accSoft else c.bg2)
            .border(1.dp, if (selected) c.accLine else Color.Transparent, shape)
            .pressable(onClick, role = Role.Tab).padding(horizontal = 14.dp),
        contentAlignment = Alignment.Center,
    ) { MText(text, color = if (selected) c.acc else c.t2, style = Type.bodyStrong, maxLines = 1) }
}

@Composable
fun PrimaryButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, enabled: Boolean = true, busy: Boolean = false) {
    val c = CTheme.c
    Box(
        modifier.fillMaxWidth().heightIn(min = 48.dp).alpha(if (enabled && !busy) 1f else 0.5f).clip(RoundedCornerShape(12.dp))
            .background(c.acc).pressable(onClick, enabled = enabled && !busy).padding(horizontal = 20.dp),
        contentAlignment = Alignment.Center,
    ) { MText(if (busy) "Un momento…" else text, color = c.accInk, style = Type.title) }
}

@Composable
fun GhostButton(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, danger: Boolean = false, enabled: Boolean = true) {
    val c = CTheme.c
    val color = if (danger) c.neg else c.t1
    val shape = RoundedCornerShape(12.dp)
    Box(
        modifier.fillMaxWidth().heightIn(min = 44.dp).alpha(if (enabled) 1f else 0.5f).clip(shape)
            .border(1.dp, if (danger) c.neg.copy(alpha = 0.6f) else c.line2, shape).pressable(onClick, enabled = enabled).padding(horizontal = 16.dp),
        contentAlignment = Alignment.Center,
    ) { MText(text, color = color, style = Type.bodyStrong, maxLines = 1) }
}

/** Acción de texto (`.btn.text`): sin borde; en rojo solo si destruye. */
@Composable
fun TextAction(text: String, onClick: () -> Unit, modifier: Modifier = Modifier, color: Color = CTheme.c.acc) {
    Box(modifier.heightIn(min = 40.dp).pressable(onClick).padding(horizontal = 8.dp), contentAlignment = Alignment.Center) {
        MText(text, color = color, style = Type.bodyStrong, maxLines = 1)
    }
}

/** Botón de icono con objetivo táctil de 44 dp. */
@Composable
fun IconAction(icon: String, label: String, onClick: () -> Unit, modifier: Modifier = Modifier, tint: Color = CTheme.c.t2) {
    Box(modifier.size(44.dp).pressable(onClick), contentAlignment = Alignment.Center) { Ico(icon, tint, 20.dp) }
}

@Composable
fun Notice(text: String, tone: Tone = Tone.Warn, modifier: Modifier = Modifier) {
    val c = CTheme.c
    val border = if (tone == Tone.Warn) c.neg.copy(alpha = 0.5f) else c.line2
    Box(modifier.fillMaxWidth().clip(RoundedCornerShape(10.dp)).background(c.bg2).border(1.dp, border, RoundedCornerShape(10.dp)).padding(12.dp)) {
        T(text, Type.meta.copy(lineHeight = androidx.compose.ui.unit.TextUnit(18f, androidx.compose.ui.unit.TextUnitType.Sp)), if (tone == Tone.Warn) c.neg else c.t2)
    }
}

/** Campo de texto: superficie 1 con hairline y foco en el acento. */
@Composable
fun Field(
    label: String, value: String, onChange: (String) -> Unit, modifier: Modifier = Modifier, placeholder: String = "",
    keyboard: KeyboardOptions = KeyboardOptions.Default, visual: VisualTransformation = VisualTransformation.None,
    singleLine: Boolean = true, actions: KeyboardActions = KeyboardActions.Default, trailing: (@Composable () -> Unit)? = null,
) {
    val c = CTheme.c
    val source = remember { MutableInteractionSource() }
    val focused by source.collectIsFocusedAsState()
    Column(modifier, verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Lbl(label)
        val shape = RoundedCornerShape(10.dp)
        Row(
            Modifier.fillMaxWidth().heightIn(min = 48.dp).clip(shape).background(c.bg1)
                .border(1.dp, if (focused) c.acc else c.line2, shape).padding(horizontal = 14.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Box(Modifier.weight(1f).padding(vertical = 12.dp)) {
                if (value.isEmpty() && placeholder.isNotEmpty()) MText(placeholder, color = c.t3, style = Type.body.copy(fontSize = androidx.compose.ui.unit.TextUnit(16f, androidx.compose.ui.unit.TextUnitType.Sp)))
                BasicTextField(
                    value, onChange, Modifier.fillMaxWidth(), singleLine = singleLine, interactionSource = source,
                    textStyle = Type.body.copy(color = c.t1, fontSize = androidx.compose.ui.unit.TextUnit(16f, androidx.compose.ui.unit.TextUnitType.Sp)),
                    cursorBrush = SolidColor(c.acc), keyboardOptions = keyboard, keyboardActions = actions, visualTransformation = visual,
                )
            }
            trailing?.invoke()
        }
    }
}

/** Control segmentado (Gasto · Ingreso · Transferencia). */
@Composable
fun <T> Segmented(options: List<Pair<T, String>>, selected: T, onSelect: (T) -> Unit, modifier: Modifier = Modifier) {
    val c = CTheme.c
    val shape = RoundedCornerShape(12.dp)
    Row(modifier.fillMaxWidth().clip(shape).background(c.bg2).padding(3.dp), horizontalArrangement = Arrangement.spacedBy(3.dp)) {
        options.forEach { (value, label) ->
            val on = value == selected
            Box(
                Modifier.weight(1f).heightIn(min = 40.dp).clip(RoundedCornerShape(9.dp))
                    .background(if (on) c.bg1 else Color.Transparent)
                    .pressable({ onSelect(value) }, role = Role.Tab),
                contentAlignment = Alignment.Center,
            ) { MText(label, color = if (on) c.t1 else c.t3, style = Type.bodyStrong, maxLines = 1) }
        }
    }
}

/** Medidor tienes/debes de la tarjeta héroe. */
@Composable
fun Meter(assets: Float, debts: Float, modifier: Modifier = Modifier) {
    val total = assets + debts
    Row(modifier.fillMaxWidth().height(6.dp), horizontalArrangement = Arrangement.spacedBy(3.dp)) {
        if (total <= 0f) Box(Modifier.weight(1f).fillMaxHeightRounded().background(Color.White.copy(alpha = 0.18f)))
        else {
            Box(Modifier.weight(assets.coerceAtLeast(0.02f)).fillMaxHeightRounded().background(HeroAcc))
            if (debts > 0f) Box(Modifier.weight(debts.coerceAtLeast(0.02f)).fillMaxHeightRounded().background(HeroNeg))
        }
    }
}

private fun Modifier.fillMaxHeightRounded() = this.height(6.dp).clip(RoundedCornerShape(50))

/** Barra de uso de una tarjeta (`.usage`). */
@Composable
fun Usage(percent: Int, modifier: Modifier = Modifier) {
    val c = CTheme.c
    Box(modifier.fillMaxWidth().height(5.dp).clip(RoundedCornerShape(3.dp)).background(c.bg2)) {
        Box(Modifier.fillMaxWidth(percent.coerceIn(0, 100) / 100f).height(5.dp).clip(RoundedCornerShape(3.dp)).background(c.neg))
    }
}

@Composable
fun SectionHeader(label: String, modifier: Modifier = Modifier, action: String? = null, onAction: (() -> Unit)? = null) {
    Row(modifier.fillMaxWidth().padding(bottom = 8.dp), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        Lbl(label)
        if (action != null && onAction != null) Box(Modifier.heightIn(min = 32.dp).pressable(onClick = onAction), contentAlignment = Alignment.Center) {
            MText(action, color = CTheme.c.acc, style = Type.meta)
        }
    }
}

@Composable
fun Empty(title: String, text: String, modifier: Modifier = Modifier, action: String? = null, onAction: (() -> Unit)? = null) {
    Column(modifier.fillMaxWidth().padding(vertical = 28.dp, horizontal = 8.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)) {
        T(title, Type.title, CTheme.c.t1, align = androidx.compose.ui.text.style.TextAlign.Center)
        T(text, Type.body, CTheme.c.t3, align = androidx.compose.ui.text.style.TextAlign.Center)
        if (action != null && onAction != null) { Spacer(Modifier.height(6.dp)); TextAction(action, onAction) }
    }
}

/** Esqueleto de carga: tres barras 60/80/45 % (como el componente `Skeleton` de la web). */
@Composable
fun Skeleton(modifier: Modifier = Modifier) {
    Column(modifier.fillMaxWidth().padding(vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        listOf(0.6f, 0.8f, 0.45f).forEach { Box(Modifier.fillMaxWidth(it).height(14.dp).clip(RoundedCornerShape(6.dp)).background(CTheme.c.bg2)) }
    }
}

/** Avatar circular con la inicial o un icono. */
@Composable
fun Dot(color: Color, size: Dp = 8.dp) = Box(Modifier.size(size).clip(CircleShape).background(color))

/** Hoja inferior (los diálogos de la web son hojas en móvil). */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun Sheet(onDismiss: () -> Unit, content: @Composable () -> Unit) {
    val c = CTheme.c
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
        containerColor = c.bg1,
        scrimColor = c.scrim,
        shape = RoundedCornerShape(topStart = 20.dp, topEnd = 20.dp),
        dragHandle = {
            Box(Modifier.padding(top = 10.dp, bottom = 6.dp).width(36.dp).height(4.dp).clip(RoundedCornerShape(2.dp)).background(c.line2))
        },
    ) { content() }
}

/** Texto de toda la app: pasa por [Tr] para mostrarse en el idioma del teléfono. */
@Composable
fun MText(
    text: String,
    modifier: Modifier = Modifier,
    color: Color = Color.Unspecified,
    style: TextStyle = androidx.compose.material3.LocalTextStyle.current,
    maxLines: Int = Int.MAX_VALUE,
    overflow: TextOverflow = TextOverflow.Clip,
    textAlign: androidx.compose.ui.text.style.TextAlign? = null,
    softWrap: Boolean = true,
    onTextLayout: ((androidx.compose.ui.text.TextLayoutResult) -> Unit)? = null,
) = androidx.compose.material3.Text(Tr.t(text), modifier, color = color, style = style, maxLines = maxLines, overflow = overflow, textAlign = textAlign, softWrap = softWrap, onTextLayout = onTextLayout)
