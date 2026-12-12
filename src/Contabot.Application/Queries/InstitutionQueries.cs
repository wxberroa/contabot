using Contabot.Domain.Institutions;

namespace Contabot.Application.Queries;

public sealed record InstitutionDto(FinancialInstitutionId Id, string Name, int AccountCount, IReadOnlyList<string> AccountNames);

public interface IInstitutionQueries
{
    Task<IReadOnlyList<InstitutionDto>> ListAsync(CancellationToken ct = default);
}
