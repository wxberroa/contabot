using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contabot.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class TransactionRecurringLink : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "recurring_id",
            table: "transactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_transactions_recurring_id",
            table: "transactions",
            column: "recurring_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_transactions_recurring_id",
            table: "transactions");

        migrationBuilder.DropColumn(
            name: "recurring_id",
            table: "transactions");
    }
}
