using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261209005011_AccesosPorTipoDocumental : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "reglas_acceso_tipo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tipo_documental = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                unidad_documento_id = table.Column<Guid>(type: "uuid", nullable: true),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                rol_id = table.Column<Guid>(type: "uuid", nullable: true),
                nivel = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                vence_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                otorgado_por = table.Column<Guid>(type: "uuid", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_reglas_acceso_tipo", x => x.id);
                table.CheckConstraint("ck_reglas_acceso_tipo_sujeto", "(CASE WHEN usuario_id IS NULL THEN 0 ELSE 1 END + CASE WHEN unidad_id IS NULL THEN 0 ELSE 1 END + CASE WHEN rol_id IS NULL THEN 0 ELSE 1 END) = 1");
                table.ForeignKey(
                    name: "fk_reglas_acceso_tipo_roles_rol_id",
                    column: x => x.rol_id,
                    principalTable: "roles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_reglas_acceso_tipo_unidades_unidad_documento_id",
                    column: x => x.unidad_documento_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_reglas_acceso_tipo_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_reglas_acceso_tipo_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_reglas_acceso_tipo_rol_id",
            table: "reglas_acceso_tipo",
            column: "rol_id");

        migrationBuilder.CreateIndex(
            name: "ix_reglas_acceso_tipo_tipo_documental",
            table: "reglas_acceso_tipo",
            column: "tipo_documental");

        migrationBuilder.CreateIndex(
            name: "ix_reglas_acceso_tipo_unidad_documento_id",
            table: "reglas_acceso_tipo",
            column: "unidad_documento_id");

        migrationBuilder.CreateIndex(
            name: "ix_reglas_acceso_tipo_unidad_id",
            table: "reglas_acceso_tipo",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_reglas_acceso_tipo_usuario_id",
            table: "reglas_acceso_tipo",
            column: "usuario_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "reglas_acceso_tipo");
    }
}
