using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Currencies;
using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Currencies;

[RequiresRole(AppRole.Admin)]
public sealed record SetCurrencyEnabledCommand(string Code, bool Enabled);
[RequiresRole(AppRole.Admin)]
public sealed record SetDefaultCurrencyCommand(string Code);
[RequiresRole(AppRole.Admin)]
public sealed record AddCurrencyCommand(string Code, string Name, string Symbol, string Country, int DecimalPlaces = 2);

/// <summary>Los tres comandos devuelven el código ISO de la moneda afectada.</summary>
internal sealed class SetCurrencyEnabledHandler(ICurrencyRepository currencies, IUnitOfWork uow)
    : ICommandHandler<SetCurrencyEnabledCommand, string>
{
    public Task<Result<string>> HandleAsync(SetCurrencyEnabledCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<string>(async () =>
        {
            var code = Currency.Of(c.Code);
            if (await currencies.GetAsync(code, ct) is not { } currency)
                return Error.NotFound("No existe la moneda {0}.", code);

            if (c.Enabled) currency.Enable();
            else
            {
                if (await currencies.IsInUseAsync(code, ct))
                    return Error.Conflict("Hay cuentas en {0}: no se puede desactivar mientras se usen.", code);
                currency.Disable();
            }

            await uow.SaveChangesAsync(ct);
            return code.Code;
        });
}

internal sealed class SetDefaultCurrencyHandler(ICurrencyRepository currencies, IUnitOfWork uow)
    : ICommandHandler<SetDefaultCurrencyCommand, string>
{
    public Task<Result<string>> HandleAsync(SetDefaultCurrencyCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<string>(async () =>
        {
            var code = Currency.Of(c.Code);
            if (await currencies.GetAsync(code, ct) is not { } currency)
                return Error.NotFound("No existe la moneda {0}.", code);

            // Solo una predeterminada (índice único): primero se retira la anterior y se confirma, después se marca la nueva.
            if (await currencies.GetDefaultAsync(ct) is { } previous && previous.Id != code)
            {
                previous.ClearDefault();
                await uow.SaveChangesAsync(ct);
            }
            currency.MakeDefault();

            await uow.SaveChangesAsync(ct);
            return code.Code;
        });
}

internal sealed class AddCurrencyHandler(ICurrencyRepository currencies, IUnitOfWork uow)
    : ICommandHandler<AddCurrencyCommand, string>
{
    public Task<Result<string>> HandleAsync(AddCurrencyCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<string>(async () =>
        {
            var code = Currency.Of(c.Code);
            if (await currencies.GetAsync(code, ct) is not null)
                return Error.Conflict("La moneda {0} ya existe en el catálogo.", code);

            var currency = CurrencyDefinition.Create(code, c.Name, c.Symbol, c.Country, c.DecimalPlaces);
            currency.Enable();
            currencies.Add(currency);
            await uow.SaveChangesAsync(ct);
            return code.Code;
        });
}
