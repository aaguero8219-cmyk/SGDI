using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261226154933_DatosPersonales : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "avisos_privacidad",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                version = table.Column<int>(type: "integer", nullable: false),
                texto = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                publicado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                publicado_por = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_avisos_privacidad", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "consentimientos_datos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                cuenta_ciudadana_id = table.Column<Guid>(type: "uuid", nullable: true),
                correo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                finalidad = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                version_aviso = table.Column<int>(type: "integer", nullable: false),
                otorgado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                revocado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_consentimientos_datos", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "incidentes_datos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                detectado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                descripcion = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                datos_afectados = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                personas_afectadas = table.Column<int>(type: "integer", nullable: true),
                medidas = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                avisar_antes = table.Column<DateOnly>(type: "date", nullable: false),
                titulares_avisados_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                titulares_avisados = table.Column<int>(type: "integer", nullable: false),
                agencia_avisada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cerrado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                cierre = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                alertado_el = table.Column<DateOnly>(type: "date", nullable: true),
                creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_incidentes_datos", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_avisos_privacidad_version",
            table: "avisos_privacidad",
            column: "version",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_consentimientos_datos_correo",
            table: "consentimientos_datos",
            column: "correo");

        migrationBuilder.CreateIndex(
            name: "ix_incidentes_datos_codigo",
            table: "incidentes_datos",
            column: "codigo",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "avisos_privacidad");

        migrationBuilder.DropTable(
            name: "consentimientos_datos");

        migrationBuilder.DropTable(
            name: "incidentes_datos");
    }
}
