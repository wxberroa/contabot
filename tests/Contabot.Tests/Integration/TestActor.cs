using Contabot.Application.Abstractions;

namespace Contabot.Tests.Integration;

/// <summary>Ejecuta los casos de uso como proceso interno (sin comprobar roles); los roles tienen sus propias pruebas.</summary>
internal sealed class SystemActor : ICurrentActor
{
    public Task<Actor> GetAsync(CancellationToken ct = default) => Task.FromResult(Actor.System);
}

/// <summary>Actor fijo para probar la autorización por rol.</summary>
internal sealed class FixedActor : ICurrentActor
{
    public Actor Current { get; set; } = Actor.System;
    public Task<Actor> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);
}
