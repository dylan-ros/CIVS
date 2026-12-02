using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CIVS.Migrations
{
    /// <inheritdoc />
    public partial class AgregarFacturacionElectronicaFel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PacienteNIT",
                table: "Pacientes",
                type: "nvarchar(13)",
                maxLength: 13,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FacturaDtes",
                columns: table => new
                {
                    FacturaDteId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FacturaId = table.Column<int>(type: "int", nullable: false),
                    DteTipo = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    DteEstado = table.Column<int>(type: "int", nullable: false),
                    DteUuid = table.Column<string>(type: "nvarchar(36)", maxLength: 36, nullable: true),
                    DteSerie = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DteNumero = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    DteFechaCertificacion = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DteNitCertificador = table.Column<string>(type: "nvarchar(13)", maxLength: 13, nullable: true),
                    DteNombreCertificador = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    DteXmlEnviado = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DteXmlCertificado = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DteError = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    DteIntentos = table.Column<int>(type: "int", nullable: false),
                    DteFechaAnulacion = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DteMotivoAnulacion = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    DteUuidAnulacion = table.Column<string>(type: "nvarchar(36)", maxLength: 36, nullable: true),
                    DteEsSimulado = table.Column<bool>(type: "bit", nullable: false),
                    DteFechaRegistro = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FacturaDtes", x => x.FacturaDteId);
                    table.ForeignKey(
                        name: "FK_FacturaDtes_Facturas_FacturaId",
                        column: x => x.FacturaId,
                        principalTable: "Facturas",
                        principalColumn: "FacturaId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FacturaDtes_DteUuid",
                table: "FacturaDtes",
                column: "DteUuid",
                unique: true,
                filter: "[DteUuid] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FacturaDtes_FacturaId",
                table: "FacturaDtes",
                column: "FacturaId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FacturaDtes");

            migrationBuilder.DropColumn(
                name: "PacienteNIT",
                table: "Pacientes");
        }
    }
}
