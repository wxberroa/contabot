using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contabot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOpeningDateAndAccountNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "account_number",
                table: "accounts",
                type: "character varying(34)",
                maxLength: 34,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "opening_date",
                table: "accounts",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "account_number",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "opening_date",
                table: "accounts");
        }
    }
}
