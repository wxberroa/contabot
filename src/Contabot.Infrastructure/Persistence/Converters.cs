using Contabot.Domain.Accounts;
using Contabot.Domain.Budgets;
using Contabot.Domain.Goals;
using Contabot.Domain.Categories;
using Contabot.Domain.Recurring;
using Contabot.Domain.Institutions;
using Contabot.Domain.Receipts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Contabot.Infrastructure.Persistence;

internal sealed class AccountIdConverter() : ValueConverter<AccountId, Guid>(id => id.Value, v => new AccountId(v));
internal sealed class CategoryIdConverter() : ValueConverter<CategoryId, Guid>(id => id.Value, v => new CategoryId(v));
internal sealed class TransactionIdConverter() : ValueConverter<TransactionId, Guid>(id => id.Value, v => new TransactionId(v));
internal sealed class CurrencyConverter() : ValueConverter<Currency, string>(c => c.Code, v => Currency.Of(v));
internal sealed class ReceiptIdConverter() : ValueConverter<ReceiptId, Guid>(id => id.Value, v => new ReceiptId(v));
internal sealed class FinancialInstitutionIdConverter() : ValueConverter<FinancialInstitutionId, Guid>(id => id.Value, v => new FinancialInstitutionId(v));
internal sealed class RecurringTransactionIdConverter() : ValueConverter<RecurringTransactionId, Guid>(id => id.Value, v => new RecurringTransactionId(v));
internal sealed class GoalIdConverter() : ValueConverter<GoalId, Guid>(id => id.Value, v => new GoalId(v));
internal sealed class BudgetIdConverter() : ValueConverter<BudgetId, Guid>(id => id.Value, v => new BudgetId(v));
internal sealed class CategoryRuleIdConverter() : ValueConverter<CategoryRuleId, Guid>(id => id.Value, v => new CategoryRuleId(v));
