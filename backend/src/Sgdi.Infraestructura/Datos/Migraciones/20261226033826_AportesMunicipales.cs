using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226033826_AportesMunicipales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "habilitada_por_gestor",
            table: "accesos_expediente",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "permite_subir",
            table: "accesos_expediente",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "aportes_municipales",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                acceso_id = table.Column<Guid>(type: "uuid", nullable: false),
                expediente_id = table.Column<Guid>(type: "uuid", nullable: false),
                titulo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                descripcion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                nombre_archivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                tipo_contenido = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                archivo_proveedor = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                archivo_ubicacion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                archivo_dek = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                archivo_kek = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                archivo_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                archivo_tamano = table.Column<long>(type: "bigint", nullable: false),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                revisado_por = table.Column<Guid>(type: "uuid", nullable: true),
                revisado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                observacion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_aportes_municipales", x => x.id);
                table.ForeignKey(
                    name: "fk_aportes_municipales_accesos_expediente_acceso_id",
                    column: x => x.acceso_id,
                    principalTable: "accesos_expediente",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_aportes_municipales_acceso_id",
            table: "aportes_municipales",
            column: "acceso_id");

        migrationBuilder.CreateIndex(
            name: "ix_aportes_municipales_expediente_id_estado",
            table: "aportes_municipales",
            columns: new[] { "expediente_id", "estado" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "aportes_municipales");

        migrationBuilder.DropColumn(
            name: "habilitada_por_gestor",
            table: "accesos_expediente");

        migrationBuilder.DropColumn(
            name: "permite_subir",
            table: "accesos_expediente");
    }
}
