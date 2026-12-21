using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contabot.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class BudgetRolloverAndMonthLimits : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "rollover",
            table: "budgets",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateOnly>(
            name: "start_month",
            table: "budgets",
            type: "date",
            nullable: false,
            defaultValueSql: "date_trunc('month', now())::date"); // los presupuestos que ya existían empiezan a contar este mes

        migrationBuilder.CreateTable(
            name: "budget_month_limits",
            columns: table => new
            {
                month = table.Column<DateOnly>(type: "date", nullable: false),
                budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_budget_month_limits", x => new { x.budget_id, x.month });
                table.ForeignKey(
                    name: "FK_budget_month_limits_budgets_budget_id",
                    column: x => x.budget_id,
                    principalTable: "budgets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "budget_month_limits");

        migrationBuilder.DropColumn(
            name: "rollover",
            table: "budgets");

        migrationBuilder.DropColumn(
            name: "start_month",
            table: "budgets");
    }
}
