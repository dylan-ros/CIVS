using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CIVS.Migrations
{
    /// <inheritdoc />
    public partial class AgregarCorrelativoFacturas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Correlativos",
                columns: table => new
                {
                    CorrelativoId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CorrelativoSerie = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    CorrelativoAnio = table.Column<int>(type: "int", nullable: false),
                    CorrelativoUltimoNumero = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Correlativos", x => x.CorrelativoId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Facturas_FacturaNumero",
                table: "Facturas",
                column: "FacturaNumero",
                unique: true,
                filter: "[FacturaNumero] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Correlativos_CorrelativoSerie_CorrelativoAnio",
                table: "Correlativos",
                columns: new[] { "CorrelativoSerie", "CorrelativoAnio" },
                unique: true);

            // Arranca el contador despues de las facturas que ya existen, para que
            // el primer numero nuevo no choque con ninguno emitido. Se toma el
            // sufijo numerico del numero de factura, sirva el formato viejo
            // (FAC-000018) o el nuevo (F-2026-00016).
            migrationBuilder.Sql(@"
                INSERT INTO Correlativos (CorrelativoSerie, CorrelativoAnio, CorrelativoUltimoNumero)
                SELECT 'F', t.Anio, MAX(t.Numero)
                FROM (
                    SELECT
                        YEAR(f.FacturaFecha) AS Anio,
                        TRY_CONVERT(int, RIGHT(
                            f.FacturaNumero,
                            CHARINDEX('-', REVERSE(f.FacturaNumero)) - 1)) AS Numero
                    FROM Facturas f
                    WHERE f.FacturaNumero IS NOT NULL
                      AND CHARINDEX('-', f.FacturaNumero) > 0
                ) t
                WHERE t.Numero IS NOT NULL
                GROUP BY t.Anio;");

            // Si la tabla de facturas estaba vacia, deja igual el contador del anio en curso.
            migrationBuilder.Sql(@"
                IF NOT EXISTS (
                    SELECT 1 FROM Correlativos
                    WHERE CorrelativoSerie = 'F' AND CorrelativoAnio = YEAR(GETDATE()))
                BEGIN
                    INSERT INTO Correlativos (CorrelativoSerie, CorrelativoAnio, CorrelativoUltimoNumero)
                    VALUES ('F', YEAR(GETDATE()), 0);
                END");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Correlativos");

            migrationBuilder.DropIndex(
                name: "IX_Facturas_FacturaNumero",
                table: "Facturas");
        }
    }
}
