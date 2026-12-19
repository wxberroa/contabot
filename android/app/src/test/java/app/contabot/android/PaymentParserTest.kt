package app.contabot.android

import java.math.BigDecimal
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PaymentParserTest {
    private fun parse(title: String?, text: String?) = PaymentParser.parse(title, text)

    @Test fun `importe europeo con simbolo detras`() {
        val p = parse("Pago realizado", "4,50 € en Cafetería Sol con Visa ••4321")!!
        assertEquals(BigDecimal("4.50"), p.amount)
        assertEquals("EUR", p.currency)
        assertEquals("Cafetería Sol", p.merchant)
        assertEquals("4321", p.cardLast4)
        assertFalse(p.isIncome)
    }

    @Test fun `importe con simbolo delante y comercio en la segunda linea`() {
        val p = parse("€12.30 con Mastercard •••• 9876", "Supermercado Norte\nPago contactless")!!
        assertEquals(BigDecimal("12.30"), p.amount)
        assertEquals("9876", p.cardLast4)
        assertEquals("Supermercado Norte", p.merchant)
    }

    @Test fun `miles con punto y decimales con coma`() {
        assertEquals(BigDecimal("1234.56"), parse("Compra", "1.234,56 € en Electro Max")!!.amount)
    }

    @Test fun `miles con coma y decimales con punto en dolares`() {
        val p = parse("Payment", "You paid USD 1,234.56 at Apple Store")!!
        assertEquals(BigDecimal("1234.56"), p.amount)
        assertEquals("USD", p.currency)
        assertEquals("Apple Store", p.merchant)
    }

    @Test fun `el simbolo dolar es ambiguo y no se asume divisa`() {
        val p = parse("Payment", "You paid \$8.00 at Starbucks")!!
        assertEquals(BigDecimal("8.00"), p.amount)
        assertNull(p.currency)
    }

    @Test fun `tarjeta por texto terminada en`() {
        assertEquals("1111", parse("Pago", "20,00 € en Gasolinera, tarjeta terminada en 1111")!!.cardLast4)
    }

    @Test fun `una devolucion es un ingreso`() {
        val p = parse("Devolución", "Has recibido una devolución de 15,00 € de Zara")!!
        assertTrue(p.isIncome)
        assertEquals(BigDecimal("15.00"), p.amount)
    }

    @Test fun `sin palabra de pago no se interpreta`() {
        assertNull(parse("Tu saldo", "Tienes 1.200,00 € disponibles"))
        assertNull(parse("Oferta", "Hasta -50% en moda"))
    }

    @Test fun `sin importe no se interpreta`() {
        assertNull(parse("Pago realizado", "Gracias por tu compra"))
    }

    @Test fun `un importe cero se descarta`() {
        assertNull(parse("Pago", "0,00 € en Prueba"))
    }

    @Test fun `texto vacio`() {
        assertNull(parse(null, null))
        assertNull(parse("", " "))
    }

    @Test fun `el comercio nunca queda con ruido`() {
        val p = parse("Google Wallet", "Pago con tu Visa de 3,20 € en Kiosco Luna")!!
        assertNotNull(p.merchant)
        assertEquals("Kiosco Luna", p.merchant)
    }

    @Test fun `normalizacion de numeros`() {
        assertEquals(BigDecimal("4.5"), PaymentParser.normalizeNumber("4,5"))
        assertEquals(BigDecimal("1234"), PaymentParser.normalizeNumber("1.234"))
        assertEquals(BigDecimal("1234"), PaymentParser.normalizeNumber("1 234"))
        assertEquals(BigDecimal("12"), PaymentParser.normalizeNumber("12"))
    }

    @Test
    fun `devolucion con el comercio tras de`() {
        val p = parse("Devolución recibida", "Devolución de 12,00 € de Farmacia Central en Visa ••4321")!!
        assertEquals("Farmacia Central", p.merchant)
        assertEquals(true, p.isIncome)
        assertEquals("4321", p.cardLast4)
    }

    @Test fun `aviso de Google Wallet con el comercio de titulo y el importe al empezar el texto`() {
        val p = parse("LAB REF HIGUEY BONAO", "DOP 5,269.40 con Qik Mastercard ••0912")!!
        assertEquals(BigDecimal("5269.40"), p.amount)
        assertEquals("DOP", p.currency)
        assertEquals("LAB REF HIGUEY BONAO", p.merchant)
        assertEquals("0912", p.cardLast4)
        assertFalse(p.isIncome)
    }

    @Test fun `un importe con tarjeta pero sin forma de pago de Wallet sigue sin interpretarse`() {
        assertNull(parse("Aviso", "Tu saldo es DOP 5,269.40; tarjeta ••0912"))
    }
}
