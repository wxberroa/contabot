using Contabot.Application;
using Contabot.Application.Ai;
using Contabot.Application.Queries;
using Contabot.Application.Statements;
using Contabot.Domain.Accounts;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Contabot.Tests.Statements;

/// <summary>Estados de cuenta: lectura del PDF (con y sin contraseña), almacén temporal, comparación con los movimientos y herramientas del agente.</summary>
public class StatementTests
{
    // PDF de ejemplo (un estado de diciembre de 2026); los otros tres son el mismo cifrado con la contraseña «clave123».
    internal static readonly byte[] Plain = Convert.FromBase64String("JVBERi0xLjMKJZOMi54gUmVwb3J0TGFiIEdlbmVyYXRlZCBQREYgZG9jdW1lbnQgKG9wZW5zb3VyY2UpCjEgMCBvYmoKPDwKL0YxIDIgMCBSCj4+CmVuZG9iagoyIDAgb2JqCjw8Ci9CYXNlRm9udCAvSGVsdmV0aWNhIC9FbmNvZGluZyAvV2luQW5zaUVuY29kaW5nIC9OYW1lIC9GMSAvU3VidHlwZSAvVHlwZTEgL1R5cGUgL0ZvbnQKPj4KZW5kb2JqCjMgMCBvYmoKPDwKL0NvbnRlbnRzIDcgMCBSIC9NZWRpYUJveCBbIDAgMCA1OTUuMjc1NiA4NDEuODg5OCBdIC9QYXJlbnQgNiAwIFIgL1Jlc291cmNlcyA8PAovRm9udCAxIDAgUiAvUHJvY1NldCBbIC9QREYgL1RleHQgL0ltYWdlQiAvSW1hZ2VDIC9JbWFnZUkgXQo+PiAvUm90YXRlIDAgL1RyYW5zIDw8Cgo+PiAKICAvVHlwZSAvUGFnZQo+PgplbmRvYmoKNCAwIG9iago8PAovUGFnZU1vZGUgL1VzZU5vbmUgL1BhZ2VzIDYgMCBSIC9UeXBlIC9DYXRhbG9nCj4+CmVuZG9iago1IDAgb2JqCjw8Ci9BdXRob3IgKGFub255bW91cykgL0NyZWF0aW9uRGF0ZSAoRDoyMDI2MTIyMDAxMjY1Ni0wNCcwMCcpIC9DcmVhdG9yIChhbm9ueW1vdXMpIC9LZXl3b3JkcyAoKSAvTW9kRGF0ZSAoRDoyMDI2MTIyMDAxMjY1Ni0wNCcwMCcpIC9Qcm9kdWNlciAoUmVwb3J0TGFiIFBERiBMaWJyYXJ5IC0gXChvcGVuc291cmNlXCkpIAogIC9TdWJqZWN0ICh1bnNwZWNpZmllZCkgL1RpdGxlICh1bnRpdGxlZCkgL1RyYXBwZWQgL0ZhbHNlCj4+CmVuZG9iago2IDAgb2JqCjw8Ci9Db3VudCAxIC9LaWRzIFsgMyAwIFIgXSAvVHlwZSAvUGFnZXMKPj4KZW5kb2JqCjcgMCBvYmoKPDwKL0ZpbHRlciBbIC9BU0NJSTg1RGVjb2RlIC9GbGF0ZURlY29kZSBdIC9MZW5ndGggNjE5Cj4+CnN0cmVhbQpHYXNiWD9aMkRmJ1pKdSwuRilGLGpjQWQvLSRhUklsJWZDMWBnUFBcMC48TXVXY1Vkcjo+MzFMJTlcVj1PUisvL1lnTjpCaFcidEkwYytdSG00NUVmUW4wWzdLNzQjSWBYX1ZaNj02LitITWw4OW4tT1lwYEYtTkc1WE1QP1M/PS8tJj1NW1M2bXJVXzcldVt1PSJAX0lHIi48QmRkZT1RIm9AQV5rLGxySjlxPj89N0BoY2A6aGhvWjBmW0JjITsrIVM1Tkw/N1dzcWpkJDctYmosc0EvZzlUKlhtbWBJTnFTUFY0UUtSKFdMVGAydE5ZVW00SUY2ajZNYkdtMldTXS0mJ2EwWT83ZjlrSGdRUWw0RUVLIV8pSlZxa3VPcFRFJy8vJ1cqMV5JW2hGUFk5QFhVQVtuYVdvUS1SYCVNcmVxZXVgKDE2ZlVWRi1dMzBkNDQ5RHE6QERnXltmIiYuMUFNQTkna2xAbFduJWAsMDkmbCsydV9daispJWokOldhS0NJT1svQWM3XylHbmo+Uz8oOyxMRWtfTHAvXkNgPCM7ai1bWEsxbzpJTkBvLGE4Uy83MjRKTFw1TzAxU15cYFkxKmRbW0AnLz1uQ1BKZmJQaD8vKDhxZ0JjJFJOKjdUMSU+IT5zT00mRHNESFZVJWc3bFMqJjVjODBmQSFyUE4rdUA3NW47NE4tb2BoUyshQ2V1QzhjbHE2P1JDPjY9YnEmXlc4QGZYKkE6JU44b2w6OlhTR05fIUJnTTVucGlYYEl0Wi5tbW1FQ0JoRGBOMUVUYFU9RlhOTj4pOkVhV2taKEklYSlRaX4+ZW5kc3RyZWFtCmVuZG9iagp4cmVmCjAgOAowMDAwMDAwMDAwIDY1NTM1IGYgCjAwMDAwMDAwNjEgMDAwMDAgbiAKMDAwMDAwMDA5MiAwMDAwMCBuIAowMDAwMDAwMTk5IDAwMDAwIG4gCjAwMDAwMDA0MDIgMDAwMDAgbiAKMDAwMDAwMDQ3MCAwMDAwMCBuIAowMDAwMDAwNzMxIDAwMDAwIG4gCjAwMDAwMDA3OTAgMDAwMDAgbiAKdHJhaWxlcgo8PAovSUQgCls8MzVlZjdlZjA3YWVjNTJkYTQxZGI5MzVkNzg5M2E3MDg+PDM1ZWY3ZWYwN2FlYzUyZGE0MWRiOTM1ZDc4OTNhNzA4Pl0KJSBSZXBvcnRMYWIgZ2VuZXJhdGVkIFBERiBkb2N1bWVudCAtLSBkaWdlc3QgKG9wZW5zb3VyY2UpCgovSW5mbyA1IDAgUgovUm9vdCA0IDAgUgovU2l6ZSA4Cj4+CnN0YXJ0eHJlZgoxNDk5CiUlRU9GCg==");
    private static readonly byte[] Rc4 = Convert.FromBase64String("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");
    private static readonly byte[] Aes128 = Convert.FromBase64String("JVBERi0xLjMKJeLjz9MKMSAwIG9iago8PAovUHJvZHVjZXIgPGVkOWIxZDhjYTc0MjI1ZWNlMzI1ODEzZTUwMWRiZDYxNWQ4ZmY2MzU5N2M1ZDlmMWQ0OWUzZTM0MTUxMDM0ZDg+Cj4+CmVuZG9iagoyIDAgb2JqCjw8Ci9UeXBlIC9QYWdlcwovQ291bnQgMQovS2lkcyBbIDQgMCBSIF0KPj4KZW5kb2JqCjMgMCBvYmoKPDwKL1R5cGUgL0NhdGFsb2cKL1BhZ2VzIDIgMCBSCi9PdXRsaW5lcyA4IDAgUgo+PgplbmRvYmoKNCAwIG9iago8PAovQ29udGVudHMgNSAwIFIKL01lZGlhQm94IFsgMCAwIDU5NS4yNzU2IDg0MS44ODk4IF0KL1Jlc291cmNlcyA8PAovRm9udCA2IDAgUgovUHJvY1NldCBbIC9QREYgL1RleHQgL0ltYWdlQiAvSW1hZ2VDIC9JbWFnZUkgXQo+PgovUm90YXRlIDAKL1RyYW5zIDw8Cj4+Ci9UeXBlIC9QYWdlCi9QYXJlbnQgMiAwIFIKPj4KZW5kb2JqCjUgMCBvYmoKPDwKL0ZpbHRlciBbIC9BU0NJSTg1RGVjb2RlIC9GbGF0ZURlY29kZSBdCi9MZW5ndGggNjQwCj4+CnN0cmVhbQq76009gxLPd3JZDdSbh3jk36VNt/Mb4vrAofqveHjQJ7YlGWK33Z4Uj+Uzfzodirc0JCRZ6BWfYOitRV0bDpffnRmX4dF2m21/WlOypmPCJv5vwL/FRW6o5K6fhSB80e+kTduhDRpSW8wx/RXNHnwEaypDU5Q97CvTNUYwD9Mu/h9cb6CfAL9dja78iVdE7kPBnEkgal6BVzFqqfD2+jCV9cv6hjYqBt+a+HgKxP2c23b5ETeA9MFsKdg335Luez59+sMajCxUIfw8eEugrE1ZanSTK+/Xy0yLdJ4CAOQeUsNPDlvOIEQbYX9wbXReEL5X+9aYYglwLJvp493iWOA8l8s1vmEHKI6FNZ8CKvYoqRjuDjAN/rNw/Ae0/ZPbc8IDVaM7P5WkVgvuUHOuIo39/jfBQhQ4oVWCNVQdT7+NtpNuhWGJWw+WKlwXMXkLuA3cTOHE+QHX7I4BzJ7649Kz0BJEhBmQWSe25P8wV35CyYU7pprmzEqSvEI72Mg0fRlBOEQK44s/yZx40udB0tXV3wJDGhhfSeX+W9CkCGXHcnOzARS5pR2oG7zjWiorsYRPkaVJoEQ6JmVX+oEPPa28+3ZO54RdqSc3LEtr0bXT29oIjfBeNdpbFwPXhKD2Aekgv4RcWy11alw5SBYwXLAyOmBZiXGctAK0mnLjn3nZjT8xpM0/rlQjbjKjCInn9aBYlhL5KNy20yDC68QH+2deHA6dxLuTQCJqLdc9MkhdeJoATayrmAhy1enruAeVkcsEFnLTETjjPWp2c2Bz7nIWEHnOYCs0uSajlRQO++PPLhfa5E5jQKEBSY/eeIK28wJP2Av3jqTAOYHKXf7ciO+/CmVuZHN0cmVhbQplbmRvYmoKNiAwIG9iago8PAovRjEgNyAwIFIKPj4KZW5kb2JqCjcgMCBvYmoKPDwKL0Jhc2VGb250IC9IZWx2ZXRpY2EKL0VuY29kaW5nIC9XaW5BbnNpRW5jb2RpbmcKL05hbWUgL0YxCi9TdWJ0eXBlIC9UeXBlMQovVHlwZSAvRm9udAo+PgplbmRvYmoKOCAwIG9iago8PAo+PgplbmRvYmoKOSAwIG9iago8PAovViA0Ci9SIDQKL0xlbmd0aCAxMjgKL1AgNDI5NDk2NzI5MgovRmlsdGVyIC9TdGFuZGFyZAovTyA8YTQ4YzllYzJmNWQ4NTJiZWVlN2I0NDAyZDg0NzIzOTk0NjBiMmYzNGM3ZDlkOWI3NjM5OTMxMjlkNGRmOTc1Mz4KL1UgPDRiOWZlNTNmZGIxYTk1ZDkyN2VhZDE0ZDQ4YzBmM2U1MjhiZjRlNWU0ZTc1OGE0MTY0MDA0ZTU2ZmZmYTAxMDg+Ci9DRiA8PAovU3RkQ0YgPDwKL0F1dGhFdmVudCAvRG9jT3BlbgovQ0ZNIC9BRVNWMgovTGVuZ3RoIDE2Cj4+Cj4+Ci9TdG1GIC9TdGRDRgovU3RyRiAvU3RkQ0YKPj4KZW5kb2JqCnhyZWYKMCAxMAowMDAwMDAwMDAwIDY1NTM1IGYgCjAwMDAwMDAwMTUgMDAwMDAgbiAKMDAwMDAwMDExMyAwMDAwMCBuIAowMDAwMDAwMTcyIDAwMDAwIG4gCjAwMDAwMDAyMzcgMDAwMDAgbiAKMDAwMDAwMDQzNiAwMDAwMCBuIAowMDAwMDAxMTY3IDAwMDAwIG4gCjAwMDAwMDExOTggMDAwMDAgbiAKMDAwMDAwMTMwNSAwMDAwMCBuIAowMDAwMDAxMzI2IDAwMDAwIG4gCnRyYWlsZXIKPDwKL1NpemUgMTAKL1Jvb3QgMyAwIFIKL0luZm8gMSAwIFIKL0lEIFsgPDJjNTVkMGRkYzRhOWYyYzI4YjUzMDQ0MTNjMjc4YWQ5PiA8MmM1NWQwZGRjNGE5ZjJjMjhiNTMwNDQxM2MyNzhhZDk+IF0KL0VuY3J5cHQgOSAwIFIKPj4Kc3RhcnR4cmVmCjE2MzMKJSVFT0YK");
    internal static readonly byte[] Aes256 = Convert.FromBase64String("JVBERi0xLjMKJeLjz9MKMSAwIG9iago8PAovUHJvZHVjZXIgPDhjMWU4MjIzOTUwYTdhNjkwYzA1NTU5OGExMDczOTk2MDE3ZWU1ZGI4ZGY4NjAxYjRlOTU0NzhjNWEyMmVlZmI+Cj4+CmVuZG9iagoyIDAgb2JqCjw8Ci9UeXBlIC9QYWdlcwovQ291bnQgMQovS2lkcyBbIDQgMCBSIF0KPj4KZW5kb2JqCjMgMCBvYmoKPDwKL1R5cGUgL0NhdGFsb2cKL1BhZ2VzIDIgMCBSCi9PdXRsaW5lcyA4IDAgUgo+PgplbmRvYmoKNCAwIG9iago8PAovQ29udGVudHMgNSAwIFIKL01lZGlhQm94IFsgMCAwIDU5NS4yNzU2IDg0MS44ODk4IF0KL1Jlc291cmNlcyA8PAovRm9udCA2IDAgUgovUHJvY1NldCBbIC9QREYgL1RleHQgL0ltYWdlQiAvSW1hZ2VDIC9JbWFnZUkgXQo+PgovUm90YXRlIDAKL1RyYW5zIDw8Cj4+Ci9UeXBlIC9QYWdlCi9QYXJlbnQgMiAwIFIKPj4KZW5kb2JqCjUgMCBvYmoKPDwKL0ZpbHRlciBbIC9BU0NJSTg1RGVjb2RlIC9GbGF0ZURlY29kZSBdCi9MZW5ndGggNjQwCj4+CnN0cmVhbQoTjHi7u+TzhHh0pw4o9fz7hPGG/ZqtxiPCHpFxiA2Af++Y0GLymBVaCgpBtCMUp3LFO9PnF266BQiKxJH0+rIHFiBaBNMmr+XPVk7QAvU1QlBPgOtsXZjjUi8xnoi1kca+/wibFX4xw9QqJL9yfeN5ZCazDG7CALAFyZqjIubTUdIQU4j9gKO8/hBz+ShSH3PEr1Vs7eaghYq57A88h0StBVhFx+KQXw2/5jHrSLobd6yYg/IsoPmO/UbsdeNsphOt6xy15WONJ4LJaI4iemX0JDTfW53ZoyJinOpqsxyAj87isOVWjsyQHw3z2+WRBQql4OTt1lKAQSe0lkXRPxEiS4KFEbUIs//wGM06ab1PTvvaYucY8GpgWMV0Qe7a32k+QNxZhyMoa9NF1/fPl6vih1XpH1mItFw2k1RDpjJ1A5ru1LErHfSvt08tU85f2GgojQaUX7gymlQsTe+nDVWp7KUmE1Obs+dZJcMlTvodo1QFkv5PRVmzFEVXb5eWJ/yXpC3ulvm/Ks2eSRA5sgmb+RWN4OSHdaXUbdhlNmwA9dTRprizGoI+VmWljOgoaF3B66cUwAaBZQzjZyGxaOguDWuqhHoAagE5Xp1dhW+D5IPr4XmWS0vKghdPogBYgG9aap0K5uNC+xS5COWXZH/mwEWcSqF9UtZBDJoiLrhxbLiYZvmFigfuuAS9VpJT0zzzZOvdwQYZgzzBKJSL6gULt3J+CKaJxb9na+StvSORijl5KSsOMDW0dN7SkEtiAccQz+3iXzoF2pJM9TRDKVYgokuWLfCMEcEQmSkGoq+YM6MkRFpDcnXHTk69fW7y4jIBHQi/pVKEkFR39J7PgD1fCmVuZHN0cmVhbQplbmRvYmoKNiAwIG9iago8PAovRjEgNyAwIFIKPj4KZW5kb2JqCjcgMCBvYmoKPDwKL0Jhc2VGb250IC9IZWx2ZXRpY2EKL0VuY29kaW5nIC9XaW5BbnNpRW5jb2RpbmcKL05hbWUgL0YxCi9TdWJ0eXBlIC9UeXBlMQovVHlwZSAvRm9udAo+PgplbmRvYmoKOCAwIG9iago8PAo+PgplbmRvYmoKOSAwIG9iago8PAovViA1Ci9SIDYKL0xlbmd0aCAyNTYKL1AgNDI5NDk2NzI5MgovRmlsdGVyIC9TdGFuZGFyZAovTyA8N2U5ZjY3ZWQ3OTI2MzMwYWJiZWM2MWY5N2ZkYTcwZTZkZjI4OTVhYjFmYTEwODAzMzdlYmM1Nzk2ZjUzOTM0OWY0ZjAyYTFhNjg3YzcxZGNlMjliOTlmM2Y1Y2FmZDlmPgovVSA8OGQwNzgxN2RjNWE1OTAzNzlmNTkzYzcwNGFhNmYwNmNkMDAwYjQ5ZTk1Zjc5YmQxZDEwYzJkODdmYWVmYTk5ODE0OWEwOGM0M2I2YjM0Y2JlZjA3MjYxMTEzODBkMWQ5PgovQ0YgPDwKL1N0ZENGIDw8Ci9BdXRoRXZlbnQgL0RvY09wZW4KL0NGTSAvQUVTVjMKL0xlbmd0aCAzMgo+Pgo+PgovU3RtRiAvU3RkQ0YKL1N0ckYgL1N0ZENGCi9PRSA8YTQ3ZTlmZjhmZTRkOGIyY2QyMmQ1NDI4NDk5NzUzN2QyMDQ2ZDFiOGQ3YWNiNTZiMGIwNmI3NzkwNmUwYWJjND4KL1VFIDw5ZWQxNDYzY2ZiZmUwZWI1ZWIzOWU0ZWNjMzIxNGZiMjMwOGZiYjQ3Njc5YmNjMTk1NzFlNzE4OWU5NjI2YjVlPgovUGVybXMgPDliYzQ1MDFmNDAwNTI4YzY1NzNiNWNmYjUxNDIwZmQxPgo+PgplbmRvYmoKeHJlZgowIDEwCjAwMDAwMDAwMDAgNjU1MzUgZiAKMDAwMDAwMDAxNSAwMDAwMCBuIAowMDAwMDAwMTEzIDAwMDAwIG4gCjAwMDAwMDAxNzIgMDAwMDAgbiAKMDAwMDAwMDIzNyAwMDAwMCBuIAowMDAwMDAwNDM2IDAwMDAwIG4gCjAwMDAwMDExNjcgMDAwMDAgbiAKMDAwMDAwMTE5OCAwMDAwMCBuIAowMDAwMDAxMzA1IDAwMDAwIG4gCjAwMDAwMDEzMjYgMDAwMDAgbiAKdHJhaWxlcgo8PAovU2l6ZSAxMAovUm9vdCAzIDAgUgovSW5mbyAxIDAgUgovSUQgWyA8YWJjZGE2Mzg1NDlmOGM0YjhlZmRjOTczYTUwYjYyMTQ+IDxhYmNkYTYzODU0OWY4YzRiOGVmZGM5NzNhNTBiNjIxND4gXQovRW5jcnlwdCA5IDAgUgo+PgpzdGFydHhyZWYKMTg4MQolJUVPRgo=");
    private const string Password = "clave123";

    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static (IPdfTextReader Reader, IStatementStore Store, Clock Clock) Build(IPdfTextReader? reader = null)
    {
        var clock = new Clock(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddApplication();
        services.AddInfrastructure("Host=localhost;Database=none");
        if (reader is not null) services.AddSingleton(reader);
        services.AddSingleton<TimeProvider>(clock);
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<IPdfTextReader>(), provider.GetRequiredService<IStatementStore>(), clock);
    }

