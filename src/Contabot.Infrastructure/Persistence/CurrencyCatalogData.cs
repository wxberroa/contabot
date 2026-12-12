namespace Contabot.Infrastructure.Persistence;

/// <summary>
/// Catálogo inicial de divisas (códigos ISO 4217 activos de uso general, con nombre en español, símbolo habitual,
/// país o zona principal y decimales de uso corriente). Se omiten las que usan 3 decimales (dinar kuwaití,
/// bahreiní…): el dominio guarda los importes con 2. Cualquiera puede añadirse a mano desde la pantalla Monedas.
/// Los códigos y su definición vienen de la norma ISO 4217 (agencia de mantenimiento: SIX Group).
/// </summary>
internal static class CurrencyCatalogData
{
    public sealed record Entry(string Code, string Name, string Symbol, string Country, int Decimals = 2);

    /// <summary>Activas desde el primer arranque: las habituales en España y Latinoamérica.</summary>
    public static readonly IReadOnlySet<string> EnabledByDefault = new HashSet<string>
    {
        "EUR", "USD", "GBP", "CHF", "MXN", "COP", "ARS", "CLP", "PEN", "UYU", "DOP", "BRL",
    };

    public const string DefaultCode = "EUR";

    public static readonly IReadOnlyList<Entry> All =
    [
        // Europa
        new("EUR", "Euro", "€", "Eurozona"),
        new("GBP", "Libra esterlina", "£", "Reino Unido"),
        new("CHF", "Franco suizo", "CHF", "Suiza"),
        new("SEK", "Corona sueca", "kr", "Suecia"),
        new("NOK", "Corona noruega", "kr", "Noruega"),
        new("DKK", "Corona danesa", "kr", "Dinamarca"),
        new("ISK", "Corona islandesa", "kr", "Islandia", 0),
        new("PLN", "Esloti polaco", "zł", "Polonia"),
        new("CZK", "Corona checa", "Kč", "Chequia"),
        new("HUF", "Forinto húngaro", "Ft", "Hungría"),
        new("RON", "Leu rumano", "lei", "Rumanía"),
        new("BGN", "Lev búlgaro", "лв", "Bulgaria"),
        new("RSD", "Dinar serbio", "din.", "Serbia"),
        new("UAH", "Grivna ucraniana", "₴", "Ucrania"),
        new("RUB", "Rublo ruso", "₽", "Rusia"),
        new("TRY", "Lira turca", "₺", "Turquía"),
        new("BYN", "Rublo bielorruso", "Br", "Bielorrusia"),
        new("MDL", "Leu moldavo", "L", "Moldavia"),
        new("ALL", "Lek albanés", "L", "Albania"),
        new("MKD", "Dinar macedonio", "ден", "Macedonia del Norte"),
        new("BAM", "Marco convertible", "KM", "Bosnia y Herzegovina"),
        new("GEL", "Lari georgiano", "₾", "Georgia"),
        new("AMD", "Dram armenio", "֏", "Armenia"),
        new("AZN", "Manat azerbaiyano", "₼", "Azerbaiyán"),

        // América del Norte, Centroamérica y Caribe
        new("USD", "Dólar estadounidense", "$", "Estados Unidos"),
        new("CAD", "Dólar canadiense", "CA$", "Canadá"),
        new("MXN", "Peso mexicano", "MX$", "México"),
        new("GTQ", "Quetzal", "Q", "Guatemala"),
        new("HNL", "Lempira", "L", "Honduras"),
        new("NIO", "Córdoba", "C$", "Nicaragua"),
        new("CRC", "Colón costarricense", "₡", "Costa Rica"),
        new("PAB", "Balboa", "B/.", "Panamá"),
        new("CUP", "Peso cubano", "CUP", "Cuba"),
        new("DOP", "Peso dominicano", "RD$", "República Dominicana"),
        new("HTG", "Gourde", "G", "Haití"),
        new("JMD", "Dólar jamaiquino", "J$", "Jamaica"),
        new("TTD", "Dólar de Trinidad y Tobago", "TT$", "Trinidad y Tobago"),
        new("BBD", "Dólar de Barbados", "Bds$", "Barbados"),
        new("BSD", "Dólar bahameño", "B$", "Bahamas"),
        new("BZD", "Dólar beliceño", "BZ$", "Belice"),
        new("XCD", "Dólar del Caribe Oriental", "EC$", "Caribe Oriental"),
        new("ANG", "Florín antillano", "ƒ", "Curazao y San Martín"),
        new("AWG", "Florín arubeño", "ƒ", "Aruba"),

        // América del Sur
        new("COP", "Peso colombiano", "COL$", "Colombia"),
        new("VES", "Bolívar digital", "Bs.S", "Venezuela"),
        new("PEN", "Sol", "S/", "Perú"),
        new("BOB", "Boliviano", "Bs", "Bolivia"),
        new("CLP", "Peso chileno", "CL$", "Chile", 0),
        new("ARS", "Peso argentino", "AR$", "Argentina"),
        new("UYU", "Peso uruguayo", "$U", "Uruguay"),
        new("PYG", "Guaraní", "₲", "Paraguay", 0),
        new("BRL", "Real brasileño", "R$", "Brasil"),
        new("GYD", "Dólar guyanés", "G$", "Guyana", 0),
        new("SRD", "Dólar surinamés", "Sr$", "Surinam"),

        // Asia
        new("JPY", "Yen japonés", "¥", "Japón", 0),
        new("CNY", "Yuan renminbi", "CN¥", "China"),
        new("HKD", "Dólar de Hong Kong", "HK$", "Hong Kong"),
        new("TWD", "Nuevo dólar taiwanés", "NT$", "Taiwán"),
        new("KRW", "Won surcoreano", "₩", "Corea del Sur", 0),
        new("SGD", "Dólar singapurense", "S$", "Singapur"),
        new("INR", "Rupia india", "₹", "India"),
        new("PKR", "Rupia pakistaní", "₨", "Pakistán"),
        new("BDT", "Taka", "৳", "Bangladés"),
        new("LKR", "Rupia de Sri Lanka", "Rs", "Sri Lanka"),
        new("NPR", "Rupia nepalí", "रू", "Nepal"),
        new("AFN", "Afgani", "؋", "Afganistán"),
        new("THB", "Baht", "฿", "Tailandia"),
        new("VND", "Dong", "₫", "Vietnam", 0),
        new("IDR", "Rupia indonesia", "Rp", "Indonesia"),
        new("MYR", "Ringgit", "RM", "Malasia"),
        new("PHP", "Peso filipino", "₱", "Filipinas"),
        new("KHR", "Riel", "៛", "Camboya"),
        new("LAK", "Kip", "₭", "Laos"),
        new("MMK", "Kyat", "K", "Myanmar"),
        new("BND", "Dólar de Brunéi", "BN$", "Brunéi"),
        new("MOP", "Pataca", "MOP$", "Macao"),
        new("MNT", "Tugrik", "₮", "Mongolia"),
        new("KZT", "Tenge", "₸", "Kazajistán"),
        new("UZS", "Som uzbeko", "soʻm", "Uzbekistán"),
        new("KGS", "Som kirguís", "с", "Kirguistán"),
        new("TJS", "Somoni", "SM", "Tayikistán"),

        // Oriente Medio y norte de África
        new("ILS", "Nuevo séquel", "₪", "Israel"),
        new("SAR", "Riyal saudí", "SR", "Arabia Saudí"),
        new("AED", "Dírham de los Emiratos", "AED", "Emiratos Árabes Unidos"),
        new("QAR", "Riyal catarí", "QR", "Catar"),
        new("IRR", "Rial iraní", "IRR", "Irán"),
        new("YER", "Rial yemení", "YER", "Yemen"),
        new("LBP", "Libra libanesa", "L£", "Líbano"),
        new("SYP", "Libra siria", "SYP", "Siria"),
        new("EGP", "Libra egipcia", "E£", "Egipto"),
        new("MAD", "Dírham marroquí", "DH", "Marruecos"),
        new("DZD", "Dinar argelino", "DA", "Argelia"),

        // África subsahariana
        new("ZAR", "Rand", "R", "Sudáfrica"),
        new("NGN", "Naira", "₦", "Nigeria"),
        new("GHS", "Cedi", "GH₵", "Ghana"),
        new("KES", "Chelín keniano", "KSh", "Kenia"),
        new("TZS", "Chelín tanzano", "TSh", "Tanzania"),
        new("UGX", "Chelín ugandés", "USh", "Uganda", 0),
        new("ETB", "Birr", "Br", "Etiopía"),
        new("XOF", "Franco CFA de África Occidental", "CFA", "África Occidental (UEMOA)", 0),
        new("XAF", "Franco CFA de África Central", "FCFA", "África Central (CEMAC)", 0),
        new("MZN", "Metical", "MT", "Mozambique"),
        new("AOA", "Kwanza", "Kz", "Angola"),
        new("ZMW", "Kwacha zambiano", "ZK", "Zambia"),
        new("BWP", "Pula", "P", "Botsuana"),
        new("NAD", "Dólar namibio", "N$", "Namibia"),
        new("MUR", "Rupia mauriciana", "₨", "Mauricio"),
        new("SCR", "Rupia seychellense", "SR", "Seychelles"),
        new("RWF", "Franco ruandés", "FRw", "Ruanda", 0),
        new("SDG", "Libra sudanesa", "SDG", "Sudán"),

        // Oceanía
        new("AUD", "Dólar australiano", "A$", "Australia"),
        new("NZD", "Dólar neozelandés", "NZ$", "Nueva Zelanda"),
        new("FJD", "Dólar fiyiano", "FJ$", "Fiyi"),
        new("PGK", "Kina", "K", "Papúa Nueva Guinea"),
        new("XPF", "Franco CFP", "CFP", "Polinesia Francesa y Nueva Caledonia", 0),
    ];
}
