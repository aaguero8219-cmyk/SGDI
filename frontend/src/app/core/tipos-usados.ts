/** Tipos documentales que esta persona registró hace poco (en este navegador), para elegirlos con un clic. */
const CLAVE_USADOS = 'sgdi.captura.tipos';
export function leerUsados(): string[] {
  try { const v = JSON.parse(localStorage.getItem(CLAVE_USADOS) ?? '[]'); return Array.isArray(v) ? v.filter((x) => typeof x === 'string') : []; } catch { return []; }
}
/** El último tipo registrado va primero; se guardan los ocho más recientes. */
export function guardarUsado(codigo: string): void {
  if (!codigo) return;
  try { localStorage.setItem(CLAVE_USADOS, JSON.stringify([codigo, ...leerUsados().filter((c) => c !== codigo)].slice(0, 8))); } catch { /* sin almacenamiento */ }
}
