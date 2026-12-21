namespace Contabot.Application.Planning;

/// <summary>
/// Orden y visibilidad de los bloques del Resumen de una persona. Es un valor inmutable: cada cambio devuelve uno nuevo.
/// Se guarda como texto («cards,accounts,-upcoming…», con «-» delante de lo oculto); un id desconocido se ignora y uno
/// nuevo de una versión posterior se añade al final, así guardar el orden nunca rompe una actualización.
/// </summary>
public sealed record HomeLayout
{
    public const string Cards = "cards", Accounts = "accounts", Upcoming = "upcoming", Forecast = "forecast", Recent = "recent";

    public static readonly IReadOnlyList<string> AllBlocks = [Cards, Accounts, Upcoming, Forecast, Recent];

    public static HomeLayout Default { get; } = new(AllBlocks, new HashSet<string>());

    public IReadOnlyList<string> Order { get; }
    private readonly HashSet<string> _hidden;

    private HomeLayout(IEnumerable<string> order, IEnumerable<string> hidden)
    {
        Order = [.. order];
        _hidden = [.. hidden];
    }

    public bool IsHidden(string id) => _hidden.Contains(id);
    public int IndexOf(string id) => Order.ToList().IndexOf(id);

    public static string LabelOf(string id) => id switch
    {
        Cards => "Tarjetas",
        Accounts => "Cuentas y gasto por categoría",
        Upcoming => "Próximos pagos",
        Forecast => "Previsión a 30 días",
        Recent => "Últimos movimientos",
        _ => id,
    };

    public static HomeLayout Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Default;
        var order = new List<string>();
        var hidden = new List<string>();
        foreach (var raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var isHidden = raw.StartsWith('-');
            var id = isHidden ? raw[1..] : raw;
            if (!AllBlocks.Contains(id) || order.Contains(id)) continue;
            order.Add(id);
            if (isHidden) hidden.Add(id);
        }
        order.AddRange(AllBlocks.Where(id => !order.Contains(id)));
        return new HomeLayout(order, hidden);
    }

    public string Serialize() => string.Join(',', Order.Select(id => IsHidden(id) ? "-" + id : id));

    /// <summary>Sube (-1) o baja (+1) un bloque; en los extremos no hace nada.</summary>
    public HomeLayout Move(string id, int delta) => MoveTo(id, IndexOf(id) + delta);

    public HomeLayout MoveTo(string id, int index)
    {
        var from = IndexOf(id);
        if (from < 0) return this;
        var target = Math.Clamp(index, 0, Order.Count - 1);
        if (target == from) return this;
        var order = Order.ToList();
        order.RemoveAt(from);
        order.Insert(target, id);
        return new HomeLayout(order, _hidden);
    }

    public HomeLayout Toggle(string id)
    {
        if (!AllBlocks.Contains(id)) return this;
        var hidden = _hidden.ToList();
        if (!hidden.Remove(id)) hidden.Add(id);
        return new HomeLayout(Order, hidden);
    }
}

public interface IHomeLayouts
{
    Task<HomeLayout> GetAsync(string userId, CancellationToken ct = default);
    Task SaveAsync(string userId, HomeLayout layout, CancellationToken ct = default);
}
