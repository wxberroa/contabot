package app.contabot.android.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.contabot.android.AppViewModel
import app.contabot.android.data.ChatTurn
import app.contabot.android.i18n.Tr
import app.contabot.android.ui.*

private val suggestions = listOf(
    "Este mes" to "¿En qué gasté más este mes?",
    "Últimos 30 días" to "¿Cuánto he gastado en los últimos 30 días?",
    "Próximos pagos" to "¿Qué pagos tengo en los próximos días?",
    "Presupuestos" to "¿Cómo voy con mis presupuestos?",
)

/** Preguntas a la IA sobre los datos de Contabot. El modelo se puede cambiar para esta conversación. */
@Composable
fun ChatScreen(vm: AppViewModel, onBack: () -> Unit) {
    val c = CTheme.c
    var picking by remember { mutableStateOf(false) }
    var text by remember { mutableStateOf("") }
    val turns = vm.chatTurns
    val list = rememberLazyListState()

    LaunchedEffect(Unit) { if (vm.canChat && vm.chatModels == null) vm.loadChatModels() }
    // Al llegar una pregunta o su respuesta, se baja hasta ella.
    LaunchedEffect(turns.size, vm.chatBusy) { if (turns.isNotEmpty()) list.animateScrollToItem(turns.size) }

    val models = vm.chatModels
    val ready = vm.canChat && (models == null || models.succeeded)
    val doc = vm.attachment
    val hasPdf = doc?.ready == true
    val canSend = ready && !vm.chatBusy && (text.isNotBlank() || hasPdf)
    val send = { if (canSend) { vm.ask(text.ifBlank { Tr.t("Concilia este estado de cuenta con mis movimientos") }); text = "" } }

    val context = androidx.compose.ui.platform.LocalContext.current
    val picker = androidx.activity.compose.rememberLauncherForActivityResult(androidx.activity.result.contract.ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) {
            val resolver = context.contentResolver
            val name = runCatching {
                resolver.query(uri, arrayOf(android.provider.OpenableColumns.DISPLAY_NAME), null, null, null)?.use { if (it.moveToFirst()) it.getString(0) else null }
            }.getOrNull() ?: "estado.pdf"
            vm.attachStatement(name) { runCatching { resolver.openInputStream(uri)?.use { it.readBytes() } }.getOrNull() }
        }
    }

    Column(Modifier.fillMaxSize().imePadding()) {
        TopBar("Preguntas", sub = "Solo con los datos de Contabot", onBack = onBack) {
            if (turns.isNotEmpty()) TextAction("Nueva", { vm.newChat() }, Modifier.padding(end = 12.dp))
        }

        Box(Modifier.weight(1f)) {
            when {
                !vm.canChat -> Empty("Sin permiso para preguntar", "Vincula la app otra vez y marca «Preguntar a la IA» entre los permisos.", Modifier.padding(horizontal = 20.dp))
                models != null && !models.succeeded -> Empty("El chat no está disponible", models.error ?: "Pídele a un administrador que lo active en Configuración → Inteligencia artificial.", Modifier.padding(horizontal = 20.dp), action = "Reintentar", onAction = { vm.loadChatModels() })
                turns.isEmpty() -> Column(Modifier.padding(horizontal = 20.dp).padding(top = 12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    T("¿Qué quieres saber de tu dinero?", Type.page)
                    T("Respondo solo con los datos de Contabot, tal como están hoy.", Type.body, c.t2)
                    Column(Modifier.padding(top = 8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                        suggestions.forEach { (label, q) ->
                            Card(onClick = { vm.ask(Tr.t(q)) }, padding = 14.dp) {
                                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { Lbl(label); T(q, Type.bodyStrong) }
                            }
                        }
                    }
                }
                else -> LazyColumn(Modifier.fillMaxSize(), state = list, contentPadding = androidx.compose.foundation.layout.PaddingValues(horizontal = 20.dp, vertical = 8.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
                    itemsIndexed(turns) { _, t -> Turn(t, vm) }
                    item { if (vm.chatBusy) Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) { Dot(c.acc, 8.dp); T("Mirando tus datos…", Type.body, c.t3) } }
                }
            }
        }

        // Compositor: el modelo en una línea y debajo el campo; la nota de privacidad cierra la pantalla.
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp).padding(top = 6.dp).navigationBarsPadding().padding(bottom = 8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            if (vm.canChat && models?.succeeded == true && models.models.isNotEmpty()) {
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                    Row(
                        Modifier.clip(RoundedCornerShape(50)).background(c.bg2).pressable({ picking = true }, role = Role.Button).padding(horizontal = 12.dp, vertical = 7.dp),
                        verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp),
                    ) {
                        Dot(c.acc, 7.dp)
                        T(vm.chatModel ?: models.default ?: models.models.first(), Type.meta.copy(fontWeight = FontWeight.Medium), c.t2, maxLines = 1)
                        T("▾", Type.meta, c.t3)
                    }
                }
            }
            AttachmentBar(vm)
            val shape = RoundedCornerShape(26.dp)
            Row(Modifier.fillMaxWidth().heightIn(min = 52.dp).clip(shape).background(c.bg1).border(1.dp, c.line2, shape).padding(start = 6.dp, end = 6.dp, top = 4.dp, bottom = 4.dp), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(40.dp).clip(CircleShape).pressable({ picker.launch(arrayOf("application/pdf")) }, enabled = ready && !vm.chatBusy && !vm.attachBusy, role = Role.Button), contentAlignment = Alignment.Center) {
                    Ico("clip", if (ready) c.t2 else c.t3, 20.dp)
                }
                Box(Modifier.weight(1f).padding(vertical = 8.dp).padding(start = 6.dp)) {
                    if (text.isEmpty()) MText(if (hasPdf) Tr.t("Concilia este estado de cuenta con mis movimientos") else Tr.t("Pregunta algo sobre tus finanzas…"), color = c.t3, style = Type.body.copy(fontSize = 16.sp), maxLines = 1)
                    BasicTextField(
                        text, { if (it.length <= 600) text = it }, Modifier.fillMaxWidth(), enabled = ready, maxLines = 4,
                        textStyle = Type.body.copy(color = c.t1, fontSize = 16.sp), cursorBrush = SolidColor(c.acc),
                        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send), keyboardActions = androidx.compose.foundation.text.KeyboardActions(onSend = { send() }),
                    )
                }
                val on = canSend
                Box(Modifier.size(40.dp).clip(CircleShape).background(if (on) c.acc else c.bg2).pressable({ send() }, enabled = on, role = Role.Button), contentAlignment = Alignment.Center) {
                    Ico("arrow", if (on) c.accInk else c.t3, 20.dp)
                }
            }
            T("Se envían a la IA de tu servidor los datos que hacen falta para responder, sin números de cuenta.", Type.meta, c.t3, Modifier.fillMaxWidth(), align = androidx.compose.ui.text.style.TextAlign.Center)
        }
    }

    if (picking) models?.let { m ->
        Sheet({ picking = false }) {
            Column(Modifier.padding(horizontal = 20.dp).padding(bottom = 24.dp).navigationBarsPadding(), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                Lbl("Modelo de esta conversación")
                T("Solo cambia esta conversación; el predeterminado se elige en la web.", Type.meta, c.t3, Modifier.padding(bottom = 8.dp))
                val current = vm.chatModel ?: m.default
                androidx.compose.foundation.lazy.LazyColumn(Modifier.heightIn(max = 420.dp)) {
                    itemsIndexed(m.models) { _, name ->
                        Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).pressable({ vm.selectChatModel(name); picking = false }, role = Role.Button), verticalAlignment = Alignment.CenterVertically) {
                            T(name, Type.body, if (name == current) c.acc else c.t1, Modifier.weight(1f))
                            if (name == m.default) Pill("Predeterminado")
                            if (name == current) Ico("check", c.acc, 18.dp, Modifier.padding(start = 8.dp))
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun Turn(t: ChatTurn, vm: AppViewModel) {
    val c = CTheme.c
    when {
        t.fromUser -> T(t.text, Type.bodyStrong.copy(fontSize = 16.sp), c.t1, Modifier.padding(top = 6.dp))
        t.failed -> Notice(t.text)
        else -> Card(padding = 16.dp) {
            Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                androidx.compose.material3.Text(markup(t.text, c.t1), style = Type.body.copy(fontSize = 15.sp, lineHeight = 22.sp), color = c.t1)
                t.charts.forEach { ChartCard(it) }
                t.proposals.forEach { ProposalCard(it, vm) }
                t.reconciliation?.let { ReconciliationCard(it, vm) }
                Hairline()
                val clip = androidx.compose.ui.platform.LocalClipboardManager.current
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                    T(listOfNotNull(Tr.t("Datos de hoy"), t.model).joinToString(" · "), Type.meta, c.t3, Modifier.weight(1f), maxLines = 1)
                    TextAction("Copiar", { clip.setText(AnnotatedString(t.text)) })
                }
            }
        }
    }
}

/** Formato mínimo y seguro de la respuesta: **negrita**, viñetas y títulos; nada se interpreta como código ni enlace. */
internal fun markup(text: String, ink: androidx.compose.ui.graphics.Color): AnnotatedString = buildAnnotatedString {
    val lines = text.replace("\r", "").lines()
    lines.forEachIndexed { i, raw ->
        var line = raw.trimEnd()
        val heading = line.trimStart().startsWith("#")
        line = line.trimStart().let { l -> if (heading) l.trimStart('#').trim() else raw.trimEnd() }
        line = line.replace(Regex("^(\\s*)[-*] "), "$1• ")
        if (heading) withStyle(SpanStyle(fontWeight = FontWeight.SemiBold, color = ink)) { append(line) }
        else bold(line)
        if (i < lines.lastIndex) append("\n")
    }
}

private fun AnnotatedString.Builder.bold(line: String) {
    val parts = line.split("**")
    parts.forEachIndexed { i, p ->
        if (i % 2 == 1 && i < parts.lastIndex + (if (parts.size % 2 == 0) 0 else 1)) withStyle(SpanStyle(fontWeight = FontWeight.SemiBold)) { append(p) } else append(p)
    }
}

@Composable
private fun chartTitle(chart: app.contabot.android.data.ChatChart): String {
    val range = if (chart.from != null && chart.to != null) " · ${app.contabot.android.data.Fmt.dayShort(chart.from)} – ${app.contabot.android.data.Fmt.dayShort(chart.to)}" else ""
    val base = when (chart.id) {
        "ingresos-gastos" -> "Ingresos y gastos por mes"
        "patrimonio" -> "Patrimonio neto al cierre de cada mes"
        "gasto-diario" -> "Gasto por día, últimos 30 días"
        "gasto-mes" -> "Gasto por día, este mes"
        "rango-ingresos" -> "Ingresos"
        "rango-ingresos-gastos" -> "Ingresos y gastos"
        "rango-categorias" -> "Gasto por categoría"
        "rango-gastos" -> "Gastos"
        else -> "Gasto por categoría, últimos 30 días"
    }
    return Tr.t(base) + range
}

/** La gráfica de una respuesta, con los mismos dibujos de Estadísticas y el mismo estilo. */
@Composable
private fun ChartCard(chart: app.contabot.android.data.ChatChart) {
    val c = CTheme.c
    val shape = RoundedCornerShape(12.dp)
    Column(Modifier.fillMaxWidth().clip(shape).background(c.bg).border(1.dp, c.line, shape).padding(12.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            T(chartTitle(chart), Type.bodyStrong, c.t1, Modifier.weight(1f, fill = false), maxLines = 2)
            Lbl(chart.currency)
        }
        fun money(v: java.math.BigDecimal) = app.contabot.android.data.Fmt.money(v, chart.currency)
        when (chart.kind) {
            "columns" -> {
                val inc = chart.series.firstOrNull { it.role == "income" }?.values
                val exp = chart.series.firstOrNull { it.role == "expense" }?.values
                if (inc != null && exp != null && !chart.daily)
                    ColumnChart(chart.dates.mapIndexed { i, d -> app.contabot.android.data.MonthPoint(d, inc[i], exp[i], java.math.BigDecimal.ZERO, chart.lastInProgress && i == chart.dates.lastIndex) })
                else DailyBars(chart)
            }
            "line" -> NetWorthLine(chart.dates.mapIndexed { i, d -> app.contabot.android.data.MonthPoint(d, java.math.BigDecimal.ZERO, java.math.BigDecimal.ZERO, chart.series.first().values[i], false) })
            else -> {
                val values = chart.series.first().values
                val max = values.maxOrNull() ?: java.math.BigDecimal.ONE
                chart.names.forEachIndexed { i, name -> BarRow(name, values[i], max, money(values[i])) }
            }
        }
    }
}

/** Columnas por día o semana (o por mes con una sola serie): hasta dos series y solo el primer, el del medio y el último eje con etiqueta. */
@Composable
private fun DailyBars(chart: app.contabot.android.data.ChatChart) {
    val c = CTheme.c
    val series = chart.series
    val max = series.flatMap { it.values }.maxOrNull()?.toFloat()?.coerceAtLeast(1f) ?: 1f
    val count = chart.dates.size
    fun label(d: java.time.LocalDate) = if (chart.daily) app.contabot.android.data.Fmt.dayShort(d) else app.contabot.android.data.Fmt.monthShort(d)
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        androidx.compose.foundation.Canvas(Modifier.fillMaxWidth().height(112.dp)) {
            if (count == 0) return@Canvas
            val slot = size.width / count
            val bar = ((slot * 0.8f) / series.size).coerceAtMost(14.dp.toPx())
            val total = bar * series.size
            drawLine(c.line2, androidx.compose.ui.geometry.Offset(0f, size.height), androidx.compose.ui.geometry.Offset(size.width, size.height), 1.dp.toPx())
            for (i in 0 until count) series.forEachIndexed { k, s ->
                val h = (s.values[i].toFloat() / max) * (size.height - 6.dp.toPx())
                val alpha = if (chart.lastInProgress && i == count - 1) 0.55f else 1f
                drawRoundRect((if (s.role == "income") c.acc else c.neg).copy(alpha = alpha), androidx.compose.ui.geometry.Offset(slot * i + (slot - total) / 2 + bar * k, size.height - h), androidx.compose.ui.geometry.Size(bar, h.coerceAtLeast(1f)), androidx.compose.ui.geometry.CornerRadius(3.dp.toPx()))
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            listOf(0, count / 2, count - 1).filter { it in chart.dates.indices }.distinct().forEach { T(label(chart.dates[it]), Type.meta, c.t3) }
        }
        if (series.size > 1) Row(horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically) {
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) { Dot(c.acc); T("Ingresos", Type.meta, c.t2) }
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) { Dot(c.neg); T("Gastos", Type.meta, c.t2) }
        }
    }
}

