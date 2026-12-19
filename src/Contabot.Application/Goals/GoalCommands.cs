using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Currencies;
using Contabot.Domain.Goals;
using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Goals;

/// <param name="AccountId">Cuenta cuyo saldo mide el avance; sin ella, el avance se anota a mano.</param>
/// <param name="InitialSaved">Lo que ya llevas ahorrado (solo para metas manuales).</param>
public sealed record CreateGoalCommand(
    string Name, decimal Target, string Currency, DateOnly? TargetDate = null, AccountId? AccountId = null, decimal InitialSaved = 0m);

public sealed record EditGoalCommand(GoalId Id, string Name, decimal Target, DateOnly? TargetDate = null, AccountId? AccountId = null);

/// <summary>Anota un aporte (positivo) o una retirada (negativo) en una meta manual.</summary>
public sealed record ContributeGoalCommand(GoalId Id, decimal Amount);

public sealed record DeleteGoalCommand(GoalId Id);

internal static class GoalRules
{
    /// <summary>La cuenta que mide una meta: propia, activa, de lo que tienes y en la moneda de la meta.</summary>
    public static async Task<Error?> CheckAccountAsync(IAccountRepository accounts, AccountId? id, Currency currency, CancellationToken ct)
    {
        if (id is not { } accountId) return null;
        if (await accounts.GetAsync(accountId, ct) is not { } account) return Error.NotFound("La cuenta de la meta no existe.");
        if (account.Group != AccountGroup.Asset) return Error.Validation("Una meta se mide con una cuenta de lo que tienes (ahorro, corriente, efectivo o inversión).");
        if (account.Currency != currency) return Error.Validation("La cuenta está en {0} y la meta en {1}.", account.Currency, currency);
        return null;
    }
}

internal sealed class CreateGoalHandler(IGoalRepository goals, IAccountRepository accounts, ICurrencyRepository currencies, IUnitOfWork uow)
    : ICommandHandler<CreateGoalCommand, GoalId>
{
    public Task<Result<GoalId>> HandleAsync(CreateGoalCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<GoalId>(async () =>
        {
            if (await goals.FindByNameAsync(c.Name, ct) is not null) return Error.Conflict("Ya existe una meta «{0}».", c.Name.Trim());

            var currency = Currency.Of(c.Currency);
            if (await currencies.GetAsync(currency, ct) is not { IsEnabled: true })
                return Error.Validation("La moneda {0} no está activa. Actívala en Monedas.", currency);
            if (await GoalRules.CheckAccountAsync(accounts, c.AccountId, currency, ct) is { } problem) return problem;

            var goal = Goal.Create(c.Name, Money.Of(c.Target, currency), c.TargetDate, c.AccountId);
            if (c.AccountId is null && c.InitialSaved > 0) goal.Contribute(Money.Of(c.InitialSaved, currency));

            goals.Add(goal);
            await uow.SaveChangesAsync(ct);
            return goal.Id;
        });
}

internal sealed class EditGoalHandler(IGoalRepository goals, IAccountRepository accounts, IUnitOfWork uow)
    : ICommandHandler<EditGoalCommand, GoalId>
{
    public Task<Result<GoalId>> HandleAsync(EditGoalCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<GoalId>(async () =>
        {
            if (await goals.GetAsync(c.Id, ct) is not { } goal) return Error.NotFound("La meta no existe.");
            if (await goals.FindByNameAsync(c.Name, ct) is { } other && other.Id != c.Id)
                return Error.Conflict("Ya existe una meta «{0}».", c.Name.Trim());
            if (await GoalRules.CheckAccountAsync(accounts, c.AccountId, goal.Target.Currency, ct) is { } problem) return problem;

            goal.Rename(c.Name);
            goal.ChangeTarget(Money.Of(c.Target, goal.Target.Currency), c.TargetDate);
            goal.LinkAccount(c.AccountId);
            await uow.SaveChangesAsync(ct);
            return goal.Id;
        });
}

internal sealed class ContributeGoalHandler(IGoalRepository goals, IUnitOfWork uow) : ICommandHandler<ContributeGoalCommand, GoalId>
{
    public Task<Result<GoalId>> HandleAsync(ContributeGoalCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<GoalId>(async () =>
        {
            if (await goals.GetAsync(c.Id, ct) is not { } goal) return Error.NotFound("La meta no existe.");
            goal.Contribute(Money.Of(c.Amount, goal.Target.Currency));
            await uow.SaveChangesAsync(ct);
            return goal.Id;
        });
}

internal sealed class DeleteGoalHandler(IGoalRepository goals, IUnitOfWork uow) : ICommandHandler<DeleteGoalCommand, GoalId>
{
    public async Task<Result<GoalId>> HandleAsync(DeleteGoalCommand c, CancellationToken ct = default)
    {
        if (await goals.GetAsync(c.Id, ct) is not { } goal) return Error.NotFound("La meta no existe.");
        goals.Remove(goal);
        await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}
