package app.contabot.android.ui.screens

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import app.contabot.android.AppViewModel
import app.contabot.android.Pairing
import app.contabot.android.ui.*
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions

/** Primera pantalla: la app no está atada a ningún servidor. QR de «Mi perfil → App móvil» o datos a mano. */
@Composable
fun ConnectScreen(vm: AppViewModel, initialServer: String = "", initialToken: String = "") {
    val c = CTheme.c
    var server by remember { mutableStateOf(initialServer) }
    var token by remember { mutableStateOf(initialToken) }
    var show by remember { mutableStateOf(false) }

    val scanner = rememberLauncherForActivityResult(ScanContract()) { result ->
        val text = result.contents ?: return@rememberLauncherForActivityResult
        val link = Pairing.parseLink(text)
        if (link == null) vm.failConnect("Ese QR no es de Contabot.") else { server = link.server; token = link.token; vm.connect(link.server, link.token) }
    }
    // Un enlace contabot://connect abierto desde fuera rellena y conecta.
    LaunchedEffect(initialServer, initialToken) { if (initialServer.isNotEmpty() && initialToken.isNotEmpty()) vm.connect(initialServer, initialToken) }

    Column(Modifier.fillMaxSize().statusBarsPadding().navigationBarsPadding().imePadding().verticalScroll(rememberScrollState()).padding(horizontal = 24.dp, vertical = 24.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
            Logo(32.dp); T("Contabot", Type.title)
        }
        Column(Modifier.padding(top = 24.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            T("Conecta tu servidor", Type.page.copy(fontSize = androidx.compose.ui.unit.TextUnit(28f, androidx.compose.ui.unit.TextUnitType.Sp)))
            T("Contabot es tuyo: esta app no habla con ningún servidor hasta que le digas cuál. Escanea el QR de Mi perfil → App móvil o escribe los datos a mano.", Type.body, c.t2)
        }
        PrimaryButton("Escanear QR", {
            scanner.launch(ScanOptions().setDesiredBarcodeFormats(ScanOptions.QR_CODE).setPrompt("Apunta al QR de Mi perfil → App móvil").setBeepEnabled(false).setOrientationLocked(false))
        }, Modifier.padding(top = 8.dp), enabled = !vm.connecting)

        Lbl("O a mano", c.t2, Modifier.padding(top = 8.dp))
        Field("Servidor", server, { server = it; vm.clearConnectError() }, placeholder = "https://finanzas.mi-casa.com", keyboard = KeyboardOptions(keyboardType = KeyboardType.Uri))
        Field("Token", token, { token = it; vm.clearConnectError() }, placeholder = "ctb_…", keyboard = KeyboardOptions(keyboardType = KeyboardType.Password),
            visual = if (show) VisualTransformation.None else PasswordVisualTransformation(),
            trailing = { IconAction(if (show) "eyeoff" else "eye", if (show) "Ocultar" else "Mostrar", { show = !show }, tint = c.t3) })
        T("El token se crea en Mi perfil → App móvil. Se guarda cifrado en este teléfono.", Type.meta, c.t3)

        vm.connectError?.let { Notice(it) }
        if (Pairing.isInsecure(Pairing.normalizeServer(server))) Notice("Esta dirección usa http (sin cifrar). Úsala solo en tu red de casa; fuera, publica Contabot con HTTPS.", Tone.Warn)
        PrimaryButton("Conectar", { vm.connect(server, token) }, busy = vm.connecting)
    }
}
