package app.contabot.android

import org.junit.Assert.assertEquals
import org.junit.Test

class RouteTest {
    @Test fun `rutas conocidas`() {
        assertEquals(Route.Account("abc"), Route.parse("account/abc"))
        assertEquals(Route.Transaction("t1"), Route.parse("tx/t1"))
        assertEquals(Route.New, Route.parse("new"))
        assertEquals(Route.Home, Route.parse("budgets"))
        assertEquals(Route.Home, Route.parse("upcoming"))
    }

    @Test fun `rutas desconocidas o incompletas llevan al resumen`() {
        assertEquals(Route.Home, Route.parse(null))
        assertEquals(Route.Home, Route.parse(""))
        assertEquals(Route.Home, Route.parse("account/"))
        assertEquals(Route.Home, Route.parse("algo/nuevo"))
    }
}
