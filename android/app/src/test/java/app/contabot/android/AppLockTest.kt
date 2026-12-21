package app.contabot.android

import app.contabot.android.lock.AppLock
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertTrue
import org.junit.Assert.assertThrows
import org.junit.Test

class AppLockTest {
    @Test fun `un PIN valido son de 4 a 8 digitos`() {
        assertTrue(AppLock.isValidPin("1234"))
        assertTrue(AppLock.isValidPin("12345678"))
        assertFalse(AppLock.isValidPin("123"))
        assertFalse(AppLock.isValidPin("123456789"))
        assertFalse(AppLock.isValidPin("12a4"))
        assertFalse(AppLock.isValidPin(""))
    }

    @Test fun `el PIN se verifica y no queda guardado en claro`() {
        val stored = AppLock.create("4821")
        assertFalse(stored.contains("4821"))
        assertTrue(AppLock.verify("4821", stored))
        assertFalse(AppLock.verify("4822", stored))
        assertFalse(AppLock.verify("abcd", stored))
    }

    @Test fun `cada PIN lleva su propia sal`() {
        assertNotEquals(AppLock.create("4821"), AppLock.create("4821"))
    }

    @Test fun `un valor guardado roto no abre nada`() {
        assertFalse(AppLock.verify("4821", null))
        assertFalse(AppLock.verify("4821", "sin-formato"))
        assertFalse(AppLock.verify("4821", "zz:yy"))
        assertFalse(AppLock.verify("4821", "abc:def"))
        assertFalse(AppLock.verify("4821", ":"))
    }

    @Test fun `crear un PIN invalido falla`() {
        assertThrows(IllegalArgumentException::class.java) { AppLock.create("12") }
    }

    @Test fun `se bloquea al arrancar y al volver pasado el margen`() {
        assertFalse(AppLock.shouldLock(false, null, 1_000))
        assertTrue(AppLock.shouldLock(true, null, 1_000))
        assertFalse(AppLock.shouldLock(true, 1_000, 10_000))
        assertTrue(AppLock.shouldLock(true, 1_000, 1_000 + AppLock.GRACE_MS))
    }

    @Test fun `los fallos seguidos imponen una espera creciente con tope`() {
        assertEquals(0, AppLock.lockoutMs(4))
        assertEquals(30_000, AppLock.lockoutMs(5))
        assertEquals(60_000, AppLock.lockoutMs(6))
        assertEquals(15 * 60_000L, AppLock.lockoutMs(10))
        assertEquals(15 * 60_000L, AppLock.lockoutMs(500))
    }
}