/** Tarjeta de un movimiento propuesto por la IA: se crea solo al confirmar. */
@Composable
private fun ProposalCard(p: app.contabot.android.data.ChatProposal, vm: AppViewModel) {
    val c = CTheme.c
    val status = vm.proposalStatus[p.key]
    val shape = RoundedCornerShape(12.dp)
    Column(
        Modifier.fillMaxWidth().clip(shape).background(c.bg).border(1.dp, if (status == "saved") c.acc else c.accLine, shape).padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Lbl("Movimiento propuesto", modifier = Modifier.weight(1f))
            Pill(if (p.type == app.contabot.android.data.TxType.Income) "Ingreso" else "Gasto", if (p.type == app.contabot.android.data.TxType.Income) Tone.Ok else Tone.Neutral)
        }
        Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
            Money(app.contabot.android.data.Fmt.money(p.amount, p.currency), Type.value, c.t1)
            T(p.payee, Type.body, c.t2)
        }
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            listOf("Cuenta" to p.accountName, "Categoría" to (p.categoryName ?: "—"), "Fecha" to app.contabot.android.data.Fmt.dayShort(p.date)).forEach { (k, v) ->
                Row(Modifier.fillMaxWidth()) { T(k, Type.meta, c.t3, Modifier.weight(1f)); T(v, Type.meta, c.t1, maxLines = 1) }
            }
        }
        when (status) {
            "saved" -> T("Registrado", Type.bodyStrong, c.acc)
            "dismissed" -> T("No se registró", Type.body, c.t3)
            else -> {
                vm.proposalError[p.key]?.let { Notice(it) }
                if (!vm.canWrite) Notice("Este dispositivo no puede crear movimientos. Vincula la app otra vez con ese permiso.", Tone.Neutral)
                Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    PrimaryButton("Confirmar", { vm.confirmProposal(p) }, Modifier.weight(1f), enabled = vm.canWrite && status == null, busy = status == "busy")
                    GhostButton("Descartar", { vm.dismissProposal(p) }, Modifier.weight(1f), enabled = status == null)
                }
            }
        }
    }
}


