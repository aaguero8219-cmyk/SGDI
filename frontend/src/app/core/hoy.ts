/** Fecha de hoy (AAAA-MM-DD) en la hora local, no en UTC: después de las 6 p. m. en Costa Rica, UTC ya es mañana. */
export function hoyLocal(d: Date = new Date()): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}
