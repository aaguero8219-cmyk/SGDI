using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261216145417_LlavesPapeleraCitasYModelos : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "canal_aviso_movil",
            table: "solicitudes_informacion",
            type: "character varying(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "canal_aviso_movil",
            table: "presentaciones_portal",
            type: "character varying(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "modelo_id",
            table: "expedientes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "anulado_en",
            table: "documentos",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "anulado_por_id",
            table: "documentos",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "canal_aviso_movil",
            table: "cuentas_ciudadanas",
            type: "character varying(10)",
            maxLength: 10,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "descartado_en",
            table: "borradores",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "firma_en_orden",
            table: "borradores",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "chequeos_servicio",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                servicio = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                ok = table.Column<bool>(type: "boolean", nullable: false),
                detalle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                revisado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ultimo_ok = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_chequeos_servicio", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "citas_ventanilla",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                fecha = table.Column<DateOnly>(type: "date", nullable: false),
                hora = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                motivo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                detalle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                correo = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                telefono = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                canal_aviso_movil = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                clave_huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                recordatorio_enviado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                atendida_por_id = table.Column<Guid>(type: "uuid", nullable: true),
                cambio_estado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_citas_ventanilla", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "llaves_acceso",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                credencial_id = table.Column<byte[]>(type: "bytea", maxLength: 1024, nullable: false),
                clave_publica = table.Column<byte[]>(type: "bytea", nullable: false),
                contador = table.Column<long>(type: "bigint", nullable: false),
                nombre = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                aaguid = table.Column<Guid>(type: "uuid", nullable: false),
                transportes = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ultimo_uso = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_llaves_acceso", x => x.id);
                table.ForeignKey(
                    name: "fk_llaves_acceso_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "modelos_expediente",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                serie = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                nivel_acceso = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                requisitos = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_modelos_expediente", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "ix_chequeos_servicio_servicio",
            table: "chequeos_servicio",
            column: "servicio",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_citas_ventanilla_codigo",
            table: "citas_ventanilla",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_citas_ventanilla_fecha_hora",
            table: "citas_ventanilla",
            columns: new[] { "fecha", "hora" });

        migrationBuilder.CreateIndex(
            name: "ix_llaves_acceso_credencial_id",
            table: "llaves_acceso",
            column: "credencial_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_llaves_acceso_usuario_id",
            table: "llaves_acceso",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "chequeos_servicio");

        migrationBuilder.DropTable(
            name: "citas_ventanilla");

        migrationBuilder.DropTable(
            name: "llaves_acceso");

        migrationBuilder.DropTable(
            name: "modelos_expediente");

        migrationBuilder.DropColumn(
            name: "canal_aviso_movil",
            table: "solicitudes_informacion");

        migrationBuilder.DropColumn(
            name: "canal_aviso_movil",
            table: "presentaciones_portal");

        migrationBuilder.DropColumn(
            name: "modelo_id",
            table: "expedientes");

        migrationBuilder.DropColumn(
            name: "anulado_en",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "anulado_por_id",
            table: "documentos");

        migrationBuilder.DropColumn(
            name: "canal_aviso_movil",
            table: "cuentas_ciudadanas");

        migrationBuilder.DropColumn(
            name: "descartado_en",
            table: "borradores");

        migrationBuilder.DropColumn(
            name: "firma_en_orden",
            table: "borradores");
    }
}
