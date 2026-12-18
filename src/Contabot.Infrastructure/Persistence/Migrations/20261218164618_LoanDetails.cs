using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contabot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LoanDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "loan_original_principal",
                table: "accounts",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "loan_payment_day",
                table: "accounts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "loan_start_date",
                table: "accounts",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "loan_original_principal",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "loan_payment_day",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "loan_start_date",
                table: "accounts");
        }
    }
}
