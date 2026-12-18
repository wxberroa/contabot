using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contabot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TransferDestinationAmount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "destination_amount",
                table: "transactions",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "destination_amount",
                table: "transactions");
        }
    }
}
