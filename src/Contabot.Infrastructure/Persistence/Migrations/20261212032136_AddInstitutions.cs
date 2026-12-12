using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contabot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInstitutions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "InstitutionId",
                table: "accounts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "institutions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_institutions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_accounts_InstitutionId",
                table: "accounts",
                column: "InstitutionId");

            migrationBuilder.CreateIndex(
                name: "IX_institutions_Name",
                table: "institutions",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_accounts_institutions_InstitutionId",
                table: "accounts",
                column: "InstitutionId",
                principalTable: "institutions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_accounts_institutions_InstitutionId",
                table: "accounts");

            migrationBuilder.DropTable(
                name: "institutions");

            migrationBuilder.DropIndex(
                name: "IX_accounts_InstitutionId",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "InstitutionId",
                table: "accounts");
        }
    }
}
