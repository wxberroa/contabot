using Contabot.Application.Queries;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

internal sealed class InstitutionQueries(ContabotDbContext db) : IInstitutionQueries
{
    public async Task<IReadOnlyList<InstitutionDto>> ListAsync(CancellationToken ct = default)
    {
        var institutions = await db.Institutions.AsNoTracking().OrderBy(i => i.Name).ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.InstitutionId != null)
            .OrderBy(a => a.Name)
            .Select(a => new { a.InstitutionId, a.Name })
            .ToListAsync(ct);

        return institutions.Select(i =>
        {
            var names = accounts.Where(a => a.InstitutionId == i.Id).Select(a => a.Name).ToList();
            return new InstitutionDto(i.Id, i.Name, names.Count, names);
        }).ToList();
    }
}
