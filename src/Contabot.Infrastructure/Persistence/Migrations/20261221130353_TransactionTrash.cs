using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contabot.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class TransactionTrash : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "deleted_at",
            table: "transactions",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_transactions_deleted_at",
            table: "transactions",
            column: "deleted_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_transactions_deleted_at",
            table: "transactions");

        migrationBuilder.DropColumn(
            name: "deleted_at",
            table: "transactions");
    }
}