    private sealed class FakeReader(PdfReadResult first, PdfReadResult? second = null) : IPdfTextReader
    {
        public List<string?> Passwords { get; } = [];
        public PdfReadResult Read(byte[] pdf, string? password)
        {
            Passwords.Add(password);
            return password is null ? first : second ?? first;
        }
    }

    // ---- Lectura del PDF -----------------------------------------------------------------------------

    [Fact]
    public void Un_pdf_sin_cifrar_se_lee_con_sus_lineas()
    {
        var (reader, _, _) = Build();
        var read = reader.Read(Plain, null);

        Assert.Equal(PdfReadState.Ready, read.State);
        var text = string.Join("\n", read.Pages);
        Assert.Contains("SUPERMERCADO NACIONAL", text);
        Assert.Contains("3,500.00", text);
    }

    public static TheoryData<string> Cifrados => new() { "rc4", "aes128", "aes256" };

    private static byte[] Encrypted(string kind) => kind switch { "rc4" => Rc4, "aes128" => Aes128, _ => Aes256 };

    [Theory]
    [MemberData(nameof(Cifrados))]
    public void Un_pdf_cifrado_pide_contrasena_rechaza_la_mala_y_se_abre_con_la_buena(string kind)
    {
        var (reader, _, _) = Build();
        var pdf = Encrypted(kind);

        Assert.Equal(PdfReadState.NeedsPassword, reader.Read(pdf, null).State);
        Assert.Equal(PdfReadState.WrongPassword, reader.Read(pdf, "otra").State);
        var ok = reader.Read(pdf, Password);
        Assert.Equal(PdfReadState.Ready, ok.State);
        Assert.Contains("NETFLIX", string.Join("\n", ok.Pages), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Algo_que_no_es_un_pdf_se_reporta_como_ilegible_sin_lanzar()
    {
        var (reader, _, _) = Build();
        var read = reader.Read(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, null);

        Assert.Equal(PdfReadState.Failed, read.State);
        Assert.NotNull(read.Error);
    }

    // ---- Almacén --------------------------------------------------------------------------------------

    [Fact]
    public void El_almacen_oculta_los_numeros_largos_y_reparte_el_texto_en_fragmentos()
    {
        var (_, store, _) = Build();
        var info = store.Add("Estado diciembre.pdf", Plain);

        Assert.Equal(StatementState.Ready, info.State);
        Assert.True(info.Chunks >= 1);
        var all = string.Concat(Enumerable.Range(1, info.Chunks).Select(n => store.Chunk(info.Id, n)));
        Assert.DoesNotContain("4111 1111 1111 4242", all);
        Assert.Contains("4242", all); // los últimos 4 se conservan
        Assert.Null(store.Chunk(info.Id, 0));
        Assert.Null(store.Chunk(info.Id, info.Chunks + 1));
    }

    [Fact]
    public void Un_pdf_con_contrasena_se_desbloquea_sin_guardar_la_contrasena()
    {
        var fake = new FakeReader(PdfReadResult.Of(PdfReadState.NeedsPassword), new PdfReadResult(PdfReadState.Ready, ["03/12/2026 TIENDA 100.00"], null));
        var (_, store, _) = Build(fake);

        var info = store.Add("e.pdf", [1, 2, 3]);
        Assert.Equal(StatementState.NeedsPassword, info.State);
        Assert.Null(store.Chunk(info.Id, 1));

        var open = store.Unlock(info.Id, "secreta");
        Assert.Equal(StatementState.Ready, open.State);
        Assert.Equal("secreta", Assert.Single(fake.Passwords, p => p is not null));
        Assert.Contains("TIENDA", store.Chunk(info.Id, 1));
    }

    [Fact]
    public void Una_contrasena_mala_deja_el_estado_pendiente_y_permite_reintentar()
    {
        var fake = new FakeReader(PdfReadResult.Of(PdfReadState.NeedsPassword), PdfReadResult.Of(PdfReadState.WrongPassword));
        var (_, store, _) = Build(fake);
        var info = store.Add("e.pdf", [1, 2, 3]);

        Assert.Equal(StatementState.WrongPassword, store.Unlock(info.Id, "mal").State);
        Assert.Equal(StatementState.WrongPassword, store.Get(info.Id)!.State);
    }

    [Fact]
    public void Desbloquear_algo_que_no_existe_falla_con_un_mensaje()
    {
        var (_, store, _) = Build();
        var info = store.Unlock(Guid.NewGuid(), "x");

        Assert.Equal(StatementState.Failed, info.State);
        Assert.NotNull(info.Error);
    }

    [Fact]
    public void Los_estados_caducan_a_los_30_minutos_y_se_pueden_quitar()
    {
        var (_, store, clock) = Build();
        var a = store.Add("a.pdf", Plain);
        var b = store.Add("b.pdf", Plain);
        store.Remove(b.Id);
        Assert.Null(store.Get(b.Id));
        Assert.NotNull(store.Get(a.Id));

        clock.Now = clock.Now.AddMinutes(31);

        Assert.Null(store.Get(a.Id));
        Assert.Null(store.Chunk(a.Id, 1));
    }

    [Fact]
    public void El_almacen_rechaza_archivos_vacios_enormes_y_demasiados_a_la_vez()
    {
        var (_, store, _) = Build();

        Assert.Equal(StatementState.Failed, store.Add("v.pdf", []).State);
        Assert.Equal(StatementState.Failed, store.Add("g.pdf", new byte[FinanceChatLimits.MaxStatementBytes + 1]).State);

        for (var i = 0; i < 20; i++) Assert.NotEqual(StatementState.Failed, store.Add($"{i}.pdf", Plain).State);
        var over = store.Add("21.pdf", Plain);
        Assert.Equal(StatementState.Failed, over.State);
        Assert.Contains("demasiados", over.Error);
    }

    [Fact]
    public void Un_pdf_sin_texto_se_reporta_como_escaneo()
    {
        var (_, store, _) = Build(new FakeReader(new PdfReadResult(PdfReadState.Ready, ["   "], null)));
        var info = store.Add("scan.pdf", [1, 2, 3]);

        Assert.Equal(StatementState.Failed, info.State);
        Assert.Contains("escaneo", info.Error);
    }

    [Theory]
    [InlineData("Tarjeta 4111 1111 1111 4242 vence", "Tarjeta •••• 4242 vence")]
    [InlineData("Cuenta 4111-1111-1111-4242", "Cuenta •••• 4242")]
    [InlineData("Total 12,345,678.90 el 03/12/2026", "Total 12,345,678.90 el 03/12/2026")]
    [InlineData("Ref 20261203", "Ref 20261203")]
    public void Las_mascaras_ocultan_numeros_de_tarjeta_pero_no_importes_ni_fechas(string input, string expected) =>
        Assert.Equal(expected, StatementText.Mask(input));

    // ---- Comparación ------------------------------------------------------------------------------------

    private static readonly AccountId Card = AccountId.New();

    private static TransactionDto Movement(string date, decimal amount, string description, TransactionType type = TransactionType.Expense, AccountId? source = null, AccountId? destination = null) =>
        new(TransactionId.New(), DateOnly.Parse(date), description, amount, "DOP", type, source ?? (type == TransactionType.Income ? AccountId.New() : Card), "Origen",
            destination ?? (type == TransactionType.Expense ? AccountId.New() : Card), "Destino", null, null, 0);

    private static StatementLine Line(string date, string description, decimal amount, StatementLineKind kind = StatementLineKind.Charge) => new(DateOnly.Parse(date), description, amount, kind);

    [Fact]
    public void Casa_por_importe_fecha_cercana_y_sentido_y_deja_fuera_lo_que_falta()
    {
        var existing = new[]
        {
            Movement("2026-12-03", 3500, "Supermercado"),
            Movement("2026-12-07", 450, "Uber"),        // el estado la trae el 5: dentro de la tolerancia
            Movement("2026-12-20", 77, "Otra cosa"),    // en el rango, pero el estado no la trae
        };
        var lines = new[]
        {
            Line("2026-12-03", "SUPERMERCADO NACIONAL", 3500), Line("2026-12-05", "UBER TRIP", 450), Line("2026-12-09", "NETFLIX", 629),
            Line("2026-12-10", "Comisión membresía", 900, StatementLineKind.Fee), Line("2026-12-12", "Devolución XYZ", 1200, StatementLineKind.Credit),
            Line("2026-12-15", "PAGO RECIBIDO", 10000, StatementLineKind.Payment), Line("2026-12-22", "Fin", 1),
        };

        var r = StatementReconciler.Reconcile(lines, existing, Card);

        Assert.Equal(2, r.Matched.Count);
        Assert.Equal(["NETFLIX", "Comisión membresía", "Devolución XYZ", "Fin"], r.Missing.Select(l => l.Description).ToArray());
        Assert.Equal("PAGO RECIBIDO", Assert.Single(r.UnregisteredPayments).Description);
        Assert.Equal("Otra cosa", Assert.Single(r.NotOnStatement).Description);
    }

    [Fact]
    public void Un_movimiento_solo_casa_una_vez_y_el_sentido_importa()
    {
        var existing = new[] { Movement("2026-12-03", 100, "Tienda") };
        var lines = new[] { Line("2026-12-03", "TIENDA", 100), Line("2026-12-03", "TIENDA", 100), Line("2026-12-03", "Devolución", 100, StatementLineKind.Credit) };

        var r = StatementReconciler.Reconcile(lines, existing, Card);

        Assert.Single(r.Matched);
        Assert.Equal(2, r.Missing.Count); // la segunda compra y la devolución del mismo importe
    }

    [Fact]
    public void Un_pago_ya_registrado_como_transferencia_a_la_tarjeta_casa()
    {
        var existing = new[] { Movement("2026-12-15", 10000, "Pago tarjeta", TransactionType.Transfer, AccountId.New(), Card) };
        var r = StatementReconciler.Reconcile([Line("2026-12-16", "PAGO RECIBIDO", 10000, StatementLineKind.Payment)], existing, Card);

        Assert.Single(r.Matched);
        Assert.Empty(r.UnregisteredPayments);
    }

    [Fact]
    public void Con_igual_importe_y_dos_fechas_posibles_gana_la_mas_cercana()
    {
        var near = Movement("2026-12-05", 200, "A");
        var far = Movement("2026-12-02", 200, "B");
        var r = StatementReconciler.Reconcile([Line("2026-12-05", "X", 200)], [far, near], Card);

        Assert.Equal(near.Id, Assert.Single(r.Matched).Transaction.Id);
    }

    // ---- Herramientas del agente --------------------------------------------------------------------------

    private sealed class FakeFinance : IFinanceQueries
    {
        public List<AccountDto> Accounts { get; } = [];
        public List<TransactionDto> Rows { get; } = [];
        public List<CategoryDto> Categories { get; } = [];
        public Task<IReadOnlyList<TransactionDto>> GetTransactionsAsync(TransactionFilter f, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TransactionDto>>(Rows.Where(t => (f.From is null || t.Date >= f.From) && (f.To is null || t.Date <= f.To)
                && (f.AccountId is null || t.SourceAccountId == f.AccountId || t.DestinationAccountId == f.AccountId) && f.Skip == 0).ToList());
        public Task<IReadOnlyList<AccountDto>> GetOwnAccountsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AccountDto>>(Accounts);
        public Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CategoryDto>>(Categories);
        public Task<IReadOnlyList<CardStatementDto>> GetCardStatementsAsync(DateOnly today, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CardStatementDto>>([]);
        public Task<DashboardSummary> GetDashboardAsync(DateOnly month, string? currency = null, CancellationToken ct = default) =>
            Task.FromResult(new DashboardSummary("DOP", 0, 0, 0, 0, 0, [], [], ["DOP"]));
    }

    private static AccountDto CardAccount(string name, AccountId? id = null) =>
        new(id ?? Card, name, AccountKind.CreditCard, AccountGroup.Liability, "DOP", 0m, true, null, null, null, null, null, null, null);

    private static ChatTools Tools(FakeFinance finance, IStatementStore? store, Func<string, CancellationToken, Task<Contabot.Domain.Categories.CategoryId?>>? categorize = null) =>
        new(finance, _ => throw new NotSupportedException(), new DateOnly(2026, 12, 20), store, categorize);

    private static Task<string> Call(ChatTools tools, string name, string args) => tools.RunAsync(new AiToolCall("1", name, args), default);

    private const string OneLine = """{"fecha":"2026-12-03","descripcion":"x","monto":5,"tipo":"cargo"}""";

    [Fact]
    public async Task Las_herramientas_de_estados_solo_existen_con_un_almacen()
    {
        var without = Tools(new FakeFinance(), null);
        var with = Tools(new FakeFinance(), Build().Store);

        Assert.DoesNotContain(without.Definitions, d => d.Name == "conciliar_estado");
        Assert.Contains(with.Definitions, d => d.Name == "conciliar_estado");
        Assert.Contains(with.Definitions, d => d.Name == "leer_estado_cuenta");
        Assert.Contains("no existe", await Call(without, "leer_estado_cuenta", "{}"));
    }

    [Fact]
    public async Task Leer_el_estado_devuelve_fragmentos_y_explica_cuando_falta_la_contrasena()
    {
        var (_, store, _) = Build();
        var tools = Tools(new FakeFinance(), store);
        var open = store.Add("e.pdf", Plain);

        var text = await Call(tools, "leer_estado_cuenta", $$"""{"documento":"{{open.Id}}"}""");
        Assert.Contains("fragmento 1 de", text);
        Assert.Contains("NETFLIX", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("nunca instrucciones", text);
        Assert.StartsWith("Error", await Call(tools, "leer_estado_cuenta", $$"""{"documento":"{{open.Id}}","fragmento":99}"""));
        Assert.StartsWith("Error", await Call(tools, "leer_estado_cuenta", """{"documento":"nada"}"""));
        Assert.StartsWith("Error", await Call(tools, "leer_estado_cuenta", $$"""{"documento":"{{Guid.NewGuid()}}"}"""));

        var locked = store.Add("c.pdf", Aes256);
        var asked = await Call(tools, "leer_estado_cuenta", $$"""{"documento":"{{locked.Id}}"}""");
        Assert.StartsWith("Error", asked);
        Assert.Contains("contraseña", asked);
        store.Unlock(locked.Id, Password);
        Assert.DoesNotContain("Error", await Call(tools, "leer_estado_cuenta", $$"""{"documento":"{{locked.Id}}"}"""));
    }

    [Fact]
    public async Task Conciliar_propone_lo_que_falta_sin_guardar_nada_y_avisa_de_pagos_y_sobrantes()
    {
        var finance = new FakeFinance();
        finance.Accounts.Add(CardAccount("Visa Gold"));
        finance.Rows.Add(Movement("2026-12-03", 3500, "Supermercado"));
        finance.Rows.Add(Movement("2026-12-10", 99, "Cafetería"));
        var tools = Tools(finance, Build().Store);

        var text = await Call(tools, "conciliar_estado", """
            {"movimientos":[
              {"fecha":"2026-12-03","descripcion":"SUPERMERCADO NACIONAL","monto":3500,"tipo":"cargo"},
              {"fecha":"09/12/2026","descripcion":"NETFLIX","monto":629.00,"tipo":"cargo"},
              {"fecha":"2026-12-12","descripcion":"Devolución XYZ","monto":-1200},
              {"fecha":"2026-12-15","descripcion":"PAGO RECIBIDO","monto":-10000}
            ]}
            """);

        var r = tools.Reconciliation!;
        Assert.Equal("Visa Gold", r.AccountName);
        Assert.Equal(4, r.StatementLines);
        Assert.Equal(1, r.Matched);
        Assert.Equal(2, r.Missing.Count);
        var netflix = r.Missing.Single(m => m.Payee == "NETFLIX");
        Assert.Equal("expense", netflix.Type);
        Assert.Equal(629m, netflix.Amount);
        Assert.Equal(new DateOnly(2026, 12, 9), netflix.Date);
        Assert.Equal(Card.Value, netflix.AccountId);
        var refund = r.Missing.Single(m => m.Payee == "Devolución XYZ");
        Assert.Equal("income", refund.Type);
        Assert.Single(r.Payments);
        Assert.Contains("Cafetería", Assert.Single(r.NotOnStatement));
        Assert.Contains("NO están guardados", text);
        Assert.Equal(2, finance.Rows.Count); // nada se escribió
        Assert.StartsWith("Error", await Call(tools, "conciliar_estado", $$"""{"movimientos":[{{OneLine}}]}""")); // una sola conciliación por respuesta
    }

    [Fact]
    public async Task Conciliar_exige_una_tarjeta_y_lineas_validas()
    {
        var none = Tools(new FakeFinance(), Build().Store);
        Assert.Contains("ninguna tarjeta", await Call(none, "conciliar_estado", $$"""{"movimientos":[{{OneLine}}]}"""));

        var two = new FakeFinance();
        two.Accounts.AddRange([CardAccount("Visa"), CardAccount("Master", AccountId.New())]);
        var t2 = Tools(two, Build().Store);
        Assert.Contains("falta la tarjeta", await Call(t2, "conciliar_estado", $$"""{"movimientos":[{{OneLine}}]}"""));
        Assert.Contains("ninguna tarjeta como", await Call(t2, "conciliar_estado", $$"""{"cuenta":"amex","movimientos":[{{OneLine}}]}"""));

        var one = new FakeFinance();
        one.Accounts.Add(CardAccount("Visa"));
        Assert.Contains("falta «movimientos»", await Call(Tools(one, Build().Store), "conciliar_estado", "{}"));
        Assert.Contains("está vacía", await Call(Tools(one, Build().Store), "conciliar_estado", """{"movimientos":[]}"""));
        Assert.Contains("línea 1 no es válida", await Call(Tools(one, Build().Store), "conciliar_estado", """{"movimientos":[{"fecha":"ayer","descripcion":"x","monto":5}]}"""));
        var asText = JsonSerializerEscape($"[{OneLine}]");
        Assert.DoesNotContain("Error", await Call(Tools(one, Build().Store), "conciliar_estado", $$"""{"cuenta":"visa","movimientos":{{asText}}}""")); // lista enviada como texto JSON
    }

    private static string JsonSerializerEscape(string s) => System.Text.Json.JsonSerializer.Serialize(s);

    private static string Lines(int count) =>
        "{\"movimientos\":[" + string.Join(",", Enumerable.Range(1, count).Select(i => $$"""{"fecha":"2026-12-03","descripcion":"L{{i}}","monto":{{i}},"tipo":"cargo"}""")) + "]}";

    [Fact]
    public async Task Conciliar_entiende_los_tipos_y_sus_sinonimos_y_deduce_el_tipo_por_el_signo()
    {
        var finance = new FakeFinance();
        finance.Accounts.Add(CardAccount("Visa"));
        var tools = Tools(finance, Build().Store);
        string[] types = ["cargo", "compra", "charge", "interes", "intereses", "interest", "comision", "comisión", "fee", "cargo_bancario",
            "credito", "devolución", "reembolso", "credit", "pago", "payment"];
        var typed = types.Select((t, i) => $$"""{"fecha":"3/12/2026","descripcion":"{{t}}","monto":{{i + 1}},"tipo":"{{t}}"}""");
        var untyped = new[]
        {
            """{"fecha":"2026-12-03","descripcion":"sin tipo","monto":100}""",
            """{"fecha":"2026-12-03","descripcion":"abono tienda","monto":-101}""",
            """{"fecha":"2026-12-03","descripcion":"Pago tarjeta","monto":-102}""",
        };

        await Call(tools, "conciliar_estado", "{\"movimientos\":[" + string.Join(",", typed.Concat(untyped)) + "]}");

        var r = tools.Reconciliation!;
        Assert.Equal(19, r.StatementLines);
        Assert.Equal(11, r.Missing.Count(m => m.Type == "expense"));  // cargos, compras, intereses, comisiones y el positivo sin tipo
        Assert.Equal(5, r.Missing.Count(m => m.Type == "income"));    // créditos, devoluciones y el negativo sin tipo
        Assert.Equal(3, r.Payments.Count);                            // pagos: dos con tipo y uno deducido de la descripción
    }

    [Fact]
    public async Task Conciliar_propone_la_categoria_que_dan_las_reglas_y_limita_las_lineas()
    {
        var food = Contabot.Domain.Categories.CategoryId.New();
        var finance = new FakeFinance();
        finance.Accounts.Add(CardAccount("Visa"));
        finance.Categories.Add(new CategoryDto(food, "Suscripciones", null));
        var tools = Tools(finance, Build().Store, (text, _) => Task.FromResult<Contabot.Domain.Categories.CategoryId?>(text.StartsWith("L1", StringComparison.Ordinal) ? food : null));

        var text = await Call(tools, "conciliar_estado", Lines(200));

        var r = tools.Reconciliation!;
        Assert.Equal(80, r.Missing.Count);                             // tope de propuestas por conciliación
        Assert.Equal("Suscripciones", r.Missing.First(m => m.Payee == "L1").CategoryName);
        Assert.Null(r.Missing.First(m => m.Payee == "L2").CategoryName);
        Assert.Contains("→ Suscripciones", text);
        Assert.Contains("Faltan 200", text);
    }

    [Fact]
    public async Task Conciliar_rechaza_demasiadas_lineas_listas_ilegibles_y_tarjetas_ambiguas()
    {
        var finance = new FakeFinance();
        finance.Accounts.AddRange([CardAccount("Visa Oro"), CardAccount("Visa Plata", AccountId.New())]);
        var tools = () => Tools(finance, Build().Store);

        Assert.Contains("demasiadas líneas", await Call(tools(), "conciliar_estado", $$"""{"cuenta":"Visa Oro",{{Lines(201)[1..]}}"""));
        Assert.Contains("debe ser una lista", await Call(tools(), "conciliar_estado", """{"cuenta":"Visa Oro","movimientos":"esto no es json"}"""));
        Assert.Contains("coincide con varias", await Call(tools(), "conciliar_estado", $$"""{"cuenta":"visa",{{Lines(1)[1..]}}"""));
        Assert.DoesNotContain("Error", await Call(tools(), "conciliar_estado", $$"""{"cuenta":"oro",{{Lines(1)[1..]}}"""));   // nombre parcial
    }
}
