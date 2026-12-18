using System.Collections.Concurrent;
using Contabot.Application.Notifications;
using Contabot.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Contabot.Web.Api;

/// <summary>Un aviso tal como lo recibe la app. <c>Id</c> son milisegundos Unix: crece con el tiempo y sirve para pedir «lo que me perdí».</summary>
public sealed record LiveNotice(long Id, string Title, string Body, string? Route);

/// <summary>
/// Conexión en tiempo real con la app de Android (SignalR sobre WebSockets). Se autentica con el mismo token Bearer
/// que la API y exige el permiso de lectura del resumen. Solo el servidor envía; la app solo escucha.
/// </summary>
[Authorize(Policy = "api:summary:read")]
public sealed class LiveHub(AppPush push) : Hub
{
    /// <summary>Avisos publicados después de <paramref name="afterId"/> (los guarda 24 horas), para quien estuvo desconectado.</summary>
    public IReadOnlyList<LiveNotice> Since(long afterId) => push.Since(afterId);
}

/// <summary>Reparte los avisos a los móviles conectados y guarda los últimos para quien se conecte más tarde.</summary>
public sealed class AppPush(IHubContext<LiveHub> hub, TimeProvider clock) : IAppPush
{
    private const int MaxKept = 50;
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private readonly object _gate = new();
    private readonly List<LiveNotice> _recent = [];
    private long _last;

    public async Task<SendOutcome> PublishAsync(NotificationMessage message, CancellationToken ct = default)
    {
        var notice = Add(message);
        await hub.Clients.All.SendAsync("notify", notice, ct);
        return SendOutcome.Ok;
    }

    internal LiveNotice Add(NotificationMessage message)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
            _last = Math.Max(now, _last + 1); // estrictamente creciente aunque dos avisos caigan en el mismo milisegundo
            var notice = new LiveNotice(_last, message.Title, message.Body, message.Route);
            _recent.Add(notice);
            var oldest = now - (long)MaxAge.TotalMilliseconds;
            _recent.RemoveAll(n => n.Id < oldest);
            if (_recent.Count > MaxKept) _recent.RemoveRange(0, _recent.Count - MaxKept);
            return notice;
        }
    }

    public IReadOnlyList<LiveNotice> Since(long afterId)
    {
        lock (_gate) return _recent.Where(n => n.Id > afterId).ToList();
    }
}
