package app.contabot.android

import androidx.compose.ui.graphics.Color
import app.contabot.android.ui.screens.categoryPalette
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CategoryColorTest {
    @Test fun `la paleta son colores hexadecimales validos y sin repetir`() {
        assertEquals(categoryPalette.size, categoryPalette.toSet().size)
        assertTrue(categoryPalette.all { Regex("^#[0-9A-F]{6}$").matches(it) })
    }
}
