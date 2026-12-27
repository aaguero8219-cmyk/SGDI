using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261227160714_TramitesPortal : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "datos_tramite",
            table: "solicitudes_informacion",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "tramite_id",
            table: "solicitudes_informacion",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "tramites_portal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                descripcion = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                requisitos = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                campos = table.Column<string>(type: "text", nullable: false),
                documentos_obligatorios = table.Column<List<string>>(type: "text[]", nullable: false),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                plazo_dias = table.Column<int>(type: "integer", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_tramites_portal", x => x.id);
                table.ForeignKey(
                    name: "fk_tramites_portal_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "ix_solicitudes_informacion_tramite_id",
            table: "solicitudes_informacion",
            column: "tramite_id");

        migrationBuilder.CreateIndex(
            name: "ix_tramites_portal_codigo",
            table: "tramites_portal",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_tramites_portal_unidad_id",
            table: "tramites_portal",
            column: "unidad_id");

        migrationBuilder.AddForeignKey(
            name: "fk_solicitudes_informacion_tramites_portal_tramite_id",
            table: "solicitudes_informacion",
            column: "tramite_id",
            principalTable: "tramites_portal",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_solicitudes_informacion_tramites_portal_tramite_id",
            table: "solicitudes_informacion");

        migrationBuilder.DropTable(
            name: "tramites_portal");

        migrationBuilder.DropIndex(
            name: "ix_solicitudes_informacion_tramite_id",
            table: "solicitudes_informacion");

        migrationBuilder.DropColumn(
            name: "datos_tramite",
            table: "solicitudes_informacion");

        migrationBuilder.DropColumn(
            name: "tramite_id",
            table: "solicitudes_informacion");
    }
}