/** El PDF adjunto a la próxima pregunta: su estado y, si hace falta, el cuadro de la contraseña (que solo va al servidor). */
@Composable
private fun AttachmentBar(vm: AppViewModel) {
    val c = CTheme.c
    val doc = vm.attachment
    var password by remember(doc?.id) { mutableStateOf("") }
    var show by remember(doc?.id) { mutableStateOf(false) }
    if (doc == null && !vm.attachBusy && vm.attachError == null) return
    Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
        if (vm.attachBusy && doc == null) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) { Dot(c.acc, 8.dp); T("Leyendo el PDF…", Type.body, c.t3) }
        }
        vm.attachError?.let { Notice(it) }
        if (doc != null) {
            val shape = RoundedCornerShape(12.dp)
            Row(Modifier.fillMaxWidth().clip(shape).background(c.bg1).border(1.dp, c.line, shape).padding(start = 12.dp, end = 4.dp, top = 6.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Ico(if (doc.ready) "file" else "lock", if (doc.ready) c.acc else c.t2, 18.dp)
                Column(Modifier.weight(1f)) {
                    T(doc.fileName, Type.bodyStrong, c.t1, maxLines = 1)
                    T(when (doc.state) { "ready" -> Tr.f("{0} fragmentos listos", doc.chunks); "needspassword" -> Tr.t("Protegido con contraseña"); "wrongpassword" -> Tr.t("Contraseña incorrecta"); else -> Tr.t("No se pudo leer") }, Type.meta, if (doc.state == "wrongpassword") c.neg else c.t3)
                }
                TextAction("Quitar", { vm.dropAttachment() })
            }
            if (doc.locked) {
                Field("Contraseña del PDF", password, { password = it }, keyboard = KeyboardOptions(keyboardType = androidx.compose.ui.text.input.KeyboardType.Password, imeAction = ImeAction.Done),
                    visual = if (show) androidx.compose.ui.text.input.VisualTransformation.None else androidx.compose.ui.text.input.PasswordVisualTransformation(),
                    actions = androidx.compose.foundation.text.KeyboardActions(onDone = { vm.unlockAttachment(password) }),
                    trailing = { IconAction(if (show) "eyeoff" else "eye", if (show) "Ocultar" else "Mostrar", { show = !show }, tint = c.t3) })
                PrimaryButton("Desbloquear", { vm.unlockAttachment(password) }, enabled = password.isNotEmpty(), busy = vm.attachBusy)
                T("La contraseña solo abre el archivo en tu servidor: no se guarda ni se envía a la IA.", Type.meta, c.t3)
            } else if (doc.ready) {
                T("Se enviará a la IA de tu servidor el texto del estado, con los números de tarjeta y de cuenta ocultos.", Type.meta, c.t3)
            }
        }
    }
}

