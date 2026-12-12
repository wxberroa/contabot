package app.contabot.android

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PairingTest {
    @Test fun `lee el enlace que genera el servidor`() {
        val link = Pairing.parseLink("contabot://connect?server=https%3A%2F%2Ffinanzas.example.com&token=ctb_abc123_defghijklmnop")!!
        assertEquals("https://finanzas.example.com", link.server)
        assertEquals("ctb_abc123_defghijklmnop", link.token)
    }

    @Test fun `conserva puerto y subruta`() {
        val link = Pairing.parseLink("contabot://connect?server=http%3A%2F%2F192.168.2.10%3A8080%2Fcontabot&token=ctb_abc123_defghijklmnop")!!
        assertEquals("http://192.168.2.10:8080/contabot", link.server)
    }

    @Test fun `rechaza enlaces ajenos o incompletos`() {
        assertNull(Pairing.parseLink("https://example.com"))
        assertNull(Pairing.parseLink("contabot://connect?server=https%3A%2F%2Fx.com"))
        assertNull(Pairing.parseLink("contabot://connect?server=https%3A%2F%2Fx.com&token=corto"))
        assertNull(Pairing.parseLink("contabot://connect?token=ctb_abc123_defghijklmnop"))
    }

    @Test fun `normaliza la direccion escrita a mano`() {
        assertEquals("https://finanzas.example.com", Pairing.normalizeServer("  finanzas.example.com/ "))
        assertEquals("http://192.168.1.5:8080", Pairing.normalizeServer("http://192.168.1.5:8080/"))
        assertEquals("", Pairing.normalizeServer("   "))
    }

    @Test fun `detecta http sin cifrar`() {
        assertTrue(Pairing.isInsecure("http://192.168.1.5"))
        assertFalse(Pairing.isInsecure("https://x.com"))
    }
}
