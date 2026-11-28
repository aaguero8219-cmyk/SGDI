using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sgdi.Infraestructura.Datos.Migraciones;

/// <inheritdoc />
public partial class _20261128202433_Inicial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "bitacora",
            columns: table => new
            {
                id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                fecha = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                categoria = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                accion = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                resultado = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                severidad = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: true),
                usuario = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                agente = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                correlacion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                sesion_id = table.Column<Guid>(type: "uuid", nullable: true),
                entidad_tipo = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                entidad_id = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                descripcion = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                antes = table.Column<string>(type: "jsonb", nullable: true),
                despues = table.Column<string>(type: "jsonb", nullable: true),
                detalle = table.Column<string>(type: "jsonb", nullable: true),
                secuencia = table.Column<long>(type: "bigint", nullable: true),
                huella_previa = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                huella = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                sellado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_bitacora", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "catalogos",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                catalogo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                nombre = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                color = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: true),
                orden = table.Column<int>(type: "integer", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_catalogos", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "claves_proteccion",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                friendly_name = table.Column<string>(type: "text", nullable: true),
                xml = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_claves_proteccion", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "menu",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                titulo = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                grupo = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                ruta = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                icono = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                permiso = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                en_construccion = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_menu", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "parametros",
            columns: table => new
            {
                clave = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                grupo = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                nombre = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                descripcion = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                valor = table.Column<string>(type: "text", nullable: true),
                valor_por_defecto = table.Column<string>(type: "text", nullable: true),
                opciones = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                minimo = table.Column<int>(type: "integer", nullable: true),
                maximo = table.Column<int>(type: "integer", nullable: true),
                editable = table.Column<bool>(type: "boolean", nullable: false),
                publico = table.Column<bool>(type: "boolean", nullable: false),
                orden = table.Column<int>(type: "integer", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_parametros", x => x.clave);
            });

        migrationBuilder.CreateTable(
            name: "permisos",
            columns: table => new
            {
                codigo = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                modulo = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                critico = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_permisos", x => x.codigo);
            });

        migrationBuilder.CreateTable(
            name: "roles",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                nombre = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                del_sistema = table.Column<bool>(type: "boolean", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_roles", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "unidades",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                nombre = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                unidad_padre_id = table.Column<Guid>(type: "uuid", nullable: true),
                activa = table.Column<bool>(type: "boolean", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_unidades", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "roles_permisos",
            columns: table => new
            {
                rol_id = table.Column<Guid>(type: "uuid", nullable: false),
                permiso_codigo = table.Column<string>(type: "character varying(80)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_roles_permisos", x => new { x.rol_id, x.permiso_codigo });
                table.ForeignKey(
                    name: "fk_roles_permisos_permisos_permiso_codigo",
                    column: x => x.permiso_codigo,
                    principalTable: "permisos",
                    principalColumn: "codigo",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_roles_permisos_roles_rol_id",
                    column: x => x.rol_id,
                    principalTable: "roles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "usuarios",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                nombre_usuario = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                nombre_completo = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                correo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                cargo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                unidad_id = table.Column<Guid>(type: "uuid", nullable: true),
                hash_contrasena = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                contrasena_cambiada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                debe_cambiar_contrasena = table.Column<bool>(type: "boolean", nullable: false),
                secreto_mfa_cifrado = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                mfa_activo = table.Column<bool>(type: "boolean", nullable: false),
                activo = table.Column<bool>(type: "boolean", nullable: false),
                intentos_fallidos = table.Column<int>(type: "integer", nullable: false),
                bloqueado_hasta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ultimo_ingreso = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                sello_seguridad = table.Column<int>(type: "integer", nullable: false),
                creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                modificado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_usuarios", x => x.id);
                table.ForeignKey(
                    name: "fk_usuarios_unidades_unidad_id",
                    column: x => x.unidad_id,
                    principalTable: "unidades",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "sesiones",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                huella_renovacion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                huella_anterior = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                rotada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ultimo_uso = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                expira_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                revocada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                motivo_revocacion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                agente = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_sesiones", x => x.id);
                table.ForeignKey(
                    name: "fk_sesiones_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "usuarios_roles",
            columns: table => new
            {
                usuario_id = table.Column<Guid>(type: "uuid", nullable: false),
                rol_id = table.Column<Guid>(type: "uuid", nullable: false),
                asignado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                asignado_por = table.Column<Guid>(type: "uuid", nullable: true),
                vigente_hasta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_usuarios_roles", x => new { x.usuario_id, x.rol_id });
                table.ForeignKey(
                    name: "fk_usuarios_roles_roles_rol_id",
                    column: x => x.rol_id,
                    principalTable: "roles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_usuarios_roles_usuarios_usuario_id",
                    column: x => x.usuario_id,
                    principalTable: "usuarios",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_bitacora_categoria_fecha",
            table: "bitacora",
            columns: new[] { "categoria", "fecha" });

        migrationBuilder.CreateIndex(
            name: "ix_bitacora_correlacion",
            table: "bitacora",
            column: "correlacion");

        migrationBuilder.CreateIndex(
            name: "ix_bitacora_entidad_tipo_entidad_id",
            table: "bitacora",
            columns: new[] { "entidad_tipo", "entidad_id" });

        migrationBuilder.CreateIndex(
            name: "ix_bitacora_fecha",
            table: "bitacora",
            column: "fecha",
            descending: new bool[0]);

        migrationBuilder.CreateIndex(
            name: "ix_bitacora_secuencia",
            table: "bitacora",
            column: "secuencia",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_bitacora_sin_sellar",
            table: "bitacora",
            column: "id",
            filter: "huella IS NULL");

        migrationBuilder.CreateIndex(
            name: "ix_bitacora_usuario_id_fecha",
            table: "bitacora",
            columns: new[] { "usuario_id", "fecha" });

        migrationBuilder.CreateIndex(
            name: "ix_catalogos_catalogo_codigo",
            table: "catalogos",
            columns: new[] { "catalogo", "codigo" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_menu_codigo",
            table: "menu",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_roles_codigo",
            table: "roles",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_roles_permisos_permiso_codigo",
            table: "roles_permisos",
            column: "permiso_codigo");

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_huella_anterior",
            table: "sesiones",
            column: "huella_anterior");

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_huella_renovacion",
            table: "sesiones",
            column: "huella_renovacion",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_sesiones_usuario_id_revocada_en",
            table: "sesiones",
            columns: new[] { "usuario_id", "revocada_en" });

        migrationBuilder.CreateIndex(
            name: "ix_unidades_codigo",
            table: "unidades",
            column: "codigo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_usuarios_correo",
            table: "usuarios",
            column: "correo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_usuarios_nombre_usuario",
            table: "usuarios",
            column: "nombre_usuario",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_usuarios_unidad_id",
            table: "usuarios",
            column: "unidad_id");

        migrationBuilder.CreateIndex(
            name: "ix_usuarios_roles_rol_id",
            table: "usuarios_roles",
            column: "rol_id");

        // Bitácora de solo inserción: nadie (ni siquiera el usuario de la aplicación) puede alterar
        // ni borrar eventos. La única actualización permitida es el sellado de un evento aún sin sellar.
        migrationBuilder.Sql(BitacoraInmutable.Crear);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(BitacoraInmutable.Eliminar);
        migrationBuilder.DropTable(
            name: "bitacora");

        migrationBuilder.DropTable(
            name: "catalogos");

        migrationBuilder.DropTable(
            name: "claves_proteccion");

        migrationBuilder.DropTable(
            name: "menu");

        migrationBuilder.DropTable(
            name: "parametros");

        migrationBuilder.DropTable(
            name: "roles_permisos");

        migrationBuilder.DropTable(
            name: "sesiones");

        migrationBuilder.DropTable(
            name: "usuarios_roles");

        migrationBuilder.DropTable(
            name: "permisos");

        migrationBuilder.DropTable(
            name: "roles");

        migrationBuilder.DropTable(
            name: "usuarios");

        migrationBuilder.DropTable(
            name: "unidades");
    }
}
