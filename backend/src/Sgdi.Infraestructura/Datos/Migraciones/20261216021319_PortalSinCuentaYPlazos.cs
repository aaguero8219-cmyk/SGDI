using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261216021319_PortalSinCuentaYPlazos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "clave_consulta_huella",
            table: "solicitudes_informacion",
            type: "character varying(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "presentaciones_portal",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                identificacion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                correo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                telefono = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                asunto = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                detalle = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                medio_notificacion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                codigo_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                intentos = table.Column<int>(type: "integer", nullable: false),
                creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                vence = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                solicitud_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_presentaciones_portal", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_presentaciones_portal_correo_creada_en",
            table: "presentaciones_portal",
            columns: new[] { "correo", "creada_en" });

        // «De:» de los memorandos: el remitente (o remitentes) con su unidad, no quien redactó.
        migrationBuilder.Sql("UPDATE plantillas SET cuerpo = replace(cuerpo, '{{autor}}, {{unidad}}', '{{de}}') WHERE cuerpo LIKE '%{{autor}}, {{unidad}}%';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "presentaciones_portal");

        migrationBuilder.DropColumn(
            name: "clave_consulta_huella",
            table: "solicitudes_informacion");
    }
}
