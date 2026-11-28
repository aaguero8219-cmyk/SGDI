namespace Sgdi.Infraestructura.Datos;

/// <summary>
/// Disparadores de PostgreSQL que vuelven la tabla <c>bitacora</c> de solo inserción.
/// Se aplican desde la migración inicial; cualquier intento de alterar o borrar queda rechazado por el motor.
/// </summary>
public static class BitacoraInmutable
{
    public const string Crear = """
        CREATE OR REPLACE FUNCTION bitacora_proteger() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP = 'DELETE' OR TG_OP = 'TRUNCATE' THEN
                RAISE EXCEPTION 'La bitácora es inmutable: no se permite %', TG_OP USING ERRCODE = 'insufficient_privilege';
            END IF;
            -- Solo se permite sellar (una vez) un evento que aún no tiene huella.
            IF OLD.huella IS NOT NULL THEN
                RAISE EXCEPTION 'La bitácora es inmutable: el evento % ya está sellado', OLD.id USING ERRCODE = 'insufficient_privilege';
            END IF;
            IF NEW.id IS DISTINCT FROM OLD.id
               OR NEW.fecha IS DISTINCT FROM OLD.fecha
               OR NEW.categoria IS DISTINCT FROM OLD.categoria
               OR NEW.accion IS DISTINCT FROM OLD.accion
               OR NEW.resultado IS DISTINCT FROM OLD.resultado
               OR NEW.severidad IS DISTINCT FROM OLD.severidad
               OR NEW.usuario_id IS DISTINCT FROM OLD.usuario_id
               OR NEW.usuario IS DISTINCT FROM OLD.usuario
               OR NEW.ip IS DISTINCT FROM OLD.ip
               OR NEW.agente IS DISTINCT FROM OLD.agente
               OR NEW.correlacion IS DISTINCT FROM OLD.correlacion
               OR NEW.sesion_id IS DISTINCT FROM OLD.sesion_id
               OR NEW.entidad_tipo IS DISTINCT FROM OLD.entidad_tipo
               OR NEW.entidad_id IS DISTINCT FROM OLD.entidad_id
               OR NEW.descripcion IS DISTINCT FROM OLD.descripcion
               OR NEW.antes IS DISTINCT FROM OLD.antes
               OR NEW.despues IS DISTINCT FROM OLD.despues
               OR NEW.detalle IS DISTINCT FROM OLD.detalle THEN
                RAISE EXCEPTION 'La bitácora es inmutable: solo se permite el sellado del evento %', OLD.id USING ERRCODE = 'insufficient_privilege';
            END IF;
            RETURN NEW;
        END $$;

        CREATE TRIGGER bitacora_sin_cambios BEFORE UPDATE OR DELETE ON bitacora
            FOR EACH ROW EXECUTE FUNCTION bitacora_proteger();
        CREATE TRIGGER bitacora_sin_vaciado BEFORE TRUNCATE ON bitacora
            FOR EACH STATEMENT EXECUTE FUNCTION bitacora_proteger();
        """;

    public const string Eliminar = """
        DROP TRIGGER IF EXISTS bitacora_sin_vaciado ON bitacora;
        DROP TRIGGER IF EXISTS bitacora_sin_cambios ON bitacora;
        DROP FUNCTION IF EXISTS bitacora_proteger();
        """;
}
