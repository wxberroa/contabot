using Contabot.Domain.Accounts;
using Contabot.Domain.Receipts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using static Contabot.Tests.Domain.TestData;

namespace Contabot.Tests.Domain;

public class ReceiptTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0];
    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj"u8.ToArray();

    private static Transaction Expense() =>
        Transaction.Record(Day, "Compra", Eur(20m), Own("Cuenta", AccountKind.Checking), External("Tienda", AccountKind.Expense));

    [Fact]
    public void El_formato_se_detecta_por_el_contenido()
    {
        Assert.Equal(ReceiptFormat.Jpeg, ReceiptFormat.Detect(Jpeg));
        Assert.Equal(ReceiptFormat.Png, ReceiptFormat.Detect(Png));
        Assert.Equal(ReceiptFormat.Pdf, ReceiptFormat.Detect(Pdf));
        Assert.Equal(ReceiptFormat.WebP, ReceiptFormat.Detect("RIFF\0\0\0\0WEBPVP8 "u8));
        Assert.Equal(ReceiptFormat.Heic, ReceiptFormat.Detect([0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c', 0, 0]));
    }

    [Theory]
    [InlineData("<html><script>alert(1)</script></html>")]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>")]
    [InlineData("MZ este es un ejecutable")]
    public void Lo_que_no_es_foto_ni_pdf_se_rechaza_aunque_se_llame_factura_pdf(string text)
    {
        var ex = Assert.Throws<DomainException>(() =>
            Receipt.Attach(Expense(), "factura.pdf", System.Text.Encoding.UTF8.GetBytes(text), Now));
        Assert.Contains("Formato no admitido", ex.Message);
    }

    [Fact]
    public void Un_gasto_admite_comprobante_y_guarda_el_tipo_real()
    {
        var expense = Expense();
        var receipt = Receipt.Attach(expense, "ticket.png", Jpeg, Now); // dice .png pero es JPEG

        Assert.Equal(expense.Id, receipt.TransactionId);
        Assert.Equal(ReceiptFormat.Jpeg, receipt.ContentType);
        Assert.Equal(Jpeg.Length, receipt.Size);
        Assert.Equal(Now, receipt.UploadedAt);
    }

    [Fact]
    public void Ingresos_y_transferencias_no_admiten_comprobante()
    {
        var income = Transaction.Record(Day, "Nómina", Eur(1000m), External("Empresa", AccountKind.Revenue), Own("A", AccountKind.Checking));
        var transfer = Transaction.Record(Day, "Ahorro", Eur(50m), Own("A", AccountKind.Checking), Own("B", AccountKind.Savings));

        Assert.Throws<DomainException>(() => Receipt.Attach(income, "a.jpg", Jpeg, Now));
        Assert.Throws<DomainException>(() => Receipt.Attach(transfer, "a.jpg", Jpeg, Now));
    }

    [Fact]
    public void Vacio_o_demasiado_grande_se_rechaza()
    {
        Assert.Throws<DomainException>(() => Receipt.Attach(Expense(), "a.jpg", [], Now));

        var tooBig = new byte[Receipt.MaxBytes + 1];
        Jpeg.CopyTo(tooBig, 0);
        Assert.Throws<DomainException>(() => Receipt.Attach(Expense(), "a.jpg", tooBig, Now));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd.jpg")]
    [InlineData(@"C:\Users\yo\factura.jpg", "factura.jpg")]
    [InlineData("  ", "comprobante.jpg")]
    [InlineData(null, "comprobante.jpg")]
    [InlineData("foto\"\r\nX-Evil: 1.jpg", "fotoX-Evil: 1.jpg")]
    public void El_nombre_se_limpia_de_rutas_y_caracteres_de_control(string? input, string expected)
    {
        Assert.Equal(expected, Receipt.Attach(Expense(), input, Jpeg, Now).FileName);
    }

    [Fact]
    public void El_nombre_tiene_un_maximo()
    {
        var name = new string('a', 300) + ".jpg";
        Assert.Equal(120, Receipt.Attach(Expense(), name, Jpeg, Now).FileName.Length);
    }
}
