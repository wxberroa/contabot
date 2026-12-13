using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Contabot.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CreditCardGraceDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "card_payment_day",
                table: "accounts",
                newName: "card_grace_days");

            // Antes se guardaba el «día de pago» del mes; ahora los días que da el banco desde el corte.
            // Para lo ya guardado: días entre el corte y ese día de pago (mes de 30 días).
            migrationBuilder.Sql(
                """
                UPDATE accounts
                SET card_grace_days = CASE
                        WHEN card_grace_days > card_statement_day THEN card_grace_days - card_statement_day
                        ELSE card_grace_days + 30 - card_statement_day
                    END
                WHERE card_grace_days IS NOT NULL AND card_statement_day IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE accounts
                SET card_grace_days = ((card_statement_day + card_grace_days - 1) % 31) + 1
                WHERE card_grace_days IS NOT NULL AND card_statement_day IS NOT NULL;
                """);

            migrationBuilder.RenameColumn(
                name: "card_grace_days",
                table: "accounts",
                newName: "card_payment_day");
        }
    }
}
