package app.contabot.android.i18n

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import java.util.Locale

/**
 * Traducción de la app. Igual que en la web, el texto en español es la clave y el inglés está en [En];
 * si falta una traducción se muestra el español. El idioma es el del teléfono: inglés si es «en» y español en
 * cualquier otro caso (la web también cae en español por defecto).
 *
 * `Tr.t("Guardar")` traduce un texto fijo; `Tr.f("Faltan {0} días", n)` traduce una plantilla y rellena sus huecos.
 * Los textos que llegan a pantalla pasan además por [t] en el componente de texto, así que basta con dejar el español.
 */
object Tr {
    /** Para pruebas o ajustes manuales; `null` = el idioma del teléfono. */
    @Volatile var override: String? = null

    /** Idioma elegido en el perfil de la web (`es`, `en`); `null` = no eligió: se usa el del teléfono. Es estado de Compose para que la pantalla se redibuje al cambiar. */
    var profile: String? by mutableStateOf(null)

    val code: String get() = override ?: profile?.takeIf { it == "en" || it == "es" } ?: if (Locale.getDefault().language == "en") "en" else "es"
    val isEnglish get() = code == "en"

    /** Cultura para fechas y números según el idioma de la app. */
    val locale: Locale get() = if (isEnglish) Locale.forLanguageTag("en-US") else Locale.forLanguageTag("es-ES")

    fun t(text: String): String = if (isEnglish) En.map[text] ?: text else text

    fun f(template: String, vararg args: Any?): String {
        var s = t(template)
        args.forEachIndexed { i, a -> s = s.replace("{$i}", a.toString()) }
        return s
    }

    /** Idioma que se envía al servidor para que sus mensajes de error lleguen traducidos. */
    val acceptLanguage: String get() = if (isEnglish) "en" else "es"
}
