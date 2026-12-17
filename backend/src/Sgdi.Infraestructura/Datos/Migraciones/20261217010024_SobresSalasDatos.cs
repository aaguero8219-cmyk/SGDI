using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261217010024_SobresSalasDatos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "enviada",
            table: "invitaciones_firma",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "enviada_en",
            table: "invitaciones_firma",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "orden",
            table: "invitaciones_firma",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "recordatorios",
            table: "invitaciones_firma",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "sobre_id",
            table: "invitaciones_firma",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ultimo_recordatorio",
            table: "invitaciones_firma",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "usuario_id",
            table: "invitaciones_firma",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "salas_datos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                entidad_tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                entidad_id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                correo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                organizacion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                token_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                codigo_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                codigo_vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                codigos_enviados = table.Column<int>(type: "integer", nullable: false),
                intentos = table.Column<int>(type: "integer", nullable: false),
                sesion_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                sesion_vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                revocada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                revocada_por_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_salas_datos", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "sobres_firma",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: false),
                version_numero = table.Column<int>(type: "integer", nullable: false),
                titulo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                mensaje = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                en_orden = table.Column<bool>(type: "boolean", nullable: false),
                recordatorio_dias = table.Column<int>(type: "integer", nullable: false),
                estado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                huella_documento = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                creado_por_id = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                resuelto_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sobres_firma", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "accesos_sala_datos",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                sala_id = table.Column<Guid>(type: "uuid", nullable: false),
                accion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                agente = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_accesos_sala_datos", x => x.id);
                table.ForeignKey(
                    name: "fk_accesos_sala_datos_salas_datos_sala_id",
                    column: x => x.sala_id,
                    principalTable: "salas_datos",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_invitaciones_firma_sobre_id",
            table: "invitaciones_firma",
            column: "sobre_id");

        migrationBuilder.CreateIndex(
            name: "ix_accesos_sala_datos_sala_id",
            table: "accesos_sala_datos",
            column: "sala_id");

        migrationBuilder.CreateIndex(
            name: "ix_salas_datos_entidad_tipo_entidad_id",
            table: "salas_datos",
            columns: new[] { "entidad_tipo", "entidad_id" });

        migrationBuilder.CreateIndex(
            name: "ix_salas_datos_token_huella",
            table: "salas_datos",
            column: "token_huella",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_sobres_firma_documento_id",
            table: "sobres_firma",
            column: "documento_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "accesos_sala_datos");

        migrationBuilder.DropTable(
            name: "sobres_firma");

        migrationBuilder.DropTable(
            name: "salas_datos");

        migrationBuilder.DropIndex(
            name: "ix_invitaciones_firma_sobre_id",
            table: "invitaciones_firma");

        migrationBuilder.DropColumn(
            name: "enviada",
            table: "invitaciones_firma");

        migrationBuilder.DropColumn(
            name: "enviada_en",
            table: "invitaciones_firma");

        migrationBuilder.DropColumn(
            name: "orden",
            table: "invitaciones_firma");

        migrationBuilder.DropColumn(
            name: "recordatorios",
            table: "invitaciones_firma");

        migrationBuilder.DropColumn(
            name: "sobre_id",
            table: "invitaciones_firma");

        migrationBuilder.DropColumn(
            name: "ultimo_recordatorio",
            table: "invitaciones_firma");

        migrationBuilder.DropColumn(
            name: "usuario_id",
            table: "invitaciones_firma");
    }
}