/** Conciliación de un estado de cuenta: lo que falta en Contabot, con casillas. Nada se guarda hasta tocar «Registrar». */
@Composable
private fun ReconciliationCard(r: app.contabot.android.data.ChatReconciliation, vm: AppViewModel) {
    val c = CTheme.c
    val shape = RoundedCornerShape(12.dp)
    val pending = r.missing.filter { vm.proposalStatus[it.key] == null }
    val busy = r.missing.any { vm.proposalStatus[it.key] == "busy" }
    val saved = r.missing.count { vm.proposalStatus[it.key] == "saved" }
    val chosen = pending.count { vm.reconUnchecked[it.key] != true }
    Column(Modifier.fillMaxWidth().clip(shape).background(c.bg).border(1.dp, if (saved > 0 && pending.isEmpty()) c.acc else c.accLine, shape).padding(14.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Lbl(Tr.t("Conciliación") + " · " + r.accountName)
        Row(Modifier.fillMaxWidth()) {
            listOf(r.statementLines to "en el estado", r.matched to "ya estaban", r.missing.size to "faltan").forEachIndexed { i, (n, label) ->
                Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                    Money(n.toString(), Type.value, if (i == 2 && n > 0) c.neg else c.t1)
                    T(label, Type.meta, c.t3)
                }
            }
        }
        r.missing.forEach { p ->
            val status = vm.proposalStatus[p.key]
            val on = vm.reconUnchecked[p.key] != true
            Hairline()
            Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).pressable({ if (status == null) vm.reconUnchecked[p.key] = on }, enabled = status == null, role = Role.Checkbox), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                val box = RoundedCornerShape(6.dp)
                val filled = if (status == "saved") true else on && status != "dismissed"
                Box(Modifier.size(22.dp).clip(box).background(if (filled) c.acc else c.bg1).border(1.dp, if (filled) c.acc else c.line2, box), contentAlignment = Alignment.Center) {
                    if (filled) Ico("check", c.accInk, 16.dp)
                }
                Column(Modifier.weight(1f)) {
                    T(p.payee, Type.bodyStrong, c.t1, maxLines = 1)
                    T(app.contabot.android.data.Fmt.dayShort(p.date) + " · " + (p.categoryName ?: Tr.t("Sin categoría")) + when (status) { "saved" -> " · " + Tr.t("Registrado"); "dismissed" -> " · " + Tr.t("No se registró"); else -> "" }, Type.meta, c.t3, maxLines = 1)
                }
                Money((if (p.type == app.contabot.android.data.TxType.Income) "+" else "") + app.contabot.android.data.Fmt.money(p.amount, p.currency), Type.body, if (p.type == app.contabot.android.data.TxType.Income) c.acc else c.t1)
            }
            vm.proposalError[p.key]?.let { Notice(it) }
        }
        if (pending.isNotEmpty() || busy) {
            if (!vm.canWrite) Notice("Este dispositivo no puede crear movimientos. Vincula la app otra vez con ese permiso.", Tone.Neutral)
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                PrimaryButton(Tr.f("Registrar {0}", chosen), { vm.registerReconciliation(pending) }, Modifier.weight(1f), enabled = vm.canWrite && chosen > 0 && !busy, busy = busy)
                GhostButton("Descartar", { vm.dismissReconciliation(pending) }, Modifier.weight(1f), enabled = !busy)
            }
        } else if (r.missing.isNotEmpty()) {
            T(if (saved > 0) Tr.f("Registrados: {0}", saved) else Tr.t("No se registró nada"), Type.bodyStrong, if (saved > 0) c.acc else c.t3)
        }
        if (r.payments.isNotEmpty()) {
            Hairline()
            Lbl("Pagos a la tarjeta sin registrar")
            T("Regístralos como transferencia desde la cuenta que usaste.", Type.meta, c.t2)
            r.payments.forEach { T(it, Type.meta, c.t3) }
        }
        if (r.notOnStatement.isNotEmpty()) {
            Hairline()
            Lbl("En Contabot pero no en el estado")
            r.notOnStatement.take(10).forEach { T(it, Type.meta, c.t3) }
        }
    }
}
