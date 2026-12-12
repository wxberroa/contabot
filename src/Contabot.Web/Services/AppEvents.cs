namespace Contabot.Web.Services;

/// <summary>Aviso entre componentes del circuito: "los datos cambiaron, vuelve a cargar".</summary>
public sealed class AppEvents
{
    public event Action? DataChanged;
    public void NotifyDataChanged() => DataChanged?.Invoke();
}
