package app.contabot.android.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.fragment.app.FragmentActivity
import app.contabot.android.AppViewModel
import app.contabot.android.i18n.Tr
import app.contabot.android.lock.AppLock
import app.contabot.android.lock.Biometrics
import kotlinx.coroutines.delay

/** Pantalla de PIN a pantalla completa, por encima de todo. La huella o la cara se ofrecen solas, pero el PIN siempre sirve. */
@Composable
fun LockScreen(vm: AppViewModel) {
    val c = CTheme.c
    val activity = LocalContext.current as? FragmentActivity
    var pin by remember { mutableStateOf("") }
    var wrong by remember { mutableStateOf(false) }
    var waitSeconds by remember { mutableIntStateOf(vm.pinWaitSeconds(System.currentTimeMillis())) }

    // Cuenta atrás de la espera tras demasiados fallos.
    LaunchedEffect(waitSeconds) {
        if (waitSeconds > 0) { delay(1000); waitSeconds = vm.pinWaitSeconds(System.currentTimeMillis()) }
    }
    // Al aparecer, pide la biometría si está activa y disponible.
    LaunchedEffect(Unit) {
        if (vm.biometric && activity != null && Biometrics.available(activity)) Biometrics.prompt(activity) { vm.unlockWithBiometric() }
    }

    fun press(digit: String) {
        if (waitSeconds > 0 || pin.length >= AppLock.MAX_PIN) return
        pin += digit; wrong = false
    }

    fun submit() {
        if (pin.length < AppLock.MIN_PIN) return
        if (!vm.unlockWithPin(pin, System.currentTimeMillis())) {
            wrong = true; pin = ""
            waitSeconds = vm.pinWaitSeconds(System.currentTimeMillis())
        }
    }

    Column(Modifier.fillMaxSize().background(c.bg).padding(horizontal = 32.dp), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
        T("Contabot", Type.hero)
        T("Escribe tu PIN para entrar", Type.body, c.t2, Modifier.padding(top = 8.dp))

        Row(Modifier.padding(vertical = 28.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) {
            repeat(maxOf(pin.length, AppLock.MIN_PIN)) { i ->
                Box(Modifier.size(14.dp).clip(CircleShape).background(if (i < pin.length) c.acc else c.line2))
            }
        }

        T(
            when {
                waitSeconds > 0 -> Tr.f("Demasiados intentos. Espera {0} s.", waitSeconds)
                wrong -> "PIN incorrecto"
                else -> " "
            },
            Type.meta, c.neg, Modifier.padding(bottom = 16.dp), align = TextAlign.Center,
        )

        listOf(listOf("1", "2", "3"), listOf("4", "5", "6"), listOf("7", "8", "9")).forEach { row ->
            Row(horizontalArrangement = Arrangement.spacedBy(16.dp), modifier = Modifier.padding(vertical = 6.dp)) { row.forEach { Key(it) { press(it) } } }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(16.dp), modifier = Modifier.padding(vertical = 6.dp)) {
            Key("⌫") { pin = pin.dropLast(1); wrong = false }
            Key("0") { press("0") }
            Key("OK", accent = pin.length >= AppLock.MIN_PIN) { submit() }
        }

        if (vm.biometric && activity != null && Biometrics.available(activity)) {
            Box(Modifier.padding(top = 20.dp).pressable({ Biometrics.prompt(activity) { vm.unlockWithBiometric() } })) {
                T("Usar huella o cara", Type.bodyStrong, c.acc)
            }
        }
    }
}

@Composable
private fun Key(label: String, accent: Boolean = false, onClick: () -> Unit) {
    val c = CTheme.c
    val shape = RoundedCornerShape(36.dp)
    Box(
        Modifier.size(72.dp).clip(shape).background(if (accent) c.acc else c.bg1).border(1.dp, c.line2, shape).pressable(onClick),
        contentAlignment = Alignment.Center,
    ) { T(label, Type.title, if (accent) c.accInk else c.t1, align = TextAlign.Center) }
}
