/** Fecha «yyyy-MM-dd» en español (la app no registra otra configuración regional para el DatePipe). */
export function fechaEs(f: string, o: Intl.DateTimeFormatOptions): string {
  return new Intl.DateTimeFormat('es-CR', o).format(new Date(f + 'T12:00:00'));
}
