package app.contabot.android

import app.contabot.android.i18n.Tr
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Test

class TrTest {
    @After fun reset() { Tr.override = null }

    @Test fun `en espanol el texto se queda como esta`() {
        Tr.override = "es"
        assertEquals("Guardar", Tr.t("Guardar"))
        assertEquals("Faltan 3 días", Tr.f("Faltan {0} días", 3))
    }

    @Test fun `en ingles se traduce y se rellenan los huecos`() {
        Tr.override = "en"
        assertEquals("Save", Tr.t("Guardar"))
        assertEquals("3 days left", Tr.f("Faltan {0} días", 3))
    }

    @Test fun `un texto sin traduccion cae en espanol`() {
        Tr.override = "en"
        assertEquals("Supermercado La Esquina", Tr.t("Supermercado La Esquina"))
    }

    @Test fun `cada traduccion conserva los mismos huecos que el original`() {
        val hole = Regex("""\{\d+\}""")
        // El mapa es interno: se recorre a través de Tr con las claves conocidas del propio mapa.
        val map = app.contabot.android.i18n.En.map
        for ((es, en) in map) assertEquals("Huecos distintos en «$es»", hole.findAll(es).map { it.value }.sorted().toList(), hole.findAll(en).map { it.value }.sorted().toList())
    }
}
