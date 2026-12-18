package app.contabot.android

import app.contabot.android.data.AppUpdate
import app.contabot.android.data.isNewerVersion
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class AppUpdateTest {
    @Test fun `una version posterior se anuncia`() {
        assertTrue(isNewerVersion("0.0.6", "0.0.5"))
        assertTrue(isNewerVersion("0.1.0", "0.0.9"))
        assertTrue(isNewerVersion("v1.0.0", "0.9.9"))
    }

    @Test fun `igual, anterior, prerelease o desarrollo no se anuncian`() {
        assertFalse(isNewerVersion("0.0.5", "0.0.5"))
        assertFalse(isNewerVersion("0.0.4", "0.0.5"))
        assertFalse(isNewerVersion("0.0.6-rc1", "0.0.5"))
        assertFalse(isNewerVersion("0.0.6", "0.0.0-dev"))
        assertFalse(isNewerVersion(null, "0.0.5"))
        assertFalse(isNewerVersion("basura", "0.0.5"))
    }

    @Test fun `solo avisa de la app si el APK publicado es mas nuevo`() {
        val u = AppUpdate("0.0.6", "0.0.5", "https://x/app.apk", "https://x/r")
        assertEquals(null, u.newerThan("0.0.5")) // el servidor es más nuevo, pero la app no cambió
        assertEquals("0.0.5", u.newerThan("0.0.4"))
    }
}
