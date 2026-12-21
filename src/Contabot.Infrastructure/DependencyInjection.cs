using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Application.Users;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Budgets;
using Contabot.Domain.Goals;
using Contabot.Domain.Categories;
using Contabot.Domain.Currencies;
using Contabot.Domain.Institutions;
using Contabot.Domain.Receipts;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;
using Contabot.Domain.Security;
using Contabot.Domain.Notifications;
using Contabot.Application.Notifications;
using Contabot.Infrastructure.Events;
using Contabot.Infrastructure.Notifications;
using Contabot.Infrastructure.Idempotency;
using Contabot.Infrastructure.Security;
using Contabot.Infrastructure.Identity;
using Contabot.Infrastructure.Persistence;
using Contabot.Infrastructure.Queries;
using Contabot.Infrastructure.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Contabot.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<ContabotDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<ContabotDbContext>());
        services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();

        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<ICurrencyRepository, CurrencyRepository>();
        services.AddScoped<IReceiptRepository, ReceiptRepository>();
        services.AddScoped<IFinancialInstitutionRepository, FinancialInstitutionRepository>();
        services.AddScoped<IRecurringTransactionRepository, RecurringTransactionRepository>();
        services.AddScoped<IBudgetRepository, BudgetRepository>();
        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<ICategoryRuleRepository, CategoryRuleRepository>();
        services.AddScoped<ICategoryRuleQueries, CategoryRuleQueries>();
        services.AddScoped<ICategoryQueries, CategoryQueries>();
        services.AddScoped<IRecurringQueries, RecurringQueries>();
        services.AddScoped<IBudgetQueries, BudgetQueries>();
        services.AddScoped<IYearPlanQueries, YearPlanQueries>();
        services.AddScoped<IGoalQueries, GoalQueries>();
        services.AddScoped<IStatsQueries, StatsQueries>();
        services.AddScoped<IInstitutionQueries, InstitutionQueries>();
        services.AddScoped<IFinanceQueries, FinanceQueries>();
        services.AddScoped<IReceiptQueries, ReceiptQueries>();
        services.AddScoped<ICurrencyQueries, CurrencyQueries>();
        services.AddScoped<INotificationChannelRepository, NotificationChannelRepository>();
        services.AddScoped<INotificationQueries, NotificationQueries>();
        services.AddScoped<INotificationPreferences, NotificationPreferences>();
        services.AddSingleton<Contabot.Application.Statements.IPdfTextReader, Statements.PdfTextReader>();
        services.AddScoped<Ai.AiSettingsStore>();
        services.AddScoped<Contabot.Application.Planning.IHomeLayouts, Queries.HomeLayouts>();
        services.AddScoped<Contabot.Application.Ai.IAiSettingsStore>(sp => sp.GetRequiredService<Ai.AiSettingsStore>());
        services.AddScoped<Contabot.Application.Ai.IAiQueries>(sp => sp.GetRequiredService<Ai.AiSettingsStore>());
        services.AddScoped<Contabot.Application.Ai.IAiClient, Ai.AiClient>();
        services.AddScoped<IReminderLog, ReminderLog>();
        services.AddSingleton<INotificationSender, NotificationSender>();
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<IOnboarding, OnboardingService>();
        services.AddScoped<Contabot.Application.Respaldo.IBackupStore, BackupStore>();
        return services;
    }

    /// <summary>
    /// Almacén de usuarios (Identity sobre EF Core). Devuelve el builder para que la capa web
    /// añada lo que depende de ASP.NET Core (SignInManager, cookies).
    /// </summary>
    public static IdentityBuilder AddInfrastructureIdentity(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<AppIdentityDbContext>(o => o.UseNpgsql(connectionString,
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations", AppIdentityDbContext.Schema)));
        services.AddScoped<IUserSetup, UserSetupService>();
        services.AddScoped<IUserDirectory, UserDirectory>();
        services.AddScoped<ISecurityUnitOfWork>(sp => sp.GetRequiredService<AppIdentityDbContext>());
        services.AddScoped<IApiTokenRepository, ApiTokenRepository>();
        services.AddScoped<IApiTokenQueries, ApiTokenQueries>();

        return services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                // Longitud antes que complejidad: una frase larga vale más que "P@ssw0rd1".
                options.Password.RequiredLength = 10;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<IdentityRole>()
            .AddClaimsPrincipalFactory<DisplayNameClaimsFactory>()
            .AddEntityFrameworkStores<AppIdentityDbContext>();
    }
}
